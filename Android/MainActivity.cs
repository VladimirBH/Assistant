using ReactiveUI.Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Runtime;
using Android.Security.Keystore;
using Avalonia;
using Avalonia.Android;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using System.Text;
using Environment = System.Environment;

namespace Assistant;

[Application(Icon = "@mipmap/assistant")]
public class MobileApp(nint reference, JniHandleOwnership transfer) : AvaloniaAndroidApplication<AssistantApp>(reference, transfer)
{
    ServiceProvider? services;
    internal ServiceProvider Services => services ??= AssistantServices.Build(() => new Phone(this));

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).WithInterFont().UseReactiveUI(_ => { })
            .AfterSetup(AssistantApp.UseServices(Services));

    public override void OnTerminate()
    {
        services?.Dispose();
        base.OnTerminate();
    }
}

[Activity(Label = "Assistant", MainLauncher = true, Exported = true, Icon = "@mipmap/assistant",
    Theme = "@style/Theme.AppCompat.Light.NoActionBar", LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustResize)]
public class MainActivity : AvaloniaMainActivity
{
    WorkspaceLifetime? workspace;

    protected override void OnDestroy()
    {
        workspace?.Dispose();
        workspace = null;
        base.OnDestroy();
    }

    protected override void OnPause()
    {
        workspace?.View.Flush();
        base.OnPause();
    }

    void HandleWidget(Intent? intent)
    {
        if (intent?.Action is not (AgendaProvider.Show or AgendaProvider.Add)) return;
        var add = intent.Action == AgendaProvider.Add;
        Guid? revision = Guid.TryParseExact(intent.GetStringExtra("revision"), "N", out var id) ? id : null;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (workspace?.View.DataContext is Assistant.ViewModels.WorkspaceViewModel model)
                model.FromWidget(revision, add);
        });
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleWidget(intent);
    }

    protected override void OnCreate(Android.OS.Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        workspace = (Avalonia.Application.Current as AssistantApp)?.ActiveWorkspace;
        if (savedInstanceState == null) HandleWidget(Intent);
        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Android.Content.PM.Permission.Granted)
            RequestPermissions([Android.Manifest.Permission.PostNotifications], 42);
    }
}

internal class Phone(Context context) : IPlatform
{
    public bool RequestWidget()
    {
        var manager = Android.Appwidget.AppWidgetManager.GetInstance(context);
        if (manager?.IsRequestPinAppWidgetSupported != true) return false;
        using var provider = new ComponentName(context, Java.Lang.Class.FromType(typeof(AgendaProvider)));
        return manager.RequestPinAppWidget(provider, null, null);
    }

    public string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Assistant");
    public void OpenBrowser(Uri uri)
    {
        using var browser = new Intent(Intent.ActionView, Android.Net.Uri.Parse(uri.AbsoluteUri));
        browser.AddCategory(Intent.CategoryBrowsable);
        browser.AddFlags(ActivityFlags.NewTask);
        context.StartActivity(browser);
    }
    const string Alias = "assistant.disk";
    string TokenPath => Path.Combine(Folder, "disk.bin");

    static IKey Key()
    {
        using var store = KeyStore.GetInstance("AndroidKeyStore")!;
        store.Load(null);
        if (store.GetKey(Alias, null) is { } key) return key;
        using var generator = KeyGenerator.GetInstance("AES", "AndroidKeyStore")!;
        using var spec = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes("GCM").SetEncryptionPaddings("NoPadding").Build();
        generator.Init(spec);
        return generator.GenerateKey()!;
    }

    public string? ReadCredentials()
    {
        if (!File.Exists(TokenPath)) return null;
        byte[] raw = File.ReadAllBytes(TokenPath);
        using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
        cipher.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(128, raw[..12]));
        return Encoding.UTF8.GetString(cipher.DoFinal(raw[12..])!);
    }

    public void StoreCredentials(string? value)
    {
        if (value is null) { File.Delete(TokenPath); return; }
        using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
        cipher.Init(CipherMode.EncryptMode, Key());
        File.WriteAllBytes(TokenPath, [..cipher.GetIV()!, ..cipher.DoFinal(Encoding.UTF8.GetBytes(value))!]);
    }

    public string ReminderHint => "Разрешите уведомления в Android. В режиме энергосбережения система может задержать напоминание.";
    public void Schedule(IEnumerable<Entry> tasks)
    {
        AgendaProvider.Refresh(context);
        var alarms = (AlarmManager)context.GetSystemService(Context.AlarmService)!;
        var prefs = context.GetSharedPreferences("alerts", FileCreationMode.Private)!;
        var scheduled = prefs.GetStringSet("ids", new HashSet<string>())!.ToList();
        List<string> ids = [];
        PendingIntent IntentFor(string id)
        {
            var intent = new Intent(context, typeof(ReminderReceiver)).SetAction(id);
            return PendingIntent.GetBroadcast(context, 0, intent, PendingIntentFlags.Immutable)!;
        }
        foreach (var task in tasks.Where(x => x.Alert > DateTimeOffset.Now))
        {
            var id = task.Revision.ToString("N");
            ids.Add(id);
            alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, task.Alert!.Value.ToUnixTimeMilliseconds(), IntentFor(id));
        }
        foreach (var id in scheduled.Except(ids)) alarms.Cancel(IntentFor(id));
        prefs.Edit()!.PutStringSet("ids", ids)!.Apply();
    }
}

[BroadcastReceiver(Enabled = true, Exported = false)]
[IntentFilter([Intent.ActionBootCompleted])]
public class ReminderReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context == null || intent == null) return;
        if (context.ApplicationContext is not MobileApp app) return;
        var phone = app.Services.GetRequiredService<IPlatform>();
        if (!File.Exists(Path.Combine(phone.Folder, "workspace.json"))) return;
        var book = app.Services.GetRequiredService<Notebook>();
        if (intent.Action == Intent.ActionBootCompleted) { phone.Schedule(book.Tasks); return; }
        var task = book.Tasks.FirstOrDefault(x => x.Revision.ToString("N") == intent.Action);
        if (task?.Alert == null) return;
        var manager = (NotificationManager)context.GetSystemService(Context.NotificationService)!;
        manager.CreateNotificationChannel(new NotificationChannel("tasks", "Задачи", NotificationImportance.High));
        var open = PendingIntent.GetActivity(context, 0, new Intent(context, typeof(MainActivity)), PendingIntentFlags.Immutable);
        var note = new Notification.Builder(context, "tasks").SetSmallIcon(Resource.Drawable.assistant)
            .SetContentTitle($"Assistant • {task.Local:HH:mm}").SetContentText(task.Title)
            .SetAutoCancel(true).SetContentIntent(open).Build();
        manager.Notify(task.Revision.GetHashCode(), note);
    }
}
