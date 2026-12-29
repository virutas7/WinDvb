using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinDvb.Core.Drivers.Af9035;
using WinDvb.Core.Drivers.CxUsb;
using WinDvb.Core.Drivers.Rtl28xx;
using WinDvb.Core.Drivers.Tm6010;
using WinDvb.Core.Usb;

namespace WinDvb.Core.Drivers;

public sealed class DetectedUsbTuner
{
    public ushort Vid { get; init; }
    public ushort Pid { get; init; }
    public string VidPid => $"{Vid:X4}:{Pid:X4}";
    public string HardwareId { get; init; } = "";
    public string DeviceInstanceId { get; init; } = "";
    public string Name { get; init; } = "";
    public string Family { get; init; } = "";
    public string CurrentDriverService { get; init; } = "";
    public string RequiredDriver { get; init; } = "WinUSB";
    public bool IsWinUsbBound { get; init; }
    public bool IsLibUsbKBound { get; init; }
    public bool IsDirectShowAnalog { get; init; }
    public bool IsDriverReady { get; init; }
    public bool NeedsLibUsbK { get; init; }
    public int ProblemCode { get; init; }
    public bool IsExperimental { get; init; }
}

/// <summary>
/// Registry of all USB DVB-T/T2/C, Hybrid Analog/Digital (TM5600/TM6000/TM6010), and DirectShow/UVC
/// analog capture devices supported by WinDvb v4.1.0.
/// </summary>
public static class DvbDeviceRegistry
{
    private sealed record KnownUsbId(ushort Vid, ushort Pid, string Family, string Name, string RequiredDriver = "WinUSB");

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

        // MyGica / Geniatech CXUSB (Si2157/Si2141 + Si2168) — DVB-T/T2/C
        new(0x0572, 0xC688, "CXUSB", "MyGica T230 DVB-T/T2/C"),
        new(0x0572, 0xC689, "CXUSB", "MyGica T230C DVB-T/T2/C"),
        new(0x0572, 0xC68A, "CXUSB", "MyGica T230C v2 / T230A DVB-T/T2/C"),
        new(0x0572, 0xC69A, "CXUSB", "MyGica T230C2 DVB-T/T2/C"),
        new(0x0572, 0x689A, "CXUSB", "MyGica T230A / PT362 DVB-T/T2/C"),

        // Afatech / ITE AF9035 / IT9135 / IT9303 — DVB-T
        new(0x15A4, 0x9035, "AF9035", "Afatech AF9035 DVB-T"),
        new(0x15A4, 0x1000, "AF9035", "Afatech AF9035 Reference"),
        new(0x15A4, 0x1001, "AF9035", "Afatech AF9035 Reference"),
        new(0x048D, 0x9005, "AF9035", "ITE IT9135 (9005) DVB-T"),
        new(0x048D, 0x9006, "AF9035", "ITE IT9135 (9006) DVB-T"),
        new(0x048D, 0x9135, "AF9035", "ITE IT9135 Generic DVB-T"),
        new(0x048D, 0x9306, "AF9035", "ITE IT9303 DVB-T"),
        new(0x07CA, 0xA835, "AF9035", "AVerMedia AVerTV Volar HD (A835)"),
        new(0x07CA, 0x0837, "AF9035", "AVerMedia HD Volar (A835B)"),
        new(0x0CCD, 0x0093, "AF9035", "TerraTec Cinergy T Stick Dual RC"),

