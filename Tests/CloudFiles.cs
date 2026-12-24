using Assistant;
using System.Net;
using System.Text;
using System.Text.Json;

internal sealed class CloudFiles
{
    internal readonly Dictionary<string, byte[]> Files = [];
    internal readonly HashSet<string> Folders = [];
    internal readonly List<string> Writes = [], Reads = [];
    internal string? FailPath;
    internal IEnumerable<RemoteItem> List(string path)
    {
        var prefix = path.Length == 0 ? "" : path + "/";
        bool Child(string key) => key.StartsWith(prefix) && key.Length > prefix.Length && !key[prefix.Length..].Contains('/');
        return Folders.Where(Child).Select(f => new RemoteItem(f[prefix.Length..], true, null))
            .Concat(Files.Keys.Where(Child).Select(f => new RemoteItem(f[prefix.Length..], false,
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Files[f])))));
    }

    internal async Task<HttpResponseMessage> FileRequest(HttpRequestMessage req, string path, bool fail, CancellationToken ct)
    {
        if (req.Method == HttpMethod.Get)
        {
            Reads.Add(path);
            return Files.TryGetValue(path, out var data) ?
                new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) } : new(HttpStatusCode.NotFound);
        }
        if (req.Method != HttpMethod.Put) throw new Exception("Метод");
        if (fail || path == FailPath) return new(HttpStatusCode.InsufficientStorage);
        if (!Folders.Contains(path[..path.LastIndexOf('/')])) throw new Exception("Не создан каталог " + path);
        var body = await req.Content!.ReadAsByteArrayAsync(ct);
        if (Encoding.UTF8.GetString(body).Contains("app-demo")) throw new Exception("В файл попал пароль");
        Writes.Add(path);
        Files[path] = body;
        return new(HttpStatusCode.Created);
    }
}

sealed class DiskStub : HttpMessageHandler
{
    public bool FailUpload { get; set; }
    internal readonly CloudFiles Store = new();
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var url = req.RequestUri!;
        if (url.Host == "storage.test")
        {
            if (req.Headers.Authorization != null) throw new Exception("OAuth sent to storage");
            return await Store.FileRequest(req, Uri.UnescapeDataString(url.AbsolutePath[1..]), FailUpload, ct);
        }
        if (req.Headers.Authorization?.ToString() != "OAuth test") throw new Exception("Missing token");
        var raw = Uri.UnescapeDataString(url.Query.Split('&')[0]);
        const string prefix = "?path=app:/Assistant-v1";
        if (!raw.StartsWith(prefix)) throw new Exception("Путь REST");
        var path = raw[prefix.Length..].TrimStart('/');
        if (req.Method == HttpMethod.Put)
            return new(Store.Folders.Add(path) ? HttpStatusCode.Created : HttpStatusCode.Conflict);
        if (url.AbsolutePath.EndsWith("/resources") && !Store.Folders.Contains(path))
            return new(HttpStatusCode.NotFound);
        var items = Store.List(path).Select(x => new {name=x.Name, type=x.Directory ? "dir" : "file", sha256=x.Tag}).ToArray();
        object response = url.AbsolutePath.EndsWith("/resources")
            ? new { _embedded = new { total = items.Length, items } }
            : new { href = "https://storage.test/" + path };
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(response)) };
    }
}
