using WinDvb.Core.Drivers.Tm6010;

namespace WinDvb.Core.Analog;

public sealed record AnalogChannelPreset(string Name, long VisionCarrierHz, string Band)
{
    public double FrequencyMhz => VisionCarrierHz / 1_000_000.0;
    public string DisplayLabel => $"{Name} · {FrequencyMhz:F2} MHz";
}

/// <summary>
/// Worldwide broadcast analog TV channel plans (vision carrier frequencies).
/// Covers PAL-B/G (Europe, Australia, Italy), PAL-I (UK/Ireland), PAL-D/K &amp; SECAM-D/K (OIRT),
/// SECAM-L (France), NTSC-M (Americas/Korea), NTSC-J (Japan), PAL-M (Brazil), and PAL-Nc (Argentina/Uruguay).
/// </summary>
public static class AnalogChannelPlan
{
    private static readonly IReadOnlyList<AnalogChannelPreset> PalBgEu = BuildPalBgEurope();
    private static readonly IReadOnlyList<AnalogChannelPreset> PalI = BuildPalI();
    private static readonly IReadOnlyList<AnalogChannelPreset> PalDkOirt = BuildOirtDk();
    private static readonly IReadOnlyList<AnalogChannelPreset> SecamL = BuildSecamL();
    private static readonly IReadOnlyList<AnalogChannelPreset> NtscM = BuildSystemM();
    private static readonly IReadOnlyList<AnalogChannelPreset> NtscJ = BuildNtscJ();
    private static readonly IReadOnlyList<AnalogChannelPreset> PalBgAu = BuildPalBgAustralia();
    private static readonly IReadOnlyList<AnalogChannelPreset> PalBgIt = BuildPalBgItaly();

    public static string GetStandardLabel(AnalogVideoStandard std) => std switch
    {
        AnalogVideoStandard.PAL_BG => "PAL-B/G (Europe)",
        AnalogVideoStandard.PAL_I => "PAL-I (UK / Ireland)",
        AnalogVideoStandard.PAL_DK => "PAL-D/K (OIRT)",
        AnalogVideoStandard.SECAM_L => "SECAM-L (France)",
        AnalogVideoStandard.SECAM_DK => "SECAM-D/K (OIRT)",
        AnalogVideoStandard.NTSC_M => "NTSC-M (Americas / Korea)",
        AnalogVideoStandard.NTSC_J => "NTSC-J (Japan)",
        AnalogVideoStandard.PAL_M => "PAL-M (Brazil)",
        AnalogVideoStandard.PAL_Nc => "PAL-Nc (Argentina / Uruguay)",
        AnalogVideoStandard.PAL_BG_AU => "PAL-B/G (Australia)",
        AnalogVideoStandard.PAL_BG_IT => "PAL-B/G (Italy)",
        _ => std.ToString().Replace('_', '-')
    };

    public static IReadOnlyList<AnalogChannelPreset> GetChannels(AnalogVideoStandard std) => std switch
    {
        AnalogVideoStandard.PAL_BG => PalBgEu,
        AnalogVideoStandard.PAL_I => PalI,
        AnalogVideoStandard.PAL_DK or AnalogVideoStandard.SECAM_DK => PalDkOirt,
        AnalogVideoStandard.SECAM_L => SecamL,
        AnalogVideoStandard.NTSC_M or AnalogVideoStandard.PAL_M or AnalogVideoStandard.PAL_Nc => NtscM,
        AnalogVideoStandard.NTSC_J => NtscJ,
        AnalogVideoStandard.PAL_BG_AU => PalBgAu,
        AnalogVideoStandard.PAL_BG_IT => PalBgIt,
        _ => PalBgEu
    };

    public static double GetLineFrequencyHz(AnalogVideoStandard std) =>
        std is AnalogVideoStandard.NTSC_M or AnalogVideoStandard.NTSC_J or AnalogVideoStandard.PAL_M
            ? 15734.264
            : 15625.0;

    public static int GetActiveHeight(AnalogVideoStandard std) =>
        std is AnalogVideoStandard.NTSC_M or AnalogVideoStandard.NTSC_J or AnalogVideoStandard.PAL_M
            ? 240
            : 288;

