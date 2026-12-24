using System.Reflection;

namespace Assistant.ViewModels;

public sealed class SettingsViewModel : ViewModelBase, IDisposable
{
    readonly CancellationTokenSource lifetime = new();
    readonly IDisposable davChanges, idChanges;
    readonly WorkspaceSession host;
    readonly IPlatform platform;
    readonly ThemePreference theme;

    public bool DarkTheme
    {
        get => theme.IsDark;
        set
        {
            try { theme.SetDark(value); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Notify(nameof(DarkTheme));
                host.Toast("Не удалось сохранить тему. Проверьте доступ к локальной папке.");
            }
        }
    }

    void ThemeChanged(bool _) => Notify(nameof(DarkTheme));

    readonly IUserFiles files;
    readonly DiskSyncService service;
    DiskConnection? connection;
    CancellationTokenSource? signIn;
    string AutoFile => Path.Combine(platform.Folder, "auto");
    string IdFile => Path.Combine(platform.Folder, "yandex-client-id.txt");
    string clientId = "";
    public string Folder => platform.Folder;
    public string ReminderHint => platform.ReminderHint;
    public string Redirect => YandexOAuth.Redirect;
    public string Scope => "Право доступа • " + YandexOAuth.Scope;
    public bool Connected => connection != null;
    public string Account => connection?.IsWebDav == true
        ? $"WebDAV  ·  {connection.Login}\nПапка на Диске  {connection.Folder}"
        : "Яндекс OAuth  ·  Папка приложения";
    public string Summary { get; private set => Set(ref field, value); } = "";
    public string Detail { get; private set => Set(ref field, value); } = "";
    public bool Busy { get; private set => Set(ref field, value); }
    public bool Waiting => signIn != null;
    public bool ShowMethods => !Connected && !Waiting && !Busy;
    public bool WebDav { get; private set => Set(ref field, value); }
    public bool Checking { get; private set => Set(ref field, value); }
    public string Login { get; set => Set(ref field, value ?? ""); } = "";
    public string Password { get; set => Set(ref field, value ?? ""); } = "";
    public string PathOnDisk { get; set => Set(ref field, value ?? ""); } = DiskConnection.DefaultFolder;
    public string? Report { get; private set => Set(ref field, value); }
    public bool Verified { get; private set => Set(ref field, value); }
    public string ClientId { get; set => Set(ref field, value ?? ""); } = "";
    public bool HasClientId => clientId.Length > 0;
    public bool Setup { get; private set => Set(ref field, value); }
    public bool Help { get; private set => Set(ref field, value); }
    public bool InvalidId { get; private set => Set(ref field, value); }
    public bool Manual { get; private set => Set(ref field, value); }
    public string Token { get; set => Set(ref field, value ?? ""); } = "";
    bool automatic;
    public bool Automatic
    {
        get => automatic;
        set
        {
            if (automatic == value) return;
            try
            {
                if (value) File.WriteAllText(AutoFile, "on");
                else File.Delete(AutoFile);
                Set(ref automatic, value);
                AutoSync();
            }
            catch { host.Toast("Не удалось сохранить настройку синхронизации."); Notify(nameof(Automatic)); }
        }
    }

    public ICommand ChooseOAuth { get; }
    public ICommand ChooseDav { get; }
    public ICommand Connect { get; }
    public ICommand CancelSignIn { get; }
    public ICommand Disconnect { get; }
    public ICommand Sync { get; }
    public ICommand ToggleSetup { get; }
    public ICommand ToggleHelp { get; }
    public ICommand ToggleManual { get; }
    public ICommand ConnectToken { get; }
    public ICommand CopyRedirect { get; }
    public ICommand Register { get; }
    public ICommand OpenId { get; }
    public ICommand CheckDav { get; }
    public ICommand ConnectDav { get; }

