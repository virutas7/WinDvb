// Ported from Signalware Ltd / AndroidDvbDriver (info.martinmarinov.drivers.usb.af9035.It913x)
// and Linux drivers/media/tuners/it913x.c — GPL-2.0+/GPL-3.0.

namespace WinDvb.Core.Drivers.Af9035;

internal sealed class It913xTuner
{
    public const int It9133AxTuner = 1;
    public const int It9133BxTuner = 2;
    public const int RoleSingle = 0;
    public const int RoleDualMaster = 1;

    private const int TimeoutMs = 50;
    private static readonly int[] NvTable = [48, 32, 24, 16, 12, 8, 6, 4, 2];

    private readonly Af9035Device _dev;
    private readonly int _chipVer;
    private readonly int _role;
    private bool _active;
    private int _clkMode, _xtal, _fdiv;
    private long _fnMin;

    public It913xTuner(Af9035Device dev, int chipVer, int role)
    {
        _dev = dev;
        _chipVer = chipVer;
        _role = role;
    }

    public void Init()
    {
        _dev.WriteReg(0x80EC4C, 0x68);
        Thread.Sleep(100);

        int utmp = _dev.ReadReg(0x80EC86);
        int iqikMCal;
        switch (utmp)
        {
            case 0: // 12.000 MHz
                _clkMode = 0;
                _xtal = 2000;
                _fdiv = 3;
                iqikMCal = 16;
                break;
            case 1: // 20.480 MHz
                _clkMode = 1;
                _xtal = 640;
                _fdiv = 1;
                iqikMCal = 6;
                break;
            default:
                throw new NotSupportedException($"Unsupported IT913x clock mode: {utmp}");
        }

        utmp = _dev.ReadReg(0x80ED03);
        int nvVal = utmp < NvTable.Length ? NvTable[utmp] : 2;

        byte[] buf = new byte[2];
        for (int i = 0; i < 10; i++)
        {
            Thread.Sleep(TimeoutMs / 10);
            _dev.ReadRegs(0x80ED23, buf, 2);
            utmp = (buf[1] << 8) | buf[0];
            if (utmp != 0) break;
        }

        _fnMin = ((long)_xtal * utmp) / ((long)_fdiv * nvVal) * 1000L;

        if (_chipVer == It9133AxTuner)
        {
            for (int i = 0; i < 10; i++)
            {
                Thread.Sleep(TimeoutMs / 10);
                if (_dev.ReadReg(0x80EC82) != 0) break;
            }
        }
        else
        {
            Thread.Sleep(TimeoutMs);
        }

        _dev.WriteReg(0x80ED81, iqikMCal);
        _dev.WriteReg(0x80EC57, 0x00);
        _dev.WriteReg(0x80EC58, 0x00);
        _dev.WriteReg(0x80EC40, 0x01);
        _active = true;
    }

    public void SetParams(long frequencyHz, int bwHz, DeliverySystem sys)
    {
        if (!_active) throw new InvalidOperationException("IT913x tuner not initialized.");
        if (sys != DeliverySystem.DVBT)
            throw new NotSupportedException("IT913x tuner supports DVB-T only.");

        int n, nDiv;
        if (frequencyHz <= 74_000_000L) { nDiv = 48; n = 0; }
        else if (frequencyHz <= 111_000_000L) { nDiv = 32; n = 1; }
        else if (frequencyHz <= 148_000_000L) { nDiv = 24; n = 2; }
        else if (frequencyHz <= 222_000_000L) { nDiv = 16; n = 3; }
        else if (frequencyHz <= 296_000_000L) { nDiv = 12; n = 4; }
        else if (frequencyHz <= 445_000_000L) { nDiv = 8; n = 5; }
        else if (frequencyHz <= _fnMin) { nDiv = 6; n = 6; }
        else if (frequencyHz <= 950_000_000L) { nDiv = 4; n = 7; }
        else { nDiv = 2; n = 0; }

        long utmp = _dev.ReadReg(0x80ED81);
        long iqikMCal = utmp * nDiv;
        if (utmp < 0x20)
        {
            iqikMCal = _clkMode == 0 ? (iqikMCal * 9) >> 5 : iqikMCal >> 1;
        }
        else
        {
            iqikMCal = 0x40 - iqikMCal;
            iqikMCal = _clkMode == 0
                ? (~((iqikMCal * 9) >> 5)) & 0xFFFF
                : (~(iqikMCal >> 1)) & 0xFFFF;
        }

        long tCalFreq = (frequencyHz / 1_000L) * nDiv * _fdiv;
        long preLoFreq = tCalFreq / _xtal;
        if ((tCalFreq - preLoFreq * _xtal) >= (_xtal >> 1))
            preLoFreq++;

        preLoFreq += ((long)n) << 13;
        tCalFreq = preLoFreq + iqikMCal;

        int lBand, lnaBand;
        if (frequencyHz <= 440_000_000L) { lBand = 0; lnaBand = 0; }
        else if (frequencyHz <= 484_000_000L) { lBand = 1; lnaBand = 1; }
        else if (frequencyHz <= 533_000_000L) { lBand = 1; lnaBand = 2; }
        else if (frequencyHz <= 587_000_000L) { lBand = 1; lnaBand = 3; }
        else if (frequencyHz <= 645_000_000L) { lBand = 1; lnaBand = 4; }
        else if (frequencyHz <= 710_000_000L) { lBand = 1; lnaBand = 5; }
        else if (frequencyHz <= 782_000_000L) { lBand = 1; lnaBand = 6; }
        else if (frequencyHz <= 860_000_000L) { lBand = 1; lnaBand = 7; }
        else if (frequencyHz <= 1_492_000_000L) { lBand = 1; lnaBand = 0; }
        else if (frequencyHz <= 1_685_000_000L) { lBand = 1; lnaBand = 1; }
        else throw new ArgumentOutOfRangeException(nameof(frequencyHz), $"IT913x cannot tune to {frequencyHz / 1_000_000.0:F1} MHz.");

        _dev.WriteReg(0x80EE06, lnaBand);

        int bwVal = bwHz switch
        {
            <= 5_000_000 => 0,
            <= 6_000_000 => 2,
            <= 7_000_000 => 4,
            _ => 6
        };
        _dev.WriteReg(0x80EC56, bwVal);

        _dev.WriteReg(0x80EC4C, (0xA0 | (lBand << 3)) & 0xFF);
        _dev.WriteReg(0x80EC4D, (int)(tCalFreq & 0xFF));
        _dev.WriteReg(0x80EC4E, (int)((tCalFreq >> 8) & 0xFF));
        _dev.WriteReg(0x80011E, (int)(preLoFreq & 0xFF));
        _dev.WriteReg(0x80011F, (int)((preLoFreq >> 8) & 0xFF));
    }

    public void Sleep()
    {
        _active = false;
        try
        {
            _dev.WriteReg(0x80EC40, 0x00);
            if (_role == RoleDualMaster)
                _dev.WriteRegs(0x80EC02, [0x3F, 0x1F, 0x3F, 0x3E]);
            else
                _dev.WriteRegs(0x80EC02, [0x3F, 0x1F, 0x3F, 0x3E, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
            _dev.WriteRegs(0x80EC12, [0, 0, 0, 0]);
            _dev.WriteRegs(0x80EC17, [0, 0, 0, 0, 0, 0, 0, 0, 0]);
            _dev.WriteRegs(0x80EC22, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
            _dev.WriteReg(0x80EC20, 0x00);
            _dev.WriteReg(0x80EC3F, 0x01);
        }
        catch { }
    }
}
