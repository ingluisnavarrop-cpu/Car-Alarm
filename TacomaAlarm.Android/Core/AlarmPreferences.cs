using System.Security.Cryptography;
using System.Text.Json;
using Android.Content;
using TacomaAlarm.Core;

namespace TacomaAlarm.AndroidApp.Core;

public sealed class VehicleProfile
{
    public string ProfileId { get; set; } = "veh_1";
    public string Vehicle { get; set; } = AlarmPreferences.DefaultPlateVehicle;
    public string Year { get; set; } = AlarmPreferences.DefaultPlateYear;
    public string Plate { get; set; } = AlarmPreferences.DefaultPlateNumber;
    public string Color { get; set; } = AlarmPreferences.DefaultPlateColor;
    public string Vin { get; set; } = AlarmPreferences.DefaultPlateVin;
    public string Owner { get; set; } = AlarmPreferences.DefaultPlateOwner;
    public string PhoneIdentity { get; set; } = BleProtocolEncoder.DefaultIdentityHex;
    public bool Btn3UseFindCode { get; set; } = true;
}

public static class AlarmStateNames
{
    public const string Unknown = "UNKNOWN";
    public const string Armed = "ARMED";
    public const string Disarmed = "DISARMED";
    public const string Muted = "MUTED";
    public const string Find = "FIND";
    public const string Valet = "VALET";
}

/// <summary>
/// Persistencia centralizada en SharedPreferences para identidad RF, códigos y estado local.
/// </summary>
public sealed class AlarmPreferences
{
    private const string PrefsName = "tacoma_alarm_prefs";

    private const string KeyPhoneIdentity = "phone_identity";
    private const string KeyLockCode = "lock_code";
    private const string KeyUnlockCode = "unlock_code";
    private const string KeyMuteCode = "mute_code";
    private const string KeyFindCarCode = "find_car_code";
    private const string KeyTailboxCode = "tailbox_code";
    private const string KeyStudyCode = "study_code";
    private const string KeyFreqCode = "freq_code";
    private const string KeyShakeCode = "shake_code";
    private const string KeyAutoCode = "auto_code";

    private const string KeySendDurationMs = "send_duration_ms";
    private const string KeyMacroStepPauseMs = "macro_step_pause_ms";
    private const string KeyHapticsEnabled = "haptics_enabled";
    private const string KeySoundsEnabled = "sounds_enabled";
    private const string KeyShowTailboxButton = "show_tailbox_button";
    private const string KeyShakeEnabled = "shake_enabled";
    private const string KeyShakeSensitivity = "shake_sensitivity";
    private const string KeyAutoInductionEnabled = "auto_induction_enabled";
    private const string KeyAutoInductionIntervalSec = "auto_induction_interval_sec";
    private const string KeyBtn3UseFindCode = "btn3_use_find_code";

    private const string KeyUseKeyFobHome = "use_keyfob_home";
    private const string KeyFobStartLockedCover = "fob_start_locked_cover";
    private const string KeyFobButton3UseTailbox = "fob_btn3_use_tailbox";
    private const string KeyPlateVehicle = "plate_vehicle";
    private const string KeyPlateYear = "plate_year";
    private const string KeyPlateNumber = "plate_number";
    private const string KeyPlateColor = "plate_color";
    private const string KeyPlateVin = "plate_vin";
    private const string KeyPlateOwner = "plate_owner";
    private const string KeyVehicleProfilesJson = "vehicle_profiles_json";
    private const string KeyActiveProfileId = "active_profile_id";

    public const string DefaultPlateVehicle = "TOYOTA TACOMA";
    public const string DefaultPlateYear = "1997";
    public const string DefaultPlateNumber = "ES 11839";
    public const string DefaultPlateColor = "VERDE";
    public const string DefaultPlateVin = "4TANL427VZ276252";
    public const string DefaultPlateOwner = "LUIS NAVARRO";

