namespace TacomaAlarm.Core;

public enum ProximityZone
{
    Unknown,
    Near,
    Far,
}

public enum ProximityAction
{
    None,
    UnlockDoorsOnly,
    LockDoorsOnly,
}

/// <summary>
/// Motor determinista de proximidad manos libres por RSSI con suavizado EMA,
/// histéresis, temporizador de permanencia y bloqueo estricto cuando Ignición == ON.
/// </summary>
public sealed class Esp32ProximityEngine
{
    private const double EmaAlpha = 0.35;
    private const long UnlockHoldMs = 2000;
    private const long LockHoldMs = 8000;
    private const long ActionCooldownMs = 20000;

    public int UnlockThresholdDbm { get; set; } = -65;
    public int LockThresholdDbm { get; set; } = -85;
    public double SmoothedRssi { get; private set; }
    public bool HasSample { get; private set; }
    public ProximityZone Zone { get; private set; } = ProximityZone.Unknown;

    private long _nearSinceMs;
    private long _farSinceMs;
    private long _lastActionMs = -ActionCooldownMs;

    public void Reset()
    {
        HasSample = false;
        SmoothedRssi = 0;
        Zone = ProximityZone.Unknown;
        _nearSinceMs = 0;
        _farSinceMs = 0;
    }

    public ProximityAction Update(sbyte rssiDbm, bool ignitionOn, long nowMs)
    {
        // Ignorar muestras inválidas (0 dBm) o vehículo encendido (fail-safe vial)
        if (rssiDbm >= 0 || ignitionOn)
        {
            _nearSinceMs = 0;
            _farSinceMs = 0;
            return ProximityAction.None;
        }

        SmoothedRssi = HasSample
            ? (EmaAlpha * rssiDbm) + ((1.0 - EmaAlpha) * SmoothedRssi)
            : rssiDbm;
        HasSample = true;

        bool inCooldown = (nowMs - _lastActionMs) < ActionCooldownMs;

        if (SmoothedRssi >= UnlockThresholdDbm)
        {
            _farSinceMs = 0;
            if (_nearSinceMs == 0) _nearSinceMs = nowMs;

            if (Zone != ProximityZone.Near && !inCooldown && (nowMs - _nearSinceMs) >= UnlockHoldMs)
            {
                Zone = ProximityZone.Near;
                _lastActionMs = nowMs;
                return ProximityAction.UnlockDoorsOnly;
            }
        }
        else if (SmoothedRssi <= LockThresholdDbm)
        {
            _nearSinceMs = 0;
            if (_farSinceMs == 0) _farSinceMs = nowMs;

            if (Zone != ProximityZone.Far && !inCooldown && (nowMs - _farSinceMs) >= LockHoldMs)
            {
                Zone = ProximityZone.Far;
                _lastActionMs = nowMs;
                return ProximityAction.LockDoorsOnly;
            }
        }
        else
        {
            // Banda muerta de histéresis: reinicia temporizadores sin cambiar zona
            _nearSinceMs = 0;
            _farSinceMs = 0;
        }

        return ProximityAction.None;
    }
}
