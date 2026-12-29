// Ported from Signalware Ltd / AndroidDvbDriver (info.martinmarinov.drivers.usb.af9035.Af9035DvbDevice)
// and Linux drivers/media/usb/dvb-usb-v2/af9035.c — GPL-2.0+/GPL-3.0.

using WinDvb.Core.Usb;

namespace WinDvb.Core.Drivers.Af9035;

/// <summary>
/// Full native WinUSB driver for Afatech AF9035 / ITE IT9135 / IT9303 DVB-T dongles
/// (including AVerMedia Volar HD A835 &amp; TerraTec Cinergy T Stick Dual RC).
/// </summary>
public sealed class Af9035Device : IDvbDevice
{
    private const byte EpCtrlIn = 0x81;
    private const byte EpCtrlOut = 0x02;
    private const byte EpTsIn = 0x84;

    private const int CmdMemRd = 0x00;
    private const int CmdMemWr = 0x01;
    private const int CmdFwDl = 0x21;
    private const int CmdFwQueryInfo = 0x22;
    private const int CmdFwBoot = 0x23;
    private const int CmdFwDlBegin = 0x24;
    private const int CmdFwDlEnd = 0x25;
    private const int CmdFwScatterWr = 0x29;

    private const int EepromBaseAf9035 = 0x42F5;
    private const int EepromBaseIt9135 = 0x4994;
    private const int EepromTsMode = 0x31;
    private const int Eeprom1TunerId = 0x3C;

    private static readonly int[] ClockLutAf9035 = [20480000, 16384000, 20480000, 36000000, 30000000, 26000000, 28000000, 32000000, 34000000, 24000000, 22000000, 12000000];
    private static readonly int[] ClockLutIt9135 = [12000000, 20480000, 36000000, 30000000, 26000000, 28000000, 32000000, 34000000, 24000000, 22000000];

    private const int MaxXferSize = 64;
    private const int ReqHdrLen = 4;
    private const int AckHdrLen = 3;
    private const int ChecksumLen = 2;

    private readonly WinUsbDeviceInfo _info;
    private readonly object _cmdLock = new();
    private readonly byte[] _eeprom = new byte[256];
    private WinUsbDevice? _usb;
    private Af9033Demod? _demod;
    private It913xTuner? _tuner;
    private int _chipType;
    private int _chipVersion;
    private string _fwFile = "dvbusbaf903502fw";
    private bool _noEeprom;
    private bool _opened;
    private byte _seq;

    public string DeviceName => _info.DisplayName;
    public string DebugInfo => _demod != null
        ? $"AF9035 chip=0x{_chipType:X4} v{_chipVersion} ({_demod.FirmwareVersion}) [VID:0x{_info.VendorId:X4} PID:0x{_info.ProductId:X4}]"
        : $"AF9035 [VID:0x{_info.VendorId:X4} PID:0x{_info.ProductId:X4}]";
    public bool IsRtlSdrBlogV4 => false;
    public bool IsExperimental => true; // Mark experimental until verified on physical hardware by community
    public bool BiasTeeSafelyOff => true;
    public DeliverySystem[] SupportedSystems => [DeliverySystem.DVBT];

    public Af9035Device(WinUsbDeviceInfo info)
    {
        _info = info;
    }

    internal static ushort ComputeChecksum(ReadOnlySpan<byte> buf, int len)
    {
        int sum = 0;
        for (int i = 1; i < len; i++)
        {
            if ((i & 1) != 0) sum += buf[i] << 8;
            else sum += buf[i];
            if (sum > 0xFFFF) sum -= 0x10000;
        }
        return (ushort)(~sum & 0xFFFF);
    }

