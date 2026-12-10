using Android.Content;
using Android.OS;
using Android.Widget;
using TacomaAlarm.AndroidApp.Core;

namespace TacomaAlarm.AndroidApp.Integrations;

/// <summary>
/// Ejecuta comandos BLE disparados desde el Widget de pantalla de inicio usando GoAsync().
/// </summary>
[BroadcastReceiver(Name = "com.tacoma97.caralarm.AlarmActionReceiver", Exported = false)]
public sealed class AlarmActionReceiver : BroadcastReceiver
{
    public const string ActionWidgetLock = "com.tacoma97.caralarm.WIDGET_LOCK";
    public const string ActionWidgetUnlock = "com.tacoma97.caralarm.WIDGET_UNLOCK";
    public const string ActionWidgetMute = "com.tacoma97.caralarm.WIDGET_MUTE";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent?.Action is null)
        {
            return;
        }

        var prefs = new AlarmPreferences(context);
        (byte cmdCode, FeedbackPattern pattern, string label)? command = intent.Action switch
        {
            ActionWidgetLock => (prefs.LockCode, FeedbackPattern.Lock, "Bloqueando Tacoma '97..."),
            ActionWidgetUnlock => (prefs.UnlockCode, FeedbackPattern.Unlock, "Desbloqueando Tacoma '97..."),
            ActionWidgetMute => (prefs.MuteCode, FeedbackPattern.Mute, "Silencio enviado..."),
            _ => null,
        };

        if (command is null)
        {
            return;
        }

        if (!BleTransmitter.HasAdvertisePermission(context) || !BleTransmitter.IsBluetoothEnabled(context))
        {
            Toast.MakeText(context, "Activa Bluetooth y permisos en Tacoma '97", ToastLength.Short)?.Show();
            Intent openApp = new Intent(context, typeof(UI.MainActivity))
                .AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
            context.StartActivity(openApp);
            return;
        }

        PendingResult? pending = GoAsync();
        bool completed = false;
        var mainHandler = new Handler(Looper.MainLooper!);

        void FinishSafe()
        {
            if (completed)
            {
                return;
            }
            completed = true;
            try
            {
                pending?.Finish();
            }
            catch
            {
                // Ignora si el resultado ya venció.
            }
        }

        mainHandler.PostDelayed(FinishSafe, intent.Action == ActionWidgetMute ? 4500 : 2500);

        FeedbackHelper.TriggerHaptic(context, command.Value.pattern);
        bool started;
        if (intent.Action == ActionWidgetMute)
        {
            int dur = prefs.SendDurationMs;
            int pause = prefs.MacroStepPauseMs;
            started = BleTransmitter.Instance.SendSequence(
                context,
                new[]
                {
                    new CommandStep(prefs.ActiveBtn3Code, dur, pause),
                    new CommandStep(prefs.LockCode, dur),
                },
                onFinished: () =>
                {
                    prefs.RecordSentMacro(AlarmStateNames.Muted, "Armado silencioso (Widget)");
                    TacomaWidgetProvider.RequestUpdate(context);
                    TacomaQuickTileService.RequestRefresh(context);
                    FinishSafe();
                });
        }
        else
        {
            started = BleTransmitter.Instance.SendBurst(context, command.Value.cmdCode, onFinished: () =>
            {
                prefs.RecordSentCommand(command.Value.cmdCode);
                TacomaWidgetProvider.RequestUpdate(context);
                TacomaQuickTileService.RequestRefresh(context);
                FinishSafe();
            });
        }

        if (!started)
        {
            Toast.MakeText(context, "No se pudo emitir comando BLE", ToastLength.Short)?.Show();
            FinishSafe();
        }
    }
}
