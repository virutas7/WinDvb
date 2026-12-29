// Ported from Adri's local Hauppauge HVR-900H Studio (hauppauge-sdr-tv-radio)
// — GPL-2.0+/GPL-3.0. Uses libusbK.dll to avoid Windows WinUSB Code 10 on TM6010.

using WinDvb.Core.Usb;

namespace WinDvb.Core.Drivers.Tm6010;

/// <summary>
/// Full native WinDvb driver for Trident TM6010 + Xceive XC3028L + Zarlink ZL10353 dongles
/// (Hauppauge WinTV-HVR-900H). Supports DVB-T digital TV, Analog Color TV (PAL/SECAM/NTSC,
/// Composite/S-Video), and Hardware FM Radio over libusbK.
/// </summary>
public sealed class HauppaugeTm6010Device : IDvbDevice
{
    private readonly WinUsbDeviceInfo _info;
    private readonly object _ioLock = new();
    private LibUsbKDevice? _usb;
    private Tm6010Controller? _tm;
    private Xc3028Tuner? _tuner;
    private Zl10353Demod? _demod;
    private volatile bool _opened;

    public LibUsbKDevice? Usb => _usb;
    public Tm6010Controller? Controller => _tm;
    public Xc3028Tuner? Tuner => _tuner;
    public Zl10353Demod? Demod => _demod;

    public string DeviceName => _info.DisplayName;
    public string DebugInfo => _tm != null && _tuner != null
        ? $"TM6010 (0x{_tm.ChipVersion & 0xFF:X2}) + XC3028L ({_tuner.FirmwareName}) + ZL10353 (0x{_demod?.ChipId ?? 0:X2}) [VID:0x{_info.VendorId:X4} PID:0x{_info.ProductId:X4}]"
        : $"TM6010 [VID:0x{_info.VendorId:X4} PID:0x{_info.ProductId:X4}]";
    public bool IsRtlSdrBlogV4 => false;
    public bool IsExperimental => false;
    public bool BiasTeeSafelyOff => true;
    public DeliverySystem[] SupportedSystems => [DeliverySystem.DVBT];

    public HauppaugeTm6010Device(WinUsbDeviceInfo info)
    {
        _info = info;
    }

    public void Open()
    {
        if (_opened) return;
        _usb = new LibUsbKDevice();
        try
        {
            if (!_usb.OpenByVidPid(_info.VendorId, _info.ProductId, out string? err))
                throw new IOException(err ?? $"Failed to open TM6010 device {_info.VendorId:X4}:{_info.ProductId:X4} via libusbK.");

            _tm = new Tm6010Controller(_usb);
            if (!_tm.Initialize())
                throw new IOException("Failed to initialize TM6010 bridge chip.");

            _tuner = new Xc3028Tuner(_tm);
            if (!_tuner.LoadDefaultFirmware())
                throw new FileNotFoundException("XC3028/XC3028L firmware not found in embedded resources or AppData\\WinDvb\\firmware.");

            _demod = new Zl10353Demod(_tm, _tuner);
            _demod.ProbeAndInit();
            _opened = true;
        }
        catch
        {
            _usb.Dispose();
            _usb = null;
            throw;
        }
    }

    public void EnsureDigitalMode()
    {
        lock (_ioLock)
        {
            if (!_opened || _tm == null || _demod == null) return;
            if (!_tm.IsDigitalMode)
            {
                _tm.InitDigitalMode();
                _demod.ProbeAndInit();
                var usb = _usb;
                var ep = usb?.BulkInEndpoint;
                if (usb != null && ep != null)
                {
                    usb.SetAltSetting(ep.AltSetting);
                    usb.ConfigureBulkPipe(ep.PipeId, 500);
                }
            }
        }
    }

    public void Tune(long frequencyHz, int bandwidthHz, DeliverySystem system)
    {
        lock (_ioLock)
        {
            var usb = _usb;
            if (!_opened || _tm == null || _demod == null || usb == null)
                throw new InvalidOperationException("TM6010 device not opened.");
            if (system != DeliverySystem.DVBT)
                throw new NotSupportedException("TM6010 / ZL10353 digital demodulator supports DVB-T only.");

            EnsureDigitalMode();
            if (!_demod.Tune((uint)frequencyHz, (uint)bandwidthHz))
                throw new IOException($"XC3028L / ZL10353 failed to tune to {frequencyHz / 1_000_000.0:F2} MHz.");

            var ep = usb.BulkInEndpoint;
            if (ep != null) usb.ResetBulkPipe(ep.PipeId);
        }
    }

    public void SetBlogV4Options(int vgaCode, bool notchEnabled) { }

    public DvbTelemetry ReadTelemetry()
    {
        if (!_opened || _demod == null || _tm == null || !_tm.IsDigitalMode)
            return new DvbTelemetry();
        try { return _demod.ReadTelemetry(); }
        catch { return new DvbTelemetry(); }
    }

    public int ReadTsBulk(byte[] buffer, int length, out int win32Error)
    {
        var usb = _usb;
        var ep = usb?.BulkInEndpoint;
        if (usb == null || ep == null) { win32Error = 6; return -1; }
        return usb.ReadBulk(ep.PipeId, buffer, length, out win32Error);
    }

    public void ResetTsPipe()
    {
        var usb = _usb;
        var ep = usb?.BulkInEndpoint;
        if (usb != null && ep != null) usb.ResetBulkPipe(ep.PipeId);
    }

    public void AbortTsPipe()
    {
        var usb = _usb;
        if (usb == null) return;
        if (usb.BulkInEndpoint != null) usb.AbortPipe(usb.BulkInEndpoint.PipeId);
        if (usb.IsocInEndpoint != null) usb.AbortPipe(usb.IsocInEndpoint.PipeId);
    }

    public void Dispose()
    {
        lock (_ioLock)
        {
            _opened = false;
            var tm = _tm;
            if (tm != null)
            {
                lock (tm.BusLock)
                {
                    _usb?.Dispose();
                    _usb = null;
                }
            }
            else
            {
                _usb?.Dispose();
                _usb = null;
            }
        }
    }
}
