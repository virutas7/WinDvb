// Ported from Signalware Ltd / AndroidDvbDriver (info.martinmarinov.drivers.usb.silabs.Si2168)
// and Linux drivers/media/dvb-frontends/si2168.c — GPL-2.0+/GPL-3.0.

using System.Diagnostics;

namespace WinDvb.Core.Drivers.CxUsb;

public enum Si2168ChipId
{
    A20,
    A30,
    B40,
    D60
}

public sealed class Si2168Demod
{
    public const int TsParallel = 0x06;
    public const int TsSerial = 0x03;
    public const int TsClkAutoFixed = 0;
    public const int TsClkAutoAdapt = 1;
    public const int TsClkManual = 2;
    public const int ArgLen = 30;

    private const int TimeoutMs = 70;
    private const uint NoStreamIdFilter = 0xFFFFFFFF;
    private const uint DvbT2StreamId = NoStreamIdFilter;
    private const int DvbCSymbolRate = 6_900_000;

    private readonly CxUsbDevice _cx;
    private readonly byte _addr;
    private readonly int _tsMode;
    private readonly bool _tsClockInv;
    private readonly int _tsClockMode;
    private readonly bool _tsClockGapped;
    private readonly object _ioLock = new();

    private int _version;
    private bool _warm;
    private bool _active;
    private bool _hasLockStatus;
    private Si2168ChipId _chip = Si2168ChipId.B40;
    private string _firmwareFile = "dvbdemodsi2168b4001fw";
    private DeliverySystem? _deliverySystem;
    private Si2157Tuner? _tuner;

    public string ChipLabel => $"Si2168-{_chip}";
    public string FirmwareVersion { get; private set; } = "";

    public Si2168Demod(CxUsbDevice cx, byte addr, int tsMode, bool tsClockInv, int tsClockMode, bool tsClockGapped)
    {
        _cx = cx;
        _addr = addr;
        _tsMode = tsMode;
        _tsClockInv = tsClockInv;
        _tsClockMode = tsClockMode;
        _tsClockGapped = tsClockGapped;
    }

