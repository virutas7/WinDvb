using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WinDvb.Core.Usb;

public enum UsbdPipeType : uint
{
    Control = 0,
    Isochronous = 1,
    Bulk = 2,
    Interrupt = 3
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct LibUsbKSetupPacket
{
    public byte RequestType;
    public byte Request;
    public ushort Value;
    public ushort Index;
    public ushort Length;
}

[StructLayout(LayoutKind.Sequential)]
public struct UsbInterfaceDescriptor
{
    public byte bLength;
    public byte bDescriptorType;
    public byte bInterfaceNumber;
    public byte bAlternateSetting;
    public byte bNumEndpoints;
    public byte bInterfaceClass;
    public byte bInterfaceSubClass;
    public byte bInterfaceProtocol;
    public byte iInterface;
}

[StructLayout(LayoutKind.Sequential)]
public struct WinUsbPipeInformation
{
    public UsbdPipeType PipeType;
    public byte PipeId;
    public ushort MaximumPacketSize;
    public byte Interval;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct KIsoPacket
{
    public uint Offset;
    public ushort Length;
    public ushort Status;
}

public sealed class PipeEndpointInfo
{
    public byte AltSetting { get; init; }
    public byte PipeId { get; init; }
    public UsbdPipeType PipeType { get; init; }
    public ushort MaxPacketSize { get; init; }
    public uint MaxBytesPerInterval { get; init; }
    public byte Interval { get; init; }

    public uint EffectivePacketSize
    {
        get
        {
            if (MaxBytesPerInterval > 0) return MaxBytesPerInterval;
            int mult = 1 + ((MaxPacketSize >> 11) & 0x03);
            return (uint)((MaxPacketSize & 0x7FF) * mult);
        }
    }
}

/// <summary>
/// Native P/Invoke wrapper for libusbK.dll (supports libusbK.sys &amp; WinUSB, Control, Bulk, and High-Speed Isochronous).
/// Required for Trident TM6010 devices (e.g., Hauppauge WinTV-HVR-900H) which declare a non-zero Isochronous endpoint
/// in AltSetting 0 that Windows WinUSB rejects with Code 10.
/// Gracefully handles systems where libusbK.dll is not installed.
/// </summary>
public sealed class LibUsbKDevice : IDisposable
{
    private const string LibUsbKDll = "libusbK.dll";
    private const uint PIPE_TRANSFER_TIMEOUT = 0x03;
    private const uint AUTO_CLEAR_STALL = 0x02;
    private const uint RAW_IO = 0x07;
    private const int ERROR_IO_PENDING = 997;

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool LstK_Init(out IntPtr deviceList, uint flags);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool LstK_Free(IntPtr deviceList);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool LstK_FindByVidPid(IntPtr deviceList, int vid, int pid, out IntPtr deviceInfo);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool LstK_MoveNext(IntPtr deviceList, ref IntPtr deviceInfo);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_Init(out IntPtr interfaceHandle, IntPtr devInfo);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_Free(IntPtr interfaceHandle);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_QueryInterfaceSettings(IntPtr interfaceHandle, byte altInterfaceNumber, out UsbInterfaceDescriptor usbAltInterfaceDescriptor);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_SetCurrentAlternateSetting(IntPtr interfaceHandle, byte altSettingNumber);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_QueryPipe(IntPtr interfaceHandle, byte altInterfaceNumber, byte pipeIndex, out WinUsbPipeInformation pipeInformation);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_ControlTransfer(IntPtr interfaceHandle, LibUsbKSetupPacket setupPacket, byte[] buffer, uint bufferLength, out uint lengthTransferred, IntPtr overlapped);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_ReadPipe(IntPtr interfaceHandle, byte pipeId, byte[] buffer, uint bufferLength, out uint lengthTransferred, IntPtr overlapped);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_ReadPipe(IntPtr interfaceHandle, byte pipeId, IntPtr buffer, uint bufferLength, IntPtr lengthTransferred, IntPtr overlapped);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_WritePipe(IntPtr interfaceHandle, byte pipeId, byte[] buffer, uint bufferLength, out uint lengthTransferred, IntPtr overlapped);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_SetPipePolicy(IntPtr interfaceHandle, byte pipeId, uint policyType, uint valueLength, ref uint value);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_ResetPipe(IntPtr interfaceHandle, byte pipeId);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_ResetDevice(IntPtr interfaceHandle);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_FlushPipe(IntPtr interfaceHandle, byte pipeId);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_AbortPipe(IntPtr interfaceHandle, byte pipeId);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool UsbK_IsoReadPipe(IntPtr interfaceHandle, byte pipeId, IntPtr buffer, uint bufferLength, IntPtr overlapped, IntPtr isoContext);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool IsoK_Init(out IntPtr isoContext, int numberOfPackets, int startFrame);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool IsoK_Free(IntPtr isoContext);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool IsoK_SetPackets(IntPtr isoContext, int packetSize);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool IsoK_GetPacket(IntPtr isoContext, int packetIndex, out KIsoPacket isoPacket);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool IsoK_ReUse(IntPtr isoContext);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool OvlK_Init(out IntPtr poolHandle, IntPtr usbHandle, int maxOverlappedCount, uint flags);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool OvlK_Free(IntPtr poolHandle);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool OvlK_Acquire(out IntPtr overlappedK, IntPtr poolHandle);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool OvlK_Release(IntPtr overlappedK);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool OvlK_ReUse(IntPtr overlappedK);

