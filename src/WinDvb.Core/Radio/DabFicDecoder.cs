using System.Text;

namespace WinDvb.Core.Radio;

/// <summary>
/// ETSI EN 300 401 DAB / DAB+ Fast Information Channel (FIC) decoder modeled on AlbrechtL/welle.io:
/// - Depuncturing (PI_16 x 21 + PI_15 x 3 + 24 tail bits -> 3096 soft bits)
/// - 64-state Rate-1/4 Viterbi decoder (octal polynomials 0133, 0171, 0145, 0133)
/// - Energy dispersal PRBS descrambler (x^9 + x^5 + 1)
/// - CRC-16-CCITT validation on each 32-byte FIB
/// - FIG 0/1 (Sub-channels & bitrates), FIG 0/2 (Services & DAB/DAB+ flags),
///   FIG 1/0 (Ensemble label), FIG 1/1 (Service labels).
/// </summary>
public sealed class DabFicDecoder
{
    // ETSI EN 300 401 puncturing vectors (length 32)
    private static readonly byte[] Pi16 =
    [
        1,1,1,0, 1,1,1,0, 1,1,1,0, 1,1,1,0,
        1,1,1,0, 1,1,1,0, 1,1,1,0, 1,1,1,0
    ];
    private static readonly byte[] Pi15 =
    [
        1,1,1,0, 1,1,1,0, 1,1,1,0, 1,1,1,0,
        1,1,1,0, 1,1,1,0, 1,1,1,0, 1,1,0,0
    ];
    // ETSI EN 300 401 Section 11.2: 24 tail bits punctured to 12 bits (PI_X)
    private static readonly byte[] PiTail24 =
    [
        1,1,0,0, 1,1,0,0, 1,1,0,0, 1,1,0,0, 1,1,0,0, 1,1,0,0
    ];

    private static readonly byte[] Prbs768 = BuildPrbs(768);
    private static readonly byte[] BranchOut0 = new byte[128];
    private static readonly byte[] BranchOut1 = new byte[128];
    private static readonly byte[] BranchOut2 = new byte[128];
    private static readonly byte[] BranchOut3 = new byte[128];

    static DabFicDecoder()
    {
        // Precompute rate-1/4 convolutional outputs for all (state 0..63, input bit 0..1)
        // Polynomials (ETSI EN 300 401): G0=0133 (0x5B), G1=0171 (0x79), G2=0145 (0x65), G3=0133 (0x5B)
        for (int state = 0; state < 64; state++)
        {
            for (int bit = 0; bit < 2; bit++)
            {
                int reg = (bit << 6) | state; // bit6 = newest input, bit5..0 = state
                int idx = (state << 1) | bit;
                BranchOut0[idx] = Parity(reg & 0x5B);
                BranchOut1[idx] = Parity(reg & 0x79);
                BranchOut2[idx] = Parity(reg & 0x65);
                BranchOut3[idx] = Parity(reg & 0x5B);
            }
        }
    }

    private static byte Parity(int v)
    {
        v ^= v >> 4;
        v ^= v >> 2;
        v ^= v >> 1;
        return (byte)(v & 1);
    }

    private static byte[] BuildPrbs(int bits)
    {
        byte[] outBits = new byte[bits];
        int reg = 0x1FF; // 9 bits all 1s
        for (int i = 0; i < bits; i++)
        {
            int b = ((reg >> 8) ^ (reg >> 4)) & 1;
            reg = ((reg << 1) | b) & 0x1FF;
            outBits[i] = (byte)b;
        }
        return outBits;
    }

    private readonly object _lock = new();
    private readonly Dictionary<int, (int StartCu, int SizeCu, int BitrateKbps, string Prot)> _subChannels = new();
    private readonly Dictionary<uint, SavedDabService> _services = new();
    private string _ensembleLabel = "";
    private int _ensembleId;
    private string _channelName = "";
    private long _freqHz;
    public int CrcPassCount { get; private set; }
    public int CrcFailCount { get; private set; }

    public string EnsembleLabel { get { lock (_lock) return _ensembleLabel; } }
    public int EnsembleId { get { lock (_lock) return _ensembleId; } }

    public void Reset(string channelName, long freqHz)
    {
        lock (_lock)
        {
            _channelName = channelName;
            _freqHz = freqHz;
            _ensembleLabel = "";
            _ensembleId = 0;
            _subChannels.Clear();
            _services.Clear();
            CrcPassCount = 0;
            CrcFailCount = 0;
        }
    }

