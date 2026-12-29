namespace WinDvb.Core.Drivers.Rtl28xx;

/// <summary>
/// Native Rafael Micro R820T / R820T2 / R828D tuner driver (ported from AndroidDvbDriver / Linux r820t)
/// with native RTL-SDR Blog V4 hardware support (28.8 MHz TCXO, VGA code mode, VCO max current, triplexer & notch filter).
/// </summary>
public sealed class R82xxTuner
{
    private const int REG_SHADOW_START = 5;
    private const int NUM_REGS = 27;
    private const int VER_NUM = 49;

    private readonly Rtl2832Device _rtl;
    private readonly int _i2cAddr7;
    private readonly bool _isR828D;
    private readonly bool _isBlogV4;
    private readonly long _xtal;
    private readonly byte[] _regs = new byte[NUM_REGS];

    private int _currentBwMhz;
    private long _lastFreqHz;
    private bool _initDone;

    public bool HasLock { get; private set; }
    public long IfFrequencyHz { get; private set; }
    public int FilCalCode { get; private set; }
    public int BlogV4VgaCode { get; set; } = 0x0A; // 21.8 dB default
    public bool BlogV4NotchEnabled { get; set; } = true;

    private static readonly byte[] InitRegs =
    [
        0x83, 0x32, 0x75,                   // 05..07
        0xc0, 0x40, 0xd6, 0x6c,             // 08..0b
        0xf5, 0x63, 0x75, 0x68,             // 0c..0f
        0x6c, 0x83, 0x80, 0x00,             // 10..13
        0x0f, 0x00, 0xc0, 0x30,             // 14..17
        0x48, 0xcc, 0x60, 0x00,             // 18..1b
        0x54, 0xae, 0x4a, 0xc0              // 1c..1f
    ];

    private readonly record struct FreqRange(int FreqMhz, int OpenD, int RfMuxPoly, int TfC, int XtalCap0p);

    private static readonly FreqRange[] FreqRanges =
    [
        new(0,   0x08, 0x02, 0xdf, 0x00), new(50,  0x08, 0x02, 0xbe, 0x00),
        new(55,  0x08, 0x02, 0x8b, 0x00), new(60,  0x08, 0x02, 0x7b, 0x00),
        new(65,  0x08, 0x02, 0x69, 0x00), new(70,  0x08, 0x02, 0x58, 0x00),
        new(75,  0x00, 0x02, 0x44, 0x00), new(80,  0x00, 0x02, 0x44, 0x00),
        new(90,  0x00, 0x02, 0x34, 0x00), new(100, 0x00, 0x02, 0x34, 0x00),
        new(110, 0x00, 0x02, 0x24, 0x00), new(120, 0x00, 0x02, 0x24, 0x00),
        new(140, 0x00, 0x02, 0x14, 0x00), new(180, 0x00, 0x02, 0x13, 0x00),
        new(220, 0x00, 0x02, 0x13, 0x00), new(250, 0x00, 0x02, 0x11, 0x00),
        new(280, 0x00, 0x02, 0x00, 0x00), new(310, 0x00, 0x41, 0x00, 0x00),
        new(450, 0x00, 0x41, 0x00, 0x00), new(588, 0x00, 0x40, 0x00, 0x00),
        new(650, 0x00, 0x40, 0x00, 0x00)
    ];

    private static readonly byte[] BitRevLut = [0x0, 0x8, 0x4, 0xc, 0x2, 0xa, 0x6, 0xe, 0x1, 0x9, 0x5, 0xd, 0x3, 0xb, 0x7, 0xf];
    private static byte BitRev8(byte b) => (byte)((BitRevLut[b & 0x0F] << 4) | BitRevLut[(b >> 4) & 0x0F]);

    public R82xxTuner(Rtl2832Device rtl, int i2cAddr7, bool isR828D, long xtal, bool isBlogV4)
    {
        _rtl = rtl;
        _i2cAddr7 = i2cAddr7;
        _isR828D = isR828D;
        _xtal = xtal;
        _isBlogV4 = isBlogV4;
    }

