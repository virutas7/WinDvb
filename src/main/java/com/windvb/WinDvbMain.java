package com.windvb;

import info.martinmarinov.drivers.DeliverySystem;

import java.awt.Desktop;
import java.net.URI;
import java.util.List;

/**
 * WinDvb entry point: Windows WinUSB DVB-T / DVB-T2 / DVB-C driver port & player.
 */
public final class WinDvbMain {

    public static void main(String[] args) throws Exception {
        int port = 8765;
        boolean openBrowser = true;
        boolean listOnly = false;
        long tuneMhz = -1;
        long bwMhz = 8;
        DeliverySystem sys = DeliverySystem.DVBT;

        for (int i = 0; i < args.length; i++) {
            switch (args[i]) {
                case "--list": listOnly = true; break;
                case "--no-browser": openBrowser = false; break;
                case "--port": if (i + 1 < args.length) port = Integer.parseInt(args[++i]); break;
                case "--tune": if (i + 1 < args.length) tuneMhz = Long.parseLong(args[++i]); break;
                case "--bw": if (i + 1 < args.length) bwMhz = Long.parseLong(args[++i]); break;
                case "--sys":
                    if (i + 1 < args.length) sys = DeliverySystem.valueOf(args[++i].toUpperCase());
                    break;
                case "--verbose": android.util.Log.verbose = true; break;
                case "--help":
                case "-h":
                    printHelp();
                    return;
            }
        }

        WinDvbController controller = new WinDvbController();
        Runtime.getRuntime().addShutdownHook(new Thread(controller::closeDevice, "WinDvb-Shutdown"));

        System.out.println("===================================================");
        System.out.println("  WinDvb v1.0.0 - Windows WinUSB DVB-T/T2/C Player ");
        System.out.println("  Port of AndroidDvbDriver + RTL-SDR Blog V4 native");
        System.out.println("===================================================");

        List<WinDvbController.DeviceInfo> devices = controller.listDevices();
        System.out.println("Detected WinUSB DVB devices: " + devices.size());
        for (WinDvbController.DeviceInfo d : devices) {
            System.out.printf("  [%d] %s (VID=0x%04X PID=0x%04X)%s%n",
                    d.index, d.name, d.vendorId, d.productId, d.isBlogV4 ? " [Blog V4 Bias-T OFF]" : "");
        }

        if (listOnly) return;

        if (tuneMhz > 0) {
            controller.openDevice(0);
            controller.tune(tuneMhz * 1_000_000L, bwMhz * 1_000_000L, sys);
            WinDvbController.LiveStatus st = controller.getLiveStatus();
            System.out.printf("Opened %s (%s) — tuned to %d MHz (%d MHz %s)%n",
                    st.deviceName, st.debugString, tuneMhz, bwMhz, sys);
            for (int sec = 0; sec < 5; sec++) {
                Thread.sleep(1000);
                st = controller.getLiveStatus();
                System.out.printf("  [%ds] Lock=%s Sig=%s Car=%s Sync=%s | SNR=%.1f dB | RF=%d%% | BER=%d | %.2f Mbps (%d TS pkts)%n",
                        sec + 1, st.hasLock, st.hasSignal, st.hasCarrier, st.hasSync,
                        st.snrDb, st.rfStrengthPct, st.ber, st.bitrateMbps, st.validTsPackets);
            }
            controller.closeDevice();
            return;
        }

        WinDvbServer server = new WinDvbServer(controller, port);
        server.start();
        String url = "http://127.0.0.1:" + port + "/";
        System.out.println("WinDvb Player UI running at: " + url);
        System.out.println("Live MPEG-TS stream URL    : " + url + "stream.ts");
        System.out.println("VLC M3U Playlist URL       : " + url + "playlist.m3u");
        System.out.println("Press Ctrl+C to stop.");

        if (openBrowser && Desktop.isDesktopSupported()) {
            try { Desktop.getDesktop().browse(new URI(url)); } catch (Exception ignored) {}
        }

        Thread.currentThread().join();
    }

    private static void printHelp() {
        System.out.println("Usage: java -jar WinDvb-all.jar [options]");
        System.out.println("  --list                  List all connected WinUSB DVB-T/T2/C devices and exit");
        System.out.println("  --tune <MHz>            Tune first device via CLI and print 5s live telemetry");
        System.out.println("  --bw <6|7|8>            Channel bandwidth in MHz (default: 8)");
        System.out.println("  --sys <DVBT|DVBT2|DVBC> Delivery system (default: DVBT)");
        System.out.println("  --port <port>           HTTP Player UI & TS server port (default: 8765)");
        System.out.println("  --no-browser            Start server without auto-opening browser");
        System.out.println("  --verbose               Enable verbose driver logs");
    }
}
