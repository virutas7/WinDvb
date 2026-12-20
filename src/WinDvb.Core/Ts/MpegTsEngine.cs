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

/// <summary>
/// Fast, low-allocation MPEG-TS 188-byte sync + SDT (PID 0x0011) service parser & channel store.
/// </summary>
public sealed class MpegTsEngine
{
    private readonly ConcurrentDictionary<int, SavedChannel> _liveServices = new();
    private readonly byte[] _sdtBuf = new byte[4096];
    private int _sdtLen;
    private int _sdtExpected;
    private bool _sdtCollecting;

    private long _freqHz;
    private int _bwHz = 8_000_000;
    private string _sys = "DVBT";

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
        Interlocked.Exchange(ref _totalPackets, 0);
        Interlocked.Exchange(ref _syncErrors, 0);
        _sdtCollecting = false;
        _sdtLen = 0;
    }

    public List<SavedChannel> GetLiveServices() =>
        _liveServices.Values.OrderBy(s => s.ServiceId).ToList();

    public void Feed(byte[] data, int length)
    {
        int pos = 0;
        while (pos + 188 <= length)
        {
            if (data[pos] != 0x47)
            {
                Interlocked.Increment(ref _syncErrors);
                pos++;
                continue;
            }
            if (pos + 376 <= length && data[pos + 188] != 0x47)
            {
                Interlocked.Increment(ref _syncErrors);
                pos++;
                continue;
            }
            ParsePacket(data, pos);
            Interlocked.Increment(ref _totalPackets);
            pos += 188;
        }
    }

    private void ParsePacket(byte[] pkt, int off)
    {
        if ((pkt[off + 1] & 0x80) != 0) return;
        bool pusi = (pkt[off + 1] & 0x40) != 0;
        int pid = ((pkt[off + 1] & 0x1F) << 8) | pkt[off + 2];
        int afc = (pkt[off + 3] >> 4) & 0x03;

        int payloadOff = off + 4;
        if (afc is 0 or 2) return;
        if (afc == 3)
        {
            payloadOff += 1 + pkt[payloadOff];
            if (payloadOff >= off + 188) return;
        }
        int payloadLen = (off + 188) - payloadOff;
        if (pid == 0x0011) HandleSdt(pkt, payloadOff, payloadLen, pusi);
    }

    private void HandleSdt(byte[] buf, int off, int len, bool pusi)
    {
        if (pusi)
        {
            if (len < 4) return;
            int ptr = buf[off];
            int s = off + 1 + ptr;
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
        if (len < 15 || sec[0] != 0x42) return;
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
                            }
                        }
                    }
                }
                p += dLen;
            }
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