    private const string KeyLastCommandState = "last_command_state";
    private const string KeyLastCommandTimestampMs = "last_command_timestamp_ms";
    private const string KeyLastActionDescription = "last_action_description";

    private const string KeyEsp32Mac = "esp32_ble_mac";
    private const string KeyEsp32HmacKeyHex = "esp32_hmac_key_hex";
    private const string KeyEsp32CmdCounter = "esp32_cmd_counter";
    private const string KeyEsp32AutoConnect = "esp32_auto_connect";
    private const string KeyEsp32ProximityEnabled = "esp32_proximity_enabled";
    private const string KeyEsp32ProximityPreset = "esp32_proximity_preset";

    private readonly ISharedPreferences _prefs;

    public AlarmPreferences(Context context)
    {
        _prefs = context.ApplicationContext!.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;
    }

    public string PhoneIdentity
    {
        get
        {
            string? stored = _prefs.GetString(KeyPhoneIdentity, BleProtocolEncoder.DefaultIdentityHex);
            return BleProtocolEncoder.TryParseIdentityHex(stored, out byte[] parsed)
                ? BleProtocolEncoder.FormatHex(parsed)
                : BleProtocolEncoder.DefaultIdentityHex;
        }
        set
        {
            if (BleProtocolEncoder.TryParseIdentityHex(value, out byte[] parsed))
            {
                _prefs.Edit()!.PutString(KeyPhoneIdentity, BleProtocolEncoder.FormatHex(parsed))!.Commit();
            }
        }
    }

    public byte[] GetIdentityBytes()
    {
        return BleProtocolEncoder.TryParseIdentityHex(PhoneIdentity, out byte[] bytes)
            ? bytes
            : new byte[] { 0x67, 0x7C, 0x89, 0x7F, 0x03 };
    }

    public byte LockCode
    {
        get => GetCodeByte(KeyLockCode, (byte)AlarmCommand.Lock);
        set => SetCodeByte(KeyLockCode, value);
    }

    public byte UnlockCode
    {
        get => GetCodeByte(KeyUnlockCode, (byte)AlarmCommand.Unlock);
        set => SetCodeByte(KeyUnlockCode, value);
    }

    public byte MuteCode
    {
        get => GetCodeByte(KeyMuteCode, (byte)AlarmCommand.Mute);
        set => SetCodeByte(KeyMuteCode, value);
    }

    public byte FindCarCode
    {
        get => GetCodeByte(KeyFindCarCode, (byte)AlarmCommand.FindCar);
        set => SetCodeByte(KeyFindCarCode, value);
    }

    public byte TailboxCode
    {
        get => GetCodeByte(KeyTailboxCode, (byte)AlarmCommand.Tailbox);
        set => SetCodeByte(KeyTailboxCode, value);
    }

    public byte StudyCode
    {
        get => GetCodeByte(KeyStudyCode, (byte)AlarmCommand.Study);
        set => SetCodeByte(KeyStudyCode, value);
    }

    public byte FreqCode
    {
        get => GetCodeByte(KeyFreqCode, (byte)AlarmCommand.Freq);
        set => SetCodeByte(KeyFreqCode, value);
    }

    public byte ShakeCode
    {
        get => GetCodeByte(KeyShakeCode, (byte)AlarmCommand.Shake);
        set => SetCodeByte(KeyShakeCode, value);
    }

    public byte AutoCode
    {
        get => GetCodeByte(KeyAutoCode, (byte)AlarmCommand.AutoUnlock);
        set => SetCodeByte(KeyAutoCode, value);
    }

    public int SendDurationMs
    {
        get => Math.Clamp(_prefs.GetInt(KeySendDurationMs, 300), 50, 1000);
        set => _prefs.Edit()!.PutInt(KeySendDurationMs, Math.Clamp(value, 50, 1000))!.Commit();
    }

    public int MacroStepPauseMs
    {
        get => Math.Clamp(_prefs.GetInt(KeyMacroStepPauseMs, 900), 200, 2000);
        set => _prefs.Edit()!.PutInt(KeyMacroStepPauseMs, Math.Clamp(value, 200, 2000))!.Commit();
    }

