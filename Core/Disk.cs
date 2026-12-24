using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Assistant;

public sealed class Disk(string token, HttpClient http) : ISyncDisk
{
    const string Root = "app:/Assistant-v1";
    const string Api = "https://cloud-api.yandex.net/v1/disk/resources";
    static string PathArg(string path) => "?path=" + Uri.EscapeDataString(path);

    async Task<HttpResponseMessage> Request(HttpMethod method, string query, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, Api + query);
        request.Headers.Authorization = new AuthenticationHeaderValue("OAuth", token);
        var response = await http.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            throw new UnauthorizedAccessException("Проверьте токен и право доступа к папке приложения.");
        }
        return response;
    }

    async Task<JsonElement> Get(string query, CancellationToken ct)
    {
        using var res = await Request(HttpMethod.Get, query, ct);
        res.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<JsonElement>(await res.Content.ReadAsByteArrayAsync(ct));
    }

    async Task<Uri> Link(string query, CancellationToken ct)
    {
        var result = await Get(query, ct);
        var uri = new Uri(result.GetProperty("href").GetString()!);
        if (uri.Scheme != "https") throw new InvalidDataException("Некорректная ссылка Диска.");
        return uri;
    }

    static string PathTo(string relative) => PathArg(relative == "" ? Root : Root + "/" + relative);

    public async Task CreateFolder(string folder, CancellationToken ct)
    {
        using var result = await Request(HttpMethod.Put, PathTo(folder), ct);
        if (result.StatusCode != HttpStatusCode.Conflict) result.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyList<RemoteItem>?> List(string folder, CancellationToken ct)
    {
        List<RemoteItem> result = [];
        for (int offset = 0; ; )
        {
            using var response = await Request(HttpMethod.Get, PathTo(folder) + "&limit=100&offset=" + offset, ct);
            if (response.StatusCode == HttpStatusCode.NotFound && offset == 0) return null;
            response.EnsureSuccessStatusCode();
            var data = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(ct));
            var page = data.GetProperty("_embedded");
            var items = page.GetProperty("items");
            foreach (var item in items.EnumerateArray())
            {
                var name = item.GetProperty("name").GetString()!;
                if (string.IsNullOrEmpty(name) || name.Contains('/')) continue;
                string? tag = item.TryGetProperty("sha256", out var sha) ? sha.GetString() : null;
                if (string.IsNullOrEmpty(tag) && item.TryGetProperty("md5", out var md5)) tag = md5.GetString();
                result.Add(new(name, item.GetProperty("type").GetString() == "dir", tag));
            }
            offset += items.GetArrayLength();
            if (offset >= page.GetProperty("total").GetInt32()) break;
            if (items.GetArrayLength() == 0) throw new InvalidDataException("Неполный список файлов.");
        }
        return result;
    }

    public async Task<byte[]> Download(string path, CancellationToken ct)
    {
        var url = await Link("/download" + PathTo(path), ct);
        return await http.GetByteArrayAsync(url, ct);
    }

    public async Task Upload(string path, byte[] bytes, CancellationToken ct)
    {
        var url = await Link("/upload" + PathTo(path) + "&overwrite=true", ct);
        using var body = new ByteArrayContent(bytes);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var result = await http.PutAsync(url, body, ct);
        result.EnsureSuccessStatusCode();
    }
}
