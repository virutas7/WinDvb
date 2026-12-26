namespace WinDvb.Core.Radio;

public readonly record struct IsdbtChannelDef(int Channel, long FrequencyHz);

/// <summary>
/// ARIB STD-B31 / ABNT NBR 15601 ISDB-T 1-Seg (Central Segment 0, 428.57 kHz) constants.
/// Used in Argentina (TDA), Brazil (SBTVD), Japan, Chile, Peru, Uruguay, and most of Latin America.
/// Sampled at 2,031,746 Hz (= 1/4 of the official 512/63 MHz ISDB-T clock), giving an exact
/// 2048-point FFT for Mode 3 (T_U = 1008 us, 432 active 1-Seg carriers, GI = 64/128/256/512 samples).
/// </summary>
public static class IsdbtConstants
{
    public const int SampleRate = 2_031_746; // 512/63 MHz / 4 -> exact Mode 3 2048-point FFT
    public const int FftSize = 2_048;        // T_U = 1008 us
    public const int ActiveCarriers1Seg = 432; // Mode 3 central segment (-216..+215 around DC)
    public const ushort TmccSyncWord0 = 0x35EE; // 0011 0101 1110 1110 (even frames)
    public const ushort TmccSyncWord1 = 0xCA11; // 1100 1010 0001 0001 (odd frames, inverted)

    // Mode 3 Guard Interval lengths in samples at 2,031,746 Hz
    public static readonly (string Label, int Samples)[] GuardIntervals =
    [
        ("1/32", 64),
        ("1/16", 128),
        ("1/8", 256),
        ("1/4", 512)
    ];

    // Mode 3 TMCC carrier offsets inside Segment 0 (relative to segment start, 0..431)
    public static readonly int[] Mode3TmccOffsets = [70, 133, 233, 410];

    // Complete UHF ISDB-T Channel Plan (Ch 14 - Ch 69, 6 MHz spacing with exact +1/7 MHz = +142,857 Hz offset)
    public static readonly IsdbtChannelDef[] UhfChannels = BuildUhfChannels();

    private static IsdbtChannelDef[] BuildUhfChannels()
    {
        var list = new IsdbtChannelDef[56];
        for (int ch = 14; ch <= 69; ch++)
            list[ch - 14] = new IsdbtChannelDef(ch, 473_142_857L + (ch - 14L) * 6_000_000L);
        return list;
    }

    public static long GetFrequencyHz(int channel)
    {
        int c = Math.Clamp(channel, 14, 69);
        return 473_142_857L + (c - 14L) * 6_000_000L;
    }

    public static string DecodeModulation(int code) => code switch
    {
        0 => "DQPSK",
        1 => "QPSK",
        2 => "16-QAM",
        3 => "64-QAM",
        7 => "Unused",
        _ => "Reserved"
    };

    public static string DecodeCodeRate(int code) => code switch
    {
        0 => "1/2",
        1 => "2/3",
        2 => "3/4",
        3 => "5/6",
        4 => "7/8",
        7 => "Unused",
        _ => "Reserved"
    };
}
