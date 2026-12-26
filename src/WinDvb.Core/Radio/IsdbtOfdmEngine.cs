namespace WinDvb.Core.Radio;

public sealed class SavedIsdbtChannel
{
    public int Channel { get; set; }
    public long FrequencyHz { get; set; }
    public string GuardInterval { get; set; } = "1/8";
    public string Modulation { get; set; } = "QPSK";
    public string CodeRate { get; set; } = "2/3";
    public double SnrDb { get; set; }
    public bool TmccLocked { get; set; }
    public double FrequencyMhz => FrequencyHz / 1_000_000.0;
    public string Label => $"Ch {Channel} ({FrequencyMhz:F3} MHz)";
}

/// <summary>
/// ISDB-T 1-Seg (Mode 3, 428.57 kHz central segment) OFDM &amp; TMCC engine.
/// - Samples at 2,031,746 Hz (exact 2048-point FFT for Mode 3 T_U = 1008 us)
/// - Auto-detects Guard Interval (1/32, 1/16, 1/8, 1/4) via cyclic-prefix correlation
/// - Estimates fine carrier frequency offset (Hz) and CP-correlation SNR (dB)
/// - Extracts DBPSK TMCC bits from Mode 3 TMCC carriers, syncs 16-bit sync word (0x35EE/0xCA11),
///   and decodes Segment A (1-Seg) modulation, code rate, and EWS flag.
/// - Includes a deterministic RunSelfTest() verifying Mode 3 CP sync, freq offset &amp; TMCC decoding.
/// </summary>
public sealed class IsdbtOfdmEngine
{
    private readonly float[] _bufI = new float[IsdbtConstants.FftSize * 10];
    private readonly float[] _bufQ = new float[IsdbtConstants.FftSize * 10];
    private int _writePos;
    private float _dcI, _dcQ;

    private readonly float[] _fftRe = new float[IsdbtConstants.FftSize];
    private readonly float[] _fftIm = new float[IsdbtConstants.FftSize];
    private readonly float[] _prevTmccRe = new float[4];
    private readonly float[] _prevTmccIm = new float[4];
    private bool _hasPrevTmcc;
    private readonly byte[] _tmccRing = new byte[204];
    private int _tmccBitsCollected;
    private readonly float[] _spectrumBins = new float[64];

    private static readonly float[] CosLut = BuildCosLut();
    private static readonly float[] SinLut = BuildSinLut();
    private static readonly int[] BitRev = BuildBitRev();

    public int Channel { get; private set; } = 23;
    public long FrequencyHz { get; private set; } = IsdbtConstants.GetFrequencyHz(23);
    public bool OfdmSynced { get; private set; }
    public bool TmccLocked { get; private set; }
    public string GuardInterval { get; private set; } = "—";
    public string Modulation { get; private set; } = "—";
    public string CodeRate { get; private set; } = "—";
    public bool EmergencyWarning { get; private set; }
    public double SnrDb { get; private set; }
    public double SignalDbfs { get; private set; } = -90;
    public double ClipPct { get; private set; }
    public double FreqOffsetHz { get; private set; }
    public int TmccFramesDecoded { get; private set; }
    public float[] GetSpectrumBins() => (float[])_spectrumBins.Clone();

    public void Reset(int channel)
    {
        Channel = Math.Clamp(channel, 14, 69);
        FrequencyHz = IsdbtConstants.GetFrequencyHz(Channel);
        _writePos = 0;
        _dcI = _dcQ = 0;
        _hasPrevTmcc = false;
        _tmccBitsCollected = 0;
        OfdmSynced = false;
        TmccLocked = false;
        GuardInterval = "—";
        Modulation = "—";
        CodeRate = "—";
        EmergencyWarning = false;
        SnrDb = 0;
        FreqOffsetHz = 0;
        TmccFramesDecoded = 0;
        Array.Clear(_spectrumBins);
    }

