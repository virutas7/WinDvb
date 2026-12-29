namespace WinDvb.Core.Radio;

/// <summary>
/// ETSI EN 300 401 Mode I DAB/DAB+ OFDM demodulator modeled on AlbrechtL/welle.io:
/// - 2.048 MS/s complex IQ ingestion
/// - NULL-symbol power-dip frame synchronization & real NULL-vs-signal SNR measurement
/// - Cyclic-prefix fine frequency offset estimation & correction
/// - In-place radix-2 2048-point FFT + DQPSK demodulation + Mode I frequency de-interleaving
/// - Feeds FIC symbols 2..4 into DabFicDecoder (4 FIC blocks per 96 ms frame)
/// - Produces 64-bin live spectrum for the UI.
/// </summary>
public sealed class DabOfdmEngine
{
    private readonly DabFicDecoder _fic = new();
    private readonly float[] _ringI = new float[DabConstants.FrameSamples * 2];
    private readonly float[] _ringQ = new float[DabConstants.FrameSamples * 2];
    private int _writeCount;
    private float _dcI, _dcQ;

    // FFT scratch buffers
    private readonly float[] _fftRe = new float[DabConstants.FftSize];
    private readonly float[] _fftIm = new float[DabConstants.FftSize];
    private readonly float[] _prevSymRe = new float[DabConstants.FftSize];
    private readonly float[] _prevSymIm = new float[DabConstants.FftSize];
    private readonly float[] _ficSoft = new float[3 * DabConstants.Carriers * 2]; // 3 symbols * 3072 = 9216 soft bits = 4 * 2304
    private readonly float[] _spectrumBins = new float[64];

    private static readonly float[] CosLut = BuildCosLut();
    private static readonly float[] SinLut = BuildSinLut();
    private static readonly int[] BitRev = BuildBitRev();

    public DabFicDecoder Fic => _fic;
    public bool TimeSynced { get; private set; }
    public double SnrDb { get; private set; }
    public double SignalDbfs { get; private set; } = -90;
    public double ClipPct { get; private set; }
    public double FineFreqOffsetHz { get; private set; }
    public float[] GetSpectrumBins() => (float[])_spectrumBins.Clone();

    public void Reset(string channelName, long freqHz)
    {
        _writeCount = 0;
        _dcI = _dcQ = 0;
        TimeSynced = false;
        SnrDb = 0;
        FineFreqOffsetHz = 0;
        Array.Clear(_spectrumBins);
        _fic.Reset(channelName, freqHz);
    }

    public void ProcessIqBytes(ReadOnlySpan<byte> iqBytes)
    {
        int pairs = iqBytes.Length / 2;
        if (pairs == 0) return;

        const float scale = 1f / 128f;
        double pwrSum = 0;
        int clip = 0;

        for (int n = 0; n < pairs; n++)
        {
            byte bi = iqBytes[n * 2];
            byte bq = iqBytes[n * 2 + 1];
            if (bi <= 1 || bi >= 254 || bq <= 1 || bq >= 254) clip++;

            float fi = (bi - 127.5f) * scale;
            float fq = (bq - 127.5f) * scale;
            _dcI += 0.0002f * (fi - _dcI);
            _dcQ += 0.0002f * (fq - _dcQ);
            fi -= _dcI;
            fq -= _dcQ;
            pwrSum += fi * fi + fq * fq;

            if (_writeCount < _ringI.Length)
            {
                _ringI[_writeCount] = fi;
                _ringQ[_writeCount] = fq;
                _writeCount++;
            }
        }

        SignalDbfs = Math.Round(20.0 * Math.Log10(Math.Max(1e-6, Math.Sqrt(pwrSum / pairs))), 1);
        ClipPct = Math.Round(100.0 * clip / pairs, 2);

        // Process once we have a full 96 ms DAB Mode I frame + margin
        if (_writeCount >= DabConstants.FrameSamples + DabConstants.SymbolSamples * 2)
        {
            int shift = ProcessOneFrame();
            int keep = _writeCount - shift;
            if (keep > 0 && shift > 0)
            {
                Array.Copy(_ringI, shift, _ringI, 0, keep);
                Array.Copy(_ringQ, shift, _ringQ, 0, keep);
                _writeCount = keep;
            }
            else if (shift >= _writeCount)
            {
                _writeCount = 0;
            }
        }
    }