    public bool Btn3UseFindCode
    {
        get => _prefs.GetBoolean(KeyBtn3UseFindCode, true);
        set => _prefs.Edit()!.PutBoolean(KeyBtn3UseFindCode, value)!.Commit();
    }

    public byte ActiveBtn3Code => Btn3UseFindCode ? FindCarCode : MuteCode;

    public bool AutoInductionEnabled
    {
        get => _prefs.GetBoolean(KeyAutoInductionEnabled, false);
        set => _prefs.Edit()!.PutBoolean(KeyAutoInductionEnabled, value)!.Commit();
    }

    public int AutoInductionIntervalSec
    {
        get => Math.Clamp(_prefs.GetInt(KeyAutoInductionIntervalSec, 3), 2, 10);
        set => _prefs.Edit()!.PutInt(KeyAutoInductionIntervalSec, Math.Clamp(value, 2, 10))!.Commit();
    }

    public bool HapticsEnabled
    {
        get => _prefs.GetBoolean(KeyHapticsEnabled, true);
        set => _prefs.Edit()!.PutBoolean(KeyHapticsEnabled, value)!.Commit();
    }

    public bool SoundsEnabled
    {
        get => _prefs.GetBoolean(KeySoundsEnabled, true);
        set => _prefs.Edit()!.PutBoolean(KeySoundsEnabled, value)!.Commit();
    }

    public bool ShowTailboxButton
    {
        get => _prefs.GetBoolean(KeyShowTailboxButton, false);
        set => _prefs.Edit()!.PutBoolean(KeyShowTailboxButton, value)!.Commit();
    }

    public bool ShakeEnabled
    {
        get => _prefs.GetBoolean(KeyShakeEnabled, false);
        set => _prefs.Edit()!.PutBoolean(KeyShakeEnabled, value)!.Commit();
    }

    /// <summary>
    /// 0 = Ligero (20), 1 = Medio (25), 2 = Fuerte (30).
    /// </summary>
    public int ShakeSensitivity
    {
        get => Math.Clamp(_prefs.GetInt(KeyShakeSensitivity, 1), 0, 2);
        set => _prefs.Edit()!.PutInt(KeyShakeSensitivity, Math.Clamp(value, 0, 2))!.Commit();
    }

    public float GetShakeThreshold() => ShakeSensitivity switch
    {
        0 => 20f,
        2 => 30f,
        _ => 25f,
    };

    public string LastCommandState
    {
        get => _prefs.GetString(KeyLastCommandState, AlarmStateNames.Unknown) ?? AlarmStateNames.Unknown;
        set => _prefs.Edit()!.PutString(KeyLastCommandState, value)!.Commit();
    }

    public long LastCommandTimestampMs
    {
        get => _prefs.GetLong(KeyLastCommandTimestampMs, 0L);
        set => _prefs.Edit()!.PutLong(KeyLastCommandTimestampMs, value)!.Commit();
    }

    public string LastActionDescription
    {
        get => _prefs.GetString(KeyLastActionDescription, "En espera") ?? "En espera";
        set => _prefs.Edit()!.PutString(KeyLastActionDescription, value)!.Commit();
    }

    public bool UseKeyFobHome
    {
        get => _prefs.GetBoolean(KeyUseKeyFobHome, true);
        set => _prefs.Edit()!.PutBoolean(KeyUseKeyFobHome, value)!.Commit();
    }

    public bool FobStartLockedCover
    {
        get => _prefs.GetBoolean(KeyFobStartLockedCover, true);
        set => _prefs.Edit()!.PutBoolean(KeyFobStartLockedCover, value)!.Commit();
    }

    public bool FobButton3UseTailbox
    {
        get => _prefs.GetBoolean(KeyFobButton3UseTailbox, false);
        set => _prefs.Edit()!.PutBoolean(KeyFobButton3UseTailbox, value)!.Commit();
    }

