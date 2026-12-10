using Android;
using Android.Bluetooth;
using Android.Bluetooth.LE;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using TacomaAlarm.Core;

namespace TacomaAlarm.AndroidApp.Core;

public readonly record struct CommandStep(byte CmdCode, int DurationMs, int PauseAfterResetMs = 450);

/// <summary>
/// Transmisor BLE singleton para anuncios legacy compatibles con CarAlarm.apk (0xFFF0 + offset 15).
/// Previene condiciones de carrera en Android 15/16 usando callbacks separados y cola secuencial.
/// </summary>
public sealed class BleTransmitter
{
    private const int ResetDelayGapMs = 40;
    private const int ResetHoldDurationMs = 300;

    private static readonly Lazy<BleTransmitter> _lazy = new(() => new BleTransmitter());
    public static BleTransmitter Instance => _lazy.Value;

    private readonly object _sync = new();
    private readonly Handler _handler = new(Looper.MainLooper!);

    private SessionCallback? _cmdCallback;
    private SessionCallback? _resetCallback;
    private Action? _pendingFinishCallback;
    private long _sessionToken;
    private long _sequenceToken;
    private long _continuousStartMs;
    private bool _isContinuousActive;
    private bool _isTransmitting;

    public event Action<bool, byte>? OnStateChanged;
    public event Action<string>? OnError;
    public event Action<byte>? OnBurstCompleted;

    private BleTransmitter()
    {
    }

    public bool IsTransmitting
    {
        get
        {
            lock (_sync)
            {
                return _isTransmitting;
            }
        }
    }