    public List<SavedDabService> GetServicesSnapshot()
    {
        lock (_lock)
        {
            return _services.Values
                .OrderBy(s => s.ServiceLabel)
                .Select(s => new SavedDabService
                {
                    Channel = _channelName,
                    FrequencyHz = _freqHz,
                    EnsembleLabel = _ensembleLabel,
                    EnsembleId = _ensembleId,
                    ServiceLabel = string.IsNullOrWhiteSpace(s.ServiceLabel) ? $"Service 0x{s.ServiceId:X4}" : s.ServiceLabel,
                    ServiceId = s.ServiceId,
                    SubChannelId = s.SubChannelId,
                    StartAddressCu = s.StartAddressCu,
                    SubChannelSizeCu = s.SubChannelSizeCu,
                    BitrateKbps = s.BitrateKbps,
                    IsDabPlus = s.IsDabPlus,
                    ProtectionLabel = s.ProtectionLabel,
                    Pty = s.Pty
                })
                .ToList();
        }
    }

    // Reusable Viterbi & FIC scratch buffers (zero per-block GC churn)
    private readonly float[] _depunct = new float[3096];
    private readonly float[] _prevMetric = new float[64];
    private readonly float[] _currMetric = new float[64];
    private readonly byte[,] _traceback = new byte[774, 64];
    private readonly byte[] _decodedBits = new byte[768];
    private readonly byte[] _fibBytes = new byte[96];

    /// <summary>
    /// Process one FIC block of 2304 punctured soft bits (from 3/4 of a Mode I FIC symbol triad).
    /// Positive soft value = bit '1', negative = bit '0'.
    /// </summary>
    public void ProcessFicBlock(ReadOnlySpan<float> puncturedSoft2304)
    {
        if (puncturedSoft2304.Length < 2304) return;

        // 1. Depuncture 2304 -> 3096 soft bits (774 * 4)
        float[] depunct = _depunct;
        int inPos = 0, outPos = 0;

        // 21 blocks * 128 bits using PI_16 (4 x 32)
        for (int blk = 0; blk < 21; blk++)
        {
            for (int rep = 0; rep < 4; rep++)
            {
                for (int i = 0; i < 32; i++)
                    depunct[outPos++] = Pi16[i] != 0 ? puncturedSoft2304[inPos++] : 0f;
            }
        }
        // 3 blocks * 128 bits using PI_15 (4 x 32)
        for (int blk = 0; blk < 3; blk++)
        {
            for (int rep = 0; rep < 4; rep++)
            {
                for (int i = 0; i < 32; i++)
                    depunct[outPos++] = Pi15[i] != 0 ? puncturedSoft2304[inPos++] : 0f;
            }
        }
        // 24 tail bits punctured with PI_X -> 12 transmitted bits (total 2016 + 276 + 12 = 2304)
        for (int i = 0; i < 24; i++)
            depunct[outPos++] = PiTail24[i] != 0 ? puncturedSoft2304[inPos++] : 0f;

        // 2. Viterbi decode 3096 soft bits -> 768 info bits
        byte[] decodedBits = ViterbiDecode768(depunct);

        // 3. Energy dispersal descrambling
        byte[] fibBytes = _fibBytes;
        Array.Clear(fibBytes);
        for (int i = 0; i < 768; i++)
        {
            int b = decodedBits[i] ^ Prbs768[i];
            fibBytes[i >> 3] = (byte)((fibBytes[i >> 3] << 1) | b);
        }

        // 4. Validate CRC-16 and parse each of the 3 FIBs (32 bytes each)
        for (int f = 0; f < 3; f++)
        {
            ReadOnlySpan<byte> fib = fibBytes.AsSpan(f * 32, 32);
            if (CheckFibCrc16(fib))
            {
                CrcPassCount++;
                ParseFib(fib);
            }
            else
            {
                CrcFailCount++;
            }
        }
    }

