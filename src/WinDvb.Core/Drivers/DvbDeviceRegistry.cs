using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinDvb.Core.Drivers.Af9035;
using WinDvb.Core.Drivers.CxUsb;
using WinDvb.Core.Drivers.Rtl28xx;
using WinDvb.Core.Usb;

namespace WinDvb.Core.Drivers;

public sealed class DetectedUsbTuner
{
    public ushort Vid { get; init; }
    public ushort Pid { get; init; }
    public string VidPid => $"{Vid:X4}:{Pid:X4}";
    public string Name { get; init; } = "";
    public string Family { get; init; } = "";
    public string CurrentDriverService { get; init; } = "";
    public bool IsWinUsbBound { get; init; }
    public bool IsExperimental { get; init; }
}

/// <summary>
/// Registry of all USB DVB-T/T2/C devices matching AndroidDvbDriver's supported hardware database.
/// </summary>
public static class DvbDeviceRegistry
{
    private record KnownUsbId(ushort Vid, ushort Pid, string Family, string Name);

    private static readonly KnownUsbId[] KnownDevices =
    [
        // Realtek RTL2832U / RTL2832P / RTL-SDR Blog V3 & V4 / Astrometa
        new(0x0BDA, 0x2832, "RTL2832", "Realtek RTL2832U Reference Design"),
        new(0x0BDA, 0x2838, "RTL2832", "Realtek RTL2832U / RTL-SDR"),
        new(0x0CCD, 0x00A9, "RTL2832", "TerraTec Cinergy T Stick Black"),
        new(0x0CCD, 0x00B3, "RTL2832", "TerraTec NOXON DAB Stick"),
        new(0x0CCD, 0x00B4, "RTL2832", "TerraTec NOXON DAB Stick (rev 2)"),
        new(0x0CCD, 0x00E0, "RTL2832", "TerraTec NOXON DAB Stick (rev 3)"),
        new(0x0CCD, 0x00D3, "RTL2832", "TerraTec Cinergy T Stick RC (Rev. 3)"),
        new(0x0CCD, 0x00D7, "RTL2832", "TerraTec Cinergy T Stick+"),
        new(0x1F4D, 0xB803, "RTL2832", "G-Tek Lifeview LV5TDLX DVB-T"),
        new(0x1F4D, 0xC803, "RTL2832", "Trekstor DVB-T Stick Terres 2.0"),
        new(0x1F4D, 0xD286, "RTL2832", "Crypto ReDi PC 50 A"),
        new(0x1D19, 0x1101, "RTL2832", "Dexatek DK DVB-T Dongle"),
        new(0x1D19, 0x1102, "RTL2832", "Dexatek DK mini DVB-T Dongle"),
        new(0x1D19, 0x1104, "RTL2832", "MSI DIGIVOX Micro HD"),
        new(0x0413, 0x6680, "RTL2832", "DigitalNow Quad DVB-T Receiver"),
        new(0x0413, 0x6A03, "RTL2832", "Leadtek WinFast DTV Dongle mini"),
        new(0x0413, 0x6F11, "RTL2832", "Leadtek WinFast DTV Dongle Mini D"),
        new(0x0413, 0x6F12, "RTL2832", "Leadtek WinFast DTV2000DS Plus"),
        new(0x1B80, 0xD3A8, "RTL2832", "ASUS My Cinema-U3100Mini Plus V2"),
        new(0x1B80, 0xD393, "RTL2832", "GIGABYTE U7300"),
        new(0x1B80, 0xD394, "RTL2832", "MaxMedia HU394-T"),
        new(0x1B80, 0xD395, "RTL2832", "Peak DVB-T USB"),
        new(0x1B80, 0xD39D, "RTL2832", "Sveon STV20"),
        new(0x1B80, 0xD3B0, "RTL2832", "Sveon STV21"),
        new(0x1B80, 0xD3AF, "RTL2832", "Sveon STV27"),
        new(0x1B80, 0xD3A4, "RTL2832", "TURBO-X Pure TV Tuner DTT-2000"),
        new(0x185B, 0x0620, "RTL2832", "Compro VideoMate U620F"),
        new(0x185B, 0x0650, "RTL2832", "Compro VideoMate U650F"),
        new(0x0458, 0x707F, "RTL2832", "Genius TVGo DVB-T03"),
        new(0x15F4, 0x0131, "RTL2832", "Astrometa DVB-T2 (RTL2832P)"),
        new(0x5654, 0xCA42, "RTL2832", "GoTView MasterHD 3 (RTL2832P)"),

        // MyGica / Geniatech CXUSB (Si2157 + Si2168)
        new(0x0572, 0xC688, "CXUSB", "MyGica T230 DVB-T/T2/C"),
        new(0x0572, 0xC689, "CXUSB", "MyGica T230C DVB-T/T2/C"),
        new(0x0572, 0xC68A, "CXUSB", "MyGica T230C v2 / T230A DVB-T/T2/C"),
        new(0x0572, 0xC69A, "CXUSB", "MyGica T230C2 DVB-T/T2/C"),
        new(0x0572, 0x689A, "CXUSB", "MyGica T230A DVB-T/T2/C"),

        // Afatech / ITE AF9035 / IT9135 / IT9303
        new(0x15A4, 0x9035, "AF9035", "Afatech AF9035 DVB-T"),
        new(0x15A4, 0x1000, "AF9035", "Afatech AF9035 Reference"),
        new(0x15A4, 0x1001, "AF9035", "Afatech AF9035 Reference"),
        new(0x048D, 0x9005, "AF9035", "ITE IT9135 (9005) DVB-T"),
        new(0x048D, 0x9006, "AF9035", "ITE IT9135 (9006) DVB-T"),
        new(0x048D, 0x9135, "AF9035", "ITE IT9135 Generic DVB-T"),
        new(0x048D, 0x9306, "AF9035", "ITE IT9303 DVB-T"),
        new(0x07CA, 0xA835, "AF9035", "AVerMedia AVerTV Volar HD (A835)"),
        new(0x07CA, 0x0837, "AF9035", "AVerMedia HD Volar (A835B)"),
        new(0x0CCD, 0x0093, "AF9035", "TerraTec Cinergy T Stick Dual RC")
    ];

