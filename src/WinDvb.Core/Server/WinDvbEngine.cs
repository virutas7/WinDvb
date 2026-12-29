using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using WinDvb.Core.Analog;
using WinDvb.Core.Drivers;
using WinDvb.Core.Drivers.Rtl28xx;
using WinDvb.Core.Drivers.Tm6010;
using WinDvb.Core.Radio;
using WinDvb.Core.Services;
using WinDvb.Core.Ts;
using WinDvb.Core.Usb;

namespace WinDvb.Core.Server;

public sealed class RecordingItem
{
    public string File { get; set; } = "";
    public string FullPath { get; set; } = "";
    public double SizeMb { get; set; }
    public string Date { get; set; } = "";
}

public sealed class SpectrumPoint
{
    public int Channel { get; set; }
    public long FreqHz { get; set; }
    public double FreqMhz => FreqHz / 1_000_000.0;
    public int RfStrengthPct { get; set; }
    public int Dagc { get; set; }
    public int IfAgc { get; set; }
    public int FsmStage { get; set; }
    public double SnrDb { get; set; }
    public bool HasLock { get; set; }
}

public sealed class WinDvbStatusSnapshot
{
    public string AppVersion { get; init; } = WinDvbEngine.CurrentVersion;
    public bool Open { get; init; }
    public string DeviceName { get; init; } = "";
    public string DriverFamily { get; init; } = "";
    public string DebugInfo { get; init; } = "";
    public bool IsBlogV4 { get; init; }
    public bool IsExperimental { get; init; }
    public bool BiasTeeOff { get; init; } = true;
    public long FreqHz { get; init; }
    public int BandwidthHz { get; init; }
    public string DeliverySystem { get; init; } = "DVBT";
    public int VgaCode { get; init; }
    public bool NotchEnabled { get; init; }
    public bool PllLocked { get; init; }
    public int FsmStage { get; init; }
    public bool HasSignal { get; init; }
    public bool HasCarrier { get; init; }
    public bool HasViterbi { get; init; }
    public bool HasSync { get; init; }
    public bool HasLock { get; init; }
    public double SnrDb { get; init; }
    public int RfStrengthPct { get; init; }
    public int Ber { get; init; }
    public int Dagc { get; init; }
    public int IfAgc { get; init; }
    public string Constellation { get; init; } = "—";
    public string FftMode { get; init; } = "—";
    public string GuardInterval { get; init; } = "—";
    public string CodeRate { get; init; } = "—";
    public double BitrateMbps { get; init; }
    public long ValidTsPackets { get; init; }
    public long SyncErrors { get; init; }
    public int ActiveSid { get; init; }
    public int VideoPid { get; init; }
    public int AudioPid { get; init; }
    public int AudioType { get; init; }
    public string NowPlayingTitle { get; init; } = "";
    public bool Recording { get; init; }
    public string RecordingFile { get; init; } = "";
    public double RecordingMb { get; init; }
    public int RecordingSec { get; init; }
    public bool Scanning { get; init; }
    public int ScanPct { get; init; }
    public string ScanText { get; init; } = "";
    public int ScanFound { get; init; }
    public double QuarterWaveCm { get; init; }
    public string AdviceCode { get; init; } = "no_device";
    public List<SavedChannel> LiveServices { get; init; } = [];
}

/// <summary>
/// Full native WinDvb 3.0 runtime engine: manages WinUSB devices, 1 Hz telemetry,
/// regional UHF/VHF/DVB-C scanner, saved channels/favorites, lossless TS recorder,
/// non-blocking Channel-backed HTTP streaming server (/stream.ts, /playlist.m3u, /api/*),
/// and optional opt-in TelemetryService integration.
/// </summary>
public sealed class WinDvbEngine : IDisposable
{
    public const string CurrentVersion = "4.4.0";

    public RadioEngine Radio { get; } = new();
    public AnalogEngine Analog { get; } = new();
    private volatile bool _radioActive;
    private volatile bool _analogActive;
    private long _lastMergedServicesVersion = -1;

    private sealed class StreamClient
    {
        public required Channel<byte[]> Queue { get; init; }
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
    private WinUsbDeviceInfo? _deviceInfo;
    private Thread? _pumpThread;
    private CancellationTokenSource? _pumpCts;
    private CancellationTokenSource? _scanCts;
    private Task? _scanTask;
    private HttpListener? _http;
    private Thread? _httpThread;
    private volatile LiveTsPipeStream? _nativePipe;
    private DateTime _tuneTimestampUtc = DateTime.UtcNow;

    private long _currentFreqHz = 538_000_000L;
    private int _currentBwHz = 8_000_000;
    private DeliverySystem _currentSys = DeliverySystem.DVBT;
    private int _blogV4VgaCode = 0x0A;
    private bool _blogV4NotchEnabled = true;

    private double _bitrateMbps;
    private volatile bool _scanning;
    private int _activeTunes;
    private int _tuneGen;
    private volatile bool _forceFastTelPoll;
    private volatile int _scanPct;
    private volatile string _scanText = "";
    private volatile int _scanFound;
    private DvbTelemetry _lastTel = new();

    private readonly object _recordLock = new();
    private FileStream? _recordFs;
    private string _recordFile = "";
    private int _recordServiceId;
    private byte _recordPatCc;
    private byte _recordPmtCc;
    private int _recordLastPatTick;
    private long _recordBytes;
    private DateTime _recordStart;

    public int Port { get; private set; }
    public string BaseUrl => $"http://127.0.0.1:{Port}/";
    public bool IsLanServerRunning => _http != null && _http.IsListening;
    public TelemetryService? Telemetry { get; set; }

    public WinDvbEngine(int port = 8765, TelemetryService? telemetry = null)
    {
        Port = port;
        Telemetry = telemetry;
        Radio.Telemetry = telemetry;
        Analog.Telemetry = telemetry;
        _savedChannels = ChannelStore.Load();
    }

    public LiveTsPipeStream AttachNativePlayerPipe()
    {
        DetachNativePlayerPipe();
        var pipe = new LiveTsPipeStream();
        _nativePipe = pipe;
        return pipe;
    }

