// Ported from Signalware Ltd / AndroidDvbDriver (info.martinmarinov.drivers.usb.af9035.Af9033Frontend)
// and Linux drivers/media/dvb-frontends/af9033.c — GPL-2.0+/GPL-3.0.

namespace WinDvb.Core.Drivers.Af9035;

internal sealed class Af9033Demod
{
    public const int AdcMultiplier2X = 1;
    public const int TsModeUsb = 0;

    public const int TunerTua9001 = 0x27;
    public const int TunerFc0011 = 0x28;
    public const int TunerFc0012 = 0x2E;
    public const int TunerFc2580 = 0x32;
    public const int TunerIt9135_38 = 0x38;
    public const int TunerIt9135_51 = 0x51;
    public const int TunerIt9135_52 = 0x52;
    public const int TunerIt9135_60 = 0x60;
    public const int TunerIt9135_61 = 0x61;
    public const int TunerIt9135_62 = 0x62;
    public const int TunerMxl5007t = 0xA0;
    public const int TunerTda18218 = 0xA1;

    private readonly Af9035Device _dev;
    private readonly int _tunerId;
    private readonly int _clock;
    private readonly bool _dyn0Clk;
    private readonly bool _specInv;
    private readonly int _adcMultiplier;
    private int _bwHz;
    private long _freqHz;
    private bool _isAf9035;

    public string FirmwareVersion { get; private set; } = "";

    public Af9033Demod(Af9035Device dev, int tunerId, int clock, bool dyn0Clk, bool specInv, int adcMultiplier)
    {
        _dev = dev;
        _tunerId = tunerId;
        _clock = clock;
        _dyn0Clk = dyn0Clk;
        _specInv = specInv;
        _adcMultiplier = adcMultiplier;
    }

    public void Attach()
    {
        if (_clock != 12_000_000)
            throw new NotSupportedException($"Unsupported AF9033 clock speed: {_clock} Hz (expected 12 MHz).");

        bool isIt9135 = _tunerId is TunerIt9135_38 or TunerIt9135_51 or TunerIt9135_52 or TunerIt9135_60 or TunerIt9135_61 or TunerIt9135_62;
        _isAf9035 = !isIt9135;
        int reg = isIt9135 ? 0x004BFC : 0x0083E9;

        byte[] link = new byte[4];
        byte[] ofdm = new byte[4];
        _dev.ReadRegs(reg, link, 4);
        _dev.ReadRegs(0x804191, ofdm, 4);
        FirmwareVersion = $"LINK {link[0]}.{link[1]}.{link[2]}.{link[3]} / OFDM {ofdm[0]}.{ofdm[1]}.{ofdm[2]}.{ofdm[3]}";

        if (_isAf9035)
        {
            _dev.WriteReg(0x80004C, 0x01);
            _dev.WriteReg(0x800000, 0x00);
        }
    }

    private void WriteRegValTab(int[][] tab)
    {
        byte[] buf = new byte[tab.Length];
        int j = 0;
        for (int i = 0; i < tab.Length; i++)
        {
            buf[j] = (byte)tab[i][1];
            if (i == tab.Length - 1 || tab[i][0] != tab[i + 1][0] - 1)
            {
                _dev.WriteRegs(tab[i][0] - j, buf, j + 1);
                j = 0;
            }
            else j++;
        }
    }