    public static List<WinUsbDeviceInfo> DiscoverDevices()
    {
        var found = new List<WinUsbDeviceInfo>();
        foreach (var path in WinUsbDevice.EnumerateAllWinUsbPaths())
        {
            // Fast pre-filter by VID/PID in device interface path before opening handle (< 15 ms scan)
            string upper = path.ToUpperInvariant();
            KnownUsbId? preMatch = null;
            foreach (var k in KnownDevices)
            {
                if (upper.Contains($"VID_{k.Vid:X4}") && upper.Contains($"PID_{k.Pid:X4}"))
                {
                    preMatch = k;
                    break;
                }
            }
            if (preMatch == null) continue;

            using var dev = WinUsbDevice.TryOpen(path);
            if (dev == null) continue;
            var match = Array.Find(KnownDevices, k => k.Vid == dev.VendorId && k.Pid == dev.ProductId);
            if (match == null) continue;

            string manuf = dev.Manufacturer;
            string prod = dev.Product;
            string serial = dev.SerialNumber;
            bool isBlogV4 = manuf == "RTLSDRBlog" && prod == "Blog V4";

            // On Windows usbccgp, MI_00 iProduct may be overridden as "Bulk-In, Interface"
            if (match.Family == "RTL2832" && dev.VendorId == 0x0BDA && dev.ProductId == 0x2838 && !isBlogV4)
            {
                if (Rtl2832Device.TryReadEepromStrings(dev, out string eM, out string eP, out string eS))
                {
                    if (!string.IsNullOrEmpty(eM)) manuf = eM;
                    if (!string.IsNullOrEmpty(eP)) prod = eP;
                    if (!string.IsNullOrEmpty(eS)) serial = eS;
                    isBlogV4 = manuf == "RTLSDRBlog" && prod == "Blog V4";
                }
            }

            bool isExperimental = match.Family != "RTL2832";
            string displayName = isBlogV4
                ? "RTL-SDR Blog V4 (RTL2832U + R828D)"
                : (string.IsNullOrWhiteSpace(prod) ? match.Name : $"{match.Name} ({prod})");
            if (isExperimental) displayName += " [Experimental]";

            found.Add(new WinUsbDeviceInfo
            {
                DevicePath = path,
                VendorId = dev.VendorId,
                ProductId = dev.ProductId,
                Manufacturer = manuf,
                Product = prod,
                SerialNumber = serial,
                DriverFamily = match.Family,
                DisplayName = displayName,
                IsRtlSdrBlogV4 = isBlogV4,
                IsExperimental = isExperimental
            });
        }
        return found;
    }

