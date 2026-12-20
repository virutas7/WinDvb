package android.hardware.usb;

public final class UsbConstants {
    public static final int USB_DIR_OUT = 0x00;
    public static final int USB_DIR_IN = 0x80;
    public static final int USB_ENDPOINT_DIR_MASK = 0x80;
    public static final int USB_TYPE_STANDARD = 0x00;
    public static final int USB_TYPE_CLASS = 0x20;
    public static final int USB_TYPE_VENDOR = 0x40;
    public static final int USB_TYPE_MASK = 0x60;
    public static final int USB_ENDPOINT_XFER_CONTROL = 0;
    public static final int USB_ENDPOINT_XFER_ISOC = 1;
    public static final int USB_ENDPOINT_XFER_BULK = 2;
    public static final int USB_ENDPOINT_XFER_INT = 3;
    public static final int USB_ENDPOINT_XFERTYPE_MASK = 0x03;

    private UsbConstants() {}
}
