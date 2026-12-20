package android.hardware.usb;

import android.app.PendingIntent;
import com.sun.jna.ptr.IntByReference;
import com.windvb.winusb.WinUsbNative;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

public class UsbManager {
    public static final String EXTRA_DEVICE = "device";
    public static final String EXTRA_PERMISSION_GRANTED = "permission";

    public HashMap<String, UsbDevice> getDeviceList() {
        HashMap<String, UsbDevice> map = new HashMap<>();
        Set<String> seenPaths = new HashSet<>();
        for (String guid : WinUsbNative.discoverWinUsbGuids()) {
            for (String path : WinUsbNative.enumerateDevicePaths(guid)) {
                String norm = path.toLowerCase();
                if (!seenPaths.add(norm)) continue;
                UsbDevice dev = probeDevice(path);
                if (dev != null) {
                    map.put(path, dev);
                }
            }
        }
        return map;
    }

    public boolean hasPermission(UsbDevice device) {
        return true; // WinUSB requires no Android runtime permission dialog
    }

    public void requestPermission(UsbDevice device, PendingIntent pi) {
        // No-op on Windows
    }

    public UsbDeviceConnection openDevice(UsbDevice device) {
        WinUsbNative.WinUsbHandle h = WinUsbNative.open(device.getDevicePath());
        if (h == null) return null;
        return new UsbDeviceConnection(device, h);
    }

    private static UsbDevice probeDevice(String path) {
        WinUsbNative.WinUsbHandle h = WinUsbNative.open(path);
        if (h == null) return null;
        try {
            byte[] devDesc = new byte[18];
            IntByReference xfer = new IntByReference();
            if (!WinUsbNative.WinUsb.INSTANCE.WinUsb_GetDescriptor(
                    h.winUsbHandle, (byte) 0x01, (byte) 0, (short) 0, devDesc, devDesc.length, xfer)
                    || xfer.getValue() < 18) {
                return null;
            }

            int vid = (devDesc[8] & 0xFF) | ((devDesc[9] & 0xFF) << 8);
            int pid = (devDesc[10] & 0xFF) | ((devDesc[11] & 0xFF) << 8);
            short langId = WinUsbNative.readDefaultLangId(h.winUsbHandle);
            String manuf = WinUsbNative.readStringDescriptor(h.winUsbHandle, devDesc[14], langId);
            String prod = WinUsbNative.readStringDescriptor(h.winUsbHandle, devDesc[15], langId);
            String serial = WinUsbNative.readStringDescriptor(h.winUsbHandle, devDesc[16], langId);

            // Read full configuration descriptor (contains interfaces + endpoints)
            byte[] cfgHdr = new byte[9];
            byte[] cfgDesc = new byte[0];
            if (WinUsbNative.WinUsb.INSTANCE.WinUsb_GetDescriptor(
                    h.winUsbHandle, (byte) 0x02, (byte) 0, (short) 0, cfgHdr, cfgHdr.length, xfer)
                    && xfer.getValue() >= 4) {
                int totalLen = (cfgHdr[2] & 0xFF) | ((cfgHdr[3] & 0xFF) << 8);
                if (totalLen >= 9 && totalLen <= 4096) {
                    cfgDesc = new byte[totalLen];
                    WinUsbNative.WinUsb.INSTANCE.WinUsb_GetDescriptor(
                            h.winUsbHandle, (byte) 0x02, (byte) 0, (short) 0, cfgDesc, cfgDesc.length, xfer);
                }
            }

            // Combine device + config descriptors as Android's getRawDescriptors() does
            byte[] raw = new byte[devDesc.length + cfgDesc.length];
            System.arraycopy(devDesc, 0, raw, 0, devDesc.length);
            System.arraycopy(cfgDesc, 0, raw, devDesc.length, cfgDesc.length);

            List<UsbInterface> interfaces = parseInterfaces(cfgDesc);

            // On Windows usbccgp, MI_00 iProduct is overridden as "Bulk-In, Interface".
            // For RTL2832U (0BDA:2838) devices, read authoritative 24C02 EEPROM strings.
            if (vid == 0x0BDA && pid == 0x2838 && !"Blog V4".equals(prod)) {
                String[] eepStrings = tryReadRtl2832EepromStrings(h);
                if (eepStrings != null) {
                    if (!eepStrings[0].isEmpty()) manuf = eepStrings[0];
                    if (!eepStrings[1].isEmpty()) prod = eepStrings[1];
                    if (!eepStrings[2].isEmpty()) serial = eepStrings[2];
                }
            }

            return new UsbDevice(path, vid, pid, manuf, prod, serial, raw, interfaces);
        } finally {
            h.close();
        }
    }