    private void ShadowStore(int reg, byte[] val)
    {
        int len = val.Length;
        int r = reg - REG_SHADOW_START;
        if (r < 0) { len += r; r = 0; }
        if (len <= 0) return;
        if (len > NUM_REGS - r) len = NUM_REGS - r;
        Array.Copy(val, 0, _regs, r, len);
    }

    private int ReadCache(int reg) => _regs[reg - REG_SHADOW_START] & 0xFF;

    private void Write(int reg, byte[] val)
    {
        ShadowStore(reg, val);
        for (int i = 0; i < val.Length; i++)
            _rtl.I2cWrite(_i2cAddr7, reg + i, [val[i]], 1);
    }

    private void WriteReg(int reg, int val) => Write(reg, [(byte)val]);

    private void WriteRegMask(int reg, int val, int mask)
    {
        int next = (ReadCache(reg) & ~mask) | (val & mask);
        WriteReg(reg, next);
    }

    private byte[] ReadRegs(int reg, int len)
    {
        byte[] buf = new byte[len];
        _rtl.I2cRead(_i2cAddr7, reg, buf, len);
        for (int i = 0; i < len; i++) buf[i] = BitRev8(buf[i]);
        return buf;
    }

    public void Init()
    {
        _currentBwMhz = 0;
        _sdrStdReady = false;
        _rtl.SetI2cGate(true);
        try
        {
            Write(REG_SHADOW_START, InitRegs);
            _initDone = true;
        }
        finally { try { _rtl.SetI2cGate(false); } catch { } }
    }

    private void SetMux(long freqHz)
    {
        long freqMhz = freqHz / 1_000_000L;
        FreqRange range = FreqRanges[^1];
        for (int i = 0; i < FreqRanges.Length - 1; i++)
        {
            if (freqMhz < FreqRanges[i + 1].FreqMhz) { range = FreqRanges[i]; break; }
        }
        WriteRegMask(0x17, range.OpenD, 0x08);
        WriteRegMask(0x1a, range.RfMuxPoly, 0xc3);
        WriteReg(0x1b, range.TfC);
        WriteRegMask(0x10, range.XtalCap0p, 0x0b); // XTAL_HIGH_CAP_0P
        WriteRegMask(0x08, 0x00, 0x3f);
        WriteRegMask(0x09, 0x00, 0x3f);
    }