    public static bool HasAdvertisePermission(Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            return true;
        }
        return context.CheckSelfPermission(Manifest.Permission.BluetoothAdvertise) == Permission.Granted;
    }

    public static bool HasConnectPermission(Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            return true;
        }
        return context.CheckSelfPermission(Manifest.Permission.BluetoothConnect) == Permission.Granted;
    }

    public static BluetoothAdapter? GetAdapter(Context context)
    {
        var manager = context.GetSystemService(Context.BluetoothService) as BluetoothManager;
        return manager?.Adapter;
    }

    public static bool IsBluetoothEnabled(Context context)
    {
        var adapter = GetAdapter(context);
        return adapter is not null && adapter.IsEnabled;
    }

    /// <summary>
    /// Transmite un comando en ráfaga con duración configurada y envía después el paquete reset (0x00).
    /// </summary>
    public bool SendBurst(Context context, byte cmdCode, int? durationMs = null, Action? onFinished = null)
    {
        var prefs = new AlarmPreferences(context);
        int duration = Math.Clamp(durationMs ?? prefs.SendDurationMs, 50, 4500);

        if (!TryStartAdvertisingInternal(context, prefs, cmdCode, isReset: false, out BluetoothLeAdvertiser? advertiser, out long token, out string? error))
        {
            NotifyError(error ?? "No se pudo iniciar la transmisión BLE.");
            onFinished?.Invoke();
            return false;
        }

        lock (_sync)
        {
            _isContinuousActive = false;
            _pendingFinishCallback = onFinished;
        }

        _handler.PostDelayed(() =>
        {
            StopCommandAndSendReset(context, advertiser!, prefs, cmdCode, token);
        }, duration);

        return true;
    }

    /// <summary>
    /// Transmite una secuencia ordenada de comandos BLE (ej. Botón 3 -> Botón 1),
    /// enviando el paquete reset (0x00) tras cada paso y respetando la pausa intermedia.
    /// </summary>
    public bool SendSequence(
        Context context,
        IReadOnlyList<CommandStep> steps,
        Action<int, byte>? onStepStarted = null,
        Action? onFinished = null)
    {
        if (steps is null || steps.Count == 0)
        {
            onFinished?.Invoke();
            return false;
        }

        long seqToken;
        lock (_sync)
        {
            _sequenceToken++;
            seqToken = _sequenceToken;
            _isContinuousActive = false;
            _pendingFinishCallback = onFinished;
        }

        return ExecuteSequenceStep(context, steps, 0, seqToken, onStepStarted, onFinished);
    }

    private bool ExecuteSequenceStep(
        Context context,
        IReadOnlyList<CommandStep> steps,
        int index,
        long seqToken,
        Action<int, byte>? onStepStarted,
        Action? onFinished)
    {
        var prefs = new AlarmPreferences(context);
        CommandStep step = steps[index];
        int duration = Math.Clamp(step.DurationMs, 50, 4500);
        int pauseAfterResetMs = Math.Clamp(step.PauseAfterResetMs, 100, 3000);
        bool isLastStep = index == steps.Count - 1;

        if (!TryStartAdvertisingInternal(
                context,
                prefs,
                step.CmdCode,
                isReset: false,
                out BluetoothLeAdvertiser? advertiser,
                out long token,
                out string? error,
                preserveSequenceToken: seqToken))
        {
            lock (_sync)
            {
                if (seqToken == _sequenceToken)
                {
                    _isTransmitting = false;
                    _pendingFinishCallback = null;
                }
            }
            if (!string.IsNullOrWhiteSpace(error))
            {
                NotifyError(error);
            }
            OnStateChanged?.Invoke(false, step.CmdCode);
            onFinished?.Invoke();
            return false;
        }

        onStepStarted?.Invoke(index, step.CmdCode);

        _handler.PostDelayed(() =>
        {
            if (isLastStep)
            {
                StopCommandAndSendReset(context, advertiser!, prefs, step.CmdCode, token);
                return;
            }

            StopCommandAndSendReset(
                context,
                advertiser!,
                prefs,
                step.CmdCode,
                token,
                onResetFinished: () =>
                {
                    lock (_sync)
                    {
                        if (seqToken != _sequenceToken)
                        {
                            return;
                        }
                    }

                    OnStateChanged?.Invoke(false, step.CmdCode);

                    _handler.PostDelayed(() =>
                    {
                        lock (_sync)
                        {
                            if (seqToken != _sequenceToken)
                            {
                                return;
                            }
                        }

                        ExecuteSequenceStep(context, steps, index + 1, seqToken, onStepStarted, onFinished);
                    }, pauseAfterResetMs);
                });
        }, duration);

        return true;
    }

    /// <summary>
    /// Inicia transmisión continua al presionar (para Study Mode 0x17 o Freq 0x14).
    /// </summary>
    public bool StartContinuous(Context context, byte cmdCode)
    {
        var prefs = new AlarmPreferences(context);
        if (!TryStartAdvertisingInternal(context, prefs, cmdCode, isReset: false, out _, out _, out string? error))
        {
            NotifyError(error ?? "No se pudo iniciar la transmisión continua BLE.");
            return false;
        }

        lock (_sync)
        {
            _isContinuousActive = true;
            _continuousStartMs = SystemClock.ElapsedRealtime();
            _pendingFinishCallback = null;
        }

        return true;
    }

    /// <summary>
    /// Detiene la transmisión continua respetando SendDurationMs mínimo y emite el paquete reset.
    /// </summary>
    public void StopContinuous(Context context, byte cmdCode, Action? onFinished = null)
    {
        var prefs = new AlarmPreferences(context);
        long token;
        long elapsed;
        bool wasContinuous;

        lock (_sync)
        {
            wasContinuous = _isContinuousActive;
            _isContinuousActive = false;
            token = _sessionToken;
            elapsed = SystemClock.ElapsedRealtime() - _continuousStartMs;
            if (onFinished is not null)
            {
                _pendingFinishCallback = onFinished;
            }
        }

        if (!wasContinuous)
        {
            onFinished?.Invoke();
            return;
        }

        var adapter = GetAdapter(context);
        var advertiser = adapter?.BluetoothLeAdvertiser;
        if (advertiser is null)
        {
            CompleteSession(token, cmdCode, notifyBurst: false);
            return;
        }

        int minDuration = prefs.SendDurationMs;
        long remaining = Math.Max(0, minDuration - elapsed);
        if (remaining > 0)
        {
            _handler.PostDelayed(() =>
            {
                StopCommandAndSendReset(context, advertiser, prefs, cmdCode, token);
            }, remaining);
        }
        else
        {
            StopCommandAndSendReset(context, advertiser, prefs, cmdCode, token);
        }
    }

    private bool TryStartAdvertisingInternal(
        Context context,
        AlarmPreferences prefs,
        byte cmdCode,
        bool isReset,
        out BluetoothLeAdvertiser? advertiserOut,
        out long tokenOut,
        out string? errorMessage,
        long? preserveSequenceToken = null)
    {
        advertiserOut = null;
        tokenOut = 0;
        errorMessage = null;

        if (!context.PackageManager!.HasSystemFeature(PackageManager.FeatureBluetoothLe))
        {
            errorMessage = "Este dispositivo no soporta Bluetooth Low Energy.";
            return false;
        }

        if (!HasAdvertisePermission(context))
        {
            errorMessage = "Falta el permiso Bluetooth Advertise.";
            return false;
        }

        var adapter = GetAdapter(context);
        if (adapter is null || !adapter.IsEnabled)
        {
            errorMessage = "El Bluetooth está desactivado.";
            return false;
        }

        var advertiser = adapter.BluetoothLeAdvertiser;
        if (advertiser is null)
        {
            errorMessage = "El adaptador no permite emitir anuncios BLE.";
            return false;
        }

        byte[] rfPayload = BleProtocolEncoder.BuildCommandPayload(prefs.GetIdentityBytes(), cmdCode, isReset);

        // CRÍTICO: SetConnectable(true) fuerza al stack de Android a incluir 02 01 06 (3B Flags)
        // para mantener exactamente PDU_EXHEADER_LENGTH = 15 en el Canal BLE 37.
        AdvertiseSettings settings = new AdvertiseSettings.Builder()!
            .SetAdvertiseMode(AdvertiseMode.LowLatency)!
            .SetConnectable(true)!
            .SetTimeout(0)!
            .SetTxPowerLevel(AdvertiseTx.PowerHigh)!
            .Build()!;

        AdvertiseData data = new AdvertiseData.Builder()!
            .SetIncludeDeviceName(false)!
            .SetIncludeTxPowerLevel(false)!
            .AddManufacturerData(BleProtocolEncoder.ManufacturerId, rfPayload)!
            .Build()!;

        SessionCallback newCallback;
        lock (_sync)
        {
            if (preserveSequenceToken.HasValue)
            {
                if (preserveSequenceToken.Value != _sequenceToken)
                {
                    errorMessage = null;
                    return false;
                }
            }
            else
            {
                _sequenceToken++;
            }

            _handler.RemoveCallbacksAndMessages(null);
            SafeStopAllLocked(advertiser);

            _sessionToken++;
            tokenOut = _sessionToken;
            newCallback = new SessionCallback(this, tokenOut, isReset, cmdCode);
            if (isReset)
            {
                _resetCallback = newCallback;
            }
            else
            {
                _cmdCallback = newCallback;
                _isTransmitting = true;
            }
        }

        try
        {
            advertiser.StartAdvertising(settings, data, newCallback);
            advertiserOut = advertiser;
            if (!isReset)
            {
                OnStateChanged?.Invoke(true, cmdCode);
            }
            return true;
        }
        catch (Java.Lang.SecurityException ex)
        {
            errorMessage = $"Permiso BLE denegado: {ex.Message}";
        }
        catch (Exception ex)
        {
            errorMessage = $"Error BLE al anunciar: {ex.Message}";
        }

        lock (_sync)
        {
            if (_sessionToken == tokenOut)
            {
                _isTransmitting = false;
                _cmdCallback = null;
                _resetCallback = null;
            }
        }
        OnStateChanged?.Invoke(false, cmdCode);
        return false;
    }

    private void StopCommandAndSendReset(
        Context context,
        BluetoothLeAdvertiser advertiser,
        AlarmPreferences prefs,
        byte cmdCode,
        long token,
        Action? onResetFinished = null)
    {
        lock (_sync)
        {
            if (token != _sessionToken)
            {
                return;
            }

            SafeStopCallback(advertiser, _cmdCallback);
            _cmdCallback = null;
        }

        _handler.PostDelayed(() =>
        {
            lock (_sync)
            {
                if (token != _sessionToken)
                {
                    return;
                }
            }

            if (!HasAdvertisePermission(context) || !IsBluetoothEnabled(context))
            {
                CompleteSession(token, cmdCode, notifyBurst: onResetFinished is null);
                return;
            }

            byte[] resetPayload = BleProtocolEncoder.BuildCommandPayload(prefs.GetIdentityBytes(), 0x00, isReset: true);
            AdvertiseSettings settings = new AdvertiseSettings.Builder()!
                .SetAdvertiseMode(AdvertiseMode.LowLatency)!
                .SetConnectable(true)!
                .SetTimeout(0)!
                .SetTxPowerLevel(AdvertiseTx.PowerHigh)!
                .Build()!;

            AdvertiseData data = new AdvertiseData.Builder()!
                .SetIncludeDeviceName(false)!
                .SetIncludeTxPowerLevel(false)!
                .AddManufacturerData(BleProtocolEncoder.ManufacturerId, resetPayload)!
                .Build()!;

            var resetCb = new SessionCallback(this, token, isReset: true, 0x00);
            lock (_sync)
            {
                if (token != _sessionToken)
                {
                    return;
                }
                _resetCallback = resetCb;
            }

            try
            {
                advertiser.StartAdvertising(settings, data, resetCb);
            }
            catch
            {
                CompleteSession(token, cmdCode, notifyBurst: onResetFinished is null);
                return;
            }

            _handler.PostDelayed(() =>
            {
                lock (_sync)
                {
                    if (token != _sessionToken)
                    {
                        return;
                    }
                    SafeStopCallback(advertiser, _resetCallback);
                    _resetCallback = null;
                }
                if (onResetFinished is not null)
                {
                    onResetFinished();
                }
                else
                {
                    CompleteSession(token, cmdCode, notifyBurst: true);
                }
            }, ResetHoldDurationMs);
        }, ResetDelayGapMs);
    }

    private void CompleteSession(long token, byte cmdCode, bool notifyBurst)
    {
        Action? finished = null;
        lock (_sync)
        {
            if (token != _sessionToken)
            {
                return;
            }
            _isTransmitting = false;
            finished = _pendingFinishCallback;
            _pendingFinishCallback = null;
        }

        OnStateChanged?.Invoke(false, cmdCode);
        if (notifyBurst)
        {
            OnBurstCompleted?.Invoke(cmdCode);
        }
        finished?.Invoke();
    }

    private void SafeStopAllLocked(BluetoothLeAdvertiser advertiser)
    {
        SafeStopCallback(advertiser, _cmdCallback);
        _cmdCallback = null;
        SafeStopCallback(advertiser, _resetCallback);
        _resetCallback = null;
    }

    private static void SafeStopCallback(BluetoothLeAdvertiser advertiser, SessionCallback? callback)
    {
        if (callback is null)
        {
            return;
        }

        try
        {
            advertiser.StopAdvertising(callback);
        }
        catch
        {
            // Ignora errores si el adaptador ya detuvo el anuncio o se apagó BT.
        }
    }

    private void NotifyFailureFromCallback(long token, bool isReset, AdvertiseFailure errorCode)
    {
        if (isReset)
        {
            return;
        }

        lock (_sync)
        {
            if (token != _sessionToken)
            {
                return;
            }
        }

        string reason = errorCode switch
        {
            AdvertiseFailure.TooManyAdvertisers => "Demasiados anunciantes BLE activos en el teléfono.",
            AdvertiseFailure.AlreadyStarted => "Ya hay una transmisión BLE en curso.",
            AdvertiseFailure.DataTooLarge => "La trama BLE excede el tamaño permitido.",
            AdvertiseFailure.FeatureUnsupported => "El chip Bluetooth no soporta Advertising BLE.",
            _ => $"Error interno BLE ({errorCode}).",
        };
        NotifyError(reason);
    }

    private void NotifyError(string message)
    {
        _handler.Post(() => OnError?.Invoke(message));
    }

    private sealed class SessionCallback : AdvertiseCallback
    {
        private readonly BleTransmitter _owner;
        private readonly long _token;
        private readonly bool _isReset;

        public SessionCallback(BleTransmitter owner, long token, bool isReset, byte _)
        {
            _owner = owner;
            _token = token;
            _isReset = isReset;
        }

        public override void OnStartSuccess(AdvertiseSettings? settingsInEffect)
        {
            base.OnStartSuccess(settingsInEffect);
        }

        public override void OnStartFailure(AdvertiseFailure errorCode)
        {
            base.OnStartFailure(errorCode);
            _owner.NotifyFailureFromCallback(_token, _isReset, errorCode);
        }
    }
}