        // Trident TM5600 / TM6000 / TM6010 Hybrid (full Linux tm6000-cards.c table — REQUIRES libusbK!)
        new(0x2040, 0x6600, "TM6010", "Hauppauge WinTV-HVR-900H (TM6010)", "libusbK"),
        new(0x2040, 0x6601, "TM6010", "Hauppauge WinTV-HVR-900H (TM6010)", "libusbK"),
        new(0x2040, 0x6610, "TM6010", "Hauppauge WinTV-HVR-900H (TM6010)", "libusbK"),
        new(0x2040, 0x6611, "TM6010", "Hauppauge WinTV-HVR-900H (TM6010)", "libusbK"),
        new(0x0CCD, 0x0086, "TM6010", "TerraTec Cinergy Hybrid XE (TM6010)", "libusbK"),
        new(0x0CCD, 0x00A5, "TM6010", "TerraTec Cinergy Hybrid Stick (TM6010)", "libusbK"),
        new(0x0CCD, 0x0079, "TM6010", "TerraTec Cinergy Hybrid XE rev2 (TM6010)", "libusbK"),
        new(0x6000, 0xDEC0, "TM6010", "Beholder Wander (TM6010)", "libusbK"),
        new(0x6000, 0xDEC1, "TM6010", "Beholder Voyager (TM6010)", "libusbK"),
        new(0x6000, 0xDEC2, "TM6010", "Beholder Wander Lite (TM6010)", "libusbK"),
        new(0x6000, 0xDEC3, "TM6010", "Beholder Voyager Lite (TM6010)", "libusbK"),
        new(0x13D3, 0x3240, "TM6010", "Twinhan / AzureWave TU501 (TM6010)", "libusbK"),
        new(0x13D3, 0x3241, "TM6010", "Twinhan / AzureWave AD-TU501 (TM6010)", "libusbK"),
        new(0x13D3, 0x3243, "TM6010", "Twinhan / AzureWave Hybrid (TM6010)", "libusbK"),
        new(0x13D3, 0x3264, "TM6010", "Twinhan / AzureWave Hybrid TV (TM6010)", "libusbK"),
        new(0x06E1, 0xF332, "TM6010", "ADSTECH Dual TV (TM6000)", "libusbK"),
        new(0x06E1, 0xB339, "TM6010", "ADSTECH Mini Dual TV (TM6000)", "libusbK"),
        new(0x14AA, 0x0620, "TM6010", "Freecom Hybrid Stick (TM6000)", "libusbK"),
        new(0x1F4D, 0x6650, "TM6010", "MyGica U6813 Hybrid (TM6010)", "libusbK"),
        new(0x6000, 0x0001, "TM6010", "Trident TM6000/6010 Generic Hybrid", "libusbK"),
        new(0x6000, 0x0002, "TM6010", "Trident TM6010 Reference Hybrid", "libusbK"),

        // DirectShow / UVC Analog Capture Devices (native Windows driver — NO replacement needed!)
        // Empia EM28xx (Pinnacle Dazzle, Hauppauge HVR-900/950, TerraTec Cinergy, Leadtek)
        new(0xEB1A, 0x2800, "DSHOW_ANALOG", "Empia EM2800 Analog Capture", "DirectShow"),
        new(0xEB1A, 0x2801, "DSHOW_ANALOG", "Empia EM2801 Analog Capture", "DirectShow"),
        new(0xEB1A, 0x2860, "DSHOW_ANALOG", "Empia EM2860 Analog Capture (EasyCAP)", "DirectShow"),
        new(0xEB1A, 0x2861, "DSHOW_ANALOG", "Empia EM2861 Analog Capture", "DirectShow"),
        new(0xEB1A, 0x2881, "DSHOW_ANALOG", "Empia EM2881 Hybrid TV", "DirectShow"),
        new(0x0CCD, 0x0036, "DSHOW_ANALOG", "TerraTec Cinergy 250 USB (EM28xx)", "DirectShow"),
        new(0x2304, 0x0207, "DSHOW_ANALOG", "Pinnacle Dazzle DVC90 (EM28xx)", "DirectShow"),
        new(0x2304, 0x0208, "DSHOW_ANALOG", "Pinnacle Dazzle DVC100 (EM28xx)", "DirectShow"),
        new(0x2304, 0x021A, "DSHOW_ANALOG", "Pinnacle Dazzle DVC103 (EM28xx)", "DirectShow"),
        new(0x2304, 0x0227, "DSHOW_ANALOG", "Pinnacle PCTV USB2 (EM28xx)", "DirectShow"),
        new(0x2040, 0x4200, "DSHOW_ANALOG", "Hauppauge WinTV USB2 (EM28xx)", "DirectShow"),
        new(0x2040, 0x4201, "DSHOW_ANALOG", "Hauppauge WinTV USB2 (EM28xx)", "DirectShow"),
        new(0x2040, 0x6500, "DSHOW_ANALOG", "Hauppauge WinTV-HVR-900 (EM28xx)", "DirectShow"),
        new(0x2040, 0x6513, "DSHOW_ANALOG", "Hauppauge WinTV-HVR-950 (EM28xx)", "DirectShow"),
        new(0x2040, 0x6517, "DSHOW_ANALOG", "Hauppauge WinTV-HVR-900 R2 (EM28xx)", "DirectShow"),
        new(0x2040, 0x651B, "DSHOW_ANALOG", "Hauppauge WinTV-HVR-950Q (EM28xx)", "DirectShow"),
        new(0x0413, 0x6023, "DSHOW_ANALOG", "Leadtek WinFast USB II Deluxe", "DirectShow"),
        new(0x1B80, 0xE302, "DSHOW_ANALOG", "KWorld PVR-TV 305U (EM28xx)", "DirectShow"),
        new(0x1B80, 0xE304, "DSHOW_ANALOG", "KWorld PVR-TV 315U (EM28xx)", "DirectShow"),
        new(0x1B80, 0xA340, "DSHOW_ANALOG", "KWorld UB435-Q (EM28xx)", "DirectShow"),