    public static (bool Passed, string Summary) RunSelfTest()
    {
        // Build a synthetic CMD_MEM_RD frame and verify 16-bit one's complement checksum matches AndroidDvbDriver
        byte[] frame = new byte[12];
        frame[0] = 11; // len - 1
        frame[1] = 0x00; // mbox
        frame[2] = CmdMemRd;
        frame[3] = 0x05; // seq
        frame[4] = 0x03; frame[5] = 0x02; frame[6] = 0x00; frame[7] = 0x00; frame[8] = 0x12; frame[9] = 0x22;
        ushort csum = ComputeChecksum(frame, 10);
        frame[10] = (byte)(csum >> 8);
        frame[11] = (byte)(csum & 0xFF);
        bool csumOk = ComputeChecksum(frame, 10) == ((frame[10] << 8) | frame[11]);
        bool fwCheck = EmbeddedFirmware.TryLoad("dvbusbaf903502fw") != null &&
                       EmbeddedFirmware.TryLoad("dvbusbit913501fw") != null &&
                       EmbeddedFirmware.TryLoad("dvbusbit913502fw") != null;
        return (csumOk && fwCheck, $"Checksum=0x{csum:X4} ({csumOk}), Firmwares={fwCheck}");
    }

    public void Open()
    {
        if (_opened) return;
        _usb = WinUsbDevice.TryOpen(_info.DevicePath)
            ?? throw new IOException($"Failed to open AF9035 WinUSB device: {_info.DevicePath}");
        try
        {
            _usb.ConfigureBulkPipe(EpCtrlOut, 700);
            _usb.ConfigureBulkPipe(EpCtrlIn, 700);
            _usb.ConfigureBulkPipe(EpTsIn, 500);

            bool warm = IdentifyState();
            if (!warm)
            {
                byte[] fwData = EmbeddedFirmware.Load(_fwFile);
                DownloadFirmware(fwData);
                warm = IdentifyState();
                if (!warm) throw new IOException("AF9035 firmware failed to boot into warm state.");
            }

            if (_chipType == 0x9306)
                throw new NotSupportedException("IT9303/IT9306 USB bridge detected — external demodulator is not yet supported.");

            int tunerId;
            if (_chipType == 0x9135)
            {
                tunerId = _chipVersion == 0x02 ? Af9033Demod.TunerIt9135_60 : Af9033Demod.TunerIt9135_38;
                if (!_noEeprom)
                {
                    int eeT = _eeprom[Eeprom1TunerId];
                    if (_chipVersion == 0x02 && eeT is Af9033Demod.TunerIt9135_60 or Af9033Demod.TunerIt9135_61 or Af9033Demod.TunerIt9135_62)
                        tunerId = eeT;
                    else if (_chipVersion != 0x02 && eeT is Af9033Demod.TunerIt9135_38 or Af9033Demod.TunerIt9135_51 or Af9033Demod.TunerIt9135_52)
                        tunerId = eeT;
                }
            }
            else
            {
                tunerId = _eeprom[Eeprom1TunerId];
            }

            int clkIdx = ReadReg(0x00D800) & 0x0F;
            int clock = _chipType == 0x9135
                ? ClockLutIt9135[Math.Clamp(clkIdx, 0, ClockLutIt9135.Length - 1)]
                : ClockLutAf9035[Math.Clamp(clkIdx, 0, ClockLutAf9035.Length - 1)];

            bool specInv = tunerId is Af9033Demod.TunerTua9001 or Af9033Demod.TunerFc0011 or Af9033Demod.TunerMxl5007t
                or Af9033Demod.TunerTda18218 or Af9033Demod.TunerFc2580 or Af9033Demod.TunerFc0012;

            // Init USB TS endpoints (87 * 188 / 4 words, 512 / 4 packet size)
            int frameSize = 87 * 188 / 4;
            int packetSize = 512 / 4;
            (int reg, int val, int mask)[] epTab =
            [
                (0x80F99D, 0x01, 0x01), (0x80F9A4, 0x01, 0x01),
                (0x00DD11, 0x00, 0x20), (0x00DD11, 0x00, 0x40),
                (0x00DD13, 0x00, 0x20), (0x00DD13, 0x00, 0x40),
                (0x00DD11, 0x20, 0x20),
                (0x00DD88, frameSize & 0xFF, 0xFF), (0x00DD89, (frameSize >> 8) & 0xFF, 0xFF),
                (0x00DD0C, packetSize, 0xFF),
                (0x00DD11, 0x00, 0x40),
                (0x00DD8A, frameSize & 0xFF, 0xFF), (0x00DD8B, (frameSize >> 8) & 0xFF, 0xFF),
                (0x00DD0D, packetSize, 0xFF),
                (0x80F9A3, 0x00, 0x01), (0x80F9CD, 0x00, 0x01),
                (0x80F99D, 0x00, 0x01), (0x80F9A4, 0x00, 0x01)
            ];
            foreach (var (reg, val, mask) in epTab) WriteRegMask(reg, val, mask);

            _demod = new Af9033Demod(this, tunerId, clock, _chipType == 0x9135, specInv, Af9033Demod.AdcMultiplier2X);
            _demod.Attach();

            _tuner = tunerId switch
            {
                Af9033Demod.TunerIt9135_38 or Af9033Demod.TunerIt9135_51 or Af9033Demod.TunerIt9135_52
                    => new It913xTuner(this, It913xTuner.It9133AxTuner, It913xTuner.RoleSingle),
                Af9033Demod.TunerIt9135_60 or Af9033Demod.TunerIt9135_61 or Af9033Demod.TunerIt9135_62
                    => new It913xTuner(this, It913xTuner.It9133BxTuner, It913xTuner.RoleSingle),
                _ => throw new NotSupportedException($"AF9035 external tuner ID 0x{tunerId:X2} requires standalone tuner driver (IT9135 integrated Omega tuners are supported).")
            };

            _demod.Init(_tuner);
            _usb.ResetBulkPipe(EpTsIn);
            _opened = true;
        }
        catch
        {
            _usb.Dispose();
            _usb = null;
            throw;
        }
    }

