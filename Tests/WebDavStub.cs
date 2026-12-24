using System.Net;
using System.Text;
using System.Xml.Linq;
using Assistant;

internal sealed class WebDavStub(string folder = WebDavStub.Path) : HttpMessageHandler
{
    internal const string Path = "/Мои записи/Assistant-v1";
    internal bool Deny, FailUpload, InvalidXml, DuplicateCreate;
    internal bool Exists => Store.Folders.Contains("");
    internal int Creates;
    internal readonly CloudFiles Store = new();
    internal int Uploads => Store.Writes.Count;
    internal int Downloads => Store.Reads.Count;
    static readonly XNamespace D = "DAV:";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var url = req.RequestUri!;
        if (url.GetLeftPart(UriPartial.Authority) != "https://webdav.yandex.ru" ||
            req.Headers.Authorization?.ToString() != "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("demo:app-demo")))
            throw new Exception("Адрес или заголовок WebDAV");
        if (Deny) return new(HttpStatusCode.Unauthorized);
        var path = Uri.UnescapeDataString(url.AbsolutePath);
        var root = folder + "/";
        var sub = path.StartsWith(root) ? path[root.Length..].TrimEnd('/') : null;
        if (req.Method.Method == "PROPFIND")
        {
            if (path != folder[..(folder.LastIndexOf('/') + 1)] && (sub == null || !Store.Folders.Contains(sub)))
                return new(HttpStatusCode.NotFound);
            var depth = req.Headers.GetValues("Depth").Single();
            if (depth is not ("0" or "1") ||
                XDocument.Parse(await req.Content!.ReadAsStringAsync(ct)).Root?.Name != D + "propfind")
                throw new Exception("Ошибочные параметры PROPFIND");
            XElement Item(string href, bool folder = false, string? tag = null) => new(D + "response", new XElement(D + "href", href),
                new XElement(D + "propstat", new XElement(D + "prop", new XElement(D + "resourcetype",
                    folder ? new XElement(D + "collection") : null), new XElement(D + "getetag", tag)), new XElement(D + "status", "HTTP/1.1 200 OK")));
            var listing = new XElement(D + "multistatus", Item(url.AbsolutePath, true));
            if (depth == "1")
            {
                listing.Add(Item(url.AbsolutePath + "readme.md"));
                listing.Add(Item("https://external.invalid" + url.AbsolutePath + $"{Guid.NewGuid():N}.json"));
                listing.Add(Item(url.AbsolutePath + "other/" + $"{Guid.NewGuid():N}.json"));
                foreach (var entry in Store.List(sub!))
                    listing.Add(Item(url.AbsoluteUri + Uri.EscapeDataString(entry.Name) + (entry.Directory ? "/" : ""), entry.Directory, entry.Tag));
            }
            return new(HttpStatusCode.MultiStatus) { Content = new StringContent(InvalidXml ? "<broken>" : listing.ToString()) };
        }
        if (req.Method.Method == "MKCOL" && sub != null)
        {
            Creates++;
            Store.Folders.Add(sub);
            return new(DuplicateCreate ? HttpStatusCode.MethodNotAllowed : HttpStatusCode.Created);
        }
        if (!path.StartsWith(root) || !Exists) throw new Exception("Путь WebDAV");
        return await Store.FileRequest(req, sub!, FailUpload, ct);
    }
}