        // Conexant CX231xx (Elgato Video Capture, Hauppauge USB-Live2, Polaris)
        new(0x0572, 0x5A3C, "DSHOW_ANALOG", "Conexant CX23100 Analog Capture", "DirectShow"),
        new(0x0572, 0x58A1, "DSHOW_ANALOG", "Conexant CX23102 Capture", "DirectShow"),
        new(0x0572, 0x58A2, "DSHOW_ANALOG", "Conexant CX23102 Video Grabber", "DirectShow"),
        new(0x0572, 0x58A4, "DSHOW_ANALOG", "Conexant CX23110 Analog TV", "DirectShow"),
        new(0x0572, 0x58A5, "DSHOW_ANALOG", "Conexant CX23110 Capture", "DirectShow"),
        new(0x0FD9, 0x0037, "DSHOW_ANALOG", "Elgato Video Capture (CX231xx)", "DirectShow"),
        new(0x1F4D, 0x0102, "DSHOW_ANALOG", "MyGica / Geniatech CX231xx Capture", "DirectShow"),
        new(0x2040, 0xB110, "DSHOW_ANALOG", "Hauppauge WinTV-HVR-950Q (CX231xx)", "DirectShow"),
        new(0x2040, 0xB111, "DSHOW_ANALOG", "Hauppauge WinTV-HVR-950Q (CX231xx)", "DirectShow"),
        new(0x2040, 0xC200, "DSHOW_ANALOG", "Hauppauge USB-Live2 (CX23102)", "DirectShow"),