    private byte[] ViterbiDecode768(float[] soft3096)
    {
        const int steps = 774; // 768 info + 6 tail
        float[] prevMetric = _prevMetric;
        float[] currMetric = _currMetric;
        byte[,] traceback = _traceback;

        Array.Fill(prevMetric, -1e9f);
        prevMetric[0] = 0f;

        for (int t = 0; t < steps; t++)
        {
            float s0 = soft3096[t * 4];
            float s1 = soft3096[t * 4 + 1];
            float s2 = soft3096[t * 4 + 2];
            float s3 = soft3096[t * 4 + 3];

            Array.Fill(currMetric, -1e9f);

            for (int state = 0; state < 64; state++)
            {
                float pm = prevMetric[state];
                if (pm < -1e8f) continue;

                int maxBit = t >= 768 ? 0 : 1; // force tail bits = 0
                for (int bit = 0; bit <= maxBit; bit++)
                {
                    int idx = (state << 1) | bit;
                    float bm = (BranchOut0[idx] != 0 ? s0 : -s0)
                             + (BranchOut1[idx] != 0 ? s1 : -s1)
                             + (BranchOut2[idx] != 0 ? s2 : -s2)
                             + (BranchOut3[idx] != 0 ? s3 : -s3);

                    int nextState = (state >> 1) | (bit << 5);
                    float cand = pm + bm;
                    if (cand > currMetric[nextState])
                    {
                        currMetric[nextState] = cand;
                        traceback[t, nextState] = (byte)((state << 1) | bit);
                    }
                }
            }
            (prevMetric, currMetric) = (currMetric, prevMetric);
        }

        // Traceback from state 0
        byte[] bits = _decodedBits;
        int st = 0;
        for (int t = steps - 1; t >= 0; t--)
        {
            byte tb = traceback[t, st];
            int bit = tb & 1;
            int prevSt = tb >> 1;
            if (t < 768) bits[t] = (byte)bit;
            st = prevSt;
        }
        return bits;
    }

    public static bool CheckFibCrc16(ReadOnlySpan<byte> fib32)
    {
        ushort crc = ComputeCrc16(fib32[..30]);
        ushort rx = (ushort)((fib32[30] << 8) | fib32[31]);
        return crc == rx;
    }

    public static ushort ComputeCrc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= (ushort)(data[i] << 8);
            for (int b = 0; b < 8; b++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return (ushort)(crc ^ 0xFFFF);
    }

    private void ParseFib(ReadOnlySpan<byte> fib)
    {
        int pos = 0;
        while (pos < 30)
        {
            byte hdr = fib[pos];
            if (hdr == 0xFF) break; // End marker
            int figType = (hdr >> 5) & 0x07;
            int figLen = hdr & 0x1F;
            if (figLen == 0 || pos + 1 + figLen > 30) break;

            ReadOnlySpan<byte> body = fib.Slice(pos + 1, figLen);
            if (figType == 0) ParseFig0(body);
            else if (figType == 1) ParseFig1(body);

            pos += 1 + figLen;
        }
    }