    [DllImport(LibUsbKDll, SetLastError = true, CallingConvention = CallingConvention.Winapi)]
    private static extern bool OvlK_WaitOrCancel(IntPtr overlappedK, int timeoutMs, out uint transferredLength);

    // Exact layout matching libusbk.h _KLST_DEV_COMMON_INFO and _KLST_DEVINFO (KLST_STRING_MAX_LEN = 256).
    // IMPORTANT: _KLST_DEVINFO has NO leading Next pointer — Common starts at offset 0!
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct KlstDevInfoCommon
    {
        public int Vid;
        public int Pid;
        public int MI;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string InstanceID;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct KlstDevInfoPartial
    {
        public KlstDevInfoCommon Common;
        public int DriverID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string DeviceInterfaceGUID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string ClassGUID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Mfg;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string DeviceDesc;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Service;
    }

    private IntPtr _usbHandle = IntPtr.Zero;
    private volatile bool _disposed;
    private readonly object _ctrlLock = new();
    private int _activePipeIo;

    public string DevicePath { get; private set; } = "";
    public ushort VendorId { get; private set; }
    public ushort ProductId { get; private set; }
    public List<PipeEndpointInfo> Endpoints { get; } = [];
    public PipeEndpointInfo? IsocInEndpoint { get; private set; }
    public PipeEndpointInfo? BulkInEndpoint { get; private set; }
    public byte CurrentAltSetting { get; private set; }
    public bool IsOpen => !_disposed && _usbHandle != IntPtr.Zero;

    public static bool IsLibraryAvailable()
    {
        UsbDriverInstaller.EnsureLibUsbKDllAvailable();
        try
        {
            if (LstK_Init(out IntPtr list, 0))
            {
                LstK_Free(list);
                return true;
            }
            return true;
        }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
        catch { return false; }
    }

    /// <summary>
    /// Enumerates devices exposed by libusbK (libusbK.sys / WinUSB). Automatically extracts embedded libusbK.dll if needed.
    /// </summary>
    public static List<(ushort Vid, ushort Pid, string DevicePath, string DeviceDesc, int DriverId)> EnumerateDevices()
    {
        UsbDriverInstaller.EnsureLibUsbKDllAvailable();
        var results = new List<(ushort, ushort, string, string, int)>();
        IntPtr devList = IntPtr.Zero;
        try
        {
            if (!LstK_Init(out devList, 0) || devList == IntPtr.Zero)
                return results;

            IntPtr devInfo = IntPtr.Zero;
            while (LstK_MoveNext(devList, ref devInfo) && devInfo != IntPtr.Zero)
            {
                try
                {
                    var info = Marshal.PtrToStructure<KlstDevInfoPartial>(devInfo);
                    ushort vid = (ushort)(info.Common.Vid & 0xFFFF);
                    ushort pid = (ushort)(info.Common.Pid & 0xFFFF);
                    if (vid == 0 && pid == 0) continue;
                    string path = $"libusbK://VID_{vid:X4}&PID_{pid:X4}";
                    string desc = string.IsNullOrWhiteSpace(info.DeviceDesc) ? $"USB {vid:X4}:{pid:X4}" : info.DeviceDesc.Trim();
                    results.Add((vid, pid, path, desc, info.DriverID));
                }
                catch { }
            }
        }
        catch (DllNotFoundException) { }
        catch (BadImageFormatException) { }
        catch { }
        finally
        {
            if (devList != IntPtr.Zero)
            {
                try { LstK_Free(devList); } catch { }
            }
        }
        return results;
    }

    public bool OpenByVidPid(ushort vid, ushort pid, out string? errorMessage)
    {
        errorMessage = null;
        UsbDriverInstaller.EnsureLibUsbKDllAvailable();
        IntPtr devList = IntPtr.Zero;
        try
        {
            if (!LstK_Init(out devList, 0))
            {
                int err = Marshal.GetLastWin32Error();
                errorMessage = $"LstK_Init failed (error {err}: {new Win32Exception(err).Message}). Click 'USB Driver' in WinDvb to install libusbK automatically.";
                return false;
            }

            if (!LstK_FindByVidPid(devList, vid, pid, out IntPtr devInfo) || devInfo == IntPtr.Zero)
            {
                errorMessage = $"Device {vid:X4}:{pid:X4} not found under libusbK. Click 'USB Driver' in WinDvb and run the 1-click Auto-Install to bind libusbK.";
                return false;
            }

            if (!UsbK_Init(out IntPtr handle, devInfo))
            {
                int err = Marshal.GetLastWin32Error();
                errorMessage = $"UsbK_Init failed (error {err}: {new Win32Exception(err).Message}).";
                return false;
            }

            _usbHandle = handle;
            _disposed = false;
            VendorId = vid;
            ProductId = pid;
            DevicePath = $"libusbK://VID_{vid:X4}&PID_{pid:X4}";
            EnumerateEndpoints();
            return true;
        }
        catch (DllNotFoundException)
        {
            errorMessage = "libusbK.dll not available. Click 'USB Driver' in WinDvb to install libusbK automatically in 1 click.";
            return false;
        }
        finally
        {
            if (devList != IntPtr.Zero)
            {
                try { LstK_Free(devList); } catch { }
            }
        }
    }

    public bool ResetDevice()
    {
        if (!IsOpen) return false;
        return UsbK_ResetDevice(_usbHandle);
    }

    private void EnumerateEndpoints()
    {
        Endpoints.Clear();
        IsocInEndpoint = null;
        BulkInEndpoint = null;

        for (byte alt = 0; alt < 16; alt++)
        {
            if (!UsbK_QueryInterfaceSettings(_usbHandle, alt, out UsbInterfaceDescriptor desc))
                break;

            for (byte p = 0; p < desc.bNumEndpoints; p++)
            {
                if (!UsbK_QueryPipe(_usbHandle, alt, p, out WinUsbPipeInformation pinfo))
                    continue;

                var ep = new PipeEndpointInfo
                {
                    AltSetting = alt,
                    PipeId = pinfo.PipeId,
                    PipeType = pinfo.PipeType,
                    MaxPacketSize = pinfo.MaximumPacketSize,
                    // libusbK.dll's UsbK_QueryPipe already returns total bytes per microframe (e.g. 3072 for 3x1024).
                    // Leaving MaxBytesPerInterval = 0 makes EffectivePacketSize mask & 0x7FF and truncate 3072 -> 2048!
                    MaxBytesPerInterval = pinfo.MaximumPacketSize,
                    Interval = pinfo.Interval
                };
                Endpoints.Add(ep);

                bool isIn = (ep.PipeId & 0x80) != 0;
                if (isIn && ep.PipeType == UsbdPipeType.Isochronous)
                {
                    if (IsocInEndpoint == null || ep.EffectivePacketSize > IsocInEndpoint.EffectivePacketSize)
                        IsocInEndpoint = ep;
                }
                else if (isIn && ep.PipeType == UsbdPipeType.Bulk)
                {
                    if (BulkInEndpoint == null || ep.EffectivePacketSize > BulkInEndpoint.EffectivePacketSize)
                        BulkInEndpoint = ep;
                }
            }
        }
    }

    public bool SetAltSetting(byte altSetting)
    {
        lock (_ctrlLock)
        {
            if (!IsOpen) return false;
            bool ok = UsbK_SetCurrentAlternateSetting(_usbHandle, altSetting);
            if (ok) CurrentAltSetting = altSetting;
            return ok;
        }
    }

    public int ControlTransfer(byte requestType, byte request, ushort value, ushort index, byte[]? buffer, int length)
    {
        if (length > 0 && (buffer == null || buffer.Length < length))
            throw new ArgumentException("ControlTransfer buffer is null or shorter than requested length.", nameof(buffer));

        lock (_ctrlLock)
        {
            IntPtr h = _usbHandle;
            if (_disposed || h == IntPtr.Zero) return -1;
            var pkt = new LibUsbKSetupPacket
            {
                RequestType = requestType,
                Request = request,
                Value = value,
                Index = index,
                Length = (ushort)length
            };
            byte[] buf = length > 0 ? buffer! : [];
            if (!UsbK_ControlTransfer(h, pkt, buf, (uint)length, out uint transferred, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                return err > 0 ? -err : -1;
            }
            return (int)transferred;
        }
    }

    public bool ConfigureBulkPipe(byte pipeId, uint timeoutMs = 1000)
    {
        if (!IsOpen) return false;
        UsbK_ResetPipe(_usbHandle, pipeId);
        UsbK_FlushPipe(_usbHandle, pipeId);
        uint t = timeoutMs;
        UsbK_SetPipePolicy(_usbHandle, pipeId, PIPE_TRANSFER_TIMEOUT, 4, ref t);
        uint autoClear = 1;
        UsbK_SetPipePolicy(_usbHandle, pipeId, AUTO_CLEAR_STALL, 4, ref autoClear);
        return true;
    }

    public void ResetBulkPipe(byte pipeId)
    {
        if (!IsOpen) return;
        UsbK_ResetPipe(_usbHandle, pipeId);
        UsbK_FlushPipe(_usbHandle, pipeId);
    }

    public int ReadBulk(byte pipeId, byte[] buffer, int length, out int win32Error)
    {
        Interlocked.Increment(ref _activePipeIo);
        try
        {
            IntPtr h = _usbHandle;
            if (_disposed || h == IntPtr.Zero) { win32Error = 6; return -1; }
            if (!UsbK_ReadPipe(h, pipeId, buffer, (uint)length, out uint transferred, IntPtr.Zero))
            {
                win32Error = Marshal.GetLastWin32Error();
                return win32Error == 121 ? 0 : -1;
            }
            win32Error = 0;
            return (int)transferred;
        }
        finally { Interlocked.Decrement(ref _activePipeIo); }
    }

    public int WriteBulk(byte pipeId, byte[] buffer, int length, out int win32Error)
    {
        Interlocked.Increment(ref _activePipeIo);
        try
        {
            IntPtr h = _usbHandle;
            if (_disposed || h == IntPtr.Zero) { win32Error = 6; return -1; }
            if (!UsbK_WritePipe(h, pipeId, buffer, (uint)length, out uint transferred, IntPtr.Zero))
            {
                win32Error = Marshal.GetLastWin32Error();
                return -1;
            }
            win32Error = 0;
            return (int)transferred;
        }
        finally { Interlocked.Decrement(ref _activePipeIo); }
    }

    public void AbortPipe(byte pipeId)
    {
        IntPtr h = _usbHandle;
        if (!_disposed && h != IntPtr.Zero)
        {
            try { UsbK_AbortPipe(h, pipeId); } catch { }
        }
    }

    /// <summary>
    /// Multi-buffered overlapped async USB Bulk IN reader loop for high-bitrate DVB-T streams.
    /// </summary>
    public void RunBulkLoop(PipeEndpointInfo ep, Func<bool> shouldContinue, Action<byte[], int> onData, Action<string>? onError, uint bufSize = 512 * 64, int numTransfers = 16, bool useRawIo = true)
    {
        IntPtr hDev = _usbHandle;
        if (_disposed || hDev == IntPtr.Zero || ep == null)
        {
            onError?.Invoke("No Bulk IN endpoint available.");
            return;
        }
        Interlocked.Increment(ref _activePipeIo);

        SetAltSetting(ep.AltSetting);
        ConfigureBulkPipe(ep.PipeId, 1000);
        uint raw = useRawIo ? 1u : 0u;
        UsbK_SetPipePolicy(hDev, ep.PipeId, RAW_IO, 4, ref raw);

        IntPtr ovlPool = IntPtr.Zero;
        IntPtr[] rawBufs = new IntPtr[numTransfers];
        IntPtr[] ovls = new IntPtr[numTransfers];
        bool[] pending = new bool[numTransfers];

        try
        {
            if (!OvlK_Init(out ovlPool, hDev, numTransfers, 0))
            {
                onError?.Invoke("OvlK_Init Bulk failed: " + Marshal.GetLastWin32Error());
                return;
            }
            for (int i = 0; i < numTransfers; i++)
            {
                rawBufs[i] = Marshal.AllocHGlobal((int)bufSize);
                if (!OvlK_Acquire(out ovls[i], ovlPool))
                {
                    onError?.Invoke("OvlK_Acquire Bulk failed.");
                    return;
                }
            }
            int activePending = 0;
            for (int i = 0; i < numTransfers; i++)
            {
                bool ok = UsbK_ReadPipe(hDev, ep.PipeId, rawBufs[i], bufSize, IntPtr.Zero, ovls[i]);
                if (ok || Marshal.GetLastWin32Error() == ERROR_IO_PENDING)
                {
                    pending[i] = true;
                    activePending++;
                }
            }

            int cur = 0;
            while (shouldContinue() && IsOpen)
            {
                if (activePending == 0)
                {
                    onError?.Invoke("All USB bulk transfers failed (device disconnected).");
                    break;
                }
                if (!pending[cur]) { cur = (cur + 1) % numTransfers; continue; }

                bool ok = OvlK_WaitOrCancel(ovls[cur], 300, out uint transferred);
                pending[cur] = false;
                activePending--;

                if (ok && transferred > 0)
                {
                    byte[] copy = new byte[transferred];
                    Marshal.Copy(rawBufs[cur], copy, 0, (int)transferred);
                    onData(copy, (int)transferred);
                }

                if (shouldContinue() && IsOpen)
                {
                    OvlK_ReUse(ovls[cur]);
                    bool sub = UsbK_ReadPipe(hDev, ep.PipeId, rawBufs[cur], bufSize, IntPtr.Zero, ovls[cur]);
                    if (sub || Marshal.GetLastWin32Error() == ERROR_IO_PENDING)
                    {
                        pending[cur] = true;
                        activePending++;
                    }
                }
                cur = (cur + 1) % numTransfers;
            }
        }
        finally
        {
            try { if (hDev != IntPtr.Zero && !_disposed) UsbK_AbortPipe(hDev, ep.PipeId); } catch { }
            for (int i = 0; i < numTransfers; i++)
            {
                if (pending[i] && ovls[i] != IntPtr.Zero)
                    try { OvlK_WaitOrCancel(ovls[i], 200, out _); } catch { }
                if (ovls[i] != IntPtr.Zero) try { OvlK_Release(ovls[i]); } catch { }
                if (rawBufs[i] != IntPtr.Zero) Marshal.FreeHGlobal(rawBufs[i]);
            }
            if (ovlPool != IntPtr.Zero) try { OvlK_Free(ovlPool); } catch { }
            Interlocked.Decrement(ref _activePipeIo);
        }
    }

    /// <summary>
    /// High-throughput 8-buffer libusbK Isochronous reader loop for TM6010 analog video and audio.
    /// </summary>
    public void RunIsochLoop(PipeEndpointInfo ep, Func<bool> shouldContinue, Action<byte[], int, int> onPacket, Action<string>? onError)
    {
        IntPtr hDev = _usbHandle;
        if (_disposed || hDev == IntPtr.Zero || ep == null)
        {
            onError?.Invoke("No Isochronous IN endpoint available.");
            return;
        }
        Interlocked.Increment(ref _activePipeIo);

        SetAltSetting(ep.AltSetting);
        UsbK_ResetPipe(hDev, ep.PipeId);
        UsbK_FlushPipe(hDev, ep.PipeId);

        const int numPackets = 64;
        int pktSize = (int)ep.EffectivePacketSize;
        if (pktSize <= 0) pktSize = 3072;
        uint bufSize = (uint)(numPackets * pktSize);
        const int numTransfers = 8;

        IntPtr ovlPool = IntPtr.Zero;
        IntPtr[] rawBufs = new IntPtr[numTransfers];
        IntPtr[] isoCtxs = new IntPtr[numTransfers];
        IntPtr[] ovls = new IntPtr[numTransfers];
        bool[] pending = new bool[numTransfers];
        byte[] copyBuf = new byte[pktSize];

        try
        {
            if (!OvlK_Init(out ovlPool, hDev, numTransfers, 0))
            {
                onError?.Invoke("OvlK_Init failed: " + Marshal.GetLastWin32Error());
                return;
            }

            for (int i = 0; i < numTransfers; i++)
            {
                rawBufs[i] = Marshal.AllocHGlobal((int)bufSize);
                if (!IsoK_Init(out isoCtxs[i], numPackets, 0) || !IsoK_SetPackets(isoCtxs[i], pktSize))
                {
                    onError?.Invoke("IsoK_Init failed: " + Marshal.GetLastWin32Error());
                    return;
                }
                if (!OvlK_Acquire(out ovls[i], ovlPool))
                {
                    onError?.Invoke("OvlK_Acquire failed: " + Marshal.GetLastWin32Error());
                    return;
                }
            }

            int activePending = 0;
            for (int i = 0; i < numTransfers; i++)
            {
                bool ok = UsbK_IsoReadPipe(hDev, ep.PipeId, rawBufs[i], bufSize, ovls[i], isoCtxs[i]);
                if (!ok && Marshal.GetLastWin32Error() != ERROR_IO_PENDING)
                {
                    onError?.Invoke("UsbK_IsoReadPipe failed: " + Marshal.GetLastWin32Error());
                    return;
                }
                pending[i] = true;
                activePending++;
            }

            int cur = 0;
            while (shouldContinue() && IsOpen)
            {
                if (activePending == 0)
                {
                    onError?.Invoke("All USB isochronous transfers failed (device disconnected).");
                    break;
                }
                if (!pending[cur])
                {
                    cur = (cur + 1) % numTransfers;
                    continue;
                }

                bool ok = OvlK_WaitOrCancel(ovls[cur], 250, out _);
                pending[cur] = false;
                activePending--;

                if (ok)
                {
                    for (int p = 0; p < numPackets; p++)
                    {
                        if (IsoK_GetPacket(isoCtxs[cur], p, out KIsoPacket kp) && kp.Status == 0 && kp.Length > 0)
                        {
                            int len = kp.Length;
                            if (kp.Offset + (uint)len > bufSize) continue;
                            if (len > copyBuf.Length) copyBuf = new byte[len];
                            Marshal.Copy(IntPtr.Add(rawBufs[cur], (int)kp.Offset), copyBuf, 0, len);
                            onPacket(copyBuf, 0, len);
                        }
                    }
                }

                if (shouldContinue() && IsOpen)
                {
                    OvlK_ReUse(ovls[cur]);
                    IsoK_ReUse(isoCtxs[cur]);
                    IsoK_SetPackets(isoCtxs[cur], pktSize);
                    bool sub = UsbK_IsoReadPipe(hDev, ep.PipeId, rawBufs[cur], bufSize, ovls[cur], isoCtxs[cur]);
                    if (sub || Marshal.GetLastWin32Error() == ERROR_IO_PENDING)
                    {
                        pending[cur] = true;
                        activePending++;
                    }
                }

                cur = (cur + 1) % numTransfers;
            }
        }
        finally
        {
            try { if (hDev != IntPtr.Zero && !_disposed) UsbK_AbortPipe(hDev, ep.PipeId); } catch { }
            for (int i = 0; i < numTransfers; i++)
            {
                if (pending[i] && ovls[i] != IntPtr.Zero)
                    try { OvlK_WaitOrCancel(ovls[i], 200, out _); } catch { }
                if (ovls[i] != IntPtr.Zero) try { OvlK_Release(ovls[i]); } catch { }
                if (isoCtxs[i] != IntPtr.Zero) try { IsoK_Free(isoCtxs[i]); } catch { }
                if (rawBufs[i] != IntPtr.Zero) Marshal.FreeHGlobal(rawBufs[i]);
            }
            if (ovlPool != IntPtr.Zero) try { OvlK_Free(ovlPool); } catch { }
            Interlocked.Decrement(ref _activePipeIo);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        IntPtr hAbort = _usbHandle;
        if (hAbort != IntPtr.Zero)
        {
            try { if (IsocInEndpoint != null) UsbK_AbortPipe(hAbort, IsocInEndpoint.PipeId); } catch { }
            try { if (BulkInEndpoint != null) UsbK_AbortPipe(hAbort, BulkInEndpoint.PipeId); } catch { }
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref _activePipeIo) > 0 && sw.ElapsedMilliseconds < 1500)
            Thread.Sleep(5);

        lock (_ctrlLock)
        {
            if (_usbHandle != IntPtr.Zero)
            {
                try { UsbK_Free(_usbHandle); } catch { }
                _usbHandle = IntPtr.Zero;
            }
        }
    }
}
