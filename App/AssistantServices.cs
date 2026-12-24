using Microsoft.Extensions.DependencyInjection;

namespace Assistant;

public enum YandexClient { Disk, OAuth, WebDav }

public static class AssistantServices
{
    // One root per process. Tests can replace individual registrations before validation.
    public static ServiceProvider Build(Func<IPlatform> platform, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddAssistant(platform);
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions {
            ValidateScopes = true, ValidateOnBuild = true
        });
    }

    public static IServiceCollection AddAssistant(this IServiceCollection services, Func<IPlatform> platform)
    {
        services.AddSingleton<IPlatform>(_ => platform());
        services.AddSingleton<ThemePreference>();
        services.AddSingleton(p => new Notebook(p.GetRequiredService<IPlatform>().Folder));

        services.AddKeyedSingleton<HttpClient>(YandexClient.Disk, (_, _) =>
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) });
        services.AddKeyedSingleton<HttpClient>(YandexClient.OAuth, (_, _) =>
            new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
                { Timeout = TimeSpan.FromSeconds(30) });
        // Android's native handler can reject WebDAV verbs. Never redirect authenticated requests.
        services.AddKeyedSingleton<HttpClient>(YandexClient.WebDav, (_, _) =>
            new HttpClient(new SocketsHttpHandler {
                AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            }) { Timeout = TimeSpan.FromSeconds(45) });
        services.AddSingleton(p => new YandexOAuth(p.GetRequiredKeyedService<HttpClient>(YandexClient.OAuth),
            p.GetRequiredService<IPlatform>().OpenBrowser));
        services.AddSingleton(p => new CloudWorkspace(p.GetRequiredService<IPlatform>().Folder));
        services.AddSingleton(p => new DiskSyncService(p.GetRequiredService<IPlatform>(),
            p.GetRequiredService<Notebook>(), p.GetRequiredService<YandexOAuth>(),
            p.GetRequiredKeyedService<HttpClient>(YandexClient.Disk),
            p.GetRequiredKeyedService<HttpClient>(YandexClient.WebDav), p.GetRequiredService<CloudWorkspace>()));

        services.AddScoped<Workspace>();
        services.AddScoped<IUserFiles>(p => new UserFiles(() =>
            TopLevel.GetTopLevel(p.GetRequiredService<Workspace>()) ?? throw new InvalidOperationException()));

        // Runtime arguments belong to a single edit. The owning page releases the editor on close.
        services.AddSingleton<CreateConfirmation>((title, delete, cancel) =>
            new ConfirmationViewModel(title, delete, cancel));
        services.AddScoped<CreateGroupEditor>(p =>
        {
            var session = p.GetRequiredService<WorkspaceSession>();
            return (kind, item, saved, cancel) => new GroupEditorViewModel(session, kind, item, saved, cancel);
        });
        services.AddScoped<CreateGroupPicker>(p =>
        {
            var session = p.GetRequiredService<WorkspaceSession>();
            var editor = p.GetRequiredService<CreateGroupEditor>();
            return (kind, filter, id, changed) => new GroupPickerViewModel(session, editor, kind, filter, id, changed);
        });
        services.AddScoped<CreateTaskEditor>(p =>
        {
            var session = p.GetRequiredService<WorkspaceSession>();
            var picker = p.GetRequiredService<CreateGroupPicker>();
            return (task, start, minutes, day, saved) =>
                new TaskEditorViewModel(session, picker, task, start, minutes, day, saved);
        });
        services.AddScoped<CreateEditor>(p =>
        {
            var session = p.GetRequiredService<WorkspaceSession>();
            var files = p.GetRequiredService<IUserFiles>();
            var picker = p.GetRequiredService<CreateGroupPicker>();
            return (parent, entry) => new EditorViewModel(session, files, picker, parent, entry);
        });

        services.AddScoped<WorkspaceSession>();
        services.AddScoped<WidgetViewModel>();
        services.AddScoped<TasksViewModel>();
        services.AddScoped<CalendarViewModel>();
        services.AddScoped<SettingsViewModel>();
        foreach (var kind in new[] { Kind.Note, Kind.Drawing })
            services.AddKeyedScoped<DocumentsViewModel>(kind, (p, _) => new DocumentsViewModel(
                p.GetRequiredService<WorkspaceSession>(), p.GetRequiredService<IUserFiles>(),
                p.GetRequiredService<CreateEditor>(), p.GetRequiredService<CreateGroupPicker>(), kind));
        services.AddScoped(p => new WorkspaceViewModel(p.GetRequiredService<WorkspaceSession>(),
            p.GetRequiredService<TasksViewModel>(), p.GetRequiredService<CalendarViewModel>(),
            p.GetRequiredKeyedService<DocumentsViewModel>(Kind.Note),
            p.GetRequiredKeyedService<DocumentsViewModel>(Kind.Drawing),
            p.GetRequiredService<SettingsViewModel>()));
        return services;
    }
}
