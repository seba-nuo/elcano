using System.Net;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;

namespace Elcano.Core;

public sealed record ObjectTransferProgress(string Phase, long Completed, long Total, long Bytes, long TotalBytes)
{
    public double Percent => Phase == "Copiando" && TotalBytes > 0 ? Math.Clamp(100d * Bytes / TotalBytes, 0, 100)
        : Total > 0 ? Math.Clamp(100d * Completed / Total, 0, 100) : 0;
}
public sealed record ObjectTransferResult(long Copied, long Moved, long Bytes);
public sealed class ObjectTransferException(string message, Exception? inner = null) : Exception(message, inner);
public sealed class ObjectTransferCanceledException(string message, CancellationToken token) : OperationCanceledException(message, token);
internal sealed record TransferItem(string Source, string Target, long Size, string ETag, string? TargetETag, bool ExistingMarker = false);
internal sealed record CopyReceipt(TransferItem Item, string? SourceVersion, string TargetETag, string? TargetVersion);

public sealed class ObjectTransferPlan : IDisposable
{
    internal string Manifest { get; }
    internal ConnectionProfile Profile { get; }
    public string SourceBucket { get; }
    public string TargetBucket { get; }
    public string TargetPrefix { get; }
    public long Objects { get; }
    public long Files { get; }
    public long Bytes { get; }
    public long Replacements { get; }
    private bool disposed;
    internal ObjectTransferPlan(string manifest, ConnectionProfile profile, string sourceBucket, string targetBucket, string targetPrefix,
        long objects, long files, long bytes, long replacements)
    { Manifest = manifest; Profile = profile; SourceBucket = sourceBucket; TargetBucket = targetBucket; TargetPrefix = targetPrefix; Objects = objects; Files = files; Bytes = bytes; Replacements = replacements; }
    internal void Validate(ConnectionProfile profile)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Profile != profile) throw new ArgumentException("La selección pertenece a otra conexión.");
    }
    internal static async IAsyncEnumerable<T> ReadAsync<T>(string path, [EnumeratorCancellation] CancellationToken token)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 16384, true), Encoding.UTF8);
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
            yield return JsonSerializer.Deserialize<T>(line) ?? throw new InvalidDataException("Inventario de transferencia dañado.");
    }
    public void Dispose() { if (!disposed) { disposed = true; File.Delete(Manifest); } }
}

