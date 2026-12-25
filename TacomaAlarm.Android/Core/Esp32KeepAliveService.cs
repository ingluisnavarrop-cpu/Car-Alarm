using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using TacomaAlarm.Core;

namespace TacomaAlarm.AndroidApp.Core;

/// <summary>
/// Foreground Service ligero (connectedDevice) para mantener viva la conexión BLE GATT
/// con la ESP32 cuando el usuario sale de TacomaAlarm o apaga la pantalla en Android 12–16.
/// </summary>
[Service(
    Name = "com.tacoma97.caralarm.Esp32KeepAliveService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeConnectedDevice)]
public sealed class Esp32KeepAliveService : Service
{
    public const string ActionDisconnect = "com.tacoma97.caralarm.ACTION_DISCONNECT_ESP32";
    private const string ChannelId = "tacoma_esp32_channel";
    private const int NotificationId = 9703;

    private readonly Esp32ProximityEngine _proximityEngine = new();

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        EnsureNotificationChannel();
        PromoteToForeground("Co-Piloto ESP32 en enlace...");
        Esp32GattClient.Instance.OnStateChanged += HandleEsp32StateChanged;
        Esp32GattClient.Instance.OnTelemetryReceived += HandleEsp32Telemetry;
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var prefs = new AlarmPreferences(this);

        if (intent?.Action == ActionDisconnect)
        {
            prefs.Esp32AutoConnect = false;
            Esp32GattClient.Instance.Disconnect();
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        PromoteToForeground(Esp32GattClient.Instance.StatusText);

        if (!prefs.Esp32AutoConnect || !BleTransmitter.HasConnectPermission(this))
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        if (Esp32GattClient.Instance.State == Esp32ConnectionState.Disconnected)
        {
            Esp32GattClient.Instance.Connect(this, prefs.Esp32Mac);
        }

        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        Esp32GattClient.Instance.OnStateChanged -= HandleEsp32StateChanged;
        Esp32GattClient.Instance.OnTelemetryReceived -= HandleEsp32Telemetry;
        base.OnDestroy();
    }

    private void HandleEsp32Telemetry(Esp32Telemetry telemetry)
    {
        var prefs = new AlarmPreferences(this);
        if (!prefs.Esp32ProximityEnabled)
        {
            _proximityEngine.Reset();
            return;
        }

        var (unlockDbm, lockDbm) = prefs.GetEsp32ProximityThresholds();
        _proximityEngine.UnlockThresholdDbm = unlockDbm;
        _proximityEngine.LockThresholdDbm = lockDbm;

        var action = _proximityEngine.Update(telemetry.Rssi, telemetry.IgnitionOn, SystemClock.ElapsedRealtime());
        if (action == ProximityAction.UnlockDoorsOnly)
        {
            Esp32GattClient.Instance.SendCommand(prefs, Esp32Command.UnlockDoorsOnly);
            HandleEsp32StateChanged(Esp32ConnectionState.Connected, $"Proximidad: Abrir seguros ({telemetry.Rssi} dBm)");
        }
        else if (action == ProximityAction.LockDoorsOnly)
        {
            Esp32GattClient.Instance.SendCommand(prefs, Esp32Command.LockDoorsOnly);
            HandleEsp32StateChanged(Esp32ConnectionState.Connected, $"Proximidad: Cerrar seguros ({telemetry.Rssi} dBm)");
        }
    }

    private void HandleEsp32StateChanged(Esp32ConnectionState state, string text)
    {
        try
        {
            var mgr = (NotificationManager?)GetSystemService(NotificationService);
            mgr?.Notify(NotificationId, BuildNotification(text));
        }
        catch { }
    }

    private void PromoteToForeground(string statusText)
    {
        Notification notification = BuildNotification(statusText);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            StartForeground(NotificationId, notification, ForegroundService.TypeConnectedDevice);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }
    }

    private Notification BuildNotification(string statusText)
    {
        var launchIntent = PackageManager?.GetLaunchIntentForPackage(PackageName ?? string.Empty);
        var pendingIntent = launchIntent is null
            ? null
            : PendingIntent.GetActivity(this, 0, launchIntent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        var builder = new Notification.Builder(this, ChannelId)
            .SetContentTitle("Tacoma '97 · Co-Piloto ESP32")
            .SetContentText(string.IsNullOrWhiteSpace(statusText) ? "Enlace BLE activo" : statusText)
            .SetSmallIcon(Resource.Mipmap.ic_launcher)
            .SetOngoing(true)
            .SetOnlyAlertOnce(true);

        if (pendingIntent is not null)
        {
            builder.SetContentIntent(pendingIntent);
        }

        var disconnectIntent = new Intent(this, typeof(Esp32KeepAliveService));
        disconnectIntent.SetAction(ActionDisconnect);
        var disconnectPi = PendingIntent.GetService(
            this,
            1,
            disconnectIntent,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        var disconnectAction = new Notification.Action.Builder(
            Android.Graphics.Drawables.Icon.CreateWithResource(this, Android.Resource.Drawable.IcMenuCloseClearCancel),
            "Desconectar",
            disconnectPi).Build();
        builder.AddAction(disconnectAction);

        return builder.Build();
    }

    private void EnsureNotificationChannel()
    {
        var mgr = (NotificationManager?)GetSystemService(NotificationService);
        if (mgr is null || mgr.GetNotificationChannel(ChannelId) is not null) return;

        var ch = new NotificationChannel(ChannelId, "Co-Piloto ESP32", NotificationImportance.Min)
        {
            Description = "Mantiene activa la conexión BLE con la ESP32 de la Tacoma en segundo plano",
        };
        ch.SetShowBadge(false);
        mgr.CreateNotificationChannel(ch);
    }

    public static void SyncServiceState(Context context)
    {
        var prefs = new AlarmPreferences(context);
        var intent = new Intent(context, typeof(Esp32KeepAliveService));
        if (prefs.Esp32AutoConnect && BleTransmitter.HasConnectPermission(context))
        {
            try
            {
                context.StartForegroundService(intent);
            }
            catch { }
        }
        else
        {
            try
            {
                context.StopService(intent);
            }
            catch { }
        }
    }
}