    private bool SetPll(long freqHz)
    {
        long freqKhz = (freqHz + 500L) / 1000L;
        long pllRefKhz = _xtal / 1000L;

        WriteRegMask(0x10, 0x00, 0x10);
        WriteRegMask(0x1a, 0x00, 0x0c);
        WriteRegMask(0x12, _isBlogV4 ? 0x06 : 0x80, _isBlogV4 ? 0xff : 0xe0);

        int mixDiv = 2, divNum = 0;
        const long vcoMin = 1_770_000L, vcoMax = vcoMin * 2;
        while (mixDiv <= 64)
        {
            if (freqKhz * mixDiv >= vcoMin && freqKhz * mixDiv < vcoMax)
            {
                int divBuf = mixDiv;
                while (divBuf > 2) { divBuf >>= 1; divNum++; }
                break;
            }
            mixDiv <<= 1;
        }
        if (mixDiv > 64) { mixDiv = 64; divNum = 5; }

        byte[] data = ReadRegs(0x00, 5);
        int vcoFineTune = (data[4] & 0x30) >> 4;
        if (!_isR828D)
        {
            if (vcoFineTune > 2) divNum--;
            else if (vcoFineTune < 2) divNum++;
            divNum = Math.Clamp(divNum, 0, 5);
            mixDiv = 2 << divNum;
        }
        WriteRegMask(0x10, divNum << 5, 0xe0);

        long vcoFreq = freqKhz * mixDiv;
        long nint = vcoFreq / (2 * pllRefKhz);
        long vcoFra = vcoFreq - 2 * pllRefKhz * nint;

        if (vcoFra < pllRefKhz / 64) vcoFra = 0;
        else if (vcoFra > pllRefKhz * 127 / 64) { vcoFra = 0; nint++; }
        else if (vcoFra > pllRefKhz * 127 / 128 && vcoFra < pllRefKhz) vcoFra = pllRefKhz * 127 / 128;
        else if (vcoFra > pllRefKhz && vcoFra < pllRefKhz * 129 / 128) vcoFra = pllRefKhz * 129 / 128;

        long ni = (nint - 13) / 4;
        long si = nint - 4 * ni - 13;
        WriteReg(0x14, (int)(ni + (si << 6)));
        WriteRegMask(0x12, vcoFra == 0 ? 0x08 : 0x00, 0x08);

        int nSdm = 2, sdm = 0;
        while (vcoFra > 1)
        {
            if (vcoFra > 2 * pllRefKhz / nSdm)
            {
                sdm += 32768 / (nSdm / 2);
                vcoFra -= 2 * pllRefKhz / nSdm;
                if (nSdm >= 0x8000) break;
            }
            nSdm <<= 1;
        }
        WriteReg(0x16, sdm >> 8);
        WriteReg(0x15, sdm & 0xFF);

        byte[] lockData = new byte[3];
        for (int i = 0; i < 3; i++)
        {
            Thread.Sleep(15);
            lockData = ReadRegs(0x00, 3);
            if ((lockData[2] & 0x40) != 0) break;
            // On Blog V4 keep max VCO current (0x06); on standard R82xx bump VCO current bitfield
            if (i == 0) WriteRegMask(0x12, _isBlogV4 ? 0x06 : 0x60, _isBlogV4 ? 0xe7 : 0xe0);
        }

        HasLock = (lockData[2] & 0x40) != 0;
        if (HasLock) WriteRegMask(0x1a, 0x08, 0x08);
        return HasLock;
    }

    private void SetTvStandard(int bwMhz)
    {
        long ifKhz, filtCalLo;
        int hpCor;
        if (bwMhz <= 6) { ifKhz = 3570; filtCalLo = 56000; hpCor = 0x6b; }
        else if (bwMhz == 7) { ifKhz = 4570; filtCalLo = 63000; hpCor = 0x2a; }
        else { ifKhz = 4570; filtCalLo = 68500; hpCor = 0x0b; }

        if (_currentBwMhz == 0)
            Array.Copy(InitRegs, 0, _regs, 0, InitRegs.Length);
        WriteRegMask(0x0c, 0x00, 0x0f);
        WriteRegMask(0x13, VER_NUM, 0x3f);
        WriteRegMask(0x1d, 0x00, 0x38);
        Thread.Sleep(1);
        IfFrequencyHz = ifKhz * 1000L;

        if (bwMhz != _currentBwMhz)
        {
            for (int i = 0; i < 2; i++)
            {
                WriteRegMask(0x0b, hpCor, 0x60);
                WriteRegMask(0x0f, 0x04, 0x04);
                WriteRegMask(0x10, 0x00, 0x03);
                SetPll(filtCalLo * 1000L);
                WriteRegMask(0x0b, 0x10, 0x10);
                Thread.Sleep(2);
                WriteRegMask(0x0b, 0x00, 0x10);
                WriteRegMask(0x0f, 0x00, 0x04);
                byte[] data = ReadRegs(0x00, 5);
                FilCalCode = data[4] & 0x0f;
                if (FilCalCode != 0 && FilCalCode != 0x0f) break;
            }
            if (FilCalCode == 0x0f) FilCalCode = 0;
        }

        WriteRegMask(0x0a, 0x10 | FilCalCode, 0x1f);
        WriteRegMask(0x0b, hpCor, 0xef);
        WriteRegMask(0x07, 0x00, 0x80);
        WriteRegMask(0x06, 0x10, 0x30);
        WriteRegMask(0x1e, 0x60, 0x60);
        WriteRegMask(0x05, 0x00, 0x80);
        WriteRegMask(0x1f, 0x00, 0x80);
        WriteRegMask(0x0f, 0x00, 0x80);
        WriteRegMask(0x19, 0x60, 0x60);
        _currentBwMhz = bwMhz;
    }

