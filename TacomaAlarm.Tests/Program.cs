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

Console.WriteLine("OK: 20/20 vectores BLE (107EE97F68 + 677C897F03), round-trip Canal 37, ComputeIdentifyId y parsing pasaron.");