    private static List<UsbInterface> parseInterfaces(byte[] cfg) {
        List<UsbInterface> result = new ArrayList<>();
        int off = 0;
        int curId = -1, curAlt = 0, curCls = 0, curSub = 0, curProto = 0;
        List<UsbEndpoint> curEps = null;

        while (off + 2 <= cfg.length) {
            int len = cfg[off] & 0xFF;
            int type = cfg[off + 1] & 0xFF;
            if (len < 2 || off + len > cfg.length) break;

            if (type == 0x04 && len >= 9) { // Interface descriptor
                if (curEps != null) {
                    result.add(new UsbInterface(curId, curAlt, curCls, curSub, curProto, curEps));
                }
                curId = cfg[off + 2] & 0xFF;
                curAlt = cfg[off + 3] & 0xFF;
                curCls = cfg[off + 5] & 0xFF;
                curSub = cfg[off + 6] & 0xFF;
                curProto = cfg[off + 7] & 0xFF;
                curEps = new ArrayList<>();
            } else if (type == 0x05 && len >= 7 && curEps != null) { // Endpoint descriptor
                int addr = cfg[off + 2] & 0xFF;
                int attr = cfg[off + 3] & 0xFF;
                int maxPkt = (cfg[off + 4] & 0xFF) | ((cfg[off + 5] & 0xFF) << 8);
                int interval = cfg[off + 6] & 0xFF;
                curEps.add(new UsbEndpoint(addr, attr, maxPkt, interval));
            }
            off += len;
        }
        if (curEps != null) {
            result.add(new UsbInterface(curId, curAlt, curCls, curSub, curProto, curEps));
        }
        return result;
    }

    private static String[] tryReadRtl2832EepromStrings(WinUsbNative.WinUsbHandle h) {
        try {
            byte[] eep = new byte[128];
            WinUsbNative.WINUSB_SETUP_PACKET.ByValue wr = new WinUsbNative.WINUSB_SETUP_PACKET.ByValue();
            wr.RequestType = 0x40;
            wr.Request = 0;
            wr.Value = (short) 0x00A0;
            wr.Index = (short) 0x0610; // CMD_I2C_DA_WR
            wr.Length = 1;
            IntByReference xfer = new IntByReference();
            if (!WinUsbNative.WinUsb.INSTANCE.WinUsb_ControlTransfer(h.winUsbHandle, wr, new byte[]{0x00}, 1, xfer, null)) {
                return null;
            }
            WinUsbNative.WINUSB_SETUP_PACKET.ByValue rd = new WinUsbNative.WINUSB_SETUP_PACKET.ByValue();
            rd.RequestType = (byte) 0xC0;
            rd.Request = 0;
            rd.Value = (short) 0x00A0;
            rd.Index = (short) 0x0600; // CMD_I2C_DA_RD
            rd.Length = 1;
            byte[] b = new byte[1];
            for (int i = 0; i < eep.length; i++) {
                if (!WinUsbNative.WinUsb.INSTANCE.WinUsb_ControlTransfer(h.winUsbHandle, rd, b, 1, xfer, null)) {
                    return null;
                }
                eep[i] = b[0];
            }
            if ((eep[1] & 0xFF) != 0x32 || (eep[10] & 0xFF) != 0x03) return null;
            int[] pos = new int[]{9};
            String manuf = parseEepStr(eep, pos);
            String prod = parseEepStr(eep, pos);
            String ser = parseEepStr(eep, pos);
            return new String[]{manuf, prod, ser};
        } catch (Exception e) {
            return null;
        }
    }

    private static String parseEepStr(byte[] eep, int[] posRef) {
        int pos = posRef[0];
        if (pos + 2 > eep.length) return "";
        int len = eep[pos] & 0xFF;
        int type = eep[pos + 1] & 0xFF;
        if (type != 0x03 || len < 2 || pos + len > eep.length) return "";
        String s = new String(eep, pos + 2, len - 2, StandardCharsets.UTF_16LE).replace("\0", "");
        posRef[0] = pos + len;
        return s;
    }
}