    public static List<DetectedUsbTuner> DiscoverAllPhysicalTuners()
    {
        var results = new List<DetectedUsbTuner>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var usbKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            if (usbKey == null) return results;

            // Only include devices currently present in the system via SetupAPI (CM_Locate_DevNode)
            foreach (var vp in usbKey.GetSubKeyNames())
            {
                if (!vp.StartsWith("VID_", StringComparison.OrdinalIgnoreCase)) continue;
                int pidPos = vp.IndexOf("&PID_", StringComparison.OrdinalIgnoreCase);
                if (pidPos < 0 || vp.Length < pidPos + 9) continue;

                if (!ushort.TryParse(vp.AsSpan(4, 4), System.Globalization.NumberStyles.HexNumber, null, out ushort vid)) continue;
                if (!ushort.TryParse(vp.AsSpan(pidPos + 5, 4), System.Globalization.NumberStyles.HexNumber, null, out ushort pid)) continue;

                var match = Array.Find(KnownDevices, k => k.Vid == vid && k.Pid == pid);
                if (match == null) continue;

                // Prefer MI_00 interface entries when composite USB devices expose MI_00 / MI_01
                bool isMi01 = vp.Contains("&MI_01", StringComparison.OrdinalIgnoreCase);
                if (isMi01) continue;

                using var vpKey = usbKey.OpenSubKey(vp);
                if (vpKey == null) continue;

                foreach (var inst in vpKey.GetSubKeyNames())
                {
                    string devInstId = $@"USB\{vp}\{inst}";
                    if (CM_Locate_DevNodeW(out _, devInstId, 0) != 0) continue; // not currently plugged in

                    using var instKey = vpKey.OpenSubKey(inst);
                    if (instKey == null) continue;

                    string svc = (instKey.GetValue("Service") as string) ?? "";
                    bool isWinUsb = string.Equals(svc, "WinUSB", StringComparison.OrdinalIgnoreCase);
                    string key = $"{vid:X4}:{pid:X4}:{inst}";
                    if (!seen.Add(key)) continue;

                    // If composite parent uses usbccgp, check MI_00 child service if available
                    if (string.Equals(svc, "usbccgp", StringComparison.OrdinalIgnoreCase))
                        continue;

                    results.Add(new DetectedUsbTuner
                    {
                        Vid = vid,
                        Pid = pid,
                        Name = match.Name,
                        Family = match.Family,
                        CurrentDriverService = string.IsNullOrWhiteSpace(svc) ? "(none)" : svc,
                        IsWinUsbBound = isWinUsb,
                        IsExperimental = match.Family != "RTL2832"
                    });
                }
            }
        }
        catch { }

        return results;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

    public static IDvbDevice CreateDevice(WinUsbDeviceInfo info)
    {
        return info.DriverFamily switch
        {
            "RTL2832" => new Rtl2832Device(info),
            "CXUSB" => new CxUsbDevice(info),
            "AF9035" => new Af9035Device(info),
            _ => throw new NotSupportedException($"Unsupported driver family: {info.DriverFamily}")
        };
    }
}
