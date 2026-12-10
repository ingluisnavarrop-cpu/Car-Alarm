using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.Widget;
using TacomaAlarm.AndroidApp.Core;

namespace TacomaAlarm.AndroidApp.Integrations;

/// <summary>
/// Widget de pantalla de inicio para Tacoma '97 (Bloquear, Desbloquear, Silencio).
/// </summary>
[BroadcastReceiver(
    Name = "com.tacoma97.caralarm.TacomaWidgetProvider",
    Label = "@string/app_name",
    Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData("android.appwidget.provider", Resource = "@xml/tacoma_widget_info")]
public sealed class TacomaWidgetProvider : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        base.OnUpdate(context, appWidgetManager, appWidgetIds);
        if (context is null || appWidgetManager is null || appWidgetIds is null)
        {
            return;
        }

        foreach (int id in appWidgetIds)
        {
            appWidgetManager.UpdateAppWidget(id, BuildRemoteViews(context));
        }
    }

    public static void RequestUpdate(Context context)
    {
        var manager = AppWidgetManager.GetInstance(context);
        if (manager is null)
        {
            return;
        }

        var component = new ComponentName(context, Java.Lang.Class.FromType(typeof(TacomaWidgetProvider)));
        int[]? ids = manager.GetAppWidgetIds(component);
        if (ids is null || ids.Length == 0)
        {
            return;
        }

        RemoteViews views = BuildRemoteViews(context);
        foreach (int id in ids)
        {
            manager.UpdateAppWidget(id, views);
        }
    }

    private static RemoteViews BuildRemoteViews(Context context)
    {
        var prefs = new AlarmPreferences(context);
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_tacoma);

        (string statusText, Color statusColor) = prefs.LastCommandState switch
        {
            AlarmStateNames.Armed => ("ARMADA", Color.Rgb(252, 165, 165)),
            AlarmStateNames.Disarmed => ("DESARMADA", Color.Rgb(110, 231, 183)),
            AlarmStateNames.Muted => ("SILENCIO", Color.Rgb(252, 211, 77)),
            AlarmStateNames.Find => ("PÁNICO", Color.Rgb(255, 170, 0)),
            AlarmStateNames.Valet => ("VALET", Color.Rgb(221, 214, 254)),
            _ => ("LISTO", Color.Rgb(56, 189, 248)),
        };

        views.SetTextViewText(Resource.Id.widget_status, statusText);
        views.SetTextColor(Resource.Id.widget_status, statusColor);

        Intent openApp = new Intent(context, typeof(UI.MainActivity))
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        PendingIntent openPi = PendingIntent.GetActivity(
            context,
            10,
            openApp,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        views.SetOnClickPendingIntent(Resource.Id.widget_header, openPi);

        views.SetOnClickPendingIntent(Resource.Id.widget_btn_lock, BuildActionPendingIntent(context, 11, AlarmActionReceiver.ActionWidgetLock));
        views.SetOnClickPendingIntent(Resource.Id.widget_btn_unlock, BuildActionPendingIntent(context, 12, AlarmActionReceiver.ActionWidgetUnlock));
        views.SetOnClickPendingIntent(Resource.Id.widget_btn_mute, BuildActionPendingIntent(context, 13, AlarmActionReceiver.ActionWidgetMute));

        return views;
    }

    private static PendingIntent BuildActionPendingIntent(Context context, int requestCode, string action)
    {
        var intent = new Intent(context, typeof(AlarmActionReceiver));
        intent.SetAction(action);
        return PendingIntent.GetBroadcast(
            context,
            requestCode,
            intent,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }
}
