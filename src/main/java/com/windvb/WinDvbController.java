package com.windvb;

import android.content.Context;
import info.martinmarinov.drivers.DeliverySystem;
import info.martinmarinov.drivers.DeviceFilter;
import info.martinmarinov.drivers.DvbCapabilities;
import info.martinmarinov.drivers.DvbDevice;
import info.martinmarinov.drivers.DvbException;
import info.martinmarinov.drivers.DvbStatus;
import info.martinmarinov.drivers.usb.DvbUsbDevice;
import info.martinmarinov.drivers.usb.DvbUsbDeviceRegistry;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Date;
import java.util.List;
import java.util.Set;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * Central DVB device controller bridging AndroidDvbDriver's DvbUsbDeviceRegistry to Windows WinUSB,
 * live MPEG-TS fan-out streaming, channel scanning, and TS recording.
 */
public final class WinDvbController {

    public static final class DeviceInfo {
        public final int index;
        public final String name;
        public final int vendorId;
        public final int productId;
        public final boolean isBlogV4;

        public DeviceInfo(int index, String name, int vendorId, int productId, boolean isBlogV4) {
            this.index = index;
            this.name = name;
            this.vendorId = vendorId;
            this.productId = productId;
            this.isBlogV4 = isBlogV4;
        }
    }

    public static final class LiveStatus {
        public boolean open;
        public String deviceName = "";
        public String debugString = "";
        public boolean isBlogV4;
        public long freqHz;
        public long bandwidthHz;
        public String deliverySystem = "DVBT";
        public boolean hasSignal, hasCarrier, hasViterbi, hasSync, hasLock;
        public double snrDb;
        public int rfStrengthPct;
        public int ber;
        public double bitrateMbps;
        public long validTsPackets;
        public boolean recording;
        public String recordingFile = "";
        public boolean scanning;
        public int scanProgressPct;
        public String scanStatusText = "";
        public List<String> supportedSystems = Collections.emptyList();
        public List<MpegTsServiceScanner.ServiceInfo> liveServices = Collections.emptyList();
    }

    private final Context context = new Context();
    private final MpegTsServiceScanner tsScanner = new MpegTsServiceScanner();
    private final List<OutputStream> streamClients = new CopyOnWriteArrayList<>();
    private final List<MpegTsServiceScanner.ServiceInfo> savedChannels = new CopyOnWriteArrayList<>();

    private DvbDevice activeDevice;
    private Thread tsReaderThread;
    private final AtomicBoolean runningStream = new AtomicBoolean(false);
    private final AtomicBoolean scanCancel = new AtomicBoolean(false);
    private Thread scanThread;

    private volatile long currentFreqHz = 586_000_000L;
    private volatile long currentBwHz = 8_000_000L;
    private volatile DeliverySystem currentSys = DeliverySystem.DVBT;
    private volatile double lastBitrateMbps = 0.0;
    private volatile boolean scanning = false;
    private volatile int scanProgressPct = 0;
    private volatile String scanStatusText = "";

    private volatile FileOutputStream recordOut = null;
    private volatile String recordFileName = "";

    public List<DeviceInfo> listDevices() {
        List<DeviceInfo> out = new ArrayList<>();
        try {
            List<DvbDevice> devs = DvbUsbDeviceRegistry.getUsbDvbDevices(context);
            for (int i = 0; i < devs.size(); i++) {
                DvbDevice d = devs.get(i);
                DeviceFilter f = d.getDeviceFilter();
                boolean v4 = (d instanceof DvbUsbDevice) && ((DvbUsbDevice) d).isRtlSdrBlogV4;
                String label = v4 ? "RTL-SDR Blog V4 (RTL2832U + R828D)" : f.getName();
                out.add(new DeviceInfo(i, label, f.getVendorId(), f.getProductId(), v4));
            }
        } catch (DvbException e) {
            System.err.println("[WinDvb] Device scan error: " + e.getMessage());
        }
        return out;
    }

