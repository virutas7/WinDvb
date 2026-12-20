using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using WinDvb.Core.Drivers;
using WinDvb.Core.Ts;
using WinDvb.Core.Usb;

namespace WinDvb.Core.Server;

/// <summary>
/// Full native WinDvb runtime engine: manages WinUSB devices, 1 Hz telemetry, UHF scanner,
/// saved channels/favorites, TS recorder, and local HTTP streaming server (/stream.ts, /playlist.m3u, /api/*).
/// </summary>
public sealed class WinDvbEngine : IDisposable
{
    private sealed class StreamClient
    {
        public required Stream Output { get; init; }
        public int RequestedSid { get; set; }
        public bool Spts { get; init; }
        public bool IncludeAc3 { get; init; }
        public byte PatCc;
        public byte PmtCc;
        public int LastPatSentAt;
        public int ActiveSid;
        public bool SentPsi;
    }

    private readonly object _devLock = new();
    private readonly MpegTsEngine _ts = new();
    private readonly ConcurrentDictionary<Guid, StreamClient> _streamClients = new();
    private readonly List<SavedChannel> _savedChannels;

    private IDvbDevice? _device;
    private Thread? _pumpThread;
    private CancellationTokenSource? _pumpCts;
    private CancellationTokenSource? _scanCts;
    private HttpListener? _http;
    private Thread? _httpThread;

    private long _currentFreqHz = 538_000_000L;
    private int _currentBwHz = 8_000_000;
    private DeliverySystem _currentSys = DeliverySystem.DVBT;
    private int _blogV4VgaCode = 0x0A;
    private bool _blogV4NotchEnabled = true;

    private double _bitrateMbps;
    private volatile bool _scanning;
    private volatile bool _tuning;
    private volatile int _scanPct;
    private volatile string _scanText = "";
    private volatile int _scanFound;
    private DvbTelemetry _lastTel = new();

    private FileStream? _recordFs;
    private string _recordFile = "";
    private long _recordBytes;
    private DateTime _recordStart;

    public int Port { get; }
    public string BaseUrl => $"http://127.0.0.1:{Port}/";

    public WinDvbEngine(int port = 8765)
    {
        Port = port;
        _savedChannels = ChannelStore.Load();
    }

    public void StartServer(string uiHtmlPath)
    {
        _http = new HttpListener();
        _http.Prefixes.Add(BaseUrl);
        _http.Start();
        _httpThread = new Thread(() => ServeLoop(uiHtmlPath)) { IsBackground = true, Name = "WinDvb-HTTP" };
        _httpThread.Start();
    }

    private void ServeLoop(string uiHtmlPath)
    {
        while (_http != null && _http.IsListening)
        {
            try
            {
                var ctx = _http.GetContext();
                ThreadPool.QueueUserWorkItem(_ => HandleRequest(ctx, uiHtmlPath));
            }
            catch { break; }
        }
    }

