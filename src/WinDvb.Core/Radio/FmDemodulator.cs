namespace WinDvb.Core.Radio;

/// <summary>
/// Real-time Wideband FM (WBFM) Stereo + RDS DSP pipeline.
/// Input: RTL2832U uint8 IQ at 960,000 Hz (exact 30:1 division of 28.8 MHz XTAL -> 0 Hz drift).
/// Stage 1: 31-tap Blackman channel FIR (95 kHz cutoff) + decimate /5 -> 192 kHz complex baseband.
/// Stage 2: Quadrature discriminator -> 192 kHz MPX baseband.
/// Stage 3: 19 kHz Pilot PLL + 38 kHz L-R stereo decoder + 15 kHz audio FIR + decimate /4 -> 48 kHz Stereo PCM.
/// Stage 4: 50us (EU) / 75us (US) de-emphasis + integrated 57 kHz RDS decoder.
/// </summary>
public sealed class FmDemodulator
{
    public const int IqSampleRate = 960_000;
    public const int MpxSampleRate = 192_000;
    public const int AudioSampleRate = 48_000;
    private const int IqDecim = 5;
    private const int AudioDecim = 4;

    private readonly RdsDecoder _rds = new();

    // IQ 31-tap LPF (cutoff 95 kHz @ 960 kHz)
    private const int IqFirLen = 31;
    private readonly float[] _iqFirTaps;
    private readonly float[] _iqHistI = new float[IqFirLen];
    private readonly float[] _iqHistQ = new float[IqFirLen];
    private int _iqHistPos;
    private int _iqDecimIdx;
    private float _dcI, _dcQ;

    // Discriminator state
    private float _prevI = 1f, _prevQ;

    // 19 kHz Stereo Pilot PLL
    private double _pilotPhase;
    private double _pilotFreq = 2.0 * Math.PI * 19_000.0 / MpxSampleRate;
    private const double PilotFreqNominal = 2.0 * Math.PI * 19_000.0 / MpxSampleRate;
    private double _pilotI, _pilotQ;
    private double _pilotMagAvg;
    private double _mpxRmsAvg = 0.05;

    // 15 kHz Audio LPF (23-tap @ 192 kHz) for L+R and L-R
    private const int AudFirLen = 23;
    private readonly float[] _audFirTaps;
    private readonly float[] _sumHist = new float[AudFirLen];
    private readonly float[] _diffHist = new float[AudFirLen];
    private int _audHistPos;
    private int _audDecimIdx;

    // De-emphasis IIR (48 kHz)
    private float _deEmpL, _deEmpR;
    private float _deEmpAlpha;
    private int _deEmphasisUs = 50;

    // Live metering
    public bool ForceMono { get; set; }
    public bool StereoPilotLocked { get; private set; }
    public double PilotLevel { get; private set; }
    public double SignalDbfs { get; private set; } = -90;
    public double SnrDb { get; private set; }
    public double ClipPct { get; private set; }
    public double AudioLevelL { get; private set; }
    public double AudioLevelR { get; private set; }
    public double AudioRmsDbfs { get; private set; } = -90;

    public RdsDecoder Rds => _rds;

    public int DeEmphasisUs
    {
        get => _deEmphasisUs;
        set
        {
            _deEmphasisUs = value == 75 ? 75 : 50;
            double tau = _deEmphasisUs * 1e-6;
            _deEmpAlpha = (float)(1.0 - Math.Exp(-1.0 / (AudioSampleRate * tau)));
        }
    }

    // 2nd-order IIR biquad bandpass filter at 19 kHz (Q=16 @ 192 kHz) to isolate the stereo pilot tone
    private readonly double _bpB0, _bpB2, _bpA1, _bpA2;
    private double _bpX1, _bpX2, _bpY1, _bpY2;

    public FmDemodulator()
    {
        // 95 kHz channel LPF rejects strong adjacent FM stations cleanly while passing full MPX + 57 kHz RDS
        _iqFirTaps = DesignLowPassBlackman(IqFirLen, 95_000.0 / IqSampleRate);
        _audFirTaps = DesignLowPassBlackman(AudFirLen, 15_000.0 / MpxSampleRate);
        DeEmphasisUs = 50;

        double w0 = 2.0 * Math.PI * 19_000.0 / MpxSampleRate;
        double alpha = Math.Sin(w0) / (2.0 * 16.0);
        double a0 = 1.0 + alpha;
        _bpB0 = alpha / a0;
        _bpB2 = -alpha / a0;
        _bpA1 = (-2.0 * Math.Cos(w0)) / a0;
        _bpA2 = (1.0 - alpha) / a0;
    }