    public synchronized void openDevice(int index) throws DvbException {
        closeDevice();
        List<DvbDevice> devs = DvbUsbDeviceRegistry.getUsbDvbDevices(context);
        if (devs.isEmpty()) {
            throw new DvbException(DvbException.ErrorCode.NO_DVB_DEVICES_FOUND,
                    "No WinUSB DVB-T/T2/C devices detected. Bind your dongle to WinUSB using Zadig.");
        }
        if (index < 0 || index >= devs.size()) index = 0;
        DvbDevice dev = devs.get(index);
        dev.open();
        dev.disablePidFilter();
        activeDevice = dev;
        startTsPump(dev);
    }

    public synchronized void closeDevice() {
        stopScan();
        stopRecording();
        runningStream.set(false);
        if (tsReaderThread != null) {
            tsReaderThread.interrupt();
            tsReaderThread = null;
        }
        for (OutputStream os : streamClients) {
            try { os.close(); } catch (IOException ignored) {}
        }
        streamClients.clear();
        if (activeDevice != null) {
            try { activeDevice.close(); } catch (IOException ignored) {}
            activeDevice = null;
        }
    }

    public synchronized void tune(long freqHz, long bwHz, DeliverySystem sys) throws DvbException {
        if (activeDevice == null) {
            openDevice(0);
        }
        activeDevice.tune(freqHz, bwHz, sys);
        activeDevice.disablePidFilter();
        currentFreqHz = freqHz;
        currentBwHz = bwHz;
        currentSys = sys;
        tsScanner.reset(freqHz, bwHz, sys.name());
    }

    private void startTsPump(DvbDevice dev) throws DvbException {
        runningStream.set(true);
        InputStream tsIn = dev.getTransportStream(new DvbDevice.StreamCallback() {
            @Override
            public void onStreamException(IOException exception) {
                System.err.println("[WinDvb] TS stream error: " + exception.getMessage());
            }

            @Override
            public void onStoppedStreaming() {}
        });

        tsReaderThread = new Thread(() -> {
            byte[] buf = new byte[32 * 1024];
            long windowStart = System.currentTimeMillis();
            long windowBytes = 0;
            try {
                while (runningStream.get() && !Thread.currentThread().isInterrupted()) {
                    int n = tsIn.read(buf);
                    if (n < 0) break;
                    if (n == 0) continue;

                    tsScanner.feed(buf, n);
                    windowBytes += n;
                    long now = System.currentTimeMillis();
                    if (now - windowStart >= 1000) {
                        lastBitrateMbps = (windowBytes * 8.0) / ((now - windowStart) * 1000.0);
                        windowBytes = 0;
                        windowStart = now;
                    }

                    // Write to recorder if active
                    FileOutputStream rec = recordOut;
                    if (rec != null) {
                        try { rec.write(buf, 0, n); } catch (IOException ignored) {}
                    }

                    // Fan-out to connected HTTP/VLC/browser clients
                    for (OutputStream client : streamClients) {
                        try {
                            client.write(buf, 0, n);
                        } catch (IOException e) {
                            streamClients.remove(client);
                            try { client.close(); } catch (IOException ignored) {}
                        }
                    }
                }
            } catch (IOException ignored) {
            } finally {
                lastBitrateMbps = 0.0;
                try { tsIn.close(); } catch (IOException ignored) {}
            }
        }, "WinDvb-TsPump");
        tsReaderThread.setDaemon(true);
        tsReaderThread.start();
    }

    public void addStreamClient(OutputStream os) {
        streamClients.add(os);
    }

    public void removeStreamClient(OutputStream os) {
        streamClients.remove(os);
    }

    public synchronized String startRecording() throws IOException {
        if (recordOut != null) return recordFileName;
        File dir = new File("recordings");
        dir.mkdirs();
        String ts = new SimpleDateFormat("yyyyMMdd_HHmmss").format(new Date());
        String name = String.format("windvb_%dMHz_%s.ts", currentFreqHz / 1_000_000L, ts);
        File file = new File(dir, name);
        recordOut = new FileOutputStream(file);
        recordFileName = file.getPath();
        return recordFileName;
    }

    public synchronized void stopRecording() {
        if (recordOut != null) {
            try { recordOut.flush(); recordOut.close(); } catch (IOException ignored) {}
            recordOut = null;
            recordFileName = "";
        }
    }

