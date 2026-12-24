namespace Assistant.Services;

public sealed class DiskSyncService(IPlatform platform, Notebook book, YandexOAuth oauth,
    HttpClient diskClient, HttpClient webDavClient, CloudWorkspace cloud)
{
    public Task<string> SignIn(string id, CancellationToken token) => oauth.SignIn(id, token);

    public async Task<string> Check(DiskConnection credentials, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var disk = (YandexWebDav)credentials.Create(webDavClient);
        return await disk.Check(timeout.Token);
    }

    public async Task<SyncReport> Synchronize(DiskConnection key, bool connect, Func<bool> flush, Action refresh,
        CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var disk = key.Create(key.IsWebDav ? webDavClient : diskClient);
        var result = await cloud.Synchronize(disk, book, flush, refresh, timeout.Token);
        if (connect) platform.StoreCredentials(key.Pack());
        return result;
    }
}