    public byte[] ExecuteCmd(byte[] wargs, int wlen, int rlen)
    {
        lock (_ioLock)
        {
            if (wlen > 0)
                _cx.I2cWrite(_addr, wargs, wlen);

            if (rlen <= 0)
                return [];

            byte[] rout = new byte[rlen];
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < TimeoutMs)
            {
                _cx.I2cRead(_addr, rout, rlen);
                if ((rout[0] & 0x80) != 0)
                    break;
                Thread.Sleep(1);
            }

            if ((rout[0] & 0x40) != 0)
                throw new IOException($"Si2168 command error (status=0x{rout[0]:X2})");
            if ((rout[0] & 0x80) == 0)
                throw new TimeoutException("Si2168 command timed out waiting for CTS.");

            return rout;
        }
    }

    public void Attach()
    {
        ExecuteCmd([0xC0, 0x12, 0x00, 0x0C, 0x00, 0x0D, 0x16, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00], 13, 0);
        ExecuteCmd([0xC0, 0x06, 0x01, 0x0F, 0x00, 0x20, 0x20, 0x01], 8, 1);

        byte[] info = ExecuteCmd([0x02], 1, 13);
        int chipId = (info[1] << 24) | (info[2] << 16) | (info[3] << 8) | info[4];

        (_chip, _firmwareFile) = chipId switch
        {
            ('A' << 24) | (68 << 16) | ('2' << 8) | '0' => (Si2168ChipId.A20, "dvbdemodsi2168a2001fw"),
            ('A' << 24) | (68 << 16) | ('3' << 8) | '0' => (Si2168ChipId.A30, "dvbdemodsi2168a3001fw"),
            ('B' << 24) | (68 << 16) | ('4' << 8) | '0' => (Si2168ChipId.B40, "dvbdemodsi2168b4001fw"),
            ('D' << 24) | (68 << 16) | ('6' << 8) | '0' => (Si2168ChipId.D60, "dvbdemodsi2168d6001fw"),
            _ => throw new NotSupportedException($"Unsupported Si2168 chip revision: Si21{info[2]}-{(char)info[1]}{(char)info[3]}{(char)info[4]}")
        };

        _version = (info[1] << 24) | ((info[3] - '0') << 16) | ((info[4] - '0') << 8) | info[5];
    }

    public void Init(Si2157Tuner tuner)
    {
        _tuner = tuner;
        ExecuteCmd([0xC0, 0x12, 0x00, 0x0C, 0x00, 0x0D, 0x16, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00], 13, 0);

        if (_warm)
        {
            ExecuteCmd([0xC0, 0x06, 0x08, 0x0F, 0x00, 0x20, 0x21, 0x01], 8, 1);
            ExecuteCmd([0x85], 1, 1);
        }
        else
        {
            ExecuteCmd([0xC0, 0x06, 0x01, 0x0F, 0x00, 0x20, 0x20, 0x01], 8, 1);
            byte[] fw = EmbeddedFirmware.Load(_firmwareFile);

            if ((fw.Length % 17 == 0) && fw[0] > 5)
            {
                for (int off = 0; off < fw.Length; off += 17)
                {
                    int len = fw[off];
                    if (len > 16) throw new InvalidDataException("Si2168 firmware chunk exceeds max length.");
                    byte[] args = new byte[len];
                    Array.Copy(fw, off + 1, args, 0, len);
                    ExecuteCmd(args, len, 1);
                }
            }
            else if (fw.Length % 8 == 0)
            {
                byte[] args = new byte[8];
                for (int off = 0; off < fw.Length; off += 8)
                {
                    Array.Copy(fw, off, args, 0, 8);
                    ExecuteCmd(args, 8, 1);
                }
            }
            else
            {
                throw new InvalidDataException($"Invalid Si2168 firmware size: {fw.Length} bytes.");
            }

            ExecuteCmd([0x01, 0x01], 2, 1);
            byte[] fv = ExecuteCmd([0x11], 1, 10);
            _version = ((fv[9] + '@') << 24) | ((fv[6] - '0') << 16) | ((fv[7] - '0') << 8) | fv[8];
            FirmwareVersion = $"{(char)((_version >> 24) & 0xFF)} {(_version >> 16) & 0xFF}.{(_version >> 8) & 0xFF}.{_version & 0xFF}";

            byte tsCfg = (byte)(_tsMode | (_tsClockMode << 4) | (_tsClockGapped ? 0x40 : 0x00));
            ExecuteCmd([0x14, 0x00, 0x01, 0x10, tsCfg, 0x00], 6, 4);
            ExecuteCmd([0x14, 0x00, 0x0D, 0x10, 0xE8, 0x03], 6, 4); // 10 MHz TS clock
            _warm = true;
        }

        _tuner.Init();
        _active = true;
    }

    public void RunInOpenGate(Action action)
    {
        lock (_ioLock)
        {
            ExecuteCmd([0xC0, 0x0D, 0x01], 3, 0);
            try { action(); }
            finally { try { ExecuteCmd([0xC0, 0x0D, 0x00], 3, 0); } catch { } }
        }
    }

    public void SetParams(long freqHz, int bwHz, DeliverySystem sys)
    {
        lock (_ioLock)
        {
            if (!_active || _tuner == null) throw new InvalidOperationException("Si2168 not initialized.");
            _hasLockStatus = false;

            byte dsys = sys switch
            {
                DeliverySystem.DVBT => 0x20,
                DeliverySystem.DVBC => 0x30,
                DeliverySystem.DVBT2 => 0x70,
                _ => throw new NotSupportedException($"Unsupported Si2168 delivery system: {sys}")
            };

            byte bw = bwHz switch
            {
                <= 2_000_000 => 0x02,
                <= 5_000_000 => 0x05,
                <= 6_000_000 => 0x06,
                <= 7_000_000 => 0x07,
                <= 8_000_000 => 0x08,
                <= 9_000_000 => 0x09,
                <= 10_000_000 => 0x0A,
                _ => 0x0F
            };

            _tuner.SetParams(freqHz, bwHz, sys);

            ExecuteCmd([0x88, 0x02, 0x02, 0x02, 0x02], 5, 5);
            switch (sys)
            {
                case DeliverySystem.DVBT:
                    ExecuteCmd([0x89, 0x21, 0x06, 0x11, 0xFF, 0x98], 6, 3);
                    break;
                case DeliverySystem.DVBC:
                    ExecuteCmd([0x89, 0x21, 0x06, 0x11, 0x89, 0xF0], 6, 3);
                    break;
                case DeliverySystem.DVBT2:
                    ExecuteCmd([0x89, 0x21, 0x06, 0x11, 0x89, 0x20], 6, 3);
                    ExecuteCmd([0x52, (byte)(DvbT2StreamId & 0xFF), DvbT2StreamId == NoStreamIdFilter ? (byte)0 : (byte)1], 3, 1);
                    break;
            }

            ExecuteCmd([0x51, 0x03], 2, 12);
            ExecuteCmd([0x12, 0x08, 0x04], 3, 3);
            ExecuteCmd([0x14, 0x00, 0x0C, 0x10, 0x12, 0x00], 6, 4);
            ExecuteCmd([0x14, 0x00, 0x06, 0x10, 0x24, 0x00], 6, 4);
            ExecuteCmd([0x14, 0x00, 0x07, 0x10, 0x00, 0x24], 6, 4);
            ExecuteCmd([0x14, 0x00, 0x0A, 0x10, (byte)(dsys | bw), 0x00], 6, 4);

            if (sys == DeliverySystem.DVBC && DvbCSymbolRate > 0)
            {
                int srK = DvbCSymbolRate / 1000;
                ExecuteCmd([0x14, 0x00, 0x02, 0x11, (byte)(srK & 0xFF), (byte)((srK >> 8) & 0xFF)], 6, 4);
            }

            ExecuteCmd([0x14, 0x00, 0x0F, 0x10, 0x10, 0x00], 6, 4);
            ExecuteCmd([0x14, 0x00, 0x09, 0x10, 0xE3, (byte)(0x08 | (_tsClockInv ? 0x00 : 0x10))], 6, 4);

            byte tsClkLo = _tsClockInv ? (byte)0xD7 : (byte)0xCF;
            ExecuteCmd([0x14, 0x00, 0x08, 0x10, tsClkLo, 0x05], 6, 4);

            ExecuteCmd([0x14, 0x00, 0x01, 0x12, 0x00, 0x00], 6, 4);
            ExecuteCmd([0x14, 0x00, 0x01, 0x03, 0x0C, 0x00], 6, 4);
            ExecuteCmd([0x85], 1, 1);

            _deliverySystem = sys;
        }
    }

    public DvbTelemetry ReadTelemetry()
    {
        lock (_ioLock)
        {
            var t = new DvbTelemetry();
            if (!_active || _deliverySystem == null) return t;

            byte[] res = _deliverySystem switch
            {
                DeliverySystem.DVBT => ExecuteCmd([0xA0, 0x01], 2, 13),
                DeliverySystem.DVBC => ExecuteCmd([0x90, 0x01], 2, 9),
                DeliverySystem.DVBT2 => ExecuteCmd([0x50, 0x01], 2, 14),
                _ => []
            };
            if (res.Length < 4) return t;

            int lockBits = (res[2] >> 1) & 0x03;
            t.HasSignal = lockBits is 0x01 or 0x03;
            t.HasCarrier = t.HasSignal;
            t.HasViterbi = lockBits == 0x03;
            t.HasSync = lockBits == 0x03;
            t.HasLock = lockBits == 0x03;
            t.PllLocked = t.HasSignal;
            t.FsmStage = t.HasLock ? 11 : (t.HasSignal ? 10 : 0);

            // Si2168 reports CNR/SNR in quarter-dB units in byte 3
            if (t.HasSignal && res[3] > 0)
                t.SnrDb = Math.Round(res[3] / 4.0, 1);

            if (!_hasLockStatus && t.HasLock)
            {
                _cx.StreamingCtrl(true);
                _hasLockStatus = true;
            }

            if (t.HasSignal && _tuner != null)
            {
                try { t.RfStrengthPct = _tuner.ReadRfStrengthPercentage(); } catch { }
            }

            if (t.HasViterbi)
            {
                try
                {
                    byte[] berRes = ExecuteCmd([0x82, 0x00], 2, 3);
                    int exp = Math.Clamp(8 - berRes[1], 0, 8);
                    long bitErr = berRes[2];
                    for (int i = 0; i < exp; i++) bitErr *= 10;
                    t.Ber = (int)Math.Clamp((bitErr * 0xFFFFL) / 10_000_000L, 0, 0xFFFF);
                }
                catch { }
            }

            return t;
        }
    }

    public void Sleep()
    {
        _active = false;
        if (_version >= (('B' << 24) | (4 << 16) | 11))
            _warm = false;
        try { ExecuteCmd([0x13], 1, 0); } catch { }
    }
}