    public static bool IsPositiveModulation(AnalogVideoStandard std) =>
        std == AnalogVideoStandard.SECAM_L;

    /// <summary>
    /// Exact TV sound carrier offset relative to the vision carrier (Hz).
    /// Note: French System L' VHF Band I (&lt; 100 MHz) places its AM sound carrier at -6.5 MHz.
    /// </summary>
    public static long GetSoundOffsetHz(AnalogVideoStandard std, long visionFreqHz) => std switch
    {
        AnalogVideoStandard.PAL_BG or AnalogVideoStandard.PAL_BG_AU or AnalogVideoStandard.PAL_BG_IT => 5_500_000L,
        AnalogVideoStandard.PAL_I => 6_000_000L,
        AnalogVideoStandard.PAL_DK or AnalogVideoStandard.SECAM_DK => 6_500_000L,
        AnalogVideoStandard.SECAM_L => visionFreqHz < 100_000_000L ? -6_500_000L : 6_500_000L,
        AnalogVideoStandard.NTSC_M or AnalogVideoStandard.NTSC_J or AnalogVideoStandard.PAL_M or AnalogVideoStandard.PAL_Nc => 4_500_000L,
        _ => 5_500_000L
    };

    public static bool IsAmSound(AnalogVideoStandard std) =>
        std == AnalogVideoStandard.SECAM_L;

    public static int GetSoundDeEmphasisUs(AnalogVideoStandard std) =>
        std is AnalogVideoStandard.NTSC_M or AnalogVideoStandard.NTSC_J or AnalogVideoStandard.PAL_M ? 75 : 50;

    public static double GetSoundDeviationHz(AnalogVideoStandard std) =>
        std is AnalogVideoStandard.NTSC_M or AnalogVideoStandard.NTSC_J or AnalogVideoStandard.PAL_M or AnalogVideoStandard.PAL_Nc
            ? 25_000.0
            : 50_000.0;

