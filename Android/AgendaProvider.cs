using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;

namespace Assistant;

[BroadcastReceiver(Name = "app.personal.assistant.AgendaProvider", Label = "Assistant · Мои дела", Enabled = true, Exported = false)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/assistant_widget_info")]
public sealed class AgendaProvider : AppWidgetProvider
{
    internal const string Show = "app.personal.assistant.WIDGET";
    internal const string Add = Show + ".ADD";

    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? appWidgetIds)
    {
        if (context == null || manager == null || appWidgetIds == null) return;
        Render(context, manager, appWidgetIds);
    }

    internal static void Refresh(Context context)
    {
        var manager = AppWidgetManager.GetInstance(context);
        if (manager == null) return;
        using var provider = new ComponentName(context, Java.Lang.Class.FromType(typeof(AgendaProvider)));
        if (manager.GetAppWidgetIds(provider) is { Length: > 0 } ids) Render(context, manager, ids);
    }

    static void Render(Context context, AppWidgetManager manager, int[] ids)
    {
        if (ids.Length == 0) return;
        using var views = new RemoteViews(context.PackageName, Resource.Layout.assistant_widget);
        PendingIntent Launch(int code, string action, bool template = false)
        {
            using var intent = new Intent(context, typeof(MainActivity));
            intent.SetAction(action);
            // Only the explicit list template needs fill-in extras from the launcher.
            var flags = !template ? PendingIntentFlags.Immutable :
                OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0;
            return PendingIntent.GetActivity(context, code, intent,
                flags | PendingIntentFlags.UpdateCurrent)!;
        }
        views.SetOnClickPendingIntent(Resource.Id.widgetHeader, Launch(0, Show));
        views.SetOnClickPendingIntent(Resource.Id.widgetAdd, Launch(1, Add));
        views.SetTextViewText(Resource.Id.widgetDate, DateTime.Today.ToString("d MMMM", CultureInfo.GetCultureInfo("ru-RU")));
        views.SetEmptyView(Resource.Id.widgetList, Resource.Id.widgetEmpty);
        views.SetPendingIntentTemplate(Resource.Id.widgetList, Launch(2, Show, template: true));
        if (OperatingSystem.IsAndroidVersionAtLeast(31) && context.ApplicationContext is MobileApp app)
        {
            using var factory = new AgendaService.Factory(app);
            factory.OnDataSetChanged();
            if (factory.TryBindCollection(views))
            {
                manager.UpdateAppWidget(ids, views);
                return;
            }
        }
        using var adapter = new Intent(context, typeof(AgendaService));
        // Stream rows on demand, even for lists too large for a single Binder transaction.
#pragma warning disable CA1422
        views.SetRemoteAdapter(Resource.Id.widgetList, adapter);
        manager.UpdateAppWidget(ids, views);
        manager.NotifyAppWidgetViewDataChanged(ids, Resource.Id.widgetList);
#pragma warning restore CA1422
    }
}

[Service(Name = "app.personal.assistant.AgendaService", Exported = false, Permission = "android.permission.BIND_REMOTEVIEWS")]
public sealed class AgendaService : RemoteViewsService
{
    public override IRemoteViewsFactory OnGetViewFactory(Intent? intent) => new Factory((MobileApp)ApplicationContext!);

    internal sealed class Factory(MobileApp app) : Java.Lang.Object, IRemoteViewsFactory
    {
        (string? Heading, WidgetItem? Item)[] rows = [];
        public int Count => rows.Length;
        public int ViewTypeCount => 2;
        public bool HasStableIds => false;
        public long GetItemId(int position) => position;
        public RemoteViews? LoadingView => null;
        public void OnCreate() { }
        public void OnDestroy() => rows = [];

        public void OnDataSetChanged()
        {
            try
            {
                var book = app.Services.GetRequiredService<Notebook>();
                var result = new List<(string?, WidgetItem?)>();
                foreach (var item in WidgetAgenda.Read(book, DateTime.Now))
                {
                    if (item.Heading != null) result.Add((item.Heading, null));
                    result.Add((null, item));
                }
                rows = result.ToArray();
            }
            catch (Exception)
            {
                rows = [("Откройте Assistant для проверки данных", null)];
            }
        }

        [System.Runtime.Versioning.SupportedOSPlatform("android31.0")]
        internal bool TryBindCollection(RemoteViews views)
        {
            // Reserve room for the layout and parcel metadata. Large lists use the service instead.
            if (rows.Length > 240 || rows.Sum(row => (long)(row.Item?.Title.Length ?? 0)) > 64000) return false;
            using var builder = new RemoteViews.RemoteCollectionItems.Builder();
            builder.SetViewTypeCount(ViewTypeCount);
            for (var i = 0; i < rows.Length; i++)
            {
                using var view = GetViewAt(i);
                builder.AddItem(i, view!);
            }
            using var items = builder.Build();
            views.SetRemoteAdapter(Resource.Id.widgetList, items);
            return true;
        }

        public RemoteViews? GetViewAt(int position)
        {
            var snapshot = rows;
            if ((uint)position >= snapshot.Length) return null;
            var (heading, item) = snapshot[position];
            if (item == null)
            {
                var section = new RemoteViews(app.PackageName, Resource.Layout.widget_section);
                section.SetTextViewText(Resource.Id.widgetSection, heading);
                return section;
            }
            var row = new RemoteViews(app.PackageName, Resource.Layout.widget_task);
            row.SetTextViewText(Resource.Id.widgetTitle, item.Title);
            row.SetTextViewText(Resource.Id.widgetTime, item.Time);
            row.SetTextColor(Resource.Id.widgetTime, Color.ParseColor(item.Overdue ? "#FFA59B" : "#BCC3DA"));
            row.SetTextColor(Resource.Id.widgetMark, Color.ParseColor(item.Color));
            using var fill = new Intent();
            fill.PutExtra("revision", item.Revision.ToString("N"));
            row.SetOnClickFillInIntent(Resource.Id.widgetTask, fill);
            return row;
        }
    }
}
