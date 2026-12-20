package android.hardware.usb;

import com.sun.jna.Native;
import com.sun.jna.ptr.IntByReference;
import com.windvb.winusb.WinUsbNative;

import java.util.Arrays;

public class UsbDeviceConnection {
    private final UsbDevice device;
    private final WinUsbNative.WinUsbHandle handle;
    private volatile boolean closed = false;

    public UsbDeviceConnection(UsbDevice device, WinUsbNative.WinUsbHandle handle) {
        this.device = device;
        this.handle = handle;
    }

    public WinUsbNative.WinUsbHandle getWinUsbHandle() {
        return handle;
    }

    public byte[] getRawDescriptors() {
        return device.getRawDescriptors();
    }

    public int getFileDescriptor() {
        return 1; // Non-negative placeholder; Windows uses WinUSB handle directly
    }

    public boolean claimInterface(UsbInterface intf, boolean force) {
        return !closed;
    }

    public boolean releaseInterface(UsbInterface intf) {
        return true;
    }

    public boolean setInterface(UsbInterface intf) {
        if (closed) return false;
        return WinUsbNative.WinUsb.INSTANCE.WinUsb_SetCurrentAlternateSetting(
                handle.winUsbHandle, (byte) intf.getAlternateSetting());
    }

    public int controlTransfer(int requestType, int request, int value, int index,
                               byte[] buffer, int length, int timeout) {
        return controlTransfer(requestType, request, value, index, buffer, 0, length, timeout);
    }

    public synchronized int controlTransfer(int requestType, int request, int value, int index,
                                            byte[] buffer, int offset, int length, int timeout) {
        if (closed) return -1;
        int len = Math.max(0, Math.min(length, buffer != null ? buffer.length - offset : 0));
        byte[] tmp = len > 0 ? new byte[len] : new byte[0];
        boolean isIn = (requestType & UsbConstants.USB_DIR_IN) != 0;
        if (!isIn && len > 0) {
            System.arraycopy(buffer, offset, tmp, 0, len);
        }

        WinUsbNative.WINUSB_SETUP_PACKET.ByValue pkt = new WinUsbNative.WINUSB_SETUP_PACKET.ByValue();
        pkt.RequestType = (byte) requestType;
        pkt.Request = (byte) request;
        pkt.Value = (short) value;
        pkt.Index = (short) index;
        pkt.Length = (short) len;

        IntByReference xfer = new IntByReference();
        boolean ok = WinUsbNative.WinUsb.INSTANCE.WinUsb_ControlTransfer(
                handle.winUsbHandle, pkt, tmp, len, xfer, null);
        if (!ok) {
            int err = Native.getLastError();
            return err > 0 ? -err : -1;
        }
        int transferred = xfer.getValue();
        if (isIn && transferred > 0 && buffer != null) {
            System.arraycopy(tmp, 0, buffer, offset, Math.min(transferred, len));
        }
        return transferred;
    }

    public int bulkTransfer(UsbEndpoint endpoint, byte[] buffer, int length, int timeout) {
        return bulkTransfer(endpoint, buffer, 0, length, timeout);
    }

    public int bulkTransfer(UsbEndpoint endpoint, byte[] buffer, int offset, int length, int timeout) {
        if (closed || endpoint == null) return -1;
        byte pipeId = (byte) endpoint.getAddress();
        if (timeout > 0) {
            IntByReference t = new IntByReference(timeout);
            WinUsbNative.WinUsb.INSTANCE.WinUsb_SetPipePolicy(
                    handle.winUsbHandle, pipeId, WinUsbNative.PIPE_TRANSFER_TIMEOUT, 4, t);
        }

        byte[] tmp = (offset == 0 && length == buffer.length) ? buffer : new byte[length];
        boolean isIn = endpoint.getDirection() == UsbConstants.USB_DIR_IN;
        if (!isIn && tmp != buffer) {
            System.arraycopy(buffer, offset, tmp, 0, length);
        }

        IntByReference xfer = new IntByReference();
        boolean ok = isIn
                ? WinUsbNative.WinUsb.INSTANCE.WinUsb_ReadPipe(handle.winUsbHandle, pipeId, tmp, length, xfer, null)
                : WinUsbNative.WinUsb.INSTANCE.WinUsb_WritePipe(handle.winUsbHandle, pipeId, tmp, length, xfer, null);
        if (!ok) {
            int err = Native.getLastError();
            return err > 0 ? -err : -1;
        }
        int transferred = xfer.getValue();
        if (isIn && tmp != buffer && transferred > 0) {
            System.arraycopy(tmp, 0, buffer, offset, Math.min(transferred, length));
        }
        return transferred;
    }

    public void resetPipe(int endpointAddress) {
        if (closed) return;
        byte pipe = (byte) endpointAddress;
        WinUsbNative.WinUsb.INSTANCE.WinUsb_ResetPipe(handle.winUsbHandle, pipe);
        WinUsbNative.WinUsb.INSTANCE.WinUsb_FlushPipe(handle.winUsbHandle, pipe);
    }

    public synchronized void close() {
        if (!closed) {
            closed = true;
            handle.close();
        }
    }
}