public sealed class ObjectTransferService
{
    private readonly Func<ConnectionProfile, IAmazonS3> createClient;
    private readonly long multipartThreshold;
    private readonly long partSize;
    public ObjectTransferService(Func<ConnectionProfile, IAmazonS3>? clientFactory = null, long multipartThreshold = 512L * 1024 * 1024, long partSize = 64L * 1024 * 1024)
    {
        if (multipartThreshold < 0 || partSize < 5L * 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(partSize));
        createClient = clientFactory ?? (profile => S3Service.CreateClient(profile));
        this.multipartThreshold = Math.Min(multipartThreshold, 5L * 1024 * 1024 * 1024); this.partSize = partSize;
    }
    public static string NormalizePrefix(string value) => value.Length == 0 || value.EndsWith('/') ? value : value + "/";
    private static string Leaf(ObjectEntry entry) => entry.IsFolder ? entry.Key[..^1].Split('/')[^1] + "/" : entry.Key.Split('/')[^1];
    public static void ValidateDestination(string sourceBucket, IReadOnlyList<ObjectEntry> entries, string targetBucket, string targetPrefix)
    {
        if (entries.Count == 0 || string.IsNullOrWhiteSpace(sourceBucket) || string.IsNullOrWhiteSpace(targetBucket))
            throw new ArgumentException("Selecciona archivos o carpetas y un bucket de destino.");
        if (targetPrefix.Length > 0 && !targetPrefix.EndsWith('/')) throw new ArgumentException("La carpeta de destino debe terminar en /.");
        var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry.IsFolder) FolderTransferService.ValidatePrefix(entry.Key);
            if (string.IsNullOrEmpty(entry.Key)) throw new ArgumentException("No se puede transferir la raíz del bucket.");
            var target = targetPrefix + Leaf(entry);
            if (!targets.Add(target)) throw new ArgumentException("La selección contiene nombres de destino repetidos.");
            if (Encoding.UTF8.GetByteCount(target) > 1024) throw new ArgumentException("La ruta de destino supera los 1024 bytes permitidos por S3.");
            if (sourceBucket == targetBucket && (target == entry.Key || entry.IsFolder &&
                (target.StartsWith(entry.Key, StringComparison.Ordinal) || entry.Key.StartsWith(target, StringComparison.Ordinal))))
                throw new ArgumentException("Elige otra carpeta: el origen y el destino no pueden ser iguales ni estar uno dentro del otro.");
        }
        foreach (var entry in entries)
            if (entries.Any(other => other != entry && other.IsFolder && entry.Key.StartsWith(other.Key, StringComparison.Ordinal)))
                throw new ArgumentException("La selección contiene una carpeta y alguno de sus descendientes. Selecciona solo la carpeta superior.");
    }

    public async Task<ObjectTransferPlan> PrepareAsync(ConnectionProfile profile, string sourceBucket, IReadOnlyList<ObjectEntry> entries,
        string targetBucket, string targetPrefix, bool replace, IProgress<ObjectTransferProgress>? progress, CancellationToken token)
    {
        profile.Validate(); ValidateDestination(sourceBucket, entries, targetBucket, targetPrefix); token.ThrowIfCancellationRequested();
        var manifest = Path.Combine(Path.GetTempPath(), $"elcano-copy-{Guid.NewGuid():N}.jsonl");
        try
        {
            using var client = createClient(profile);
            var reporter = new Reporter(progress);
            long objects = 0, files = 0, bytes = 0, replacements = 0;
            await using var writer = new StreamWriter(new FileStream(manifest, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16384, true), new UTF8Encoding(false));
            async Task Add(string key, long size, string? etag, string target)
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(etag)) throw new ObjectTransferException("El servidor no devolvió un ETag para identificar el origen.");
                if (Encoding.UTF8.GetByteCount(target) > 1024) throw new ArgumentException("Una ruta de destino supera los 1024 bytes permitidos por S3.");
                var existing = await HeadOrNullAsync(client, targetBucket, target, token).ConfigureAwait(false);
                if (existing is not null && string.IsNullOrEmpty(existing.ETag)) throw new ObjectTransferException("El servidor no devolvió un ETag para identificar el archivo de destino.");
                var marker = key.EndsWith('/') && size == 0 && existing?.Headers.ContentLength == 0;
                if (existing is not null && !marker && !replace)
                    throw new ObjectTransferException($"Ya existe s3://{targetBucket}/{target}. No se copió ni se eliminó ningún archivo. Elige otra carpeta o activa Reemplazar existentes.");
                if (existing is not null && !marker) replacements++;
                await writer.WriteLineAsync(JsonSerializer.Serialize(new TransferItem(key, target, size, etag, existing?.ETag, marker)).AsMemory(), token).ConfigureAwait(false);
                objects++; if (!key.EndsWith('/')) files++; bytes = checked(bytes + size);
                reporter.Report(new("Preparando", objects, 0, bytes, 0));
            }
            foreach (var entry in entries)
            {
                var targetRoot = targetPrefix + Leaf(entry);
                if (!entry.IsFolder)
                {
                    var source = await client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = sourceBucket, Key = entry.Key }, token).ConfigureAwait(false);
                    await Add(entry.Key, source.Headers.ContentLength, source.ETag, targetRoot).ConfigureAwait(false);
                    continue;
                }
                string? continuation = null; var countBefore = objects;
                do
                {
                    var page = await client.ListObjectsV2Async(new ListObjectsV2Request { BucketName = sourceBucket, Prefix = entry.Key, MaxKeys = 1000, ContinuationToken = continuation }, token).ConfigureAwait(false);
                    foreach (var item in page.S3Objects ?? [])
                    {
                        if (!item.Key.StartsWith(entry.Key, StringComparison.Ordinal)) throw new InvalidDataException("El listado contiene objetos fuera de la carpeta.");
                        await Add(item.Key, item.Size ?? 0, item.ETag, targetRoot + item.Key[entry.Key.Length..]).ConfigureAwait(false);
                    }
                    var next = page.IsTruncated == true ? page.NextContinuationToken : null;
                    if (page.IsTruncated == true && (string.IsNullOrEmpty(next) || next == continuation)) throw new InvalidDataException("Token de paginación de inventario inválido.");
                    continuation = next;
                } while (continuation is not null);
                if (objects == countBefore) throw new ObjectTransferException("La carpeta seleccionada ya no contiene objetos. Actualiza el explorador.");
            }
            await writer.FlushAsync(token).ConfigureAwait(false);
            return new(manifest, profile, sourceBucket, targetBucket, targetPrefix, objects, files, bytes, replacements);
        }
        catch { File.Delete(manifest); throw; }
    }

    public async Task<ObjectTransferResult> ExecuteAsync(ConnectionProfile profile, ObjectTransferPlan plan, bool move,
        IProgress<ObjectTransferProgress>? progress, CancellationToken token)
    {
        plan.Validate(profile);
        var receipts = Path.Combine(Path.GetTempPath(), $"elcano-receipts-{Guid.NewGuid():N}.jsonl");
        long copied = 0, removed = 0, bytes = 0;
        try
        {
            using var client = createClient(profile);
            var reporter = new Reporter(progress);
            await using (var writer = new StreamWriter(new FileStream(receipts, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16384, true), new UTF8Encoding(false)))
            {
                await foreach (var item in ObjectTransferPlan.ReadAsync<TransferItem>(plan.Manifest, token).ConfigureAwait(false))
                {
                    var source = await client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = plan.SourceBucket, Key = item.Source }, token).ConfigureAwait(false);
                    EnsureSame(source, item.ETag, null, item.Size, "El archivo de origen cambió desde que se preparó la operación.");
                    var destination = await HeadOrNullAsync(client, plan.TargetBucket, item.Target, token).ConfigureAwait(false);
                    if (item.TargetETag is null ? destination is not null : destination?.ETag != item.TargetETag)
                        throw new ObjectTransferException("El destino cambió mientras se preparaba la operación. No se reemplazó ese archivo.");
                    string targetETag; string? targetVersion;
                    if (item.ExistingMarker) { targetETag = destination!.ETag; targetVersion = destination.VersionId; }
                    else if (item.Size <= multipartThreshold)
                    {
                        var response = await client.CopyObjectAsync(new CopyObjectRequest
                        {
                            SourceBucket = plan.SourceBucket, SourceKey = item.Source, SourceVersionId = source.VersionId,
                            DestinationBucket = plan.TargetBucket, DestinationKey = item.Target, ETagToMatch = item.ETag,
                            IfNoneMatch = item.TargetETag is null ? "*" : null, IfMatch = item.TargetETag,
                            MetadataDirective = S3MetadataDirective.COPY, TaggingDirective = TaggingDirective.COPY
                        }, token).ConfigureAwait(false);
                        targetETag = response.ETag; targetVersion = response.VersionId;
                    }
                    else (targetETag, targetVersion) = await CopyMultipartAsync(client, plan, item, source, value =>
                        reporter.Report(new("Copiando", copied, plan.Objects, bytes + value, plan.Bytes)), token).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(targetETag)) throw new ObjectTransferException("El servidor no confirmó la copia del archivo.");
                    var verified = await client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = plan.TargetBucket, Key = item.Target }, token).ConfigureAwait(false);
                    EnsureSame(verified, targetETag, targetVersion, item.Size, "No se pudo verificar la copia en el destino.");
                    await writer.WriteLineAsync(JsonSerializer.Serialize(new CopyReceipt(item, source.VersionId, targetETag, targetVersion)).AsMemory(), token).ConfigureAwait(false);
                    copied++; bytes += item.Size;
                    reporter.Report(new("Copiando", copied, plan.Objects, bytes, plan.Bytes));
                }
            }
            token.ThrowIfCancellationRequested();
            if (move)
            {
                // Never delete a prefix: only the exact objects copied and verified in phase one.
                await foreach (var receipt in ObjectTransferPlan.ReadAsync<CopyReceipt>(receipts, token).ConfigureAwait(false))
                {
                    var target = await client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = plan.TargetBucket, Key = receipt.Item.Target }, token).ConfigureAwait(false);
                    EnsureSame(target, receipt.TargetETag, receipt.TargetVersion, receipt.Item.Size, "El destino cambió. Se conserva el origen pendiente.");
                    var source = await client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = plan.SourceBucket, Key = receipt.Item.Source }, token).ConfigureAwait(false);
                    EnsureSame(source, receipt.Item.ETag, receipt.SourceVersion, receipt.Item.Size, "El origen cambió. Se conserva su versión actual.");
                    token.ThrowIfCancellationRequested();
                    await client.DeleteObjectAsync(new DeleteObjectRequest { BucketName = plan.SourceBucket, Key = receipt.Item.Source, IfMatch = receipt.Item.ETag }, token).ConfigureAwait(false);
                    removed++; reporter.Report(new("Retirando originales", removed, plan.Objects, bytes, plan.Bytes));
                }
            }
            return new(copied, removed, bytes);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        { throw new ObjectTransferCanceledException($"Operación cancelada: {copied:N0} copias verificadas y {removed:N0} originales con eliminación confirmada. Se conservan las copias completadas. No se iniciarán más eliminaciones; una solicitud en curso puede terminar. Actualiza antes de reintentar.", token); }
        catch (Exception exception) when (exception is not ObjectDisposedException)
        {
            var reason = exception is ObjectTransferException ? exception.Message : exception is AmazonS3Exception s3
                ? $"El servidor rechazó la operación ({s3.ErrorCode ?? s3.StatusCode.ToString()}). Revisa los permisos de lectura, copia, etiquetas y eliminación."
                : "Revisa la conexión y los permisos antes de reintentar.";
            throw new ObjectTransferException($"Operación incompleta: {copied:N0} copias verificadas y {removed:N0} originales retirados. Los cambios completados se conservan. {reason}", exception);
        }
        finally { if (File.Exists(receipts)) File.Delete(receipts); }
    }

    private async Task<(string ETag, string? Version)> CopyMultipartAsync(IAmazonS3 client, ObjectTransferPlan plan, TransferItem item,
        GetObjectMetadataResponse source, Action<long> report, CancellationToken token)
    {
        var tags = await client.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = plan.SourceBucket, Key = item.Source, VersionId = source.VersionId }, token).ConfigureAwait(false);
        var request = new InitiateMultipartUploadRequest { BucketName = plan.TargetBucket, Key = item.Target, ContentType = source.Headers.ContentType, TagSet = tags.Tagging, WebsiteRedirectLocation = source.WebsiteRedirectLocation };
        foreach (var key in source.Metadata.Keys) request.Metadata.Add(key, source.Metadata[key]);
        foreach (var header in new[] { "Cache-Control", "Content-Disposition", "Content-Encoding", "Content-Language", "Expires" })
            if (!string.IsNullOrEmpty(source.Headers[header])) request.Headers[header] = source.Headers[header];
        var initiated = await client.InitiateMultipartUploadAsync(request, token).ConfigureAwait(false);
        var completed = false;
        try
        {
            var size = Math.Max(partSize, ((item.Size + 9999) / 10000 + 1024 * 1024 - 1) / (1024 * 1024) * 1024 * 1024);
            if (size > 5L * 1024 * 1024 * 1024) throw new ObjectTransferException("El archivo supera el tamaño máximo de copia multipart.");
            var parts = new List<PartETag>();
            for (long offset = 0; offset < item.Size; offset += size)
            {
                var end = Math.Min(item.Size - 1, offset + size - 1);
                var copiedPart = await client.CopyPartAsync(new CopyPartRequest
                {
                    SourceBucket = plan.SourceBucket, SourceKey = item.Source, SourceVersionId = source.VersionId,
                    DestinationBucket = plan.TargetBucket, DestinationKey = item.Target, UploadId = initiated.UploadId,
                    PartNumber = parts.Count + 1, FirstByte = offset, LastByte = end, ETagToMatch = [item.ETag]
                }, token).ConfigureAwait(false);
                parts.Add(new PartETag(parts.Count + 1, copiedPart.ETag)); report(end + 1);
            }
            var current = await HeadOrNullAsync(client, plan.TargetBucket, item.Target, token).ConfigureAwait(false);
            if (item.TargetETag is null ? current is not null : current?.ETag != item.TargetETag)
                throw new ObjectTransferException("El destino cambió durante la copia multipart. Se conserva el origen.");
            var response = await client.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
            {
                BucketName = plan.TargetBucket, Key = item.Target, UploadId = initiated.UploadId, PartETags = parts,
                IfNoneMatch = item.TargetETag is null ? "*" : null, IfMatch = item.TargetETag
            }, token).ConfigureAwait(false);
            completed = true; return (response.ETag, response.VersionId);
        }
        finally
        {
            if (!completed)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try { await client.AbortMultipartUploadAsync(new AbortMultipartUploadRequest { BucketName = plan.TargetBucket, Key = item.Target, UploadId = initiated.UploadId }, cleanup.Token).ConfigureAwait(false); }
                catch (Exception exception) { throw new ObjectTransferException("No se pudo limpiar una copia multipart incompleta. Revisa las cargas incompletas del bucket destino. El origen se conserva.", exception); }
            }
        }
    }
    private static void EnsureSame(GetObjectMetadataResponse value, string etag, string? version, long size, string message)
    {
        if (value.ETag != etag || value.Headers.ContentLength != size || version is not null && value.VersionId != version)
            throw new ObjectTransferException(message);
    }
    private sealed class Reporter(IProgress<ObjectTransferProgress>? progress)
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private string? phase;
        public void Report(ObjectTransferProgress value)
        {
            if (progress is null || phase == value.Phase && clock.ElapsedMilliseconds < 100 && (value.Total == 0 || value.Completed != value.Total)) return;
            phase = value.Phase; clock.Restart(); progress.Report(value);
        }
    }
    private static async Task<GetObjectMetadataResponse?> HeadOrNullAsync(IAmazonS3 client, string bucket, string key, CancellationToken token)
    {
        try { return await client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }, token).ConfigureAwait(false); }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound) { return null; }
    }
}
