using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web;
using Assistant;

internal sealed class OAuthStub : HttpMessageHandler
{
    internal const string Id = "1234567890abcdef1234567890abcdef";
    internal Uri? Login;
    internal int Exchanges;
    internal string? Error;
    internal Uri Return(string query)
    {
        var state = HttpUtility.ParseQueryString(Login!.Query)["state"];
        return new(YandexOAuth.Redirect + "?state=" + state + "&" + query);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Exchanges++;
        var args = HttpUtility.ParseQueryString(Login!.Query);
        var form = HttpUtility.ParseQueryString(await req.Content!.ReadAsStringAsync(ct));
        string proof = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!)))
            .TrimEnd('=').Replace('+','-').Replace('/','_');
        if (req.Method != HttpMethod.Post || req.RequestUri?.AbsoluteUri != "https://oauth.yandex.ru/token"
            || req.Headers.Authorization != null || form["client_secret"] != null || form["client_id"] != Id
            || form["code"] != "1234567" || form["grant_type"] != "authorization_code"
            || Login.GetLeftPart(UriPartial.Path) != "https://oauth.yandex.ru/authorize"
            || args["client_id"] != Id || args["redirect_uri"] != YandexOAuth.Redirect || args["response_type"] != "code"
            || args["code_challenge"] != proof || args["code_challenge_method"] != "S256"
            || args["state"]?.Length < 32 || args["scope"] != YandexOAuth.Scope || args["code_verifier"] != null)
            throw new Exception(Error = "Неверные параметры авторизации");
        return new(HttpStatusCode.OK) { Content = new StringContent("{\"access_token\":\"test\"}") };
    }
}
