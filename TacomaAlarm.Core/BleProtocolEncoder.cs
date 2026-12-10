using System.Globalization;
using System.Text;

namespace TacomaAlarm.Core;

/// <summary>
/// Códigos de comando BLE de la alarma Steelmate / ZuoDun (CarAlarm.apk).
/// </summary>
public enum AlarmCommand : byte
{
    StopReset = 0x00,
    FindCar = 0x10,
    Freq = 0x14,
    Study = 0x17,
    Mute = 0x20,
    Tailbox = 0x30,
    Unlock = 0x40,
    Lock = 0x80,
    Shake = 0xD0,
    AutoUnlock = 0xE0,
}

/// <summary>
/// Resultado de decodificar una trama XN297 simulada sobre el Canal BLE 37.
/// </summary>
public sealed record DecodedAirFrame(
    byte[] OnAirXn297,
    byte[] PreambleMsb,
    byte[] AddrOnAirMsb,
    byte[] Addr,
    byte[] Payload,
    byte[] Identity,
    byte CommandCode,
    ushort CrcRx,
    ushort CrcExpected,
    bool IsValid);

/// <summary>
/// Codificador RF bit a bit compatible con CarAlarm.apk (XN297 encapsulado en BLE ch37 / 0xFFF0).
/// </summary>
public static class BleProtocolEncoder
{
    public const int BleChannelIndex = 37;       // 0x25
    public const int Xn297WhitenSeed = 63;       // 0x3F
    public const int PduExHeaderLength = 15;
    public const int PreambleLength = 3;
    public const int CrcLength = 2;
    public const int ManufacturerId = 0xFFF0;
    public const string DefaultIdentityHex = "677C897F03";

    public static readonly byte[] Xn297Preamble = { 0x71, 0x0F, 0x55 };
    public static readonly byte[] AddrCmd = { 0xC0, 0xC1, 0xC2, 0xC3, 0xC4 };
    public static readonly byte[] AddrReset = { 0xC3, 0xC2, 0xC0, 0xC4, 0xC1 };

    /// <summary>
    /// Invierte el orden de bits de un valor de 8 bits (MSB &lt;-&gt; LSB).
    /// </summary>
    public static int Invert8(int value)
    {
        int res = 0;
        for (int i = 0; i < 8; i++)
        {
            if ((value & (1 << i)) != 0)
            {
                res |= 1 << (7 - i);
            }
        }
        return res & 0xFF;
    }

    /// <summary>
    /// Invierte el orden de bits de un valor de 16 bits (MSB &lt;-&gt; LSB).
    /// </summary>
    public static int Invert16(int value)
    {
        int res = 0;
        for (int i = 0; i < 16; i++)
        {
            if ((value & (1 << i)) != 0)
            {
                res |= 1 << (15 - i);
            }
        }
        return res & 0xFFFF;
    }

    /// <summary>
    /// Inicializa el registro LFSR de 7 bits para blanqueo BLE / XN297.
    /// </summary>
    public static int[] WhiteningInit(int seed)
    {
        int[] ctx = new int[7];
        ctx[0] = 1;
        for (int i = 1; i < 7; i++)
        {
            ctx[i] = (seed >> (6 - i)) & 1;
        }
        return ctx;
    }

    /// <summary>
    /// Avanza un ciclo el LFSR (x^7 + x^4 + 1) y retorna el bit de salida.
    /// </summary>
    public static int WhiteningOutput(int[] ctx)
    {
        int feedback = ctx[3] ^ ctx[6];
        ctx[3] = ctx[2];
        ctx[2] = ctx[1];
        ctx[1] = ctx[0];
        ctx[0] = ctx[6];
        ctx[6] = ctx[5];
        ctx[5] = ctx[4];
        ctx[4] = feedback;
        return ctx[0];
    }

    /// <summary>
    /// Aplica XOR bit a bit en orden LSB-first sobre buf[0..length-1].
    /// </summary>
    public static void WhiteningEncode(int[] buf, int length, int[] ctx)
    {
        for (int i = 0; i < length; i++)
        {
            int current = buf[i];
            int encoded = 0;
            for (int bitIdx = 0; bitIdx < 8; bitIdx++)
            {
                int bit = ((current >> bitIdx) & 1) ^ WhiteningOutput(ctx);
                encoded += bit << bitIdx;
            }
            buf[i] = encoded & 0xFFFF;
        }
    }

    /// <summary>
    /// Calcula el CRC16 exacto de BLEUtil.check_crc16 (CCITT 0x1021 con bit-reversal).
    /// </summary>
    public static ushort CheckCrc16(ReadOnlySpan<byte> addr, ReadOnlySpan<byte> data)
    {
        int crc = 0xFFFF;
        for (int i = 0; i < addr.Length; i++)
        {
            int b = addr[addr.Length - 1 - i] & 0xFF;
            crc ^= b << 8;
            crc &= 0xFFFF;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = ((crc & 0x8000) != 0) ? ((crc << 1) ^ 0x1021) : (crc << 1);
                crc &= 0xFFFF;
            }
        }