    private void ParseFig0(ReadOnlySpan<byte> body)
    {
        if (body.Length < 2) return;
        // Skip Other-Ensemble (OE=1) FIGs so neighboring multiplexes don't pollute this ensemble
        if ((body[0] & 0x40) != 0) return;
        int ext = body[0] & 0x1F;
        int p = 1;

        // FIG 0/1: Basic sub-channel organization
        if (ext == 1)
        {
            while (p + 2 < body.Length)
            {
                int subChId = (body[p] >> 2) & 0x3F;
                int startAddr = ((body[p] & 0x03) << 8) | body[p + 1];
                bool longForm = (body[p + 2] & 0x80) != 0;
                if (longForm && p + 3 < body.Length)
                {
                    int option = (body[p + 2] >> 4) & 0x07;
                    int protLevel = (body[p + 2] >> 2) & 0x03;
                    int sizeCu = ((body[p + 2] & 0x03) << 8) | body[p + 3];
                    (int kbps, string protLabel) = EstimateEepBitrate(option, protLevel, sizeCu);
                    lock (_lock)
                    {
                        _subChannels[subChId] = (startAddr, sizeCu, kbps, protLabel);
                        foreach (var svc in _services.Values.Where(s => s.SubChannelId == subChId))
                        {
                            svc.StartAddressCu = startAddr;
                            svc.SubChannelSizeCu = sizeCu;
                            svc.BitrateKbps = kbps;
                            svc.ProtectionLabel = protLabel;
                        }
                    }
                    p += 4;
                }
                else
                {
                    // Short form (UEP, DAB MP2)
                    int tableIdx = body[p + 2] & 0x3F;
                    int kbps = Math.Clamp(32 + (tableIdx / 5) * 16, 32, 384);
                    lock (_lock)
                    {
                        _subChannels[subChId] = (startAddr, 0, kbps, "UEP");
                    }
                    p += 3;
                }
            }
        }
        // FIG 0/2: Basic service & service component definition
        else if (ext == 2)
        {
            bool pd = (body[0] & 0x20) != 0; // 0 = 16-bit audio SId, 1 = 32-bit data SId
            while (p + (pd ? 5 : 3) <= body.Length)
            {
                uint sid;
                if (!pd)
                {
                    sid = (uint)((body[p] << 8) | body[p + 1]);
                    p += 2;
                }
                else
                {
                    sid = (uint)((body[p] << 24) | (body[p + 1] << 16) | (body[p + 2] << 8) | body[p + 3]);
                    p += 4;
                }
                if (p >= body.Length) break;
                int numComp = body[p] & 0x0F;
                p++;
                for (int c = 0; c < numComp && p + 1 < body.Length; c++)
                {
                    int tmid = (body[p] >> 6) & 0x03;
                    int ascty = body[p] & 0x3F;
                    int subChId = (body[p + 1] >> 2) & 0x3F;
                    if (tmid == 0) // MSC stream audio
                    {
                        bool isDabPlus = ascty == 63;
                        lock (_lock)
                        {
                            if (!_services.TryGetValue(sid, out var svc))
                            {
                                svc = new SavedDabService { ServiceId = sid };
                                _services[sid] = svc;
                            }
                            svc.SubChannelId = subChId;
                            svc.IsDabPlus = isDabPlus;
                            if (_subChannels.TryGetValue(subChId, out var sc))
                            {
                                svc.StartAddressCu = sc.StartCu;
                                svc.SubChannelSizeCu = sc.SizeCu;
                                svc.BitrateKbps = sc.BitrateKbps;
                                svc.ProtectionLabel = sc.Prot;
                            }
                        }
                    }
                    p += 2;
                }
            }
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly char[] EbuLatinHigh =
    [
        // 0x80..0x9F (ETSI TS 101 756 Annex C Table C.1 — EBU Latin)
        'á','à','é','è','í','ì','ó','ò','ú','ù','Ñ','Ç','Ş','ß','¡','Ĳ',
        'â','ä','ê','ë','î','ï','ô','ö','û','ü','ñ','ç','ş','ğ','ı','ĳ',
        // 0xA0..0xBF
        'ª','α','©','‰','Ğ','ě','ň','ő','π','€','£','$','←','↑','→','↓',
        'º','¹','²','³','±','İ','ń','ű','μ','¿','÷','°','¼','½','¾','§',
        // 0xC0..0xDF
        'Á','À','É','È','Í','Ì','Ó','Ò','Ú','Ù','Ř','Č','Š','Ž','Đ','Ŀ',
        'Â','Ä','Ê','Ë','Î','Ï','Ô','Ö','Û','Ü','ř','č','š','ž','đ','ŀ',
        // 0xE0..0xFF
        'Ã','Å','Æ','Œ','ŷ','Ý','Õ','Ø','Þ','Ŋ','Ŕ','Ć','Ś','Ź','Ŧ','ð',
        'ã','å','æ','œ','ŵ','ý','õ','ø','þ','ŋ','ŕ','ć','ś','ź','ŧ',' '
    ];

    public static string DecodeDabLabel(ReadOnlySpan<byte> raw, int charset)
    {
        if (charset == 0x0F)
            return Encoding.UTF8.GetString(raw).Trim();
        if (charset == 0x06)
            return Encoding.BigEndianUnicode.GetString(raw).Trim();

        bool hasUtf8Lead = false;
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] >= 0xC2) { hasUtf8Lead = true; break; }
        }
        if (hasUtf8Lead)
        {
            try { return StrictUtf8.GetString(raw).Trim(); }
            catch (DecoderFallbackException) { }
        }

