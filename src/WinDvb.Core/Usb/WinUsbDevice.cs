using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace WinDvb.Core.Usb;

public sealed class WinUsbDeviceInfo
{
    public string DevicePath { get; init; } = "";
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public string Manufacturer { get; init; } = "";
    public string Product { get; init; } = "";
    public string SerialNumber { get; init; } = "";
    public string DriverFamily { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool IsRtlSdrBlogV4 { get; init; }
    public bool IsExperimental { get; init; }
    public string Transport { get; init; } = "WinUSB";
    public string RequiredDriver { get; init; } = "WinUSB";
}

/// <summary>
/// High-performance direct P/Invoke wrapper for Windows SetupAPI + WinUSB (winusb.dll).
/// Zero third-party USB DLLs required.
/// </summary>
public sealed class WinUsbDevice : IDisposable
{
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;

    private const int DIGCF_PRESENT = 0x00000002;
    private const int DIGCF_DEVICEINTERFACE = 0x00000010;
    private const uint PIPE_TRANSFER_TIMEOUT = 0x03;

    private SafeFileHandle? _fileHandle;
    private IntPtr _winUsbHandle = IntPtr.Zero;
    private volatile bool _disposed;
    private readonly object _ctrlLock = new();

    public string DevicePath { get; private set; } = "";
    public ushort VendorId { get; private set; }
    public ushort ProductId { get; private set; }
    public ushort BcdDevice { get; private set; }
    public string Manufacturer { get; private set; } = "";
    public string Product { get; private set; } = "";
    public string SerialNumber { get; private set; } = "";

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WINUSB_SETUP_PACKET
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
    }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, string? Enumerator, IntPtr hwndParent, int Flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, int MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData, int DeviceInterfaceDetailDataSize, out int RequiredSize, IntPtr DeviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Initialize(SafeFileHandle DeviceHandle, out IntPtr InterfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Free(IntPtr InterfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_GetDescriptor(IntPtr InterfaceHandle, byte DescriptorType, byte Index, ushort LanguageID, byte[] Buffer, uint BufferLength, out uint LengthTransferred);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ControlTransfer(IntPtr InterfaceHandle, WINUSB_SETUP_PACKET SetupPacket, byte[] Buffer, uint BufferLength, out uint LengthTransferred, IntPtr Overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ReadPipe(IntPtr InterfaceHandle, byte PipeID, byte[] Buffer, uint BufferLength, out uint LengthTransferred, IntPtr Overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_WritePipe(IntPtr InterfaceHandle, byte PipeID, byte[] Buffer, uint BufferLength, out uint LengthTransferred, IntPtr Overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ResetPipe(IntPtr InterfaceHandle, byte PipeID);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_FlushPipe(IntPtr InterfaceHandle, byte PipeID);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_AbortPipe(IntPtr InterfaceHandle, byte PipeID);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_SetPipePolicy(IntPtr InterfaceHandle, byte PipeID, uint PolicyType, uint ValueLength, ref uint Value);

    public static List<string> EnumerateAllWinUsbPaths()
    {
        var guids = DiscoverWinUsbGuids();
        guids.Add(new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED"));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var guid in guids)
        {
            foreach (var path in EnumeratePathsForGuid(guid))
            {
                int hashIdx = path.LastIndexOf("#{", StringComparison.Ordinal);
                string key = hashIdx > 0 ? path[..hashIdx] : path;
                if (seen.Add(key))
                    result.Add(path);
            }
        }
        return result;
    }

    private static List<Guid> DiscoverWinUsbGuids()
    {
        var list = new List<Guid>();
        var seen = new HashSet<Guid>();
        try
        {
            using var usbKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            if (usbKey == null) return list;
            foreach (var vp in usbKey.GetSubKeyNames())
            {
                if (!vp.StartsWith("VID_", StringComparison.OrdinalIgnoreCase)) continue;
                using var vpKey = usbKey.OpenSubKey(vp);
                if (vpKey == null) continue;
                foreach (var inst in vpKey.GetSubKeyNames())
                {
                    using var instKey = vpKey.OpenSubKey(inst);
                    if (instKey == null) continue;
                    string? svc = instKey.GetValue("Service") as string;
                    if (!string.Equals(svc, "WinUSB", StringComparison.OrdinalIgnoreCase)) continue;
                    using var dp = instKey.OpenSubKey("Device Parameters");
                    if (dp == null) continue;
                    object? val = dp.GetValue("DeviceInterfaceGUIDs") ?? dp.GetValue("DeviceInterfaceGUID");
                    if (val is string[] arr)
                    {
                        foreach (var s in arr)
                            if (Guid.TryParse(s, out var g) && seen.Add(g)) list.Add(g);
                    }
                    else if (val is string str && Guid.TryParse(str, out var g) && seen.Add(g))
                    {
                        list.Add(g);
                    }
                }
            }
        }
        catch { }
        return list;
    }

    private static List<string> EnumeratePathsForGuid(Guid guid)
    {
        var list = new List<string>();
        IntPtr devInfo = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1)) return list;
        try
        {
            int idx = 0;
            while (true)
            {
                var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref guid, idx, ref ifData)) break;
                idx++;
                SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, IntPtr.Zero, 0, out int reqSize, IntPtr.Zero);
                if (reqSize <= 4) continue;
                IntPtr buf = Marshal.AllocHGlobal(reqSize);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, buf, reqSize, out _, IntPtr.Zero))
                    {
                        string? path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                        if (!string.IsNullOrEmpty(path)) list.Add(path);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(devInfo); }
        return list;
    }

    public static WinUsbDevice? TryOpen(string devicePath)
    {
        var hFile = CreateFile(devicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (hFile == null || hFile.IsInvalid) return null;

        if (!WinUsb_Initialize(hFile, out IntPtr winUsb))
        {
            hFile.Dispose();
            return null;
        }

        var dev = new WinUsbDevice
        {
            DevicePath = devicePath,
            _fileHandle = hFile,
            _winUsbHandle = winUsb
        };
        dev.ReadDescriptors();
        return dev;
    }

    private void ReadDescriptors()
    {
        byte[] devDesc = new byte[18];
        if (!WinUsb_GetDescriptor(_winUsbHandle, 0x01, 0, 0, devDesc, (uint)devDesc.Length, out uint xfer) || xfer < 18)
            return;

        VendorId = (ushort)(devDesc[8] | (devDesc[9] << 8));
        ProductId = (ushort)(devDesc[10] | (devDesc[11] << 8));
        BcdDevice = (ushort)(devDesc[12] | (devDesc[13] << 8));

        ushort langId = 0x0409;
        byte[] langBuf = new byte[64];
        if (WinUsb_GetDescriptor(_winUsbHandle, 0x03, 0, 0, langBuf, (uint)langBuf.Length, out xfer) && xfer >= 4)
            langId = (ushort)(langBuf[2] | (langBuf[3] << 8));

        Manufacturer = devDesc[14] != 0 ? ReadString(devDesc[14], langId) : "";
        Product = devDesc[15] != 0 ? ReadString(devDesc[15], langId) : "";
        SerialNumber = devDesc[16] != 0 ? ReadString(devDesc[16], langId) : "";
    }

    private string ReadString(byte index, ushort langId)
    {
        byte[] buf = new byte[255];
        if (!WinUsb_GetDescriptor(_winUsbHandle, 0x03, index, langId, buf, (uint)buf.Length, out uint xfer) || xfer < 2)
            return "";
        int strLen = Math.Min((int)xfer, buf[0]) - 2;
        return strLen > 0 ? Encoding.Unicode.GetString(buf, 2, strLen).TrimEnd('\0') : "";
    }

    public int ControlTransfer(byte requestType, byte request, ushort value, ushort index, byte[] buffer, int length)
    {
        lock (_ctrlLock)
        {
            if (_disposed || _winUsbHandle == IntPtr.Zero)
                throw new ObjectDisposedException(nameof(WinUsbDevice));
            var pkt = new WINUSB_SETUP_PACKET
            {
                RequestType = requestType,
                Request = request,
                Value = value,
                Index = index,
                Length = (ushort)length
            };
            if (!WinUsb_ControlTransfer(_winUsbHandle, pkt, buffer, (uint)length, out uint xfer, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                throw new Win32Exception(err, $"WinUsb_ControlTransfer failed (rt=0x{requestType:X2} val=0x{value:X4} idx=0x{index:X4} err={err})");
            }
            return (int)xfer;
        }
    }

    public void ConfigureBulkPipe(byte pipeId, uint timeoutMs)
    {
        lock (_ctrlLock)
        {
            IntPtr h = _winUsbHandle;
            if (_disposed || h == IntPtr.Zero) return;
            uint t = timeoutMs;
            WinUsb_SetPipePolicy(h, pipeId, PIPE_TRANSFER_TIMEOUT, 4, ref t);
            WinUsb_ResetPipe(h, pipeId);
            WinUsb_FlushPipe(h, pipeId);
        }
    }

    public void ResetBulkPipe(byte pipeId)
    {
        lock (_ctrlLock)
        {
            IntPtr h = _winUsbHandle;
            if (_disposed || h == IntPtr.Zero) return;
            WinUsb_ResetPipe(h, pipeId);
            WinUsb_FlushPipe(h, pipeId);
        }
    }

    public void AbortPipe(byte pipeId)
    {
        lock (_ctrlLock)
        {
            IntPtr h = _winUsbHandle;
            if (_disposed || h == IntPtr.Zero) return;
            try { WinUsb_AbortPipe(h, pipeId); } catch { }
        }
    }

    private int _activePipeIo;
    private byte _lastBulkInPipe = 0x81;

    public int ReadBulk(byte pipeId, byte[] buffer, int length, out int win32Error)
    {
        Interlocked.Increment(ref _activePipeIo);
        try
        {
            IntPtr h = _winUsbHandle;
            if (_disposed || h == IntPtr.Zero) { win32Error = 6; return -1; }
            _lastBulkInPipe = pipeId;
            if (!WinUsb_ReadPipe(h, pipeId, buffer, (uint)length, out uint xfer, IntPtr.Zero))
            {
                win32Error = Marshal.GetLastWin32Error();
                return -1;
            }
            win32Error = 0;
            return (int)xfer;
        }
        finally { Interlocked.Decrement(ref _activePipeIo); }
    }

    public int WriteBulk(byte pipeId, byte[] buffer, int length, out int win32Error)
    {
        Interlocked.Increment(ref _activePipeIo);
        try
        {
            IntPtr h = _winUsbHandle;
            if (_disposed || h == IntPtr.Zero) { win32Error = 6; return -1; }
            if (!WinUsb_WritePipe(h, pipeId, buffer, (uint)length, out uint xfer, IntPtr.Zero))
            {
                win32Error = Marshal.GetLastWin32Error();
                return -1;
            }
            win32Error = 0;
            return (int)xfer;
        }
        finally { Interlocked.Decrement(ref _activePipeIo); }
    }

    private int _disposeStarted;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0) return;
        _disposed = true;
        lock (_ctrlLock)
        {
            if (_winUsbHandle != IntPtr.Zero)
            {
                try { WinUsb_AbortPipe(_winUsbHandle, _lastBulkInPipe); } catch { }
            }
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref _activePipeIo) > 0 && sw.ElapsedMilliseconds < 1200)
            Thread.Sleep(5);

        lock (_ctrlLock)
        {
            if (_winUsbHandle != IntPtr.Zero)
            {
                WinUsb_Free(_winUsbHandle);
                _winUsbHandle = IntPtr.Zero;
            }
            _fileHandle?.Dispose();
            _fileHandle = null;
        }
    }
}