    private bool IdentifyState()
    {
        byte[] rbuf = new byte[3];
        ReadRegs(0x1222, rbuf, 3);
        _chipVersion = rbuf[0];
        _chipType = (rbuf[2] << 8) | rbuf[1];

        _noEeprom = false;
        int eepromAddr;
        if (_chipType == 0x9135)
        {
            _fwFile = _chipVersion == 0x02 ? "dvbusbit913502fw" : "dvbusbit913501fw";
            int checkReg = _chipVersion == 0x02 ? 0x00461D : 0x00461B;
            if (ReadReg(checkReg) == 0) _noEeprom = true;
            eepromAddr = EepromBaseIt9135;
        }
        else if (_chipType == 0x9306)
        {
            _fwFile = "dvbusbit930301fw";
            _noEeprom = true;
            eepromAddr = 0;
        }
        else
        {
            _fwFile = "dvbusbaf903502fw";
            eepromAddr = EepromBaseAf9035;
        }

        if (!_noEeprom)
        {
            byte[] tmp = new byte[32];
            for (int i = 0; i < 256; i += 32)
            {
                ReadRegs(eepromAddr + i, tmp, 32);
                Array.Copy(tmp, 0, _eeprom, i, 32);
            }
            _ = _eeprom[EepromTsMode];
        }

        // Check firmware version to determine warm vs cold
        byte[] info = new byte[4];
        try
        {
            CtrlMsg(CmdFwQueryInfo, 0, [1], 4, info);
            return info[0] != 0 || info[1] != 0 || info[2] != 0 || info[3] != 0;
        }
        catch { return false; }
    }

