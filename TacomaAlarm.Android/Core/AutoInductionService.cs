using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace TacomaAlarm.AndroidApp.Core;

/// <summary>
/// Foreground Service opcional (connectedDevice) equivalente al modo auto_unlock de CarAlarm.apk:
/// emite ráfagas periódicas de AutoCode (0xE0, 500 ms) cada N segundos para módulos BLE compatibles.
/// </summary>
[Service(
    Name = "com.tacoma97.caralarm.AutoInductionService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeConnectedDevice)]
public sealed class AutoInductionService : Service
{
    public const string ActionRefreshConfig = "com.tacoma97.caralarm.ACTION_REFRESH_AUTO_INDUCTION";
    private const string ChannelId = "tacoma_auto_channel";
    private const int NotificationId = 9702;
    private const int AutoBurstDurationMs = 500;
    private const int InitialDelayMs = 600;

    private readonly Handler _handler = new(Looper.MainLooper!);
    private bool _isRunning;

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        EnsureNotificationChannel();
        PromoteToForeground(new AlarmPreferences(this));
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var prefs = new AlarmPreferences(this);
        PromoteToForeground(prefs);

        if (!prefs.AutoInductionEnabled)
        {
            _isRunning = false;
            _handler.RemoveCallbacksAndMessages(null);
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        // Mutuamente excluyente con ShakeMonitorService para evitar colisiones BLE.
        if (prefs.ShakeEnabled)
        {
            prefs.ShakeEnabled = false;
            ShakeMonitorService.SyncServiceState(this);
        }

        _isRunning = true;
        _handler.RemoveCallbacksAndMessages(null);
        ScheduleTick(InitialDelayMs);

        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        _isRunning = false;
        _handler.RemoveCallbacksAndMessages(null);
        base.OnDestroy();
    }

    private void ScheduleTick(int delayMs)
    {
        _handler.PostDelayed(OnPulseTick, delayMs);
    }

    private void OnPulseTick()
    {
        if (!_isRunning)
        {
            return;
        }

        var prefs = new AlarmPreferences(this);
        if (!prefs.AutoInductionEnabled)
        {
            _isRunning = false;
            StopSelf();
            return;
        }

        if (!BleTransmitter.Instance.IsTransmitting
            && BleTransmitter.HasAdvertisePermission(this)
            && BleTransmitter.IsBluetoothEnabled(this))
        {
            BleTransmitter.Instance.SendBurst(this, prefs.AutoCode, AutoBurstDurationMs);
        }

        int intervalMs = prefs.AutoInductionIntervalSec * 1000;
        ScheduleTick(intervalMs);
    }

    private void EnsureNotificationChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        var manager = GetSystemService(NotificationService) as NotificationManager;
        if (manager?.GetNotificationChannel(ChannelId) is not null)
        {
            return;
        }

        var channel = new NotificationChannel(ChannelId, "Autoinducción BLE Tacoma '97", NotificationImportance.Low)
        {
            Description = "Emite pulsos periódicos 0xE0 cuando la autoinducción opcional está habilitada.",
        };
        manager?.CreateNotificationChannel(channel);
    }

    private void PromoteToForeground(AlarmPreferences prefs)
    {
        Intent openIntent = new Intent(this, typeof(UI.MainActivity))
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        PendingIntent? pi = PendingIntent.GetActivity(
            this,
            0,
            openIntent,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        int smallIcon = Resources!.GetIdentifier("ic_tile_tacoma", "drawable", PackageName);
        if (smallIcon == 0)
        {
            smallIcon = ApplicationInfo!.Icon;
        }

        Notification.Builder builder = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        Notification notif = builder
            .SetContentTitle("Tacoma '97 — Autoinducción BLE activa")!
            .SetContentText($"Emitiendo 0x{prefs.AutoCode:X2} cada {prefs.AutoInductionIntervalSec} s (depende del módulo RF)")!
            .SetSmallIcon(smallIcon)!
            .SetOngoing(true)!
            .SetContentIntent(pi)!
            .Build()!;

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            StartForeground(NotificationId, notif, ForegroundService.TypeConnectedDevice);
        }
        else
        {
            StartForeground(NotificationId, notif);
        }
    }

    public static void SyncServiceState(Context context)
    {
        var prefs = new AlarmPreferences(context);
        var intent = new Intent(context, typeof(AutoInductionService));
        if (prefs.AutoInductionEnabled && BleTransmitter.HasAdvertisePermission(context))
        {
            intent.SetAction(ActionRefreshConfig);
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                context.StartForegroundService(intent);
            }
            else
            {
                context.StartService(intent);
            }
        }
        else
        {
            context.StopService(intent);
        }
    }
}