        // MacroSilicon UVC / EasyCAP / Fushicai / Syntek VHS-to-USB Grabbers
        new(0x534D, 0x0021, "DSHOW_ANALOG", "MacroSilicon MS2100E EasyCAP UVC", "DirectShow"),
        new(0x534D, 0x2109, "DSHOW_ANALOG", "MacroSilicon MS2109 HDMI/AV UVC", "DirectShow"),
        new(0x1B71, 0x3002, "DSHOW_ANALOG", "Fushicai USBTV007 EasyCAP Grabber", "DirectShow"),
        new(0x05E1, 0x0408, "DSHOW_ANALOG", "Syntek STK1160 EasyCAP Video Capture", "DirectShow")
    ];

    public static List<WinUsbDeviceInfo> DiscoverDevices()
    {
        var found = new List<WinUsbDeviceInfo>();
        var seenVidPid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1) WinUSB devices (RTL2832, CXUSB, AF9035)
        foreach (var path in WinUsbDevice.EnumerateAllWinUsbPaths())
        {
            string upper = path.ToUpperInvariant();
            if (upper.Contains("&MI_01")) continue; // Skip IR HID interface
            KnownUsbId? preMatch = null;
            foreach (var k in KnownDevices)
            {
                if (k.RequiredDriver == "WinUSB" && upper.Contains($"VID_{k.Vid:X4}") && upper.Contains($"PID_{k.Pid:X4}"))
                {
                    preMatch = k;
                    break;
                }
            }
            if (preMatch == null) continue;

            using var dev = WinUsbDevice.TryOpen(path);
            if (dev == null) continue;
            var match = Array.Find(KnownDevices, k => k.Vid == dev.VendorId && k.Pid == dev.ProductId);
            if (match == null || match.RequiredDriver != "WinUSB") continue;

            string manuf = dev.Manufacturer;
            string prod = dev.Product;
            string serial = dev.SerialNumber;
            bool isBlogV4 = manuf == "RTLSDRBlog" && prod == "Blog V4";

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

            bool isExperimental = match.Family == "AF9035";
            string displayName = isBlogV4
                ? "RTL-SDR Blog V4 (RTL2832U + R828D)"
                : (string.IsNullOrWhiteSpace(prod) ? match.Name : $"{match.Name} ({prod})");
            if (isExperimental) displayName += " [Beta]";

            seenVidPid.Add($"{dev.VendorId:X4}:{dev.ProductId:X4}");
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
                IsExperimental = isExperimental,
                Transport = "WinUSB",
                RequiredDriver = "WinUSB"
            });
        }

        // 2) libusbK devices (Hauppauge WinTV-HVR-900H / TM5600 / TM6000 / TM6010)
        var seenKPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (vid, pid, devPath, devDesc, _) in LibUsbKDevice.EnumerateDevices())
        {
            var match = Array.Find(KnownDevices, k => k.Vid == vid && k.Pid == pid && k.RequiredDriver == "libusbK");
            if (match == null) continue;
            string dedupKey = !string.IsNullOrEmpty(devPath) ? devPath : $"{vid:X4}:{pid:X4}:{seenKPaths.Count}";
            if (!seenKPaths.Add(dedupKey)) continue;

            found.Add(new WinUsbDeviceInfo
            {
                DevicePath = devPath,
                VendorId = vid,
                ProductId = pid,
                Manufacturer = "Hauppauge / Trident",
                Product = devDesc,
                DriverFamily = match.Family,
                DisplayName = $"{match.Name} [Analog+DVB-T+FM]",
                IsRtlSdrBlogV4 = false,
                IsExperimental = false,
                Transport = "libusbK",
                RequiredDriver = "libusbK"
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

            foreach (var vp in usbKey.GetSubKeyNames())
            {
                if (!vp.StartsWith("VID_", StringComparison.OrdinalIgnoreCase)) continue;
                int pidPos = vp.IndexOf("&PID_", StringComparison.OrdinalIgnoreCase);
                if (pidPos < 0 || vp.Length < pidPos + 9) continue;

                if (!ushort.TryParse(vp.AsSpan(4, 4), System.Globalization.NumberStyles.HexNumber, null, out ushort vid)) continue;
                if (!ushort.TryParse(vp.AsSpan(pidPos + 5, 4), System.Globalization.NumberStyles.HexNumber, null, out ushort pid)) continue;

                var match = Array.Find(KnownDevices, k => k.Vid == vid && k.Pid == pid);
                if (match == null) continue;
                if (vp.Contains("&MI_01", StringComparison.OrdinalIgnoreCase)) continue;

                using var vpKey = usbKey.OpenSubKey(vp);
                if (vpKey == null) continue;

                foreach (var inst in vpKey.GetSubKeyNames())
                {
                    string devInstId = $@"USB\{vp}\{inst}";
                    if (CM_Locate_DevNodeW(out uint devInst, devInstId, 0) != 0) continue;

                    using var instKey = vpKey.OpenSubKey(inst);
                    if (instKey == null) continue;

                    string svc = (instKey.GetValue("Service") as string) ?? "";
                    if (string.Equals(svc, "usbccgp", StringComparison.OrdinalIgnoreCase)) continue;

                    string key = $"{vid:X4}:{pid:X4}:{inst}";
                    if (!seen.Add(key)) continue;

                    bool isDirectShow = match.RequiredDriver == "DirectShow";
                    bool isWinUsb = string.Equals(svc, "WinUSB", StringComparison.OrdinalIgnoreCase);
                    bool isLibUsbK = string.Equals(svc, "libusbK", StringComparison.OrdinalIgnoreCase);
                    bool needsLibUsbK = match.RequiredDriver == "libusbK" && !isLibUsbK;
                    bool isReady = isDirectShow || (match.RequiredDriver == "libusbK" ? isLibUsbK : isWinUsb);

                    int statusRet = CM_Get_DevNode_Status(out _, out uint prob, devInst, 0);
                    int problemCode = statusRet == 0 ? (int)prob : -1;

                    results.Add(new DetectedUsbTuner
                    {
                        Vid = vid,
                        Pid = pid,
                        HardwareId = $@"USB\{vp}",
                        DeviceInstanceId = devInstId,
                        Name = match.Name,
                        Family = match.Family,
                        CurrentDriverService = string.IsNullOrWhiteSpace(svc) ? "(none)" : svc,
                        RequiredDriver = match.RequiredDriver,
                        IsWinUsbBound = isWinUsb,
                        IsLibUsbKBound = isLibUsbK,
                        IsDirectShowAnalog = isDirectShow,
                        IsDriverReady = isReady && problemCode == 0,
                        NeedsLibUsbK = needsLibUsbK,
                        ProblemCode = problemCode,
                        IsExperimental = match.Family == "AF9035"
                    });
                }
            }
        }
        catch { }

        return results;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_DevNode_Status(out uint pulStatus, out uint pulProblemNumber, uint dnDevInst, uint ulFlags);

    public static IDvbDevice CreateDevice(WinUsbDeviceInfo info) => info.DriverFamily switch
    {
        "RTL2832" => new Rtl2832Device(info),
        "CXUSB" => new CxUsbDevice(info),
        "AF9035" => new Af9035Device(info),
        "TM6010" => new HauppaugeTm6010Device(info),
        _ => throw new NotSupportedException($"Unsupported driver family: {info.DriverFamily}")
    };
}
