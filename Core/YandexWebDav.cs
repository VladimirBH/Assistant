using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Assistant;

public sealed class YandexWebDav : ISyncDisk
{
    const string Origin = "https://webdav.yandex.ru";
    const string Properties = """<?xml version="1.0" encoding="utf-8"?><d:propfind xmlns:d="DAV:"><d:prop><d:resourcetype/><d:getetag/></d:prop></d:propfind>""";
    static readonly XNamespace Dav = "DAV:";
    static readonly HttpMethod PropFind = new("PROPFIND"), MkCol = new("MKCOL");
    readonly HttpClient http;
    readonly AuthenticationHeaderValue auth;
    readonly Uri directory;

    internal YandexWebDav(string login, string password, string folder, HttpClient http)
    {
        this.http = http;
        auth = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{login}:{password}")));
        directory = new Uri(Origin + string.Join("/", folder.Split('/').Select(Uri.EscapeDataString)) + "/");
    }

    async Task<HttpResponseMessage> Send(HttpMethod method, Uri uri, CancellationToken ct, int depth = 0, byte[]? body = null)
    {
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = auth;
        if (method == PropFind)
        {
            request.Headers.Add("Depth", depth == 0 ? "0" : "1");
            request.Content = new StringContent(Properties, Encoding.UTF8, "application/xml");
        }
        if (body != null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new("application/json");
            request.Headers.ExpectContinue = true;
        }

        var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        var problem = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Проверьте логин и пароль приложения «Файлы WebDAV».",
            HttpStatusCode.Forbidden or HttpStatusCode.PaymentRequired => "Нет доступа. Проверьте разрешения и поддержку WebDAV в тарифе Яндекс 360.",
            HttpStatusCode.InsufficientStorage => "На Яндекс Диске не хватает свободного места.",
            HttpStatusCode.TooManyRequests => "Яндекс временно ограничил запросы. Повторите позже.",
            HttpStatusCode.Conflict when method == MkCol => "Не удалось создать папку. Проверьте родительский каталог.",
            _ => null
        };
        if (problem == null) return response;
        response.Dispose();
        throw new InvalidDataException(problem);
    }

    // Only locally constructed paths are used for HTTP requests. Never forward the
    // app password to an address from a remote listing or HTTP redirect.
    static IReadOnlyList<RemoteItem> Listing(byte[] bytes, Uri folder)
    {
        using var source = new MemoryStream(bytes);
        using var reader = XmlReader.Create(source, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8_000_000
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != Dav + "multistatus") throw new InvalidDataException("Некорректный ответ WebDAV.");
        var items = new List<RemoteItem>();
        var path = Uri.UnescapeDataString(folder.AbsolutePath);
        bool foundFolder = false;
        foreach (var response in root.Elements(Dav + "response"))
        {
            var href = response.Element(Dav + "href")?.Value;
            if (string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(folder, href, out var item) ||
                item.Scheme != folder.Scheme || item.Authority != folder.Authority || item.UserInfo.Length != 0 ||
                item.Query.Length != 0 || item.Fragment.Length != 0) continue;
            var location = Uri.UnescapeDataString(item.AbsolutePath);
            bool self = location.TrimEnd('/') == path.TrimEnd('/');
            string name = "";
            if (!self)
            {
                if (!location.StartsWith(path, StringComparison.Ordinal)) continue;
                name = location[path.Length..].TrimEnd('/');
                if (name.Length == 0 || name.Contains('/')) continue;
            }

            var type = response.Elements(Dav + "propstat")
                .Where(e => e.Element(Dav + "status")?.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    is [_, "200", ..])
                .Select(p => p.Element(Dav + "prop")?.Element(Dav + "resourcetype"))
                .FirstOrDefault(t => t != null);
            if (type == null) throw new InvalidDataException("WebDAV вернул неполные сведения о папке.");
            bool isFolder = type.Element(Dav + "collection") != null;
            if (self) foundFolder = isFolder;
            else items.Add(new(name, isFolder, type.Parent?.Element(Dav + "getetag")?.Value));
        }
        if (!foundFolder) throw new InvalidDataException("Проверьте путь. WebDAV не подтвердил, что это папка.");
        return items;
    }

    async Task<IReadOnlyList<RemoteItem>?> Find(Uri folder, int depth, CancellationToken ct)
    {
        using var res = await Send(PropFind, folder, ct, depth).ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();
        if (res.StatusCode != HttpStatusCode.MultiStatus)
            throw new InvalidDataException("Не удалось получить список файлов WebDAV.");
        try { return Listing(await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), folder); }
        catch (XmlException) { throw new InvalidDataException("Ошибка чтения ответа WebDAV."); }
    }

    public async Task<string> Check(CancellationToken ct)
    {
        if (await Find(directory, 0, ct) != null) return "Доступ на чтение подтверждён. Записи не отправлялись.";
        if (await Find(new Uri(directory, "../"), 0, ct) == null)
            throw new InvalidDataException("Родительская папка не найдена. Проверьте путь.");
        return "Вход выполнен. При подключении Assistant создаст папку.";
    }

    Uri Child(string path, bool folder = false)
    {
        if (path == "") return directory;
        var parts = path.Split('/');
        if (parts.Any(p => p is "" or "." or ".." || p.Contains('\\')))
            throw new InvalidDataException("Недопустимый путь WebDAV.");
        return new Uri(directory, string.Join("/", parts.Select(Uri.EscapeDataString)) + (folder ? "/" : ""));
    }

    public Task<IReadOnlyList<RemoteItem>?> List(string folder, CancellationToken ct) =>
        Find(Child(folder, true), 1, ct);

    public async Task CreateFolder(string folder, CancellationToken ct)
    {
        using var created = await Send(MkCol, Child(folder, true), ct);
        if (created.StatusCode != HttpStatusCode.MethodNotAllowed) created.EnsureSuccessStatusCode();
    }

    public async Task<byte[]> Download(string path, CancellationToken ct)
    {
        using var file = await Send(HttpMethod.Get, Child(path), ct);
        file.EnsureSuccessStatusCode();
        return await file.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task Upload(string path, byte[] bytes, CancellationToken ct)
    {
        using var result = await Send(HttpMethod.Put, Child(path), ct, body: bytes);
        result.EnsureSuccessStatusCode();
        if (result.StatusCode is not (HttpStatusCode.Created or HttpStatusCode.NoContent or HttpStatusCode.OK))
            throw new InvalidDataException("WebDAV не подтвердил сохранение файла.");
    }
}
