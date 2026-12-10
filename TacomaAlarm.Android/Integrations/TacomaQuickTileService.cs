using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.Service.QuickSettings;
using TacomaAlarm.AndroidApp.Core;

namespace TacomaAlarm.AndroidApp.Integrations;

/// <summary>
/// Acceso rápido en el panel de notificaciones para alternar Bloquear / Desbloquear Tacoma '97.
/// </summary>
[Service(
    Name = "com.tacoma97.caralarm.TacomaQuickTileService",
    Exported = true,
    Permission = "android.permission.BIND_QUICK_SETTINGS_TILE",
    Icon = "@drawable/ic_tile_tacoma",
    Label = "@string/tile_label")]
[IntentFilter(new[] { ActionQsTile })]
public sealed class TacomaQuickTileService : TileService
{
    public override void OnStartListening()
    {
        base.OnStartListening();
        SyncTile();
    }

    public override void OnClick()
    {
        base.OnClick();

        if (!BleTransmitter.HasAdvertisePermission(this) || !BleTransmitter.IsBluetoothEnabled(this))
        {
            OpenMainActivity();
            return;
        }

        var prefs = new AlarmPreferences(this);
        bool currentlyArmed = prefs.LastCommandState == AlarmStateNames.Armed;
        byte cmdCode = currentlyArmed ? prefs.UnlockCode : prefs.LockCode;
        FeedbackPattern pattern = currentlyArmed ? FeedbackPattern.Unlock : FeedbackPattern.Lock;

        FeedbackHelper.TriggerHaptic(this, pattern);
        bool started = BleTransmitter.Instance.SendBurst(this, cmdCode, onFinished: () =>
        {
            prefs.RecordSentCommand(cmdCode);
            SyncTile();
            TacomaWidgetProvider.RequestUpdate(this);
        });

        if (started && QsTile is not null)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                QsTile.Subtitle = currentlyArmed ? "Abriendo..." : "Armando...";
            }
            QsTile.UpdateTile();
        }
    }

    private void SyncTile()
    {
        Tile? tile = QsTile;
        if (tile is null)
        {
            return;
        }

        tile.Icon = Icon.CreateWithResource(this, Resource.Drawable.ic_tile_tacoma);
        tile.Label = "Tacoma '97";

        if (!BleTransmitter.HasAdvertisePermission(this))
        {
            tile.State = TileState.Unavailable;
            SetTileSubtitle(tile, "Falta permiso");
            tile.UpdateTile();
            return;
        }

        if (!BleTransmitter.IsBluetoothEnabled(this))
        {
            tile.State = TileState.Unavailable;
            SetTileSubtitle(tile, "Activar BT");
            tile.UpdateTile();
            return;
        }

        var prefs = new AlarmPreferences(this);
        switch (prefs.LastCommandState)
        {
            case AlarmStateNames.Armed:
                tile.State = TileState.Active;
                SetTileSubtitle(tile, "Armada • Motor");
                break;
            case AlarmStateNames.Muted:
                tile.State = TileState.Active;
                SetTileSubtitle(tile, "Silencio");
                break;
            case AlarmStateNames.Disarmed:
                tile.State = TileState.Inactive;
                SetTileSubtitle(tile, "Desarmada");
                break;
            default:
                tile.State = TileState.Inactive;
                SetTileSubtitle(tile, "Listo (Tocar)");
                break;
        }

        tile.UpdateTile();
    }

    private static void SetTileSubtitle(Tile tile, string subtitle)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            tile.Subtitle = subtitle;
        }
    }

    private void OpenMainActivity()
    {
        Intent intent = new Intent(this, typeof(UI.MainActivity))
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);

        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            PendingIntent pi = PendingIntent.GetActivity(
                this,
                21,
                intent,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
            StartActivityAndCollapse(pi);
        }
        else
        {
#pragma warning disable CA1422
            StartActivityAndCollapse(intent);
#pragma warning restore CA1422
        }
    }

    public static void RequestRefresh(Context context)
    {
        try
        {
            var component = new ComponentName(context, Java.Lang.Class.FromType(typeof(TacomaQuickTileService)));
            RequestListeningState(context, component);
        }
        catch
        {
            // Ignora si el tile aún no ha sido agregado por el usuario.
        }
    }
}
