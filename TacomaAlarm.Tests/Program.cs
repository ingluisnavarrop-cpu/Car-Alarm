using TacomaAlarm.Core;

static void AssertTrue(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException($"ASSERT FAILED: {message}");
    }
}

static void VerifyIdentityVectors(string identityHex, (AlarmCommand Cmd, string ExpectedHex, byte[] ExpectedAddr)[] vectors)
{
    AssertTrue(BleProtocolEncoder.TryParseIdentityHex(identityHex, out byte[] identity), $"Invalid identity hex: {identityHex}");

    foreach ((AlarmCommand cmd, string expectedHex, byte[] expectedAddr) in vectors)
    {
        byte[] rf = BleProtocolEncoder.BuildCommandPayload(identity, cmd);
        string actualHex = BleProtocolEncoder.FormatHex(rf);
        AssertTrue(actualHex == expectedHex, $"[{identityHex}] {cmd}: {actualHex} != {expectedHex}");

        DecodedAirFrame decoded = BleProtocolEncoder.DecodeAirFrameCh37(rf);
        AssertTrue(decoded.IsValid, $"[{identityHex}] {cmd}: DecodeAirFrameCh37 failed");
        AssertTrue(decoded.PreambleMsb.SequenceEqual(BleProtocolEncoder.Xn297Preamble), $"[{identityHex}] {cmd}: Preamble mismatch");
        AssertTrue(decoded.Addr.SequenceEqual(expectedAddr), $"[{identityHex}] {cmd}: Addr mismatch");
        AssertTrue(decoded.Identity.SequenceEqual(identity), $"[{identityHex}] {cmd}: Identity mismatch");
        AssertTrue(decoded.CommandCode == (byte)cmd, $"[{identityHex}] {cmd}: CommandCode mismatch");
    }
}

(AlarmCommand, string, byte[])[] vectorsSample =
{
    (AlarmCommand.FindCar,    "6DB6434F9E0F8791F56317C739EA02F3", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Lock,       "6DB6434F9E0F8791F56317C7397A8B67", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Unlock,     "6DB6434F9E0F8791F56317C739BA87A1", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Mute,       "6DB6434F9E0F8791F56317C739DA81C2", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Tailbox,    "6DB6434F9E0F8791F56317C739CA00D2", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Freq,       "6DB6434F9E0F8791F56317C739EE26B5", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Study,      "6DB6434F9E0F8791F56317C739EDBD87", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.AutoUnlock, "6DB6434F9E0F8791F56317C7391A8D04", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Shake,      "6DB6434F9E0F8791F56317C7392A0E35", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.StopReset,  "6DB643EF7E4F4751F56317C739FA41C5", BleProtocolEncoder.AddrReset),
};

(AlarmCommand, string, byte[])[] vectorsTacoma =
{
    (AlarmCommand.Lock,       "6DB6434F9E0F8791826177C7527ACAB0", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Unlock,     "6DB6434F9E0F8791826177C752BAC676", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Mute,       "6DB6434F9E0F8791826177C752DAC015", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.FindCar,    "6DB6434F9E0F8791826177C752EA4324", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Tailbox,    "6DB6434F9E0F8791826177C752CA4105", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Freq,       "6DB6434F9E0F8791826177C752EE6762", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Study,      "6DB6434F9E0F8791826177C752EDFC50", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.AutoUnlock, "6DB6434F9E0F8791826177C7521ACCD3", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.Shake,      "6DB6434F9E0F8791826177C7522A4FE2", BleProtocolEncoder.AddrCmd),
    (AlarmCommand.StopReset,  "6DB643EF7E4F4751826177C752FA0012", BleProtocolEncoder.AddrReset),
};

VerifyIdentityVectors("107EE97F68", vectorsSample);
VerifyIdentityVectors(BleProtocolEncoder.DefaultIdentityHex, vectorsTacoma);

string aidHex = BleProtocolEncoder.FormatHex(BleProtocolEncoder.ComputeIdentifyId("9774d56d682e549c"));
AssertTrue(aidHex == "182FD87F0C", $"ComputeIdentifyId mismatch: {aidHex}");

