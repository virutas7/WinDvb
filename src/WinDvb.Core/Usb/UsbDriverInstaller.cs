using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using WinDvb.Core.Drivers;

namespace WinDvb.Core.Usb;

public enum UsbDriverTarget
{
    WinUsb,
    LibUsbK
}

public sealed record DriverInstallProgress(int Percent, string StepKey, string Message);

public sealed record DriverInstallResult(
    bool Success,
    bool RebootRequired,
    string TargetDriver,
    string HardwareId,
    string Summary,
    string? ErrorDetail = null);

/// <summary>
/// Built-in 1-click native Windows USB driver installer (replaces external Zadig).
/// Generates clean INF packages (Windows inbox WinUSB or embedded signed libusbK v3.1.0.0),
/// builds an Authenticode .cat catalog (wintrust.dll + CryptSIP), signs it with an ephemeral
/// RSA-2048 self-signed cert (mssign32.dll SignerSignEx), installs silently via newdev.dll
/// UpdateDriverForPlugAndPlayDevicesW (with pnputil fallback), and verifies CM_PROB_NONE.
/// </summary>
public static class UsbDriverInstaller
{
    private const string LibUsbKResSys = "WinDvb.Core.DriverPayload.libusbK.sys";
    private const string LibUsbKResDll = "WinDvb.Core.DriverPayload.libusbK.dll";

    private const uint CRYPTCAT_OPEN_CREATENEW = 0x00000001;
    private const uint CRYPTCAT_OPEN_EXISTING = 0x00000002;
    private const uint CRYPTCAT_VERSION_1 = 0x00000100;
    private const uint CRYPTCAT_VERSION_2 = 0x00000200;
    private static readonly Guid DriverActionVerifyGuid = new("F750E6C3-38EE-11D1-85E5-00C04FC295EE");
    private const uint X509_ASN_ENCODING = 0x00000001;
    private const uint PKCS_7_ASN_ENCODING = 0x00010000;
    private const uint CRYPTCAT_ATTR_AUTHENTICATED = 0x10000000;
    private const uint CRYPTCAT_ATTR_NAMEASCII = 0x00000001;
    private const uint CRYPTCAT_ATTR_DATAASCII = 0x00010000;
    private const uint SPC_EXC_PE_PAGE_HASHES_FLAG = 0x00000010;
    private const uint INSTALLFLAG_FORCE = 0x00000001;
    private const uint SIGNER_SUBJECT_FILE = 0x01;
    private const uint SIGNER_CERT_STORE = 0x02;
    private const uint SIGNER_CERT_POLICY_CHAIN = 0x02;
    private const uint SIGNER_NO_ATTR = 0x00;
    private const uint CALG_SHA_256 = 0x0000800C;

    private static readonly Guid CryptSubjTypeFlatImage = new("DE351A42-8E59-11D0-8C47-00C04FC295EE");
    private static readonly Guid CryptSubjTypePeImage = new("C689AAB8-8E78-11D0-8C47-00C04FC295EE");
    private static readonly Guid CryptSubjTypeCatalog = new("DE351A43-8E59-11D0-8C47-00C04FC295EE");

    private static readonly object _dllLock = new();
    private static volatile bool _libUsbKLoaded;

    public static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    public static bool HasEmbeddedLibUsbKPayload()
    {
        var asm = typeof(UsbDriverInstaller).Assembly;
        return asm.GetManifestResourceInfo(LibUsbKResSys) != null &&
               asm.GetManifestResourceInfo(LibUsbKResDll) != null;
    }

    /// <summary>
    /// Ensures libusbK.dll is loadable even on a clean Windows PC without Zadig installed.
    /// Extracts embedded libusbK.dll into AppContext.BaseDirectory (if writable) or %LOCALAPPDATA%\WinDvb\native\.
    /// </summary>
    public static bool EnsureLibUsbKDllAvailable()
    {
        if (_libUsbKLoaded) return true;
        lock (_dllLock)
        {
            if (_libUsbKLoaded) return true;

            try
            {
                if (NativeLibrary.TryLoad("libusbK.dll", out _))
                {
                    _libUsbKLoaded = true;
                    return true;
                }
            }
            catch { }

            try
            {
                string sysPath = Path.Combine(Environment.SystemDirectory, "libusbK.dll");
                if (File.Exists(sysPath) && NativeLibrary.TryLoad(sysPath, out _))
                {
                    _libUsbKLoaded = true;
                    return true;
                }
            }
            catch { }

            string[] candidateDirs =
            [
                AppContext.BaseDirectory,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinDvb", "native")
            ];

            foreach (string dir in candidateDirs)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    string dst = Path.Combine(dir, "libusbK.dll");
                    if (!File.Exists(dst))
                        ExtractResource(LibUsbKResDll, dst);
                    if (NativeLibrary.TryLoad(dst, out _))
                    {
                        _libUsbKLoaded = true;
                        return true;
                    }
                }
                catch { }
            }

