using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace WinDvb.Core.Ts;

public sealed class SavedChannel
{
    public int ServiceId { get; set; }
    public string Name { get; set; } = "";
    public string Provider { get; set; } = "";
    public bool Scrambled { get; set; }
    public bool Favorite { get; set; }
    public long FrequencyHz { get; set; }
    public int BandwidthHz { get; set; } = 8_000_000;
    public string DeliverySystem { get; set; } = "DVBT";
    public string Group { get; set; } = "TV";
}

public sealed class PidStatItem
{
    public int Pid { get; set; }
    public string HexPid => $"0x{Pid:X4}";
    public string Kind { get; set; } = "PES/Data";
    public long Packets { get; set; }
    public double BitrateKbps { get; set; }
}

public sealed class ProgramInfo
{
    public int ServiceId { get; set; }
    public int PmtPid { get; set; }
    public int PcrPid { get; set; }
    public int VideoPid { get; set; }
    public int VideoType { get; set; }
    public int AudioPid { get; set; }
    public int AudioType { get; set; }
    public HashSet<int> MediaPids { get; } = [];
    public byte[]? LastRawPmt { get; set; }
    public bool HasVideo => VideoPid > 0;
}

/// <summary>
/// Fast, low-allocation MPEG-TS 188-byte packet aligner, PAT/PMT/SDT parser,
/// and Single-Program Transport Stream (SPTS) filter for Chromium/mpegts.js playback.
/// </summary>
public sealed class MpegTsEngine
{
    private readonly ConcurrentDictionary<int, SavedChannel> _liveServices = new();
    private readonly ConcurrentDictionary<int, int> _sidToPmt = new();
    private readonly ConcurrentDictionary<int, int> _pmtToSid = new();
    private readonly ConcurrentDictionary<int, ProgramInfo> _programs = new();
    private readonly ConcurrentDictionary<int, string> _nowPlaying = new();
    private readonly ConcurrentDictionary<int, long> _pidPacketCounts = new();

    private readonly byte[] _carry = new byte[188];
    private int _carryLen;
    private byte[] _workBuf = new byte[64 * 1024];
    private byte[] _alignedOut = new byte[64 * 1024];
    private long _servicesVersion;

    public long ServicesVersion => Volatile.Read(ref _servicesVersion);

    private readonly byte[] _patBuf = new byte[2048];
    private int _patLen, _patExpected;
    private bool _patCollecting;

    private readonly byte[] _sdtBuf = new byte[4096];
    private int _sdtLen, _sdtExpected;
    private bool _sdtCollecting;

    private readonly byte[] _eitBuf = new byte[4096];
    private int _eitLen, _eitExpected;
    private bool _eitCollecting;

    private readonly Dictionary<int, (byte[] Buf, int Len, int Exp, bool On)> _pmtAcc = new();

    private long _freqHz;
    private int _bwHz = 8_000_000;
    private string _sys = "DVBT";
    private int _tsid = 1;

    public long TotalPackets => Interlocked.Read(ref _totalPackets);
    public long SyncErrors => Interlocked.Read(ref _syncErrors);
    private long _totalPackets;
    private long _syncErrors;

    public void Reset(long freqHz, int bwHz, string deliverySystem)
    {
        _freqHz = freqHz;
        _bwHz = bwHz;
        _sys = deliverySystem;
        _liveServices.Clear();
        _sidToPmt.Clear();
        _pmtToSid.Clear();
        _programs.Clear();
        _nowPlaying.Clear();
        _pidPacketCounts.Clear();
        _pmtAcc.Clear();
        _carryLen = 0;
        _patCollecting = false;
        _sdtCollecting = false;
        _eitCollecting = false;
        Interlocked.Exchange(ref _totalPackets, 0);
        Interlocked.Exchange(ref _syncErrors, 0);
    }

    public List<SavedChannel> GetLiveServices() =>
        _liveServices.Values.OrderBy(s => s.ServiceId).ToList();

    public ProgramInfo? GetProgram(int sid)
    {
        if (sid > 0 && _programs.TryGetValue(sid, out var p)) return p;
        // Fallback: pick first unscrambled program with H.264/MPEG2 video
        return _programs.Values.OrderBy(x => x.ServiceId).FirstOrDefault(x => x.HasVideo);
    }