    private int ProcessOneFrame()
    {
        // 1. Sliding window NULL symbol power-dip search (step 64 samples for speed)
        const int win = 2048;
        const int step = 64;
        double minPwr = double.MaxValue;
        double avgPwr = 0;
        int minPos = 0;
        int count = 0;

        for (int pos = 0; pos + win < DabConstants.FrameSamples; pos += step)
        {
            double p = 0;
            for (int k = 0; k < win; k += 8)
            {
                float re = _ringI[pos + k];
                float im = _ringQ[pos + k];
                p += re * re + im * im;
            }
            p /= (win / 8);
            avgPwr += p;
            count++;
            if (p < minPwr) { minPwr = p; minPos = pos; }
        }
        avgPwr /= Math.Max(1, count);

        // Compute NULL-to-signal ratio (real DAB Mode I ensemble shows >= 6.5 dB dip during NULL symbol; noise peaks ~3-5 dB)
        double dipDb = minPwr > 1e-12 ? 10.0 * Math.Log10(avgPwr / minPwr) : 0;
        SnrDb = Math.Round(Math.Clamp(dipDb, 0.0, 35.0), 1);
        TimeSynced = dipDb >= 6.5;

        // Always update 64-bin live spectrum from one 2048-point FFT
        int specStart = Math.Min(minPos + DabConstants.NullSamples + DabConstants.GuardSamples, _writeCount - DabConstants.FftSize);
        if (specStart < 0) specStart = 0;
        ComputeFft(_ringI, _ringQ, specStart, 0.0);
        UpdateSpectrumBins();

        if (!TimeSynced) return DabConstants.FrameSamples;

        // 2. Refine start of Symbol 1 (PRS) by finding the rising energy edge out of the NULL symbol
        int sym1Start = minPos + DabConstants.NullSamples;
        int searchLo = Math.Max(0, minPos + DabConstants.NullSamples - 768);
        int searchHi = Math.Min(_writeCount - DabConstants.SymbolSamples * 5 - 1, minPos + DabConstants.NullSamples + 256);
        if (searchHi > searchLo)
        {
            double edgeThresh = avgPwr * 0.25;
            for (int p = searchLo; p < searchHi; p += 4)
            {
                double wp = 0;
                for (int k = 0; k < 32; k++)
                {
                    float re = _ringI[p + k];
                    float im = _ringQ[p + k];
                    wp += re * re + im * im;
                }
                if (wp / 32.0 >= edgeThresh)
                {
                    sym1Start = p;
                    break;
                }
            }
        }
        // Fix frame-boundary deadlock: if NULL sits near the tail, shift to align NULL near offset 1024
        if (sym1Start + DabConstants.SymbolSamples * 5 > _writeCount)
            return Math.Max(1024, minPos - 1024);

        // 3. Fine frequency offset via Cyclic Prefix correlation across PRS + FIC symbols
        double cpRe = 0, cpIm = 0;
        for (int sym = 0; sym < 4; sym++)
        {
            int s0 = sym1Start + sym * DabConstants.SymbolSamples;
            for (int k = 0; k < DabConstants.GuardSamples; k++)
            {
                float aRe = _ringI[s0 + k];
                float aIm = _ringQ[s0 + k];
                float bRe = _ringI[s0 + k + DabConstants.FftSize];
                float bIm = _ringQ[s0 + k + DabConstants.FftSize];
                cpRe += bRe * aRe + bIm * aIm;
                cpIm += bIm * aRe - bRe * aIm;
            }
        }
        double deltaRadPerSample = Math.Atan2(cpIm, cpRe) / DabConstants.FftSize;
        FineFreqOffsetHz = Math.Round(deltaRadPerSample * DabConstants.SampleRate / (2.0 * Math.PI), 1);

        // 4. FFT Symbol 1 (PRS) as phase reference — continuous CFO phase across PRS + FIC symbols 1..3!
        int prsOff = sym1Start + DabConstants.GuardSamples;
        ComputeFft(_ringI, _ringQ, prsOff, deltaRadPerSample, DabConstants.GuardSamples);
        Array.Copy(_fftRe, _prevSymRe, DabConstants.FftSize);
        Array.Copy(_fftIm, _prevSymIm, DabConstants.FftSize);

        // 5. FFT Symbols 2, 3, 4 (FIC) -> DQPSK demod -> Frequency de-interleave -> 9216 soft bits
        int ficOff = 0;
        for (int sym = 1; sym <= 3; sym++)
        {
            int sStart = sym1Start + sym * DabConstants.SymbolSamples + DabConstants.GuardSamples;
            ComputeFft(_ringI, _ringQ, sStart, deltaRadPerSample, sStart - sym1Start);

            for (int n = 0; n < DabConstants.Carriers; n++)
            {
                int bin = DabConstants.FreqInterleaveBins[n];
                // DQPSK: curr * conj(prev)
                float cRe = _fftRe[bin], cIm = _fftIm[bin];
                float pRe = _prevSymRe[bin], pIm = _prevSymIm[bin];
                float dRe = cRe * pRe + cIm * pIm;
                float dIm = cIm * pRe - cRe * pIm;

                // ETSI EN 300 401 bit mapping: first 1536 bits = real part, next 1536 bits = imag part
                // Convention: negative phase component -> bit 1 (soft > 0)
                _ficSoft[ficOff + n] = -dRe;
                _ficSoft[ficOff + DabConstants.Carriers + n] = -dIm;
            }
            ficOff += DabConstants.Carriers * 2;
            Array.Copy(_fftRe, _prevSymRe, DabConstants.FftSize);
            Array.Copy(_fftIm, _prevSymIm, DabConstants.FftSize);
        }

        // 6. Decode all 4 FIC blocks (4 x 2304 = 9216 soft bits -> 12 FIBs)
        for (int blk = 0; blk < 4; blk++)
            _fic.ProcessFicBlock(_ficSoft.AsSpan(blk * 2304, 2304));

        return DabConstants.FrameSamples;
    }

