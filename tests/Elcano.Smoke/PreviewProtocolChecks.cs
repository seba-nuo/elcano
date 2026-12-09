using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DuckDB.NET.Data;
using Elcano.Core;

internal static class PreviewProtocolChecks
{
    public static async Task RunAsync(string directory, bool slow)
    {
        var path = Path.Combine(directory, "wide-remote.parquet");
        using (var connection = new DuckDBConnection("Data Source=:memory:"))
        {
            connection.Open(); using var command = connection.CreateCommand();
            var columns = string.Join(", ", Enumerable.Range(0, 64).Select(i => $"md5(i::VARCHAR || '-{i}') AS \"campo-{i}\""));
            command.CommandText = $"COPY (SELECT {columns} FROM range(16384) t(i)) TO {ParquetService.Literal(path.Replace('\\', '/'))} (FORMAT PARQUET, COMPRESSION UNCOMPRESSED, ROW_GROUP_SIZE 16384);";
            command.ExecuteNonQuery();
        }
        var service = new ParquetService(Path.Combine(directory, "extensions"));
        using var server = new RangeServer(path);
        var profile = new ConnectionProfile { Name = "Prueba", Endpoint = server.Endpoint, AccessKey = "test", SecretKey = "test-secret" };
        using var deadline = new CancellationTokenSource(PreviewReadPolicy.OperationTimeout);
        var watch = Stopwatch.StartNew();
        var full = await service.QueryRemoteAsync(profile, "demo", "wide.parquet", ParquetQuery.Default, deadline.Token);
        var fullMilliseconds = watch.ElapsedMilliseconds;
        var fullBytes = server.BytesSent;
        var fullRequests = server.Requests;
        watch.Restart();
        var quick = await service.PreviewRemoteAsync(profile, "demo", "wide.parquet", deadline.Token);
        var quickMilliseconds = watch.ElapsedMilliseconds;
        var quickBytes = server.BytesSent - fullBytes;
        var quickRequests = server.Requests - fullRequests;
        Check(full.Rows.Columns.Count == 64 && quick.Rows.Columns.Count == PreviewReadPolicy.InitialColumns && quick.Schema.Rows.Count == 64,
            "Vista rápida remota: proyección acotada y esquema completo");
        Check(quick.Rows.Rows.Count == 200 && quick.Rows.Rows[0][0].Equals(full.Rows.Rows[0][0]) && quick.Rows.Rows[199][11].Equals(full.Rows.Rows[199][11]),
            "La lectura parcial conserva los valores de la vista previa");
        Check(quickBytes < fullBytes / 2 && quickBytes < server.Length / 2,
            "La apertura rápida transfiere menos de la mitad de bytes que consultar 64 columnas");
        Console.WriteLine($"PREVIEW file_bytes={server.Length}; query64_bytes={fullBytes}; query64_requests={fullRequests}; query64_ms={fullMilliseconds}; quick12_bytes={quickBytes}; quick12_requests={quickRequests}; quick12_ms={quickMilliseconds}");
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            try { await service.PreviewRemoteAsync(profile, "demo", "wide.parquet", cancelled.Token); throw new Exception("Se ignoró la cancelación"); }
            catch (OperationCanceledException) { Check(true, "La lectura remota respeta la cancelación"); }
        }
        if (slow)
        {
            // Delay every initial response beyond the former UI deadline, with real DuckDB/httpfs.
            server.DelayUntil = DateTimeOffset.UtcNow.AddSeconds(65);
            watch.Restart();
            using var slowDeadline = new CancellationTokenSource(PreviewReadPolicy.OperationTimeout);
            var delayed = await service.PreviewRemoteAsync(profile, "demo", "wide.parquet", slowDeadline.Token);
            Check(watch.Elapsed > TimeSpan.FromSeconds(60) && delayed.Rows.Rows.Count == 200,
                "Una apertura remota de más de 60 segundos termina correctamente");
            Console.WriteLine($"PREVIEW delayed_ms={watch.ElapsedMilliseconds}");
        }
        Check(server.Errors.IsEmpty, "El servidor de prueba no produjo errores de protocolo");
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine("PASS " + description);
    }

    private sealed class RangeServer : IDisposable
    {
        private readonly string path;
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly ConcurrentBag<Task> handlers = [];
        private readonly Task accepting;
        public readonly ConcurrentQueue<Exception> Errors = new();
        private long bytesSent;
        private int requests;
        public long BytesSent => Interlocked.Read(ref bytesSent);
        public int Requests => Volatile.Read(ref requests);
        public long Length { get; }
        public string Endpoint { get; }
        public DateTimeOffset DelayUntil { get; set; }

        public RangeServer(string path)
        {
            this.path = path; Length = new FileInfo(path).Length;
            listener.Start(); Endpoint = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            accepting = AcceptAsync();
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
                    Interlocked.Increment(ref requests);
                    var delay = DelayUntil - DateTimeOffset.UtcNow;
                    if (delay > TimeSpan.Zero) await Task.Delay(delay, stop.Token);
                    long start = 0, end = Length - 1;
                    var ranged = headers.TryGetValue("Range", out var rangeHeader);
                    if (ranged)
                    {
                        var range = rangeHeader!["bytes=".Length..].Split('-');
                        if (range[0].Length == 0) start = Length - long.Parse(range[1], CultureInfo.InvariantCulture);
                        else
                        {
                            start = long.Parse(range[0], CultureInfo.InvariantCulture);
                            if (range[1].Length > 0) end = long.Parse(range[1], CultureInfo.InvariantCulture);
                        }
                    }
                    if (start < 0 || end >= Length || start > end) throw new InvalidOperationException("Rango inválido");
                    var length = end - start + 1;
                    var contentRange = ranged ? $"Content-Range: bytes {start}-{end}/{Length}\r\n" : "";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(ranged ? "206 Partial Content" : "200 OK")}\r\nContent-Type: application/vnd.apache.parquet\r\nContent-Length: {length}\r\n{contentRange}ETag: \"preview-v1\"\r\nAccept-Ranges: bytes\r\nConnection: close\r\n\r\n"), stop.Token);
                    if (request[0] == "HEAD") return;
                    await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous);
                    file.Position = start;
                    var buffer = new byte[64 * 1024];
                    while (length > 0)
                    {
                        var count = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length)), stop.Token);
                        if (count == 0) throw new EndOfStreamException();
                        await stream.WriteAsync(buffer.AsMemory(0, count), stop.Token);
                        Interlocked.Add(ref bytesSent, count); length -= count;
                    }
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