    public SettingsViewModel(WorkspaceSession host, IPlatform platform, IUserFiles files, DiskSyncService service, ThemePreference theme)
    {
        this.host = host;
        this.platform = platform;
        this.files = files;
        this.service = service;
        this.theme = theme;
        theme.Changed += ThemeChanged;
        automatic = File.Exists(AutoFile);
        LoadOAuthId();
        ClientId = clientId;
        Setup = !HasClientId;
        try { connection = DiskConnection.Unpack(platform.ReadCredentials()); }
        catch { host.Toast("Не удалось прочитать параметры входа. Подключите Диск заново."); }
        WebDav = connection?.IsWebDav == true;
        Status(Connected ? "Диск подключён" : "Только на устройстве");
        davChanges = this.Changed.Where(e => e.PropertyName is nameof(Login) or nameof(Password) or nameof(PathOnDisk))
            .Subscribe(_ => Report = null);
        idChanges = this.Changed.Where(e => e.PropertyName == nameof(ClientId)).Subscribe(_ => InvalidId = false);
        ChooseOAuth = ReactiveCommand.Create(() => Choose(false));
        ChooseDav = ReactiveCommand.Create(() => Choose(true));
        Connect = ReactiveCommand.CreateFromTask(BrowserSignIn);
        CancelSignIn = ReactiveCommand.Create(Cancel);
        var idle = this.WhenAnyValue(x => x.Busy).Select(b => !b);
        Disconnect = ReactiveCommand.Create(Forget, idle);
        Sync = ReactiveCommand.CreateFromTask(() => Synchronize(true), idle);
        ToggleSetup = ReactiveCommand.Create(() => { Setup = !Setup; });
        ToggleHelp = ReactiveCommand.Create(() => { Help = !Help; });
        ToggleManual = ReactiveCommand.Create(() => { Manual = !Manual; Token = ""; });
        ConnectToken = ReactiveCommand.CreateFromTask(async () => {
            try { await Synchronize(true, DiskConnection.OAuth(Token.Trim())); }
            catch (InvalidDataException ex) { host.Toast(ex.Message); }
        });
        CopyRedirect = ReactiveCommand.CreateFromTask(async () => {
            try { await files.CopyText(Redirect); host.Toast("Адрес возврата скопирован"); }
            catch { host.Toast("Выделите адрес и скопируйте вручную."); }
        });
        Register = ReactiveCommand.Create(() => Open(YandexOAuth.Registration));
        OpenId = ReactiveCommand.Create(() => Open("https://passport.yandex.ru/profile/access"));
        CheckDav = ReactiveCommand.CreateFromTask(CheckAccess);
        ConnectDav = ReactiveCommand.CreateFromTask(async () => {
            if (ReadDav() is { } key) await Synchronize(true, key);
        });
    }

    public void Dispose()
    {
        Cancel();
        lifetime.Cancel();
        lifetime.Dispose();
        theme.Changed -= ThemeChanged;
        davChanges.Dispose();
        idChanges.Dispose();
        ClearSecrets();
        connection = null;
    }

    internal void AutoSync() { if (Automatic && Connected) _ = Synchronize(false); }
    internal void Cancel() => signIn?.Cancel();
    internal void ClearSecrets()
    {
        Token = Password = "";
        Report = null;
        Manual = false;
    }

    void ChangedState() => Notify(nameof(Connected), nameof(Account), nameof(Waiting), nameof(ShowMethods), nameof(HasClientId));

    void Status(string summary, string? info = null)
    {
        Summary = summary;
        Detail = info ?? summary;
    }

    void Choose(bool dav)
    {
        if (dav == WebDav) return;
        ClearSecrets();
        WebDav = dav;
        Status("Только на устройстве");
    }

    void Open(string url)
    {
        try { platform.OpenBrowser(new Uri(url)); }
        catch { host.Toast("Не удалось открыть браузер"); }
    }

    void Forget()
    {
        if (Busy) return;
        try { platform.StoreCredentials(null); }
        catch { host.Toast("Не удалось удалить параметры входа с устройства."); return; }
        host.Toast(null);
        Login = "";
        PathOnDisk = DiskConnection.DefaultFolder;
        connection = null;
        Status("Только на устройстве");
        ChangedState();
    }

    void LoadOAuthId()
    {
        var configured = typeof(SettingsViewModel).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(m => m.Key == "YandexClientId")?.Value;
        if (YandexOAuth.ValidId(configured)) clientId = configured!;
        try
        {
            if (!File.Exists(IdFile)) return;
            var saved = File.ReadAllText(IdFile).Trim();
            if (YandexOAuth.ValidId(saved)) clientId = saved;
        }
        catch (IOException) { host.Toast("Укажите Client ID заново."); }
        catch (UnauthorizedAccessException) { host.Toast("Нет доступа к настройкам Яндекс ID."); }
    }