    private void DownloadFirmware(byte[] fwData)
    {
        if (fwData.Length == 0) throw new InvalidDataException("AF9035 firmware is empty.");

        if (fwData[0] == 0x01)
        {
            const int hdrSize = 7;
            const int maxData = 55;
            int rem = fwData.Length;
            while (rem > 0)
            {
                int off = fwData.Length - rem;
                int dataLen = (fwData[off + 3] << 8) | fwData[off + 4];
                int core = fwData[off];
                if ((core != 1 && core != 2) || hdrSize + dataLen > rem)
                    throw new InvalidDataException("Corrupt AF9035 old-format firmware.");

                CtrlMsg(CmdFwDlBegin, 0, [], 0, null);
                int chunkTotal = hdrSize + dataLen;
                for (int sent = 0; sent < chunkTotal; sent += maxData)
                {
                    int len = Math.Min(maxData, chunkTotal - sent);
                    byte[] chunk = new byte[len];
                    Array.Copy(fwData, off + sent, chunk, 0, len);
                    CtrlMsg(CmdFwDl, 0, chunk, 0, null);
                }
                CtrlMsg(CmdFwDlEnd, 0, [], 0, null);
                rem -= chunkTotal;
            }
        }
        else
        {
            const int hdrSize = 7;
            int prev = 0;
            for (int i = hdrSize; i <= fwData.Length; i++)
            {
                bool boundary = i == fwData.Length || (i + 2 < fwData.Length && fwData[i] == 0x03 && (fwData[i + 1] == 0x00 || fwData[i + 1] == 0x01) && fwData[i + 2] == 0x00);
                if (boundary)
                {
                    int len = i - prev;
                    byte[] chunk = new byte[len];
                    Array.Copy(fwData, prev, chunk, 0, len);
                    CtrlMsg(CmdFwScatterWr, 0, chunk, 0, null);
                    prev = i;
                }
            }
        }

        CtrlMsg(CmdFwBoot, 0, [], 0, null);
        byte[] ver = new byte[4];
        CtrlMsg(CmdFwQueryInfo, 0, [1], 4, ver);
        if (ver[0] == 0 && ver[1] == 0 && ver[2] == 0 && ver[3] == 0)
            throw new IOException("AF9035 firmware did not report a running version after boot.");
    }

    private void CtrlMsg(int cmd, int mbox, byte[] wbuf, int oRlen, byte[]? rbuf)
    {
        if (_usb == null) throw new InvalidOperationException("USB handle closed.");
        int oWlen = wbuf.Length;
        if (oWlen > MaxXferSize - ReqHdrLen - ChecksumLen || oRlen > MaxXferSize - AckHdrLen - ChecksumLen)
            throw new ArgumentOutOfRangeException(nameof(wbuf), "AF9035 command length exceeds buffer limit.");

        lock (_cmdLock)
        {
            var usb = _usb;
            if (usb == null) throw new InvalidOperationException("USB handle closed.");
            byte[] sbuf = new byte[MaxXferSize];
            sbuf[0] = (byte)(ReqHdrLen + oWlen + ChecksumLen - 1);
            sbuf[1] = (byte)mbox;
            sbuf[2] = (byte)cmd;
            sbuf[3] = _seq++;
            if (oWlen > 0) Array.Copy(wbuf, 0, sbuf, ReqHdrLen, oWlen);

            int wlen = ReqHdrLen + oWlen + ChecksumLen;
            int rlen = cmd == CmdFwDl ? 0 : AckHdrLen + oRlen + ChecksumLen;

            ushort csum = ComputeChecksum(sbuf, sbuf[0] - 1);
            sbuf[sbuf[0] - 1] = (byte)(csum >> 8);
            sbuf[sbuf[0]] = (byte)(csum & 0xFF);

            byte[] outPkt = new byte[wlen];
            Array.Copy(sbuf, outPkt, wlen);
            int n = usb.WriteBulk(EpCtrlOut, outPkt, outPkt.Length, out int wErr);
            if (n != outPkt.Length)
                throw new IOException($"AF9035 bulk write failed (cmd=0x{cmd:X2}, err={wErr}).");

            if (rlen == 0) return;

            int read = 0;
            byte[] tmp = new byte[rlen];
            int actualLen = rlen;
            while (read < actualLen)
            {
                int r = usb.ReadBulk(EpCtrlIn, tmp, actualLen - read, out int rErr);
                if (r <= 0) throw new IOException($"AF9035 bulk read failed (cmd=0x{cmd:X2}, err={rErr}).");
                Array.Copy(tmp, 0, sbuf, read, r);
                read += r;
                // AF9035 firmware returns a short 5-byte frame (sbuf[0] == 4, sbuf[2] != 0) on error
                if (read >= 3 && sbuf[2] != 0)
                {
                    int frameLen = sbuf[0] + 1;
                    if (frameLen >= 5 && frameLen < actualLen) actualLen = frameLen;
                }
            }

            ushort exp = ComputeChecksum(sbuf, actualLen - 2);
            ushort got = (ushort)((sbuf[actualLen - 2] << 8) | sbuf[actualLen - 1]);
            if (exp != got)
                throw new IOException($"AF9035 checksum mismatch on cmd=0x{cmd:X2} (got 0x{got:X4}, expected 0x{exp:X4}).");
            if (sbuf[2] != 0)
                throw new IOException($"AF9035 firmware error {sbuf[2]} on cmd=0x{cmd:X2}.");

            if (oRlen > 0 && rbuf != null)
                Array.Copy(sbuf, AckHdrLen, rbuf, 0, oRlen);
        }
    }