    private void HandleRequest(HttpListenerContext ctx, string uiHtmlPath)
    {
        string path = ctx.Request.Url?.AbsolutePath ?? "/";
        try
        {
            if (path == "/" || path == "/index.html")
            {
                byte[] html = File.ReadAllBytes(uiHtmlPath);
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = html.Length;
                ctx.Response.OutputStream.Write(html, 0, html.Length);
                ctx.Response.Close();
                return;
            }

            if (path == "/stream.ts")
            {
                HandleStream(ctx);
                return;
            }

            if (path == "/playlist.m3u")
            {
                var sb = new StringBuilder("#EXTM3U\n");
                sb.AppendLine("#EXTINF:-1,WinDvb Live Multiplex (Current Frequency)");
                sb.AppendLine($"{BaseUrl}stream.ts");
                foreach (var ch in _savedChannels)
                {
                    sb.AppendLine($"#EXTINF:-1 group-title=\"{ch.Group}\",{ch.Name}");
                    sb.AppendLine($"{BaseUrl}stream.ts?freq={ch.FrequencyHz / 1_000_000L}");
                }
                WriteText(ctx, 200, "audio/x-mpegurl", sb.ToString());
                return;
            }

            if (path == "/api/devices")
            {
                var devs = DvbDeviceRegistry.DiscoverDevices();
                WriteJson(ctx, 200, devs);
            }
            else if (path == "/api/open")
            {
                int idx = int.TryParse(ctx.Request.QueryString["index"], out int i) ? i : 0;
                OpenDevice(idx);
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/close")
            {
                CloseDevice();
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/tune")
            {
                long freq = long.TryParse(ctx.Request.QueryString["freq"], out long f) ? f : 586;
                if (freq < 2000) freq *= 1_000_000L;
                int bw = int.TryParse(ctx.Request.QueryString["bw"], out int b) ? b : 8;
                if (bw < 100) bw *= 1_000_000;
                var sys = Enum.TryParse<DeliverySystem>(ctx.Request.QueryString["sys"], true, out var s) ? s : DeliverySystem.DVBT;
                Tune(freq, bw, sys);
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/options")
            {
                if (int.TryParse(ctx.Request.QueryString["vga"], out int v)) _blogV4VgaCode = Math.Clamp(v, 0, 15);
                if (bool.TryParse(ctx.Request.QueryString["notch"], out bool n)) _blogV4NotchEnabled = n;
                lock (_devLock) _device?.SetBlogV4Options(_blogV4VgaCode, _blogV4NotchEnabled);
                WriteJson(ctx, 200, new { ok = true, vga = _blogV4VgaCode, notch = _blogV4NotchEnabled });
            }
            else if (path == "/api/status")
            {
                WriteJson(ctx, 200, BuildStatusSnapshot());
            }
            else if (path == "/api/channels")
            {
                lock (_savedChannels) WriteJson(ctx, 200, _savedChannels);
            }
            else if (path == "/api/channels/fav")
            {
                int sid = int.TryParse(ctx.Request.QueryString["sid"], out int s) ? s : 0;
                long freq = long.TryParse(ctx.Request.QueryString["freq"], out long f) ? f : 0;
                lock (_savedChannels)
                {
                    var ch = _savedChannels.FirstOrDefault(c => c.ServiceId == sid && (freq == 0 || c.FrequencyHz == freq));
                    if (ch != null) { ch.Favorite = !ch.Favorite; ChannelStore.Save(_savedChannels); }
                }
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/channels/clear")
            {
                lock (_savedChannels) { _savedChannels.Clear(); ChannelStore.Save(_savedChannels); }
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/scan/start")
            {
                string region = ctx.Request.QueryString["region"] ?? "custom";
                int sCh = int.TryParse(ctx.Request.QueryString["start"], out int a) ? a : 21;
                int eCh = int.TryParse(ctx.Request.QueryString["end"], out int b) ? b : 48;
                int bwMhz = int.TryParse(ctx.Request.QueryString["bw"], out int bw) ? bw : 8;
                var sys = Enum.TryParse<DeliverySystem>(ctx.Request.QueryString["sys"], true, out var ds) ? ds : DeliverySystem.DVBT;
                StartRegionScan(region, sCh, eCh, bwMhz, sys);
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/scan/stop")
            {
                StopScan();
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/record/start")
            {
                string file = StartRecording();
                WriteJson(ctx, 200, new { ok = true, file });
            }
            else if (path == "/api/record/stop")
            {
                StopRecording();
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/recordings")
            {
                WriteJson(ctx, 200, ListRecordings());
            }
            else if (path == "/api/recordings/open")
            {
                string name = Path.GetFileName(ctx.Request.QueryString["file"] ?? "");
                string full = Path.Combine(GetRecordingsDir(), name);
                if (!string.IsNullOrEmpty(name) && File.Exists(full))
                    Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/recordings/delete")
            {
                string name = Path.GetFileName(ctx.Request.QueryString["file"] ?? "");
                string full = Path.Combine(GetRecordingsDir(), name);
                if (!string.IsNullOrEmpty(name) && File.Exists(full))
                    File.Delete(full);
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/open-recordings")
            {
                string dir = GetRecordingsDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
                WriteJson(ctx, 200, new { ok = true });
            }
            else
            {
                WriteText(ctx, 404, "text/plain", "Not found");
            }
        }
        catch (Exception ex)
        {
            try { WriteJson(ctx, 500, new { ok = false, error = ex.Message }); } catch { }
        }
    }

    private void HandleStream(HttpListenerContext ctx)
    {
        if (long.TryParse(ctx.Request.QueryString["freq"], out long freqMhz) && freqMhz >= 48 && freqMhz <= 900)
        {
            long targetHz = freqMhz * 1_000_000L;
            if (targetHz != _currentFreqHz)
            {
                try { Tune(targetHz, _currentBwHz, _currentSys); } catch { }
            }
        }

        int reqSid = int.TryParse(ctx.Request.QueryString["sid"], out int sidVal) ? sidVal : 0;
        bool spts = ctx.Request.QueryString["spts"] == "1";
        bool includeAc3 = ctx.Request.QueryString["noac3"] != "1";

        ctx.Response.ContentType = "video/mp2t";
        ctx.Response.SendChunked = true;
        ctx.Response.Headers.Add("Cache-Control", "no-cache");
        ctx.Response.Headers.Add("Access-Control-Allow-Origin", "*");

        var id = Guid.NewGuid();
        _streamClients[id] = new StreamClient
        {
            Output = ctx.Response.OutputStream,
            RequestedSid = reqSid,
            Spts = spts,
            IncludeAc3 = includeAc3
        };
        try
        {
            while (_streamClients.ContainsKey(id)) Thread.Sleep(400);
        }
        finally
        {
            _streamClients.TryRemove(id, out _);
            try { ctx.Response.Close(); } catch { }
        }
    }

    public void OpenDevice(int index)
    {
        CloseDevice();
        var devs = DvbDeviceRegistry.DiscoverDevices();
        if (devs.Count == 0)
            throw new IOException("No WinUSB DVB-T/T2/C dongle found. Use Zadig to bind WinUSB to your device.");
        var chosen = devs[Math.Clamp(index, 0, devs.Count - 1)];
        var dev = DvbDeviceRegistry.CreateDevice(chosen);
        dev.Open();
        dev.SetBlogV4Options(_blogV4VgaCode, _blogV4NotchEnabled);

        lock (_devLock) _device = dev;
        StartPump();
    }

    public void CloseDevice()
    {
        StopScan();
        StopRecording();
        _pumpCts?.Cancel();
        _pumpThread?.Join(800);
        _pumpThread = null;

        foreach (var kv in _streamClients)
        {
            _streamClients.TryRemove(kv.Key, out var c);
            try { c?.Output.Close(); } catch { }
        }

        lock (_devLock)
        {
            _device?.Dispose();
            _device = null;
        }
        _lastTel = new DvbTelemetry();
        _bitrateMbps = 0;
    }

    public void Tune(long freqHz, int bwHz, DeliverySystem sys)
    {
        _tuning = true;
        try
        {
            lock (_devLock)
            {
                if (_device == null) OpenDevice(0);
                _lastTel = new DvbTelemetry();
                _bitrateMbps = 0;
                _device!.Tune(freqHz, bwHz, sys);
                _currentFreqHz = freqHz;
                _currentBwHz = bwHz;
                _currentSys = sys;
                _ts.Reset(freqHz, bwHz, sys.ToString());
            }
        }
        finally
        {
            _tuning = false;
        }
    }

    private void StartPump()
    {
        _pumpCts = new CancellationTokenSource();
        var ct = _pumpCts.Token;
        _pumpThread = new Thread(() =>
        {
            byte[] buf = new byte[32 * 1024];
            var swTel = Stopwatch.StartNew();
            var swRate = Stopwatch.StartNew();
            long windowBytes = 0;

            while (!ct.IsCancellationRequested)
            {
                IDvbDevice? dev;
                lock (_devLock) dev = _device;
                if (dev == null) break;

                if (_tuning)
                {
                    Thread.Sleep(40);
                    continue;
                }

                // Poll telemetry every ~850 ms
                if (swTel.ElapsedMilliseconds >= 850)
                {
                    swTel.Restart();
                    try
                    {
                        lock (_devLock)
                        {
                            if (_device != null && !_tuning) _lastTel = _device.ReadTelemetry();
                        }
                    }
                    catch { }
                }

                // Read TS bulk pipe only when locked and not currently tuning
                if (_lastTel.HasLock && !_tuning)
                {
                    int n = dev.ReadTsBulk(buf, buf.Length, out int err);
                    if (n > 0)
                    {
                        int alignedLen = _ts.FeedAndAlign(buf, n, out byte[] aligned);
                        if (alignedLen > 0)
                        {
                            MergeLiveServices();
                            windowBytes += alignedLen;

                            var rec = _recordFs;
                            if (rec != null)
                            {
                                try { rec.Write(aligned, 0, alignedLen); _recordBytes += alignedLen; } catch { }
                            }

                            ForwardToClients(aligned, alignedLen);
                        }
                    }
                    else if (err == 121)
                    {
                        Thread.Sleep(20);
                    }
                }
                else
                {
                    Thread.Sleep(60);
                }

                if (swRate.ElapsedMilliseconds >= 1000)
                {
                    _bitrateMbps = (windowBytes * 8.0) / (swRate.ElapsedMilliseconds * 1000.0);
                    windowBytes = 0;
                    swRate.Restart();
                }
            }
        })
        { IsBackground = true, Name = "WinDvb-Pump" };
        _pumpThread.Start();
    }

    private void ForwardToClients(byte[] aligned, int alignedLen)
    {
        if (_streamClients.IsEmpty) return;
        int nowTick = Environment.TickCount;

        foreach (var kv in _streamClients)
        {
            var client = kv.Value;
            try
            {
                if (!client.Spts)
                {
                    // Raw MPTS passthrough for VLC / Kodi / MPV
                    client.Output.Write(aligned, 0, alignedLen);
                    continue;
                }

                // Single-Program TS (SPTS) filter for Chromium / mpegts.js
                var prog = _ts.GetProgram(client.RequestedSid);
                if (prog == null || !prog.HasVideo) continue;

                if (client.ActiveSid != prog.ServiceId)
                {
                    client.ActiveSid = prog.ServiceId;
                    client.SentPsi = false;
                }

                bool isAc3 = prog.AudioType is 0x06 or 0x81 or 0x87;
                bool keepAudio = prog.AudioPid > 0 && (client.IncludeAc3 || !isAc3);

                // Emit clean single-program PAT + PMT at start and every ~250 ms
                if (!client.SentPsi || unchecked(nowTick - client.LastPatSentAt) >= 250)
                {
                    byte[] pat = _ts.BuildSingleProgramPat(prog.ServiceId, prog.PmtPid, client.PatCc++);
                    byte[] pmt = MpegTsEngine.BuildMinimalPmt(prog, client.IncludeAc3, client.PmtCc++);
                    client.Output.Write(pat, 0, 188);
                    client.Output.Write(pmt, 0, 188);
                    client.LastPatSentAt = nowTick;
                    client.SentPsi = true;
                }

                // Copy only this program's video, PCR, and allowed audio PIDs
                byte[]? outBuf = null;
                int outLen = 0;
                for (int off = 0; off + 188 <= alignedLen; off += 188)
                {
                    int pid = ((aligned[off + 1] & 0x1F) << 8) | aligned[off + 2];
                    if (pid == prog.VideoPid || pid == prog.PcrPid || (keepAudio && pid == prog.AudioPid))
                    {
                        outBuf ??= new byte[alignedLen];
                        Array.Copy(aligned, off, outBuf, outLen, 188);
                        outLen += 188;
                    }
                }
                if (outBuf != null && outLen > 0)
                    client.Output.Write(outBuf, 0, outLen);
            }
            catch
            {
                _streamClients.TryRemove(kv.Key, out _);
            }
        }
    }

    private void MergeLiveServices()
    {
        var live = _ts.GetLiveServices();
        if (live.Count == 0) return;
        bool changed = false;
        lock (_savedChannels)
        {
            foreach (var svc in live)
            {
                if (!_savedChannels.Any(c => c.ServiceId == svc.ServiceId && c.FrequencyHz == svc.FrequencyHz))
                {
                    _savedChannels.Add(svc);
                    changed = true;
                }
            }
            if (changed) ChannelStore.Save(_savedChannels);
        }
    }

    private static List<(string Label, long FreqHz, int BwHz, DeliverySystem Sys)> BuildScanPlan(
        string region, int startCh, int endCh, int bwMhz, DeliverySystem sys)
    {
        var list = new List<(string, long, int, DeliverySystem)>();
        switch (region.ToLowerInvariant())
        {
            case "au":
                long[] auVhf = { 177_500_000, 184_500_000, 191_500_000, 198_500_000, 205_500_000, 212_500_000, 219_500_000, 226_500_000 };
                for (int i = 0; i < auVhf.Length; i++) list.Add(($"VHF {6 + i}", auVhf[i], 7_000_000, DeliverySystem.DVBT));
                for (int ch = 28; ch <= 51; ch++) list.Add(($"UHF {ch}", 529_500_000L + (ch - 28L) * 7_000_000L, 7_000_000, DeliverySystem.DVBT));
                break;
            case "tw":
                for (int ch = 24; ch <= 50; ch++) list.Add(($"Ch {ch}", 533_000_000L + (ch - 24L) * 6_000_000L, 6_000_000, DeliverySystem.DVBT));
                break;
            case "dvbc":
                for (long mhz = 114; mhz <= 858; mhz += 8) list.Add(($"Cable {mhz} MHz", mhz * 1_000_000L, 8_000_000, DeliverySystem.DVBC));
                break;
            case "de":
                for (int ch = 21; ch <= 48; ch++) list.Add(($"Ch {ch}", (306L + ch * 8L) * 1_000_000L, 8_000_000, DeliverySystem.DVBT2));
                break;
            case "uk":
            case "es":
            case "fr":
            case "it":
                for (int ch = 21; ch <= 48; ch++) list.Add(($"Ch {ch}", (306L + ch * 8L) * 1_000_000L, 8_000_000, sys));
                break;
            case "eu":
                for (int ch = 21; ch <= 60; ch++) list.Add(($"Ch {ch}", (306L + ch * 8L) * 1_000_000L, 8_000_000, sys));
                break;
            default:
                int bwHz = Math.Clamp(bwMhz, 6, 8) * 1_000_000;
                for (int ch = startCh; ch <= endCh; ch++)
                    list.Add(($"Ch {ch}", (306L + ch * 8L) * 1_000_000L, bwHz, sys));
                break;
        }
        return list;
    }

    public void StartRegionScan(string region, int startCh, int endCh, int bwMhz, DeliverySystem sys)
    {
        if (_scanning) return;
        lock (_devLock) { if (_device == null) OpenDevice(0); }
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;
        _scanning = true;
        _scanPct = 0;
        _scanFound = 0;

        var plan = BuildScanPlan(region, startCh, endCh, bwMhz, sys);
        Task.Run(() =>
        {
            try
            {
                int total = Math.Max(1, plan.Count);
                int beforeCount;
                lock (_savedChannels) beforeCount = _savedChannels.Count;

                for (int i = 0; i < plan.Count && !ct.IsCancellationRequested; i++)
                {
                    var (label, freqHz, bwHz, dsys) = plan[i];
                    _scanPct = (i * 100) / total;
                    _scanText = $"{label} ({freqHz / 1_000_000.0:0.#} MHz)...";
                    try
                    {
                        Tune(freqHz, bwHz, dsys);
                        bool locked = false;
                        // Give the demodulator time to settle on the new frequency, then poll directly
                        for (int w = 0; w < 8 && !ct.IsCancellationRequested; w++)
                        {
                            Thread.Sleep(250);
                            DvbTelemetry t;
                            lock (_devLock)
                            {
                                t = _device != null ? _device.ReadTelemetry() : new DvbTelemetry();
                                _lastTel = t;
                            }
                            if (t.HasLock) { locked = true; break; }
                        }
                        if (locked)
                        {
                            _scanText = $"{label} ({freqHz / 1_000_000.0:0.#} MHz) — LOCK {_lastTel.SnrDb:F1} dB";
                            Thread.Sleep(2600);
                            MergeLiveServices();
                            lock (_savedChannels) _scanFound = Math.Max(0, _savedChannels.Count - beforeCount);
                        }
                    }
                    catch (Exception ex)
                    {
                        _scanText = $"{label} err: {ex.Message}";
                        Thread.Sleep(200);
                    }
                }
                _scanPct = 100;
                lock (_savedChannels) _scanText = $"Done · {_savedChannels.Count} channels";
            }
            finally { _scanning = false; }
        }, ct);
    }

    public void StopScan()
    {
        _scanCts?.Cancel();
        _scanning = false;
    }

    private static List<object> ListRecordings()
    {
        string dir = GetRecordingsDir();
        if (!Directory.Exists(dir)) return new List<object>();
        return Directory.GetFiles(dir, "*.ts")
            .Select(f => new FileInfo(f))
            .OrderByDescending(fi => fi.LastWriteTimeUtc)
            .Select(fi => (object)new
            {
                file = fi.Name,
                sizeMb = Math.Round(fi.Length / (1024.0 * 1024.0), 2),
                date = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm")
            })
            .ToList();
    }

    private static string GetRecordingsDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "WinDvb");

    public string StartRecording()
    {
        if (_recordFs != null) return _recordFile;
        string dir = GetRecordingsDir();
        Directory.CreateDirectory(dir);
        string name = $"WinDvb_{_currentFreqHz / 1_000_000L}MHz_{DateTime.Now:yyyyMMdd_HHmmss}.ts";
        _recordFile = Path.Combine(dir, name);
        _recordBytes = 0;
        _recordStart = DateTime.Now;
        _recordFs = File.Create(_recordFile);
        return _recordFile;
    }

    public void StopRecording()
    {
        var fs = _recordFs;
        _recordFs = null;
        if (fs != null) { try { fs.Flush(); fs.Dispose(); } catch { } }
        _recordFile = "";
    }

    private object BuildStatusSnapshot()
    {
        IDvbDevice? dev;
        lock (_devLock) dev = _device;
        var tel = _lastTel;
        double freqMhz = _currentFreqHz / 1_000_000.0;
        double quarterWaveCm = Math.Round((299.792 / freqMhz) * 25.0, 1);

        string adviceCode;
        if (dev == null) adviceCode = "no_device";
        else if (tel.HasLock && tel.Ber < 500) adviceCode = "excellent";
        else if (tel.HasLock || tel.FsmStage == 10) adviceCode = "marginal";
        else if (tel.DagcVal >= 240) adviceCode = "no_rf";
        else adviceCode = "searching";

        var defaultProg = _ts.GetProgram(0);
        return new
        {
            open = dev != null,
            deviceName = dev?.DeviceName ?? "",
            debugInfo = dev?.DebugInfo ?? "",
            isBlogV4 = dev?.IsRtlSdrBlogV4 ?? false,
            biasTeeOff = dev?.BiasTeeSafelyOff ?? true,
            freqHz = _currentFreqHz,
            bandwidthHz = _currentBwHz,
            deliverySystem = _currentSys.ToString(),
            vgaCode = _blogV4VgaCode,
            notchEnabled = _blogV4NotchEnabled,
            pllLocked = tel.PllLocked,
            fsmStage = tel.FsmStage,
            hasSignal = tel.HasSignal,
            hasCarrier = tel.HasCarrier,
            hasViterbi = tel.HasViterbi,
            hasSync = tel.HasSync,
            hasLock = tel.HasLock,
            snrDb = Math.Round(tel.SnrDb, 1),
            rfStrengthPct = tel.RfStrengthPct,
            ber = tel.Ber,
            dagc = tel.DagcVal,
            ifAgc = tel.IfAgcVal,
            constellation = tel.Constellation,
            fftMode = tel.FftMode,
            guardInterval = tel.GuardInterval,
            codeRate = tel.CodeRate,
            bitrateMbps = Math.Round(_bitrateMbps, 2),
            validTsPackets = _ts.TotalPackets,
            activeSid = defaultProg?.ServiceId ?? 0,
            videoPid = defaultProg?.VideoPid ?? 0,
            audioType = defaultProg?.AudioType ?? 0,
            recording = _recordFs != null,
            recordingFile = _recordFile,
            recordingMb = Math.Round(_recordBytes / (1024.0 * 1024.0), 2),
            recordingSec = _recordFs != null ? (int)(DateTime.Now - _recordStart).TotalSeconds : 0,
            scanning = _scanning,
            scanPct = _scanPct,
            scanText = _scanText,
            scanFound = _scanFound,
            quarterWaveCm,
            adviceCode,
            liveServices = _ts.GetLiveServices()
        };
    }

    private static void WriteJson(HttpListenerContext ctx, int status, object obj)
    {
        string json = JsonSerializer.Serialize(obj);
        WriteText(ctx, status, "application/json", json);
    }

    private static void WriteText(HttpListenerContext ctx, int status, string contentType, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = contentType + "; charset=utf-8";
        ctx.Response.Headers.Add("Access-Control-Allow-Origin", "*");
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        ctx.Response.Close();
    }

    public void Dispose()
    {
        CloseDevice();
        try { _http?.Stop(); _http?.Close(); } catch { }
    }
}