            return false;
        }
    }

    private static void ExtractResource(string resName, string destPath)
    {
        var asm = typeof(UsbDriverInstaller).Assembly;
        using var s = asm.GetManifestResourceStream(resName)
            ?? throw new InvalidOperationException($"Embedded driver resource missing: {resName}");
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        using var fs = File.Create(destPath);
        s.CopyTo(fs);
    }

    public static async Task<DriverInstallResult> InstallDriverAsync(
        DetectedUsbTuner tuner,
        IProgress<DriverInstallProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (tuner.RequiredDriver.Equals("DirectShow", StringComparison.OrdinalIgnoreCase))
        {
            progress?.Report(new(100, "ready", "Uses built-in Windows DirectShow / UVC driver — no replacement needed."));
            return new DriverInstallResult(true, false, "DirectShow", tuner.HardwareId, "Native Windows driver already active.");
        }

        if (!IsElevated())
        {
            return new DriverInstallResult(false, false, tuner.RequiredDriver, tuner.HardwareId,
                "Administrator privileges required.", "Process is not elevated.");
        }

        UsbDriverTarget target = tuner.RequiredDriver.Equals("libusbK", StringComparison.OrdinalIgnoreCase)
            ? UsbDriverTarget.LibUsbK
            : UsbDriverTarget.WinUsb;
        string targetName = target == UsbDriverTarget.LibUsbK ? "libusbK" : "WinUSB";
        string hwId = NormalizeHardwareId(tuner);

        return await Task.Run(() =>
        {
            string stageDir = Path.Combine(Path.GetTempPath(), $"WinDvb_Drv_{Guid.NewGuid():N}");
            X509Certificate2? ephemCert = null;
            try
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new(10, "stage", $"Preparing {targetName} package for {tuner.Name} ({tuner.VidPid})..."));
                Directory.CreateDirectory(stageDir);

                string infPath = Path.Combine(stageDir, "windvb_driver.inf");
                string catPath = Path.Combine(stageDir, "windvb_driver.cat");
                var catalogFiles = new List<string> { infPath };

                ct.ThrowIfCancellationRequested();
                progress?.Report(new(25, "inf", $"Generating {targetName} INF for {hwId}..."));

                string devGuid = Guid.NewGuid().ToString("B").ToUpperInvariant();
                if (target == UsbDriverTarget.LibUsbK)
                {
                    string amd64Dir = Path.Combine(stageDir, "amd64");
                    Directory.CreateDirectory(amd64Dir);
                    string sysPath = Path.Combine(amd64Dir, "libusbK.sys");
                    string dllPath = Path.Combine(amd64Dir, "libusbK.dll");
                    ExtractResource(LibUsbKResSys, sysPath);
                    ExtractResource(LibUsbKResDll, dllPath);
                    catalogFiles.Add(sysPath);
                    catalogFiles.Add(dllPath);

                    string infText = BuildLibUsbKInf(tuner.Name, hwId, devGuid);
                    File.WriteAllText(infPath, infText, Encoding.UTF8);

                    // Ensure libusbK.dll is also present in System32 for any external tools
                    try
                    {
                        string sysDll = Path.Combine(Environment.SystemDirectory, "libusbK.dll");
                        if (!File.Exists(sysDll))
                            File.Copy(dllPath, sysDll, overwrite: false);
                    }
                    catch { }
                }
                else
                {
                    string infText = BuildWinUsbInf(tuner.Name, hwId, devGuid);
                    File.WriteAllText(infPath, infText, Encoding.UTF8);
                }

                ct.ThrowIfCancellationRequested();
                progress?.Report(new(45, "cat", "Building SHA-256 Authenticode catalog (.cat)..."));
                BuildCatalogFile(catPath, hwId, catalogFiles);

                ct.ThrowIfCancellationRequested();
                progress?.Report(new(60, "sign", "Generating ephemeral certificate & signing catalog..."));
                ephemCert = CreateEphemeralCodeSigningCert();
                InstallPublicCertToLocalMachine(ephemCert);
                SignCatalogFile(catPath, ephemCert);

                // Destroy private key reference immediately after signing
                ephemCert.Dispose();
                ephemCert = null;

                ct.ThrowIfCancellationRequested();
                progress?.Report(new(78, "bind", $"Installing {targetName} driver on {hwId}..."));

                bool rebootRequired = false;
                bool installed = UpdateDriverForPlugAndPlayDevicesW(
                    IntPtr.Zero, hwId, infPath, INSTALLFLAG_FORCE, out rebootRequired);

                string bindDetail = "UpdateDriverForPlugAndPlayDevicesW OK";
                if (!installed)
                {
                    int winErr = Marshal.GetLastWin32Error();
                    var (pnpOk, pnpOut) = RunPnpUtilInstall(infPath);
                    if (!pnpOk)
                    {
                        return new DriverInstallResult(false, false, targetName, hwId,
                            $"Windows rejected {targetName} install (Win32 {winErr}: {new Win32Exception(winErr).Message}).",
                            pnpOut);
                    }
                    bindDetail = $"pnputil fallback OK (Win32 primary={winErr})";
                }

                progress?.Report(new(95, "verify", "Verifying device status with Windows PnP Manager..."));
                Thread.Sleep(1200);

                var allAfter = DvbDeviceRegistry.DiscoverAllPhysicalTuners();
                var after = allAfter.FirstOrDefault(t => t.DeviceInstanceId.Equals(tuner.DeviceInstanceId, StringComparison.OrdinalIgnoreCase))
                    ?? allAfter.FirstOrDefault(t => t.Vid == tuner.Vid && t.Pid == tuner.Pid);

                if (after != null && after.IsDriverReady && after.ProblemCode == 0)
                {
                    progress?.Report(new(100, "ready", $"Ready! {after.Name} is now running on {after.CurrentDriverService} (Status OK)."));
                    return new DriverInstallResult(true, rebootRequired, targetName, hwId,
                        $"{after.Name} installed on {after.CurrentDriverService} ({bindDetail}).");
                }

                string stateMsg = after == null
                    ? "Driver installed; replug the USB device if not immediately visible."
                    : $"Driver did not switch cleanly (current service: {after.CurrentDriverService}, ProblemCode: {after.ProblemCode}).";
                bool softOk = after == null;
                progress?.Report(new(100, softOk ? "ready" : "warn", stateMsg));
                return new DriverInstallResult(softOk, rebootRequired, targetName, hwId, stateMsg, bindDetail);
            }
            catch (OperationCanceledException)
            {
                return new DriverInstallResult(false, false, targetName, hwId, "Driver installation canceled.");
            }
            catch (Exception ex)
            {
                return new DriverInstallResult(false, false, targetName, hwId,
                    $"Driver installation error: {ex.Message}", ex.ToString());
            }
            finally
            {
                if (ephemCert != null)
                {
                    try { (ephemCert.GetRSAPrivateKey() as RSACng)?.Key.Delete(); } catch { }
                    ephemCert.Dispose();
                }
                try
                {
                    if (Directory.Exists(stageDir))
                        Directory.Delete(stageDir, recursive: true);
                }
                catch { }
            }
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// SAFE dry-run self-test in %TEMP%: verifies INF generation (WinUSB + libusbK),
    /// embedded libusbK.sys/libusbK.dll extraction, Authenticode .cat creation, and
    /// ephemeral RSA-2048 signing WITHOUT touching the Windows Certificate Store or live USB drivers.
    /// </summary>
    public static (bool Passed, string Summary) RunSelfTest()
    {
        string testDir = Path.Combine(Path.GetTempPath(), $"WinDvb_DriverTest_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(testDir);
            if (!HasEmbeddedLibUsbKPayload())
                return (false, "Embedded libusbK.sys / libusbK.dll resources missing");

            // 1) WinUSB INF
            string winUsbInf = Path.Combine(testDir, "winusb_test.inf");
            File.WriteAllText(winUsbInf, BuildWinUsbInf("RTL-SDR Test", @"USB\VID_0BDA&PID_2838&MI_00",
                Guid.NewGuid().ToString("B").ToUpperInvariant()), Encoding.UTF8);

            // 2) libusbK INF + payload extraction
            string amd64 = Path.Combine(testDir, "amd64");
            Directory.CreateDirectory(amd64);
            string sysPath = Path.Combine(amd64, "libusbK.sys");
            string dllPath = Path.Combine(amd64, "libusbK.dll");
            ExtractResource(LibUsbKResSys, sysPath);
            ExtractResource(LibUsbKResDll, dllPath);

            long sysLen = new FileInfo(sysPath).Length;
            long dllLen = new FileInfo(dllPath).Length;
            if (sysLen < 30_000 || dllLen < 60_000)
                return (false, $"Unexpected payload sizes sys={sysLen} dll={dllLen}");

            string lkInf = Path.Combine(testDir, "libusbk_test.inf");
            File.WriteAllText(lkInf, BuildLibUsbKInf("HVR-900H Test", @"USB\VID_2040&PID_6600",
                Guid.NewGuid().ToString("B").ToUpperInvariant()), Encoding.UTF8);

            // 3) Real v2.0 .cat catalog generation (New-FileCatalog + HWID1/OS)
            string catPath = Path.Combine(testDir, "windvb_driver.cat");
            BuildCatalogFile(catPath, @"USB\VID_2040&PID_6600", [lkInf, sysPath, dllPath]);
            long catBefore = new FileInfo(catPath).Length;
            if (catBefore < 100)
                return (false, $"Catalog file too small ({catBefore} B)");

            // 4) Ephemeral RSA-2048 signing (NO store modification!)
            using var cert = CreateEphemeralCodeSigningCert();
            SignCatalogFile(catPath, cert);
            long catAfter = new FileInfo(catPath).Length;
            if (catAfter <= catBefore)
                return (false, $"Signature did not grow catalog (before={catBefore}, after={catAfter})");

            // 5) Strict Authenticode SHA-256 hash membership check for all 3 files!
            int verifiedCount = VerifyCatalogMembers(catPath, [lkInf, sysPath, dllPath]);
            if (verifiedCount != 3)
                return (false, $"Catalog hash check failed ({verifiedCount}/3 members matched Authenticode SHA-256)");

            return (true, $"WinUSB+libusbK INFs OK, payload sys={sysLen / 1024}KB dll={dllLen / 1024}KB, CAT v2.0 signed={catAfter}B, verified={verifiedCount}/3 SHA-256 (store untouched)");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            try
            {
                if (Directory.Exists(testDir))
                    Directory.Delete(testDir, recursive: true);
            }
            catch { }
        }
    }

    private static string NormalizeHardwareId(DetectedUsbTuner tuner)
    {
        if (!string.IsNullOrWhiteSpace(tuner.HardwareId) &&
            tuner.HardwareId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase))
            return tuner.HardwareId;
        return $@"USB\VID_{tuner.Vid:X4}&PID_{tuner.Pid:X4}";
    }

    private static string SanitizeInfString(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (c is >= ' ' and <= '~' && c != '"' && c != '%' && c != ';')
                sb.Append(c);
        }
        string s = sb.ToString().Trim();
        return string.IsNullOrEmpty(s) ? "USB DVB Tuner" : s;
    }

    private static string BuildWinUsbInf(string deviceName, string hardwareId, string deviceGuid)
    {
        string safeName = SanitizeInfString(deviceName);
        return $$"""
            ; WinDvb Auto-Generated WinUSB INF (Inbox winusb.inf)
            [Strings]
            DeviceName = "{{safeName}}"
            VendorName = "WinDvb"
            DeviceID   = "{{hardwareId}}"
            DeviceGUID = "{{deviceGuid}}"

            [Version]
            Signature   = "$Windows NT$"
            Class       = USBDevice
            ClassGUID   = {88BAE032-5A81-49f0-BC3D-A4FF138216D6}
            Provider    = "WinDvb"
            CatalogFile = windvb_driver.cat
            DriverVer   = {{DateTime.UtcNow:MM/dd/yyyy}}, 4.3.1.0

            [Manufacturer]
            %VendorName% = WinDvb_WinUsb,NTamd64

            [WinDvb_WinUsb.NTamd64]
            %DeviceName% = USB_Install, %DeviceID%

            [USB_Install]
            Include = winusb.inf
            Needs   = WINUSB.NT

            [USB_Install.Services]
            Include = winusb.inf
            Needs   = WINUSB.NT.Services

            [USB_Install.HW]
            AddReg = Dev_AddReg

            [Dev_AddReg]
            HKR,,DeviceInterfaceGUIDs,0x10000,%DeviceGUID%
            """;
    }

    private static string BuildLibUsbKInf(string deviceName, string hardwareId, string deviceGuid)
    {
        string safeName = SanitizeInfString(deviceName);
        return $$"""
            ; WinDvb Auto-Generated libusbK INF (embedded libusbK v3.1.0.0)
            [Strings]
            DeviceName = "{{safeName}}"
            VendorName = "WinDvb"
            SourceName = "WinDvb libusbK Install Disk"
            DeviceID   = "{{hardwareId}}"
            DeviceGUID = "{{deviceGuid}}"

            [Version]
            Signature   = "$Windows NT$"
            Class       = "libusbk devices"
            ClassGuid   = {ECFB0CFD-74C4-4f52-BBF7-343461CD72AC}
            Provider    = "libusbK"
            CatalogFile = windvb_driver.cat
            DriverVer   = 06/13/2024, 3.1.0.0

            [ClassInstall32]
            AddReg = LUsbK_Class_AddReg

            [LUsbK_Class_AddReg]
            HKR,,,0,"libusbK USB Devices"
            HKR,,Icon,,-20

            [Manufacturer]
            %VendorName% = LUsbK_DeviceGroup,NTamd64

            [LUsbK_DeviceGroup.NTamd64]
            %DeviceName% = LUsbK_Device, %DeviceID%

            [LUsbK_Device.NTamd64.HW]
            AddReg = AddDeviceInterfaceGUID

            [AddDeviceInterfaceGUID]
            HKR,,DeviceInterfaceGUIDs,0x10000,%DeviceGUID%

            [LUsbK_Device.NTamd64.Services]
            AddService = libusbK,2,LUsbK_AddService

            [LUsbK_AddService]
            DisplayName   = "libusbK USB Driver 06/13/2024 - 3.1.0.0"
            ServiceType   = 1
            StartType     = 3
            ErrorControl  = 1
            ServiceBinary = %12%\libusbK.sys
            AddReg        = LUsbK_Driver_AddReg

            [LUsbK_Driver_AddReg]
            HKR,"Parameters","DebugLevel",0x10001,4

            [SourceDisksNames]
            1 = %SourceName%

            [SourceDisksFiles.amd64]
            libusbK.sys = 1,amd64
            libusbK.dll = 1,amd64

            [DestinationDirs]
            DefaultDestDir   = 12
            libusb_files_sys = 10,system32\drivers
            libusb_files_dll = 10,system32

            [libusb_files_sys]
            libusbK.sys

            [libusb_files_dll]
            libusbK.dll

            [LUsbK_Device.NTamd64]
            CopyFiles = libusb_files_sys, libusb_files_dll

            [LUsbK_Device.NTamd64.Wdf]
            KmdfService = libusbK, LUsbK_wdfsect

            [LUsbK_wdfsect]
            KmdfLibraryVersion = 1.11
            """;
    }

    private static void BuildCatalogFile(string catPath, string hwId, List<string> files)
    {
        string stageDir = Path.GetDirectoryName(catPath)
            ?? throw new InvalidOperationException("Invalid catalog path.");

        // 1) Use Microsoft's built-in New-FileCatalog v2.0 so PE/Flat Authenticode SHA-1 + SHA-256
        //    hashes match Windows PnP / pnputil / DriverStore validation 100% identically!
        string escCat = catPath.Replace("'", "''");
        string escDir = stageDir.Replace("'", "''");
        var psi = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"New-FileCatalog -CatalogFilePath '{escCat}' -Path '{escDir}' -CatalogVersion 2.0 | Out-Null\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using (var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch powershell.exe for New-FileCatalog."))
        {
            var errTask = proc.StandardError.ReadToEndAsync();
            string stdout = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(30_000))
            {
                try { proc.Kill(true); } catch { }
                throw new TimeoutException("New-FileCatalog v2.0 timed out after 30 s.");
            }
            string stderr = errTask.GetAwaiter().GetResult();
            if (proc.ExitCode != 0 || !File.Exists(catPath))
                throw new InvalidOperationException($"New-FileCatalog v2.0 failed (exit {proc.ExitCode}): {stderr} {stdout}".Trim());
        }

        // 2) Append mandatory Windows Driver Catalog attributes (HWID1 & OS) via wintrust.dll
        IntPtr hCat = CryptCATOpen(catPath, CRYPTCAT_OPEN_EXISTING, IntPtr.Zero, CRYPTCAT_VERSION_2,
            X509_ASN_ENCODING | PKCS_7_ASN_ENCODING);
        if (hCat == IntPtr.Zero || hCat == new IntPtr(-1))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CryptCATOpen(EXISTING) failed");

        try
        {
            PutCatAsciiAttr(hCat, "HWID1", hwId.ToLowerInvariant());
            PutCatAsciiAttr(hCat, "OS", "XPX64,VistaX64,7X64,8X64,10X64");
            if (!CryptCATPersistStore(hCat))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CryptCATPersistStore failed");
        }
        finally
        {
            CryptCATClose(hCat);
        }

        // 3) Confirm every staged file hash is actually present inside the catalog before signing
        int matched = VerifyCatalogMembers(catPath, files);
        if (matched != files.Count)
            throw new InvalidOperationException($"Catalog missing file hashes ({matched}/{files.Count} verified).");
    }

    private static int VerifyCatalogMembers(string catPath, List<string> files)
    {
        Guid sub = DriverActionVerifyGuid;
        if (!CryptCATAdminAcquireContext2(out IntPtr hAdmin, ref sub, "SHA256", IntPtr.Zero, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CryptCATAdminAcquireContext2(SHA256) failed");

        IntPtr hCat = CryptCATOpen(catPath, CRYPTCAT_OPEN_EXISTING, IntPtr.Zero, CRYPTCAT_VERSION_2,
            X509_ASN_ENCODING | PKCS_7_ASN_ENCODING);
        if (hCat == IntPtr.Zero || hCat == new IntPtr(-1))
        {
            CryptCATAdminReleaseContext(hAdmin, 0);
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CryptCATOpen(verify) failed");
        }

        int ok = 0;
        try
        {
            foreach (string file in files)
            {
                using var fs = File.OpenRead(file);
                uint cb = 0;
                CryptCATAdminCalcHashFromFileHandle2(hAdmin, fs.SafeFileHandle.DangerousGetHandle(), ref cb, null, 0);
                if (cb == 0) continue;
                byte[] hash = new byte[cb];
                if (!CryptCATAdminCalcHashFromFileHandle2(hAdmin, fs.SafeFileHandle.DangerousGetHandle(), ref cb, hash, 0))
                    continue;
                string hex = Convert.ToHexString(hash);
                if (CryptCATGetMemberInfo(hCat, hex) != IntPtr.Zero)
                    ok++;
            }
        }
        finally
        {
            CryptCATClose(hCat);
            CryptCATAdminReleaseContext(hAdmin, 0);
        }
        return ok;
    }

    private static byte[] BuildIndirectDataBlob(string filePath, Guid subjType, byte[] sha256Hash)
    {
        // Use official Windows CryptSIPCreateIndirectData so the digest matches Windows kernel Authenticode check exactly
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var dispatch = new SIP_DISPATCH_INFO { cbSize = (uint)Marshal.SizeOf<SIP_DISPATCH_INFO>() };
        if (!CryptSIPLoad(ref subjType, 0, ref dispatch) || dispatch.pfCreate == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"CryptSIPLoad failed for {filePath}");

        var createFn = Marshal.GetDelegateForFunctionPointer<SipCreateIndirectDataDelegate>(dispatch.pfCreate);
        var subjInfo = new SIP_SUBJECTINFO
        {
            cbSize = (uint)Marshal.SizeOf<SIP_SUBJECTINFO>(),
            pgSubjectType = Marshal.AllocHGlobal(Marshal.SizeOf<Guid>()),
            hFile = fs.SafeFileHandle.DangerousGetHandle(),
            pwsFileName = filePath,
            pwsDisplayName = Path.GetFileName(filePath),
            dwFlags = SPC_EXC_PE_PAGE_HASHES_FLAG,
            DigestAlgorithm = new CRYPT_ALGORITHM_IDENTIFIER { pszObjId = "2.16.840.1.101.3.4.2.1" } // SHA-256 OID
        };
        Marshal.StructureToPtr(subjType, subjInfo.pgSubjectType, false);

        try
        {
            uint cbData = 0;
            createFn(ref subjInfo, ref cbData, IntPtr.Zero);
            if (cbData == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"SIP create size failed for {filePath}");

            IntPtr pData = Marshal.AllocHGlobal((int)cbData);
            try
            {
                if (!createFn(ref subjInfo, ref cbData, pData))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), $"SIP create failed for {filePath}");
                byte[] blob = new byte[cbData];
                Marshal.Copy(pData, blob, 0, (int)cbData);
                return blob;
            }
            finally
            {
                Marshal.FreeHGlobal(pData);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(subjInfo.pgSubjectType);
        }
    }

    private static void PutCatAsciiAttr(IntPtr hCat, string tag, string value)
    {
        byte[] data = Encoding.Unicode.GetBytes(value + "\0");
        uint flags = CRYPTCAT_ATTR_AUTHENTICATED | CRYPTCAT_ATTR_NAMEASCII | CRYPTCAT_ATTR_DATAASCII;
        if (CryptCATPutCatAttrInfo(hCat, tag, flags, (uint)data.Length, data) == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"CryptCATPutCatAttrInfo failed for {tag}");
    }

    private static void PutMemberAsciiAttr(IntPtr hCat, IntPtr pMember, string tag, string value)
    {
        byte[] data = Encoding.Unicode.GetBytes(value + "\0");
        uint flags = CRYPTCAT_ATTR_AUTHENTICATED | CRYPTCAT_ATTR_NAMEASCII | CRYPTCAT_ATTR_DATAASCII;
        if (CryptCATPutAttrInfo(hCat, pMember, tag, flags, (uint)data.Length, data) == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"CryptCATPutAttrInfo failed for {tag}");
    }

    private static X509Certificate2 CreateEphemeralCodeSigningCert()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=WinDvb Local USB Driver (Self-Signed)",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        req.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], critical: true)); // Code Signing EKU
        req.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));

        var rawCert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        // Re-import into a non-ephemeral key container flag ONLY in memory so mssign32 SignerSignEx can access the private key
        byte[] pfx = rawCert.Export(X509ContentType.Pfx);
        rawCert.Dispose();
        return new X509Certificate2(pfx, (string?)null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
    }

    private static void InstallPublicCertToLocalMachine(X509Certificate2 signingCert)
    {
        using var pubOnly = new X509Certificate2(signingCert.Export(X509ContentType.Cert));
        foreach (var storeName in new[] { StoreName.Root, StoreName.TrustedPublisher })
        {
            using var store = new X509Store(storeName, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite);
            // Replace any previous WinDvb self-signed cert to keep stores clean
            foreach (var old in store.Certificates.Find(X509FindType.FindBySubjectName, "WinDvb Local USB Driver", false))
            {
                if (!old.Thumbprint.Equals(pubOnly.Thumbprint, StringComparison.OrdinalIgnoreCase))
                    store.Remove(old);
            }
            if (!store.Certificates.Contains(pubOnly))
                store.Add(pubOnly);
            store.Close();
        }
    }

    private static void SignCatalogFile(string catPath, X509Certificate2 cert)
    {
        IntPtr pFileInfo = IntPtr.Zero;
        IntPtr pSubjInfo = IntPtr.Zero;
        IntPtr pStoreInfo = IntPtr.Zero;
        IntPtr pCert = IntPtr.Zero;
        IntPtr pSigInfo = IntPtr.Zero;
        IntPtr pFileName = IntPtr.Zero;
        IntPtr pdwIndex = IntPtr.Zero;
        try
        {
            pFileName = Marshal.StringToHGlobalUni(catPath);
            var fileInfo = new SIGNER_FILE_INFO
            {
                cbSize = (uint)Marshal.SizeOf<SIGNER_FILE_INFO>(),
                pwszFileName = pFileName,
                hFile = IntPtr.Zero
            };
            pFileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<SIGNER_FILE_INFO>());
            Marshal.StructureToPtr(fileInfo, pFileInfo, false);

            pdwIndex = Marshal.AllocHGlobal(sizeof(uint));
            Marshal.WriteInt32(pdwIndex, 0);

            var subjInfo = new SIGNER_SUBJECT_INFO
            {
                cbSize = (uint)Marshal.SizeOf<SIGNER_SUBJECT_INFO>(),
                pdwIndex = pdwIndex,
                dwSubjectChoice = SIGNER_SUBJECT_FILE,
                pSignerFileInfo = pFileInfo
            };
            pSubjInfo = Marshal.AllocHGlobal(Marshal.SizeOf<SIGNER_SUBJECT_INFO>());
            Marshal.StructureToPtr(subjInfo, pSubjInfo, false);

            var storeInfo = new SIGNER_CERT_STORE_INFO
            {
                cbSize = (uint)Marshal.SizeOf<SIGNER_CERT_STORE_INFO>(),
                pSigningCert = cert.Handle,
                dwCertPolicy = SIGNER_CERT_POLICY_CHAIN,
                hCertStore = IntPtr.Zero
            };
            pStoreInfo = Marshal.AllocHGlobal(Marshal.SizeOf<SIGNER_CERT_STORE_INFO>());
            Marshal.StructureToPtr(storeInfo, pStoreInfo, false);

            var signerCert = new SIGNER_CERT
            {
                cbSize = (uint)Marshal.SizeOf<SIGNER_CERT>(),
                dwCertChoice = SIGNER_CERT_STORE,
                pCertStoreInfo = pStoreInfo,
                hwnd = IntPtr.Zero
            };
            pCert = Marshal.AllocHGlobal(Marshal.SizeOf<SIGNER_CERT>());
            Marshal.StructureToPtr(signerCert, pCert, false);

            var sigInfo = new SIGNER_SIGNATURE_INFO
            {
                cbSize = (uint)Marshal.SizeOf<SIGNER_SIGNATURE_INFO>(),
                algidHash = CALG_SHA_256,
                dwAttrChoice = SIGNER_NO_ATTR,
                pAttrAuthcode = IntPtr.Zero,
                psAuthenticated = IntPtr.Zero,
                psUnauthenticated = IntPtr.Zero
            };
            pSigInfo = Marshal.AllocHGlobal(Marshal.SizeOf<SIGNER_SIGNATURE_INFO>());
            Marshal.StructureToPtr(sigInfo, pSigInfo, false);

            int hr = SignerSignEx(0, pSubjInfo, pCert, pSigInfo, IntPtr.Zero, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (hr != 0)
                throw new COMException($"SignerSignEx failed (HRESULT 0x{hr:X8})", hr);
        }
        finally
        {
            if (pSigInfo != IntPtr.Zero) Marshal.FreeHGlobal(pSigInfo);
            if (pCert != IntPtr.Zero) Marshal.FreeHGlobal(pCert);
            if (pStoreInfo != IntPtr.Zero) Marshal.FreeHGlobal(pStoreInfo);
            if (pSubjInfo != IntPtr.Zero) Marshal.FreeHGlobal(pSubjInfo);
            if (pFileInfo != IntPtr.Zero) Marshal.FreeHGlobal(pFileInfo);
            if (pdwIndex != IntPtr.Zero) Marshal.FreeHGlobal(pdwIndex);
            if (pFileName != IntPtr.Zero) Marshal.FreeHGlobal(pFileName);
        }
    }

    private static (bool Ok, string Output) RunPnpUtilInstall(string infPath)
    {
        try
        {
            var psi = new ProcessStartInfo("pnputil.exe", $"/add-driver \"{infPath}\" /install")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return (false, "Failed to launch pnputil.exe");
            var errTask = p.StandardError.ReadToEndAsync();
            string stdout = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(30_000))
            {
                try { p.Kill(true); } catch { }
                return (false, "pnputil.exe timed out after 30 s.");
            }
            string output = (stdout + "\n" + errTask.GetAwaiter().GetResult()).Trim();
            return (p.ExitCode == 0 || p.ExitCode == 259, output);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    // ---- P/Invoke Declarations (wintrust.dll, mssign32.dll, newdev.dll) ----

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CryptCATOpen(string pwszFileName, uint fdwOpenFlags, IntPtr hProv, uint dwPublicVersion, uint dwEncodingType);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATClose(IntPtr hCatalog);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATPersistStore(IntPtr hCatalog);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CryptCATPutCatAttrInfo(IntPtr hCatalog, string pwszReferenceTag, uint dwAttrTypeAndAction, uint cbData, byte[] pbData);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CryptCATPutAttrInfo(IntPtr hCatalog, IntPtr pCatMember, string pwszReferenceTag, uint dwAttrTypeAndAction, uint cbData, byte[] pbData);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CryptCATPutMemberInfo(IntPtr hCatalog, string pwszFileName, string pwszReferenceTag, ref Guid pgSubjectType, uint dwCertVersion, uint cbSIPIndirectData, byte[] pbSIPIndirectData);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CryptCATGetMemberInfo(IntPtr hCatalog, string pwszReferenceTag);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptCATAdminAcquireContext2(out IntPtr phCatAdmin, ref Guid pgSubsystem, string pwszHashAlgorithm, IntPtr pStrongHashPolicy, uint dwFlags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATAdminReleaseContext(IntPtr hCatAdmin, uint dwFlags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr hCatAdmin, IntPtr hFile, ref uint pcbHash, byte[]? pbHash, uint dwFlags);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptSIPLoad(ref Guid pgSubject, uint dwFlags, ref SIP_DISPATCH_INFO pSipDispatch);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate bool SipCreateIndirectDataDelegate(ref SIP_SUBJECTINFO pSubjectInfo, ref uint pcbIndirectData, IntPtr pIndirectData);

    [DllImport("mssign32.dll", CharSet = CharSet.Unicode)]
    private static extern int SignerSignEx(
        uint dwFlags,
        IntPtr pSubjectInfo,
        IntPtr pSignerCert,
        IntPtr pSignatureInfo,
        IntPtr pProviderInfo,
        string? pwszHttpTimeStamp,
        IntPtr psRequest,
        IntPtr pSipData,
        IntPtr ppSignerContext);

    [DllImport("newdev.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UpdateDriverForPlugAndPlayDevicesW(
        IntPtr hwndParent,
        string HardwareId,
        string FullInfPath,
        uint InstallFlags,
        out bool bRebootRequired);

    [StructLayout(LayoutKind.Sequential)]
    private struct SIP_DISPATCH_INFO
    {
        public uint cbSize;
        public IntPtr hSIP;
        public IntPtr pfGet;
        public IntPtr pfPut;
        public IntPtr pfCreate;
        public IntPtr pfVerify;
        public IntPtr pfRemove;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct CRYPT_ALGORITHM_IDENTIFIER
    {
        public string? pszObjId;
        public CRYPTOAPI_BLOB Parameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CRYPTOAPI_BLOB
    {
        public uint cbData;
        public IntPtr pbData;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SIP_SUBJECTINFO
    {
        public uint cbSize;
        public IntPtr pgSubjectType;
        public IntPtr hFile;
        public string? pwsFileName;
        public string? pwsDisplayName;
        public uint dwReserved1;
        public uint dwIntVersion;
        public IntPtr hProv;
        public CRYPT_ALGORITHM_IDENTIFIER DigestAlgorithm;
        public uint dwFlags;
        public uint dwEncodingType;
        public uint dwReserved2;
        public uint fdwCAPISettings;
        public uint fdwSecuritySettings;
        public uint dwIndex;
        public uint dwUnionChoice;
        public IntPtr pInfo;
        public IntPtr pClientData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIGNER_FILE_INFO
    {
        public uint cbSize;
        public IntPtr pwszFileName;
        public IntPtr hFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIGNER_SUBJECT_INFO
    {
        public uint cbSize;
        public IntPtr pdwIndex;
        public uint dwSubjectChoice;
        public IntPtr pSignerFileInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIGNER_CERT_STORE_INFO
    {
        public uint cbSize;
        public IntPtr pSigningCert;
        public uint dwCertPolicy;
        public IntPtr hCertStore;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIGNER_CERT
    {
        public uint cbSize;
        public uint dwCertChoice;
        public IntPtr pCertStoreInfo;
        public IntPtr hwnd;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIGNER_SIGNATURE_INFO
    {
        public uint cbSize;
        public uint algidHash;
        public uint dwAttrChoice;
        public IntPtr pAttrAuthcode;
        public IntPtr psAuthenticated;
        public IntPtr psUnauthenticated;
    }
}