AssertTrue(BleProtocolEncoder.TryParseIdentityHex("67:7c:89:7f:03", out byte[] parsedColon) && BleProtocolEncoder.FormatHex(parsedColon) == "677C897F03", "Colon hex parse failed");
AssertTrue(!BleProtocolEncoder.TryParseIdentityHex("677C89", out _), "Short identity must fail");
AssertTrue(!BleProtocolEncoder.TryParseIdentityHex("ZZZZZZZZZZ", out _), "Non-hex identity must fail");
AssertTrue(BleProtocolEncoder.TryParseCommandByte("0x80", out byte cmd80) && cmd80 == 0x80, "TryParseCommandByte 0x80 failed");

// Pruebas Fase 2 (ESP32 BLE GATT + HMAC-SHA256)
byte[] demoKey = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
byte[] demoNonce = Enumerable.Range(0, 16).Select(i => (byte)(0xA0 + i)).ToArray();

byte[] signedCmd = Esp32Protocol.BuildSignedCommand(demoKey, demoNonce, Esp32Command.LockDoorsOnly, 11, 6);
string signedCmdHex = Convert.ToHexString(signedCmd);
if (signedCmdHex != "100B00000006DDB2848F0B6416C331FA96246A136F19")
{
    throw new Exception($"HMAC CMD 22B mismatch: {signedCmdHex}");
}

byte[] signedMac = Esp32Protocol.BuildSignedMacConfig(demoKey, demoNonce, 12, new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF });
string signedMacHex = Convert.ToHexString(signedMac);
if (signedMacHex != "340C000000AABBCCDDEEFF15D727AEF4EBB3EC397ED6E85F27CE9C")
{
    throw new Exception($"HMAC MAC 27B mismatch: {signedMacHex}");
}

byte[] rawTelemetry = new byte[16]
{
    0x01,             // version
    0x70, 0x31,       // 12656 mV (LE)
    0x09,             // ign=1, armed=1
    0x01,             // lock relay=1
    0xF5, 0x00,       // 24.5 C (245 LE)
    0xC6,             // RSSI = -58 dBm
    0x2A, 0x00, 0x00, 0x00, // uptime = 42s
    0x14,             // EVT_ARRIVING_HOME
    0x1A,             // bme280 + novaConfigured + autoArriveOn
    0x00, 0x00
};
if (!Esp32Protocol.TryParseTelemetry(rawTelemetry, out var tel)
    || tel.BatteryMv != 12656
    || !tel.IgnitionOn || !tel.Armed || tel.SirenActive
    || !tel.HasTemperature || Math.Abs(tel.TemperatureC - 24.5) > 0.01
    || tel.Rssi != -58 || tel.UptimeSec != 42 || !tel.NovaConfigured || !tel.AutoArriveOn)
{
    throw new Exception("Esp32Telemetry parsing mismatch.");
}

// Pruebas Proximidad RSSI con histéresis y bloqueo por Ignición ON
var prox = new Esp32ProximityEngine { UnlockThresholdDbm = -65, LockThresholdDbm = -85 };
if (prox.Update(-55, ignitionOn: true, nowMs: 0) != ProximityAction.None
    || prox.Update(-55, ignitionOn: true, nowMs: 5000) != ProximityAction.None)
{
    throw new Exception("Proximidad debe bloquearse cuando Ignición == ON.");
}
if (prox.Update(-58, ignitionOn: false, nowMs: 1000) != ProximityAction.None)
{
    throw new Exception("No debe abrir antes de sostener 2s.");
}
if (prox.Update(-58, ignitionOn: false, nowMs: 3100) != ProximityAction.UnlockDoorsOnly)
{
    throw new Exception("Debe abrir solo seguros tras sostener >= -65 dBm por 2s.");
}
// En banda muerta (-75 dBm) no debe disparar nada
if (prox.Update(-75, ignitionOn: false, nowMs: 25000) != ProximityAction.None)
{
    throw new Exception("No debe disparar en banda muerta de histéresis.");
}
// Al alejarse por debajo de -85 dBm sostenido 8s tras cooldown -> cerrar solo seguros
prox.Update(-95, ignitionOn: false, nowMs: 30000);
prox.Update(-95, ignitionOn: false, nowMs: 31000);
prox.Update(-95, ignitionOn: false, nowMs: 32000);
if (prox.Update(-95, ignitionOn: false, nowMs: 41000) != ProximityAction.LockDoorsOnly)
{
    throw new Exception("Debe cerrar solo seguros tras sostener <= -85 dBm por 8s.");
}

Console.WriteLine("OK: 20/20 vectores BLE (107EE97F68 + 677C897F03) + Fase 2 ESP32 HMAC-SHA256, Telemetría y Proximidad RSSI pasaron.");