    public static int FindNearestIndex(AnalogVideoStandard std, long freqHz)
    {
        var list = GetChannels(std);
        if (list.Count == 0) return -1;
        int bestIdx = 0;
        long bestDiff = long.MaxValue;
        for (int i = 0; i < list.Count; i++)
        {
            long diff = Math.Abs(list[i].VisionCarrierHz - freqHz);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    public static (bool Passed, string Summary) RunSelfTest()
    {
        var stds = Enum.GetValues<AnalogVideoStandard>();
        int totalCh = 0;
        foreach (var std in stds)
        {
            var list = GetChannels(std);
            if (list.Count == 0)
                return (false, $"Empty channel plan for {std}");
            long prev = 0;
            foreach (var ch in list)
            {
                if (ch.VisionCarrierHz < 40_000_000L || ch.VisionCarrierHz > 870_000_000L)
                    return (false, $"Out-of-range frequency {ch.FrequencyMhz:F2} MHz for {std}/{ch.Name}");
                if (ch.VisionCarrierHz <= prev)
                    return (false, $"Non-ascending frequency at {std}/{ch.Name} ({ch.FrequencyMhz:F2} MHz <= {prev / 1_000_000.0:F2} MHz)");
                prev = ch.VisionCarrierHz;
            }
            totalCh += list.Count;
            long sndOff = GetSoundOffsetHz(std, list[^1].VisionCarrierHz);
            if (Math.Abs(sndOff) is not (4_500_000L or 5_500_000L or 6_000_000L or 6_500_000L))
                return (false, $"Invalid sound offset {sndOff} for {std}");
            int deEmp = GetSoundDeEmphasisUs(std);
            if (deEmp is not (50 or 75))
                return (false, $"Invalid de-emphasis {deEmp} for {std}");
        }
        if (GetSoundOffsetHz(AnalogVideoStandard.SECAM_L, 55_750_000L) != -6_500_000L ||
            GetSoundOffsetHz(AnalogVideoStandard.SECAM_L, 471_250_000L) != 6_500_000L)
            return (false, "SECAM_L Band I / UHF sound offset mismatch");
        if (!IsAmSound(AnalogVideoStandard.SECAM_L) || IsAmSound(AnalogVideoStandard.PAL_BG))
            return (false, "IsAmSound flag mismatch");
        return (true, $"Standards={stds.Length}, TotalPresets={totalCh}, AllAscending+SoundOffsets=OK");
    }

    private static List<AnalogChannelPreset> BuildPalBgEurope()
    {
        var list = new List<AnalogChannelPreset>(60);
        // Band I (VHF Low)
        list.Add(P("E2", 48.25, "VHF-I"));
        list.Add(P("E3", 55.25, "VHF-I"));
        list.Add(P("E4", 62.25, "VHF-I"));
        // Band III (VHF High, 7 MHz)
        for (int ch = 5; ch <= 12; ch++)
            list.Add(P($"E{ch}", 175.25 + (ch - 5) * 7.0, "VHF-III"));
        // Band IV / V (UHF, 8 MHz)
        for (int ch = 21; ch <= 69; ch++)
            list.Add(P($"E{ch}", 471.25 + (ch - 21) * 8.0, "UHF"));
        return list;
    }

    private static List<AnalogChannelPreset> BuildPalI()
    {
        var list = new List<AnalogChannelPreset>(58);
        // Ireland VHF Band I / III (System I)
        list.Add(P("A", 45.75, "VHF-I"));
        list.Add(P("B", 53.75, "VHF-I"));
        list.Add(P("C", 61.75, "VHF-I"));
        list.Add(P("D", 175.25, "VHF-III"));
        list.Add(P("E", 183.25, "VHF-III"));
        list.Add(P("F", 191.25, "VHF-III"));
        list.Add(P("G", 199.25, "VHF-III"));
        list.Add(P("H", 207.25, "VHF-III"));
        list.Add(P("I", 215.25, "VHF-III"));
        list.Add(P("J", 223.25, "VHF-III"));
        // UK & Ireland UHF (Ch 21-68, 8 MHz)
        for (int ch = 21; ch <= 68; ch++)
            list.Add(P($"Ch {ch}", 471.25 + (ch - 21) * 8.0, "UHF"));
        return list;
    }

    private static List<AnalogChannelPreset> BuildOirtDk()
    {
        var list = new List<AnalogChannelPreset>(61);
        // OIRT VHF R1-R12 (8 MHz spacing)
        list.Add(P("R1", 49.75, "VHF-I"));
        list.Add(P("R2", 59.25, "VHF-I"));
        list.Add(P("R3", 77.25, "VHF-II"));
        list.Add(P("R4", 85.25, "VHF-II"));
        list.Add(P("R5", 93.25, "VHF-II"));
        for (int ch = 6; ch <= 12; ch++)
            list.Add(P($"R{ch}", 175.25 + (ch - 6) * 8.0, "VHF-III"));
        // UHF 21-69 (8 MHz)
        for (int ch = 21; ch <= 69; ch++)
            list.Add(P($"Ch {ch}", 471.25 + (ch - 21) * 8.0, "UHF"));
        return list;
    }

    private static List<AnalogChannelPreset> BuildSecamL()
    {
        var list = new List<AnalogChannelPreset>(58);
        // France System L' VHF Band I (vision carriers: -6.5 MHz inverted sound offset)
        list.Add(P("L2", 55.75, "VHF-I"));
        list.Add(P("L3", 60.50, "VHF-I"));
        list.Add(P("L4", 63.75, "VHF-I"));
        list.Add(P("L5", 176.00, "VHF-III"));
        list.Add(P("L6", 184.00, "VHF-III"));
        list.Add(P("L7", 192.00, "VHF-III"));
        list.Add(P("L8", 200.00, "VHF-III"));
        list.Add(P("L9", 208.00, "VHF-III"));
        list.Add(P("L10", 216.00, "VHF-III"));
        // France UHF 21-69 (8 MHz)
        for (int ch = 21; ch <= 69; ch++)
            list.Add(P($"Ch {ch}", 471.25 + (ch - 21) * 8.0, "UHF"));
        return list;
    }

    private static List<AnalogChannelPreset> BuildSystemM()
    {
        var list = new List<AnalogChannelPreset>(68);
        // VHF Low Ch 2-6 (6 MHz)
        list.Add(P("Ch 2", 55.25, "VHF-Lo"));
        list.Add(P("Ch 3", 61.25, "VHF-Lo"));
        list.Add(P("Ch 4", 67.25, "VHF-Lo"));
        list.Add(P("Ch 5", 77.25, "VHF-Lo"));
        list.Add(P("Ch 6", 83.25, "VHF-Lo"));
        // VHF High Ch 7-13 (6 MHz)
        for (int ch = 7; ch <= 13; ch++)
            list.Add(P($"Ch {ch}", 175.25 + (ch - 7) * 6.0, "VHF-Hi"));
        // UHF Ch 14-69 (6 MHz)
        for (int ch = 14; ch <= 69; ch++)
            list.Add(P($"Ch {ch}", 471.25 + (ch - 14) * 6.0, "UHF"));
        return list;
    }

    private static List<AnalogChannelPreset> BuildNtscJ()
    {
        var list = new List<AnalogChannelPreset>(62);
        // Japan VHF J1-J12 (6 MHz)
        list.Add(P("J1", 91.25, "VHF-Lo"));
        list.Add(P("J2", 97.25, "VHF-Lo"));
        list.Add(P("J3", 103.25, "VHF-Lo"));
        list.Add(P("J4", 171.25, "VHF-Hi"));
        list.Add(P("J5", 177.25, "VHF-Hi"));
        list.Add(P("J6", 183.25, "VHF-Hi"));
        list.Add(P("J7", 189.25, "VHF-Hi"));
        list.Add(P("J8", 193.25, "VHF-Hi"));
        list.Add(P("J9", 199.25, "VHF-Hi"));
        list.Add(P("J10", 205.25, "VHF-Hi"));
        list.Add(P("J11", 211.25, "VHF-Hi"));
        list.Add(P("J12", 217.25, "VHF-Hi"));
        // Japan UHF J13-J62 (6 MHz)
        for (int ch = 13; ch <= 62; ch++)
            list.Add(P($"J{ch}", 471.25 + (ch - 13) * 6.0, "UHF"));
        return list;
    }

    private static List<AnalogChannelPreset> BuildPalBgAustralia()
    {
        var list = new List<AnalogChannelPreset>(55);
        // Australia VHF (7 MHz)
        list.Add(P("AU0", 46.25, "VHF-I"));
        list.Add(P("AU1", 57.25, "VHF-I"));
        list.Add(P("AU2", 64.25, "VHF-I"));
        list.Add(P("AU3", 86.25, "VHF-II"));
        list.Add(P("AU4", 95.25, "VHF-II"));
        list.Add(P("AU5", 102.25, "VHF-II"));
        list.Add(P("AU6", 175.25, "VHF-III"));
        list.Add(P("AU7", 182.25, "VHF-III"));
        list.Add(P("AU8", 189.25, "VHF-III"));
        list.Add(P("AU9", 196.25, "VHF-III"));
        list.Add(P("AU9A", 203.25, "VHF-III"));
        list.Add(P("AU10", 209.25, "VHF-III"));
        list.Add(P("AU11", 216.25, "VHF-III"));
        // Australia UHF 28-69 (7 MHz)
        for (int ch = 28; ch <= 69; ch++)
            list.Add(P($"AU{ch}", 527.25 + (ch - 28) * 7.0, "UHF"));
        return list;
    }

    private static List<AnalogChannelPreset> BuildPalBgItaly()
    {
        var list = new List<AnalogChannelPreset>(59);
        // Italy legacy VHF A-H2
        list.Add(P("A", 53.75, "VHF-I"));
        list.Add(P("B", 62.25, "VHF-I"));
        list.Add(P("C", 82.25, "VHF-I"));
        list.Add(P("D", 175.25, "VHF-III"));
        list.Add(P("E", 183.75, "VHF-III"));
        list.Add(P("F", 192.25, "VHF-III"));
        list.Add(P("G", 201.25, "VHF-III"));
        list.Add(P("H", 210.25, "VHF-III"));
        list.Add(P("H1", 217.25, "VHF-III"));
        list.Add(P("H2", 224.25, "VHF-III"));
        // Italy UHF 21-69 (8 MHz)
        for (int ch = 21; ch <= 69; ch++)
            list.Add(P($"Ch {ch}", 471.25 + (ch - 21) * 8.0, "UHF"));
        return list;
    }

    private static AnalogChannelPreset P(string name, double mhz, string band) =>
        new(name, (long)Math.Round(mhz * 1_000_000.0), band);
}
