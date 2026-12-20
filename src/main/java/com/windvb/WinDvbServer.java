package com.windvb;

import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;
import info.martinmarinov.drivers.DeliverySystem;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.URLDecoder;
import java.nio.charset.StandardCharsets;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.Executors;

/**
 * Embedded HTTP API + Live MPEG-TS Streaming Server + Web Player UI host.
 */
public final class WinDvbServer {
    private final WinDvbController controller;
    private final int port;
    private HttpServer server;

    public WinDvbServer(WinDvbController controller, int port) {
        this.controller = controller;
        this.port = port;
    }

    public void start() throws IOException {
        server = HttpServer.create(new InetSocketAddress("127.0.0.1", port), 0);
        server.setExecutor(Executors.newCachedThreadPool());

        server.createContext("/", this::handleIndex);
        server.createContext("/api/devices", this::handleDevices);
        server.createContext("/api/open", this::handleOpen);
        server.createContext("/api/close", this::handleClose);
        server.createContext("/api/tune", this::handleTune);
        server.createContext("/api/status", this::handleStatus);
        server.createContext("/api/channels", this::handleChannels);
        server.createContext("/api/scan/start", this::handleScanStart);
        server.createContext("/api/scan/stop", this::handleScanStop);
        server.createContext("/api/record/start", this::handleRecordStart);
        server.createContext("/api/record/stop", this::handleRecordStop);
        server.createContext("/stream.ts", this::handleStream);
        server.createContext("/playlist.m3u", this::handlePlaylist);

        server.start();
    }

    public void stop() {
        if (server != null) server.stop(0);
    }

    private void handleIndex(HttpExchange ex) throws IOException {
        try (InputStream is = WinDvbServer.class.getResourceAsStream("/web/index.html")) {
            if (is == null) {
                sendText(ex, 404, "text/plain", "UI resource not found");
                return;
            }
            ByteArrayOutputStream bos = new ByteArrayOutputStream();
            byte[] buf = new byte[8192];
            int n;
            while ((n = is.read(buf)) > 0) bos.write(buf, 0, n);
            byte[] body = bos.toByteArray();
            ex.getResponseHeaders().set("Content-Type", "text/html; charset=utf-8");
            ex.sendResponseHeaders(200, body.length);
            try (OutputStream os = ex.getResponseBody()) { os.write(body); }
        }
    }

    private void handleDevices(HttpExchange ex) throws IOException {
        List<WinDvbController.DeviceInfo> list = controller.listDevices();
        StringBuilder sb = new StringBuilder("[");
        for (int i = 0; i < list.size(); i++) {
            WinDvbController.DeviceInfo d = list.get(i);
            if (i > 0) sb.append(',');
            sb.append(String.format("{\"index\":%d,\"name\":\"%s\",\"vid\":\"0x%04X\",\"pid\":\"0x%04X\",\"isBlogV4\":%b}",
                    d.index, esc(d.name), d.vendorId, d.productId, d.isBlogV4));
        }
        sb.append(']');
        sendText(ex, 200, "application/json", sb.toString());
    }

    private void handleOpen(HttpExchange ex) throws IOException {
        Map<String, String> q = parseQuery(ex.getRequestURI().getRawQuery());
        int idx = parseInt(q.get("index"), 0);
        try {
            controller.openDevice(idx);
            sendText(ex, 200, "application/json", "{\"ok\":true}");
        } catch (Exception e) {
            sendText(ex, 500, "application/json", "{\"ok\":false,\"error\":\"" + esc(e.getMessage()) + "\"}");
        }
    }

    private void handleClose(HttpExchange ex) throws IOException {
        controller.closeDevice();
        sendText(ex, 200, "application/json", "{\"ok\":true}");
    }