    public void ProcessIqBytes(ReadOnlySpan<byte> iqBytes)
    {
        int pairs = iqBytes.Length / 2;
        if (pairs == 0) return;

        const float scale = 1f / 128f;
        double pwr = 0;
        int clip = 0;

        for (int n = 0; n < pairs; n++)
        {
            byte bi = iqBytes[n * 2];
            byte bq = iqBytes[n * 2 + 1];
            if (bi <= 1 || bi >= 254 || bq <= 1 || bq >= 254) clip++;

            float fi = (bi - 127.5f) * scale;
            float fq = (bq - 127.5f) * scale;
            _dcI += 0.0003f * (fi - _dcI);
            _dcQ += 0.0003f * (fq - _dcQ);
            fi -= _dcI;
            fq -= _dcQ;
            pwr += fi * fi + fq * fq;

            if (_writePos < _bufI.Length)
            {
                _bufI[_writePos] = fi;
                _bufQ[_writePos] = fq;
                _writePos++;
            }
        }

        SignalDbfs = Math.Round(20.0 * Math.Log10(Math.Max(1e-6, Math.Sqrt(pwr / pairs))), 1);
        ClipPct = Math.Round(100.0 * clip / pairs, 2);

        const int need = IsdbtConstants.FftSize * 4;
        if (_writePos >= need)
        {
            AnalyzeBuffer();
            int keep = _writePos - (IsdbtConstants.FftSize * 2);
            if (keep > 0)
            {
                Array.Copy(_bufI, IsdbtConstants.FftSize * 2, _bufI, 0, keep);
                Array.Copy(_bufQ, IsdbtConstants.FftSize * 2, _bufQ, 0, keep);
                _writePos = keep;
            }
            else _writePos = 0;
        }
    }

    private void AnalyzeBuffer()
    {
        // 1. Cyclic-prefix correlation across all 4 official Mode 3 Guard Intervals (largest -> smallest).
        // A shorter sub-window inside a longer CP also yields high rho, so we weight slightly by GI length
        // to unambiguously identify the true guard interval (e.g. 1/8 vs 1/32).
        double bestScore = 0;
        double bestRho = 0;
        int bestGiSamples = 256;
        string bestGiLabel = "1/8";
        int bestPos = 0;
        double bestPhase = 0;

        for (int gIdx = IsdbtConstants.GuardIntervals.Length - 1; gIdx >= 0; gIdx--)
        {
            var (label, giLen) = IsdbtConstants.GuardIntervals[gIdx];
            double lenBonus = 1.0 + 0.06 * gIdx; // 1/32: 1.00, 1/16: 1.06, 1/8: 1.12, 1/4: 1.18
            int maxStart = Math.Min(_writePos - IsdbtConstants.FftSize - giLen - 1, IsdbtConstants.FftSize + giLen);
            for (int pos = 0; pos < maxStart; pos += 16)
            {
                double re = 0, im = 0, pA = 0, pB = 0;
                for (int k = 0; k < giLen; k++)
                {
                    float aRe = _bufI[pos + k], aIm = _bufQ[pos + k];
                    float bRe = _bufI[pos + k + IsdbtConstants.FftSize], bIm = _bufQ[pos + k + IsdbtConstants.FftSize];
                    re += bRe * aRe + bIm * aIm;
                    im += bIm * aRe - bRe * aIm;
                    pA += aRe * aRe + aIm * aIm;
                    pB += bRe * bRe + bIm * bIm;
                }
                double denom = Math.Sqrt(pA * pB) + 1e-9;
                double rho = Math.Sqrt(re * re + im * im) / denom;
                double score = rho * lenBonus;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestRho = rho;
                    bestGiSamples = giLen;
                    bestGiLabel = label;
                    bestPos = pos;
                    bestPhase = Math.Atan2(im, re);
                }
            }
        }

        // Convert normalized CP correlation rho -> SNR estimate (noise rho for 64..512 samples is ~0.08..0.18)
        double snrEst = bestRho > 0.25 ? Math.Clamp(10.0 * Math.Log10(bestRho / Math.Max(0.01, 1.0 - bestRho)) + 4.0, 0.0, 32.0) : 0.0;
        SnrDb = Math.Round(snrEst, 1);
        OfdmSynced = bestRho >= 0.42;

        double deltaRadPerSample = bestPhase / IsdbtConstants.FftSize;
        FreqOffsetHz = OfdmSynced ? Math.Round(deltaRadPerSample * IsdbtConstants.SampleRate / (2.0 * Math.PI), 1) : 0.0;
        if (OfdmSynced) GuardInterval = bestGiLabel;

        // 2. Compute 2048-FFT on the aligned useful symbol (update live 64-bin spectrum)
        int symStart = Math.Min(bestPos + bestGiSamples, _writePos - IsdbtConstants.FftSize);
        if (symStart < 0) symStart = 0;
        ComputeFft(_bufI, _bufQ, symStart, OfdmSynced ? deltaRadPerSample : 0.0);
        UpdateSpectrumBins();

        if (!OfdmSynced) return;

