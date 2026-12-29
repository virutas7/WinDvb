using System.Diagnostics;
using System.Text.Json;
using WinDvb.Core.Drivers.Rtl28xx;
using WinDvb.Core.Drivers.Tm6010;
using WinDvb.Core.Radio;
using WinDvb.Core.Services;

namespace WinDvb.Core.Analog;

public enum AnalogCaptureMode
{
    Off,
    Tm6010Hardware,
    RtlExperimentalEnvelope
}

public sealed class SavedAnalogChannel
{
    public long FrequencyHz { get; set; }
    public string Label { get; set; } = "";
    public string Standard { get; set; } = "PAL_BG";
    public int SignalScore { get; set; }
    public bool ColorLock { get; set; }
    public double FrequencyMhz => FrequencyHz / 1_000_000.0;
}

public sealed class AnalogStatusSnapshot
{
    public bool Active { get; init; }
    public AnalogCaptureMode Mode { get; init; } = AnalogCaptureMode.Off;
    public long FrequencyHz { get; init; }
    public double FrequencyMhz => FrequencyHz / 1_000_000.0;
    public AnalogVideoStandard Standard { get; init; } = AnalogVideoStandard.PAL_BG;
    public AnalogInputSource Input { get; init; } = AnalogInputSource.TV_Tuner;
    public AudioMuxSource AudioMux { get; init; } = AudioMuxSource.SIF1;
    public int Width { get; init; }
    public int Height { get; init; }
    public double Fps { get; init; }
    public long FramesCount { get; init; }
    public bool HSyncLock { get; init; }
    public bool VSyncLock { get; init; }
    public bool ColorLock { get; init; }
    public int AgcAgain { get; init; }
    public int ChromaMag { get; init; }
    public int Noise { get; init; }
    public int AdcEnv { get; init; }
    public double AudioRmsDbfs { get; init; } = -90;
    public double AudioLevelPct { get; init; }
    public bool Scanning { get; init; }
    public int ScanPct { get; init; }
    public string ScanText { get; init; } = "";
    public int FoundCount { get; init; }
}

/// <summary>
/// Analog TV capture &amp; scanner engine for WinDvb v4.0.0.
/// - Hardware color PAL/SECAM/NTSC + Composite/S-Video + 48 kHz SIF1/ADC audio on Hauppauge HVR-900H (TM6010 + XC3028L)
/// - Experimental software AM baseband video envelope rasterizer (grayscale beta) for RTL2832U dongles.
/// Emits numeric RF/sync/audio telemetry only (never uploads video frames or audio).
/// </summary>
public sealed class AnalogEngine : IDisposable
{
    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinDvb", "analog_channels.json");

    private readonly object _lock = new();
    private readonly List<SavedAnalogChannel> _savedChannels;

    private HauppaugeTm6010Device? _tmDev;
    private Rtl2832Device? _rtlDev;
    private Tm6010IsochDemuxer? _demux;
    private WinMmAudioOut? _audio;
    private Thread? _workerThread;
    private CancellationTokenSource? _scanCts;

    private volatile bool _running;
    private volatile bool _scanning;
    private volatile AnalogCaptureMode _mode = AnalogCaptureMode.Off;
    private volatile bool _swapUv;
    private volatile int _scanPct;
    private volatile string _scanText = "";
    private volatile int _scanFound;

    private long _freqHz = 471_250_000L;
    private AnalogVideoStandard _std = AnalogVideoStandard.PAL_BG;
    private AnalogInputSource _input = AnalogInputSource.TV_Tuner;
    private AudioMuxSource _amux = AudioMuxSource.SIF1;
    private int _width = 720, _height = 576;
    private long _framesCount;
    private double _fps;
    private DateTime _fpsWindowStart = DateTime.UtcNow;
    private long _fpsWindowFrames;
    private byte[] _bgraBuf = new byte[720 * 576 * 4];
    private Tm6010AnalogStatus _lastTmStatus;
    private volatile bool _rtlHSyncLock;
    private volatile bool _rtlVSyncLock;
    private int _lastAdcEnv;
    private double _audioRmsDbfs = -90;
    private double _audioLevelPct;
    private DateTime _tuneStartUtc = DateTime.UtcNow;
    private bool _telemetryReported;