    public int PickDefaultVideoSid() =>
        _programs.Values.OrderBy(x => x.ServiceId).FirstOrDefault(x => x.HasVideo)?.ServiceId ?? 0;

    public string GetNowPlaying(int sid)
    {
        if (sid > 0 && _nowPlaying.TryGetValue(sid, out var title)) return title;
        return "";
    }

    public List<PidStatItem> GetPidStats(double elapsedSec)
    {
        double sec = Math.Max(0.5, elapsedSec);
        var list = new List<PidStatItem>(_pidPacketCounts.Count);
        foreach (var kv in _pidPacketCounts)
        {
            int pid = kv.Key;
            long pkts = kv.Value;
            list.Add(new PidStatItem
            {
                Pid = pid,
                Kind = ClassifyPid(pid),
                Packets = pkts,
                BitrateKbps = Math.Round((pkts * 188.0 * 8.0) / (sec * 1000.0), 1)
            });
        }
        return list.OrderByDescending(x => x.Packets).Take(40).ToList();
    }

    private string ClassifyPid(int pid)
    {
        if (pid == 0x0000) return "PAT";
        if (pid == 0x0001) return "CAT";
        if (pid == 0x0010) return "NIT";
        if (pid == 0x0011) return "SDT/BAT";
        if (pid == 0x0012) return "EIT (EPG)";
        if (pid == 0x0014) return "TDT/TOT";
        if (pid == 0x1FFF) return "Null (Padding)";
        if (_pmtToSid.TryGetValue(pid, out int pmtSid)) return $"PMT (SID {pmtSid})";

        foreach (var prog in _programs.Values)
        {
            if (prog.VideoPid == pid)
                return prog.VideoType switch
                {
                    0x1B => $"Video H.264 (SID {prog.ServiceId})",
                    0x24 => $"Video HEVC (SID {prog.ServiceId})",
                    0x01 or 0x02 => $"Video MPEG-2 (SID {prog.ServiceId})",
                    _ => $"Video (SID {prog.ServiceId})"
                };
            if (prog.AudioPid == pid)
                return prog.AudioType switch
                {
                    0x03 or 0x04 => $"Audio MP2 (SID {prog.ServiceId})",
                    0x0F or 0x11 => $"Audio AAC (SID {prog.ServiceId})",
                    0x06 or 0x81 or 0x87 => $"Audio AC-3/E-AC-3 (SID {prog.ServiceId})",
                    _ => $"Audio (SID {prog.ServiceId})"
                };
        }
        return "PES / Data";
    }

    /// <summary>
    /// Aligns arbitrary USB bulk chunks onto exact 188-byte 0x47 packet boundaries,
    /// parses PAT/PMT/SDT/EIT, and returns the number of aligned bytes copied into outBuf.
    /// </summary>
    public int FeedAndAlign(byte[] input, int length, out byte[] alignedBuf)
    {
        byte[] work;
        int workLen;
        if (_carryLen > 0)
        {
            workLen = _carryLen + length;
            if (_workBuf.Length < workLen)
                _workBuf = new byte[Math.Max(workLen, _workBuf.Length * 2)];
            Array.Copy(_carry, 0, _workBuf, 0, _carryLen);
            Array.Copy(input, 0, _workBuf, _carryLen, length);
            work = _workBuf;
            _carryLen = 0;
        }
        else
        {
            work = input;
            workLen = length;
        }

        int outPos = 0;
        int pos = 0;
        if (_alignedOut.Length < workLen)
            _alignedOut = new byte[Math.Max(workLen, _alignedOut.Length * 2)];
        while (pos + 188 <= workLen)
        {
            if (work[pos] != 0x47 || (pos + 376 <= workLen && work[pos + 188] != 0x47))
            {
                Interlocked.Increment(ref _syncErrors);
                pos++;
                continue;
            }
            Array.Copy(work, pos, _alignedOut, outPos, 188);
            outPos += 188;
            ParsePacket(work, pos);
            Interlocked.Increment(ref _totalPackets);
            pos += 188;
        }

        int rem = workLen - pos;
        if (rem > 0 && rem < 188)
        {
            Array.Copy(work, pos, _carry, 0, rem);
            _carryLen = rem;
        }

        alignedBuf = _alignedOut;
        return outPos;
    }

