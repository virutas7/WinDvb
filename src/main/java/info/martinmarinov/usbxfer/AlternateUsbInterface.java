package info.martinmarinov.usbxfer;

import android.hardware.usb.UsbDeviceConnection;
import android.hardware.usb.UsbInterface;

import java.util.ArrayList;
import java.util.List;

public class AlternateUsbInterface {
    public static List<AlternateUsbInterface> forUsbInterface(UsbDeviceConnection deviceConnection, UsbInterface usbInterface) {
        byte[] raw = deviceConnection.getRawDescriptors();
        List<AlternateUsbInterface> list = new ArrayList<>(2);
        int off = 0;
        while (raw != null && off + 2 <= raw.length) {
            int len = raw[off] & 0xFF;
            int type = raw[off + 1] & 0xFF;
            if (len < 2 || off + len > raw.length) break;
            if (type == 0x04 && len >= 4) {
                int ifNum = raw[off + 2] & 0xFF;
                int alt = raw[off + 3] & 0xFF;
                if (ifNum == usbInterface.getId()) {
                    list.add(new AlternateUsbInterface(usbInterface, alt));
                }
            }
            off += len;
        }
        if (list.isEmpty()) {
            list.add(new AlternateUsbInterface(usbInterface, usbInterface.getAlternateSetting()));
        }
        return list;
    }

    private final UsbInterface usbInterface;
    private final int alternateSettings;

    AlternateUsbInterface(UsbInterface usbInterface, int alternateSettings) {
        this.usbInterface = usbInterface;
        this.alternateSettings = alternateSettings;
    }

    public UsbInterface getUsbInterface() { return usbInterface; }
    public int getAlternateSettings() { return alternateSettings; }
}