    public TelemetryService? Telemetry { get; set; }
    public bool IsActive => _mode != AnalogCaptureMode.Off;
    public bool SwapUv { get => _swapUv; set => _swapUv = value; }

    public event Action<byte[], int, int>? BgraFrameReady;

    public AnalogEngine()
    {
        _savedChannels = LoadChannels();
    }

    public List<SavedAnalogChannel> GetSavedChannels()
    {
        lock (_savedChannels) return _savedChannels.OrderBy(c => c.FrequencyHz).ToList();
    }

    public void ClearChannels()
    {
        lock (_savedChannels)
        {
            _savedChannels.Clear();
            SaveChannels();
        }
    }

    private void UpsertChannel(SavedAnalogChannel ch)
    {
        lock (_savedChannels)
        {
            var ex = _savedChannels.FirstOrDefault(x => Math.Abs(x.FrequencyHz - ch.FrequencyHz) <= 500_000);
            if (ex != null)
            {
                ex.SignalScore = Math.Max(ex.SignalScore, ch.SignalScore);
                ex.ColorLock |= ch.ColorLock;
                ex.Standard = ch.Standard;
            }
            else _savedChannels.Add(ch);
            SaveChannels();
        }
    }

    public void SetAudioVolume(float vol01, bool muted)
    {
        if (_audio != null)
        {
            _audio.Volume = vol01;
            _audio.Muted = muted;
        }
    }

    public void SetColorControls(byte brightness, byte contrast, byte saturation, byte hue)
    {
        _tmDev?.Controller?.SetColorControls(brightness, contrast, saturation, hue);
    }

    public void ForceColorOn()
    {
        _tmDev?.Controller?.ForceColorOn();
    }

