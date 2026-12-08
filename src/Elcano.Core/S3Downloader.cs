using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Amazon.S3;
using Amazon.S3.Model;

namespace Elcano.Core;

public sealed class S3DownloadException(string message, Exception? inner = null) : Exception(message, inner);

internal static class S3Downloader
{
    private const long RangeSize = 8L * 1024 * 1024;
    private const int MaxRetries = 3;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);
    private sealed class NetworkFailure(Exception inner) : Exception("La lectura remota se interrumpió.", inner);

    public static async Task DownloadAsync(IAmazonS3 client, string bucket, string key, string path,
        IProgress<TransferProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var metadata = await client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }, token).ConfigureAwait(false);
        var total = metadata.Headers.ContentLength;
        if (total < 0 || string.IsNullOrEmpty(metadata.ETag))
            throw new S3DownloadException("El servidor no devolvió el tamaño y ETag necesarios para verificar la descarga.");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".part";
        long done = 0;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, true))
            {
                var buffer = new byte[64 * 1024];
                var clock = Stopwatch.StartNew();
                progress?.Report(new(0, total));
                // Each request has its own retry budget. Persisted bytes are never downloaded twice unless
                // the stream fails while validating EOF, when the last range is discarded and retried.
                do
                {
                    var start = done;
                    var end = total == 0 ? -1 : Math.Min(total - 1, start + RangeSize - 1);
                    for (var failures = 0; ; failures++)
                    {
                        token.ThrowIfCancellationRequested();
                        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
                        attempt.CancelAfter(IdleTimeout);
                        try
                        {
                            using var response = await GetAsync(client, new GetObjectRequest
                            {
                                BucketName = bucket, Key = key, EtagToMatch = metadata.ETag,
                                ByteRange = total == 0 ? null : new ByteRange(done, end)
                            }, attempt.Token, token).ConfigureAwait(false);
                            ValidateResponse(response, metadata, done, end, total);
                            while (true)
                            {
                                attempt.CancelAfter(IdleTimeout);
                                var remaining = end - done + 1;
                                var count = await ReadAsync(response.ResponseStream, buffer.AsMemory(0, (int)Math.Min(buffer.Length, Math.Max(1, remaining))), attempt.Token, token).ConfigureAwait(false);
                                attempt.CancelAfter(Timeout.InfiniteTimeSpan);
                                if (count == 0)
                                {
                                    if (done != end + 1) throw new NetworkFailure(new EndOfStreamException("El cuerpo HTTP terminó antes del tamaño anunciado."));
                                    break;
                                }
                                if (count > remaining) throw new S3DownloadException("El servidor devolvió más datos de los solicitados. No se guardó una descarga inconsistente.");
                                // Local write errors must not be mistaken for a broken network connection.
                                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                                done += count;
                                if (clock.ElapsedMilliseconds >= 100)
                                { progress?.Report(new(done, total)); clock.Restart(); }
                            }
                            break;
                        }
                        catch (NetworkFailure failure)
                        {
                            token.ThrowIfCancellationRequested();
                            if (failures >= MaxRetries)
                                throw new S3DownloadException($"La descarga se interrumpió después de {MaxRetries} reintentos del bloque actual ({ObjectEntry.FormatSize(done)} de {ObjectEntry.FormatSize(total)}). Revisa la conexión o el proxy del servidor. El archivo de destino anterior se conserva.", failure.InnerException);
                            if (done == end + 1)
                            {
                                output.SetLength(start); output.Position = start; done = start;
                                progress?.Report(new(done, total));
                            }
                            await Task.Delay(TimeSpan.FromMilliseconds(250 * (1 << failures)), token).ConfigureAwait(false);
                        }
                    }
                } while (done < total);
                if (done != total || output.Length != total) throw new S3DownloadException("La descarga no coincide con el tamaño del objeto. No se reemplazó el archivo de destino.");
                await output.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
            progress?.Report(new(total, total));
        }
        catch (IOException exception)
        { throw new S3DownloadException("No se pudo guardar la descarga. Comprueba el espacio disponible y los permisos de la carpeta de destino. El archivo anterior se conserva.", exception); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void ValidateResponse(GetObjectResponse response, GetObjectMetadataResponse metadata, long start, long end, long total)
    {
        if (response.ETag != metadata.ETag || metadata.VersionId is not null && response.VersionId != metadata.VersionId)
            throw new S3DownloadException("El archivo remoto cambió durante la descarga. No se mezclaron versiones ni se reemplazó el archivo de destino. Vuelve a intentarlo.");
        var expected = end - start + 1;
        if (response.ContentLength != expected)
            throw new S3DownloadException("El servidor o proxy no respetó el rango solicitado. No se guardó una descarga inconsistente.");
        if (total == 0)
        {
            if (response.HttpStatusCode != HttpStatusCode.OK) throw new S3DownloadException("El servidor no confirmó la descarga del archivo vacío.");
            return;
        }
        // Some gateways return a full 200 response for a range covering a small entire object.
        if (start == 0 && end == total - 1 && response.HttpStatusCode == HttpStatusCode.OK) return;
        if (response.HttpStatusCode != HttpStatusCode.PartialContent || !ContentRangeHeaderValue.TryParse(response.ContentRange, out var range)
            || range.Unit != "bytes" || range.From != start || range.To != end || range.Length != total)
            throw new S3DownloadException("El servidor o proxy devolvió un rango de descarga inválido. No se reemplazó el archivo de destino.");
    }

    private static async Task<GetObjectResponse> GetAsync(IAmazonS3 client, GetObjectRequest request, CancellationToken attempt, CancellationToken caller)
    {
        try { return await client.GetObjectAsync(request, attempt).ConfigureAwait(false); }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.PreconditionFailed)
        { throw new S3DownloadException("El archivo remoto cambió durante la descarga. No se mezclaron versiones ni se reemplazó el archivo de destino. Vuelve a intentarlo.", exception); }
        catch (Exception exception) when (!caller.IsCancellationRequested && IsNetworkFailure(exception))
        { throw new NetworkFailure(exception); }
    }
    private static async Task<int> ReadAsync(Stream stream, Memory<byte> buffer, CancellationToken attempt, CancellationToken caller)
    {
        try { return await stream.ReadAsync(buffer, attempt).ConfigureAwait(false); }
        catch (Exception exception) when (!caller.IsCancellationRequested && IsNetworkFailure(exception))
        { throw new NetworkFailure(exception); }
    }
    private static bool IsNetworkFailure(Exception exception) => exception is IOException or HttpRequestException or OperationCanceledException
        || exception is AmazonS3Exception s3 && ((int)s3.StatusCode is 0 or 408 or 429 or >= 500 || s3.InnerException is IOException or HttpRequestException);
}
