// Ported from Signalware Ltd / AndroidDvbDriver (info.martinmarinov.drivers.usb.cxusb.*)
// and Linux drivers/media/usb/dvb-usb/cxusb.c — GPL-2.0+/GPL-3.0.

using WinDvb.Core.Usb;

namespace WinDvb.Core.Drivers.CxUsb;

/// <summary>
/// Full native WinUSB driver for Conexant CXUSB / MyGica / Geniatech T230, T230C, T230C2 &amp; PT362
/// DVB-T / DVB-T2 / DVB-C dongles (Si2168 demod + Si2157/Si2141 tuner).
/// </summary>
public sealed class CxUsbDevice : IDvbDevice
{
    private const byte EpCtrlOut = 0x01;
    private const byte EpCtrlIn = 0x81;
    private const byte EpTsIn = 0x82;

    private const byte CmdI2cWrite = 0x08;
    private const byte CmdI2cRead = 0x09;
    private const byte CmdPowerOff = 0xDC;
    private const byte CmdPowerOn = 0xDE;
    private const byte CmdStreamingOn = 0x36;
    private const byte CmdStreamingOff = 0x37;
    private const byte CmdDigital = 0x51;

    private const int MaxXferSize = 80;

    private readonly WinUsbDeviceInfo _info;
    private readonly object _cmdLock = new();
    private WinUsbDevice? _usb;
    private Si2168Demod? _demod;
    private Si2157Tuner? _tuner;
    private bool _opened;

    public string DeviceName => _info.DisplayName;
    public string DebugInfo => _demod != null && _tuner != null
        ? $"CXUSB {_demod.ChipLabel} (FW {_demod.FirmwareVersion}) + {_tuner.ChipLabel} [VID:0x{_info.VendorId:X4} PID:0x{_info.ProductId:X4}]"
        : $"CXUSB [VID:0x{_info.VendorId:X4} PID:0x{_info.ProductId:X4}]";
    public bool IsRtlSdrBlogV4 => false;
    public bool IsExperimental => false;
    public bool BiasTeeSafelyOff => true;
    public DeliverySystem[] SupportedSystems => [DeliverySystem.DVBT, DeliverySystem.DVBT2, DeliverySystem.DVBC];

    public CxUsbDevice(WinUsbDeviceInfo info)
    {
        _info = info;
    }

    public void Open()
    {
        if (_opened) return;
        _usb = WinUsbDevice.TryOpen(_info.DevicePath)
            ?? throw new IOException($"Failed to open CXUSB WinUSB device: {_info.DevicePath}");
        try
        {
            _usb.ConfigureBulkPipe(EpCtrlOut, 700);
            _usb.ConfigureBulkPipe(EpCtrlIn, 700);
            _usb.ConfigureBulkPipe(EpTsIn, 500);

            bool isOriginalT230 = _info.ProductId == 0xC688;
            int clkMode = isOriginalT230 ? Si2168Demod.TsClkAutoFixed : Si2168Demod.TsClkAutoAdapt;
            bool ifPort = isOriginalT230;
            Si2157ChipType tunerType = isOriginalT230 ? Si2157ChipType.Si2157 : Si2157ChipType.Si2141;

            PowerControl(true);
            _demod = new Si2168Demod(this, 0x64, Si2168Demod.TsParallel, true, clkMode, false);
            _tuner = new Si2157Tuner(this, _demod, 0x60, ifPort, tunerType);

            _demod.Attach();
            _tuner.Attach();
            _demod.Init(_tuner);
            StreamingCtrl(true);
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

    private void PowerControl(bool on)
    {
        CtrlMsg(on ? CmdPowerOn : CmdPowerOff, [0x00], 1, null, 0);
        if (!on) return;
        Thread.Sleep(128);
        CtrlMsg(CmdDigital, [], 0, new byte[1], 1);
        Thread.Sleep(100);
    }

    internal void StreamingCtrl(bool on)
    {
        if (on)
            CtrlMsg(CmdStreamingOn, [0x03, 0x00], 2, null, 0);
        else
            CtrlMsg(CmdStreamingOff, [], 0, null, 0);
    }

    internal void CtrlMsg(byte cmd, byte[] wbuf, int wlen, byte[]? rbuf, int rlen)
    {
        if (_usb == null) throw new InvalidOperationException("USB handle closed.");
        if (1 + wlen > MaxXferSize || rlen > MaxXferSize)
            throw new ArgumentOutOfRangeException(nameof(wlen), "CXUSB command exceeds MAX_XFER_SIZE.");

        lock (_cmdLock)
        {
            var usb = _usb;
            if (usb == null) throw new InvalidOperationException("USB handle closed.");
            byte[] outBuf = new byte[1 + wlen];
            outBuf[0] = cmd;
            if (wlen > 0) Array.Copy(wbuf, 0, outBuf, 1, wlen);

            int written = 0;
            while (written < outBuf.Length)
            {
                byte[] chunk = written == 0 ? outBuf : outBuf[written..];
                int n = usb.WriteBulk(EpCtrlOut, chunk, chunk.Length, out int wErr);
                if (n <= 0) throw new IOException($"CXUSB bulk write failed (cmd=0x{cmd:X2}, err={wErr}).");
                written += n;
            }

            if (rbuf != null && rlen > 0)
            {
                int read = 0;
                byte[] tmp = new byte[rlen];
                while (read < rlen)
                {
                    int n = usb.ReadBulk(EpCtrlIn, tmp, rlen - read, out int rErr);
                    if (n <= 0) throw new IOException($"CXUSB bulk read failed (cmd=0x{cmd:X2}, err={rErr}).");
                    Array.Copy(tmp, 0, rbuf, read, n);
                    read += n;
                }
            }
        }
    }

    internal void I2cWrite(byte addr7, byte[] data, int len)
    {
        byte[] obuf = new byte[2 + len];
        obuf[0] = addr7;
        obuf[1] = (byte)len;
        if (len > 0) Array.Copy(data, 0, obuf, 2, len);
        CtrlMsg(CmdI2cWrite, obuf, obuf.Length, new byte[1], 1);
    }

    internal void I2cRead(byte addr7, byte[] dest, int len)
    {
        byte[] obuf = [0x00, (byte)len, addr7];
        byte[] ibuf = new byte[1 + len];
        CtrlMsg(CmdI2cRead, obuf, 3, ibuf, ibuf.Length);
        Array.Copy(ibuf, 1, dest, 0, len);
    }

    public void Tune(long frequencyHz, int bandwidthHz, DeliverySystem system)
    {
        var usb = _usb;
        if (!_opened || _demod == null || usb == null)
            throw new InvalidOperationException("CXUSB device not opened.");

        _demod.SetParams(frequencyHz, bandwidthHz, system);
        StreamingCtrl(true);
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
        // Call Sleep/PowerControl BEFORE locking _cmdLock to prevent AB-BA deadlock with Si2168Demod._ioLock!
        if (_opened)
        {
            _opened = false;
            try { StreamingCtrl(false); } catch { }
            try { _tuner?.Sleep(); } catch { }
            try { _demod?.Sleep(); } catch { }
            try { PowerControl(false); } catch { }
        }
        lock (_cmdLock)
        {
            _usb?.Dispose();
            _usb = null;
        }
    }
}