    async Task BrowserSignIn()
    {
        if (!ShowMethods) return;
        var id = ClientId.Trim();
        if (!YandexOAuth.ValidId(id)) { Setup = InvalidId = true; return; }
        try
        {
            if (clientId != id) File.WriteAllText(IdFile, id);
            clientId = id;
        }
        catch { host.Toast("Не удалось сохранить Client ID."); return; }

        using var cancel = new CancellationTokenSource();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        signIn = cancel;
        Status("Ожидаем вход", "Подтвердите доступ в браузере и вернитесь в Assistant. На вход есть 5 минут.");
        Setup = Help = false;
        ChangedState();
        string? key = null;
        try
        {
            var result = await service.SignIn(id, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            key = result;
        }
        catch (OperationCanceledException)
        {
            Status("Только на устройстве", cancel.IsCancellationRequested ? "Вход отменён." :
                "Время входа истекло. Проверьте Redirect URI в Яндекс OAuth и повторите.");
        }
        catch (SignInException ex) { Status("Вход не выполнен", ex.Message); }
        catch { Status("Вход не выполнен", "Не удалось связаться с Яндексом. Проверьте подключение и повторите."); }
        finally
        {
            signIn = null;
            ChangedState();
        }
        if (key == null) return;
        try { await Synchronize(true, DiskConnection.OAuth(key)); }
        catch (InvalidDataException ex) { Status("Вход не выполнен", ex.Message); }
    }

    DiskConnection? ReadDav()
    {
        try { return DiskConnection.WebDav(Login, Password, PathOnDisk); }
        catch (InvalidDataException ex) { Verified = false; Report = ex.Message; return null; }
    }

    async Task CheckAccess()
    {
        if (ReadDav() is not { } credentials) return;
        Checking = true;
        Verified = false;
        Report = "Проверяем доступ…";
        try { Report = await service.Check(credentials, lifetime.Token); Verified = true; }
        catch (InvalidDataException ex) { Report = ex.Message; }
        catch (OperationCanceledException) { Report = "Время проверки истекло. Повторите ещё раз."; }
        catch (HttpRequestException ex) when (ex.StatusCode.HasValue)
        { Report = $"WebDAV вернул ошибку {(int)ex.StatusCode}. Проверьте путь и доступ."; }
        catch { Report = "Нет связи с Яндекс Диском. Проверьте подключение."; }
        finally { Checking = false; }
    }

    internal async Task Synchronize(bool manual, DiskConnection? connect = null)
    {
        if (Busy || Waiting || Checking) { if (manual) host.Toast("Синхронизация уже идёт"); return; }
        if (!host.Flush() || (connect ?? connection) is not { } key) return;
        Busy = true;
        if (connect != null) ClearSecrets();
        ChangedState();
        Status("Обмен с Диском…");
        try
        {
            var result = await service.Synchronize(key, connect != null, host.Flush, host.RefreshAfterSync, lifetime.Token);
            connection = key;
            var detail = result is { Uploaded: 0, Downloaded: 0 } ? "Файлы уже актуальны" :
                $"Получено файлов: {result.Downloaded} · Отправлено: {result.Uploaded}";
            Status($"Обновлено в {DateTime.Now:HH:mm}", detail);
            if (manual) host.Toast(detail);
        }
        catch (Exception ex)
        {
            var msg = ex switch {
                InvalidDataException => ex.Message,
                UnauthorizedAccessException when !key.IsWebDav => ex.Message,
                System.Text.Json.JsonException => "В папке обнаружен повреждённый файл Assistant.",
                HttpRequestException { StatusCode: { } code } => $"Диск вернул ошибку {(int)code}. Повторите позже.",
                IOException => "Не удалось записать данные на устройстве. Проверьте свободное место.",
                TaskCanceledException => "Время ожидания истекло.",
                _ => "Проверьте подключение и доступ к Диску."
            };
            Status("Ошибка обмена", msg);
            if (manual) host.Toast(msg);
        }
        finally { Busy = false; ChangedState(); }
    }
}