    public string PlateVehicle
    {
        get => GetStringWithFallback(KeyPlateVehicle, DefaultPlateVehicle);
        set => SetStringWithFallback(KeyPlateVehicle, value, DefaultPlateVehicle);
    }

    public string PlateYear
    {
        get
        {
            string? raw = _prefs.GetString(KeyPlateYear, DefaultPlateYear);
            return raw?.Trim() ?? string.Empty;
        }
        set
        {
            string normalized = value?.Trim() ?? string.Empty;
            _prefs.Edit()!.PutString(KeyPlateYear, normalized)!.Commit();
        }
    }

    public string PlateNumber
    {
        get => GetStringWithFallback(KeyPlateNumber, DefaultPlateNumber);
        set => SetStringWithFallback(KeyPlateNumber, value, DefaultPlateNumber);
    }

    public string PlateColor
    {
        get => GetStringWithFallback(KeyPlateColor, DefaultPlateColor);
        set => SetStringWithFallback(KeyPlateColor, value, DefaultPlateColor);
    }

    public string PlateVin
    {
        get => GetStringWithFallback(KeyPlateVin, DefaultPlateVin);
        set => SetStringWithFallback(KeyPlateVin, value, DefaultPlateVin);
    }

    public string PlateOwner
    {
        get => GetStringWithFallback(KeyPlateOwner, DefaultPlateOwner);
        set => SetStringWithFallback(KeyPlateOwner, value, DefaultPlateOwner);
    }

    public void RecordSentCommand(byte cmdCode)
    {
        string newState = LastCommandState;
        string description = $"Código 0x{cmdCode:X2}";

        if (cmdCode == LockCode)
        {
            newState = AlarmStateNames.Armed;
            description = "Armado";
        }
        else if (cmdCode == UnlockCode)
        {
            newState = AlarmStateNames.Disarmed;
            description = "Desarmado";
        }
        else if (cmdCode == MuteCode)
        {
            newState = AlarmStateNames.Muted;
            description = "Armado silencioso / *";
        }
        else if (cmdCode == FindCarCode)
        {
            newState = AlarmStateNames.Find;
            description = "Pánico / Buscar";
        }
        else if (cmdCode == TailboxCode)
        {
            description = "Canal 2 (Cajuela / Aux)";
        }
        else if (cmdCode == AutoCode)
        {
            description = "Pulso Autoinducción (0xE0)";
        }

        _prefs.Edit()!
            .PutString(KeyLastCommandState, newState)!
            .PutString(KeyLastActionDescription, description)!
            .PutLong(KeyLastCommandTimestampMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())!
            .Commit();
    }

    public void RecordSentMacro(string stateName, string description)
    {
        _prefs.Edit()!
            .PutString(KeyLastCommandState, stateName)!
            .PutString(KeyLastActionDescription, description)!
            .PutLong(KeyLastCommandTimestampMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())!
            .Commit();
    }

    public void ResetFactoryCodes()
    {
        _prefs.Edit()!
            .PutString(KeyLockCode, FormatByteHex((byte)AlarmCommand.Lock))!
            .PutString(KeyUnlockCode, FormatByteHex((byte)AlarmCommand.Unlock))!
            .PutString(KeyMuteCode, FormatByteHex((byte)AlarmCommand.Mute))!
            .PutString(KeyFindCarCode, FormatByteHex((byte)AlarmCommand.FindCar))!
            .PutString(KeyTailboxCode, FormatByteHex((byte)AlarmCommand.Tailbox))!
            .PutString(KeyStudyCode, FormatByteHex((byte)AlarmCommand.Study))!
            .PutString(KeyFreqCode, FormatByteHex((byte)AlarmCommand.Freq))!
            .PutString(KeyShakeCode, FormatByteHex((byte)AlarmCommand.Shake))!
            .PutString(KeyAutoCode, FormatByteHex((byte)AlarmCommand.AutoUnlock))!
            .PutInt(KeySendDurationMs, 300)!
            .PutInt(KeyMacroStepPauseMs, 900)!
            .Commit();
    }