    private void ParsePacket(byte[] pkt, int off)
    {
        if ((pkt[off + 1] & 0x80) != 0) return;
        bool pusi = (pkt[off + 1] & 0x40) != 0;
        int pid = ((pkt[off + 1] & 0x1F) << 8) | pkt[off + 2];
        _pidPacketCounts.AddOrUpdate(pid, 1, (_, c) => c + 1);
        int afc = (pkt[off + 3] >> 4) & 0x03;

        int payloadOff = off + 4;
        if (afc is 0 or 2) return;
        if (afc == 3)
        {
            payloadOff += 1 + pkt[payloadOff];
            if (payloadOff >= off + 188) return;
        }
        int payloadLen = (off + 188) - payloadOff;

        if (pid == 0x0000) HandlePat(pkt, payloadOff, payloadLen, pusi);
        else if (pid == 0x0011) HandleSdt(pkt, payloadOff, payloadLen, pusi);
        else if (pid == 0x0012) HandleEit(pkt, payloadOff, payloadLen, pusi);
        else if (_pmtToSid.TryGetValue(pid, out int sid)) HandlePmt(pid, sid, pkt, off, payloadOff, payloadLen, pusi);
    }

    private void HandlePat(byte[] buf, int off, int len, bool pusi)
    {
        if (pusi)
        {
            if (len < 4) return;
            int s = off + 1 + buf[off];
            int avail = (off + len) - s;
            if (avail < 3 || buf[s] != 0x00) { _patCollecting = false; return; }
            _patExpected = (((buf[s + 1] & 0x0F) << 8) | buf[s + 2]) + 3;
            if (_patExpected > _patBuf.Length) { _patCollecting = false; return; }
            int copy = Math.Min(avail, _patExpected);
            Array.Copy(buf, s, _patBuf, 0, copy);
            _patLen = copy;
            _patCollecting = true;
        }
        else if (_patCollecting)
        {
            int copy = Math.Min(len, _patExpected - _patLen);
            if (copy > 0) { Array.Copy(buf, off, _patBuf, _patLen, copy); _patLen += copy; }
        }

        if (_patCollecting && _patLen >= _patExpected)
        {
            _patCollecting = false;
            ParsePatSection(_patBuf, _patExpected);
        }
    }

    private void ParsePatSection(byte[] sec, int len)
    {
        if (len < 12 || sec[0] != 0x00 || !VerifyMpegCrc32(sec.AsSpan(0, len))) return;
        _tsid = (sec[3] << 8) | sec[4];
        int end = len - 4;
        for (int p = 8; p + 4 <= end; p += 4)
        {
            int sid = (sec[p] << 8) | sec[p + 1];
            int pid = ((sec[p + 2] & 0x1F) << 8) | sec[p + 3];
            if (sid == 0 || pid == 0) continue; // skip NIT
            _sidToPmt[sid] = pid;
            _pmtToSid[pid] = sid;
        }
    }

    private void HandlePmt(int pid, int sid, byte[] pkt, int pktOff, int off, int len, bool pusi)
    {
        if (!_pmtAcc.TryGetValue(pid, out var st))
            st = (new byte[2048], 0, 0, false);

        if (pusi)
        {
            if (len < 4) return;
            int s = off + 1 + pkt[off];
            int avail = (off + len) - s;
            if (avail < 3 || pkt[s] != 0x02) { st.On = false; _pmtAcc[pid] = st; return; }
            st.Exp = (((pkt[s + 1] & 0x0F) << 8) | pkt[s + 2]) + 3;
            if (st.Exp > st.Buf.Length) { st.On = false; _pmtAcc[pid] = st; return; }
            int copy = Math.Min(avail, st.Exp);
            Array.Copy(pkt, s, st.Buf, 0, copy);
            st.Len = copy;
            st.On = true;
        }
        else if (st.On)
        {
            int copy = Math.Min(len, st.Exp - st.Len);
            if (copy > 0) { Array.Copy(pkt, off, st.Buf, st.Len, copy); st.Len += copy; }
        }

        if (st.On && st.Len >= st.Exp)
        {
            st.On = false;
            var info = ParsePmtSection(sid, pid, st.Buf, st.Exp);
            if (info != null)
            {
                if (pusi && st.Exp <= 183)
                {
                    var raw = new byte[188];
                    Array.Copy(pkt, pktOff, raw, 0, 188);
                    info.LastRawPmt = raw;
                }
                _programs[sid] = info;
            }
        }
        _pmtAcc[pid] = st;
    }