    public void Reset()
    {
        Array.Clear(_iqHistI);
        Array.Clear(_iqHistQ);
        _iqHistPos = 0;
        _iqDecimIdx = 0;
        _dcI = _dcQ = 0;
        _prevI = 1f;
        _prevQ = 0f;
        _pilotPhase = 0;
        _pilotFreq = PilotFreqNominal;
        _pilotI = _pilotQ = 0;
        _pilotMagAvg = 0;
        _mpxRmsAvg = 0.05;
        _bpX1 = _bpX2 = _bpY1 = _bpY2 = 0;
        Array.Clear(_sumHist);
        Array.Clear(_diffHist);
        _audHistPos = 0;
        _audDecimIdx = 0;
        _deEmpL = _deEmpR = 0;
        StereoPilotLocked = false;
        PilotLevel = 0;
        SnrDb = 0;
        SignalDbfs = -90;
        ClipPct = 0;
        AudioLevelL = 0;
        AudioLevelR = 0;
        AudioRmsDbfs = -90;
        _rds.Reset();
    }

    /// <summary>
    /// Process raw RTL2832U uint8 interleaved I/Q bytes and produce interleaved 48 kHz stereo float PCM.
    /// Returns the number of float samples written to audioOut (2 floats per stereo frame).
    /// </summary>
    public int ProcessIqBytes(ReadOnlySpan<byte> iqBytes, Span<float> audioOut)
    {
        int iqPairs = iqBytes.Length / 2;
        if (iqPairs == 0) return 0;

        double iqPowerSum = 0;
        double inBandPowerSum = 0;
        int inBandCount = 0;
        int clipCount = 0;
        double audPeakL = 0, audPeakR = 0;
        double audPowSum = 0;
        int audFrames = 0;
        int outIdx = 0;

        const float scale = 1f / 128f;
        const float discScale = (float)(MpxSampleRate / (2.0 * Math.PI * 75_000.0));

        for (int n = 0; n < iqPairs; n++)
        {
            byte bi = iqBytes[n * 2];
            byte bq = iqBytes[n * 2 + 1];
            if (bi <= 1 || bi >= 254 || bq <= 1 || bq >= 254) clipCount++;

            float fi = (bi - 127.5f) * scale;
            float fq = (bq - 127.5f) * scale;

            // Fast leaky DC blocker
            _dcI += 0.0005f * (fi - _dcI);
            _dcQ += 0.0005f * (fq - _dcQ);
            fi -= _dcI;
            fq -= _dcQ;
            iqPowerSum += fi * fi + fq * fq;

            _iqHistI[_iqHistPos] = fi;
            _iqHistQ[_iqHistPos] = fq;
            _iqHistPos++;
            if (_iqHistPos >= IqFirLen) _iqHistPos = 0;

            _iqDecimIdx++;
            if (_iqDecimIdx < IqDecim) continue;
            _iqDecimIdx = 0;

            // 31-tap Blackman channel FIR
            float ci = 0f, cq = 0f;
            int p = _iqHistPos;
            for (int k = 0; k < IqFirLen; k++)
            {
                if (--p < 0) p = IqFirLen - 1;
                float tap = _iqFirTaps[k];
                ci += _iqHistI[p] * tap;
                cq += _iqHistQ[p] * tap;
            }

            inBandPowerSum += ci * ci + cq * cq;
            inBandCount++;

            // Polar quadrature FM discriminator -> MPX baseband @ 192 kHz
            float cross = cq * _prevI - ci * _prevQ;
            float dot = ci * _prevI + cq * _prevQ;
            _prevI = ci;
            _prevQ = cq;
            float mpx = MathF.Atan2(cross, dot) * discScale;

            // 19 kHz Pilot PLL (bandpass-filtered pilot + corrected phase-detector polarity)
            double pilotBp = _bpB0 * mpx + _bpB2 * _bpX2 - _bpA1 * _bpY1 - _bpA2 * _bpY2;
            _bpX2 = _bpX1; _bpX1 = mpx;
            _bpY2 = _bpY1; _bpY1 = pilotBp;

            double cos19 = Math.Cos(_pilotPhase);
            double sin19 = Math.Sin(_pilotPhase);
            // Pilot is sine-referenced: sin(θ_in) * cos(θ_nco) has DC +(A/2)*sin(θ_in - θ_nco)
            double pErr = pilotBp * cos19;
            _pilotI += 0.0015 * (pilotBp * sin19 - _pilotI);
            _pilotQ += 0.0015 * (pilotBp * cos19 - _pilotQ);

            _pilotFreq = Math.Clamp(_pilotFreq + 1.2e-6 * pErr, PilotFreqNominal - 0.0015, PilotFreqNominal + 0.0015);
            _pilotPhase += _pilotFreq + 0.0045 * pErr;
            if (_pilotPhase >= 2.0 * Math.PI) _pilotPhase -= 2.0 * Math.PI;
            else if (_pilotPhase < 0) _pilotPhase += 2.0 * Math.PI;

            double pilotMag = Math.Sqrt(_pilotI * _pilotI + _pilotQ * _pilotQ);
            _pilotMagAvg += 0.0005 * (pilotMag - _pilotMagAvg);
            _mpxRmsAvg += 0.0005 * (Math.Abs(mpx) - _mpxRmsAvg);
            bool pilotLocked = _pilotMagAvg > 0.018;

            // Feed 57 kHz RDS decoder with pilot-coherent phase
            _rds.ProcessMpxSample(mpx, _pilotPhase, pilotLocked);

            // Stereo L-R demodulation at 38 kHz (2 * sin(2*pilotPhase))
            double sin38 = 2.0 * sin19 * cos19;
            float diff = (pilotLocked && !ForceMono) ? (float)(mpx * 2.0 * sin38) : 0f;

            _sumHist[_audHistPos] = mpx;
            _diffHist[_audHistPos] = diff;
            _audHistPos++;
            if (_audHistPos >= AudFirLen) _audHistPos = 0;

            _audDecimIdx++;
            if (_audDecimIdx < AudioDecim) continue;
            _audDecimIdx = 0;

            // 15 kHz audio FIR -> 48 kHz
            float sumOut = 0f, diffOut = 0f;
            int ap = _audHistPos;
            for (int k = 0; k < AudFirLen; k++)
            {
                if (--ap < 0) ap = AudFirLen - 1;
                float tap = _audFirTaps[k];
                sumOut += _sumHist[ap] * tap;
                diffOut += _diffHist[ap] * tap;
            }

            // Smooth stereo blend based on pilot strength
            float blend = (pilotLocked && !ForceMono) ? (float)Math.Clamp((_pilotMagAvg - 0.018) * 35.0, 0.0, 1.0) : 0f;
            float l = sumOut + diffOut * blend;
            float r = sumOut - diffOut * blend;

            // 50us / 75us de-emphasis
            _deEmpL += _deEmpAlpha * (l - _deEmpL);
            _deEmpR += _deEmpAlpha * (r - _deEmpR);

            // Gentle gain + soft clip
            float outL = MathF.Tanh(_deEmpL * 1.15f);
            float outR = MathF.Tanh(_deEmpR * 1.15f);

            audPeakL = Math.Max(audPeakL, Math.Abs(outL));
            audPeakR = Math.Max(audPeakR, Math.Abs(outR));
            audPowSum += 0.5 * (outL * outL + outR * outR);
            audFrames++;

            if (outIdx + 1 < audioOut.Length)
            {
                audioOut[outIdx++] = outL;
                audioOut[outIdx++] = outR;
            }
        }

        double totalRms = Math.Sqrt(iqPowerSum / iqPairs);
        double inBandRms = inBandCount > 0 ? Math.Sqrt(inBandPowerSum / inBandCount) : 1e-6;
        double outBandPower = Math.Max(1e-9, (iqPowerSum / iqPairs) - (inBandPowerSum / Math.Max(1, inBandCount)));

        SignalDbfs = Math.Round(20.0 * Math.Log10(Math.Max(1e-6, inBandRms)), 1);
        SnrDb = Math.Round(Math.Clamp(10.0 * Math.Log10(Math.Max(1e-9, (inBandPowerSum / Math.Max(1, inBandCount)) / outBandPower)) + 6.0, 0.0, 50.0), 1);
        ClipPct = Math.Round(100.0 * clipCount / iqPairs, 2);
        StereoPilotLocked = _pilotMagAvg > 0.018;
        PilotLevel = Math.Round(Math.Clamp(_pilotMagAvg * 1000.0, 0, 100), 1);
        AudioLevelL = Math.Round(audPeakL * 100.0, 0);
        AudioLevelR = Math.Round(audPeakR * 100.0, 0);
        AudioRmsDbfs = audFrames > 0 ? Math.Round(20.0 * Math.Log10(Math.Max(1e-5, Math.Sqrt(audPowSum / audFrames))), 1) : -90;

        return outIdx;
    }

    private static float[] DesignLowPassBlackman(int taps, double normalizedCutoff)
    {
        float[] h = new float[taps];
        int mid = (taps - 1) / 2;
        double sum = 0;
        for (int i = 0; i < taps; i++)
        {
            int n = i - mid;
            double sinc = n == 0 ? 2.0 * normalizedCutoff : Math.Sin(2.0 * Math.PI * normalizedCutoff * n) / (Math.PI * n);
            double w = 0.42 - 0.5 * Math.Cos(2.0 * Math.PI * i / (taps - 1)) + 0.08 * Math.Cos(4.0 * Math.PI * i / (taps - 1));
            h[i] = (float)(sinc * w);
            sum += h[i];
        }
        for (int i = 0; i < taps; i++) h[i] = (float)(h[i] / sum);
        return h;
    }
}
