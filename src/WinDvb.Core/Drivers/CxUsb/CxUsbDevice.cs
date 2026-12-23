using System.Reflection;
using WinDvb.Core.Usb;

namespace WinDvb.Core.Drivers.CxUsb;

/// <summary>
/// WinUSB driver wrapper for Conexant CXUSB / MyGica T230 & T230C (Si2157 + Si2168) DVB-T/T2/C dongles.
/// Embedded Si2168 & Si2158/Si2141 firmwares are bundled in WinDvb.Core.
/// </summary>
public sealed class CxUsbDevice : IDvbDevice
{
    private readonly WinUsbDeviceInfo _info;
    private WinUsbDevice? _usb;

    public string DeviceName => _info.DisplayName;
    public string DebugInfo => $"CXUSB Si2157+Si2168 (0x{_info.VendorId:X4}:0x{_info.ProductId:X4})";
    public bool IsRtlSdrBlogV4 => false;
    public bool IsExperimental => true;
    public bool BiasTeeSafelyOff => true;
    public DeliverySystem[] SupportedSystems => [DeliverySystem.DVBT, DeliverySystem.DVBT2, DeliverySystem.DVBC];

    public CxUsbDevice(WinUsbDeviceInfo info) => _info = info;

    public static byte[] LoadFirmware(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        string? res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(name, StringComparison.OrdinalIgnoreCase));
        if (res == null) throw new FileNotFoundException($"Firmware resource not found: {name}");
        using var s = asm.GetManifestResourceStream(res)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public void Open()
    {
        _usb = WinUsbDevice.TryOpen(_info.DevicePath)
            ?? throw new IOException($"Cannot open CXUSB WinUSB device {_info.DevicePath}");
        _usb.ConfigureBulkPipe(0x82, 500);
    }

    public void Tune(long frequencyHz, int bandwidthHz, DeliverySystem system)
    {
        if (_usb == null) throw new InvalidOperationException("CXUSB device not opened.");
        throw new NotSupportedException("CXUSB (MyGica T230/T230C) full demodulator tuning is currently experimental and not yet implemented in this release.");
    }

    public void SetBlogV4Options(int vgaCode, bool notchEnabled) { }
    public DvbTelemetry ReadTelemetry() => new();
    public int ReadTsBulk(byte[] buffer, int length, out int win32Error)
    {
        if (_usb == null) { win32Error = -1; return -1; }
        return _usb.ReadBulk(0x82, buffer, length, out win32Error);
    }
    public void ResetTsPipe() => _usb?.ResetBulkPipe(0x82);
    public void Dispose() { _usb?.Dispose(); _usb = null; }
}
