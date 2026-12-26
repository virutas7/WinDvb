// Ported from Adri's local Hauppauge HVR-900H Studio (hauppauge-sdr-tv-radio)
// and Linux drivers/media/dvb-frontends/zl10353.c — GPL-2.0+/GPL-3.0.

namespace WinDvb.Core.Drivers.Tm6010;

public sealed class Zl10353Demod
{
    private const byte STATUS_6 = 0x06;
    private const byte STATUS_7 = 0x07;
    private const byte STATUS_8 = 0x08;
    private const byte STATUS_9 = 0x09;
    private const byte AGC_GAIN_1 = 0x0A;
    private const byte AGC_GAIN_0 = 0x0B;
    private const byte SNR_REG = 0x10;
    private const byte RS_ERR_CNT_2 = 0x11;
    private const byte RS_ERR_CNT_1 = 0x12;
    private const byte RS_ERR_CNT_0 = 0x13;
    private const byte TPS_RECEIVED_1 = 0x1D;
    private const byte TPS_RECEIVED_0 = 0x1E;
    private const byte RESET = 0x55;
    private const byte AGC_TARGET = 0x56;
    private const byte MCLK_RATIO = 0x5C;
    private const byte ACQ_CTL = 0x5E;
    private const byte TRL_NOMINAL_RATE_1 = 0x65;
    private const byte TRL_NOMINAL_RATE_0 = 0x66;
    private const byte INPUT_FREQ_1 = 0x6C;
    private const byte INPUT_FREQ_0 = 0x6D;
    private const byte TPS_GIVEN_1 = 0x6E;
    private const byte TPS_GIVEN_0 = 0x6F;
    private const byte FSM_GO = 0x71;
    private const byte CHIP_ID = 0x7F;

    private readonly Tm6010Controller _tm;
    private readonly Xc3028Tuner _tuner;

    public byte ChipId { get; private set; }

    public Zl10353Demod(Tm6010Controller tm, Xc3028Tuner tuner)
    {
        _tm = tm;
        _tuner = tuner;
    }

    private int WriteReg(byte reg, byte val) => _tm.I2cWriteReg8(Tm6010Controller.DEMOD_ADDR_8BIT, reg, val);
    private int ReadReg(byte reg) => _tm.I2cReadReg8(Tm6010Controller.DEMOD_ADDR_8BIT, reg);

    public bool ProbeAndInit()
    {
        int id = ReadReg(CHIP_ID);
        if (id < 0) return false;
        ChipId = (byte)id;

        byte[] resetAttach = [0x03, 0x44, 0x46, 0x15, 0x0F];
        if (ReadReg(0x50) != resetAttach[0] || ReadReg(0x51) != resetAttach[1])
        {
            for (int i = 0; i < resetAttach.Length; i++)
                WriteReg((byte)(0x50 + i), resetAttach[i]);
        }
        return id is 0x14 or 0x18 or 0x19;
    }