        // ETSI TS 101 756 EBU Latin (charset 0x00)
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            byte b = raw[i];
            sb.Append(b < 0x80 ? (char)b : EbuLatinHigh[b - 0x80]);
        }
        return sb.ToString().Trim();
    }

    private void ParseFig1(ReadOnlySpan<byte> body)
    {
        if (body.Length < 19) return;
        // Skip Other-Ensemble (OE=1) labels so neighboring multiplexes don't overwrite this ensemble
        if ((body[0] & 0x08) != 0) return;
        int charset = (body[0] >> 4) & 0x0F;
        int ext = body[0] & 0x07;
        // FIG 1/0: Ensemble label (2-byte EId + 16-byte label + 2-byte char flag)
        if (ext == 0 && body.Length >= 19)
        {
            int eid = (body[1] << 8) | body[2];
            string label = DecodeDabLabel(body.Slice(3, 16), charset);
            lock (_lock)
            {
                _ensembleId = eid;
                if (!string.IsNullOrWhiteSpace(label)) _ensembleLabel = label;
            }
        }
        // FIG 1/1: Programme service label (2-byte SId + 16-byte label)
        else if (ext == 1 && body.Length >= 19)
        {
            uint sid = (uint)((body[1] << 8) | body[2]);
            string label = DecodeDabLabel(body.Slice(3, 16), charset);
            lock (_lock)
            {
                if (!_services.TryGetValue(sid, out var svc))
                {
                    svc = new SavedDabService { ServiceId = sid };
                    _services[sid] = svc;
                }
                if (!string.IsNullOrWhiteSpace(label)) svc.ServiceLabel = label;
            }
        }
    }

    private static (int Kbps, string Prot) EstimateEepBitrate(int option, int protLevel, int sizeCu)
    {
        if (option == 0) // EEP-A
        {
            int kbps = protLevel switch
            {
                0 => (sizeCu * 8) / 12,
                1 => (sizeCu * 8) / 8,
                2 => (sizeCu * 8) / 6,
                _ => (sizeCu * 8) / 4
            };
            return (kbps, $"EEP-{protLevel + 1}A");
        }
        else // EEP-B
        {
            int kbps = protLevel switch
            {
                0 => (sizeCu * 32) / 27,
                1 => (sizeCu * 32) / 21,
                2 => (sizeCu * 32) / 18,
                _ => (sizeCu * 32) / 15
            };
            return (kbps, $"EEP-{protLevel + 1}B");
        }
    }

    /// <summary>
    /// End-to-end deterministic self-test of the DAB/DAB+ FIC pipeline:
    /// encodes a real ETSI EN 300 401 FIB (FIG 1/0 Ensemble + FIG 0/1 SubCh + FIG 0/2 Service + FIG 1/1 Label)
    /// through CRC-16 -> PRBS -> Rate-1/4 Convolutional Encoder -> Puncturing -> Viterbi -> FIG Parser.
    /// </summary>
    public static (bool Passed, string Summary) RunSelfTest()
    {
        byte[] fibs = new byte[96];
        Array.Fill(fibs, (byte)0xFF);

        // FIB 0: FIG 1/0 Ensemble Label "SPAIN DAB+ TEST " (EId 0xE101)
        int p = 0;
        fibs[p++] = (1 << 5) | 21; // Type 1, len 21
        fibs[p++] = 0x00;          // Charset 0, Ext 0
        fibs[p++] = 0xE1; fibs[p++] = 0x01;
        Encoding.Latin1.GetBytes("SPAIN DAB+ TEST ").CopyTo(fibs, p); p += 16;
        fibs[p++] = 0xFF; fibs[p++] = 0xFF;
        ushort crc0 = ComputeCrc16(fibs.AsSpan(0, 30));
        fibs[30] = (byte)(crc0 >> 8); fibs[31] = (byte)(crc0 & 0xFF);

        // FIB 1: FIG 0/1 SubCh 3 (EEP-3A, 72 CU -> 96 kbps) + FIG 0/2 SId 0xE211 DAB+ on SubCh 3
        p = 32;
        fibs[p++] = (0 << 5) | 5;  // Type 0, len 5
        fibs[p++] = 0x01;          // Ext 1
        fibs[p++] = (3 << 2) | 0;  // SubChId=3, StartAddr hi=0
        fibs[p++] = 0x00;          // StartAddr lo=0
        fibs[p++] = 0x80 | (0 << 4) | (2 << 2) | 0; // Long form, EEP-A (opt=0), Prot 3A (2), Size hi=0
        fibs[p++] = 72;            // Size lo=72 CU -> 96 kbps

        fibs[p++] = (0 << 5) | 6;  // Type 0, len 6
        fibs[p++] = 0x02;          // Ext 2, P/D=0
        fibs[p++] = 0xE2; fibs[p++] = 0x11; // SId 0xE211
        fibs[p++] = 0x01;          // 1 component
        fibs[p++] = 63;            // TMId=00 (audio), ASCTy=63 (DAB+)
        fibs[p++] = (3 << 2);      // SubChId=3
        ushort crc1 = ComputeCrc16(fibs.AsSpan(32, 30));
        fibs[62] = (byte)(crc1 >> 8); fibs[63] = (byte)(crc1 & 0xFF);

        // FIB 2: FIG 1/1 Service Label "RNE RADIO 3     " for SId 0xE211
        p = 64;
        fibs[p++] = (1 << 5) | 21;
        fibs[p++] = 0x01;          // Ext 1
        fibs[p++] = 0xE2; fibs[p++] = 0x11;
        Encoding.Latin1.GetBytes("RNE RADIO 3     ").CopyTo(fibs, p); p += 16;
        fibs[p++] = 0xFF; fibs[p++] = 0xFF;
        ushort crc2 = ComputeCrc16(fibs.AsSpan(64, 30));
        fibs[94] = (byte)(crc2 >> 8); fibs[95] = (byte)(crc2 & 0xFF);

        // Unpack + PRBS scramble + Rate-1/4 encode + Puncture -> 2304 soft bits
        byte[] scrambled = new byte[774];
        for (int i = 0; i < 768; i++)
            scrambled[i] = (byte)(((fibs[i >> 3] >> (7 - (i & 7))) & 1) ^ Prbs768[i]);

        float[] coded = new float[3096];
        int st = 0;
        for (int t = 0; t < 774; t++)
        {
            int bit = scrambled[t];
            int idx = (st << 1) | bit;
            coded[t * 4] = BranchOut0[idx] != 0 ? 1f : -1f;
            coded[t * 4 + 1] = BranchOut1[idx] != 0 ? 1f : -1f;
            coded[t * 4 + 2] = BranchOut2[idx] != 0 ? 1f : -1f;
            coded[t * 4 + 3] = BranchOut3[idx] != 0 ? 1f : -1f;
            st = (st >> 1) | (bit << 5);
        }

        float[] punct = new float[2304];
        int inP = 0, outP = 0;
        for (int blk = 0; blk < 21; blk++)
            for (int rep = 0; rep < 4; rep++)
                for (int i = 0; i < 32; i++) { float v = coded[inP++]; if (Pi16[i] != 0) punct[outP++] = v; }
        for (int blk = 0; blk < 3; blk++)
            for (int rep = 0; rep < 4; rep++)
                for (int i = 0; i < 32; i++) { float v = coded[inP++]; if (Pi15[i] != 0) punct[outP++] = v; }
        for (int i = 0; i < 24; i++) { float v = coded[inP++]; if (PiTail24[i] != 0) punct[outP++] = v; }

        var dec = new DabFicDecoder();
        dec.Reset("11B", 218_640_000);
        dec.ProcessFicBlock(punct);
        var svcs = dec.GetServicesSnapshot();

        byte[] utf8Sample = Encoding.UTF8.GetBytes("#RTL102.5 napulè");
        bool utf8Ok = DecodeDabLabel(utf8Sample, 0x0F) == "#RTL102.5 napulè"
                   && DecodeDabLabel(utf8Sample, 0x00) == "#RTL102.5 napulè";

        bool ok = dec.CrcPassCount == 3 && dec.CrcFailCount == 0
               && dec.EnsembleLabel == "SPAIN DAB+ TEST"
               && svcs.Count == 1
               && svcs[0].ServiceLabel == "RNE RADIO 3"
               && svcs[0].BitrateKbps == 96
               && svcs[0].IsDabPlus
               && utf8Ok;

        return (ok, $"CRC={dec.CrcPassCount}/3 Ensemble='{dec.EnsembleLabel}' Service='{(svcs.Count > 0 ? svcs[0].ServiceLabel : "none")}' {(svcs.Count > 0 ? $"{svcs[0].BitrateKbps}kbps {svcs[0].ModeBadge} {svcs[0].ProtectionLabel}" : "")} UTF8={utf8Ok}");
    }
}