    private void handleTune(HttpExchange ex) throws IOException {
        Map<String, String> q = parseQuery(ex.getRequestURI().getRawQuery());
        long freqHz = parseLong(q.get("freq"), 586_000_000L);
        if (freqHz < 2000) freqHz *= 1_000_000L; // allow MHz shorthand
        long bwHz = parseLong(q.get("bw"), 8_000_000L);
        if (bwHz < 100) bwHz *= 1_000_000L;
        DeliverySystem sys = DeliverySystem.DVBT;
        String sysStr = q.get("sys");
        if ("DVBT2".equalsIgnoreCase(sysStr)) sys = DeliverySystem.DVBT2;
        else if ("DVBC".equalsIgnoreCase(sysStr)) sys = DeliverySystem.DVBC;

        try {
            controller.tune(freqHz, bwHz, sys);
            sendText(ex, 200, "application/json", "{\"ok\":true}");
        } catch (Exception e) {
            sendText(ex, 500, "application/json", "{\"ok\":false,\"error\":\"" + esc(e.getMessage()) + "\"}");
        }
    }

    private void handleStatus(HttpExchange ex) throws IOException {
        WinDvbController.LiveStatus s = controller.getLiveStatus();
        StringBuilder sb = new StringBuilder("{");
        sb.append("\"open\":").append(s.open)
          .append(",\"deviceName\":\"").append(esc(s.deviceName)).append("\"")
          .append(",\"debugString\":\"").append(esc(s.debugString)).append("\"")
          .append(",\"isBlogV4\":").append(s.isBlogV4)
          .append(",\"freqHz\":").append(s.freqHz)
          .append(",\"bandwidthHz\":").append(s.bandwidthHz)
          .append(",\"deliverySystem\":\"").append(esc(s.deliverySystem)).append("\"")
          .append(",\"hasSignal\":").append(s.hasSignal)
          .append(",\"hasCarrier\":").append(s.hasCarrier)
          .append(",\"hasViterbi\":").append(s.hasViterbi)
          .append(",\"hasSync\":").append(s.hasSync)
          .append(",\"hasLock\":").append(s.hasLock)
          .append(",\"snrDb\":").append(String.format(java.util.Locale.US, "%.1f", s.snrDb))
          .append(",\"rfStrengthPct\":").append(s.rfStrengthPct)
          .append(",\"ber\":").append(s.ber)
          .append(",\"bitrateMbps\":").append(String.format(java.util.Locale.US, "%.2f", s.bitrateMbps))
          .append(",\"validTsPackets\":").append(s.validTsPackets)
          .append(",\"recording\":").append(s.recording)
          .append(",\"recordingFile\":\"").append(esc(s.recordingFile)).append("\"")
          .append(",\"scanning\":").append(s.scanning)
          .append(",\"scanProgressPct\":").append(s.scanProgressPct)
          .append(",\"scanStatusText\":\"").append(esc(s.scanStatusText)).append("\"")
          .append(",\"supportedSystems\":[");
        for (int i = 0; i < s.supportedSystems.size(); i++) {
            if (i > 0) sb.append(',');
            sb.append('"').append(esc(s.supportedSystems.get(i))).append('"');
        }
        sb.append("],\"liveServices\":");
        appendServicesJson(sb, s.liveServices);
        sb.append('}');
        sendText(ex, 200, "application/json", sb.toString());
    }

    private void handleChannels(HttpExchange ex) throws IOException {
        StringBuilder sb = new StringBuilder();
        appendServicesJson(sb, controller.getSavedChannels());
        sendText(ex, 200, "application/json", sb.toString());
    }

    private void handleScanStart(HttpExchange ex) throws IOException {
        Map<String, String> q = parseQuery(ex.getRequestURI().getRawQuery());
        int startCh = parseInt(q.get("start"), 21);
        int endCh = parseInt(q.get("end"), 48);
        DeliverySystem sys = "DVBT2".equalsIgnoreCase(q.get("sys")) ? DeliverySystem.DVBT2 : DeliverySystem.DVBT;
        try {
            controller.startUhfScan(startCh, endCh, 8_000_000L, sys);
            sendText(ex, 200, "application/json", "{\"ok\":true}");
        } catch (Exception e) {
            sendText(ex, 500, "application/json", "{\"ok\":false,\"error\":\"" + esc(e.getMessage()) + "\"}");
        }
    }

