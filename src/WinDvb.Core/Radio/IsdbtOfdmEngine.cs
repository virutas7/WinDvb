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
/// - Streaming 131k-sample buffer (zero sample drops on 64 KB USB chunks)
/// - Exact 1-symbol stride tracking (2048 + GI samples) with 1-sample fine timing lock
/// - Continuous inter-symbol fractional CFO NCO derotation + integer CFO bin-shift search ([-16..+16])
/// - Soft-combined DBPSK TMCC decoding from Mode 3 TMCC carriers with sync-word validation
/// - End-to-end synthetic IQ->FFT->CFO->DBPSK->TMCC RunSelfTest().
/// </summary>
public sealed class IsdbtOfdmEngine
{
    private const int BufferCapacity = IsdbtConstants.FftSize * 64; // 131,072 samples (holds ~4x 64KB USB chunks)
    private const int IntCfoMaxBins = 16;
    private const int IntCfoSpan = IntCfoMaxBins * 2 + 1;

    private readonly float[] _bufI = new float[BufferCapacity];
    private readonly float[] _bufQ = new float[BufferCapacity];
    private int _readPos;
    private int _writePos;
    private float _dcI, _dcQ;

    // Timing & CFO tracking state
    private bool _timingLocked;
    private int _lockedGiSamples = 256;
    private string _lockedGiLabel = "1/8";
    private double _cfoRadPerSample;
    private double _cfoPhase;
    private int _unlockStreak;

    // Integer CFO (bin-shift) search state
    private bool _intCfoLocked;
    private int _intCfoBins;
    private int _intCfoSymbols;
    private readonly double[] _intCfoScores = new double[IntCfoSpan];
    private readonly float[] _prevBinRe = new float[IsdbtConstants.FftSize];
    private readonly float[] _prevBinIm = new float[IsdbtConstants.FftSize];
    private bool _hasPrevFft;

    private readonly float[] _fftRe = new float[IsdbtConstants.FftSize];
    private readonly float[] _fftIm = new float[IsdbtConstants.FftSize];
    private readonly float[] _prevTmccRe = new float[4];
    private readonly float[] _prevTmccIm = new float[4];
    private bool _hasPrevTmcc;
    private readonly byte[] _tmccRing = new byte[204];
    private int _tmccBitsCollected;
    private ushort _lastSyncWord;
    private int _consecutiveValidTmcc;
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
        _readPos = 0;
        _writePos = 0;
        _dcI = _dcQ = 0;
        _timingLocked = false;
        _lockedGiSamples = 256;
        _lockedGiLabel = "1/8";
        _cfoRadPerSample = 0;
        _cfoPhase = 0;
        _unlockStreak = 0;
        _intCfoLocked = false;
        _intCfoBins = 0;
        _intCfoSymbols = 0;
        Array.Clear(_intCfoScores);
        _hasPrevFft = false;
        _hasPrevTmcc = false;
        _tmccBitsCollected = 0;
        _lastSyncWord = 0;
        _consecutiveValidTmcc = 0;
        Array.Clear(_tmccRing);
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

        int n = 0;
        while (n < pairs)
        {
            // Process in chunks that always fit in our 131k buffer with zero sample drops
            CompactBuffer();
            int free = BufferCapacity - _writePos;
            int take = Math.Min(pairs - n, free);
            for (int i = 0; i < take; i++)
            {
                int idx = (n + i) * 2;
                byte bi = iqBytes[idx];
                byte bq = iqBytes[idx + 1];
                if (bi <= 1 || bi >= 254 || bq <= 1 || bq >= 254) clip++;

                float fi = (bi - 127.5f) * scale;
                float fq = (bq - 127.5f) * scale;
                _dcI += 0.0003f * (fi - _dcI);
                _dcQ += 0.0003f * (fq - _dcQ);
                fi -= _dcI;
                fq -= _dcQ;
                pwr += fi * fi + fq * fq;

                _bufI[_writePos] = fi;
                _bufQ[_writePos] = fq;
                _writePos++;
            }
            n += take;

            ProcessBufferedSymbols();
        }