    public bool Tune(uint freqHz, uint bandwidthHz = 8_000_000)
    {
        WriteReg(RESET, 0x80); Thread.Sleep(1);
        WriteReg(0xEA, 0x01); Thread.Sleep(1);
        WriteReg(0xEA, 0x00);

        WriteReg(AGC_TARGET, 0x28);
        WriteReg(ACQ_CTL, 0x00);

        if (bandwidthHz <= 6_000_000) { WriteReg(MCLK_RATIO, 0x97); WriteReg(0x64, 0x34); WriteReg(0xCC, 0xDD); }
        else if (bandwidthHz <= 7_000_000) { WriteReg(MCLK_RATIO, 0x86); WriteReg(0x64, 0x35); WriteReg(0xCC, 0x73); }
        else { bandwidthHz = 8_000_000; WriteReg(MCLK_RATIO, 0x75); WriteReg(0x64, 0x36); WriteReg(0xCC, 0x73); }

        const uint adcClock = 450560;
        uint bwMhz = bandwidthHz / 1_000_000;
        ulong val = (10UL * (1UL << 23) / 7UL) * 125UL;
        ushort nominalRate = (ushort)((bwMhz * val + adcClock / 2) / adcClock);
        WriteReg(TRL_NOMINAL_RATE_1, (byte)(nominalRate >> 8));
        WriteReg(TRL_NOMINAL_RATE_0, (byte)(nominalRate & 0xFF));

        const int if2 = 45700;
        int ife = adcClock >= if2 * 2 ? if2 : (int)(adcClock - (if2 % adcClock));
        if (ife > adcClock / 2) ife = (int)adcClock - ife;
        ushort inputFreq = (ushort)(-(int)((65536UL * (ulong)ife + adcClock / 2) / adcClock));
        WriteReg(INPUT_FREQ_1, (byte)(inputFreq >> 8));
        WriteReg(INPUT_FREQ_0, (byte)(inputFreq & 0xFF));

        ushort tps = 1 << 13;
        WriteReg(TPS_GIVEN_1, (byte)(tps >> 8));
        WriteReg(TPS_GIVEN_0, (byte)(tps & 0xFF));

        if (!_tuner.TuneDvbT(freqHz, bandwidthHz))
            return false;

        WriteReg(0x5F, 0x13);
        WriteReg(FSM_GO, 0x01);
        return true;
    }

    public DvbTelemetry ReadTelemetry()
    {
        var t = new DvbTelemetry();
        int s6 = ReadReg(STATUS_6), s7 = ReadReg(STATUS_7), s8 = ReadReg(STATUS_8), s9 = ReadReg(STATUS_9);
        if (s6 < 0 || s7 < 0 || s8 < 0) return t;

        t.HasCarrier = (s6 & (1 << 2)) != 0;
        t.HasViterbi = (s6 & (1 << 1)) != 0;
        t.HasSync = (s7 & (1 << 4)) != 0;
        t.HasSignal = (s8 & (1 << 6)) != 0;
        t.HasLock = (s6 & (1 << 5)) != 0 && t.HasCarrier && t.HasViterbi && t.HasSync;
        t.PllLocked = t.HasSignal || t.HasCarrier;
        t.FsmStage = t.HasLock ? 11 : (t.HasViterbi ? 10 : (t.HasSignal ? 5 : 0));

        int agc1 = ReadReg(AGC_GAIN_1), agc0 = ReadReg(AGC_GAIN_0);
        if (agc1 >= 0 && agc0 >= 0)
        {
            ushort sig = (ushort)((agc1 << 10) | (agc0 << 2) | 3);
            ushort raw = (ushort)(~sig);
            t.RfStrengthPct = (int)Math.Round(raw * 100.0 / 65535.0);
            t.IfAgcVal = agc1;
        }

        int snrReg = ReadReg(SNR_REG);
        if (snrReg >= 0) t.SnrDb = (10.0 * snrReg) / 80.0;

        int r2 = ReadReg(RS_ERR_CNT_2), r1 = ReadReg(RS_ERR_CNT_1), r0 = ReadReg(RS_ERR_CNT_0);
        if (r2 >= 0 && r1 >= 0 && r0 >= 0)
            t.Ber = (int)Math.Min(0xFFFF, ((uint)(r2 << 16) | (uint)(r1 << 8) | (uint)r0));

        if (s9 >= 0 && (s9 & (1 << 4)) != 0)
        {
            int t1 = ReadReg(TPS_RECEIVED_1), t0 = ReadReg(TPS_RECEIVED_0);
            if (t1 >= 0 && t0 >= 0)
            {
                ushort tps = (ushort)((t1 << 8) | t0);
                string[] mods = ["QPSK", "16QAM", "64QAM", "AUTO"];
                string[] fecs = ["1/2", "2/3", "3/4", "5/6", "7/8", "AUTO", "AUTO", "AUTO"];
                string[] gds = ["1/32", "1/16", "1/8", "1/4"];
                t.Constellation = mods[(tps >> 13) & 3];
                t.CodeRate = fecs[(tps >> 7) & 7];
                t.GuardInterval = gds[(tps >> 2) & 3];
                t.FftMode = (tps & 1) != 0 ? "8K" : "2K";
            }
        }
        return t;
    }
}
