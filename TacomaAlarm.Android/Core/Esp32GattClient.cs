using System.Text;
using Android.Bluetooth;
using Android.Bluetooth.LE;
using Android.Content;
using Android.OS;
using Java.Util;
using TacomaAlarm.Core;

namespace TacomaAlarm.AndroidApp.Core;

public enum Esp32ConnectionState
{
    Disconnected,
    Scanning,
    Connecting,
    Connected,
}

/// <summary>
/// Cliente BLE GATT bidireccional para TacomaAlarm Core ESP32 (Fase 2).
/// Soporta conexión directa por MAC o escaneo por UUID de servicio,
/// notificaciones en vivo de telemetría/eventos y comandos firmados con HMAC-SHA256.
/// </summary>
public sealed class Esp32GattClient
{
    public static Esp32GattClient Instance { get; } = new();

    private static readonly UUID ServiceUuid = UUID.FromString(Esp32Protocol.ServiceUuid)!;
    private static readonly UUID CharNonceUuid = UUID.FromString(Esp32Protocol.CharAuthNonceUuid)!;
    private static readonly UUID CharCmdUuid = UUID.FromString(Esp32Protocol.CharTxCmdUuid)!;
    private static readonly UUID CharTelemetryUuid = UUID.FromString(Esp32Protocol.CharRxTelemetryUuid)!;
    private static readonly UUID CharEventLogUuid = UUID.FromString(Esp32Protocol.CharEventLogUuid)!;
    private static readonly UUID CccdUuid = UUID.FromString(Esp32Protocol.CccdUuid)!;

    private readonly object _sync = new();
    private readonly Handler _mainHandler = new(Looper.MainLooper!);
    private readonly Queue<BluetoothGattCharacteristic> _notifyQueue = new();

    private BluetoothGatt? _gatt;
    private BluetoothLeScanner? _scanner;
    private ScanCallbackImpl? _scanCallback;
    private GattCallbackImpl? _gattCallback;

    private BluetoothGattCharacteristic? _charNonce;
    private BluetoothGattCharacteristic? _charCmd;
    private BluetoothGattCharacteristic? _charTelemetry;
    private BluetoothGattCharacteristic? _charEventLog;

    private byte[]? _currentNonce;
    private Context? _appContext;
    private bool _readNonceAfterNotify;
    private bool _userRequestedDisconnect;
    private string? _lastTargetMac;

    public Esp32ConnectionState State { get; private set; } = Esp32ConnectionState.Disconnected;
    public Esp32Telemetry? LastTelemetry { get; private set; }
    public string LastEventLine { get; private set; } = "Sin eventos aún";
    public string StatusText { get; private set; } = "Desconectado";
    public bool HasNonce => _currentNonce is { Length: Esp32Protocol.NonceLength };

    public event Action<Esp32ConnectionState, string>? OnStateChanged;
    public event Action<Esp32Telemetry>? OnTelemetryReceived;
    public event Action<string>? OnEventLogReceived;

    private Esp32GattClient() { }

    public void Connect(Context context, string? targetMac, bool useAutoConnect = false)
    {
        if (!BleTransmitter.HasConnectPermission(context))
        {
            UpdateState(Esp32ConnectionState.Disconnected, "Falta permiso Bluetooth");
            return;
        }

        _userRequestedDisconnect = false;
        _lastTargetMac = targetMac;
        _appContext = context.ApplicationContext ?? context;
        var mgr = (BluetoothManager?)_appContext.GetSystemService(Context.BluetoothService);
        var adapter = mgr?.Adapter;
        if (adapter is null || !adapter.IsEnabled)
        {
            UpdateState(Esp32ConnectionState.Disconnected, "Activa Bluetooth");
            return;
        }

        DisconnectInternal(notify: false);

        string cleanMac = (targetMac ?? string.Empty).Trim().ToUpperInvariant();
        if (BluetoothAdapter.CheckBluetoothAddress(cleanMac))
        {
            try
            {
                BluetoothDevice? dev = adapter.GetRemoteDevice(cleanMac);
                if (dev is not null)
                {
                    ConnectToDevice(dev, useAutoConnect ? $"Esperando {cleanMac}..." : $"Conectando a {cleanMac}...", useAutoConnect);
                    return;
                }
            }
            catch
            {
                // Fallback a escaneo BLE
            }
        }

        StartScan(adapter);
    }