        SignalDbfs = Math.Round(20.0 * Math.Log10(Math.Max(1e-6, Math.Sqrt(pwr / pairs))), 1);
        ClipPct = Math.Round(100.0 * clip / pairs, 2);
    }

    private void CompactBuffer()
    {
        if (_readPos == 0) return;
        int remaining = _writePos - _readPos;
        if (remaining > 0)
        {
            Array.Copy(_bufI, _readPos, _bufI, 0, remaining);
            Array.Copy(_bufQ, _readPos, _bufQ, 0, remaining);
        }
        _readPos = 0;
        _writePos = Math.Max(0, remaining);
    }

    private void ProcessBufferedSymbols()
    {
        const int minAcqSamples = IsdbtConstants.FftSize * 4;
        while (true)
        {
            if (!_timingLocked)
            {
                if (_writePos - _readPos < minAcqSamples) return;
                if (!TryAcquireTimingAndGi())
                {
                    // Advance by 1 symbol length to re-search without stalling
                    _readPos += IsdbtConstants.FftSize;
                    CompactBuffer();
                    return;
                }
            }

            int stride = IsdbtConstants.FftSize + _lockedGiSamples;
            if (_writePos - _readPos < stride) return;

            // Measure CP correlation & fractional CFO at locked symbol boundary (+ ±1 sample drift check)
            double rhoCenter = MeasureCp(_readPos, _lockedGiSamples, out double phaseCenter);
            if (rhoCenter < 0.28)
            {
                _unlockStreak++;
                if (_unlockStreak >= 3)
                {
                    _timingLocked = false;
                    _intCfoLocked = false;
                    _hasPrevFft = false;
                    _hasPrevTmcc = false;
                    OfdmSynced = false;
                    TmccLocked = false;
                    _lastSyncWord = 0;
                    _consecutiveValidTmcc = 0;
                    _unlockStreak = 0;
                    _readPos += IsdbtConstants.FftSize / 2;
                    continue;
                }
            }
            else
            {
                _unlockStreak = 0;
                int shift = 0;
                if (_readPos > 0)
                {
                    double rhoL = MeasureCp(_readPos - 1, _lockedGiSamples, out double phaseL);
                    if (rhoL > rhoCenter + 0.04) { rhoCenter = rhoL; phaseCenter = phaseL; shift = -1; }
                }
                if (_readPos + stride + 1 <= _writePos)
                {
                    double rhoR = MeasureCp(_readPos + 1, _lockedGiSamples, out double phaseR);
                    if (rhoR > rhoCenter + 0.04) { rhoCenter = rhoR; phaseCenter = phaseR; shift = 1; }
                }
                if (shift != 0)
                {
                    _readPos += shift;
                    // Phase ramp shifts when timing jumps by 1 sample; reset differential ref for 1 symbol
                    _hasPrevTmcc = false;
                    _hasPrevFft = false;
                }

                double instRad = phaseCenter / IsdbtConstants.FftSize;
                _cfoRadPerSample = _cfoRadPerSample * 0.78 + instRad * 0.22;
                double snrEst = rhoCenter > 0.25
                    ? Math.Clamp(10.0 * Math.Log10(rhoCenter / Math.Max(0.01, 1.0 - rhoCenter)) + 4.0, 0.0, 32.0)
                    : 0.0;
                SnrDb = Math.Round(snrEst, 1);
                OfdmSynced = true;
                GuardInterval = _lockedGiLabel;
                UpdateFreqOffsetReadout();
            }

            // Advance continuous CFO NCO through the guard interval so inter-symbol phase stays locked!
            _cfoPhase += _cfoRadPerSample * _lockedGiSamples;
            int symStart = _readPos + _lockedGiSamples;
            ComputeFftContinuousCfo(_bufI, _bufQ, symStart);
            UpdateSpectrumBins();

            if (OfdmSynced)
            {
                if (!_intCfoLocked)
                    AccumulateIntegerCfo();
                if (_intCfoLocked)
                    ExtractTmccBitFromCurrentFft();
            }

            _readPos += stride;
        }
    }

    private bool TryAcquireTimingAndGi()
    {
        double bestScore = 0;
        double bestRho = 0;
        int bestGiSamples = 256;
        string bestGiLabel = "1/8";
        int bestPos = _readPos;
        double bestPhase = 0;

        for (int gIdx = IsdbtConstants.GuardIntervals.Length - 1; gIdx >= 0; gIdx--)
        {
            var (label, giLen) = IsdbtConstants.GuardIntervals[gIdx];
            double lenBonus = 1.0 + 0.06 * gIdx;
            int maxStart = Math.Min(_writePos - IsdbtConstants.FftSize - giLen - 1, _readPos + IsdbtConstants.FftSize + giLen);
            for (int pos = _readPos; pos < maxStart; pos += 16)
            {
                double rho = MeasureCp(pos, giLen, out double ph);
                double score = rho * lenBonus;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestRho = rho;
                    bestGiSamples = giLen;
                    bestGiLabel = label;
                    bestPos = pos;
                    bestPhase = ph;
                }
            }
        }

        double snrEst = bestRho > 0.25 ? Math.Clamp(10.0 * Math.Log10(bestRho / Math.Max(0.01, 1.0 - bestRho)) + 4.0, 0.0, 32.0) : 0.0;
        SnrDb = Math.Round(snrEst, 1);

        // Always keep spectrum alive even when unlocked
        int specStart = Math.Clamp(bestPos + bestGiSamples, _readPos, Math.Max(_readPos, _writePos - IsdbtConstants.FftSize));
        _cfoRadPerSample = 0;
        _cfoPhase = 0;
        ComputeFftContinuousCfo(_bufI, _bufQ, specStart);
        UpdateSpectrumBins();

        if (bestRho < 0.42)
        {
            OfdmSynced = false;
            FreqOffsetHz = 0;
            return false;
        }

        // 1-sample fine timing search around coarse peak so FFT window sits cleanly inside the CP
        int fineLo = Math.Max(_readPos, bestPos - 16);
        int fineHi = Math.Min(_writePos - IsdbtConstants.FftSize - bestGiSamples - 1, bestPos + 16);
        int finePos = bestPos;
        double fineRho = bestRho;
        double finePhase = bestPhase;
        for (int pos = fineLo; pos <= fineHi; pos++)
        {
            double rho = MeasureCp(pos, bestGiSamples, out double ph);
            if (rho > fineRho)
            {
                fineRho = rho;
                finePos = pos;
                finePhase = ph;
            }
        }

        _timingLocked = true;
        _lockedGiSamples = bestGiSamples;
        _lockedGiLabel = bestGiLabel;
        _readPos = finePos;
        _cfoRadPerSample = finePhase / IsdbtConstants.FftSize;
        _cfoPhase = 0;
        _unlockStreak = 0;
        _intCfoLocked = false;
        _intCfoBins = 0;
        _intCfoSymbols = 0;
        Array.Clear(_intCfoScores);
        _hasPrevFft = false;
        _hasPrevTmcc = false;
        OfdmSynced = true;
        GuardInterval = bestGiLabel;
        UpdateFreqOffsetReadout();
        return true;
    }

    private double MeasureCp(int pos, int giLen, out double phase)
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
        phase = Math.Atan2(im, re);
        return Math.Sqrt(re * re + im * im) / (Math.Sqrt(pA * pB) + 1e-9);
    }

    private void UpdateFreqOffsetReadout()
    {
        double fracHz = _cfoRadPerSample * IsdbtConstants.SampleRate / (2.0 * Math.PI);
        double intHz = _intCfoBins * ((double)IsdbtConstants.SampleRate / IsdbtConstants.FftSize);
        FreqOffsetHz = Math.Round(fracHz + intHz, 1);
    }

    private void AccumulateIntegerCfo()
    {
        if (_hasPrevFft)
        {
            for (int dIdx = 0; dIdx < IntCfoSpan; dIdx++)
            {
                int dk = dIdx - IntCfoMaxBins;
                double sumRe = 0, sumIm = 0;
                for (int i = 0; i < 4; i++)
                {
                    int carrier = -216 + IsdbtConstants.Mode3TmccOffsets[i] + dk;
                    int bin = (carrier + IsdbtConstants.FftSize) & (IsdbtConstants.FftSize - 1);
                    float cRe = _fftRe[bin], cIm = _fftIm[bin];
                    float pRe = _prevBinRe[bin], pIm = _prevBinIm[bin];
                    sumRe += cRe * pRe + cIm * pIm;
                    sumIm += cIm * pRe - cRe * pIm;
                }
                _intCfoScores[dIdx] += Math.Sqrt(sumRe * sumRe + sumIm * sumIm);
            }
            _intCfoSymbols++;

            if (_intCfoSymbols >= 10)
            {
                double best = 0;
                int bestIdx = IntCfoMaxBins;
                double[] sorted = (double[])_intCfoScores.Clone();
                Array.Sort(sorted);
                double median = sorted[sorted.Length / 2] + 1e-9;
                for (int dIdx = 0; dIdx < IntCfoSpan; dIdx++)
                {
                    if (_intCfoScores[dIdx] > best)
                    {
                        best = _intCfoScores[dIdx];
                        bestIdx = dIdx;
                    }
                }
                if (best >= median * 1.9)
                {
                    _intCfoBins = bestIdx - IntCfoMaxBins;
                    _intCfoLocked = true;
                    UpdateFreqOffsetReadout();
                    // Seed _prevTmcc from current symbol immediately so next symbol decodes bit #1
                    for (int i = 0; i < 4; i++)
                    {
                        int carrier = -216 + IsdbtConstants.Mode3TmccOffsets[i] + _intCfoBins;
                        int bin = (carrier + IsdbtConstants.FftSize) & (IsdbtConstants.FftSize - 1);
                        _prevTmccRe[i] = _fftRe[bin];
                        _prevTmccIm[i] = _fftIm[bin];
                    }
                    _hasPrevTmcc = true;
                }
                else
                {
                    _intCfoSymbols = 0;
                    Array.Clear(_intCfoScores);
                }
            }
        }

        Array.Copy(_fftRe, _prevBinRe, IsdbtConstants.FftSize);
        Array.Copy(_fftIm, _prevBinIm, IsdbtConstants.FftSize);
        _hasPrevFft = true;
    }

    private void ExtractTmccBitFromCurrentFft()
    {
        // Compensate the constant cyclic-prefix phase rotation caused by integer CFO bin shift:
        // over (N + GI) samples, f_int = intBins * (SR / N) rotates by +2*pi * intBins * GI / N.
        double giPhase = 2.0 * Math.PI * _intCfoBins * _lockedGiSamples / IsdbtConstants.FftSize;
        double cosPhi = Math.Cos(giPhase);
        double sinPhi = Math.Sin(giPhase);

        double dotSum = 0;
        for (int i = 0; i < 4; i++)
        {
            int carrier = -216 + IsdbtConstants.Mode3TmccOffsets[i] + _intCfoBins;
            int bin = (carrier + IsdbtConstants.FftSize) & (IsdbtConstants.FftSize - 1);
            float cRe = _fftRe[bin], cIm = _fftIm[bin];
            if (_hasPrevTmcc)
            {
                // Soft-combined DBPSK across all 4 identical TMCC carriers:
                // Re(curr * conj(prev) * exp(-j * giPhase)) >= 0 -> 0, < 0 -> 1
                double rawRe = cRe * _prevTmccRe[i] + cIm * _prevTmccIm[i];
                double rawIm = cIm * _prevTmccRe[i] - cRe * _prevTmccIm[i];
                dotSum += rawRe * cosPhi + rawIm * sinPhi;
            }
            _prevTmccRe[i] = cRe;
            _prevTmccIm[i] = cIm;
        }
        if (!_hasPrevTmcc) { _hasPrevTmcc = true; return; }

        byte bit = dotSum < 0 ? (byte)1 : (byte)0;
        PushTmccBit(bit);
    }

    internal void PushTmccBit(byte bit)
    {
        Array.Copy(_tmccRing, 1, _tmccRing, 0, 203);
        _tmccRing[203] = bit;
        _tmccBitsCollected++;
        if (_tmccBitsCollected < 204) return;

        // Check 16-bit sync word at bits 1..16 (bit 0 is DBPSK reference)
        ushort sync = 0;
        for (int i = 1; i <= 16; i++) sync = (ushort)((sync << 1) | _tmccRing[i]);
        if (sync != IsdbtConstants.TmccSyncWord0 && sync != IsdbtConstants.TmccSyncWord1) return;

        // ARIB STD-B31 TMCC bit layout (current configuration):
        int sysId = (_tmccRing[20] << 1) | _tmccRing[21];
        if (sysId != 0 && sysId != 1) return;

        int modCode = (_tmccRing[28] << 2) | (_tmccRing[29] << 1) | _tmccRing[30];
        int crCode = (_tmccRing[31] << 2) | (_tmccRing[32] << 1) | _tmccRing[33];
        string modStr = IsdbtConstants.DecodeModulation(modCode);
        string crStr = IsdbtConstants.DecodeCodeRate(crCode);
        if (modStr is "—" or "Unused" or "Reserved" || crStr is "—" or "Unused" or "Reserved") return;

        // Require alternating w0/w1 or consecutive valid decodes before declaring TMCC lock
        if (_lastSyncWord == 0 || sync != _lastSyncWord)
            _consecutiveValidTmcc++;
        _lastSyncWord = sync;
        if (_consecutiveValidTmcc < 2) return;

        EmergencyWarning = _tmccRing[26] != 0;
        Modulation = modStr;
        CodeRate = crStr;
        TmccLocked = true;
        TmccFramesDecoded++;
    }

    private void ComputeFftContinuousCfo(float[] srcI, float[] srcQ, int offset)
    {
        const int n = IsdbtConstants.FftSize;
        for (int i = 0; i < n; i++)
        {
            float re = srcI[offset + i], im = srcQ[offset + i];
            if (_cfoRadPerSample != 0.0)
            {
                double ang = -_cfoPhase;
                float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang);
                float nRe = re * c - im * s;
                float nIm = re * s + im * c;
                re = nRe; im = nIm;
                _cfoPhase += _cfoRadPerSample;
                if (_cfoPhase > Math.PI) _cfoPhase -= 2.0 * Math.PI;
                else if (_cfoPhase < -Math.PI) _cfoPhase += 2.0 * Math.PI;
            }
            int br = BitRev[i];
            _fftRe[br] = re;
            _fftIm[br] = im;
        }
        RunFftInPlace(_fftRe, _fftIm);
    }

    private static void RunFftInPlace(float[] re, float[] im)
    {
        const int n = IsdbtConstants.FftSize;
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
                    float tRe = re[v] * wRe - im[v] * wIm;
                    float tIm = re[v] * wIm + im[v] * wRe;
                    re[v] = re[u] - tRe;
                    im[v] = im[u] - tIm;
                    re[u] += tRe;
                    im[u] += tIm;
                }
            }
        }
    }

    private static void RunIfftInPlace(float[] re, float[] im)
    {
        const int n = IsdbtConstants.FftSize;
        for (int i = 0; i < n; i++) im[i] = -im[i];
        RunFftInPlace(re, im);
        float inv = 1f / n;
        for (int i = 0; i < n; i++) { re[i] *= inv; im[i] = -im[i] * inv; }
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
    /// FULL end-to-end ISDB-T 1-Seg Mode 3 self-test (no PushTmccBit shortcut!):
    /// Synthesizes 230 real OFDM symbols containing active data carriers + 4 DBPSK-modulated TMCC carriers
    /// with a realistic combined integer+fractional CFO (+2300 Hz = +2 bins + 315.9 Hz), feeds them in
    /// realistic 64 KB (32,768 IQ pair) USB chunks, and verifies full IQ->FFT->CFO->DBPSK->TMCC lock!
    /// </summary>
    public static (bool Passed, string Summary) RunSelfTest()
    {
        var eng = new IsdbtOfdmEngine();
        eng.Reset(28); // Ch 28 (557.143 MHz)

        const int gi = 256; // 1/8
        const int n = IsdbtConstants.FftSize;
        const int symLen = n + gi;
        const int totalSyms = 640; // Allows CFO lock (~11 syms) + 2 FULL alternating 204-bit TMCC frames (w0/w1 per ARIB STD-B31)
        const double targetCfoHz = 2300.0; // +2 integer bins (+1984.1 Hz) + +315.9 Hz fractional CFO!
        double freqRad = 2.0 * Math.PI * targetCfoHz / IsdbtConstants.SampleRate;

        // Build real 204-bit TMCC frame: Sync=0x35EE, SysId=00, 1-Seg=1, Mod=001 (QPSK), CR=001 (2/3)
        byte[] tmcc = new byte[204];
        for (int i = 0; i < 16; i++) tmcc[1 + i] = (byte)((IsdbtConstants.TmccSyncWord0 >> (15 - i)) & 1);
        tmcc[20] = 0; tmcc[21] = 0;
        tmcc[26] = 0;
        tmcc[27] = 1;
        tmcc[28] = 0; tmcc[29] = 0; tmcc[30] = 1; // QPSK
        tmcc[31] = 0; tmcc[32] = 0; tmcc[33] = 1; // 2/3

        int[] tmccBins = new int[4];
        var tmccSet = new HashSet<int>();
        for (int i = 0; i < 4; i++)
        {
            int bin = ((-216 + IsdbtConstants.Mode3TmccOffsets[i]) + n) & (n - 1);
            tmccBins[i] = bin;
            tmccSet.Add(bin);
        }

        byte[] iq = new byte[symLen * totalSyms * 2];
        var rng = new Random(42);
        float[] specRe = new float[n], specIm = new float[n];
        float[] brRe = new float[n], brIm = new float[n];
        float tmccPhaseSign = 1f;
        int sampleIdx = 0;

        for (int s = 0; s < totalSyms; s++)
        {
            // DBPSK differential modulation on all 4 TMCC carriers (alternate w0/w1 per ARIB STD-B31 frame)
            int posInFrame = s % 204;
            ushort frameSync = ((s / 204) & 1) == 0 ? IsdbtConstants.TmccSyncWord0 : IsdbtConstants.TmccSyncWord1;
            byte bit = (posInFrame >= 1 && posInFrame <= 16)
                ? (byte)((frameSync >> (16 - posInFrame)) & 1)
                : tmcc[posInFrame];
            if (bit == 1) tmccPhaseSign = -tmccPhaseSign;

            Array.Clear(specRe);
            Array.Clear(specIm);
            for (int c = -216; c <= 215; c++)
            {
                int bin = (c + n) & (n - 1);
                if (tmccSet.Contains(bin))
                {
                    specRe[bin] = 14f * tmccPhaseSign; // boosted TMCC carrier amplitude
                    specIm[bin] = 0f;
                }
                else
                {
                    // Random QPSK data carriers
                    specRe[bin] = rng.Next(2) == 0 ? 7f : -7f;
                    specIm[bin] = rng.Next(2) == 0 ? 7f : -7f;
                }
            }

            // IFFT into time domain
            for (int i = 0; i < n; i++)
            {
                int br = BitRev[i];
                brRe[br] = specRe[i];
                brIm[br] = specIm[i];
            }
            RunIfftInPlace(brRe, brIm);

            for (int k = 0; k < symLen; k++)
            {
                int src = k < gi ? (n - gi + k) : (k - gi);
                double ang = freqRad * sampleIdx;
                float co = (float)Math.Cos(ang), si = (float)Math.Sin(ang);
                float rI = brRe[src] * co - brIm[src] * si;
                float rQ = brRe[src] * si + brIm[src] * co;
                iq[sampleIdx * 2] = (byte)Math.Clamp((int)Math.Round(rI * 127f + 127.5f), 0, 255);
                iq[sampleIdx * 2 + 1] = (byte)Math.Clamp((int)Math.Round(rQ * 127f + 127.5f), 0, 255);
                sampleIdx++;
            }
        }

        // Feed in realistic 64 KB chunks (same as RadioEngine USB reader!)
        const int chunkBytes = 64 * 1024;
        for (int off = 0; off < iq.Length; off += chunkBytes)
        {
            int len = Math.Min(chunkBytes, iq.Length - off);
            eng.ProcessIqBytes(iq.AsSpan(off, len));
        }

        bool ok = eng.OfdmSynced && eng.GuardInterval == "1/8"
               && Math.Abs(eng.FreqOffsetHz - targetCfoHz) < 35.0
               && eng.TmccLocked && eng.Modulation == "QPSK" && eng.CodeRate == "2/3";

        return (ok, $"OFDM={eng.OfdmSynced} GI={eng.GuardInterval} Offset={eng.FreqOffsetHz:+0.0;-0.0}Hz (target +2300Hz, intBins={eng._intCfoBins}) TMCC={eng.TmccLocked} ({eng.Modulation} {eng.CodeRate})");
    }
}