    public void DetachNativePlayerPipe()
    {
        var old = Interlocked.Exchange(ref _nativePipe, null);
        if (old != null)
        {
            old.ClosePipe();
            old.Dispose();
        }
    }

    public string GetCurrentStreamUrl(int sid = 0) =>
        sid > 0 ? $"{BaseUrl}stream.ts?sid={sid}" : $"{BaseUrl}stream.ts";

    public void StartServer() => StartLanServer(Port);

    public void StartLanServer(int port)
    {
        if (_http != null && _http.IsListening) return;
        Port = port;
        _http = new HttpListener();
        _http.Prefixes.Add(BaseUrl);
        _http.Start();
        _httpThread = new Thread(ServeLoop) { IsBackground = true, Name = "WinDvb-LAN-HTTP" };
        _httpThread.Start();
    }

    public void StopLanServer()
    {
        var h = _http;
        _http = null;
        if (h != null)
        {
            try { h.Stop(); h.Close(); } catch { }
        }
        foreach (var kv in _streamClients)
        {
            if (_streamClients.TryRemove(kv.Key, out var c))
                c.Queue.Writer.TryComplete();
        }
    }

    public List<PidStatItem> GetPidStats()
    {
        double elapsed = Math.Max(0.5, (DateTime.UtcNow - _tuneTimestampUtc).TotalSeconds);
        return _ts.GetPidStats(elapsed);
    }

    public async Task<List<SpectrumPoint>> RunUhfSpectrumSweepAsync(
        int startCh, int endCh, IProgress<SpectrumPoint>? progress = null, CancellationToken ct = default)
    {
        var results = new List<SpectrumPoint>();
        EnsureDeviceOpen();

        await Task.Run(() =>
        {
            for (int ch = startCh; ch <= endCh && !ct.IsCancellationRequested; ch++)
            {
                long freqHz = (306L + ch * 8L) * 1_000_000L;
                var pt = new SpectrumPoint { Channel = ch, FreqHz = freqHz };
                try
                {
                    Tune(freqHz, 8_000_000, DeliverySystem.DVBT);
                    Thread.Sleep(260);
                    DvbTelemetry t;
                    lock (_devLock)
                    {
                        t = _device != null ? _device.ReadTelemetry() : new DvbTelemetry();
                        _lastTel = t;
                    }
                    pt.Dagc = t.DagcVal;
                    pt.IfAgc = t.IfAgcVal;
                    pt.FsmStage = t.FsmStage;
                    pt.SnrDb = Math.Round(t.SnrDb, 1);
                    pt.HasLock = t.HasLock;
                    // Derive energy bar even when not fully locked (lower DAGC = stronger RF energy)
                    int energyFromDagc = Math.Clamp((int)Math.Round(((255 - Math.Clamp(t.DagcVal, 0, 255)) / 255.0) * 100.0), 0, 100);
                    pt.RfStrengthPct = t.HasLock ? Math.Max(energyFromDagc, Math.Clamp((int)(t.SnrDb * 3.0), 20, 100)) : energyFromDagc;
                }
                catch
                {
                    pt.RfStrengthPct = 0;
                }
                results.Add(pt);
                progress?.Report(pt);
            }
        }, ct).ConfigureAwait(false);

        return results;
    }

    public int ImportChannelPack(string jsonPath)
    {
        if (!File.Exists(jsonPath)) return 0;
        var imported = JsonSerializer.Deserialize<List<SavedChannel>>(File.ReadAllText(jsonPath)) ?? [];
        int added = 0;
        lock (_savedChannels)
        {
            foreach (var ch in imported)
            {
                if (!_savedChannels.Any(x => x.ServiceId == ch.ServiceId && x.FrequencyHz == ch.FrequencyHz))
                {
                    _savedChannels.Add(ch);
                    added++;
                }
            }
            if (added > 0) ChannelStore.Save(_savedChannels);
        }
        return added;
    }

