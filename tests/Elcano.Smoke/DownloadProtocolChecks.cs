using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Elcano.Core;

internal static class DownloadProtocolChecks
{
    private sealed class InlineProgress(Action<TransferProgress> action) : IProgress<TransferProgress>
    { public void Report(TransferProgress value) => action(value); }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); Console.WriteLine("PASS " + message); }
    private static ConnectionProfile Profile(Server server) => new() { Name = "Descarga HTTP", Endpoint = server.Endpoint, AccessKey = "test", SecretKey = "test-secret" };
    private static void Clean(string path) => Check(!Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".*.part").Any(), "La descarga no deja archivos parciales");
    public static async Task RunAsync(string directory)
    {
        using (var broken = new Server(100L * 1024 * 1024) { IgnoreConditions = true })
        {
            broken.Drops[1] = 1024 * 1024;
            using var client = S3Service.CreateClient(Profile(broken));
            using var response = await client.GetObjectAsync(new Amazon.S3.Model.GetObjectRequest { BucketName = "demo", Key = "100mb.parquet" });
            try { await response.ResponseStream.CopyToAsync(Stream.Null); throw new Exception("No se reprodujo la lectura interrumpida"); }
            catch (HttpIOException exception)
            { Check(exception.HttpRequestError == HttpRequestError.ResponseEnded, "La lectura original reproduce HttpIOException/ResponseEnded al cortarse el cuerpo HTTP"); }
        }
        using (var server = new Server(100L * 1024 * 1024))
        {
            server.Drops[1] = 1024 * 1024 + 123; server.Drops[4] = 2 * 1024 * 1024 + 57; server.Drops[9] = 0;
            var path = Path.Combine(directory, "100mb.parquet");
            await File.WriteAllTextAsync(path, "anterior");
            var progress = new List<TransferProgress>();
            await new S3Service().DownloadAsync(Profile(server), "demo", "100mb.parquet", path, new InlineProgress(progress.Add), CancellationToken.None);
            await using var stream = File.OpenRead(path);
            var actual = await SHA256.HashDataAsync(stream);
            Check(stream.Length == server.Size && actual.SequenceEqual(server.ExpectedHash()), "Un archivo de 100 MiB mantiene su SHA-256 tras tres cortes HTTP");
            Check(server.Ranges.Any(range => range.Start == 1024 * 1024 + 123) && server.Ranges.All(range => range.End - range.Start + 1 <= 8L * 1024 * 1024),
                "La descarga reanuda desde el último byte escrito y limita cada petición a 8 MiB");
            Check(progress[^1] == new TransferProgress(server.Size, server.Size) && progress.Zip(progress.Skip(1)).All(pair => pair.Second.Done >= pair.First.Done),
                "El progreso usa el tamaño total y se conserva al reanudar una lectura interrumpida");
            Check(server.Conditions.Count == server.Requests && server.Conditions.All(value => value == "\"etag-1\""), "Todas las peticiones de descarga fijan el ETag del objeto");
            Clean(path); Check(server.Errors.IsEmpty, "El servidor de descarga simulado no produjo errores inesperados");
        }
        foreach (var ignoreCondition in new[] { false, true })
        {
            using var server = new Server(12L * 1024 * 1024) { ChangeAfterDrop = true, IgnoreConditions = ignoreCondition };
            server.Drops[1] = 1024 * 1024;
            var path = Path.Combine(directory, "cambiado-" + ignoreCondition + ".parquet"); await File.WriteAllTextAsync(path, "anterior");
            try { await new S3Service().DownloadAsync(Profile(server), "demo", "x.parquet", path, null, CancellationToken.None); throw new Exception("Se mezclaron versiones"); }
            catch (S3DownloadException e) { Check(e.Message.Contains("cambió") && await File.ReadAllTextAsync(path) == "anterior", "Un cambio del objeto aborta sin reemplazar el archivo anterior, incluso si el servidor ignora If-Match: " + ignoreCondition); }
            Clean(path);
        }
        using (var server = new Server(12L * 1024 * 1024) { ChangeAfterDrop = true, ChangeVersionOnly = true })
        {
            server.Drops[1] = 1024 * 1024;
            var path = Path.Combine(directory, "version.parquet");
            try { await new S3Service().DownloadAsync(Profile(server), "demo", "x.parquet", path, null, CancellationToken.None); throw new Exception("Cambio de versión ignorado"); }
            catch (S3DownloadException) { Check(!File.Exists(path), "Se detecta un cambio de versión aunque conserve el ETag"); }
            Clean(path);
        }
        using (var server = new Server(2L * 1024 * 1024) { AlwaysDrop = true })
        {
            var path = Path.Combine(directory, "agotado.parquet"); await File.WriteAllTextAsync(path, "anterior");
            try { await new S3Service().DownloadAsync(Profile(server), "demo", "x.parquet", path, null, CancellationToken.None); throw new Exception("No se respetó el máximo de reintentos"); }
            catch (S3DownloadException e)
            { Check(e.Message.Contains("reintentos") && server.Requests is >= 4 and <= 12 && await File.ReadAllTextAsync(path) == "anterior", "Los cortes persistentes agotan un presupuesto finito y conservan el destino anterior"); }
            Clean(path);
        }
        foreach (var ignored in new[] { true, false })
        {
            using var server = new Server(12L * 1024 * 1024) { IgnoreRange = ignored, WrongRange = !ignored };
            var path = Path.Combine(directory, "rango-" + ignored + ".parquet");
            try { await new S3Service().DownloadAsync(Profile(server), "demo", "x.parquet", path, null, CancellationToken.None); throw new Exception("Se aceptó un rango inconsistente"); }
            catch (S3DownloadException) { Check(!File.Exists(path) && server.Requests == 1, "Un rango ignorado o inválido no genera un archivo corrupto: " + ignored); }
            Clean(path);
        }
        using (var server = new Server(16L * 1024 * 1024) { DelayPerBuffer = true })
        {
            using var stop = new CancellationTokenSource();
            var path = Path.Combine(directory, "cancelado.parquet"); await File.WriteAllTextAsync(path, "anterior");
            try
            {
                await new S3Service().DownloadAsync(Profile(server), "demo", "x.parquet", path,
                    new InlineProgress(value => { if (value.Done > 0 && value.Done < value.Total) stop.Cancel(); }), stop.Token);
                throw new Exception("Se ignoró la cancelación de la descarga");
            }
            catch (OperationCanceledException) { Check(await File.ReadAllTextAsync(path) == "anterior", "Cancelar una descarga conserva el archivo anterior"); }
            Clean(path);
        }
        using (var server = new Server(0))
        {
            var path = Path.Combine(directory, "vacío.txt");
            await new S3Service().DownloadAsync(Profile(server), "demo", "vacío.txt", path, null, CancellationToken.None);
            Check(new FileInfo(path).Length == 0 && server.Requests == 1, "Los archivos vacíos también se descargan con validación del objeto"); Clean(path);
        }
    }
    private sealed class Server : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly Task accepting;
        private readonly ConcurrentBag<Task> handlers = [];
        public string Endpoint { get; }
        public long Size { get; }
        public ConcurrentDictionary<int, long> Drops { get; } = [];
        public ConcurrentQueue<(long Start, long End)> Ranges { get; } = [];
        public ConcurrentQueue<string> Conditions { get; } = [];
        public ConcurrentQueue<Exception> Errors { get; } = [];
        public bool AlwaysDrop, ChangeAfterDrop, IgnoreConditions, ChangeVersionOnly, IgnoreRange, WrongRange, DelayPerBuffer;
        public int Requests;
        private int version = 1;
        public Server(long size)
        {
            Size = size; listener.Start(); Endpoint = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            accepting = AcceptAsync();
        }
        public byte[] ExpectedHash()
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var buffer = new byte[64 * 1024];
            for (long offset = 0; offset < Size; offset += buffer.Length)
            { var length = (int)Math.Min(buffer.Length, Size - offset); Fill(buffer.AsSpan(0, length), offset); hash.AppendData(buffer, 0, length); }
            return hash.GetHashAndReset();
        }
        private void Fill(Span<byte> buffer, long offset)
        {
            for (var i = 0; i < buffer.Length; i++)
            {
                var position = offset + i;
                buffer[i] = position < 4 ? (byte)"PAR1"[(int)position] : position >= Size - 4 ? (byte)"PAR1"[(int)(position - Size + 4)]
                    : (byte)((position * 31) ^ (position >> 7) ^ (position >> 16) ^ (position >> 24));
            }
        }
        private async Task AcceptAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                { var client = await listener.AcceptTcpClientAsync(stop.Token); handlers.Add(Task.Run(() => HandleAsync(client))); }
            }
            catch (Exception) when (stop.IsCancellationRequested) { }
        }
        private async Task HandleAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    var stream = client.GetStream(); using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                    var request = (await reader.ReadLineAsync(stop.Token) ?? throw new IOException()).Split(' ');
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 } line)
                    { var colon = line.IndexOf(':'); headers[line[..colon]] = line[(colon + 1)..].Trim(); }
                    var current = Volatile.Read(ref version); var etag = $"\"etag-{(ChangeVersionOnly ? 1 : current)}\"";
                    var common = $"ETag: {etag}\r\nx-amz-version-id: version-{current}\r\nx-amz-request-id: download-test\r\nConnection: close\r\n";
                    if (request[0] == "HEAD")
                    {
                        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {Size}\r\n{common}\r\n"), stop.Token); return;
                    }
                    var number = Interlocked.Increment(ref Requests); Conditions.Enqueue(headers.GetValueOrDefault("If-Match", ""));
                    if (!IgnoreConditions && headers.GetValueOrDefault("If-Match") != etag)
                    {
                        var error = Encoding.UTF8.GetBytes("<Error><Code>PreconditionFailed</Code></Error>");
                        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 412 Precondition Failed\r\nContent-Length: {error.Length}\r\nContent-Type: application/xml\r\n{common}\r\n"), stop.Token);
                        await stream.WriteAsync(error, stop.Token); return;
                    }
                    long start = 0, end = Size - 1;
                    var ranged = !IgnoreRange && headers.TryGetValue("Range", out _);
                    if (ranged)
                    {
                        var range = headers["Range"]["bytes=".Length..].Split('-');
                        start = long.Parse(range[0], CultureInfo.InvariantCulture); end = long.Parse(range[1], CultureInfo.InvariantCulture);
                        Ranges.Enqueue((start, end));
                    }
                    var length = end - start + 1;
                    var rangeHeader = ranged ? $"Content-Range: bytes {start + (WrongRange ? 1 : 0)}-{end}/{Size}\r\n" : "";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(ranged ? "206 Partial Content" : "200 OK")}\r\nContent-Type: application/vnd.apache.parquet\r\nContent-Length: {length}\r\n{rangeHeader}{common}\r\n"), stop.Token);
                    var cut = AlwaysDrop || Drops.ContainsKey(number);
                    var send = cut ? Math.Min(length, AlwaysDrop ? 0 : Drops[number]) : length;
                    var buffer = new byte[64 * 1024];
                    for (long sent = 0; sent < send;)
                    {
                        var count = (int)Math.Min(buffer.Length, send - sent); Fill(buffer.AsSpan(0, count), start + sent);
                        await stream.WriteAsync(buffer.AsMemory(0, count), stop.Token); sent += count;
                        if (DelayPerBuffer) await Task.Delay(3, stop.Token);
                    }
                    if (cut && ChangeAfterDrop) Volatile.Write(ref version, 2);
                    // Closing with Content-Length bytes outstanding reproduces ContentLengthReadStream/HttpIOException.
                }
                catch (Exception exception) when (exception is IOException or OperationCanceledException) { }
                catch (Exception exception) { Errors.Enqueue(exception); }
            }
        }
        public void Dispose()
        {
            stop.Cancel(); listener.Stop(); accepting.GetAwaiter().GetResult();
            Task.WhenAll(handlers.ToArray()).GetAwaiter().GetResult(); stop.Dispose();
        }
    }
}