    private void SysFreqSel(long freqHz)
    {
        bool special = freqHz is 506_000_000L or 666_000_000L or 818_000_000L;
        int mixerTop = special ? 0x14 : 0x24;
        int cpCur = special ? 0x28 : 0x38;
        int divBufCur = special ? 0x20 : 0x30;
        int airCable1In = (_isBlogV4 && freqHz < 250_000_000L) ? 0x60 : 0x00;

        WriteRegMask(0x1d, 0xe5, 0xc7);
        WriteRegMask(0x1c, mixerTop, 0xf8);
        WriteReg(0x0d, 0x53);
        WriteReg(0x0e, 0x75);
        WriteRegMask(0x05, airCable1In, 0x60);
        WriteRegMask(0x06, 0x00, 0x08);
        WriteRegMask(0x11, cpCur, 0x38);
        WriteRegMask(0x17, divBufCur, 0x30);
        WriteRegMask(0x0a, 0x40, 0x60);

        WriteRegMask(0x1d, 0x00, 0x38);
        WriteRegMask(0x1c, 0x00, 0x04);
        WriteRegMask(0x06, 0x00, 0x40);
        WriteRegMask(0x1a, 0x30, 0x30);
        Thread.Sleep(60);
        WriteRegMask(0x1d, 0x18, 0x38);
        WriteRegMask(0x1c, mixerTop, 0x04);
        WriteRegMask(0x1e, 14, 0x1f);
        WriteRegMask(0x1a, 0x20, 0x30);

        if (_isBlogV4)
        {
            WriteRegMask(0x0c, Math.Clamp(BlogV4VgaCode, 0, 0x0F), 0x9f);
        }
    }

    public bool Tune(long freqHz, int bwMhz)
    {
        _lastFreqHz = freqHz;
        if (_isBlogV4) _rtl.SetGpioOutputBit(5, true);
        _rtl.SetI2cGate(true);
        try
        {
            SetTvStandard(bwMhz);
            long loFreq = freqHz + IfFrequencyHz;
            SetMux(loFreq);
            bool locked = SetPll(loFreq);
            if (_isBlogV4)
            {
                bool inNotchBand = freqHz <= 2_200_000L || (freqHz >= 85_000_000L && freqHz <= 112_000_000L) || (freqHz >= 172_000_000L && freqHz <= 242_000_000L);
                int openD = (BlogV4NotchEnabled && !inNotchBand) ? 0x08 : 0x00;
                WriteRegMask(0x17, openD, 0x08);
            }
            if (locked) SysFreqSel(freqHz);
            return locked;
        }
        finally { try { _rtl.SetI2cGate(false); } catch { } }
    }

    public bool ReadPllLockLive()
    {
        _rtl.SetI2cGate(true);
        try { return (ReadRegs(0x00, 3)[2] & 0x40) != 0; }
        finally { try { _rtl.SetI2cGate(false); } catch { } }
    }

    public void ApplyBlogV4LiveOptions()
    {
        if (!_isBlogV4 || !_initDone) return;
        _rtl.SetI2cGate(true);
        try
        {
            WriteRegMask(0x0c, Math.Clamp(BlogV4VgaCode, 0, 0x0F), 0x9f);
            bool inNotchBand = _lastFreqHz > 0 && (_lastFreqHz <= 2_200_000L || (_lastFreqHz >= 85_000_000L && _lastFreqHz <= 112_000_000L) || (_lastFreqHz >= 172_000_000L && _lastFreqHz <= 242_000_000L));
            int openD = (BlogV4NotchEnabled && !inNotchBand) ? 0x08 : 0x00;
            WriteRegMask(0x17, openD, 0x08);
        }
        finally { try { _rtl.SetI2cGate(false); } catch { } }
    }

