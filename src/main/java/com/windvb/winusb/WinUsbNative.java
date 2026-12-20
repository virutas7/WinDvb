/*
 * WinDvb - Windows WinUSB port of AndroidDvbDriver
 * Copyright (C) 2026 virutas7
 *
 * This program is free software; you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation; either version 2 of the License, or
 * (at your option) any later version.
 */

package com.windvb.winusb;

import com.sun.jna.Library;
import com.sun.jna.Memory;
import com.sun.jna.Native;
import com.sun.jna.Pointer;
import com.sun.jna.Structure;
import com.sun.jna.platform.win32.Advapi32Util;
import com.sun.jna.platform.win32.Guid;
import com.sun.jna.platform.win32.Kernel32;
import com.sun.jna.platform.win32.WinBase;
import com.sun.jna.platform.win32.WinNT;
import com.sun.jna.platform.win32.WinReg;
import com.sun.jna.ptr.IntByReference;
import com.sun.jna.ptr.PointerByReference;
import com.sun.jna.win32.StdCallLibrary;
import com.sun.jna.win32.W32APIOptions;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;

/**
 * Direct JNA bindings to Windows SetupAPI + WinUSB (winusb.dll).
 * Zero external native DLLs required; talks directly to any USB DVB-T/T2/C dongle bound to WinUSB.
 */
public final class WinUsbNative {

    public static final int DIGCF_PRESENT = 0x00000002;
    public static final int DIGCF_DEVICEINTERFACE = 0x00000010;
    public static final int PIPE_TRANSFER_TIMEOUT = 0x03;

    @Structure.FieldOrder({"cbSize", "InterfaceClassGuid", "Flags", "Reserved"})
    public static class SP_DEVICE_INTERFACE_DATA extends Structure {
        public int cbSize;
        public Guid.GUID InterfaceClassGuid;
        public int Flags;
        public Pointer Reserved;

        public SP_DEVICE_INTERFACE_DATA() {
            cbSize = size();
        }
    }

    @Structure.FieldOrder({"RequestType", "Request", "Value", "Index", "Length"})
    public static class WINUSB_SETUP_PACKET extends Structure {
        public byte RequestType;
        public byte Request;
        public short Value;
        public short Index;
        public short Length;

        public static class ByValue extends WINUSB_SETUP_PACKET implements Structure.ByValue {}
    }

    public interface SetupApi extends StdCallLibrary {
        SetupApi INSTANCE = Native.load("setupapi", SetupApi.class, W32APIOptions.UNICODE_OPTIONS);

        Pointer SetupDiGetClassDevsW(Guid.GUID classGuid, String enumerator, Pointer hwndParent, int flags);
        boolean SetupDiEnumDeviceInterfaces(Pointer deviceInfoSet, Pointer deviceInfoData,
                                            Guid.GUID interfaceClassGuid, int memberIndex,
                                            SP_DEVICE_INTERFACE_DATA deviceInterfaceData);
        boolean SetupDiGetDeviceInterfaceDetailW(Pointer deviceInfoSet, SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
                                                 Pointer detailData, int detailDataSize,
                                                 IntByReference requiredSize, Pointer deviceInfoData);
        boolean SetupDiDestroyDeviceInfoList(Pointer deviceInfoSet);
    }

    public interface WinUsb extends StdCallLibrary {
        WinUsb INSTANCE = Native.load("winusb", WinUsb.class);

