package com.windvb;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.atomic.AtomicLong;

/**
 * Lightweight MPEG-TS (188-byte) sync detector + PAT (PID 0x0000) & SDT (PID 0x0011) service parser.
 */
public final class MpegTsServiceScanner {

    public static final class ServiceInfo {
        public final int serviceId;
        public final String name;
        public final String provider;
        public final int serviceType;
        public final boolean scrambled;
        public final long frequencyHz;
        public final long bandwidthHz;
        public final String deliverySystem;

        public ServiceInfo(int serviceId, String name, String provider, int serviceType, boolean scrambled,
                           long frequencyHz, long bandwidthHz, String deliverySystem) {
            this.serviceId = serviceId;
            this.name = name;
            this.provider = provider;
            this.serviceType = serviceType;
            this.scrambled = scrambled;
            this.frequencyHz = frequencyHz;
            this.bandwidthHz = bandwidthHz;
            this.deliverySystem = deliverySystem;
        }
    }

    private final Map<Integer, ServiceInfo> services = new ConcurrentHashMap<>();
    private final AtomicLong totalPackets = new AtomicLong();
    private final AtomicLong totalBytes = new AtomicLong();
    private final AtomicLong syncErrors = new AtomicLong();

    private final byte[] sdtBuf = new byte[4096];
    private int sdtLen = 0;
    private int sdtExpected = 0;
    private boolean sdtCollecting = false;

    private volatile long currentFreqHz;
    private volatile long currentBwHz;
    private volatile String currentSys = "DVBT";

    public void reset(long freqHz, long bwHz, String deliverySystem) {
        this.currentFreqHz = freqHz;
        this.currentBwHz = bwHz;
        this.currentSys = deliverySystem;
        this.services.clear();
        this.totalPackets.set(0);
        this.totalBytes.set(0);
        this.syncErrors.set(0);
        this.sdtCollecting = false;
        this.sdtLen = 0;
    }

    public long getTotalPackets() { return totalPackets.get(); }
    public long getTotalBytes() { return totalBytes.get(); }
    public long getSyncErrors() { return syncErrors.get(); }

    public List<ServiceInfo> getServices() {
        List<ServiceInfo> list = new ArrayList<>(services.values());
        list.sort((a, b) -> Integer.compare(a.serviceId, b.serviceId));
        return Collections.unmodifiableList(list);
    }

    public void feed(byte[] data, int length) {
        totalBytes.addAndGet(length);
        int pos = 0;
        while (pos + 188 <= length) {
            if ((data[pos] & 0xFF) != 0x47) {
                syncErrors.incrementAndGet();
                pos++;
                continue;
            }
            if (pos + 376 <= length && (data[pos + 188] & 0xFF) != 0x47) {
                syncErrors.incrementAndGet();
                pos++;
                continue;
            }
            parsePacket(data, pos);
            totalPackets.incrementAndGet();
            pos += 188;
        }
    }

    private void parsePacket(byte[] pkt, int off) {
        if ((pkt[off + 1] & 0x80) != 0) return; // TEI
        boolean pusi = (pkt[off + 1] & 0x40) != 0;
        int pid = ((pkt[off + 1] & 0x1F) << 8) | (pkt[off + 2] & 0xFF);
        int afc = (pkt[off + 3] >> 4) & 0x03;

        int payloadOff = off + 4;
        if (afc == 0 || afc == 2) return;
        if (afc == 3) {
            int afLen = pkt[payloadOff] & 0xFF;
            payloadOff += 1 + afLen;
            if (payloadOff >= off + 188) return;
        }
        int payloadLen = (off + 188) - payloadOff;
        if (pid == 0x0011) {
            handleSdt(pkt, payloadOff, payloadLen, pusi);
        }
    }

    private void handleSdt(byte[] buf, int off, int len, boolean pusi) {
        if (pusi) {
            if (len < 4) return;
            int pointer = buf[off] & 0xFF;
            int s = off + 1 + pointer;
            int avail = (off + len) - s;
            if (avail < 3) return;
            if ((buf[s] & 0xFF) != 0x42) { // SDT actual TS
                sdtCollecting = false;
                return;
            }
            int secLen = ((buf[s + 1] & 0x0F) << 8) | (buf[s + 2] & 0xFF);
            sdtExpected = secLen + 3;
            if (sdtExpected > sdtBuf.length) {
                sdtCollecting = false;
                return;
            }
            int copy = Math.min(avail, sdtExpected);
            System.arraycopy(buf, s, sdtBuf, 0, copy);
            sdtLen = copy;
            sdtCollecting = true;
        } else if (sdtCollecting) {
            int copy = Math.min(len, sdtExpected - sdtLen);
            if (copy > 0) {
                System.arraycopy(buf, off, sdtBuf, sdtLen, copy);
                sdtLen += copy;
            }
        }

        if (sdtCollecting && sdtLen >= sdtExpected) {
            sdtCollecting = false;
            parseSdtSection(sdtBuf, sdtExpected);
        }
    }

    private void parseSdtSection(byte[] sec, int len) {
        if (len < 15 || (sec[0] & 0xFF) != 0x42) return;
        int end = len - 4;
        int p = 11;
        while (p + 5 <= end) {
            int sid = ((sec[p] & 0xFF) << 8) | (sec[p + 1] & 0xFF);
            boolean freeCa = (sec[p + 3] & 0x10) != 0;
            int descLoopLen = ((sec[p + 3] & 0x0F) << 8) | (sec[p + 4] & 0xFF);
            p += 5;
            int descEnd = Math.min(end, p + descLoopLen);
            while (p + 2 <= descEnd) {
                int tag = sec[p] & 0xFF;
                int dLen = sec[p + 1] & 0xFF;
                p += 2;
                if (p + dLen > descEnd) break;
                if (tag == 0x48 && dLen >= 3) {
                    int svcType = sec[p] & 0xFF;
                    int provLen = sec[p + 1] & 0xFF;
                    int provOff = p + 2;
                    int nameLenOff = provOff + provLen;
                    if (nameLenOff < p + dLen) {
                        int nameLen = sec[nameLenOff] & 0xFF;
                        int nameOff = nameLenOff + 1;
                        if (nameOff + nameLen <= p + dLen) {
                            String prov = decodeDvbString(sec, provOff, provLen);
                            String name = decodeDvbString(sec, nameOff, nameLen);
                            if (!name.isEmpty()) {
                                services.put(sid, new ServiceInfo(
                                        sid, name, prov, svcType, freeCa,
                                        currentFreqHz, currentBwHz, currentSys));
                            }
                        }
                    }
                }
                p += dLen;
            }
        }
    }

    private static String decodeDvbString(byte[] buf, int off, int len) {
        if (len <= 0) return "";
        int start = off, count = len;
        java.nio.charset.Charset cs = StandardCharsets.ISO_8859_1;
        int first = buf[off] & 0xFF;
        if (first < 0x20) {
            if (first == 0x15) { cs = StandardCharsets.UTF_8; start++; count--; }
            else if (first == 0x10 && len >= 3) { start += 3; count -= 3; }
            else { start++; count--; }
        }
        if (count <= 0) return "";
        String raw = new String(buf, start, count, cs);
        StringBuilder sb = new StringBuilder(raw.length());
        for (int i = 0; i < raw.length(); i++) {
            char c = raw.charAt(i);
            if (c >= 0x20 && c != 0x86 && c != 0x87) sb.append(c);
        }
        return sb.toString().trim();
    }
}