    public void startUhfScan(int startCh, int endCh, long bwHz, DeliverySystem sys) throws DvbException {
        if (scanning) return;
        if (activeDevice == null) openDevice(0);
        scanCancel.set(false);
        scanning = true;
        scanProgressPct = 0;
        savedChannels.clear();

        scanThread = new Thread(() -> {
            try {
                int total = Math.max(1, endCh - startCh + 1);
                for (int ch = startCh; ch <= endCh && !scanCancel.get(); ch++) {
                    long freqHz = (306L + ch * 8L) * 1_000_000L;
                    scanStatusText = String.format("Scanning Ch %d (%d MHz)...", ch, freqHz / 1_000_000L);
                    scanProgressPct = ((ch - startCh) * 100) / total;
                    try {
                        tune(freqHz, bwHz, sys);
                        boolean locked = false;
                        for (int w = 0; w < 10 && !scanCancel.get(); w++) {
                            Thread.sleep(250);
                            Set<DvbStatus> st = activeDevice.getStatus();
                            if (st.contains(DvbStatus.FE_HAS_LOCK)) {
                                locked = true;
                                break;
                            }
                        }
                        if (locked) {
                            scanStatusText = String.format("Ch %d (%d MHz) LOCKED — reading PAT/SDT...", ch, freqHz / 1_000_000L);
                            Thread.sleep(3000);
                            for (MpegTsServiceScanner.ServiceInfo svc : tsScanner.getServices()) {
                                savedChannels.add(svc);
                            }
                        }
                    } catch (Exception e) {
                        System.err.println("[Scan] Ch " + ch + " error: " + e.getMessage());
                    }
                }
                scanProgressPct = 100;
                scanStatusText = "Scan complete: " + savedChannels.size() + " channels found.";
            } finally {
                scanning = false;
            }
        }, "WinDvb-Scanner");
        scanThread.setDaemon(true);
        scanThread.start();
    }

    public void stopScan() {
        scanCancel.set(true);
        if (scanThread != null) {
            scanThread.interrupt();
            scanThread = null;
        }
        scanning = false;
    }

    public List<MpegTsServiceScanner.ServiceInfo> getSavedChannels() {
        return Collections.unmodifiableList(savedChannels);
    }

    public LiveStatus getLiveStatus() {
        LiveStatus s = new LiveStatus();
        DvbDevice dev = activeDevice;
        s.open = dev != null;
        s.freqHz = currentFreqHz;
        s.bandwidthHz = currentBwHz;
        s.deliverySystem = currentSys.name();
        s.bitrateMbps = lastBitrateMbps;
        s.validTsPackets = tsScanner.getTotalPackets();
        s.recording = recordOut != null;
        s.recordingFile = recordFileName;
        s.scanning = scanning;
        s.scanProgressPct = scanProgressPct;
        s.scanStatusText = scanStatusText;
        s.liveServices = tsScanner.getServices();

        if (dev != null) {
            s.isBlogV4 = (dev instanceof DvbUsbDevice) && ((DvbUsbDevice) dev).isRtlSdrBlogV4;
            s.deviceName = s.isBlogV4 ? "RTL-SDR Blog V4 (RTL2832U + R828D)" : dev.getDeviceFilter().getName();
            s.debugString = dev.getDebugString();
            try {
                DvbCapabilities caps = dev.readCapabilities();
                List<String> sysList = new ArrayList<>();
                for (DeliverySystem ds : caps.getSupportedDeliverySystems()) sysList.add(ds.name());
                s.supportedSystems = sysList;
            } catch (Exception ignored) {}
            try {
                Set<DvbStatus> st = dev.getStatus();
                s.hasSignal = st.contains(DvbStatus.FE_HAS_SIGNAL);
                s.hasCarrier = st.contains(DvbStatus.FE_HAS_CARRIER);
                s.hasViterbi = st.contains(DvbStatus.FE_HAS_VITERBI);
                s.hasSync = st.contains(DvbStatus.FE_HAS_SYNC);
                s.hasLock = st.contains(DvbStatus.FE_HAS_LOCK);
            } catch (Exception ignored) {}
            try { s.snrDb = dev.readSnr() / 10.0; } catch (Exception ignored) {}
            try { s.rfStrengthPct = dev.readRfStrengthPercentage(); } catch (Exception ignored) {}
            try { s.ber = dev.readBitErrorRate(); } catch (Exception ignored) {}
        }
        return s;
    }
}
