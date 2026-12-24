using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;

namespace Assistant;

public sealed class SignInException(string message) : Exception(message);

public sealed class YandexOAuth(HttpClient http, Action<Uri> openBrowser)
{
    public const string Redirect = "http://127.0.0.1:43821/oauth/callback";
    public const string Scope = "cloud_api:disk.app_folder";
    public const string Registration = "https://oauth.yandex.ru/client/new/id/";
    static readonly Uri Callback = new(Redirect);

    public static bool ValidId(string? value) => value is { Length: 32 } && value.All(char.IsAsciiHexDigit);
    static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async Task<string> SignIn(string clientId, CancellationToken ct)
    {
        if (!ValidId(clientId)) throw new SignInException("Проверьте Client ID в настройках.");
        ct.ThrowIfCancellationRequested();
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var authorize = new Uri("https://oauth.yandex.ru/authorize?response_type=code" +
            $"&client_id={clientId}&redirect_uri={Uri.EscapeDataString(Redirect)}" +
            $"&scope={Uri.EscapeDataString(Scope)}&state={state}&force_confirm=yes" +
            $"&code_challenge={challenge}&code_challenge_method=S256");

        string code;
        using (var listener = new TcpListener(IPAddress.Loopback, Callback.Port))
        {
            try { listener.Start(8); }
            catch (SocketException)
            {
                throw new SignInException($"Не удалось открыть локальный порт {Callback.Port}. Завершите другой вход и повторите.");
            }
            try { openBrowser(authorize); }
            catch { throw new SignInException("Не удалось открыть браузер. Проверьте браузер по умолчанию."); }
            code = await Receive(listener, state, ct).ConfigureAwait(false);
        }

        using var form = new FormUrlEncodedContent(new Dictionary<string, string> {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId,
            ["code"] = code, ["code_verifier"] = verifier
        });
        using var response = await http.PostAsync("https://oauth.yandex.ru/token", form, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new SignInException("Яндекс не принял код входа. Проверьте Client ID и начните вход заново.");
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
        if (!json.RootElement.TryGetProperty("access_token", out var value) ||
            value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } token ||
            token.Any(c => c < 33 || c > 126))
            throw new SignInException("От Яндекса не получен токен. Повторите вход.");
        return token;
    }

    // Only listen on loopback during this attempt. Browsers can open speculative
    // sockets before sending the actual redirect, so each read has its own deadline.
    static async Task<string> Receive(TcpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            string? code = null;
            bool denied = false;
            try
            {
                using var stream = client.GetStream();
                var request = await ReadHeader(stream, deadline.Token).ConfigureAwait(false);
                var query = Parse(request, state);
                code = query.Code;
                denied = query.Denied;
                var text = denied ? "Вход отменён. Вернитесь в Assistant."
                    : code != null ? "Ответ получен. Вернитесь в Assistant, чтобы проверить подключение."
                    : "Этот запрос не относится к текущему входу. Начните вход в Assistant.";
                var html = "<!doctype html><html lang=ru><meta charset=utf-8>" +
                    "<meta name=viewport content='width=device-width,initial-scale=1'><title>Assistant</title>" +
                    "<style>body{font:18px/1.5 system-ui;margin:12vh auto;padding:24px;max-width:480px;color:#25263c}" +
                    "h1{color:#6151d6}</style><h1>Assistant</h1><p>" + text + "</p></html>";
                var status = code != null || denied ? "200 OK" : "400 Bad Request";
                var header = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\n" +
                    "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n" +
                    "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'\r\n" +
                    $"Content-Length: {Encoding.UTF8.GetByteCount(html)}\r\n\r\n";
                await stream.WriteAsync(Encoding.UTF8.GetBytes(header + html), deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (IOException) { /* A closed browser tab must not invalidate an accepted code. */ }
            ct.ThrowIfCancellationRequested();
            if (denied) throw new SignInException("Вход отклонён. Доступ к Диску не предоставлен.");
            if (code != null) return code;
        }
    }

    static async Task<string> ReadHeader(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16384];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(length), ct).ConfigureAwait(false);
            if (read == 0) break;
            length += read;
            var end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end >= 0) return Encoding.ASCII.GetString(buffer, 0, end);
        }
        return "";
    }

    static (string? Code, bool Denied) Parse(string request, string state)
    {
        var lines = request.Split("\r\n");
        var parts = lines[0].Split(' ');
        if (parts.Length != 3 || parts[0] != "GET" || !parts[1].StartsWith(Callback.AbsolutePath + "?", StringComparison.Ordinal))
            return default;
        var hosts = lines.Skip(1).Where(x => x.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (hosts.Length != 1 || hosts[0][5..].Trim() != Callback.Authority) return default;
        var query = HttpUtility.ParseQueryString(parts[1][(Callback.AbsolutePath.Length + 1)..]);
        if (query["state"] != state) return default;
        if (query["error"] != null) return (null, true);
        return query.GetValues("code") is [string code] && !string.IsNullOrWhiteSpace(code) ? (code, false) : default;
    }
}