    private static ProgramInfo? ParsePmtSection(int sid, int pmtPid, byte[] sec, int len)
    {
        if (len < 16 || sec[0] != 0x02 || !VerifyMpegCrc32(sec.AsSpan(0, len))) return null;
        int pcrPid = ((sec[8] & 0x1F) << 8) | sec[9];
        int progInfoLen = ((sec[10] & 0x0F) << 8) | sec[11];
        int p = 12 + progInfoLen;
        int end = len - 4;

        var info = new ProgramInfo { ServiceId = sid, PmtPid = pmtPid, PcrPid = pcrPid };
        if (pcrPid != 0x1FFF && pcrPid > 0) info.MediaPids.Add(pcrPid);

        while (p + 5 <= end)
        {
            int sType = sec[p];
            int esPid = ((sec[p + 1] & 0x1F) << 8) | sec[p + 2];
            int esInfoLen = ((sec[p + 3] & 0x0F) << 8) | sec[p + 4];
            p += 5;
            if (p + esInfoLen > end) break;

            // Video: MPEG-1/2 (0x01,0x02), H.264/AVC (0x1B), H.265/HEVC (0x24)
            if (sType is 0x01 or 0x02 or 0x1B or 0x24)
            {
                if (info.VideoPid == 0) { info.VideoPid = esPid; info.VideoType = sType; }
                info.MediaPids.Add(esPid);
            }
            // Audio: MPEG-1/2 (0x03,0x04), AAC ADTS/LATM (0x0F,0x11), AC-3/E-AC-3 (0x06,0x81,0x87)
            else if (sType is 0x03 or 0x04 or 0x0F or 0x11)
            {
                if (info.AudioPid == 0 || info.AudioType is 0x06 or 0x81 or 0x87)
                {
                    info.AudioPid = esPid;
                    info.AudioType = sType;
                }
                info.MediaPids.Add(esPid);
            }
            else if (sType is 0x06 or 0x81 or 0x87)
            {
                // Keep private/E-AC-3 only if descriptor says AC3/EAC3 (0x6A / 0x7A)
                bool isAc3 = sType is 0x81 or 0x87;
                for (int d = p; d + 2 <= p + esInfoLen;)
                {
                    byte dTag = sec[d];
                    int dLen = sec[d + 1];
                    if (dTag is 0x6A or 0x7A) { isAc3 = true; break; }
                    d += 2 + dLen;
                }
                if (isAc3)
                {
                    if (info.AudioPid == 0) { info.AudioPid = esPid; info.AudioType = sType; }
                    info.MediaPids.Add(esPid);
                }
            }
            p += esInfoLen;
        }
        return info;
    }

