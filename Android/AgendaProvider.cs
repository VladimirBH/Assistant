using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Views;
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
        if (context.ApplicationContext is not MobileApp app || ids.Length == 0) return;
        using var views = new RemoteViews(context.PackageName, Resource.Layout.assistant_widget);
        PendingIntent Launch(int code, string action, Guid? revision = null)
        {
            using var intent = new Intent(context, typeof(MainActivity));
            intent.SetAction(action);
            if (revision.HasValue) intent.PutExtra("revision", revision.Value.ToString("N"));
            return PendingIntent.GetActivity(context, code, intent,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        }
        views.SetOnClickPendingIntent(Resource.Id.widgetRoot, Launch(0, Show));
        views.SetOnClickPendingIntent(Resource.Id.widgetAdd, Launch(1, Add));
        views.SetTextViewText(Resource.Id.widgetDate, DateTime.Today.ToString("d MMMM", CultureInfo.GetCultureInfo("ru-RU")));
        WidgetItem[] items = [];
        try { items = WidgetAgenda.Read(app.Services.GetRequiredService<Notebook>(), DateTime.Now, 3); }
        catch (Exception) { views.SetTextViewText(Resource.Id.widgetEmpty, "Откройте Assistant для проверки данных"); }
        views.SetViewVisibility(Resource.Id.widgetEmpty, items.Length == 0 ? ViewStates.Visible : ViewStates.Gone);
        int[] rows = [Resource.Id.plan1, Resource.Id.plan2, Resource.Id.plan3];
        int[] titles = [Resource.Id.task1, Resource.Id.task2, Resource.Id.task3];
        int[] times = [Resource.Id.time1, Resource.Id.time2, Resource.Id.time3];
        int[] marks = [Resource.Id.mark1, Resource.Id.mark2, Resource.Id.mark3];
        for (int i = 0; i < rows.Length; i++)
        {
            views.SetViewVisibility(rows[i], i < items.Length ? ViewStates.Visible : ViewStates.Gone);
            if (i >= items.Length) continue;
            var item = items[i];
            views.SetTextViewText(titles[i], item.Title);
            views.SetTextViewText(times[i], item.Time);
            views.SetTextColor(marks[i], Android.Graphics.Color.ParseColor(item.Color));
            views.SetOnClickPendingIntent(rows[i], Launch(10 + i, Show, item.Revision));
        }
        manager.UpdateAppWidget(ids, views);
    }
}