    private static readonly int[] LnaGainSteps = [0, 9, 13, 40, 38, 13, 31, 22, 26, 31, 26, 14, 19, 5, 35, 13];
    private static readonly int[] MixerGainSteps = [0, 5, 10, 10, 19, 9, 10, 25, 17, 10, 8, 16, 13, 6, 3, -8];
    private static readonly int[] IfLowPassBwTable = [1700000, 1600000, 1550000, 1450000, 1200000, 900000, 700000, 550000, 450000, 350000];
    private const int FILT_HP_BW1 = 350000;
    private const int FILT_HP_BW2 = 380000;

    public static readonly int[] GainStepsTenthsDb =
    [
        0, 9, 14, 27, 37, 77, 87, 125, 144, 157, 166, 197, 207, 229, 254,
        280, 297, 328, 338, 364, 372, 386, 402, 421, 434, 439, 445, 480, 496
    ];

    private bool _sdrStdReady;

    public long SetBandwidthSdr(int bwHz)
    {
        int reg0a, reg0b;
        long intFreq;
        int bw = bwHz;

        if (bw > 7_000_000)
        {
            reg0a = 0x10; reg0b = 0x0b; intFreq = 4_570_000;
        }
        else if (bw > 6_000_000)
        {
            reg0a = 0x10; reg0b = 0x2a; intFreq = 4_570_000;
        }
        else if (bw > IfLowPassBwTable[0] + FILT_HP_BW1 + FILT_HP_BW2)
        {
            reg0a = 0x10; reg0b = 0x6b; intFreq = 3_570_000;
        }
        else
        {
            reg0a = 0x00;
            reg0b = 0x80;
            intFreq = 2_300_000;
            int realBw = 0;

            if (bw > IfLowPassBwTable[0] + FILT_HP_BW1)
            {
                bw -= FILT_HP_BW2;
                intFreq += FILT_HP_BW2;
                realBw += FILT_HP_BW2;
            }
            else
            {
                reg0b |= 0x20;
            }

            if (bw > IfLowPassBwTable[0])
            {
                bw -= FILT_HP_BW1;
                intFreq += FILT_HP_BW1;
                realBw += FILT_HP_BW1;
            }
            else
            {
                reg0b |= 0x40;
            }

            int i = 0;
            for (; i < IfLowPassBwTable.Length; i++)
            {
                if (bw > IfLowPassBwTable[i]) break;
            }
            if (i > 0) i--;
            reg0b |= (15 - i);
            realBw += IfLowPassBwTable[i];
            intFreq -= realBw / 2;
        }

        WriteRegMask(0x0a, reg0a, 0x10);
        WriteRegMask(0x0b, reg0b, 0xef);
        IfFrequencyHz = intFreq;
        return intFreq;
    }

    public void SetGainSdr(bool manual, int gainTenthsDb)
    {
        _rtl.SetI2cGate(true);
        try { SetGainSdrCore(manual, gainTenthsDb); }
        finally { try { _rtl.SetI2cGate(false); } catch { } }
    }

    private void SetGainSdrCore(bool manual, int gainTenthsDb)
    {
        if (manual)
        {
            // LNA auto off, Mixer auto off
            WriteRegMask(0x05, 0x10, 0x10);
            WriteRegMask(0x07, 0x00, 0x10);
            _ = ReadRegs(0x00, 4);
            // Fixed VGA gain 16.3 dB (standard rtl-sdr-blog)
            WriteRegMask(0x0c, 0x08, 0x9f);

            int totalGain = 0;
            int lnaIdx = 0, mixIdx = 0;
            for (int i = 0; i < 15; i++)
            {
                if (totalGain >= gainTenthsDb) break;
                totalGain += LnaGainSteps[++lnaIdx];
                if (totalGain >= gainTenthsDb) break;
                totalGain += MixerGainSteps[++mixIdx];
            }

            WriteRegMask(0x05, lnaIdx, 0x0f);
            WriteRegMask(0x07, mixIdx, 0x0f);
        }
        else
        {
            // LNA auto on, Mixer auto on, fixed VGA 26.5 dB
            WriteRegMask(0x05, 0x00, 0x10);
            WriteRegMask(0x07, 0x10, 0x10);
            WriteRegMask(0x0c, 0x0b, 0x9f);
        }
    }