    public byte[] BuildSingleProgramPat(int sid, int pmtPid, byte cc)
    {
        var pkt = new byte[188];
        Array.Fill(pkt, (byte)0xFF);
        pkt[0] = 0x47;
        pkt[1] = 0x40; // PUSI=1, PID=0
        pkt[2] = 0x00;
        pkt[3] = (byte)(0x10 | (cc & 0x0F));
        pkt[4] = 0x00; // pointer field

        // PAT section (12 bytes + 4 bytes CRC = 16 bytes; section_length = 13)
        int s = 5;
        pkt[s + 0] = 0x00; // table_id
        pkt[s + 1] = 0xB0; pkt[s + 2] = 0x0D; // section_length = 13
        pkt[s + 3] = (byte)((_tsid >> 8) & 0xFF); pkt[s + 4] = (byte)(_tsid & 0xFF);
        pkt[s + 5] = 0xC1; // version 0, current_next=1
        pkt[s + 6] = 0x00; // section_number
        pkt[s + 7] = 0x00; // last_section_number
        pkt[s + 8] = (byte)((sid >> 8) & 0xFF); pkt[s + 9] = (byte)(sid & 0xFF);
        pkt[s + 10] = (byte)(0xE0 | ((pmtPid >> 8) & 0x1F));
        pkt[s + 11] = (byte)(pmtPid & 0xFF);

        uint crc = MpegCrc32(pkt, s, 12);
        pkt[s + 12] = (byte)((crc >> 24) & 0xFF);
        pkt[s + 13] = (byte)((crc >> 16) & 0xFF);
        pkt[s + 14] = (byte)((crc >> 8) & 0xFF);
        pkt[s + 15] = (byte)(crc & 0xFF);
        return pkt;
    }

    public static byte[] BuildMinimalPmt(ProgramInfo info, bool includeAc3, byte cc)
    {
        var pkt = new byte[188];
        Array.Fill(pkt, (byte)0xFF);
        pkt[0] = 0x47;
        pkt[1] = (byte)(0x40 | ((info.PmtPid >> 8) & 0x1F));
        pkt[2] = (byte)(info.PmtPid & 0xFF);
        pkt[3] = (byte)(0x10 | (cc & 0x0F));
        pkt[4] = 0x00;

        int s = 5;
        bool useVideo = info.VideoPid > 0;
        bool isAc3 = info.AudioType is 0x06 or 0x81 or 0x87;
        bool useAudio = info.AudioPid > 0 && (includeAc3 || !isAc3);
        int streamsBytes = (useVideo ? 5 : 0) + (useAudio ? 5 : 0);
        int secLen = 9 + streamsBytes + 4;

        pkt[s + 0] = 0x02;
        pkt[s + 1] = (byte)(0xB0 | ((secLen >> 8) & 0x0F));
        pkt[s + 2] = (byte)(secLen & 0xFF);
        pkt[s + 3] = (byte)((info.ServiceId >> 8) & 0xFF);
        pkt[s + 4] = (byte)(info.ServiceId & 0xFF);
        pkt[s + 5] = 0xC1;
        pkt[s + 6] = 0x00;
        pkt[s + 7] = 0x00;
        int pcr = info.PcrPid > 0 ? info.PcrPid : info.VideoPid;
        pkt[s + 8] = (byte)(0xE0 | ((pcr >> 8) & 0x1F));
        pkt[s + 9] = (byte)(pcr & 0xFF);
        pkt[s + 10] = 0xF0; pkt[s + 11] = 0x00; // program_info_length = 0

        int p = s + 12;
        if (useVideo)
        {
            pkt[p++] = (byte)info.VideoType;
            pkt[p++] = (byte)(0xE0 | ((info.VideoPid >> 8) & 0x1F));
            pkt[p++] = (byte)(info.VideoPid & 0xFF);
            pkt[p++] = 0xF0; pkt[p++] = 0x00;
        }
        if (useAudio)
        {
            pkt[p++] = (byte)info.AudioType;
            pkt[p++] = (byte)(0xE0 | ((info.AudioPid >> 8) & 0x1F));
            pkt[p++] = (byte)(info.AudioPid & 0xFF);
            pkt[p++] = 0xF0; pkt[p++] = 0x00;
        }

        uint crc = MpegCrc32(pkt, s, p - s);
        pkt[p++] = (byte)((crc >> 24) & 0xFF);
        pkt[p++] = (byte)((crc >> 16) & 0xFF);
        pkt[p++] = (byte)((crc >> 8) & 0xFF);
        pkt[p++] = (byte)(crc & 0xFF);
        return pkt;
    }

    public static bool VerifyMpegCrc32(ReadOnlySpan<byte> section)
    {
        if (section.Length < 4) return false;
        uint crc = 0xFFFFFFFF;
        for (int i = 0; i < section.Length; i++)
        {
            crc ^= (uint)section[i] << 24;
            for (int b = 0; b < 8; b++)
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
        }
        return crc == 0;
    }