    private void ServeLoop()
    {
        while (_http != null && _http.IsListening)
        {
            try
            {
                var ctx = _http.GetContext();
                _ = Task.Run(() => HandleRequestAsync(ctx));
            }
            catch { break; }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        string path = ctx.Request.Url?.AbsolutePath ?? "/";
        try
        {
            if (path == "/stream.ts")
            {
                await HandleStreamAsync(ctx).ConfigureAwait(false);
                return;
            }

            if (path == "/playlist.m3u")
            {
                var sb = new StringBuilder("#EXTM3U\n");
                sb.AppendLine("#EXTINF:-1,WinDvb Live Multiplex");
                sb.AppendLine($"{BaseUrl}stream.ts");
                lock (_savedChannels)
                {
                    foreach (var ch in _savedChannels)
                    {
                        sb.AppendLine($"#EXTINF:-1 group-title=\"{ch.Group}\",{ch.Name}");
                        sb.AppendLine($"{BaseUrl}stream.ts?freq={ch.FrequencyHz / 1_000_000L}&sid={ch.ServiceId}");
                    }
                }
                WriteText(ctx, 200, "audio/x-mpegurl", sb.ToString());
                return;
            }

            if (path == "/api/devices")
                WriteJson(ctx, 200, DvbDeviceRegistry.DiscoverDevices());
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
                long freq = long.TryParse(ctx.Request.QueryString["freq"], out long f) ? f : 538;
                if (freq < 2000) freq *= 1_000_000L;
                int bw = int.TryParse(ctx.Request.QueryString["bw"], out int b) ? b : 8;
                if (bw < 100) bw *= 1_000_000;
                var sys = Enum.TryParse<DeliverySystem>(ctx.Request.QueryString["sys"], true, out var s) ? s : DeliverySystem.DVBT;
                Tune(freq, bw, sys);
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/options")
            {
                int vga = int.TryParse(ctx.Request.QueryString["vga"], out int v) ? v : _blogV4VgaCode;
                bool notch = bool.TryParse(ctx.Request.QueryString["notch"], out bool n) ? n : _blogV4NotchEnabled;
                SetBlogV4Options(vga, notch);
                WriteJson(ctx, 200, new { ok = true, vga = _blogV4VgaCode, notch = _blogV4NotchEnabled });
            }
            else if (path == "/api/status")
                WriteJson(ctx, 200, GetStatusSnapshot(), camelCase: true);
            else if (path == "/api/channels")
                WriteJson(ctx, 200, GetSavedChannels());
            else if (path == "/api/channels/fav")
            {
                int sid = int.TryParse(ctx.Request.QueryString["sid"], out int s) ? s : 0;
                long freq = long.TryParse(ctx.Request.QueryString["freq"], out long f) ? f : 0;
                ToggleFavorite(sid, freq);
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/channels/clear")
            {
                ClearChannels();
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/scan/start")
            {
                string region = ctx.Request.QueryString["region"] ?? "eu";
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
                WriteJson(ctx, 200, new { ok = true, file = StartRecording() });
            else if (path == "/api/record/stop")
            {
                StopRecording();
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/recordings")
                WriteJson(ctx, 200, GetRecordings(), camelCase: true);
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
                DeleteRecording(ctx.Request.QueryString["file"] ?? "");
                WriteJson(ctx, 200, new { ok = true });
            }
            else if (path == "/api/open-recordings")
            {
                OpenRecordingsFolder();
                WriteJson(ctx, 200, new { ok = true });
            }
            else
                WriteText(ctx, 404, "text/plain", "Not found");
        }
        catch (Exception ex)
        {
            Telemetry?.RecordError($"http:{path}", ex);
            try { WriteJson(ctx, 500, new { ok = false, error = ex.Message }); } catch { }
        }
    }

    private async Task HandleStreamAsync(HttpListenerContext ctx)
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

        var channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(48)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        var id = Guid.NewGuid();
        var client = new StreamClient
        {
            Queue = channel,
            RequestedSid = reqSid,
            Spts = spts,
            IncludeAc3 = includeAc3
        };
        _streamClients[id] = client;

        try
        {
            var output = ctx.Response.OutputStream;
            await foreach (var chunk in channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                await output.WriteAsync(chunk).ConfigureAwait(false);
            }
        }
        catch
        {
            // Client disconnected or response closed
        }
        finally
        {
            _streamClients.TryRemove(id, out _);
            channel.Writer.TryComplete();
            try { ctx.Response.Close(); } catch { }
        }
    }

    public List<WinUsbDeviceInfo> DiscoverDevices() => DvbDeviceRegistry.DiscoverDevices();

    public void OpenDevice(int index)
    {
        CloseDevice();
        var devs = DvbDeviceRegistry.DiscoverDevices();
        if (devs.Count == 0)
            throw new IOException("No WinUSB/libusbK tuner found. Click 'USB Driver' in the top bar to install the driver in 1 click.");
        var chosen = devs[Math.Clamp(index, 0, devs.Count - 1)];
        try
        {
            var dev = DvbDeviceRegistry.CreateDevice(chosen);
            dev.Open();
            dev.SetBlogV4Options(_blogV4VgaCode, _blogV4NotchEnabled);

            lock (_devLock)
            {
                _device = dev;
                _deviceInfo = chosen;
            }
            Telemetry?.RecordDeviceOpen(true, chosen.DriverFamily, chosen.VendorId, chosen.ProductId, dev.IsRtlSdrBlogV4, dev.IsExperimental, null, dev.DebugInfo);
            StartPump();
        }
        catch (Exception ex)
        {
            Telemetry?.RecordDeviceOpen(false, chosen.DriverFamily, chosen.VendorId, chosen.ProductId, chosen.IsRtlSdrBlogV4, chosen.IsExperimental, ex.Message, chosen.DisplayName);
            throw;
        }
    }

    public void OpenDeviceByInfo(WinUsbDeviceInfo chosen)
    {
        CloseDevice();
        try
        {
            var dev = DvbDeviceRegistry.CreateDevice(chosen);
            dev.Open();
            dev.SetBlogV4Options(_blogV4VgaCode, _blogV4NotchEnabled);

            lock (_devLock)
            {
                _device = dev;
                _deviceInfo = chosen;
            }
            Telemetry?.RecordDeviceOpen(true, chosen.DriverFamily, chosen.VendorId, chosen.ProductId, dev.IsRtlSdrBlogV4, dev.IsExperimental, null, dev.DebugInfo);
            StartPump();
        }
        catch (Exception ex)
        {
            Telemetry?.RecordDeviceOpen(false, chosen.DriverFamily, chosen.VendorId, chosen.ProductId, chosen.IsRtlSdrBlogV4, chosen.IsExperimental, ex.Message, chosen.DisplayName);
            throw;
        }
    }

    public void CloseDevice()
    {
        StopAnalog();
        StopRadio();
        StopScan();
        StopRecording();
        DetachNativePlayerPipe();
        _pumpCts?.Cancel();
        lock (_devLock) { try { _device?.AbortTsPipe(); } catch { } }
        _pumpThread?.Join(2500);
        _pumpThread = null;
        _pumpCts?.Dispose();
        _pumpCts = null;

        foreach (var kv in _streamClients)
        {
            if (_streamClients.TryRemove(kv.Key, out var c))
                c.Queue.Writer.TryComplete();
        }

        lock (_devLock)
        {
            _device?.Dispose();
            _device = null;
            _deviceInfo = null;
        }
        _lastTel = new DvbTelemetry();
        _bitrateMbps = 0;
    }

    private void EnsureDeviceOpen()
    {
        bool needOpen;
        lock (_devLock) needOpen = _device == null;
        if (needOpen) OpenDevice(0);
    }

    public string GetActiveDriverFamily()
    {
        lock (_devLock) return _deviceInfo?.DriverFamily ?? "";
    }

    public IDvbDevice? GetActiveDevice()
    {
        lock (_devLock) return _device;
    }

    public void StartAnalogTv(long freqHz, AnalogVideoStandard std, AnalogInputSource input, AudioMuxSource amux, bool rtlAudioOnly = false)
    {
        StopRadio();
        StopScan();
        StopRecording();
        DetachNativePlayerPipe();
        EnsureDeviceOpen();

        IDvbDevice? dev;
        lock (_devLock) dev = _device;
        if (dev is HauppaugeTm6010Device tmDev)
        {
            _analogActive = true;
            try { Analog.StartTm6010(tmDev, freqHz, std, input, amux); }
            catch { _analogActive = false; throw; }
        }
        else if (dev is Rtl2832Device rtlDev)
        {
            _analogActive = true;
            try
            {
                if (rtlAudioOnly)
                    Analog.StartRtlAudioOnly(rtlDev, freqHz, std);
                else
                    Analog.StartRtlExperimental(rtlDev, freqHz, std);
            }
            catch { _analogActive = false; throw; }
        }
        else
        {
            throw new NotSupportedException("Analog TV requires a Hauppauge HVR-900H (TM6010 / libusbK) or an RTL2832U dongle (experimental video/audio mode).");
        }
    }

    public void StartAnalogScan(AnalogVideoStandard std)
    {
        StopRadio();
        StopScan();
        StopRecording();
        DetachNativePlayerPipe();
        EnsureDeviceOpen();

        IDvbDevice? dev;
        lock (_devLock) dev = _device;
        if (dev is HauppaugeTm6010Device tmDev)
        {
            _analogActive = true;
            try { Analog.StartAnalogScan(tmDev, std); }
            catch { _analogActive = false; throw; }
        }
        else if (dev is Rtl2832Device rtlDev)
        {
            _analogActive = true;
            try { Analog.StartAnalogScan(rtlDev, std); }
            catch { _analogActive = false; throw; }
        }
        else
        {
            throw new NotSupportedException("Analog channel scan requires a Hauppauge HVR-900H (TM6010 / libusbK) or an RTL2832U / Blog V4 dongle.");
        }
    }

    public void StopAnalog()
    {
        if (!_analogActive && !Analog.IsActive) return;
        Analog.Stop();
        _analogActive = false;
    }

    public void SetBlogV4Options(int vgaCode, bool notchEnabled)
    {
        _blogV4VgaCode = Math.Clamp(vgaCode, 0, 15);
        _blogV4NotchEnabled = notchEnabled;
        lock (_devLock)
            _device?.SetBlogV4Options(_blogV4VgaCode, _blogV4NotchEnabled);
    }

    public void StartFmRadio(long freqHz)
    {
        StopAnalog();
        StopScan();
        StopRecording();
        DetachNativePlayerPipe();
        EnsureDeviceOpen();

        IDvbDevice? dev;
        lock (_devLock) dev = _device;
        if (dev is HauppaugeTm6010Device tmDev)
        {
            _radioActive = true;
            Radio.StartTm6010Fm(tmDev, freqHz);
            return;
        }
        if (dev is Rtl2832Device rtl)
        {
            _radioActive = true;
            Radio.StartFm(rtl, freqHz);
            return;
        }
        throw new NotSupportedException("FM Radio requires an RTL2832U SDR dongle or Hauppauge HVR-900H (TM6010 / libusbK).");
    }

    public void StartDabRadio(string channel)
    {
        StopAnalog();
        StopScan();
        StopRecording();
        DetachNativePlayerPipe();
        Rtl2832Device rtl = EnsureRtlDeviceForRadio();
        _radioActive = true;
        Radio.StartDab(rtl, channel);
    }

    public void StartFmBandScan(double startMhz = 87.5, double endMhz = 108.0)
    {
        StopAnalog();
        StopScan();
        StopRecording();
        DetachNativePlayerPipe();
        EnsureDeviceOpen();

        IDvbDevice? dev;
        lock (_devLock) dev = _device;
        if (dev is HauppaugeTm6010Device tmDev)
        {
            _radioActive = true;
            Radio.StartTm6010FmScan(tmDev, startMhz, endMhz);
            return;
        }
        if (dev is Rtl2832Device rtl)
        {
            _radioActive = true;
            Radio.StartFmBandScan(rtl, startMhz, endMhz);
            return;
        }
        throw new NotSupportedException("FM Band Scan requires an RTL2832U SDR dongle or Hauppauge HVR-900H (TM6010 / libusbK).");
    }

    public void StartDabBandScan()
    {
        StopAnalog();
        StopScan();
        StopRecording();
        DetachNativePlayerPipe();
        Rtl2832Device rtl = EnsureRtlDeviceForRadio();
        _radioActive = true;
        Radio.StartDabBandScan(rtl);
    }

    public void StartIsdbt1Seg(int channel)
    {
        StopAnalog();
        StopScan();
        StopRecording();
        DetachNativePlayerPipe();
        Rtl2832Device rtl = EnsureRtlDeviceForRadio();
        _radioActive = true;
        Radio.StartIsdbt(rtl, channel);
    }

    public void StartIsdbt1SegScan(int startCh = 14, int endCh = 69)
    {
        StopAnalog();
        StopScan();
        StopRecording();
        DetachNativePlayerPipe();
        Rtl2832Device rtl = EnsureRtlDeviceForRadio();
        _radioActive = true;
        Radio.StartIsdbtBandScan(rtl, startCh, endCh);
    }

    public void StopRadio()
    {
        if (!_radioActive && !Radio.IsActive) return;
        Radio.Stop();
        _radioActive = false;
    }

    private Rtl2832Device EnsureRtlDeviceForRadio()
    {
        EnsureDeviceOpen();
        lock (_devLock)
        {
            if (_device is not Rtl2832Device rtl)
                throw new NotSupportedException("FM/DAB+/ISDB-T SDR Radio mode requires an RTL2832U-based dongle (RTL-SDR Blog V4/V3, R820T/R828D).");
            return rtl;
        }
    }

    public void Tune(long freqHz, int bwHz, DeliverySystem sys)
    {
        StopRecording();
        StopAnalog();
        StopRadio();
        Interlocked.Increment(ref _activeTunes);
        Interlocked.Increment(ref _tuneGen);
        try
        {
            EnsureDeviceOpen();
            lock (_devLock)
            {
                try { _device?.AbortTsPipe(); } catch { }
                _lastTel = new DvbTelemetry();
                _bitrateMbps = 0;
                _lastMergedServicesVersion = -1;
                _device!.Tune(freqHz, bwHz, sys);
                _currentFreqHz = freqHz;
                _currentBwHz = bwHz;
                _currentSys = sys;
                _tuneTimestampUtc = DateTime.UtcNow;
                _ts.Reset(freqHz, bwHz, sys.ToString());
                _forceFastTelPoll = true;
            }
        }
        catch (NotSupportedException) when (_scanning)
        {
            throw;
        }
        catch (Exception ex)
        {
            Telemetry?.RecordTuneSample(
                freqHz, bwHz, sys.ToString(),
                _device?.IsRtlSdrBlogV4 ?? false, _blogV4VgaCode, _blogV4NotchEnabled,
                false, 0, false, 0, 0, 0, 0, "—", "—", "—", 0, ex.Message);
            throw;
        }
        finally
        {
            Interlocked.Decrement(ref _activeTunes);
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

                if (Volatile.Read(ref _activeTunes) > 0 || _radioActive || _analogActive)
                {
                    if (_analogActive && !Analog.IsActive && !Analog.IsScanning)
                        _analogActive = false;
                    else
                    {
                        Thread.Sleep(50);
                        continue;
                    }
                }

                // Fast-poll telemetry every 100 ms while acquiring lock (fast zapping), 850 ms once locked
                int telIntervalMs = _lastTel.HasLock ? 850 : 100;
                if (_forceFastTelPoll || swTel.ElapsedMilliseconds >= telIntervalMs)
                {
                    _forceFastTelPoll = false;
                    swTel.Restart();
                    try
                    {
                        lock (_devLock)
                        {
                            if (_device != null && Volatile.Read(ref _activeTunes) == 0)
                                _lastTel = _device.ReadTelemetry();
                        }
                    }
                    catch { }
                }

                // Read TS bulk pipe only when locked and not currently tuning
                if (_lastTel.HasLock && Volatile.Read(ref _activeTunes) == 0)
                {
                    int genBefore = Volatile.Read(ref _tuneGen);
                    try
                    {
                        int n = dev.ReadTsBulk(buf, buf.Length, out int err);
                        if (Volatile.Read(ref _activeTunes) > 0 || Volatile.Read(ref _tuneGen) != genBefore || ct.IsCancellationRequested)
                            continue;
                        if (n > 0)
                        {
                            int alignedLen = _ts.FeedAndAlign(buf, n, out byte[] aligned);
                            if (alignedLen > 0)
                            {
                                long ver = _ts.ServicesVersion;
                                if (ver != _lastMergedServicesVersion)
                                {
                                    _lastMergedServicesVersion = ver;
                                    MergeLiveServices();
                                }
                                windowBytes += alignedLen;

                                WriteRecordingBuffer(aligned, alignedLen);

                                _nativePipe?.Enqueue(aligned, alignedLen);
                                EnqueueForClients(aligned, alignedLen);
                            }
                        }
                        else
                        {
                            Thread.Sleep(err == 121 ? 20 : 60);
                        }
                    }
                    catch
                    {
                        Thread.Sleep(60);
                    }
                }
                else
                {
                    Thread.Sleep(35);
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

    private void EnqueueForClients(byte[] aligned, int alignedLen)
    {
        if (_streamClients.IsEmpty) return;
        int nowTick = Environment.TickCount;

        foreach (var kv in _streamClients)
        {
            var client = kv.Value;
            if (!client.Spts)
            {
                byte[] copy = new byte[alignedLen];
                Array.Copy(aligned, 0, copy, 0, alignedLen);
                client.Queue.Writer.TryWrite(copy);
                continue;
            }

            var prog = _ts.GetProgram(client.RequestedSid);
            if (prog == null || (!prog.HasVideo && prog.AudioPid <= 0)) continue;

            if (client.ActiveSid != prog.ServiceId)
            {
                client.ActiveSid = prog.ServiceId;
                client.SentPsi = false;
            }

            bool isAc3 = prog.AudioType is 0x06 or 0x81 or 0x87;
            bool keepAudio = prog.AudioPid > 0 && (client.IncludeAc3 || !isAc3);

            bool emitPsi = !client.SentPsi || unchecked(nowTick - client.LastPatSentAt) >= 250;
            int outLen = 0;
            byte[]? temp = null;

            for (int off = 0; off + 188 <= alignedLen; off += 188)
            {
                int pid = ((aligned[off + 1] & 0x1F) << 8) | aligned[off + 2];
                if ((prog.VideoPid > 0 && pid == prog.VideoPid) || (prog.PcrPid > 0 && pid == prog.PcrPid) || (keepAudio && pid == prog.AudioPid))
                {
                    temp ??= new byte[alignedLen + (emitPsi ? 376 : 0)];
                    if (emitPsi && outLen == 0)
                    {
                        byte[] pat = _ts.BuildSingleProgramPat(prog.ServiceId, prog.PmtPid, client.PatCc++);
                        byte[] pmt = MpegTsEngine.BuildMinimalPmt(prog, client.IncludeAc3, client.PmtCc++);
                        Array.Copy(pat, 0, temp, 0, 188);
                        Array.Copy(pmt, 0, temp, 188, 188);
                        outLen = 376;
                        client.LastPatSentAt = nowTick;
                        client.SentPsi = true;
                        emitPsi = false;
                    }
                    Array.Copy(aligned, off, temp, outLen, 188);
                    outLen += 188;
                }
            }

            if (temp != null && outLen > 0)
            {
                if (outLen == temp.Length)
                    client.Queue.Writer.TryWrite(temp);
                else
                {
                    byte[] trimmed = new byte[outLen];
                    Array.Copy(temp, 0, trimmed, 0, outLen);
                    client.Queue.Writer.TryWrite(trimmed);
                }
            }
        }
    }

    public List<SavedChannel> GetSavedChannels()
    {
        lock (_savedChannels)
            return _savedChannels.ToList();
    }

    public void ToggleFavorite(int sid, long freqHz)
    {
        lock (_savedChannels)
        {
            var ch = _savedChannels.FirstOrDefault(c => c.ServiceId == sid && (freqHz == 0 || c.FrequencyHz == freqHz));
            if (ch != null)
            {
                ch.Favorite = !ch.Favorite;
                ChannelStore.Save(_savedChannels);
            }
        }
    }

    public void ClearChannels()
    {
        lock (_savedChannels)
        {
            _savedChannels.Clear();
            ChannelStore.Save(_savedChannels);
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

    public static List<(string Label, long FreqHz, int BwHz, DeliverySystem Sys)> BuildScanPlan(
        string region, int startCh, int endCh, int bwMhz, DeliverySystem sys)
    {
        var list = new List<(string, long, int, DeliverySystem)>();
        long[] euVhf = [177_500_000, 184_500_000, 191_500_000, 198_500_000, 205_500_000, 212_500_000, 219_500_000, 226_500_000];
        switch (region.ToLowerInvariant())
        {
            case "au":
                long[] auVhf = [177_500_000, 184_500_000, 191_500_000, 198_500_000, 205_500_000, 212_500_000, 219_500_000, 226_500_000];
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
            case "eu_vhf":
                for (int i = 0; i < euVhf.Length; i++) list.Add(($"VHF Ch {5 + i}", euVhf[i], 7_000_000, DeliverySystem.DVBT));
                break;
            case "eu_uhf":
                for (int ch = 21; ch <= 60; ch++) list.Add(($"UHF Ch {ch}", (306L + ch * 8L) * 1_000_000L, 8_000_000, sys));
                break;
            case "it":
                for (int i = 0; i < euVhf.Length; i++) list.Add(($"VHF Ch {5 + i}", euVhf[i], 7_000_000, DeliverySystem.DVBT));
                for (int ch = 21; ch <= 48; ch++) list.Add(($"UHF Ch {ch}", (306L + ch * 8L) * 1_000_000L, 8_000_000, sys));
                break;
            case "uk":
            case "es":
            case "fr":
                for (int ch = 21; ch <= 48; ch++) list.Add(($"Ch {ch}", (306L + ch * 8L) * 1_000_000L, 8_000_000, sys));
                break;
            case "eu":
                for (int i = 0; i < euVhf.Length; i++) list.Add(($"VHF Ch {5 + i}", euVhf[i], 7_000_000, DeliverySystem.DVBT));
                for (int ch = 21; ch <= 60; ch++) list.Add(($"UHF Ch {ch}", (306L + ch * 8L) * 1_000_000L, 8_000_000, sys));
                break;
            default:
                int bwHz = Math.Clamp(bwMhz, 6, 8) * 1_000_000;
                for (int ch = startCh; ch <= endCh; ch++)
                    list.Add(($"Ch {ch}", (306L + ch * 8L) * 1_000_000L, bwHz, sys));
                break;
        }
        return list;
    }

    public static (bool Passed, string Summary) RunScanPlanSelfTest()
    {
        var eu = BuildScanPlan("eu", 21, 60, 8, DeliverySystem.DVBT);
        var euVhf = BuildScanPlan("eu_vhf", 5, 12, 7, DeliverySystem.DVBT);
        var euUhf = BuildScanPlan("eu_uhf", 21, 60, 8, DeliverySystem.DVBT);
        var it = BuildScanPlan("it", 21, 48, 8, DeliverySystem.DVBT);
        var de = BuildScanPlan("de", 21, 48, 8, DeliverySystem.DVBT);
        var dvbc = BuildScanPlan("dvbc", 0, 0, 8, DeliverySystem.DVBT);
        var au = BuildScanPlan("au", 0, 0, 7, DeliverySystem.DVBT);
        var tw = BuildScanPlan("tw", 24, 50, 6, DeliverySystem.DVBT);

        bool euOk = eu.Count == 48 && eu.Any(p => p.FreqHz == 184_500_000 && p.BwHz == 7_000_000) && eu.Any(p => p.FreqHz == 538_000_000 && p.BwHz == 8_000_000);
        bool vhfOk = euVhf.Count == 8 && euVhf[0].FreqHz == 177_500_000 && euVhf[^1].FreqHz == 226_500_000 && euVhf.All(p => p.BwHz == 7_000_000);
        bool uhfOk = euUhf.Count == 40 && euUhf.All(p => p.BwHz == 8_000_000);
        bool itOk = it.Count == 36 && it.Any(p => p.FreqHz == 184_500_000 && p.BwHz == 7_000_000);
        bool deOk = de.Count == 28 && de.All(p => p.Sys == DeliverySystem.DVBT2);
        bool dvbcOk = dvbc.Count == 94 && dvbc.All(p => p.Sys == DeliverySystem.DVBC);
        bool auOk = au.Count == 32 && au.All(p => p.BwHz == 7_000_000);
        bool twOk = tw.Count == 27 && tw.All(p => p.BwHz == 6_000_000);

        bool ok = euOk && vhfOk && uhfOk && itOk && deOk && dvbcOk && auOk && twOk;
        return (ok, $"eu={eu.Count}({euOk}), eu_vhf={euVhf.Count}({vhfOk}), eu_uhf={euUhf.Count}({uhfOk}), it={it.Count}({itOk}), de={de.Count}({deOk}), dvbc={dvbc.Count}({dvbcOk}), au={au.Count}({auOk}), tw={tw.Count}({twOk})");
    }

    public void StartRegionScan(string region, int startCh = 21, int endCh = 48, int bwMhz = 8, DeliverySystem sys = DeliverySystem.DVBT)
    {
        if (_scanning) return;
        StopRecording();
        StopAnalog();
        StopRadio();
        EnsureDeviceOpen();

        var plan = BuildScanPlan(region, startCh, endCh, bwMhz, sys);
        IDvbDevice? dev;
        lock (_devLock) dev = _device;
        var neededSystems = plan.Select(p => p.Sys).Distinct().ToArray();
        if (dev != null && neededSystems.Length > 0 && !neededSystems.Any(s => dev.SupportedSystems.Contains(s)))
        {
            _scanning = false;
            throw new NotSupportedException(
                $"Your connected tuner ({dev.DeviceName}) supports {string.Join("/", dev.SupportedSystems)} only. This scan preset requires {string.Join("/", neededSystems)} (e.g. a Si2168 / MyGica T230C / Astrometa DVB-T2/C tuner).");
        }

        var cts = new CancellationTokenSource();
        _scanCts = cts;
        var ct = cts.Token;
        _scanning = true;
        _scanPct = 0;
        _scanFound = 0;

        _scanTask = Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            int lockedMuxes = 0;
            int scannedCount = 0;
            int beforeCount;
            lock (_savedChannels) beforeCount = _savedChannels.Count;

            try
            {
                int total = Math.Max(1, plan.Count);
                for (int i = 0; i < plan.Count && !ct.IsCancellationRequested; i++)
                {
                    var (label, freqHz, bwHz, dsys) = plan[i];
                    _scanPct = (i * 100) / total;
                    _scanText = $"{label} ({freqHz / 1_000_000.0:0.#} MHz)...";
                    scannedCount++;
                    bool appliedVgaRelief = false;
                    try
                    {
                        Tune(freqHz, bwHz, dsys);
                        bool locked = false;
                        DvbTelemetry lastT = new();
                        int maxChecks = 7;
                        for (int w = 0; w < maxChecks && !ct.IsCancellationRequested; w++)
                        {
                            Thread.Sleep(250);
                            lock (_devLock)
                            {
                                lastT = _device != null ? _device.ReadTelemetry() : new DvbTelemetry();
                                _lastTel = lastT;
                            }
                            if (lastT.HasLock) { locked = true; break; }
                            if (lastT.FsmStage == 9 && lastT.SnrDb > 2.0 && maxChecks < 10)
                                maxChecks = 10;
                            if (lastT.FsmStage >= 10 && maxChecks < 14)
                                maxChecks = 14;

                            if (!appliedVgaRelief && w == 7 && lastT.FsmStage == 10 && lastT.DagcVal <= 15 &&
                                _device != null && _device.IsRtlSdrBlogV4 && _blogV4VgaCode > 5)
                            {
                                appliedVgaRelief = true;
                                lock (_devLock)
                                    _device?.SetBlogV4Options(Math.Max(4, _blogV4VgaCode - 4), _blogV4NotchEnabled);
                                if (maxChecks < 16) maxChecks = 16;
                            }
                        }
                        if (locked)
                        {
                            lockedMuxes++;
                            _scanText = $"{label} ({freqHz / 1_000_000.0:0.#} MHz) — LOCK {lastT.SnrDb:F1} dB";
                            // Cancellation-aware PSI/SDT wait: up to 4.5s (5.5s on high BER), exit early once service list stabilizes
                            int maxWaitMs = lastT.Ber > 1000 ? 5500 : 4500;
                            int waited = 0, lastCnt = 0, stableMs = 0;
                            while (waited < maxWaitMs && !ct.IsCancellationRequested)
                            {
                                if (ct.WaitHandle.WaitOne(200)) break;
                                waited += 200;
                                int curCnt = _ts.GetLiveServices().Count;
                                if (curCnt > 0)
                                {
                                    if (curCnt == lastCnt) stableMs += 200;
                                    else { lastCnt = curCnt; stableMs = 0; }
                                    if (stableMs >= 800 && waited >= 1800) break;
                                }
                            }
                            MergeLiveServices();
                            lock (_savedChannels) _scanFound = Math.Max(0, _savedChannels.Count - beforeCount);
                        }
                        Telemetry?.RecordTuneSample(
                            freqHz, bwHz, dsys.ToString(),
                            _device?.IsRtlSdrBlogV4 ?? false, _blogV4VgaCode, _blogV4NotchEnabled,
                            lastT.PllLocked, lastT.FsmStage, locked,
                            lastT.SnrDb, lastT.Ber, lastT.DagcVal, lastT.IfAgcVal,
                            lastT.Constellation, lastT.FftMode, lastT.CodeRate,
                            _ts.GetLiveServices().Count);
                    }
                    catch (NotSupportedException ex)
                    {
                        _scanText = ex.Message;
                        break;
                    }
                    catch (Exception ex)
                    {
                        _scanText = $"{label}: {ex.Message}";
                        Thread.Sleep(180);
                    }
                    finally
                    {
                        if (appliedVgaRelief)
                        {
                            lock (_devLock)
                                _device?.SetBlogV4Options(_blogV4VgaCode, _blogV4NotchEnabled);
                        }
                    }
                }
                _scanPct = ct.IsCancellationRequested ? _scanPct : 100;
                int totalSaved;
                lock (_savedChannels) totalSaved = _savedChannels.Count;
                _scanText = ct.IsCancellationRequested
                    ? $"Stopped · {totalSaved} channels"
                    : $"Done · {totalSaved} channels";
                Telemetry?.RecordScanSummary(region, scannedCount, lockedMuxes, Math.Max(0, totalSaved - beforeCount), sw.ElapsedMilliseconds, ct.IsCancellationRequested);
            }
            finally
            {
                if (ReferenceEquals(_scanCts, cts))
                {
                    _scanning = false;
                    _scanCts = null;
                }
                cts.Dispose();
            }
        }, ct);
    }

    public void StopScan()
    {
        var cts = Interlocked.Exchange(ref _scanCts, null);
        var task = Interlocked.Exchange(ref _scanTask, null);
        try { cts?.Cancel(); } catch { }
        if (task != null)
        {
            try { task.Wait(4000); } catch { }
        }
        _scanning = false;
    }

    public static string GetRecordingsDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "WinDvb");

    public List<RecordingItem> GetRecordings()
    {
        string dir = GetRecordingsDir();
        if (!Directory.Exists(dir)) return [];
        return Directory.GetFiles(dir, "*.ts")
            .Select(f => new FileInfo(f))
            .OrderByDescending(fi => fi.LastWriteTimeUtc)
            .Select(fi => new RecordingItem
            {
                File = fi.Name,
                FullPath = fi.FullName,
                SizeMb = Math.Round(fi.Length / (1024.0 * 1024.0), 2),
                Date = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm")
            })
            .ToList();
    }

    public void DeleteRecording(string fileName)
    {
        string safe = Path.GetFileName(fileName);
        if (string.IsNullOrEmpty(safe)) return;
        string full = Path.Combine(GetRecordingsDir(), safe);
        if (File.Exists(full)) File.Delete(full);
    }

    public void OpenRecordingsFolder()
    {
        string dir = GetRecordingsDir();
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }

    public string StartRecording(int activeServiceId = 0)
    {
        lock (_recordLock)
        {
            if (_recordFs != null) return _recordFile;
            string dir = GetRecordingsDir();
            Directory.CreateDirectory(dir);
            string tag = activeServiceId > 0 ? $"SID{activeServiceId}_" : "MUX_";
            string name = $"WinDvb_{_currentFreqHz / 1_000_000L}MHz_{tag}{DateTime.Now:yyyyMMdd_HHmmss}.ts";
            _recordFile = Path.Combine(dir, name);
            _recordServiceId = activeServiceId;
            _recordPatCc = 0;
            _recordPmtCc = 0;
            _recordLastPatTick = 0;
            _recordBytes = 0;
            _recordStart = DateTime.Now;
            _recordFs = File.Create(_recordFile);
            return _recordFile;
        }
    }

    private void WriteRecordingBuffer(byte[] aligned, int alignedLen)
    {
        lock (_recordLock)
        {
            var fs = _recordFs;
            if (fs == null) return;
            try
            {
                if (_recordServiceId > 0)
                {
                    var prog = _ts.GetProgram(_recordServiceId);
                    if (prog != null && (prog.HasVideo || prog.AudioPid > 0))
                    {
                        int nowTick = Environment.TickCount;
                        if (_recordLastPatTick == 0 || unchecked(nowTick - _recordLastPatTick) >= 250)
                        {
                            byte[] pat = _ts.BuildSingleProgramPat(prog.ServiceId, prog.PmtPid, _recordPatCc++);
                            byte[] pmt = MpegTsEngine.BuildMinimalPmt(prog, true, _recordPmtCc++);
                            fs.Write(pat, 0, 188);
                            fs.Write(pmt, 0, 188);
                            _recordBytes += 376;
                            _recordLastPatTick = nowTick;
                        }
                        for (int off = 0; off + 188 <= alignedLen; off += 188)
                        {
                            int pid = ((aligned[off + 1] & 0x1F) << 8) | aligned[off + 2];
                            if (prog.MediaPids.Contains(pid) || (prog.VideoPid > 0 && pid == prog.VideoPid) || (prog.AudioPid > 0 && pid == prog.AudioPid) || (prog.PcrPid > 0 && pid == prog.PcrPid))
                            {
                                fs.Write(aligned, off, 188);
                                _recordBytes += 188;
                            }
                        }
                        return;
                    }
                }
                fs.Write(aligned, 0, alignedLen);
                _recordBytes += alignedLen;
            }
            catch
            {
                // Disk full / I/O error: close cleanly so UI does not stay stuck Recording=true
                _recordFs = null;
                try { fs.Dispose(); } catch { }
                _recordFile = "";
            }
        }
    }

    public void StopRecording()
    {
        lock (_recordLock)
        {
            var fs = _recordFs;
            _recordFs = null;
            if (fs != null) { try { fs.Flush(); fs.Dispose(); } catch { } }
            _recordFile = "";
        }
    }

    public WinDvbStatusSnapshot GetStatusSnapshot()
    {
        IDvbDevice? dev;
        lock (_devLock) dev = _device;
        var tel = _lastTel;
        double freqMhz = _currentFreqHz / 1_000_000.0;
        double quarterWaveCm = Math.Round((299.792 / Math.Max(1.0, freqMhz)) * 25.0, 1);

        string adviceCode;
        if (dev == null) adviceCode = "no_device";
        else if (tel.HasLock && tel.Ber < 500) adviceCode = "excellent";
        else if (tel.HasLock || tel.FsmStage == 10) adviceCode = "marginal";
        else if (tel.DagcVal >= 240) adviceCode = "no_rf";
        else adviceCode = "searching";

        var defaultProg = _ts.GetProgram(0);
        int activeSid = defaultProg?.ServiceId ?? 0;

        return new WinDvbStatusSnapshot
        {
            AppVersion = CurrentVersion,
            Open = dev != null,
            DeviceName = dev?.DeviceName ?? "",
            DriverFamily = _deviceInfo?.DriverFamily ?? "",
            DebugInfo = dev?.DebugInfo ?? "",
            IsBlogV4 = dev?.IsRtlSdrBlogV4 ?? false,
            IsExperimental = dev?.IsExperimental ?? false,
            BiasTeeOff = dev?.BiasTeeSafelyOff ?? true,
            FreqHz = _currentFreqHz,
            BandwidthHz = _currentBwHz,
            DeliverySystem = _currentSys.ToString(),
            VgaCode = _blogV4VgaCode,
            NotchEnabled = _blogV4NotchEnabled,
            PllLocked = tel.PllLocked,
            FsmStage = tel.FsmStage,
            HasSignal = tel.HasSignal,
            HasCarrier = tel.HasCarrier,
            HasViterbi = tel.HasViterbi,
            HasSync = tel.HasSync,
            HasLock = tel.HasLock,
            SnrDb = Math.Round(tel.SnrDb, 1),
            RfStrengthPct = tel.RfStrengthPct,
            Ber = tel.Ber,
            Dagc = tel.DagcVal,
            IfAgc = tel.IfAgcVal,
            Constellation = tel.Constellation,
            FftMode = tel.FftMode,
            GuardInterval = tel.GuardInterval,
            CodeRate = tel.CodeRate,
            BitrateMbps = Math.Round(_bitrateMbps, 2),
            ValidTsPackets = _ts.TotalPackets,
            SyncErrors = _ts.SyncErrors,
            ActiveSid = activeSid,
            VideoPid = defaultProg?.VideoPid ?? 0,
            AudioPid = defaultProg?.AudioPid ?? 0,
            AudioType = defaultProg?.AudioType ?? 0,
            NowPlayingTitle = _ts.GetNowPlaying(activeSid),
            Recording = _recordFs != null,
            RecordingFile = _recordFile,
            RecordingMb = Math.Round(_recordBytes / (1024.0 * 1024.0), 2),
            RecordingSec = _recordFs != null ? (int)(DateTime.Now - _recordStart).TotalSeconds : 0,
            Scanning = _scanning,
            ScanPct = _scanPct,
            ScanText = _scanText,
            ScanFound = _scanFound,
            QuarterWaveCm = quarterWaveCm,
            AdviceCode = adviceCode,
            LiveServices = _ts.GetLiveServices()
        };
    }

    private static void WriteJson(HttpListenerContext ctx, int status, object obj, bool camelCase = false)
    {
        var opts = camelCase ? new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase } : null;
        string json = JsonSerializer.Serialize(obj, opts);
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
        Analog.Dispose();
        Radio.Dispose();
        StopLanServer();
    }
}