    public bool TuneSdr(long freqHz, int bwHz, bool manualGain, int gainTenthsDb)
    {
        _lastFreqHz = freqHz;
        bool hfUpconvert = _isBlogV4 && freqHz < 28_800_000L;
        if (_isBlogV4) _rtl.SetGpioOutputBit(5, !hfUpconvert); // GPIO5=false enables built-in 28.8 MHz HF upconverter
        _rtl.SetI2cGate(true);
        try
        {
            if (!_sdrStdReady)
            {
                SetTvStandard(6);
                // R82xx SDR standard: LNA/Mixer defaults, air/cable1 input
                WriteRegMask(0x1d, 0xe5, 0xc7);
                WriteRegMask(0x1c, 0x24, 0xf8);
                WriteReg(0x0d, 0x53);
                WriteReg(0x0e, 0x75);
                WriteRegMask(0x06, 0x00, 0x08);
                WriteRegMask(0x11, 0x38, 0x38);
                WriteRegMask(0x17, 0x30, 0x30);
                WriteRegMask(0x0a, 0x40, 0x60);
                WriteRegMask(0x1d, 0x18, 0x38);
                WriteRegMask(0x1e, 14, 0x1f);
                WriteRegMask(0x1a, 0x20, 0x30);
                _sdrStdReady = true;
            }

            // Select RF input on Blog V4 triplexer: Cable2/HF (reg 0x06 bit3), Cable1/VHF (<250 MHz, reg 0x05=0x60), Air/UHF (0x00)
            int airCable1In = (_isBlogV4 && !hfUpconvert && freqHz < 250_000_000L) ? 0x60 : 0x00;
            WriteRegMask(0x05, airCable1In, 0x60);
            if (_isBlogV4)
                WriteRegMask(0x06, hfUpconvert ? 0x08 : 0x00, 0x08);

            if (bwHz > 0)
                SetBandwidthSdr(bwHz);
            else
                IfFrequencyHz = 3_570_000L;

            long effectiveRfHz = hfUpconvert ? (freqHz + 28_800_000L) : freqHz;
            long loFreq = effectiveRfHz + IfFrequencyHz;
            SetMux(loFreq);
            bool locked = SetPll(loFreq);

            if (_isBlogV4)
            {
                // Keep FM/DAB notch strictly OFF inside FM (85-112 MHz) and DAB (172-242 MHz)
                bool inNotchBand = freqHz <= 2_200_000L || (freqHz >= 85_000_000L && freqHz <= 112_000_000L) || (freqHz >= 172_000_000L && freqHz <= 242_000_000L);
                int openD = (BlogV4NotchEnabled && !inNotchBand) ? 0x08 : 0x00;
                WriteRegMask(0x17, openD, 0x08);
            }

            SetGainSdrCore(manualGain, gainTenthsDb);
            return locked;
        }
        finally { try { _rtl.SetI2cGate(false); } catch { } }
    }

    public void ResetSdrState() => _sdrStdReady = false;

    public void Standby()
    {
        if (!_initDone) return;
        _rtl.SetI2cGate(true);
        try
        {
            WriteReg(0x06, 0xb1); WriteReg(0x05, 0xa0); WriteReg(0x07, 0x3a);
            WriteReg(0x08, 0x40); WriteReg(0x09, 0xc0); WriteReg(0x0a, 0x36);
            WriteReg(0x0c, 0x35); WriteReg(0x0f, 0x68); WriteReg(0x11, 0x03);
            WriteReg(0x17, 0xf4); WriteReg(0x19, 0x0c);
        }
        finally { try { _rtl.SetI2cGate(false); } catch { } }
    }
}