    public static (bool Passed, string Summary) RunSelfTest()
    {
        var eng = new MpegTsEngine();
        byte[] pat = eng.BuildSingleProgramPat(101, 0x0100, 0);
        // PAT section starts at index 5, length = 16 (12 + 4 CRC)
        bool validCrc = VerifyMpegCrc32(pat.AsSpan(5, 16));
        byte[] corrupt = (byte[])pat.Clone();
        corrupt[10] ^= 0x55;
        bool rejectCorrupt = !VerifyMpegCrc32(corrupt.AsSpan(5, 16));

        // Test >64 KB alignment buffer growth (400 packets = 75,200 bytes)
        const int numPkts = 400;
        byte[] big = new byte[numPkts * 188];
        for (int i = 0; i < numPkts; i++)
        {
            int o = i * 188;
            big[o] = 0x47;
            big[o + 1] = 0x1F;
            big[o + 2] = 0xFF;
            big[o + 3] = 0x10;
        }
        int aligned = eng.FeedAndAlign(big, big.Length, out _);
        bool bigOk = aligned == big.Length;

        bool passed = validCrc && rejectCorrupt && bigOk;
        return (passed, $"CRC32={validCrc}/{rejectCorrupt}, Align75KB={aligned}/{big.Length}");
    }

    private static uint MpegCrc32(byte[] data, int off, int len)
    {
        uint crc = 0xFFFFFFFF;
        for (int i = off; i < off + len; i++)
        {
            crc ^= (uint)data[i] << 24;
            for (int b = 0; b < 8; b++)
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
        }
        return crc;
    }

    private void HandleSdt(byte[] buf, int off, int len, bool pusi)
    {
        if (pusi)
        {
            if (len < 4) return;
            int s = off + 1 + buf[off];
            int avail = (off + len) - s;
            if (avail < 3 || buf[s] != 0x42) { _sdtCollecting = false; return; }
            _sdtExpected = (((buf[s + 1] & 0x0F) << 8) | buf[s + 2]) + 3;
            if (_sdtExpected > _sdtBuf.Length) { _sdtCollecting = false; return; }
            int copy = Math.Min(avail, _sdtExpected);
            Array.Copy(buf, s, _sdtBuf, 0, copy);
            _sdtLen = copy;
            _sdtCollecting = true;
        }
        else if (_sdtCollecting)
        {
            int copy = Math.Min(len, _sdtExpected - _sdtLen);
            if (copy > 0) { Array.Copy(buf, off, _sdtBuf, _sdtLen, copy); _sdtLen += copy; }
        }

        if (_sdtCollecting && _sdtLen >= _sdtExpected)
        {
            _sdtCollecting = false;
            ParseSdtSection(_sdtBuf, _sdtExpected);
        }
    }

    private void ParseSdtSection(byte[] sec, int len)
    {
        if (len < 15 || sec[0] != 0x42 || !VerifyMpegCrc32(sec.AsSpan(0, len))) return;
        int end = len - 4, p = 11;
        while (p + 5 <= end)
        {
            int sid = (sec[p] << 8) | sec[p + 1];
            bool freeCa = (sec[p + 3] & 0x10) != 0;
            int descLen = ((sec[p + 3] & 0x0F) << 8) | sec[p + 4];
            p += 5;
            int descEnd = Math.Min(end, p + descLen);
            while (p + 2 <= descEnd)
            {
                byte tag = sec[p];
                int dLen = sec[p + 1];
                p += 2;
                if (p + dLen > descEnd) break;
                if (tag == 0x48 && dLen >= 3)
                {
                    int svcType = sec[p];
                    int provLen = sec[p + 1];
                    int provOff = p + 2;
                    int nameLenOff = provOff + provLen;
                    if (nameLenOff < p + dLen)
                    {
                        int nameLen = sec[nameLenOff];
                        int nameOff = nameLenOff + 1;
                        if (nameOff + nameLen <= p + dLen)
                        {
                            string prov = DecodeDvbString(sec, provOff, provLen);
                            string name = DecodeDvbString(sec, nameOff, nameLen);
                            if (!string.IsNullOrEmpty(name))
                            {
                                _liveServices[sid] = new SavedChannel
                                {
                                    ServiceId = sid,
                                    Name = name,
                                    Provider = prov,
                                    Scrambled = freeCa,
                                    FrequencyHz = _freqHz,
                                    BandwidthHz = _bwHz,
                                    DeliverySystem = _sys,
                                    Group = svcType == 0x02 ? "Radio" : "TV"
                                };
                                Interlocked.Increment(ref _servicesVersion);
                            }
                        }
                    }
                }
                p += dLen;
            }
        }
    }

