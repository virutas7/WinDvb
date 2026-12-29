// Ported from Signalware Ltd / AndroidDvbDriver (info.martinmarinov.drivers.usb.silabs.Si2157)
// and Linux drivers/media/tuners/si2157.c — GPL-2.0+/GPL-3.0.

using System.Diagnostics;

namespace WinDvb.Core.Drivers.CxUsb;

public enum Si2157ChipType
{
    Si2157,
    Si2146,
    Si2141
}

public sealed class Si2157Tuner
{
    private const int TimeoutMs = 500;
    private const int ArgLen = 30;
    private const bool Inversion = false;

    private const int Si2158A20 = ('A' << 24) | (58 << 16) | ('2' << 8) | '0';
    private const int Si2148A20 = ('A' << 24) | (48 << 16) | ('2' << 8) | '0';
    private const int Si2157A30 = ('A' << 24) | (57 << 16) | ('3' << 8) | '0';
    private const int Si2147A30 = ('A' << 24) | (47 << 16) | ('3' << 8) | '0';
    private const int Si2146A10 = ('A' << 24) | (46 << 16) | ('1' << 8) | '0';
    private const int Si2141A10 = ('A' << 24) | (41 << 16) | ('1' << 8) | '0';

    private readonly CxUsbDevice _cx;
    private readonly Si2168Demod _demod;
    private readonly byte _addr;
    private readonly bool _ifPort;
    private readonly Si2157ChipType _chipType;

    private int _ifFreqHz = 5_000_000;
    private bool _active;

    public string ChipLabel => _chipType.ToString();

    public Si2157Tuner(CxUsbDevice cx, Si2168Demod demod, byte addr, bool ifPort, Si2157ChipType chipType)
    {
        _cx = cx;
        _demod = demod;
        _addr = addr;
        _ifPort = ifPort;
        _chipType = chipType;
    }

    private byte[] ExecuteCmd(byte[] wargs, int wlen, int rlen)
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
            Thread.Sleep(2);
        }

        if ((rout[0] & 0x40) != 0)
            throw new IOException($"Si2157 tuner command error (status=0x{rout[0]:X2}).");
        if ((rout[0] & 0x80) == 0)
            throw new TimeoutException("Si2157 tuner command timed out waiting for CTS.");

        return rout;
    }

    public void Attach()
    {
        _demod.RunInOpenGate(() => ExecuteCmd([], 0, 1));
    }

    public void Init()
    {
        _demod.RunInOpenGate(() =>
        {
            byte[] res = ExecuteCmd([0x15, 0x00, 0x06, 0x07], 4, 4);
            int ifFreqKhz = res[2] | (res[3] << 8);

            if (ifFreqKhz != _ifFreqHz / 1000)
            {
                if (_chipType == Si2157ChipType.Si2146)
                    ExecuteCmd([0xC0, 0x05, 0x01, 0x00, 0x00, 0x0B, 0x00, 0x00, 0x01], 9, 1);
                else if (_chipType == Si2157ChipType.Si2141)
                    ExecuteCmd([0xC0, 0x00, 0x0D, 0x0E, 0x00, 0x01, 0x01, 0x01, 0x01, 0x03], 10, 1);
                else
                    ExecuteCmd([0xC0, 0x00, 0x0C, 0x00, 0x00, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x02, 0x00, 0x00, 0x01], 15, 1);

                if (_chipType == Si2157ChipType.Si2141)
                    ExecuteCmd([0xC0, 0x08, 0x01, 0x02, 0x00, 0x00, 0x01], 7, 1);

                res = ExecuteCmd([0x02], 1, 13);
                int chipId = (res[1] << 24) | (res[2] << 16) | (res[3] << 8) | res[4];

                string? fwFile = chipId switch
                {
                    Si2158A20 or Si2148A20 => "dvbtunersi2158a2001fw",
                    Si2141A10 => "dvbtunersi2141a1001fw",
                    Si2157A30 or Si2147A30 or Si2146A10 => null,
                    _ => throw new NotSupportedException($"Unsupported Si2157/2141 tuner revision: Si21{res[2]}-{(char)res[1]}{(char)res[3]}{(char)res[4]}")
                };

                if (fwFile != null)
                    LoadFirmware(fwFile);

                ExecuteCmd([0x01, 0x01], 2, 1);
                ExecuteCmd([0x11], 1, 10);
            }

            _active = true;
        });
    }

    private void LoadFirmware(string fileName)
    {
        byte[] fw = EmbeddedFirmware.Load(fileName);
        if (fw.Length % 17 != 0)
            throw new InvalidDataException($"Invalid Si2157 firmware size: {fw.Length} bytes.");

        for (int off = 0; off < fw.Length; off += 17)
        {
            int len = fw[off];
            if (len > 16)
                throw new InvalidDataException("Si2157 firmware chunk exceeds max length.");
            byte[] args = new byte[len];
            Array.Copy(fw, off + 1, args, 0, len);
            ExecuteCmd(args, len, 1);
        }
    }

    public void SetParams(long frequencyHz, int bwHz, DeliverySystem sys)
    {
        if (!_active) throw new InvalidOperationException("Si2157 not initialized.");

        _demod.RunInOpenGate(() =>
        {
            byte bw = bwHz switch
            {
                <= 6_000_000 => 0x06,
                <= 7_000_000 => 0x07,
                <= 8_000_000 => 0x08,
                _ => 0x0F
            };

            byte dsys = sys switch
            {
                DeliverySystem.DVBT or DeliverySystem.DVBT2 => 0x20,
                DeliverySystem.DVBC => 0x30,
                _ => throw new NotSupportedException($"Unsupported delivery system: {sys}")
            };

            ExecuteCmd([0x14, 0x00, 0x03, 0x07, (byte)(dsys | bw), Inversion ? (byte)0x01 : (byte)0x00], 6, 4);
            ExecuteCmd([0x14, 0x00, 0x02, 0x07, _ifPort ? (byte)1 : (byte)0, _chipType == Si2157ChipType.Si2146 ? (byte)1 : (byte)0], 6, 4);
            ExecuteCmd([0x14, 0x00, 0x07, 0x07, 0x94, sys == DeliverySystem.DVBC ? (byte)0x2B : (byte)0x20], 6, 4);

            int ifKhz = _ifFreqHz / 1000;
            ExecuteCmd([0x14, 0x00, 0x06, 0x07, (byte)(ifKhz & 0xFF), (byte)((ifKhz >> 8) & 0xFF)], 6, 4);

            uint f = (uint)frequencyHz;
            ExecuteCmd([0x41, 0x00, 0x00, 0x00, (byte)(f & 0xFF), (byte)((f >> 8) & 0xFF), (byte)((f >> 16) & 0xFF), (byte)((f >> 24) & 0xFF)], 8, 1);
        });
    }

    public int ReadRfStrengthPercentage()
    {
        if (!_active) return 0;
        int pct = 0;
        _demod.RunInOpenGate(() =>
        {
            byte[] res = ExecuteCmd([0x42, 0x00], 2, 12);
            int raw = res[3] - 40;
            pct = Math.Clamp(raw, 10, 100);
        });
        return pct;
    }

    public void Sleep()
    {
        _active = false;
        try { _demod.RunInOpenGate(() => ExecuteCmd([0x16, 0x00], 2, 1)); } catch { }
    }
}