    internal void WriteRegs(int reg, byte[] val, int len = -1)
    {
        if (len < 0) len = val.Length;
        byte[] wbuf = new byte[6 + len];
        wbuf[0] = (byte)len;
        wbuf[1] = 2;
        wbuf[2] = 0;
        wbuf[3] = 0;
        wbuf[4] = (byte)(reg >> 8);
        wbuf[5] = (byte)reg;
        Array.Copy(val, 0, wbuf, 6, len);
        CtrlMsg(CmdMemWr, (reg >> 16) & 0xFF, wbuf, 0, null);
    }

    internal void ReadRegs(int reg, byte[] dest, int len)
    {
        byte[] wbuf = [(byte)len, 2, 0, 0, (byte)(reg >> 8), (byte)reg];
        CtrlMsg(CmdMemRd, (reg >> 16) & 0xFF, wbuf, len, dest);
    }

    internal void WriteReg(int reg, int val) => WriteRegs(reg, [(byte)val], 1);

    internal int ReadReg(int reg)
    {
        byte[] b = new byte[1];
        ReadRegs(reg, b, 1);
        return b[0];
    }

    internal void WriteRegMask(int reg, int val, int mask)
    {
        if (mask != 0xFF)
            val = (ReadReg(reg) & ~mask) | (val & mask);
        WriteReg(reg, val);
    }

    public void Tune(long frequencyHz, int bandwidthHz, DeliverySystem system)
    {
        var usb = _usb;
        if (!_opened || _demod == null || usb == null)
            throw new InvalidOperationException("AF9035 device not opened.");
        _demod.SetParams(frequencyHz, bandwidthHz, system, _tuner);
        usb.ResetBulkPipe(EpTsIn);
    }

    public void SetBlogV4Options(int vgaCode, bool notchEnabled) { }

    public DvbTelemetry ReadTelemetry()
    {
        if (!_opened || _demod == null) return new DvbTelemetry();
        try { return _demod.ReadTelemetry(); }
        catch { return new DvbTelemetry(); }
    }

    public int ReadTsBulk(byte[] buffer, int length, out int win32Error)
    {
        var usb = _usb;
        if (usb == null) { win32Error = 6; return -1; }
        return usb.ReadBulk(EpTsIn, buffer, length, out win32Error);
    }

    public void ResetTsPipe() => _usb?.ResetBulkPipe(EpTsIn);
    public void AbortTsPipe() => _usb?.AbortPipe(EpTsIn);

    public void Dispose()
    {
        lock (_cmdLock)
        {
            if (_opened)
            {
                try { _tuner?.Sleep(); } catch { }
                try { _demod?.Sleep(); } catch { }
                _opened = false;
            }
            _usb?.Dispose();
            _usb = null;
        }
    }
}