    public void StartTm6010(HauppaugeTm6010Device dev, long freqHz, AnalogVideoStandard std, AnalogInputSource input, AudioMuxSource amux)
    {
        Stop();
        var tm = dev.Controller ?? throw new InvalidOperationException("TM6010 controller not initialized.");
        var tuner = dev.Tuner ?? throw new InvalidOperationException("XC3028L tuner not initialized.");
        var usb = dev.Usb ?? throw new InvalidOperationException("libusbK handle not open.");
        if (usb.IsocInEndpoint == null)
            throw new IOException("No Isochronous IN endpoint exposed by TM6010.");

        _tmDev = dev;
        _freqHz = freqHz;
        _std = std;
        _input = input;
        _amux = amux;
        _width = tm.VideoWidth;
        _height = tm.VideoHeight;
        _framesCount = 0;
        _fps = 0;
        _fpsWindowFrames = 0;
        _fpsWindowStart = DateTime.UtcNow;
        _tuneStartUtc = DateTime.UtcNow;
        _telemetryReported = false;

        tm.InitAnalogMode(std, input, radioMode: false, amux: amux);
        if (input == AnalogInputSource.TV_Tuner)
            tuner.TuneAnalogTv((uint)freqHz, std, 100);
        tm.ForceColorOn();
        if (input == AnalogInputSource.TV_Tuner)
            tm.RetriggerTvAudio(std);

        _audio ??= new WinMmAudioOut(48_000, 2, 32768);
        _demux = new Tm6010IsochDemuxer(_width, _height);
        _demux.FrameReady += OnTm6010FrameReady;
        _demux.AudioReady += OnTm6010AudioReady;

        _mode = AnalogCaptureMode.Tm6010Hardware;
        _running = true;

        _workerThread = new Thread(() =>
        {
            // Decouple BT.601 YUY2->BGRA32 conversion off the Highest-priority USB Isoch thread
            object frameBoxLock = new();
            byte[]? pendingYuy2 = null;
            int pendingW = _width, pendingH = _height;
            var frameWorker = new Thread(() =>
            {
                while (_running)
                {
                    byte[]? y = null;
                    int fw = 0, fh = 0;
                    lock (frameBoxLock)
                    {
                        if (pendingYuy2 == null)
                            Monitor.Wait(frameBoxLock, 100);
                        if (pendingYuy2 != null)
                        {
                            y = pendingYuy2; fw = pendingW; fh = pendingH;
                            pendingYuy2 = null;
                        }
                    }
                    if (y == null || !_running) continue;
                    _width = fw; _height = fh;
                    int needed = fw * fh * 4;
                    if (_bgraBuf.Length < needed) _bgraBuf = new byte[needed];
                    Tm6010IsochDemuxer.ConvertYuy2ToBgra32(y, _bgraBuf, fw, fh, _swapUv);
                    UpdateFps();
                    BgraFrameReady?.Invoke(_bgraBuf, fw, fh);
                }
            }) { IsBackground = true, Name = "WinDvb-TM6010-Yuy2", Priority = ThreadPriority.AboveNormal };
            frameWorker.Start();

            // Replace inline conversion with non-blocking mailbox enqueue
            if (_demux != null)
            {
                _demux.FrameReady -= OnTm6010FrameReady;
                _demux.FrameReady += (yuy2, fw, fh) =>
                {
                    if (!_running) return;
                    lock (frameBoxLock)
                    {
                        pendingYuy2 = yuy2; pendingW = fw; pendingH = fh;
                        Monitor.Pulse(frameBoxLock);
                    }
                };
            }

            var isocThread = new Thread(() =>
            {
                usb.RunIsochLoop(usb.IsocInEndpoint, () => _running,
                    (buf, off, len) => _demux?.ProcessPacket(buf, off, len),
                    null);
            }) { IsBackground = true, Name = "WinDvb-TM6010-Isoch", Priority = ThreadPriority.Highest };
            isocThread.Start();

            while (_running)
            {
                Thread.Sleep(450);
                if (!_running) break;
                try
                {
                    _lastTmStatus = tm.ReadAnalogStatus();
                    _lastAdcEnv = tuner.ReadStatus().AdcEnv;

                    if (!_telemetryReported && (DateTime.UtcNow - _tuneStartUtc).TotalSeconds >= 5.0)
                    {
                        _telemetryReported = true;
                        string? issue = !_lastTmStatus.HSyncLock ? "no_hsync_lock" : (!_lastTmStatus.ColorLock ? "no_color_lock" : null);
                        Telemetry?.RecordAnalogTune("tm6010_hw", "TM6010", _freqHz, _std.ToString(), _input.ToString(),
                            _width, _height, _fps, _lastTmStatus.HSyncLock, _lastTmStatus.VSyncLock, _lastTmStatus.ColorLock,
                            _lastTmStatus.AgcAgain, _lastTmStatus.ChromaMag, _lastTmStatus.Noise, _lastAdcEnv, _audioRmsDbfs, issue);
                    }
                }
                catch { }
            }
            lock (frameBoxLock) { Monitor.PulseAll(frameBoxLock); }
            usb.AbortPipe(usb.IsocInEndpoint.PipeId);
            isocThread.Join(800);
            frameWorker.Join(400);
        }) { IsBackground = true, Name = "WinDvb-AnalogCtrl" };
        _workerThread.Start();
    }

    private void OnTm6010FrameReady(byte[] yuy2, int w, int h)
    {
        if (!_running) return;
        _width = w; _height = h;
        int needed = w * h * 4;
        if (_bgraBuf.Length < needed) _bgraBuf = new byte[needed];
        Tm6010IsochDemuxer.ConvertYuy2ToBgra32(yuy2, _bgraBuf, w, h, _swapUv);
        UpdateFps();
        BgraFrameReady?.Invoke(_bgraBuf, w, h);
    }