        boolean WinUsb_Initialize(WinNT.HANDLE deviceHandle, PointerByReference interfaceHandle);
        boolean WinUsb_Free(Pointer interfaceHandle);
        boolean WinUsb_GetDescriptor(Pointer interfaceHandle, byte descriptorType, byte index,
                                     short languageId, byte[] buffer, int bufferLength,
                                     IntByReference lengthTransferred);
        boolean WinUsb_ControlTransfer(Pointer interfaceHandle, WINUSB_SETUP_PACKET.ByValue setupPacket,
                                       byte[] buffer, int bufferLength,
                                       IntByReference lengthTransferred, Pointer overlapped);
        boolean WinUsb_ReadPipe(Pointer interfaceHandle, byte pipeId, byte[] buffer, int bufferLength,
                                IntByReference lengthTransferred, Pointer overlapped);
        boolean WinUsb_WritePipe(Pointer interfaceHandle, byte pipeId, byte[] buffer, int bufferLength,
                                 IntByReference lengthTransferred, Pointer overlapped);
        boolean WinUsb_ResetPipe(Pointer interfaceHandle, byte pipeId);
        boolean WinUsb_FlushPipe(Pointer interfaceHandle, byte pipeId);
        boolean WinUsb_SetPipePolicy(Pointer interfaceHandle, byte pipeId, int policyType,
                                     int valueLength, IntByReference value);
        boolean WinUsb_SetCurrentAlternateSetting(Pointer interfaceHandle, byte settingNumber);
    }

    public static final class WinUsbHandle {
        public final String devicePath;
        public final WinNT.HANDLE fileHandle;
        public final Pointer winUsbHandle;

        public WinUsbHandle(String devicePath, WinNT.HANDLE fileHandle, Pointer winUsbHandle) {
            this.devicePath = devicePath;
            this.fileHandle = fileHandle;
            this.winUsbHandle = winUsbHandle;
        }

        public void close() {
            if (winUsbHandle != null) {
                WinUsb.INSTANCE.WinUsb_Free(winUsbHandle);
            }
            if (fileHandle != null && !WinBase.INVALID_HANDLE_VALUE.equals(fileHandle)) {
                Kernel32.INSTANCE.CloseHandle(fileHandle);
            }
        }
    }

    /**
     * Discovers all DeviceInterfaceGUIDs registered for WinUSB devices in HKLM\SYSTEM\CurrentControlSet\Enum\USB.
     */
    public static Set<String> discoverWinUsbGuids() {
        Set<String> guids = new LinkedHashSet<>();
        String usbRoot = "SYSTEM\\CurrentControlSet\\Enum\\USB";
        try {
            String[] vidPids = Advapi32Util.registryGetKeys(WinReg.HKEY_LOCAL_MACHINE, usbRoot);
            for (String vp : vidPids) {
                if (!vp.toUpperCase().startsWith("VID_")) continue;
                String vpKey = usbRoot + "\\" + vp;
                String[] instances;
                try {
                    instances = Advapi32Util.registryGetKeys(WinReg.HKEY_LOCAL_MACHINE, vpKey);
                } catch (Exception ignored) {
                    continue;
                }
                for (String inst : instances) {
                    String instKey = vpKey + "\\" + inst;
                    try {
                        String svc = Advapi32Util.registryValueExists(WinReg.HKEY_LOCAL_MACHINE, instKey, "Service")
                                ? Advapi32Util.registryGetStringValue(WinReg.HKEY_LOCAL_MACHINE, instKey, "Service")
                                : "";
                        if (!"WinUSB".equalsIgnoreCase(svc)) continue;
                        String dpKey = instKey + "\\Device Parameters";
                        if (Advapi32Util.registryValueExists(WinReg.HKEY_LOCAL_MACHINE, dpKey, "DeviceInterfaceGUIDs")) {
                            Object val = Advapi32Util.registryGetValue(WinReg.HKEY_LOCAL_MACHINE, dpKey, "DeviceInterfaceGUIDs");
                            if (val instanceof String[]) {
                                guids.addAll(Arrays.asList((String[]) val));
                            } else if (val instanceof String) {
                                guids.add((String) val);
                            }
                        } else if (Advapi32Util.registryValueExists(WinReg.HKEY_LOCAL_MACHINE, dpKey, "DeviceInterfaceGUID")) {
                            guids.add(Advapi32Util.registryGetStringValue(WinReg.HKEY_LOCAL_MACHINE, dpKey, "DeviceInterfaceGUID"));
                        }
                    } catch (Exception ignored) {}
                }
            }
        } catch (Exception ignored) {}
        // Standard USB device interface GUID fallback
        guids.add("{A5DCBF10-6530-11D2-901F-00C04FB951ED}");
        return guids;
    }

