using System.Net;
using System.Security.Cryptography;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Elcano.Core;

internal static class ObjectTransferChecks
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ConnectionProfile Profile = new() { Name = "Pruebas", Endpoint = "http://127.0.0.1:1", AccessKey = "test", SecretKey = "test-secret" };
    private static ObjectEntry File(string key) => new(key, key.Split('/')[^1], false, 1, null);
    private static ObjectEntry Folder(string key) => new(key, key.TrimEnd('/').Split('/')[^1], true, 0, null);
    private static void Check(bool value, string text) { if (!value) throw new InvalidOperationException(text); Console.WriteLine("PASS " + text); }
    private sealed class Inline<T>(Action<T> report) : IProgress<T> { public void Report(T value) => report(value); }
    public static async Task RunAsync()
    {
        foreach (var (source, destination) in new[] { (Folder("a/"), ""), (Folder("a/"), "a/sub/"), (Folder("a/a/"), ""), (File("x.txt"), "") })
        {
            try { ObjectTransferService.ValidateDestination("demo", [source], "demo", destination); throw new Exception("Se permitió un destino solapado"); }
            catch (ArgumentException) { Check(true, "Copiar/mover rechaza el mismo destino y carpetas solapadas"); }
        }
        ObjectTransferService.ValidateDestination("demo", [Folder("a/")], "otro", "a/");
        Check(ObjectTransferService.NormalizePrefix("área/nueva") == "área/nueva/" && ObjectTransferService.NormalizePrefix("") == "", "Destino conserva Unicode y admite la raíz");
        try { ObjectTransferService.ValidateDestination("demo", [File("x.txt")], "otro", new string('ñ', 512) + "/"); throw new Exception("Se permitió una clave larga"); }
        catch (ArgumentException) { Check(true, "Destino valida el límite S3 en bytes UTF-8"); }

        var many = new Store();
        for (var i = 0; i < 1003; i++) many.Put("demo", $"árbol/sub/{i:D4} a+%?#.txt", "dato " + i);
        many.Put("demo", "árbol/", ""); many.Put("demo", "árbol/vacía/", ""); many.Put("demo", "árbol-extra/no.txt", "conservar");
        var service = many.Service();
        using (var plan = await service.PrepareAsync(Profile, "demo", [Folder("árbol/")], "otro", "destino/", false, null, None))
        {
            Check(plan.Objects == 1005 && plan.Files == 1003 && many.ListCalls == 2, "Copia inventaría más de mil objetos y marcadores de carpetas vacías");
            try { await service.ExecuteAsync(Profile with { Id = Guid.NewGuid() }, plan, true, null, None); throw new Exception("Plan de otra conexión aceptado"); }
            catch (ArgumentException) { Check(many.Copies == 0, "El plan de transferencia queda ligado a su conexión"); }
            var result = await service.ExecuteAsync(Profile, plan, false, null, None);
            Check(result.Copied == 1005 && result.Moved == 0 && many.Data.Keys.Count(key => key.Bucket == "demo") == 1006, "Copiar una carpeta completa conserva todos los originales");
            Check(many.Data.ContainsKey(("otro", "destino/árbol/vacía/")) && many.Data.ContainsKey(("otro", "destino/árbol/sub/0000 a+%?#.txt")) && !many.Data.ContainsKey(("otro", "destino/árbol-extra/no.txt")),
                "La copia conserva estructura, Unicode, signos y carpetas vacías sin incluir prefijos vecinos");
        }
        var conflict = new Store(); conflict.Put("demo", "a/uno", "uno"); conflict.Put("demo", "a/dos", "dos"); conflict.Put("otro", "a/uno", "anterior");
        service = conflict.Service();
        try { using var plan = await service.PrepareAsync(Profile, "demo", [Folder("a/")], "otro", "", false, null, None); throw new Exception("Conflicto no detectado"); }
        catch (ObjectTransferException) { Check(conflict.Copies == 0 && conflict.Deletes == 0 && conflict.Data[("otro", "a/uno")].Payload == "anterior", "Un conflicto se detecta antes de cualquier copia o eliminación"); }
        using (var plan = await service.PrepareAsync(Profile, "demo", [Folder("a/")], "otro", "", true, null, None))
        {
            Check(plan.Replacements == 1, "El inventario cuenta los reemplazos que requieren confirmación");
            await service.ExecuteAsync(Profile, plan, false, null, None);
            Check(conflict.Data[("otro", "a/uno")].Payload == "uno", "Solo se reemplaza cuando se ha elegido explícitamente");
        }

        var moving = new Store(); moving.Put("demo", "a/uno", "uno"); moving.Put("demo", "a/dos", "dos"); moving.Put("demo", "libre.txt", "fuera");
        service = moving.Service();
        using (var plan = await service.PrepareAsync(Profile, "demo", [Folder("a/"), File("libre.txt")], "demo", "salida/", false, null, None))
        {
            moving.AfterCopy = (_, _) => { if (moving.Copies == 3) moving.Put("demo", "a/nuevo", "nuevo"); };
            var result = await service.ExecuteAsync(Profile, plan, true, null, None);
            Check(result.Moved == 3 && moving.Events.LastIndexOf("copy") < moving.Events.IndexOf("delete"), "Mover verifica todas las copias antes de la primera eliminación");
            Check(moving.Data.ContainsKey(("demo", "salida/libre.txt")) && moving.Data.ContainsKey(("demo", "salida/a/uno")) && moving.Data.ContainsKey(("demo", "a/nuevo")) && !moving.Data.ContainsKey(("demo", "a/uno")),
                "Mover selección mixta no elimina archivos añadidos después del inventario");
        }

        foreach (var phase in new[] { "Copiando", "Retirando originales" })
        {
            var cancelled = new Store(); cancelled.Put("demo", "a/uno", "1"); cancelled.Put("demo", "a/dos", "2"); service = cancelled.Service();
            using var plan = await service.PrepareAsync(Profile, "demo", [Folder("a/")], "otro", "", false, null, None);
            using var stop = new CancellationTokenSource();
            try { await service.ExecuteAsync(Profile, plan, true, new Inline<ObjectTransferProgress>(p => { if (p.Phase == phase && p.Completed == 1) stop.Cancel(); }), stop.Token); throw new Exception("Cancelación ignorada"); }
            catch (ObjectTransferCanceledException e)
            {
                Check(cancelled.Deletes == (phase == "Copiando" ? 0 : 1) && e.Message.Contains("originales"), "Cancelar conserva las copias completadas y detalla las eliminaciones: " + phase);
            }
        }

        var failure = new Store { FailCopyAt = 2 }; failure.Put("demo", "a/uno", "1"); failure.Put("demo", "a/dos", "2"); service = failure.Service();
        using (var plan = await service.PrepareAsync(Profile, "demo", [Folder("a/")], "otro", "", false, null, None))
        {
            try { await service.ExecuteAsync(Profile, plan, true, null, None); throw new Exception("Fallo de copia ignorado"); }
            catch (ObjectTransferException e) { Check(failure.Deletes == 0 && failure.Data.Keys.Count(k => k.Bucket == "demo") == 2 && e.Message.Contains("1 copias verificadas"), "Si falla una copia, no se inicia la eliminación de originales"); }
        }
        foreach (var beforeCopy in new[] { true, false })
        {
            var changed = new Store(); changed.Put("demo", "x.txt", "original"); service = changed.Service();
            using var plan = await service.PrepareAsync(Profile, "demo", [File("x.txt")], "otro", "", false, null, None);
            if (beforeCopy) changed.Put("demo", "x.txt", "modificado"); else changed.AfterCopy = (_, _) => changed.Put("demo", "x.txt", "modificado");
            try { await service.ExecuteAsync(Profile, plan, true, null, None); throw new Exception("Cambio del origen ignorado"); }
            catch (ObjectTransferException) { Check(changed.Deletes == 0 && changed.Data[("demo", "x.txt")].Payload == "modificado", "Un origen modificado se conserva: " + (beforeCopy ? "antes de copiar" : "antes de eliminar")); }
        }
        var versioned = new Store { Versioned = true }; versioned.Put("demo", "x.txt", "igual"); service = versioned.Service();
        using (var plan = await service.PrepareAsync(Profile, "demo", [File("x.txt")], "otro", "", false, null, None))
        {
            versioned.AfterCopy = (_, _) => versioned.Put("demo", "x.txt", "igual");
            try { await service.ExecuteAsync(Profile, plan, true, null, None); throw new Exception("Versión nueva ignorada"); }
            catch (ObjectTransferException) { Check(versioned.Deletes == 0, "Mover conserva una versión nueva del origen aunque tenga el mismo ETag"); }
        }
        var race = new Store(); race.Put("demo", "x.txt", "origen"); service = race.Service();
        using (var plan = await service.PrepareAsync(Profile, "demo", [File("x.txt")], "otro", "", false, null, None))
        {
            race.Put("otro", "x.txt", "concurrente");
            try { await service.ExecuteAsync(Profile, plan, true, null, None); throw new Exception("Cambio del destino ignorado"); }
            catch (ObjectTransferException) { Check(race.Copies == 0 && race.Deletes == 0 && race.Data[("otro", "x.txt")].Payload == "concurrente", "Un destino creado después del inventario no se sobrescribe"); }
        }
        var changedTarget = new Store(); changedTarget.Put("demo", "x.txt", "origen"); service = changedTarget.Service();
        using (var plan = await service.PrepareAsync(Profile, "demo", [File("x.txt")], "otro", "", false, null, None))
        {
            changedTarget.AfterCopy = (_, key) => changedTarget.Put("otro", key, "modificado");
            try { await service.ExecuteAsync(Profile, plan, true, null, None); throw new Exception("Destino no verificado"); }
            catch (ObjectTransferException) { Check(changedTarget.Deletes == 0, "No se retira el origen si no se puede verificar su copia"); }
        }
        await CheckMultipartAsync(false);
        await CheckMultipartAsync(true);
    }
    private static async Task CheckMultipartAsync(bool cancel)
    {
        var store = new Store(); var source = store.Put("demo", "grande.parquet", "datos", 14L * 1024 * 1024);
        source.Metadata["x-amz-meta-origen"] = "México"; source.Headers["Content-Encoding"] = "gzip"; source.Tags.Add(new Tag { Key = "clase", Value = "prueba" });
        var service = store.Service(0, 5L * 1024 * 1024);
        using var plan = await service.PrepareAsync(Profile, "demo", [File("grande.parquet")], "otro", "", false, null, None);
        using var stop = new CancellationTokenSource();
        var progress = new Inline<ObjectTransferProgress>(p => { if (cancel && p.Bytes > 0) stop.Cancel(); });
        try { await service.ExecuteAsync(Profile, plan, false, progress, stop.Token); if (cancel) throw new Exception("Multipart ignoró la cancelación"); }
        catch (ObjectTransferCanceledException) when (cancel) { }
        if (cancel)
        {
            Check(store.Aborts == 1 && store.Uploads.Count == 0 && !store.Data.ContainsKey(("otro", "grande.parquet")) && store.Deletes == 0, "Cancelar multipart aborta la carga con un token independiente y conserva el origen");
            return;
        }
        var destination = store.Data[("otro", "grande.parquet")];
        Check(store.Parts.SequenceEqual(new[] { (0L, 5L * 1024 * 1024 - 1), (5L * 1024 * 1024, 10L * 1024 * 1024 - 1), (10L * 1024 * 1024, 14L * 1024 * 1024 - 1) }), "Multipart copia rangos consecutivos sin descargar el contenido");
        Check(destination.Size == source.Size && destination.Metadata["x-amz-meta-origen"] == "México" && destination.Headers["Content-Encoding"] == "gzip" && destination.Tags.Single().Value == "prueba", "Multipart conserva tamaño, metadatos HTTP, metadatos de usuario y etiquetas");
    }

    private sealed class Item(string payload, long size, string etag, string? version)
    {
        public string Payload { get; } = payload;
        public long Size { get; } = size;
        public string ETag { get; } = etag;
        public string? Version { get; } = version;
        public Dictionary<string, string> Metadata { get; } = [];
        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase) { ["Content-Type"] = "application/octet-stream" };
        public List<Tag> Tags { get; } = [];
    }
    private sealed class Upload(InitiateMultipartUploadRequest request)
    {
        public InitiateMultipartUploadRequest Request { get; } = request;
        public Item? Source { get; set; }
        public long Bytes { get; set; }
        public int Count { get; set; }
    }
    private sealed class Store
    {
        public Dictionary<(string Bucket, string Key), Item> Data { get; } = [];
        public Dictionary<string, Upload> Uploads { get; } = [];
        public List<(long, long)> Parts { get; } = [];
        public List<string> Events { get; } = [];
        public int Copies, Deletes, Aborts, ListCalls, FailCopyAt;
        public bool Versioned;
        private int nextVersion;
        public Action<string, string>? AfterCopy;
        public ObjectTransferService Service(long threshold = 512L * 1024 * 1024, long partSize = 64L * 1024 * 1024) => new(_ => new Client(this), threshold, partSize);
        public Item Put(string bucket, string key, string payload, long? size = null)
        {
            var value = new Item(payload, size ?? Encoding.UTF8.GetByteCount(payload), '"' + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))) + '"', Versioned ? (++nextVersion).ToString() : null);
            Data[(bucket, key)] = value; return value;
        }
        public static AmazonS3Exception Error(HttpStatusCode status) => new("simulado") { StatusCode = status, ErrorCode = status.ToString() };
        public static void Conditions(string? ifNoneMatch, string? ifMatch, Item? destination)
        {
            if (ifNoneMatch == "*" && destination is not null || ifMatch is not null && destination?.ETag != ifMatch) throw Error(HttpStatusCode.PreconditionFailed);
        }
        private sealed class Client(Store store) : AmazonS3Client(new BasicAWSCredentials("test", "test"), new AmazonS3Config { ServiceURL = "http://127.0.0.1:1", ForcePathStyle = true, AuthenticationRegion = "us-east-1", MaxErrorRetry = 0 })
        {
            private Item Get(string bucket, string key) => store.Data.TryGetValue((bucket, key), out var value) ? value : throw Error(HttpStatusCode.NotFound);
            public override Task<GetObjectMetadataResponse> GetObjectMetadataAsync(GetObjectMetadataRequest request, CancellationToken token = default)
            {
                token.ThrowIfCancellationRequested(); var value = Get(request.BucketName, request.Key);
                var response = new GetObjectMetadataResponse { ETag = value.ETag, VersionId = value.Version };
                response.Headers.ContentLength = value.Size;
                foreach (var pair in value.Headers) response.Headers[pair.Key] = pair.Value;
                foreach (var pair in value.Metadata) response.Metadata.Add(pair.Key, pair.Value);
                return Task.FromResult(response);
            }
            public override Task<ListObjectsV2Response> ListObjectsV2Async(ListObjectsV2Request request, CancellationToken token = default)
            {
                token.ThrowIfCancellationRequested(); store.ListCalls++;
                var keys = store.Data.Keys.Where(k => k.Bucket == request.BucketName && k.Key.StartsWith(request.Prefix, StringComparison.Ordinal)).OrderBy(k => k.Key, StringComparer.Ordinal).ToArray();
                var offset = int.Parse(request.ContinuationToken ?? "0"); var size = request.MaxKeys ?? 1000;
                var response = new ListObjectsV2Response { S3Objects = keys.Skip(offset).Take(size).Select(k => new S3Object { Key = k.Key, Size = store.Data[k].Size, ETag = store.Data[k].ETag }).ToList(),
                    IsTruncated = offset + size < keys.Length, NextContinuationToken = offset + size < keys.Length ? (offset + size).ToString() : null };
                return Task.FromResult(response);
            }
            public override Task<CopyObjectResponse> CopyObjectAsync(CopyObjectRequest request, CancellationToken token = default)
            {
                token.ThrowIfCancellationRequested(); store.Copies++;
                if (store.FailCopyAt == store.Copies) throw Error(HttpStatusCode.Forbidden);
                var source = Get(request.SourceBucket, request.SourceKey);
                if (request.ETagToMatch != source.ETag || request.SourceVersionId is not null && request.SourceVersionId != source.Version)
                    throw new InvalidOperationException("CopyObject no condicionó la revisión del origen.");
                Conditions(request.IfNoneMatch, request.IfMatch, store.Data.GetValueOrDefault((request.DestinationBucket, request.DestinationKey)));
                var target = store.Put(request.DestinationBucket, request.DestinationKey, source.Payload, source.Size);
                foreach (var pair in source.Metadata) target.Metadata[pair.Key] = pair.Value;
                foreach (var pair in source.Headers) target.Headers[pair.Key] = pair.Value;
                target.Tags.AddRange(source.Tags); store.Events.Add("copy");
                store.AfterCopy?.Invoke(request.SourceKey, request.DestinationKey);
                return Task.FromResult(new CopyObjectResponse { ETag = target.ETag, VersionId = target.Version });
            }
            public override Task<DeleteObjectResponse> DeleteObjectAsync(DeleteObjectRequest request, CancellationToken token = default)
            {
                token.ThrowIfCancellationRequested(); var value = Get(request.BucketName, request.Key);
                if (request.IfMatch != value.ETag || request.VersionId is not null) throw Error(HttpStatusCode.PreconditionFailed);
                store.Data.Remove((request.BucketName, request.Key)); store.Deletes++; store.Events.Add("delete");
                return Task.FromResult(new DeleteObjectResponse());
            }
            public override Task<GetObjectTaggingResponse> GetObjectTaggingAsync(GetObjectTaggingRequest request, CancellationToken token = default)
            { token.ThrowIfCancellationRequested(); return Task.FromResult(new GetObjectTaggingResponse { Tagging = Get(request.BucketName, request.Key).Tags }); }
            public override Task<InitiateMultipartUploadResponse> InitiateMultipartUploadAsync(InitiateMultipartUploadRequest request, CancellationToken token = default)
            {
                token.ThrowIfCancellationRequested(); var id = Guid.NewGuid().ToString("N"); store.Uploads[id] = new(request);
                return Task.FromResult(new InitiateMultipartUploadResponse { UploadId = id });
            }
            public override Task<CopyPartResponse> CopyPartAsync(CopyPartRequest request, CancellationToken token = default)
            {
                token.ThrowIfCancellationRequested(); var source = Get(request.SourceBucket, request.SourceKey);
                if (request.ETagToMatch?.Single() != source.ETag) throw Error(HttpStatusCode.PreconditionFailed);
                var upload = store.Uploads[request.UploadId]; upload.Source = source; upload.Bytes += request.LastByte!.Value - request.FirstByte!.Value + 1; upload.Count++;
                store.Parts.Add((request.FirstByte.Value, request.LastByte.Value)); return Task.FromResult(new CopyPartResponse { ETag = '"' + request.PartNumber.ToString() + '"', PartNumber = request.PartNumber });
            }
            public override Task<CompleteMultipartUploadResponse> CompleteMultipartUploadAsync(CompleteMultipartUploadRequest request, CancellationToken token = default)
            {
                token.ThrowIfCancellationRequested(); var upload = store.Uploads[request.UploadId];
                Conditions(request.IfNoneMatch, request.IfMatch, store.Data.GetValueOrDefault((request.BucketName, request.Key)));
                var value = store.Put(request.BucketName, request.Key, upload.Source!.Payload, upload.Bytes);
                foreach (var key in upload.Request.Metadata.Keys) value.Metadata[key] = upload.Request.Metadata[key];
                foreach (var header in new[] { "Content-Type", "Content-Encoding", "Content-Disposition", "Content-Language", "Expires", "Cache-Control" })
                    if (!string.IsNullOrEmpty(upload.Request.Headers[header])) value.Headers[header] = upload.Request.Headers[header];
                value.Tags.AddRange(upload.Request.TagSet ?? []); store.Uploads.Remove(request.UploadId); store.Events.Add("copy");
                return Task.FromResult(new CompleteMultipartUploadResponse { ETag = value.ETag, VersionId = value.Version });
            }
            public override Task<AbortMultipartUploadResponse> AbortMultipartUploadAsync(AbortMultipartUploadRequest request, CancellationToken token = default)
            { token.ThrowIfCancellationRequested(); store.Uploads.Remove(request.UploadId); store.Aborts++; return Task.FromResult(new AbortMultipartUploadResponse()); }
        }
    }
}