    private void OnTm6010AudioReady(byte[] pcm16, int len)
    {
        if (!_running) return;
        _audio?.WritePcm16(pcm16.AsSpan(0, len));

        // Update RMS audio metering (never uploads audio!)
        int samples = len / 2;
        if (samples > 0)
        {
            double sumSq = 0;
            for (int i = 0; i + 1 < len; i += 2)
            {
                short s = (short)(pcm16[i] | (pcm16[i + 1] << 8));
                double norm = s / 32768.0;
                sumSq += norm * norm;
            }
            double rms = Math.Sqrt(sumSq / samples);
            _audioRmsDbfs = Math.Round(20.0 * Math.Log10(Math.Max(1e-5, rms)), 1);
            _audioLevelPct = Math.Round(Math.Clamp(rms * 240.0, 0, 100), 0);
        }
    }

    /// <summary>
    /// Experimental software AM video envelope rasterizer for RTL2832U dongles (2.048 MS/s IQ -> 384x288 grayscale).
    /// Useful for spotting analog PAL/NTSC sync bars and RF carrier energy even without a hardware video decoder.
    /// </summary>
    public void StartRtlExperimental(Rtl2832Device rtl, long freqHz, AnalogVideoStandard std)
    {
        Stop();
        _rtlDev = rtl;
        _freqHz = freqHz;
        _std = std;
        _input = AnalogInputSource.TV_Tuner;
        _width = 384;
        _height = 288;
        _framesCount = 0;
        _fps = 0;
        _fpsWindowFrames = 0;
        _fpsWindowStart = DateTime.UtcNow;
        _tuneStartUtc = DateTime.UtcNow;
        _telemetryReported = false;
        _audioRmsDbfs = -90;
        _audioLevelPct = 0;

        const int sr = 2_048_000;
        if (!rtl.IsInSdrMode || rtl.SdrSampleRateHz != sr)
            rtl.EnterSdrMode(sr);
        rtl.TuneSdr(freqHz, 2_000_000, false, 320);
        rtl.FlushSdrBuffer();

        _mode = AnalogCaptureMode.RtlExperimentalEnvelope;
        _running = true;

        _workerThread = new Thread(() =>
        {
            byte[] iq = new byte[64 * 1024];
            byte[] frame = new byte[_width * _height * 4];
            int row = 0, col = 0;
            int lineSamples = std is AnalogVideoStandard.NTSC_M or AnalogVideoStandard.PAL_M ? 130 : 131; // 2.048M / 15.625 kHz
            int minLine = (int)(lineSamples * 0.85);
            int maxLine = (int)(lineSamples * 1.15);
            double envMin = 0.05, envMax = 0.5;
            int accCount = 0;
            int syncRun = 0;
            int syncedLines = 0;
            bool inSyncPulse = false;

            while (_running)
            {
                int n = rtl.ReadIqBulk(iq, iq.Length, out int err);
                if (n <= 0) { Thread.Sleep(err == 121 ? 5 : 20); continue; }

                int pairs = n / 2;
                double frameSum = 0;
                for (int i = 0; i < pairs; i++)
                {
                    double fi = (iq[i * 2] - 127.5) / 128.0;
                    double fq = (iq[i * 2 + 1] - 127.5) / 128.0;
                    double mag = Math.Sqrt(fi * fi + fq * fq);
                    frameSum += mag;
                    accCount++;

                    double range = Math.Max(0.05, envMax - envMin);
                    double norm = Math.Clamp((mag - envMin) / range, 0.0, 1.0);
                    bool highCarrier = norm >= 0.80; // Negative modulation: sync tip = highest carrier power
                    bool triggerLineEnd = false;

                    if (highCarrier)
                    {
                        syncRun++;
                        if (syncRun >= 4) inSyncPulse = true;
                    }
                    else
                    {
                        // Falling edge out of HSync tip within expected horizontal line window -> lock line start!
                        if (inSyncPulse && accCount >= minLine && accCount <= maxLine)
                        {
                            triggerLineEnd = true;
                            syncedLines = Math.Min(syncedLines + 1, 200);
                        }
                        syncRun = 0;
                        inSyncPulse = false;
                    }

                    if (col < _width)
                    {
                        byte luma = (byte)((1.0 - norm) * 255.0);
                        int off = (row * _width + col) * 4;
                        frame[off] = luma;
                        frame[off + 1] = luma;
                        frame[off + 2] = luma;
                        frame[off + 3] = 255;
                        col++;
                    }

                    if (triggerLineEnd || accCount >= maxLine)
                    {
                        if (!triggerLineEnd) syncedLines = Math.Max(syncedLines - 1, 0);
                        accCount = 0;
                        col = 0;
                        row++;
                        if (row >= _height)
                        {
                            row = 0;
                            _rtlHSyncLock = syncedLines >= 40;
                            _rtlVSyncLock = syncedLines >= 120;
                            UpdateFps();
                            BgraFrameReady?.Invoke(frame, _width, _height);
                        }
                    }
                }

                double avgMag = frameSum / Math.Max(1, pairs);
                envMin = envMin * 0.9 + avgMag * 0.35 * 0.1;
                envMax = envMax * 0.9 + avgMag * 1.75 * 0.1;
                _lastAdcEnv = (int)Math.Clamp(avgMag * 1000.0, 0, 999);

                if (!_telemetryReported && (DateTime.UtcNow - _tuneStartUtc).TotalSeconds >= 4.0)
                {
                    _telemetryReported = true;
                    Telemetry?.RecordAnalogTune("rtl_envelope_beta", "RTL2832", _freqHz, _std.ToString(), "TV_Tuner",
                        _width, _height, _fps, _rtlHSyncLock, _rtlVSyncLock, false, 0, 0, 0, _lastAdcEnv, -90, "sw_envelope_only");
                }
            }
        }) { IsBackground = true, Name = "WinDvb-AnalogRTL" };
        _workerThread.Start();
    }