    public void Init(It913xTuner? tuner)
    {
        long utmp = ((long)_clock * 0x80000L) / 1_000_000L;
        _dev.WriteRegs(0x800025, [(byte)utmp, (byte)(utmp >> 8), (byte)(utmp >> 16), (byte)(utmp >> 24)]);

        int adcFreq = 20_250_000;
        foreach (var row in Af9033Data.clock_adc_lut)
        {
            if (row[0] == _clock) { adcFreq = row[1]; break; }
        }
        utmp = ((long)adcFreq * 0x80000L) / 1_000_000L;
        _dev.WriteRegs(0x80F1CD, [(byte)utmp, (byte)(utmp >> 8), (byte)(utmp >> 16)]);

        foreach (var row in Af9033Data.RegValMaskTab(_tunerId, false, false, _adcMultiplier))
            _dev.WriteRegMask(row[0], row[1], row[2]);

        if (_dyn0Clk) _dev.WriteReg(0x80FBA8, 0x00);

        // USB TS mode
        _dev.WriteRegMask(0x80F9A5, 0x00, 0x01);
        _dev.WriteRegMask(0x80F9B5, 0x01, 0x01);

        int[][] ofsm = _tunerId switch
        {
            TunerIt9135_38 or TunerIt9135_51 or TunerIt9135_52 => Af9033Data.ofsm_init_it9135_v1,
            TunerIt9135_60 or TunerIt9135_61 or TunerIt9135_62 => Af9033Data.ofsm_init_it9135_v2,
            _ => Af9033Data.ofsm_init
        };
        WriteRegValTab(ofsm);

        int[][] tunerInit = _tunerId switch
        {
            TunerTua9001 => Af9033Data.tuner_init_tua9001,
            TunerFc0011 => Af9033Data.tuner_init_fc0011,
            TunerFc0012 => Af9033Data.tuner_init_fc0012,
            TunerFc2580 => Af9033Data.tuner_init_fc2580,
            TunerMxl5007t => Af9033Data.tuner_init_mxl5007t,
            TunerTda18218 => Af9033Data.tuner_init_tda18218,
            TunerIt9135_38 => Af9033Data.tuner_init_it9135_38,
            TunerIt9135_51 => Af9033Data.tuner_init_it9135_51,
            TunerIt9135_52 => Af9033Data.tuner_init_it9135_52,
            TunerIt9135_60 => Af9033Data.tuner_init_it9135_60,
            TunerIt9135_61 => Af9033Data.tuner_init_it9135_61,
            TunerIt9135_62 => Af9033Data.tuner_init_it9135_62,
            _ => throw new NotSupportedException($"Unsupported AF9033 tuner ID: 0x{_tunerId:X2}")
        };
        WriteRegValTab(tunerInit);

        if (_tunerId is TunerIt9135_60 or TunerIt9135_61 or TunerIt9135_62)
            _dev.WriteReg(0x800000, 0x01);

        _bwHz = 0;
        tuner?.Init();
    }

    public void SetParams(long frequencyHz, int bwHz, DeliverySystem sys, It913xTuner? tuner)
    {
        if (sys != DeliverySystem.DVBT)
            throw new NotSupportedException("AF9033 supports DVB-T only.");

        int bwReg = bwHz switch
        {
            6_000_000 => 0x00,
            7_000_000 => 0x01,
            8_000_000 => 0x02,
            _ => throw new ArgumentException($"Unsupported bandwidth {bwHz} Hz")
        };

        tuner?.SetParams(frequencyHz, bwHz, sys);

        if (bwHz != _bwHz)
        {
            byte[] coeffs = bwHz switch
            {
                6_000_000 => Af9033Data.coeff_lut_12000000_6000000,
                7_000_000 => Af9033Data.coeff_lut_12000000_7000000,
                _ => Af9033Data.coeff_lut_12000000_8000000
            };
            _dev.WriteRegs(0x800001, coeffs);

            int adcFreq = 20_250_000;
            if (_adcMultiplier == AdcMultiplier2X) adcFreq *= 2;
            long ifFreq = 0;
            long utmp = (ifFreq * 0x800000L + adcFreq / 2) / adcFreq;
            if (!_specInv && ifFreq > 0) utmp = 0x800000L - utmp;
            _dev.WriteRegs(0x800029, [(byte)utmp, (byte)(utmp >> 8), (byte)(utmp >> 16)]);
            _bwHz = bwHz;
        }

        _dev.WriteRegMask(0x80F904, bwReg, 0x03);
        _dev.WriteReg(0x800040, 0x00);
        _dev.WriteReg(0x800047, 0x00);
        _dev.WriteRegMask(0x80F999, 0x00, 0x01);
        _dev.WriteReg(0x80004B, frequencyHz <= 230_000_000L ? 0x00 : 0x01);
        _dev.WriteReg(0x800000, 0x00);
        _freqHz = frequencyHz;
    }

