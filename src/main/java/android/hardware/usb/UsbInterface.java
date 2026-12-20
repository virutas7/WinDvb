package android.hardware.usb;

import java.util.List;

public class UsbInterface {
    private final int id;
    private final int alternateSetting;
    private final int interfaceClass;
    private final int interfaceSubclass;
    private final int interfaceProtocol;
    private final List<UsbEndpoint> endpoints;

    public UsbInterface(int id, int alternateSetting, int interfaceClass, int interfaceSubclass,
                        int interfaceProtocol, List<UsbEndpoint> endpoints) {
        this.id = id;
        this.alternateSetting = alternateSetting;
        this.interfaceClass = interfaceClass;
        this.interfaceSubclass = interfaceSubclass;
        this.interfaceProtocol = interfaceProtocol;
        this.endpoints = endpoints;
    }

    public int getId() { return id; }
    public int getAlternateSetting() { return alternateSetting; }
    public int getInterfaceClass() { return interfaceClass; }
    public int getInterfaceSubclass() { return interfaceSubclass; }
    public int getInterfaceProtocol() { return interfaceProtocol; }
    public int getEndpointCount() { return endpoints.size(); }
    public UsbEndpoint getEndpoint(int index) { return endpoints.get(index); }
}