    public void StartAnalogScan(HauppaugeTm6010Device dev, AnalogVideoStandard std)
    {
        Stop();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;
        _scanning = true;
        _scanPct = 0;
        _scanFound = 0;
        _scanText = "Initializing analog carrier scan (VHF + UHF)...";

        // Standard CCIR PAL-B/G video carrier frequencies (MHz)
        double[] freqsMhz =
        [
            48.25, 55.25, 62.25, 175.25, 182.25, 189.25, 196.25, 203.25, 210.25, 217.25, 224.25,
            471.25, 479.25, 487.25, 495.25, 503.25, 511.25, 519.25, 527.25, 535.25, 543.25,
            551.25, 559.25, 567.25, 575.25, 583.25, 591.25, 599.25, 607.25, 615.25, 623.25,
            631.25, 639.25, 647.25, 655.25, 663.25, 671.25, 679.25, 687.25
        ];

        Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var tm = dev.Controller!;
                var tuner = dev.Tuner!;
                tm.InitAnalogMode(std, AnalogInputSource.TV_Tuner, false, AudioMuxSource.SIF1);

                for (int i = 0; i < freqsMhz.Length && !ct.IsCancellationRequested; i++)
                {
                    long fHz = (long)(freqsMhz[i] * 1_000_000.0);
                    _scanPct = (int)(((i + 1) * 100.0) / freqsMhz.Length);
                    _scanText = $"Scanning {freqsMhz[i]:F2} MHz...";

                    tuner.TuneAnalogTv((uint)fHz, std, 90);
                    var st = tm.ReadAnalogStatus();
                    var ts = tuner.ReadStatus();

                    if (st.HSyncLock || ts.Lock == 1)
                    {
                        int score = (st.HSyncLock ? 50 : 0) + (st.VSyncLock ? 30 : 0) + (st.ColorLock ? 20 : 0);
                        UpsertChannel(new SavedAnalogChannel
                        {
                            FrequencyHz = fHz,
                            Label = $"Analog {freqsMhz[i]:F2} MHz",
                            Standard = std.ToString(),
                            SignalScore = Math.Max(score, ts.Snr * 12),
                            ColorLock = st.ColorLock
                        });
                        _scanFound++;
                    }
                }

                _scanPct = 100;
                _scanText = $"Analog scan complete — {_scanFound} carrier(s) detected";
                Telemetry?.RecordAnalogScan("tm6010_hw", std.ToString(), freqsMhz.Length, _scanFound, sw.Elapsed.TotalSeconds);
            }
            catch (Exception ex)
            {
                _scanText = $"Analog scan error: {ex.Message}";
            }
            finally { _scanning = false; }
        }, ct);
    }

    public void Stop()
    {
        lock (_lock)
        {
            var cts = Interlocked.Exchange(ref _scanCts, null);
            try { cts?.Cancel(); } catch { }
            try { cts?.Dispose(); } catch { }
            _scanning = false;
            _running = false;
            if (_tmDev?.Usb?.IsocInEndpoint != null)
                try { _tmDev.Usb.AbortPipe(_tmDev.Usb.IsocInEndpoint.PipeId); } catch { }
            try { _rtlDev?.AbortTsPipe(); } catch { }
            _workerThread?.Join(1500);
            _workerThread = null;
            _audio?.Reset();
            _mode = AnalogCaptureMode.Off;
            _tmDev = null;
            _rtlDev = null;
            _demux = null;
        }
    }

    private void UpdateFps()
    {
        _framesCount++;
        _fpsWindowFrames++;
        double elapsed = (DateTime.UtcNow - _fpsWindowStart).TotalSeconds;
        if (elapsed >= 1.0)
        {
            _fps = Math.Round(_fpsWindowFrames / elapsed, 1);
            _fpsWindowFrames = 0;
            _fpsWindowStart = DateTime.UtcNow;
        }
    }

    public AnalogStatusSnapshot GetSnapshot() => new()
    {
        Active = _mode != AnalogCaptureMode.Off,
        Mode = _mode,
        FrequencyHz = _freqHz,
        Standard = _std,
        Input = _input,
        AudioMux = _amux,
        Width = _width,
        Height = _height,
        Fps = _fps,
        FramesCount = _framesCount,
        HSyncLock = _mode == AnalogCaptureMode.RtlExperimentalEnvelope ? _rtlHSyncLock : _lastTmStatus.HSyncLock,
        VSyncLock = _mode == AnalogCaptureMode.RtlExperimentalEnvelope ? _rtlVSyncLock : _lastTmStatus.VSyncLock,
        ColorLock = _mode == AnalogCaptureMode.RtlExperimentalEnvelope ? false : _lastTmStatus.ColorLock,
        AgcAgain = _lastTmStatus.AgcAgain,
        ChromaMag = _lastTmStatus.ChromaMag,
        Noise = _lastTmStatus.Noise,
        AdcEnv = _lastAdcEnv,
        AudioRmsDbfs = _audioRmsDbfs,
        AudioLevelPct = _audioLevelPct,
        Scanning = _scanning,
        ScanPct = _scanPct,
        ScanText = _scanText,
        FoundCount = _scanFound
    };

    private static List<SavedAnalogChannel> LoadChannels()
    {
        try
        {
            if (File.Exists(StorePath))
                return JsonSerializer.Deserialize<List<SavedAnalogChannel>>(File.ReadAllText(StorePath)) ?? [];
        }
        catch { }
        return [];
    }

    private void SaveChannels()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            string json = JsonSerializer.Serialize(_savedChannels, new JsonSerializerOptions { WriteIndented = true });
            string tmp = StorePath + $".{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, StorePath, overwrite: true);
        }
        catch { }
    }

    public void Dispose()
    {
        Stop();
        _audio?.Dispose();
        _audio = null;
    }
}
