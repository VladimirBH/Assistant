using System.Text.Json;

namespace Assistant;

public interface ISyncDisk
{
    Task<IReadOnlyList<RemoteItem>?> List(string folder, CancellationToken ct);
    Task CreateFolder(string folder, CancellationToken ct);
    Task<byte[]> Download(string path, CancellationToken ct);
    Task Upload(string path, byte[] bytes, CancellationToken ct);
}

public record RemoteItem(string Name, bool Directory, string? Tag);

// Serialized only through IPlatform's protected local storage. Old OAuth values
// remain raw tokens, so upgrading does not require the user to sign in again.
public sealed class DiskConnection
{
    const string DavPrefix = "WebDAV/1\n";
    public const string DefaultFolder = "/Assistant-v1";
    public string? Login { get; }
    public string? Folder { get; }
    public bool IsWebDav => Login != null;
    readonly string secret;

    DiskConnection(string secret, string? login = null, string? folder = null)
    {
        this.secret = secret;
        Login = login;
        Folder = folder;
    }

    public static DiskConnection OAuth(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Any(c => c < 33 || c > 126))
            throw new InvalidDataException("Проверьте OAuth-токен.");
        return new(token);
    }

    public static DiskConnection WebDav(string login, string password, string folder)
    {
        login = login.Trim();
        password = password.Trim();
        if (login.Length == 0 || login.Any(c => c == ':' || char.IsControl(c) || char.IsWhiteSpace(c)))
            throw new InvalidDataException("Укажите логин Яндекса без пробелов.");
        if (password.Length == 0 || password.Any(char.IsControl))
            throw new InvalidDataException("Введите пароль приложения «Файлы WebDAV».");
        folder = folder.Trim().Trim('/');
        if (folder.Length > 1024 || folder.Split('/').Any(s => string.IsNullOrWhiteSpace(s) ||
                s != s.Trim() || s is "." or ".." || s.Any(c => char.IsControl(c) || c is ':' or '\\' or '?' or '#')))
            throw new InvalidDataException("Укажите путь к папке на Диске, например /Assistant-v1.");
        return new(password, login, "/" + folder);
    }

    public ISyncDisk Create(HttpClient http) => IsWebDav
        ? new YandexWebDav(Login!, secret, Folder!, http)
        : new Disk(secret, http);

    public string Pack() => IsWebDav
        ? DavPrefix + JsonSerializer.Serialize(new[] { Login, secret, Folder })
        : secret;

    public static DiskConnection? Unpack(string? value)
    {
        if (value == null) return null;
        if (!value.StartsWith(DavPrefix, StringComparison.Ordinal)) return OAuth(value);
        return JsonSerializer.Deserialize<string[]>(value[DavPrefix.Length..]) is [string user, string pass, string path]
            ? WebDav(user, pass, path) : throw new InvalidDataException("Повреждены параметры WebDAV.");
    }
}