    public void Disconnect()
    {
        _userRequestedDisconnect = true;
        DisconnectInternal(notify: true);
    }

    public bool SendCommand(AlarmPreferences prefs, Esp32Command cmd, byte param = 0)
    {
        BluetoothGatt? gatt;
        BluetoothGattCharacteristic? charCmd;
        byte[]? nonce;

        lock (_sync)
        {
            gatt = _gatt;
            charCmd = _charCmd;
            nonce = _currentNonce;
        }

        if (gatt is null || charCmd is null || State != Esp32ConnectionState.Connected)
        {
            return false;
        }

        byte[] payload;
        if (Esp32Protocol.TryParseHexKey(prefs.Esp32HmacKeyHex, out byte[] key32)
            && nonce is { Length: Esp32Protocol.NonceLength })
        {
            uint counter = prefs.NextEsp32CmdCounter();
            payload = Esp32Protocol.BuildSignedCommand(key32, nonce, cmd, counter, param);
        }
        else
        {
            payload = param == 0
                ? new byte[] { (byte)cmd }
                : new byte[] { (byte)cmd, param };
        }

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                int res = gatt.WriteCharacteristic(charCmd, payload, (int)GattWriteType.Default);
                return res == 0;
            }
            else
            {
#pragma warning disable CA1422
                charCmd.SetValue(payload);
                charCmd.WriteType = GattWriteType.Default;
                return gatt.WriteCharacteristic(charCmd);
#pragma warning restore CA1422
            }
        }
        catch
        {
            return false;
        }
    }

    private void StartScan(BluetoothAdapter adapter)
    {
        _scanner = adapter.BluetoothLeScanner;
        if (_scanner is null)
        {
            UpdateState(Esp32ConnectionState.Disconnected, "Escáner BLE no disponible");
            return;
        }

        UpdateState(Esp32ConnectionState.Scanning, "Buscando TacomaAlarm-ESP32...");
        _scanCallback = new ScanCallbackImpl(this);

        var filter = new ScanFilter.Builder()
            .SetDeviceName(Esp32Protocol.DefaultDeviceName)!
            .Build()!;
        var settings = new ScanSettings.Builder()
            .SetScanMode(Android.Bluetooth.LE.ScanMode.LowLatency)!
            .Build()!;

        try
        {
            _scanner.StartScan(new List<ScanFilter> { filter }, settings, _scanCallback);
            _mainHandler.PostDelayed(() =>
            {
                if (State == Esp32ConnectionState.Scanning)
                {
                    StopScan();
                    UpdateState(Esp32ConnectionState.Disconnected, "ESP32 no encontrada (verifica encendido)");
                }
            }, 8000);
        }
        catch (Exception ex)
        {
            UpdateState(Esp32ConnectionState.Disconnected, $"Error escaneo BLE: {ex.Message}");
        }
    }

    private void StopScan()
    {
        try
        {
            if (_scanner is not null && _scanCallback is not null)
            {
                _scanner.StopScan(_scanCallback);
            }
        }
        catch { }
        finally
        {
            _scanCallback = null;
        }
    }

    private void ConnectToDevice(BluetoothDevice device, string msg, bool useAutoConnect = false)
    {
        StopScan();
        if (_appContext is null) return;

        UpdateState(Esp32ConnectionState.Connecting, msg);
        _gattCallback = new GattCallbackImpl(this);
        try
        {
            _gatt = device.ConnectGatt(_appContext, useAutoConnect, _gattCallback, BluetoothTransports.Le);
            if (_gatt is null)
            {
                UpdateState(Esp32ConnectionState.Disconnected, "No se pudo abrir enlace GATT");
            }
        }
        catch (Exception ex)
        {
            UpdateState(Esp32ConnectionState.Disconnected, $"Error GATT: {ex.Message}");
        }
    }

    private void DisconnectInternal(bool notify)
    {
        StopScan();
        lock (_sync)
        {
            _notifyQueue.Clear();
            _charNonce = null;
            _charCmd = null;
            _charTelemetry = null;
            _charEventLog = null;
            _currentNonce = null;
            try { _gatt?.Disconnect(); } catch { }
            try { _gatt?.Close(); } catch { }
            _gatt = null;
        }

        if (notify)
        {
            UpdateState(Esp32ConnectionState.Disconnected, "Desconectado");
        }
    }

    private void UpdateState(Esp32ConnectionState state, string text)
    {
        State = state;
        StatusText = text;
        _mainHandler.Post(() => OnStateChanged?.Invoke(state, text));
    }

    private void HandleServicesDiscovered(BluetoothGatt gatt, GattStatus status)
    {
        if (status != GattStatus.Success)
        {
            DisconnectInternal(notify: false);
            UpdateState(Esp32ConnectionState.Disconnected, "Error descubriendo servicios GATT");
            return;
        }

        BluetoothGattService? svc = gatt.GetService(ServiceUuid);
        if (svc is null)
        {
            DisconnectInternal(notify: false);
            UpdateState(Esp32ConnectionState.Disconnected, "Servicio TacomaAlarm GATT no encontrado");
            return;
        }

        lock (_sync)
        {
            _charNonce = svc.GetCharacteristic(CharNonceUuid);
            _charCmd = svc.GetCharacteristic(CharCmdUuid);
            _charTelemetry = svc.GetCharacteristic(CharTelemetryUuid);
            _charEventLog = svc.GetCharacteristic(CharEventLogUuid);

            _notifyQueue.Clear();
            if (_charTelemetry is not null) _notifyQueue.Enqueue(_charTelemetry);
            if (_charNonce is not null) _notifyQueue.Enqueue(_charNonce);
            if (_charEventLog is not null) _notifyQueue.Enqueue(_charEventLog);
            _readNonceAfterNotify = _charNonce is not null;
        }

        UpdateState(Esp32ConnectionState.Connected, "Conectado · ESP32 GATT activo");
        ProcessNextNotificationDescriptor(gatt);
    }

    private void ProcessNextNotificationDescriptor(BluetoothGatt gatt)
    {
        BluetoothGattCharacteristic? next = null;
        bool shouldReadNonce = false;
        BluetoothGattCharacteristic? nonceChar = null;

        lock (_sync)
        {
            if (_notifyQueue.Count > 0)
            {
                next = _notifyQueue.Dequeue();
            }
            else if (_readNonceAfterNotify && _charNonce is not null)
            {
                _readNonceAfterNotify = false;
                shouldReadNonce = true;
                nonceChar = _charNonce;
            }
        }

        if (next is not null)
        {
            try
            {
                gatt.SetCharacteristicNotification(next, true);
                BluetoothGattDescriptor? cccd = next.GetDescriptor(CccdUuid);
                if (cccd is not null)
                {
                    byte[] enableVal = BluetoothGattDescriptor.EnableNotificationValue!.ToArray();
                    if (OperatingSystem.IsAndroidVersionAtLeast(33))
                    {
                        gatt.WriteDescriptor(cccd, enableVal);
                    }
                    else
                    {
#pragma warning disable CA1422
                        cccd.SetValue(enableVal);
                        gatt.WriteDescriptor(cccd);
#pragma warning restore CA1422
                    }
                    return;
                }
            }
            catch { }

            ProcessNextNotificationDescriptor(gatt);
            return;
        }

        if (shouldReadNonce && nonceChar is not null)
        {
            try { gatt.ReadCharacteristic(nonceChar); } catch { }
        }
    }

    private void HandleCharacteristicValue(BluetoothGattCharacteristic characteristic, byte[]? value)
    {
        if (value is null || value.Length == 0) return;

        UUID? uuid = characteristic.Uuid;
        if (uuid is null) return;

        if (uuid.Equals(CharNonceUuid) && value.Length == Esp32Protocol.NonceLength)
        {
            lock (_sync) { _currentNonce = value.ToArray(); }
        }
        else if (uuid.Equals(CharTelemetryUuid) && Esp32Protocol.TryParseTelemetry(value, out var telemetry))
        {
            LastTelemetry = telemetry;
            _mainHandler.Post(() => OnTelemetryReceived?.Invoke(telemetry));
        }
        else if (uuid.Equals(CharEventLogUuid))
        {
            string line = Encoding.UTF8.GetString(value).Trim();
            if (!string.IsNullOrEmpty(line))
            {
                LastEventLine = line;
                _mainHandler.Post(() => OnEventLogReceived?.Invoke(line));
            }
        }
    }

    private sealed class ScanCallbackImpl : ScanCallback
    {
        private readonly Esp32GattClient _owner;
        public ScanCallbackImpl(Esp32GattClient owner) => _owner = owner;

        public override void OnScanResult(ScanCallbackType callbackType, ScanResult? result)
        {
            if (result?.Device is not null && _owner.State == Esp32ConnectionState.Scanning)
            {
                _owner.ConnectToDevice(result.Device, $"Conectando a {result.Device.Address}...");
            }
        }
    }

    private sealed class GattCallbackImpl : BluetoothGattCallback
    {
        private readonly Esp32GattClient _owner;
        public GattCallbackImpl(Esp32GattClient owner) => _owner = owner;

        public override void OnConnectionStateChange(BluetoothGatt? gatt, GattStatus status, ProfileState newState)
        {
            if (gatt is null) return;
            if (newState == ProfileState.Connected && status == GattStatus.Success)
            {
                _owner.UpdateState(Esp32ConnectionState.Connecting, "Descubriendo servicios...");
                gatt.DiscoverServices();
            }
            else
            {
                _owner.DisconnectInternal(notify: false);
                if (!_owner._userRequestedDisconnect && _owner._appContext is not null)
                {
                    var prefs = new AlarmPreferences(_owner._appContext);
                    if (prefs.Esp32AutoConnect)
                    {
                        _owner.UpdateState(Esp32ConnectionState.Connecting, "Reconectando a ESP32...");
                        _owner._mainHandler.PostDelayed(() =>
                        {
                            if (!_owner._userRequestedDisconnect
                                && _owner.State != Esp32ConnectionState.Connected
                                && _owner._appContext is not null)
                            {
                                _owner.Connect(_owner._appContext, _owner._lastTargetMac ?? prefs.Esp32Mac, useAutoConnect: true);
                            }
                        }, 2500);
                        return;
                    }
                }
                _owner.UpdateState(Esp32ConnectionState.Disconnected, "Desconectado");
            }
        }

        public override void OnServicesDiscovered(BluetoothGatt? gatt, GattStatus status)
        {
            if (gatt is not null) _owner.HandleServicesDiscovered(gatt, status);
        }

        public override void OnDescriptorWrite(BluetoothGatt? gatt, BluetoothGattDescriptor? descriptor, GattStatus status)
        {
            if (gatt is not null) _owner.ProcessNextNotificationDescriptor(gatt);
        }

        public override void OnCharacteristicRead(BluetoothGatt gatt, BluetoothGattCharacteristic characteristic, byte[] value, GattStatus status)
        {
            if (status == GattStatus.Success) _owner.HandleCharacteristicValue(characteristic, value);
        }

        public override void OnCharacteristicChanged(BluetoothGatt gatt, BluetoothGattCharacteristic characteristic, byte[] value)
        {
            _owner.HandleCharacteristicValue(characteristic, value);
        }

#pragma warning disable CA1422
        public override void OnCharacteristicRead(BluetoothGatt? gatt, BluetoothGattCharacteristic? characteristic, GattStatus status)
        {
            if (status == GattStatus.Success && characteristic is not null)
            {
                _owner.HandleCharacteristicValue(characteristic, characteristic.GetValue());
            }
        }

        public override void OnCharacteristicChanged(BluetoothGatt? gatt, BluetoothGattCharacteristic? characteristic)
        {
            if (characteristic is not null)
            {
                _owner.HandleCharacteristicValue(characteristic, characteristic.GetValue());
            }
        }
#pragma warning restore CA1422
    }
}
