package info.martinmarinov.usbxfer;

import android.hardware.usb.UsbDeviceConnection;
import android.hardware.usb.UsbEndpoint;

import java.io.IOException;

/**
 * Windows WinUSB bulk IN streaming implementation replacing Linux usbfs ioctl URBs.
 */
public class UsbBulkSource implements ByteSource {
    private static final int READ_TIMEOUT_MS = 500;
    private static final int ERROR_SEM_TIMEOUT = 121;

    private final UsbDeviceConnection usbDeviceConnection;
    private final UsbEndpoint usbEndpoint;
    private final AlternateUsbInterface usbInterface;
    private final byte[] buffer;
    private volatile boolean open = false;

    public UsbBulkSource(UsbDeviceConnection usbDeviceConnection, UsbEndpoint usbEndpoint,
                         AlternateUsbInterface usbInterface, int numRequests, int numPacketsPerReq) {
        this.usbDeviceConnection = usbDeviceConnection;
        this.usbEndpoint = usbEndpoint;
        this.usbInterface = usbInterface;
        int pktSize = Math.max(512, usbEndpoint.getMaxPacketSize());
        int bufSize = Math.max(16 * 1024, Math.min(64 * 1024, numPacketsPerReq * pktSize * 4));
        this.buffer = new byte[bufSize];
    }

    @Override
    public void open() throws IOException {
        usbDeviceConnection.claimInterface(usbInterface.getUsbInterface(), true);
        if (usbInterface.getAlternateSettings() != 0) {
            usbDeviceConnection.setInterface(usbInterface.getUsbInterface());
        }
        usbDeviceConnection.resetPipe(usbEndpoint.getAddress());
        open = true;
    }

    @Override
    public void readNext(ByteSink sink) throws IOException, InterruptedException {
        if (!open) return;
        int n = usbDeviceConnection.bulkTransfer(usbEndpoint, buffer, 0, buffer.length, READ_TIMEOUT_MS);
        if (n > 0) {
            sink.consume(buffer, n);
        } else if (n == -ERROR_SEM_TIMEOUT || n == 0) {
            // Normal timeout when demod is unlocked or idle
            Thread.sleep(20);
        } else {
            if (!open || Thread.currentThread().isInterrupted()) return;
            Thread.sleep(50);
        }
    }

    @Override
    public void close() throws IOException {
        open = false;
        usbDeviceConnection.releaseInterface(usbInterface.getUsbInterface());
    }
}