    private void ComputeFft(float[] srcI, float[] srcQ, int offset, double freqCorrRadPerSample, int phaseStartSample = 0)
    {
        const int n = DabConstants.FftSize;
        for (int i = 0; i < n; i++)
        {
            float re = srcI[offset + i];
            float im = srcQ[offset + i];
            if (freqCorrRadPerSample != 0.0)
            {
                double ang = -freqCorrRadPerSample * (phaseStartSample + i);
                float c = (float)Math.Cos(ang);
                float s = (float)Math.Sin(ang);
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
            int half = len >> 1;
            int step = n / len;
            for (int i = 0; i < n; i += len)
            {
                for (int j = 0; j < half; j++)
                {
                    int lutIdx = j * step;
                    float wRe = CosLut[lutIdx];
                    float wIm = SinLut[lutIdx];
                    int u = i + j;
                    int v = u + half;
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
        // Map FFT bins [-1024..+1023] into 64 display bins (0..100 normalized dB)
        const int bins = 64;
        const int perBin = DabConstants.FftSize / bins;
        for (int b = 0; b < bins; b++)
        {
            double p = 0;
            for (int k = 0; k < perBin; k++)
            {
                int raw = ((b * perBin + k) + DabConstants.FftSize / 2) & (DabConstants.FftSize - 1);
                p += _fftRe[raw] * _fftRe[raw] + _fftIm[raw] * _fftIm[raw];
            }
            double db = 10.0 * Math.Log10(Math.Max(1e-6, p / perBin));
            float norm = (float)Math.Clamp((db + 5.0) * 2.5, 4.0, 100.0);
            _spectrumBins[b] = _spectrumBins[b] * 0.6f + norm * 0.4f;
        }
    }

    private static float[] BuildCosLut()
    {
        float[] lut = new float[DabConstants.FftSize / 2];
        for (int i = 0; i < lut.Length; i++)
            lut[i] = (float)Math.Cos(-2.0 * Math.PI * i / DabConstants.FftSize);
        return lut;
    }

    private static float[] BuildSinLut()
    {
        float[] lut = new float[DabConstants.FftSize / 2];
        for (int i = 0; i < lut.Length; i++)
            lut[i] = (float)Math.Sin(-2.0 * Math.PI * i / DabConstants.FftSize);
        return lut;
    }

    private static int[] BuildBitRev()
    {
        int[] br = new int[DabConstants.FftSize];
        int bits = 11; // log2(2048)
        for (int i = 0; i < DabConstants.FftSize; i++)
        {
            int r = 0, x = i;
            for (int b = 0; b < bits; b++) { r = (r << 1) | (x & 1); x >>= 1; }
            br[i] = r;
        }
        return br;
    }
}
