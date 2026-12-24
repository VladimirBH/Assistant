using ReactiveUI.Avalonia;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Avalonia;

namespace Assistant;

internal sealed class WindowsServices : IPlatform, IDisposable
{
    public string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Assistant");
    public void OpenBrowser(Uri uri) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    string TokenPath => Path.Combine(Folder, "disk.bin");
    public string? ReadCredentials() => File.Exists(TokenPath) ?
        Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), null, DataProtectionScope.CurrentUser)) : null;
    public void StoreCredentials(string? value)
    {
        if (value is null) File.Delete(TokenPath);
        else File.WriteAllBytes(TokenPath, ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
    }

    public string ReminderHint => "В Windows оставьте Assistant открытым или сверните окно. После выхода напоминания не срабатывают.";
    readonly System.Drawing.Icon icon;
    readonly NotifyIcon tray;

    public WindowsServices()
    {
        using var source = typeof(WindowsServices).Assembly.GetManifestResourceStream("Assistant.ico")!;
        icon = new System.Drawing.Icon(source, SystemInformation.SmallIconSize);
        tray = new NotifyIcon { Text = "Assistant", Icon = icon, Visible = true };
    }
    readonly Avalonia.Threading.DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    DateTimeOffset previous = DateTimeOffset.Now.AddSeconds(-5);
    Entry[] alerts = [];

    public void Schedule(IEnumerable<Entry> tasks)
    {
        alerts = tasks.Where(x => x.Alert.HasValue).ToArray();
        if (timer.IsEnabled) return;
        timer.Tick += (_, _) =>
        {
            var now = DateTimeOffset.Now;
            var due = alerts.Where(x => x.Alert > previous && x.Alert <= now).ToList();
            previous = now;
            if (due.Count != 0)
                tray.ShowBalloonTip(10000, "Assistant • Напоминание",
                    string.Join("\n", due.Select(x => $"{x.Local:HH:mm}   {x.Title}")), ToolTipIcon.Info);
        };
        timer.Start();
    }
    public void Dispose() { timer.Stop(); tray.Dispose(); icon.Dispose(); }
}

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var single = new System.Threading.Mutex(true, @"Local\PersonalAssistant-4D7B5D31", out var first);
        if (!first) return;
        using var services = AssistantServices.Build(() => new WindowsServices());
        AppBuilder.Configure<AssistantApp>().UsePlatformDetect().WithInterFont().UseReactiveUI(_ => { }).LogToTrace()
            .AfterSetup(AssistantApp.UseServices(services))
            .StartWithClassicDesktopLifetime(args);
    }
}
