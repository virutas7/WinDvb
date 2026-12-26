using System.Text.Json;

namespace WinDvb.Core.Radio;

public enum RadioBandMode
{
    Off,
    Fm,
    Dab,
    Isdbt
}

public sealed class SavedFmStation
{
    public long FrequencyHz { get; set; }
    public string Name { get; set; } = "";
    public string PiHex { get; set; } = "";
    public string Pty { get; set; } = "";
    public string RadioText { get; set; } = "";
    public double SnrDb { get; set; }
    public bool Stereo { get; set; }
    public bool Favorite { get; set; }

    public double FrequencyMhz => FrequencyHz / 1_000_000.0;
    public string DisplayTitle => string.IsNullOrWhiteSpace(Name) ? $"{FrequencyMhz:F1} MHz" : Name.Trim();
}

public sealed class SavedDabService
{
    public string Channel { get; set; } = "";
    public long FrequencyHz { get; set; }
    public string EnsembleLabel { get; set; } = "";
    public int EnsembleId { get; set; }
    public string ServiceLabel { get; set; } = "";
    public uint ServiceId { get; set; }
    public int SubChannelId { get; set; }
    public int StartAddressCu { get; set; }
    public int SubChannelSizeCu { get; set; }
    public int BitrateKbps { get; set; }
    public bool IsDabPlus { get; set; } = true;
    public string ProtectionLabel { get; set; } = "EEP-3A";
    public string Pty { get; set; } = "";
    public bool Favorite { get; set; }

    public double FrequencyMhz => FrequencyHz / 1_000_000.0;
    public string ModeBadge => IsDabPlus ? "DAB+" : "DAB";
}

public sealed class RadioStoreData
{
    public List<SavedFmStation> FmStations { get; set; } = [];
    public List<SavedDabService> DabServices { get; set; } = [];
    public List<SavedIsdbtChannel> IsdbtChannels { get; set; } = [];
}

public static class RadioStore
{
    public static string StorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "WinDvb", "radio_stations.json");

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static RadioStoreData Load()
    {
        try
        {
            if (File.Exists(StorePath))
            {
                var data = JsonSerializer.Deserialize<RadioStoreData>(File.ReadAllText(StorePath));
                if (data != null) return data;
            }
        }
        catch { }
        return new RadioStoreData();
    }

    public static void Save(RadioStoreData data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(data, JsonOpts));
        }
        catch { }
    }
}

public sealed class RdsSnapshot
{
    public bool Synced { get; init; }
    public string PiHex { get; init; } = "";
    public string PsName { get; init; } = "";
    public string RadioText { get; init; } = "";
    public string Pty { get; init; } = "";
    public bool TrafficProgram { get; init; }
    public bool TrafficAnnouncement { get; init; }
    public bool IsMusic { get; init; } = true;
    public bool StereoFlag { get; init; }
    public string ClockTimeUtc { get; init; } = "";
    public List<double> AlternativeFreqsMhz { get; init; } = [];
    public long GoodGroups { get; init; }
    public long BadBlocks { get; init; }
    public double QualityPct { get; init; }
}

public sealed class RadioStatusSnapshot
{
    public RadioBandMode Mode { get; init; } = RadioBandMode.Off;
    public bool Active { get; init; }
    public long FrequencyHz { get; init; }
    public double FrequencyMhz => FrequencyHz / 1_000_000.0;
    public bool AutoGain { get; init; } = true;
    public double GainDb { get; init; }
    public bool ForceMono { get; init; }
    public int DeEmphasisUs { get; init; } = 50;
    public double SignalDbfs { get; init; } = -90;
    public double SnrDb { get; init; }
    public double ClipPct { get; init; }
    public bool StereoPilotLocked { get; init; }
    public double PilotLevel { get; init; }
    public double AudioLevelL { get; init; }
    public double AudioLevelR { get; init; }
    public double AudioRmsDbfs { get; init; } = -90;
    public RdsSnapshot Rds { get; init; } = new();

    // DAB / DAB+ state
    public string DabChannel { get; init; } = "11B";
    public bool DabTimeSync { get; init; }
    public bool DabFicSync { get; init; }
    public double DabSnrDb { get; init; }
    public double DabFreqOffsetHz { get; init; }
    public string DabEnsembleLabel { get; init; } = "";
    public string DabEnsembleIdHex { get; init; } = "";
    public string DabActiveService { get; init; } = "";
    public string DabDlsText { get; init; } = "";
    public int DabFicCrcPass { get; init; }
    public int DabFicCrcFail { get; init; }
    public List<SavedDabService> DabLiveServices { get; init; } = [];

    // ISDB-T 1-Seg (LATAM / Argentina TDA / Brazil SBTVD / Japan)
    public int IsdbtChannel { get; init; } = 23;
    public bool IsdbtOfdmSync { get; init; }
    public bool IsdbtTmccLocked { get; init; }
    public string IsdbtGuardInterval { get; init; } = "—";
    public string IsdbtModulation { get; init; } = "—";
    public string IsdbtCodeRate { get; init; } = "—";
    public bool IsdbtEws { get; init; }
    public double IsdbtSnrDb { get; init; }
    public double IsdbtFreqOffsetHz { get; init; }
    public int IsdbtTmccFrames { get; init; }

    // Scanner state
    public bool Scanning { get; init; }
    public int ScanPct { get; init; }
    public string ScanText { get; init; } = "";
    public int ScanFound { get; init; }
    public float[] SpectrumBins { get; init; } = [];
}