    private void handleScanStop(HttpExchange ex) throws IOException {
        controller.stopScan();
        sendText(ex, 200, "application/json", "{\"ok\":true}");
    }

    private void handleRecordStart(HttpExchange ex) throws IOException {
        try {
            String path = controller.startRecording();
            sendText(ex, 200, "application/json", "{\"ok\":true,\"file\":\"" + esc(path) + "\"}");
        } catch (Exception e) {
            sendText(ex, 500, "application/json", "{\"ok\":false,\"error\":\"" + esc(e.getMessage()) + "\"}");
        }
    }

    private void handleRecordStop(HttpExchange ex) throws IOException {
        controller.stopRecording();
        sendText(ex, 200, "application/json", "{\"ok\":true}");
    }

    private void handleStream(HttpExchange ex) throws IOException {
        ex.getResponseHeaders().set("Content-Type", "video/mp2t");
        ex.getResponseHeaders().set("Cache-Control", "no-cache");
        ex.getResponseHeaders().set("Access-Control-Allow-Origin", "*");
        ex.sendResponseHeaders(200, 0); // chunked live stream
        OutputStream os = ex.getResponseBody();
        controller.addStreamClient(os);
        try {
            while (!Thread.currentThread().isInterrupted()) {
                Thread.sleep(1000);
            }
        } catch (InterruptedException ignored) {
        } finally {
            controller.removeStreamClient(os);
            try { os.close(); } catch (IOException ignored) {}
        }
    }

    private void handlePlaylist(HttpExchange ex) throws IOException {
        StringBuilder m3u = new StringBuilder("#EXTM3U\n");
        m3u.append("#EXTINF:-1,WinDvb Live Multiplex (Current Frequency)\n");
        m3u.append("http://127.0.0.1:").append(port).append("/stream.ts\n");
        sendText(ex, 200, "audio/x-mpegurl", m3u.toString());
    }

    private static void appendServicesJson(StringBuilder sb, List<MpegTsServiceScanner.ServiceInfo> list) {
        sb.append('[');
        for (int i = 0; i < list.size(); i++) {
            MpegTsServiceScanner.ServiceInfo s = list.get(i);
            if (i > 0) sb.append(',');
            sb.append(String.format("{\"sid\":%d,\"name\":\"%s\",\"provider\":\"%s\",\"scrambled\":%b,\"freqHz\":%d,\"bwHz\":%d,\"sys\":\"%s\"}",
                    s.serviceId, esc(s.name), esc(s.provider), s.scrambled, s.frequencyHz, s.bandwidthHz, esc(s.deliverySystem)));
        }
        sb.append(']');
    }

    private static void sendText(HttpExchange ex, int status, String contentType, String text) throws IOException {
        byte[] bytes = text.getBytes(StandardCharsets.UTF_8);
        ex.getResponseHeaders().set("Content-Type", contentType + "; charset=utf-8");
        ex.getResponseHeaders().set("Access-Control-Allow-Origin", "*");
        ex.sendResponseHeaders(status, bytes.length);
        try (OutputStream os = ex.getResponseBody()) { os.write(bytes); }
    }

    private static Map<String, String> parseQuery(String raw) {
        Map<String, String> map = new HashMap<>();
        if (raw == null || raw.isEmpty()) return map;
        for (String pair : raw.split("&")) {
            int eq = pair.indexOf('=');
            if (eq > 0) {
                String k = URLDecoder.decode(pair.substring(0, eq), StandardCharsets.UTF_8);
                String v = URLDecoder.decode(pair.substring(eq + 1), StandardCharsets.UTF_8);
                map.put(k, v);
            }
        }
        return map;
    }

    private static int parseInt(String s, int def) {
        try { return s != null ? Integer.parseInt(s) : def; } catch (Exception e) { return def; }
    }

    private static long parseLong(String s, long def) {
        try { return s != null ? Long.parseLong(s) : def; } catch (Exception e) { return def; }
    }

    private static String esc(String s) {
        if (s == null) return "";
        return s.replace("\\", "\\\\").replace("\"", "\\\"").replace("\n", " ").replace("\r", "");
    }
}
