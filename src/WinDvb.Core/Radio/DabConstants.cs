namespace WinDvb.Core.Radio;

public readonly record struct DabChannelDef(string Name, long FrequencyHz);

/// <summary>
/// ETSI EN 300 401 Transmission Mode I constants, Band III channel table,
/// frequency de-interleaving permutation table, and PTY names (modeled on AlbrechtL/welle.io).
/// </summary>
public static class DabConstants
{
    public const int SampleRate = 2_048_000;
    public const int FrameSamples = 196_608; // T_F = 96 ms
    public const int NullSamples = 2_656;    // T_Null
    public const int SymbolSamples = 2_552;  // T_S
    public const int FftSize = 2_048;        // T_U
    public const int GuardSamples = 504;     // T_G
    public const int Carriers = 1_536;       // K
    public const int SymbolsPerFrame = 76;   // L (1 PRS + 3 FIC + 72 MSC)

    // Complete Band III DAB/DAB+ channel plan (5A - 13F, matching welle.io)
    public static readonly DabChannelDef[] BandIIIChannels =
    [
        new("5A", 174_928_000), new("5B", 176_640_000), new("5C", 178_352_000), new("5D", 180_064_000),
        new("6A", 181_936_000), new("6B", 183_648_000), new("6C", 185_360_000), new("6D", 187_072_000),
        new("7A", 188_928_000), new("7B", 190_640_000), new("7C", 192_352_000), new("7D", 194_064_000),
        new("8A", 195_936_000), new("8B", 197_648_000), new("8C", 199_360_000), new("8D", 201_072_000),
        new("9A", 202_928_000), new("9B", 204_640_000), new("9C", 206_352_000), new("9D", 208_064_000),
        new("10A", 209_936_000), new("10B", 211_648_000), new("10C", 213_360_000), new("10D", 215_072_000),
        new("11A", 216_928_000), new("11B", 218_640_000), new("11C", 220_352_000), new("11D", 222_064_000),
        new("12A", 223_936_000), new("12B", 225_648_000), new("12C", 227_360_000), new("12D", 229_072_000),
        new("13A", 230_784_000), new("13B", 232_496_000), new("13C", 234_208_000), new("13D", 235_776_000),
        new("13E", 237_488_000), new("13F", 239_200_000)
    ];

    public static readonly string[] PtyNames =
    [
        "None", "News", "Current Affairs", "Information", "Sport", "Education", "Drama", "Culture",
        "Science", "Varied", "Pop Music", "Rock Music", "Easy Listening", "Light Classical",
        "Serious Classical", "Other Music", "Weather", "Finance", "Children's", "Social Affairs",
        "Religion", "Phone-In", "Travel", "Leisure", "Jazz Music", "Country Music",
        "National Music", "Oldies Music", "Folk Music", "Documentary", "Alarm Test", "Alarm"
    ];

    /// <summary>
    /// ETSI EN 300 401 Section 14.6 Mode I Frequency De-interleaving table:
    /// maps logical carrier index n (0..1535) to FFT bin index (0..2047).
    /// </summary>
    public static readonly int[] FreqInterleaveBins = BuildFreqInterleaveTable();

    private static int[] BuildFreqInterleaveTable()
    {
        int[] table = new int[Carriers];
        int pi = 0;
        int idx = 0;
        for (int i = 0; i < FftSize && idx < Carriers; i++)
        {
            if (i > 0) pi = (13 * pi + 511) & 2047;
            if (pi >= 256 && pi <= 1792 && pi != 1024)
            {
                int k = pi - 1024; // -768 .. +768 (excluding 0)
                table[idx++] = (k + FftSize) & (FftSize - 1);
            }
        }
        return table;
    }

    public static long GetFrequencyHz(string channelName)
    {
        foreach (var ch in BandIIIChannels)
            if (string.Equals(ch.Name, channelName, StringComparison.OrdinalIgnoreCase))
                return ch.FrequencyHz;
        return 218_640_000L; // 11B default
    }
}
