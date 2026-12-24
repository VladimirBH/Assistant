using Microsoft.Extensions.DependencyInjection;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Assistant;

public sealed partial class AssistantApp : Application
{
    IServiceScopeFactory? scopeFactory;
    public WorkspaceLifetime? ActiveWorkspace { get; private set; }

    public static Action<AppBuilder> UseServices(IServiceProvider services) => builder =>
    {
        var app = (AssistantApp)builder.Instance!;
        app.scopeFactory = services.GetRequiredService<IServiceScopeFactory>();
        var theme = services.GetRequiredService<ThemePreference>();
        void Apply(bool dark) => app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        Apply(theme.IsDark);
        theme.Changed += Apply;
    };

    public override void Initialize()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
        AvaloniaXamlLoader.Load(this);
    }

    Control Create()
    {
        ActiveWorkspace?.Dispose();
        ActiveWorkspace = null;
        try
        {
            ActiveWorkspace = new WorkspaceLifetime(scopeFactory!);
            TopLevel.SetAutoSafeAreaPadding(ActiveWorkspace.View, true);
            return ActiveWorkspace.View;
        }
        catch (Exception e)
        {
            ActiveWorkspace?.Dispose();
            ActiveWorkspace = null;
            return new TextBlock { Margin = new Thickness(30), TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Text = "Не удалось открыть хранилище. Данные не перезаписаны.\n" + e.Message };
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new Views.MainWindow { Content = Create() };
            desktop.Exit += (_, _) => ActiveWorkspace?.Dispose();
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime mobile)
            mobile.MainViewFactory = Create;
        base.OnFrameworkInitializationCompleted();
    }
}