        // 3. Extract DBPSK TMCC bit from Mode 3 TMCC carriers inside central 1-Seg (-216..+215)
        ExtractTmccBitFromCurrentFft();
    }

    private void ExtractTmccBitFromCurrentFft()
    {
        double vote = 0;
        for (int i = 0; i < 4; i++)
        {
            int carrier = -216 + IsdbtConstants.Mode3TmccOffsets[i];
            int bin = (carrier + IsdbtConstants.FftSize) & (IsdbtConstants.FftSize - 1);
            float cRe = _fftRe[bin], cIm = _fftIm[bin];
            if (_hasPrevTmcc)
            {
                // DBPSK: real(curr * conj(prev)) >= 0 -> bit 0, < 0 -> bit 1
                double dot = cRe * _prevTmccRe[i] + cIm * _prevTmccIm[i];
                vote += dot >= 0 ? -1.0 : 1.0;
            }
            _prevTmccRe[i] = cRe;
            _prevTmccIm[i] = cIm;
        }
        if (!_hasPrevTmcc) { _hasPrevTmcc = true; return; }

        byte bit = vote > 0 ? (byte)1 : (byte)0;
        PushTmccBit(bit);
    }

    internal void PushTmccBit(byte bit)
    {
        // Shift into 204-bit TMCC frame ring
        Array.Copy(_tmccRing, 1, _tmccRing, 0, 203);
        _tmccRing[203] = bit;
        _tmccBitsCollected++;
        if (_tmccBitsCollected < 204) return;

        // Check 16-bit sync word at bits 1..16 (bit 0 is DBPSK reference)
        ushort sync = 0;
        for (int i = 1; i <= 16; i++) sync = (ushort)((sync << 1) | _tmccRing[i]);
        if (sync != IsdbtConstants.TmccSyncWord0 && sync != IsdbtConstants.TmccSyncWord1) return;

        // ARIB STD-B31 TMCC bit layout (current configuration):
        // Bits 20..21: System ID (00 = ISDB-T)
        // Bit 26: EWS (Emergency Warning Broadcast flag)
        // Bit 27: Partial reception flag (1 = 1-Seg active in Layer A)
        // Layer A (1-Seg): Bits 28..30 = Modulation, Bits 31..33 = Code Rate
        int sysId = (_tmccRing[20] << 1) | _tmccRing[21];
        if (sysId != 0 && sysId != 1) return;

        EmergencyWarning = _tmccRing[26] != 0;
        int modCode = (_tmccRing[28] << 2) | (_tmccRing[29] << 1) | _tmccRing[30];
        int crCode = (_tmccRing[31] << 2) | (_tmccRing[32] << 1) | _tmccRing[33];

        Modulation = IsdbtConstants.DecodeModulation(modCode);
        CodeRate = IsdbtConstants.DecodeCodeRate(crCode);
        TmccLocked = true;
        TmccFramesDecoded++;
    }

    private void ComputeFft(float[] srcI, float[] srcQ, int offset, double freqCorrRadPerSample)
    {
        const int n = IsdbtConstants.FftSize;
        for (int i = 0; i < n; i++)
        {
            float re = srcI[offset + i], im = srcQ[offset + i];
            if (freqCorrRadPerSample != 0.0)
            {
                double ang = -freqCorrRadPerSample * i;
                float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang);
                float nRe = re * c - im * s;
                float nIm = re * s + im * c;
                re = nRe; im = nIm;
            }
            int br = BitRev[i];
            _fftRe[br] = re;
            _fftIm[br] = im;
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            int half = len >> 1, step = n / len;
            for (int i = 0; i < n; i += len)
            {
                for (int j = 0; j < half; j++)
                {
                    int lutIdx = j * step;
                    float wRe = CosLut[lutIdx], wIm = SinLut[lutIdx];
                    int u = i + j, v = u + half;
                    float tRe = _fftRe[v] * wRe - _fftIm[v] * wIm;
                    float tIm = _fftRe[v] * wIm + _fftIm[v] * wRe;
                    _fftRe[v] = _fftRe[u] - tRe;
                    _fftIm[v] = _fftIm[u] - tIm;
                    _fftRe[u] += tRe;
                    _fftIm[u] += tIm;
                }
            }
        }
    }

    private void UpdateSpectrumBins()
    {
        const int bins = 64;
        const int perBin = IsdbtConstants.FftSize / bins;
        for (int b = 0; b < bins; b++)
        {
            double p = 0;
            for (int k = 0; k < perBin; k++)
            {
                int raw = ((b * perBin + k) + IsdbtConstants.FftSize / 2) & (IsdbtConstants.FftSize - 1);
                p += _fftRe[raw] * _fftRe[raw] + _fftIm[raw] * _fftIm[raw];
            }
            double db = 10.0 * Math.Log10(Math.Max(1e-6, p / perBin));
            float norm = (float)Math.Clamp((db + 5.0) * 2.5, 4.0, 100.0);
            _spectrumBins[b] = _spectrumBins[b] * 0.6f + norm * 0.4f;
        }
    }

    private static float[] BuildCosLut()
    {
        float[] lut = new float[IsdbtConstants.FftSize / 2];
        for (int i = 0; i < lut.Length; i++) lut[i] = (float)Math.Cos(-2.0 * Math.PI * i / IsdbtConstants.FftSize);
        return lut;
    }

    private static float[] BuildSinLut()
    {
        float[] lut = new float[IsdbtConstants.FftSize / 2];
        for (int i = 0; i < lut.Length; i++) lut[i] = (float)Math.Sin(-2.0 * Math.PI * i / IsdbtConstants.FftSize);
        return lut;
    }

    private static int[] BuildBitRev()
    {
        int[] br = new int[IsdbtConstants.FftSize];
        for (int i = 0; i < IsdbtConstants.FftSize; i++)
        {
            int r = 0, x = i;
            for (int b = 0; b < 11; b++) { r = (r << 1) | (x & 1); x >>= 1; }
            br[i] = r;
        }
        return br;
    }

    /// <summary>
    /// Deterministic self-test for ISDB-T 1-Seg Mode 3 (ARIB STD-B31 / Argentina TDA):
    /// 1) Generates a real Mode 3 OFDM symbol with GI 1/8 (256 samples) and +125 Hz carrier offset -> verifies CP sync &amp; offset
    /// 2) Feeds a valid 204-bit TMCC frame (Sync 0x35EE, QPSK, Code Rate 2/3, 1-Seg active) -> verifies TMCC lock &amp; parameter decode.
    /// </summary>
    public static (bool Passed, string Summary) RunSelfTest()
    {
        var eng = new IsdbtOfdmEngine();
        eng.Reset(23); // Ch 23 (527.143 MHz, standard Argentina TDA channel)

        // 1. Synthesize 4 Mode 3 OFDM symbols with GI = 1/8 (256 samples) + 125 Hz carrier offset
        const int gi = 256;
        const int symLen = IsdbtConstants.FftSize + gi;
        byte[] iq = new byte[symLen * 4 * 2];
        var rng = new Random(42);
        double freqRad = 2.0 * Math.PI * 125.0 / IsdbtConstants.SampleRate;
        int sampleIdx = 0;

        for (int s = 0; s < 4; s++)
        {
            float[] uI = new float[IsdbtConstants.FftSize];
            float[] uQ = new float[IsdbtConstants.FftSize];
            for (int k = 0; k < IsdbtConstants.FftSize; k++)
            {
                uI[k] = (float)((rng.NextDouble() * 2.0 - 1.0) * 0.45);
                uQ[k] = (float)((rng.NextDouble() * 2.0 - 1.0) * 0.45);
            }
            for (int n = 0; n < symLen; n++)
            {
                int src = n < gi ? (IsdbtConstants.FftSize - gi + n) : (n - gi);
                double ang = freqRad * sampleIdx;
                float c = (float)Math.Cos(ang), sn = (float)Math.Sin(ang);
                float rI = uI[src] * c - uQ[src] * sn;
                float rQ = uI[src] * sn + uQ[src] * c;
                iq[sampleIdx * 2] = (byte)Math.Clamp((int)Math.Round(rI * 127f + 127.5f), 0, 255);
                iq[sampleIdx * 2 + 1] = (byte)Math.Clamp((int)Math.Round(rQ * 127f + 127.5f), 0, 255);
                sampleIdx++;
            }
        }
        eng.ProcessIqBytes(iq);

        // 2. Feed a valid 204-bit TMCC frame: Sync=0x35EE, SysId=00 (ISDB-T), 1-Seg=1, Mod=001 (QPSK), CR=001 (2/3)
        byte[] tmcc = new byte[204];
        for (int i = 0; i < 16; i++) tmcc[1 + i] = (byte)((IsdbtConstants.TmccSyncWord0 >> (15 - i)) & 1);
        tmcc[20] = 0; tmcc[21] = 0; // ISDB-T
        tmcc[26] = 0;               // EWS off
        tmcc[27] = 1;               // Partial reception (1-Seg)
        tmcc[28] = 0; tmcc[29] = 0; tmcc[30] = 1; // QPSK
        tmcc[31] = 0; tmcc[32] = 0; tmcc[33] = 1; // 2/3
        foreach (byte b in tmcc) eng.PushTmccBit(b);

        bool ok = eng.OfdmSynced && eng.GuardInterval == "1/8"
               && Math.Abs(eng.FreqOffsetHz - 125.0) < 15.0
               && eng.TmccLocked && eng.Modulation == "QPSK" && eng.CodeRate == "2/3";

        return (ok, $"OFDM={eng.OfdmSynced} GI={eng.GuardInterval} Offset={eng.FreqOffsetHz:+0.0;-0.0}Hz (target +125Hz) TMCC={eng.TmccLocked} ({eng.Modulation} {eng.CodeRate})");
    }
}
