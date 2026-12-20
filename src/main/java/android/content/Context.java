package android.content;

import android.content.res.Resources;
import android.hardware.usb.UsbManager;

public class Context {
    public static final String USB_SERVICE = "usb";
    public static final int RECEIVER_EXPORTED = 0x2;

    private final Resources resources = new Resources();
    private final UsbManager usbManager = new UsbManager();

    public Resources getResources() {
        return resources;
    }

    public Object getSystemService(String name) {
        if (USB_SERVICE.equals(name)) {
            return usbManager;
        }
        return null;
    }

    public Intent registerReceiver(BroadcastReceiver receiver, IntentFilter filter) {
        return null;
    }

    public Intent registerReceiver(BroadcastReceiver receiver, IntentFilter filter, int flags) {
        return null;
    }

    public void unregisterReceiver(BroadcastReceiver receiver) {}
}
