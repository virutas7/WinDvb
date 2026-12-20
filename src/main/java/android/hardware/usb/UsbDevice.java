package android.hardware.usb;

import java.util.List;

public class UsbDevice {
    private final String devicePath;
    private final int vendorId;
    private final int productId;
    private final String manufacturerName;
    private final String productName;
    private final String serialNumber;
    private final byte[] rawDescriptors;
    private final List<UsbInterface> interfaces;

    public UsbDevice(String devicePath, int vendorId, int productId,
                     String manufacturerName, String productName, String serialNumber,
                     byte[] rawDescriptors, List<UsbInterface> interfaces) {
        this.devicePath = devicePath;
        this.vendorId = vendorId;
        this.productId = productId;
        this.manufacturerName = manufacturerName;
        this.productName = productName;
        this.serialNumber = serialNumber;
        this.rawDescriptors = rawDescriptors;
        this.interfaces = interfaces;
    }

    public String getDeviceName() { return devicePath; }
    public String getDevicePath() { return devicePath; }
    public int getVendorId() { return vendorId; }
    public int getProductId() { return productId; }
    public String getManufacturerName() { return manufacturerName; }
    public String getProductName() { return productName; }
    public String getSerialNumber() { return serialNumber; }
    public byte[] getRawDescriptors() { return rawDescriptors; }
    public int getInterfaceCount() { return interfaces.size(); }
    public UsbInterface getInterface(int index) { return interfaces.get(index); }

    @Override
    public boolean equals(Object o) {
        if (this == o) return true;
        if (!(o instanceof UsbDevice)) return false;
        return devicePath.equalsIgnoreCase(((UsbDevice) o).devicePath);
    }

    @Override
    public int hashCode() {
        return devicePath.toLowerCase().hashCode();
    }

    @Override
    public String toString() {
        return String.format("UsbDevice[0x%04X:0x%04X %s %s]", vendorId, productId, manufacturerName, productName);
    }
}