    public static List<String> enumerateDevicePaths(String guidStr) {
        List<String> paths = new ArrayList<>();
        Guid.GUID guid;
        try {
            guid = new Guid.GUID(guidStr);
        } catch (Exception e) {
            return paths;
        }
        Pointer devInfo = SetupApi.INSTANCE.SetupDiGetClassDevsW(guid, null, null, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfo == null || Pointer.nativeValue(devInfo) == -1L) {
            return paths;
        }
        try {
            int idx = 0;
            while (true) {
                SP_DEVICE_INTERFACE_DATA ifData = new SP_DEVICE_INTERFACE_DATA();
                if (!SetupApi.INSTANCE.SetupDiEnumDeviceInterfaces(devInfo, null, guid, idx, ifData)) {
                    break;
                }
                idx++;
                IntByReference reqSize = new IntByReference();
                SetupApi.INSTANCE.SetupDiGetDeviceInterfaceDetailW(devInfo, ifData, null, 0, reqSize, null);
                int size = reqSize.getValue();
                if (size <= 4) continue;

                Memory buf = new Memory(size);
                buf.setInt(0, Native.POINTER_SIZE == 8 ? 8 : 6);
                if (SetupApi.INSTANCE.SetupDiGetDeviceInterfaceDetailW(devInfo, ifData, buf, size, reqSize, null)) {
                    String path = buf.getWideString(4);
                    if (path != null && !path.isEmpty()) {
                        paths.add(path);
                    }
                }
            }
        } finally {
            SetupApi.INSTANCE.SetupDiDestroyDeviceInfoList(devInfo);
        }
        return paths;
    }

    public static WinUsbHandle open(String devicePath) {
        WinNT.HANDLE hFile = Kernel32.INSTANCE.CreateFile(
                devicePath,
                WinNT.GENERIC_READ | WinNT.GENERIC_WRITE,
                WinNT.FILE_SHARE_READ | WinNT.FILE_SHARE_WRITE,
                null,
                WinNT.OPEN_EXISTING,
                WinNT.FILE_ATTRIBUTE_NORMAL | WinNT.FILE_FLAG_OVERLAPPED,
                null);
        if (hFile == null || WinBase.INVALID_HANDLE_VALUE.equals(hFile)) {
            return null;
        }
        PointerByReference usbRef = new PointerByReference();
        if (!WinUsb.INSTANCE.WinUsb_Initialize(hFile, usbRef)) {
            Kernel32.INSTANCE.CloseHandle(hFile);
            return null;
        }
        return new WinUsbHandle(devicePath, hFile, usbRef.getValue());
    }

    public static String readStringDescriptor(Pointer winUsbHandle, byte index, short langId) {
        if (index == 0) return "";
        byte[] buf = new byte[255];
        IntByReference xfer = new IntByReference();
        if (!WinUsb.INSTANCE.WinUsb_GetDescriptor(winUsbHandle, (byte) 0x03, index, langId, buf, buf.length, xfer)) {
            return "";
        }
        int len = Math.min(xfer.getValue(), buf[0] & 0xFF) - 2;
        if (len <= 0) return "";
        return new String(buf, 2, len, StandardCharsets.UTF_16LE).replace("\0", "");
    }

    public static short readDefaultLangId(Pointer winUsbHandle) {
        byte[] buf = new byte[64];
        IntByReference xfer = new IntByReference();
        if (WinUsb.INSTANCE.WinUsb_GetDescriptor(winUsbHandle, (byte) 0x03, (byte) 0, (short) 0, buf, buf.length, xfer)
                && xfer.getValue() >= 4) {
            return (short) ((buf[2] & 0xFF) | ((buf[3] & 0xFF) << 8));
        }
        return 0x0409;
    }

    private WinUsbNative() {}
}
