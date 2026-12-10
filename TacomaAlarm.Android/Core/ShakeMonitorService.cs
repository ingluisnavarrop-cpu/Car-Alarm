using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Hardware;
using Android.OS;

namespace TacomaAlarm.AndroidApp.Core;

/// <summary>
/// Foreground Service opcional (connectedDevice) para detectar agitado y transmitir ShakeCode (0xD0).
/// </summary>
[Service(
    Name = "com.tacoma97.caralarm.ShakeMonitorService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeConnectedDevice)]
public sealed class ShakeMonitorService : Service, ISensorEventListener
{
    public const string ActionRefreshConfig = "com.tacoma97.caralarm.ACTION_REFRESH_SHAKE";
    private const string ChannelId = "tacoma_shake_channel";
    private const int NotificationId = 9701;

    private SensorManager? _sensorManager;
    private Sensor? _accelerometer;
    private readonly Handler _handler = new(Looper.MainLooper!);

    private long _lastSampleMs;
    private int _peakCount;
    private bool _isBurstCooldown;
    private float _threshold = 25f;

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        EnsureNotificationChannel();
        PromoteToForeground();

        _sensorManager = GetSystemService(SensorService) as SensorManager;
        _accelerometer = _sensorManager?.GetDefaultSensor(SensorType.Accelerometer);
        RefreshThreshold();

        if (_accelerometer is not null)
        {
            _sensorManager?.RegisterListener(this, _accelerometer, SensorDelay.Normal);
        }
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        PromoteToForeground();
        RefreshThreshold();

        var prefs = new AlarmPreferences(this);
        if (!prefs.ShakeEnabled)
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        _handler.RemoveCallbacksAndMessages(null);
        if (_sensorManager is not null)
        {
            _sensorManager.UnregisterListener(this);
        }
        base.OnDestroy();
    }

    public void OnAccuracyChanged(Sensor? sensor, SensorStatus accuracy)
    {
    }

    public void OnSensorChanged(SensorEvent? e)
    {
        if (e?.Values is null || e.Values.Count < 3)
        {
            return;
        }

        long now = SystemClock.ElapsedRealtime();
        if (now - _lastSampleMs <= 100)
        {
            return;
        }
        _lastSampleMs = now;

        var prefs = new AlarmPreferences(this);
        if (!prefs.ShakeEnabled)
        {
            StopSelf();
            return;
        }

        float x = MathF.Abs(e.Values[0]);
        float y = MathF.Abs(e.Values[1]);
        float z = MathF.Abs(e.Values[2]);

        if (x < _threshold && y < _threshold && z < _threshold)
        {
            return;
        }

        _peakCount++;
        _handler.RemoveCallbacks(ResetShakeWindow);

        if (_peakCount >= 2 && !_isBurstCooldown)
        {
            _isBurstCooldown = true;
            FeedbackHelper.Play(this, FeedbackPattern.Lock);
            BleTransmitter.Instance.SendBurst(this, prefs.ShakeCode, 1500);
            _handler.PostDelayed(ResetShakeWindow, 1500);
        }
        else
        {
            _handler.PostDelayed(ResetShakeWindow, 1500);
        }
    }

    private void ResetShakeWindow()
    {
        _peakCount = 0;
        _isBurstCooldown = false;
    }

    private void RefreshThreshold()
    {
        var prefs = new AlarmPreferences(this);
        _threshold = prefs.GetShakeThreshold();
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

        var channel = new NotificationChannel(ChannelId, "Agitar Tacoma '97", NotificationImportance.Low)
        {
            Description = "Mantiene activo el detector de agitado para bloquear o desbloquear la alarma.",
        };
        manager?.CreateNotificationChannel(channel);
    }

    private void PromoteToForeground()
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
            .SetContentTitle("Tacoma '97 — Agitar activo")!
            .SetContentText("Agita el teléfono para enviar código de alarma (0xD0)")!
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
        var intent = new Intent(context, typeof(ShakeMonitorService));
        if (prefs.ShakeEnabled && BleTransmitter.HasAdvertisePermission(context))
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