        for (int i = 0; i < data.Length; i++)
        {
            int b = Invert8(data[i]);
            crc ^= b << 8;
            crc &= 0xFFFF;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = ((crc & 0x8000) != 0) ? ((crc << 1) ^ 0x1021) : (crc << 1);
                crc &= 0xFFFF;
            }
        }

        return (ushort)((Invert16(crc) ^ 0xFFFF) & 0xFFFF);
    }

    /// <summary>
    /// Genera el payload RF de 16 bytes para Manufacturer Data 0xFFF0.
    /// </summary>
    public static byte[] GetRfPayload(ReadOnlySpan<byte> addr, ReadOnlySpan<byte> data)
    {
        int[] bleCtx = WhiteningInit(BleChannelIndex);
        int[] rfCtx = WhiteningInit(Xn297WhitenSeed);

        int addrLen = addr.Length;
        int dataLen = data.Length;
        int bufLen = PduExHeaderLength + PreambleLength + addrLen + dataLen + CrcLength;
        int[] buf = new int[bufLen];

        buf[15] = Xn297Preamble[0];
        buf[16] = Xn297Preamble[1];
        buf[17] = Xn297Preamble[2];

        for (int i = 0; i < addrLen; i++)
        {
            buf[18 + i] = addr[addrLen - 1 - i] & 0xFF;
        }

        for (int i = 0; i < dataLen; i++)
        {
            buf[18 + addrLen + i] = data[i] & 0xFF;
        }

        for (int i = 0; i < addrLen + PreambleLength; i++)
        {
            buf[15 + i] = Invert8(buf[15 + i]);
        }

        ushort crc = CheckCrc16(addr, data);
        int crcOffset = 18 + addrLen + dataLen;
        buf[crcOffset] = crc & 0xFF;
        buf[crcOffset + 1] = (crc >> 8) & 0xFF;

        int xnLen = addrLen + dataLen + CrcLength;
        int[] xnSlice = new int[xnLen];
        Array.Copy(buf, 18, xnSlice, 0, xnLen);
        WhiteningEncode(xnSlice, xnLen, rfCtx);
        Array.Copy(xnSlice, 0, buf, 18, xnLen);

        WhiteningEncode(buf, bufLen, bleCtx);

        int outLen = PreambleLength + addrLen + dataLen + CrcLength;
        byte[] output = new byte[outLen];
        for (int i = 0; i < outLen; i++)
        {
            output[i] = (byte)(buf[PduExHeaderLength + i] & 0xFF);
        }
        return output;
    }

    /// <summary>
    /// Construye la trama de 16 bytes para una identidad de 5 bytes y un byte de comando.
    /// </summary>
    public static byte[] BuildCommandPayload(ReadOnlySpan<byte> identity, byte cmdCode, bool isReset = false)
    {
        if (identity.Length != 5)
        {
            throw new ArgumentException($"La identidad debe tener exactamente 5 bytes; recibidos: {identity.Length}.", nameof(identity));
        }

        byte[] addr = isReset ? AddrReset : AddrCmd;
        Span<byte> logicalData = stackalloc byte[6];
        identity.CopyTo(logicalData);
        logicalData[5] = cmdCode;
        return GetRfPayload(addr, logicalData);
    }

    /// <summary>
    /// Construye la trama de 16 bytes para una identidad de 5 bytes y un comando tipado.
    /// </summary>
    public static byte[] BuildCommandPayload(ReadOnlySpan<byte> identity, AlarmCommand command) =>
        BuildCommandPayload(identity, (byte)command, isReset: command == AlarmCommand.StopReset);

    /// <summary>
    /// Valida y convierte una cadena hexadecimal de 10 caracteres en 5 bytes de identidad.
    /// </summary>
    public static bool TryParseIdentityHex(string? hex, out byte[] identity)
    {
        identity = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        string clean = hex.Replace(" ", "").Replace(":", "").Replace("-", "").Trim();
        if (clean.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[2..];
        }

        if (clean.Length != 10)
        {
            return false;
        }

        byte[] parsed = new byte[5];
        for (int i = 0; i < 5; i++)
        {
            if (!byte.TryParse(clean.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed[i]))
            {
                return false;
            }
        }

        identity = parsed;
        return true;
    }

    /// <summary>
    /// Parsea un byte hexadecimal opcionalmente prefijado con "0x" (ej. "0x80" o "80").
    /// </summary>
    public static bool TryParseCommandByte(string? hex, out byte cmdCode)
    {
        cmdCode = 0;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        string clean = hex.Trim();
        if (clean.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[2..];
        }

        return clean.Length is >= 1 and <= 2
            && byte.TryParse(clean, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out cmdCode);
    }

    /// <summary>
    /// Formatea un arreglo de bytes como hexadecimal en mayúsculas sin separadores.
    /// </summary>
    public static string FormatHex(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(data.Length * 2);
        for (int i = 0; i < data.Length; i++)
        {
            sb.Append(data[i].ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Replica PhoneUtil.getIdentifyId() sobre la cadena android_id.
    /// </summary>
    public static byte[] ComputeIdentifyId(string androidId)
    {
        byte[] raw = Encoding.UTF8.GetBytes(androidId);
        sbyte v8 = 0;
        sbyte v6 = 1;
        sbyte v3 = 0;
        sbyte v4 = 0;
        sbyte v9 = 0;

        for (int i = 0; i < raw.Length; i++)
        {
            sbyte b = unchecked((sbyte)raw[i]);
            v8 = unchecked((sbyte)(v8 + b));
            v6 = unchecked((sbyte)((b * v6) % 127));
            v3 = unchecked((sbyte)((~b) + v3));
            v4 = unchecked((sbyte)(b | v4));
            v9 = unchecked((sbyte)(b ^ v9));
        }

        return new[]
        {
            unchecked((byte)v8),
            unchecked((byte)v6),
            unchecked((byte)v3),
            unchecked((byte)v4),
            unchecked((byte)v9),
        };
    }

    /// <summary>
    /// Simula el blanqueo del Canal BLE 37 del hardware y decodifica la trama XN297 al aire.
    /// </summary>
    public static DecodedAirFrame DecodeAirFrameCh37(ReadOnlySpan<byte> rfPayload, int dataLen = 6, int addrLen = 5)
    {
        int expectedLen = PreambleLength + addrLen + dataLen + CrcLength;
        if (rfPayload.Length != expectedLen)
        {
            throw new ArgumentException($"Se esperaban {expectedLen} bytes; recibidos: {rfPayload.Length}.", nameof(rfPayload));
        }

        int[] fullPdu = new int[PduExHeaderLength + expectedLen];
        byte[] pduPrefix =
        {
            0x00, 0x1D,
            0x11, 0x22, 0x33, 0x44, 0x55, 0x66,
            0x02, 0x01, 0x06,
            0x13, 0xFF, 0xF0, 0xFF,
        };
        for (int i = 0; i < PduExHeaderLength; i++)
        {
            fullPdu[i] = pduPrefix[i];
        }
        for (int i = 0; i < expectedLen; i++)
        {
            fullPdu[PduExHeaderLength + i] = rfPayload[i];
        }

        WhiteningEncode(fullPdu, fullPdu.Length, WhiteningInit(BleChannelIndex));

        byte[] onAirXn297 = new byte[expectedLen];
        for (int i = 0; i < expectedLen; i++)
        {
            onAirXn297[i] = (byte)(fullPdu[PduExHeaderLength + i] & 0xFF);
        }

        byte[] preambleMsb = new byte[PreambleLength];
        for (int i = 0; i < PreambleLength; i++)
        {
            preambleMsb[i] = (byte)Invert8(onAirXn297[i]);
        }

        int bodyLen = addrLen + dataLen + CrcLength;
        int[] body = new int[bodyLen];
        for (int i = 0; i < bodyLen; i++)
        {
            body[i] = onAirXn297[PreambleLength + i];
        }
        WhiteningEncode(body, bodyLen, WhiteningInit(Xn297WhitenSeed));

        byte[] addrOnAirMsb = new byte[addrLen];
        byte[] addr = new byte[addrLen];
        for (int i = 0; i < addrLen; i++)
        {
            byte reversed = (byte)Invert8(body[i]);
            addrOnAirMsb[i] = reversed;
            addr[addrLen - 1 - i] = reversed;
        }

        byte[] payload = new byte[dataLen];
        for (int i = 0; i < dataLen; i++)
        {
            payload[i] = (byte)(body[addrLen + i] & 0xFF);
        }

        ushort crcRx = (ushort)((body[addrLen + dataLen] & 0xFF) | ((body[addrLen + dataLen + 1] & 0xFF) << 8));
        ushort crcExpected = CheckCrc16(addr, payload);

        bool preambleMatch = preambleMsb.AsSpan().SequenceEqual(Xn297Preamble);
        bool valid = preambleMatch && (crcRx == crcExpected);

        byte[] identity = payload.Length >= 5 ? payload[..5] : Array.Empty<byte>();
        byte cmdCode = payload.Length > 5 ? payload[5] : (byte)0;

        return new DecodedAirFrame(
            onAirXn297,
            preambleMsb,
            addrOnAirMsb,
            addr,
            payload,
            identity,
            cmdCode,
            crcRx,
            crcExpected,
            valid);
    }
}