    private void HandleEit(byte[] buf, int off, int len, bool pusi)
    {
        if (pusi)
        {
            if (len < 4) return;
            int s = off + 1 + buf[off];
            int avail = (off + len) - s;
            if (avail < 3 || buf[s] != 0x4E) { _eitCollecting = false; return; }
            _eitExpected = (((buf[s + 1] & 0x0F) << 8) | buf[s + 2]) + 3;
            if (_eitExpected > _eitBuf.Length) { _eitCollecting = false; return; }
            int copy = Math.Min(avail, _eitExpected);
            Array.Copy(buf, s, _eitBuf, 0, copy);
            _eitLen = copy;
            _eitCollecting = true;
        }
        else if (_eitCollecting)
        {
            int copy = Math.Min(len, _eitExpected - _eitLen);
            if (copy > 0) { Array.Copy(buf, off, _eitBuf, _eitLen, copy); _eitLen += copy; }
        }

        if (_eitCollecting && _eitLen >= _eitExpected)
        {
            _eitCollecting = false;
            ParseEitSection(_eitBuf, _eitExpected);
        }
    }

    private void ParseEitSection(byte[] sec, int len)
    {
        // Only section 0x00 (Present event) for actual TS (table_id 0x4E)
        if (len < 18 || sec[0] != 0x4E || sec[6] != 0x00 || !VerifyMpegCrc32(sec.AsSpan(0, len))) return;
        int sid = (sec[3] << 8) | sec[4];
        int end = len - 4;
        int p = 14;
        if (p + 12 > end) return;
        int descLen = ((sec[p + 10] & 0x0F) << 8) | sec[p + 11];
        p += 12;
        int descEnd = Math.Min(end, p + descLen);
        while (p + 2 <= descEnd)
        {
            byte tag = sec[p];
            int dLen = sec[p + 1];
            p += 2;
            if (p + dLen > descEnd) break;
            if (tag == 0x4D && dLen >= 4)
            {
                int nameLen = sec[p + 3];
                if (4 + nameLen <= dLen)
                {
                    string title = DecodeDvbString(sec, p + 4, nameLen);
                    if (!string.IsNullOrEmpty(title))
                        _nowPlaying[sid] = title;
                }
                break;
            }
            p += dLen;
        }
    }

    private static string DecodeDvbString(byte[] buf, int off, int len)
    {
        if (len <= 0) return "";
        int start = off, count = len;
        Encoding enc = Encoding.Latin1;
        if (buf[off] < 0x20)
        {
            if (buf[off] == 0x15) { enc = Encoding.UTF8; start++; count--; }
            else if (buf[off] == 0x10 && len >= 3) { start += 3; count -= 3; }
            else { start++; count--; }
        }
        if (count <= 0) return "";
        string raw = enc.GetString(buf, start, count);
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw) if (c >= 0x20 && c != 0x86 && c != 0x87) sb.Append(c);
        return sb.ToString().Trim();
    }
}

public static class ChannelStore
{
    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinDvb", "channels.json");

    public static List<SavedChannel> Load()
    {
        try
        {
            if (!File.Exists(StorePath)) return [];
            string json = File.ReadAllText(StorePath);
            return JsonSerializer.Deserialize<List<SavedChannel>>(json) ?? [];
        }
        catch { return []; }
    }

    public static void Save(List<SavedChannel> channels)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            string json = JsonSerializer.Serialize(channels, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(StorePath, json);
        }
        catch { }
    }
}