    public static string FormatByteHex(byte code) => $"0x{code:X2}";

    public static string GenerateRandomIdentityHex()
    {
        Span<byte> random = stackalloc byte[5];
        RandomNumberGenerator.Fill(random);
        return BleProtocolEncoder.FormatHex(random.ToArray());
    }

    public string ActiveProfileId
    {
        get => _prefs.GetString(KeyActiveProfileId, "veh_tacoma") ?? "veh_tacoma";
        private set => _prefs.Edit()!.PutString(KeyActiveProfileId, value)!.Commit();
    }

    public List<VehicleProfile> GetVehicleProfiles()
    {
        string? json = _prefs.GetString(KeyVehicleProfilesJson, null);
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<VehicleProfile>>(json);
                if (parsed is { Count: > 0 })
                {
                    return parsed;
                }
            }
            catch
            {
                // Regenera perfil base si el JSON está corrupto.
            }
        }

        var initial = new List<VehicleProfile>
        {
            new()
            {
                ProfileId = "veh_tacoma",
                Vehicle = PlateVehicle,
                Year = PlateYear,
                Plate = PlateNumber,
                Color = PlateColor,
                Vin = PlateVin,
                Owner = PlateOwner,
                PhoneIdentity = PhoneIdentity,
                Btn3UseFindCode = Btn3UseFindCode,
            },
        };
        SaveVehicleProfiles(initial);
        ActiveProfileId = "veh_tacoma";
        return initial;
    }

    public VehicleProfile GetActiveProfile()
    {
        List<VehicleProfile> profiles = GetVehicleProfiles();
        string activeId = ActiveProfileId;
        return profiles.FirstOrDefault(p => p.ProfileId == activeId) ?? profiles[0];
    }

    public void SaveActiveProfileFromCurrentPrefs()
    {
        List<VehicleProfile> profiles = GetVehicleProfiles();
        string activeId = ActiveProfileId;
        VehicleProfile target = profiles.FirstOrDefault(p => p.ProfileId == activeId) ?? profiles[0];

        target.Vehicle = PlateVehicle;
        target.Year = PlateYear;
        target.Plate = PlateNumber;
        target.Color = PlateColor;
        target.Vin = PlateVin;
        target.Owner = PlateOwner;
        target.PhoneIdentity = PhoneIdentity;
        target.Btn3UseFindCode = Btn3UseFindCode;

        ActiveProfileId = target.ProfileId;
        SaveVehicleProfiles(profiles);
    }

    public void SelectVehicleProfile(string profileId)
    {
        List<VehicleProfile> profiles = GetVehicleProfiles();
        VehicleProfile? profile = profiles.FirstOrDefault(p => p.ProfileId == profileId);
        if (profile is null)
        {
            return;
        }

        ActiveProfileId = profile.ProfileId;
        PhoneIdentity = profile.PhoneIdentity;
        PlateVehicle = profile.Vehicle;
        PlateYear = profile.Year;
        PlateNumber = profile.Plate;
        PlateColor = profile.Color;
        PlateVin = profile.Vin;
        PlateOwner = profile.Owner;
        Btn3UseFindCode = profile.Btn3UseFindCode;
    }

    public VehicleProfile CreateNewVehicleProfile()
    {
        List<VehicleProfile> profiles = GetVehicleProfiles();
        var created = new VehicleProfile
        {
            ProfileId = $"veh_{Guid.NewGuid():N}"[..12],
            Vehicle = $"VEHÍCULO {profiles.Count + 1}",
            Year = string.Empty,
            Plate = "SIN PLACA",
            Color = "NEGRO",
            Vin = "SIN VIN",
            Owner = PlateOwner,
            PhoneIdentity = GenerateRandomIdentityHex(),
            Btn3UseFindCode = true,
        };
        profiles.Add(created);
        SaveVehicleProfiles(profiles);
        SelectVehicleProfile(created.ProfileId);
        return created;
    }

    public bool DeleteActiveVehicleProfile()
    {
        List<VehicleProfile> profiles = GetVehicleProfiles();
        if (profiles.Count <= 1)
        {
            return false;
        }

        string activeId = ActiveProfileId;
        int removed = profiles.RemoveAll(p => p.ProfileId == activeId);
        if (removed == 0)
        {
            profiles.RemoveAt(0);
        }

        SaveVehicleProfiles(profiles);
        SelectVehicleProfile(profiles[0].ProfileId);
        return true;
    }

    public string Esp32Mac
    {
        get => GetStringWithFallback(KeyEsp32Mac, Esp32Protocol.DefaultEsp32Mac).ToUpperInvariant();
        set => SetStringWithFallback(KeyEsp32Mac, value?.ToUpperInvariant(), Esp32Protocol.DefaultEsp32Mac);
    }

    public string Esp32HmacKeyHex
    {
        get => (_prefs.GetString(KeyEsp32HmacKeyHex, string.Empty) ?? string.Empty).Trim().ToUpperInvariant();
        set => _prefs.Edit()!.PutString(KeyEsp32HmacKeyHex, (value ?? string.Empty).Trim().ToUpperInvariant())!.Commit();
    }

    public uint Esp32CmdCounter
    {
        get => unchecked((uint)_prefs.GetInt(KeyEsp32CmdCounter, 0));
        set => _prefs.Edit()!.PutInt(KeyEsp32CmdCounter, unchecked((int)value))!.Commit();
    }

    public bool Esp32AutoConnect
    {
        get => _prefs.GetBoolean(KeyEsp32AutoConnect, false);
        set => _prefs.Edit()!.PutBoolean(KeyEsp32AutoConnect, value)!.Commit();
    }

    public bool Esp32ProximityEnabled
    {
        get => _prefs.GetBoolean(KeyEsp32ProximityEnabled, false);
        set => _prefs.Edit()!.PutBoolean(KeyEsp32ProximityEnabled, value)!.Commit();
    }

    /// <summary>0 = Cerca (-60/-80), 1 = Normal (-65/-85), 2 = Amplia (-72/-90)</summary>
    public int Esp32ProximityPreset
    {
        get => Math.Clamp(_prefs.GetInt(KeyEsp32ProximityPreset, 1), 0, 2);
        set => _prefs.Edit()!.PutInt(KeyEsp32ProximityPreset, Math.Clamp(value, 0, 2))!.Commit();
    }

    public (int UnlockDbm, int LockDbm) GetEsp32ProximityThresholds() => Esp32ProximityPreset switch
    {
        0 => (-60, -80),
        2 => (-72, -90),
        _ => (-65, -85),
    };

    public uint NextEsp32CmdCounter()
    {
        uint next = Esp32CmdCounter + 1u;
        Esp32CmdCounter = next;
        return next;
    }

    private void SaveVehicleProfiles(List<VehicleProfile> profiles)
    {
        string json = JsonSerializer.Serialize(profiles);
        _prefs.Edit()!.PutString(KeyVehicleProfilesJson, json)!.Commit();
    }

    private byte GetCodeByte(string key, byte defaultVal)
    {
        string? raw = _prefs.GetString(key, FormatByteHex(defaultVal));
        return BleProtocolEncoder.TryParseCommandByte(raw, out byte parsed) ? parsed : defaultVal;
    }

    private void SetCodeByte(string key, byte value)
    {
        _prefs.Edit()!.PutString(key, FormatByteHex(value))!.Commit();
    }

    private string GetStringWithFallback(string key, string defaultVal)
    {
        string? raw = _prefs.GetString(key, defaultVal);
        return string.IsNullOrWhiteSpace(raw) ? defaultVal : raw.Trim();
    }

    private void SetStringWithFallback(string key, string? value, string defaultVal)
    {
        string normalized = string.IsNullOrWhiteSpace(value) ? defaultVal : value.Trim();
        _prefs.Edit()!.PutString(key, normalized)!.Commit();
    }
}
