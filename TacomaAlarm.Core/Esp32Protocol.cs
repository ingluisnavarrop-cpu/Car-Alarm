using System.Buffers.Binary;
using System.Security.Cryptography;

namespace TacomaAlarm.Core;

public enum Esp32Command : byte
{
    Ping = 0x01,
    LockDoorsOnly = 0x10,
    UnlockDoorsOnly = 0x11,
    FlashLights = 0x12,
    AuxPulse = 0x13,
    ArrivingHome = 0x14,
    GetLog = 0x20,
    ClearLog = 0x21,
    SetLockPulse = 0x30,
    SetLightsSec = 0x31,
    SetNovaChannel = 0x32,
    SetStrictAuth = 0x33,
    SetNovaMac = 0x34,
    SetAutoArrive = 0x35,
    StartOta = 0x40,
    StopOta = 0x41,
}

public readonly record struct Esp32Telemetry(
    byte Version,
    ushort BatteryMv,
    byte InputMask,
    byte RelayMask,
    short TempC_x10,
    sbyte Rssi,
    uint UptimeSec,
    byte LastEvent,
    byte Flags)
{
    public double BatteryVolts => BatteryMv / 1000.0;
    public bool HasVehiclePower => BatteryMv >= 6000;

    public bool IgnitionOn => (InputMask & (1 << 0)) != 0;
    public bool DoorOpen => (InputMask & (1 << 1)) != 0;
    public bool HoodOpen => (InputMask & (1 << 2)) != 0;
    public bool Armed => (InputMask & (1 << 3)) != 0;
    public bool SirenActive => (InputMask & (1 << 4)) != 0;
    public bool AuxInput => (InputMask & (1 << 5)) != 0;

    public bool OtaActive => (Flags & (1 << 0)) != 0;
    public bool HasBme280 => (Flags & (1 << 1)) != 0;
    public bool HasMpu6050 => (Flags & (1 << 2)) != 0;
    public bool NovaConfigured => (Flags & (1 << 3)) != 0;
    public bool AutoArriveOn => (Flags & (1 << 4)) != 0;

    public bool HasTemperature => TempC_x10 != short.MinValue;
    public double TemperatureC => TempC_x10 / 10.0;
}

/// <summary>
/// Contrato binario BLE GATT + HMAC-SHA256 para TacomaAlarm ESP32 Fase 2.
/// Coincide bit a bit con Firmware/TacomaAlarm-ESP32/include/BleProtocol.h y Security.cpp.
/// </summary>
public static class Esp32Protocol
{
    public const string DefaultDeviceName = "TacomaAlarm-ESP32";
    public const string DefaultEsp32Mac = "20:50:0D:DA:45:FE";

    public const string ServiceUuid = "7a630001-9719-4c61-b2a0-7461636f6d61";
    public const string CharAuthNonceUuid = "7a630002-9719-4c61-b2a0-7461636f6d61";
    public const string CharTxCmdUuid = "7a630003-9719-4c61-b2a0-7461636f6d61";
    public const string CharRxTelemetryUuid = "7a630004-9719-4c61-b2a0-7461636f6d61";
    public const string CharEventLogUuid = "7a630005-9719-4c61-b2a0-7461636f6d61";
    public const string CccdUuid = "00002902-0000-1000-8000-00805f9b34fb";

    public const int TelemetryPacketLength = 16;
    public const int NonceLength = 16;
    public const int KeyLength = 32;
    public const int SignedCommandLength = 22;
    public const int SignedMacCommandLength = 27;

    public static bool TryParseTelemetry(ReadOnlySpan<byte> data, out Esp32Telemetry telemetry)
    {
        if (data.Length < TelemetryPacketLength)
        {
            telemetry = default;
            return false;
        }

        byte version = data[0];
        ushort batteryMv = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(1, 2));
        byte inputMask = data[3];
        byte relayMask = data[4];
        short tempX10 = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(5, 2));
        sbyte rssi = unchecked((sbyte)data[7]);
        uint uptimeSec = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8, 4));
        byte lastEvent = data[12];
        byte flags = data[13];

        telemetry = new Esp32Telemetry(version, batteryMv, inputMask, relayMask, tempX10, rssi, uptimeSec, lastEvent, flags);
        return version == 1;
    }

    public static bool TryParseHexKey(string? hex, out byte[] key32)
    {
        key32 = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(hex)) return false;

        string clean = hex.Trim().Replace(" ", "").Replace(":", "").Replace("-", "");
        if (clean.Length != KeyLength * 2) return false;

        try
        {
            key32 = Convert.FromHexString(clean);
            return key32.Length == KeyLength;
        }
        catch
        {
            key32 = Array.Empty<byte>();
            return false;
        }
    }

    public static byte[] BuildSignedCommand(ReadOnlySpan<byte> key32, ReadOnlySpan<byte> nonce16, Esp32Command cmd, uint counter, byte param = 0)
    {
        if (key32.Length != KeyLength) throw new ArgumentException("Key must be 32 bytes.", nameof(key32));
        if (nonce16.Length != NonceLength) throw new ArgumentException("Nonce must be 16 bytes.", nameof(nonce16));

        Span<byte> msg = stackalloc byte[22];
        msg[0] = (byte)cmd;
        BinaryPrimitives.WriteUInt32LittleEndian(msg.Slice(1, 4), counter);
        nonce16.CopyTo(msg.Slice(5, 16));
        msg[21] = param;

        Span<byte> hmac = stackalloc byte[32];
        HMACSHA256.HashData(key32, msg, hmac);

        byte[] pkt = new byte[SignedCommandLength];
        pkt[0] = (byte)cmd;
        BinaryPrimitives.WriteUInt32LittleEndian(pkt.AsSpan(1, 4), counter);
        pkt[5] = param;
        hmac.Slice(0, 16).CopyTo(pkt.AsSpan(6, 16));
        return pkt;
    }

    public static byte[] BuildSignedMacConfig(ReadOnlySpan<byte> key32, ReadOnlySpan<byte> nonce16, uint counter, ReadOnlySpan<byte> mac6)
    {
        if (key32.Length != KeyLength) throw new ArgumentException("Key must be 32 bytes.", nameof(key32));
        if (nonce16.Length != NonceLength) throw new ArgumentException("Nonce must be 16 bytes.", nameof(nonce16));
        if (mac6.Length != 6) throw new ArgumentException("MAC must be 6 bytes.", nameof(mac6));

        Span<byte> msg = stackalloc byte[27];
        msg[0] = (byte)Esp32Command.SetNovaMac;
        BinaryPrimitives.WriteUInt32LittleEndian(msg.Slice(1, 4), counter);
        nonce16.CopyTo(msg.Slice(5, 16));
        mac6.CopyTo(msg.Slice(21, 6));

        Span<byte> hmac = stackalloc byte[32];
        HMACSHA256.HashData(key32, msg, hmac);

        byte[] pkt = new byte[SignedMacCommandLength];
        pkt[0] = (byte)Esp32Command.SetNovaMac;
        BinaryPrimitives.WriteUInt32LittleEndian(pkt.AsSpan(1, 4), counter);
        mac6.CopyTo(pkt.AsSpan(5, 6));
        hmac.Slice(0, 16).CopyTo(pkt.AsSpan(11, 16));
        return pkt;
    }
}