    public DvbTelemetry ReadTelemetry()
    {
        var t = new DvbTelemetry();
        int sigState = _dev.ReadReg(0x800047);
        t.HasSignal = sigState == 0x01;
        if (sigState != 0x02)
        {
            bool tps = (_dev.ReadReg(0x80F5A9) & 0x01) != 0;
            bool lockFull = (_dev.ReadReg(0x80F999) & 0x01) != 0;
            t.HasCarrier = tps || lockFull;
            t.HasViterbi = tps || lockFull;
            t.HasSync = lockFull;
            t.HasLock = lockFull;
            t.PllLocked = t.HasSignal || t.HasCarrier;
        }
        t.FsmStage = t.HasLock ? 11 : (t.HasViterbi ? 10 : (t.HasSignal ? 5 : 0));

        if (_isAf9035)
        {
            t.RfStrengthPct = Math.Clamp(_dev.ReadReg(0x800048), 0, 100);
        }
        else if (t.HasSignal)
        {
            int utmp = _dev.ReadReg(0x8000F7);
            byte[] pbuf = new byte[7];
            _dev.ReadRegs(0x80F900, pbuf, 7);
            int gainOff = _freqHz <= 300_000_000L ? 7 : 4;
            int row = Math.Clamp(pbuf[3] & 3, 0, 2);
            int col = Math.Clamp(pbuf[6] & 7, 0, 4);
            int pReal = (utmp - 100 - gainOff) - Af9033Data.power_reference[row][col];
            t.RfStrengthPct = pReal < -15 ? 0 : (pReal < 0 ? (2 * (pReal + 15)) / 3 : (pReal < 20 ? 4 * pReal + 10 : (pReal < 35 ? (2 * (pReal - 20)) / 3 + 90 : 100)));
        }

        if (t.HasViterbi)
        {
            byte[] sbuf = new byte[3];
            _dev.ReadRegs(0x80002C, sbuf, 3);
            int snrVal = (sbuf[2] << 16) | (sbuf[1] << 8) | sbuf[0];
            int sf = _dev.ReadReg(0x80F78B);
            if (sf > 0) snrVal /= sf;
            int mode = _dev.ReadReg(0x80F900) & 3;
            t.FftMode = mode switch { 0 => "2K", 1 => "8K", 2 => "4K", _ => "—" };
            snrVal *= mode switch { 0 => 4, 1 => 1, 2 => 2, _ => 1 };
            int mod = _dev.ReadReg(0x80F903) & 3;
            t.Constellation = mod switch { 0 => "QPSK", 1 => "16QAM", 2 => "64QAM", _ => "—" };
            int[][] lut = mod switch { 0 => Af9033Data.qpsk_snr_lut, 1 => Af9033Data.qam16_snr_lut, _ => Af9033Data.qam64_snr_lut };
            t.SnrDb = lut[^1][1];
            foreach (var row in lut)
            {
                if (snrVal < row[0]) { t.SnrDb = row[1]; break; }
            }
        }

        if (t.HasLock)
        {
            byte[] bbuf = new byte[7];
            _dev.ReadRegs(0x800032, bbuf, 7);
            int errBits = (bbuf[4] << 16) | (bbuf[3] << 8) | bbuf[2];
            int pktCnt = Math.Max(1, (bbuf[6] << 8) | bbuf[5]);
            t.Ber = (int)Math.Clamp(((long)errBits * 0xFFFFL) / (pktCnt * 204L * 8L), 0, 0xFFFF);
        }
        return t;
    }

    public void Sleep()
    {
        try
        {
            _dev.WriteReg(0x80004C, 0x01);
            _dev.WriteReg(0x800000, 0x00);
            for (int i = 0; i < 20; i++)
            {
                if (_dev.ReadReg(0x80004C) == 0) break;
                Thread.Sleep(10);
            }
            _dev.WriteRegMask(0x80FB24, 0x08, 0x08);
        }
        catch { }
    }
}
