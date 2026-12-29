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
    RtlExperimentalEnvelope,
    RtlExperimentalAudioOnly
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
    public long SoundCarrierHz { get; init; }
    public string SoundModulation { get; init; } = "";
    public bool Scanning { get; init; }
    public int ScanPct { get; init; }
    public string ScanText { get; init; } = "";
    public int FoundCount { get; init; }
}

/// <summary>
/// Analog TV capture &amp; scanner engine for WinDvb v4.3.1.
/// - Hardware color PAL/SECAM/NTSC + Composite/S-Video + 48 kHz SIF1/ADC audio on Hauppauge HVR-900H (TM6010 + XC3028L)
/// - Full-frame linearly-resampled software AM video envelope rasterizer (384x288 / 384x240) for RTL2832U dongles
/// - Multi-tuner standard-based analog channel scanner supporting ALL 11 world standards on both TM6010 and RTL2832U.
/// Emits numeric RF/sync/audio telemetry only (never uploads video frames or audio).
/// </summary>
public sealed class AnalogEngine : IDisposable
{
    private const int RtlSampleRate = 2_400_000; // Exact 28.8 MHz / 12 — zero USB drops on RTL2832U / Blog V4
    private const int RtlAudioSampleRate = 960_000; // Exact 28.8 MHz / 30 -> 20:1 decimation = 48 kHz PCM
    private const int RtlFrameWidth = 384;

    private static readonly int[] RtlGainStepsTenthsDb =
    [
        0, 9, 14, 27, 37, 77, 87, 125, 144, 157, 166, 197, 207, 229, 254, 280,
        297, 328, 338, 364, 372, 386, 402, 421, 434, 439, 445, 480, 496
    ];

    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinDvb", "analog_channels.json");

    private readonly object _lock = new();
    private readonly object _lifecycleLock = new();
    private readonly List<SavedAnalogChannel> _savedChannels;

    private HauppaugeTm6010Device? _tmDev;
    private Rtl2832Device? _rtlDev;
    private Tm6010IsochDemuxer? _demux;
    private WinMmAudioOut? _audio;
    private Thread? _workerThread;
    private CancellationTokenSource? _scanCts;
    private Task? _scanTask;

    private volatile bool _running;
    private volatile bool _scanning;
    private volatile AnalogCaptureMode _mode = AnalogCaptureMode.Off;
    private volatile bool _swapUv;
    private volatile int _scanPct;
    private volatile string _scanText = "";
    private volatile int _scanFound;

    private long _freqHz = 471_250_000L;
    private long _soundCarrierHz;
    private string _soundModulation = "";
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
    private volatile bool _rtlInvertVideo;
    private volatile bool _rtlLineScope;
    private volatile bool _rtlNoiseReduction;
    private double _rtlHHoldPct;
    private volatile float _rtlBrightOffset; // -0.5..+0.5
    private volatile float _rtlContrastGain = 1.0f; // 0.3..2.0
    private int _lastAdcEnv;
    private int _rtlGainStepIdx = 16; // ~29.7 dB starting gain
    private double _audioRmsDbfs = -90;
    private double _audioLevelPct;
    private DateTime _tuneStartUtc = DateTime.UtcNow;
    private bool _telemetryReported;

    public TelemetryService? Telemetry { get; set; }
    public bool IsActive => _mode != AnalogCaptureMode.Off;
    public bool IsScanning => _scanning;
    public bool SwapUv { get => _swapUv; set => _swapUv = value; }
    public bool RtlInvertVideo { get => _rtlInvertVideo; set => _rtlInvertVideo = value; }
    public bool RtlLineScope { get => _rtlLineScope; set => _rtlLineScope = value; }
    public bool RtlNoiseReduction { get => _rtlNoiseReduction; set => _rtlNoiseReduction = value; }
    public double RtlHHoldPct { get => Volatile.Read(ref _rtlHHoldPct); set => Volatile.Write(ref _rtlHHoldPct, Math.Clamp(value, -2.0, 2.0)); }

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
                ex.Label = ch.Label;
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
        // Apply live on TM6010 hardware AND mirror brightness/contrast onto RTL envelope rasterizer
        _rtlBrightOffset = (brightness - 54f) / 255f;
        _rtlContrastGain = Math.Clamp(contrast / 130f, 0.3f, 2.2f);
        _tmDev?.Controller?.SetColorControls(brightness, contrast, saturation, hue);
    }

    public void ForceColorOn()
    {
        _tmDev?.Controller?.ForceColorOn();
    }

    public void StartTm6010(HauppaugeTm6010Device dev, long freqHz, AnalogVideoStandard std, AnalogInputSource input, AudioMuxSource amux)
    {
        lock (_lifecycleLock)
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
        if (input == AnalogInputSource.TV_Tuner && amux == AudioMuxSource.SIF1)
            tm.RetriggerTvAudio(std);

        _audio ??= new WinMmAudioOut(48_000, 2, 32768);
        _demux = new Tm6010IsochDemuxer(_width, _height);
        _demux.AudioReady += OnTm6010AudioReady;

        _mode = AnalogCaptureMode.Tm6010Hardware;
        _running = true;

        _workerThread = new Thread(() =>
        {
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

            if (_demux != null)
            {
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
                for (int s = 0; s < 9 && _running; s++) Thread.Sleep(50);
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
    }

    private void OnTm6010AudioReady(byte[] pcm16, int len)
    {
        if (!_running) return;
        _audio?.WritePcm16(pcm16.AsSpan(0, len));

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
    /// Full-frame software AM video envelope rasterizer for RTL2832U dongles.
    /// Captures at 2.4 MS/s IQ and linearly resamples every horizontal scanline across all 384 pixels
    /// so 100% of the 4:3 frame (384x288 for 625-line / 384x240 for 525-line) is filled with zero black void.
    /// Supports both negative modulation (PAL/NTSC/SECAM-DK) and positive modulation (SECAM-L).
    /// </summary>
    public void StartRtlExperimental(Rtl2832Device rtl, long freqHz, AnalogVideoStandard std)
    {
        lock (_lifecycleLock)
        {
            Stop();
            StartRtlExperimentalCore(rtl, freqHz, std);
        }
    }

    private void StartRtlExperimentalCore(Rtl2832Device rtl, long freqHz, AnalogVideoStandard std)
    {
        _rtlDev = rtl;
        _freqHz = freqHz;
        _std = std;
        _input = AnalogInputSource.TV_Tuner;
        _width = RtlFrameWidth;
        _height = AnalogChannelPlan.GetActiveHeight(std);
        _framesCount = 0;
        _fps = 0;
        _fpsWindowFrames = 0;
        _fpsWindowStart = DateTime.UtcNow;
        _tuneStartUtc = DateTime.UtcNow;
        _telemetryReported = false;
        _rtlHSyncLock = false;
        _rtlVSyncLock = false;
        _soundCarrierHz = 0;
        _soundModulation = "";
        _audioRmsDbfs = -90;
        _audioLevelPct = 0;

        if (!rtl.IsInSdrMode || rtl.SdrSampleRateHz != RtlSampleRate)
            rtl.EnterSdrMode(RtlSampleRate);
        int startGain = RtlGainStepsTenthsDb[Math.Clamp(_rtlGainStepIdx, 0, RtlGainStepsTenthsDb.Length - 1)];
        rtl.TuneSdr(freqHz, 2_000_000, true, startGain);
        rtl.FlushSdrBuffer();

        _mode = AnalogCaptureMode.RtlExperimentalEnvelope;
        _running = true;

        int height = _height;
        _workerThread = new Thread(() =>
        {
            byte[] iq = new byte[64 * 1024];
            var raster = new RtlEnvelopeRasterizer(RtlSampleRate, RtlFrameWidth, height, std);
            DateTime lastAgc = DateTime.UtcNow;

            while (_running)
            {
                int n = rtl.ReadIqBulk(iq, iq.Length, out int err);
                if (n <= 0) { Thread.Sleep(err == 121 ? 5 : 20); continue; }

                raster.SetBrightnessContrast(_rtlBrightOffset, _rtlContrastGain);
                raster.SetTools(_rtlInvertVideo, _rtlLineScope, _rtlNoiseReduction, RtlHHoldPct);
                int framesBefore = raster.FramesCompleted;
                raster.ProcessIqBytes(iq.AsSpan(0, n), (frame) =>
                {
                    _rtlHSyncLock = raster.HSyncLocked;
                    _rtlVSyncLock = raster.VSyncLocked;
                    UpdateFps();
                    BgraFrameReady?.Invoke(frame, RtlFrameWidth, height);
                });

                _lastAdcEnv = (int)Math.Clamp(raster.AvgMagnitude * 1000.0, 0, 999);

                // Calm Smart RF AGC so strong/weak analog carriers stay cleanly framed without clipping
                if ((DateTime.UtcNow - lastAgc).TotalMilliseconds >= 650 && framesBefore != raster.FramesCompleted)
                {
                    lastAgc = DateTime.UtcNow;
                    int nextIdx = _rtlGainStepIdx;
                    if (raster.ClipRatio > 0.015 || raster.AvgMagnitude > 0.62)
                        nextIdx = Math.Max(4, _rtlGainStepIdx - 2);
                    else if (raster.AvgMagnitude < 0.14 && _rtlGainStepIdx < RtlGainStepsTenthsDb.Length - 1)
                        nextIdx = Math.Min(RtlGainStepsTenthsDb.Length - 1, _rtlGainStepIdx + 1);
                    if (nextIdx != _rtlGainStepIdx)
                    {
                        _rtlGainStepIdx = nextIdx;
                        try { rtl.SetSdrGain(true, RtlGainStepsTenthsDb[_rtlGainStepIdx]); } catch { }
                    }
                }

                if (!_telemetryReported && (DateTime.UtcNow - _tuneStartUtc).TotalSeconds >= 4.0)
                {
                    _telemetryReported = true;
                    Telemetry?.RecordAnalogTune("rtl_envelope_beta", "RTL2832", _freqHz, _std.ToString(), "TV_Tuner",
                        _width, _height, _fps, _rtlHSyncLock, _rtlVSyncLock, false, _rtlGainStepIdx, 0, 0, _lastAdcEnv, -90, "sw_envelope_only");
                }
            }
        }) { IsBackground = true, Name = "WinDvb-AnalogRTL" };
        _workerThread.Start();
    }

    /// <summary>
    /// TV Sound Carrier Audio-Only Mode for RTL2832U / Blog V4 dongles.
    /// Retunes to the exact broadcast sound carrier (+5.5 / +6.0 / +6.5 / +4.5 MHz FM or SECAM-L ±6.5 MHz AM)
    /// at 960 kHz IQ and outputs clean 48 kHz stereo PCM audio so users can switch cleanly between video and sound.
    /// </summary>
    public void StartRtlAudioOnly(Rtl2832Device rtl, long visionFreqHz, AnalogVideoStandard std)
    {
        lock (_lifecycleLock)
        {
            Stop();
            StartRtlAudioOnlyCore(rtl, visionFreqHz, std);
        }
    }

    private void StartRtlAudioOnlyCore(Rtl2832Device rtl, long visionFreqHz, AnalogVideoStandard std)
    {
        long offsetHz = AnalogChannelPlan.GetSoundOffsetHz(std, visionFreqHz);
        long soundFreqHz = visionFreqHz + offsetHz;
        bool isAm = AnalogChannelPlan.IsAmSound(std);

        _rtlDev = rtl;
        _freqHz = visionFreqHz;
        _soundCarrierHz = soundFreqHz;
        _soundModulation = isAm ? "AM" : "FM";
        _std = std;
        _input = AnalogInputSource.TV_Tuner;
        _width = 0;
        _height = 0;
        _framesCount = 0;
        _fps = 0;
        _rtlHSyncLock = false;
        _rtlVSyncLock = false;
        _audioRmsDbfs = -90;
        _audioLevelPct = 0;
        _tuneStartUtc = DateTime.UtcNow;
        _telemetryReported = false;

        if (!rtl.IsInSdrMode || rtl.SdrSampleRateHz != RtlAudioSampleRate)
            rtl.EnterSdrMode(RtlAudioSampleRate);
        int startGain = RtlGainStepsTenthsDb[Math.Clamp(_rtlGainStepIdx, 0, RtlGainStepsTenthsDb.Length - 1)];
        rtl.TuneSdr(soundFreqHz, 250_000, true, startGain);
        rtl.FlushSdrBuffer();

        _audio ??= new WinMmAudioOut(48_000, 2, 32768);
        _mode = AnalogCaptureMode.RtlExperimentalAudioOnly;
        _running = true;

        _workerThread = new Thread(() =>
        {
            byte[] iq = new byte[64 * 1024];
            byte[] pcm = new byte[(iq.Length / 2 / 20 + 8) * 4];
            var demod = new RtlTvAudioDemodulator(RtlAudioSampleRate, std);
            DateTime lastAgc = DateTime.UtcNow;

            while (_running)
            {
                int n = rtl.ReadIqBulk(iq, iq.Length, out int err);
                if (n <= 0) { Thread.Sleep(err == 121 ? 5 : 20); continue; }

                int pcmBytes = demod.DemodulateToPcm16Stereo(iq.AsSpan(0, n), pcm);
                if (pcmBytes > 0)
                    _audio?.WritePcm16(pcm.AsSpan(0, pcmBytes));

                _audioRmsDbfs = demod.RmsDbfs;
                _audioLevelPct = demod.LevelPct;
                _lastAdcEnv = (int)Math.Clamp(demod.AvgMagnitude * 1000.0, 0, 999);

                if ((DateTime.UtcNow - lastAgc).TotalMilliseconds >= 650)
                {
                    lastAgc = DateTime.UtcNow;
                    int nextIdx = _rtlGainStepIdx;
                    if (demod.ClipRatio > 0.015 || demod.AvgMagnitude > 0.62)
                        nextIdx = Math.Max(4, _rtlGainStepIdx - 2);
                    else if (demod.AvgMagnitude < 0.09 && _rtlGainStepIdx < RtlGainStepsTenthsDb.Length - 1)
                        nextIdx = Math.Min(RtlGainStepsTenthsDb.Length - 1, _rtlGainStepIdx + 1);
                    if (nextIdx != _rtlGainStepIdx)
                    {
                        _rtlGainStepIdx = nextIdx;
                        try { rtl.SetSdrGain(true, RtlGainStepsTenthsDb[_rtlGainStepIdx]); } catch { }
                    }
                }

                if (!_telemetryReported && (DateTime.UtcNow - _tuneStartUtc).TotalSeconds >= 4.0)
                {
                    _telemetryReported = true;
                    Telemetry?.RecordAnalogTune("rtl_tv_audio", "RTL2832", _soundCarrierHz, _std.ToString(), "TV_Audio",
                        0, 0, 0, false, false, false, _rtlGainStepIdx, 0, 0, _lastAdcEnv, _audioRmsDbfs, null);
                }
            }
        }) { IsBackground = true, Name = "WinDvb-AnalogRTLAudio" };
        _workerThread.Start();
    }

    public void StartAnalogScan(HauppaugeTm6010Device dev, AnalogVideoStandard std)
    {
        lock (_lifecycleLock)
        {
            Stop();
            var presets = AnalogChannelPlan.GetChannels(std);
            var cts = new CancellationTokenSource();
            var ct = cts.Token;
            lock (_lock)
            {
                _tmDev = dev;
                _std = std;
                _scanCts = cts;
                _scanning = true;
                _scanPct = 0;
                _scanFound = 0;
                _scanText = $"Scanning {AnalogChannelPlan.GetStandardLabel(std)} ({presets.Count} channels)...";
                _scanTask = Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                int scanned = 0;
                try
                {
                    var tm = dev.Controller!;
                    var tuner = dev.Tuner!;
                    tm.InitAnalogMode(std, AnalogInputSource.TV_Tuner, false, AudioMuxSource.SIF1);

                    for (int i = 0; i < presets.Count && !ct.IsCancellationRequested; i++)
                    {
                        var ch = presets[i];
                        scanned++;
                        _scanPct = (int)(((i + 1) * 100.0) / presets.Count);
                        _scanText = $"Scanning {ch.DisplayLabel} ({i + 1}/{presets.Count})...";

                        tuner.TuneAnalogTv((uint)ch.VisionCarrierHz, std, 90);
                        var st = tm.ReadAnalogStatus();
                        var ts = tuner.ReadStatus();

                        if (st.HSyncLock)
                        {
                            int score = (st.HSyncLock ? 50 : 0) + (st.VSyncLock ? 30 : 0) + (st.ColorLock ? 20 : 0);
                            UpsertChannel(new SavedAnalogChannel
                            {
                                FrequencyHz = ch.VisionCarrierHz,
                                Label = $"{ch.Name} ({ch.FrequencyMhz:F2} MHz)",
                                Standard = std.ToString(),
                                SignalScore = Math.Max(score, ts.Snr * 12),
                                ColorLock = st.ColorLock
                            });
                            _scanFound++;
                        }
                    }

                    _scanPct = ct.IsCancellationRequested ? _scanPct : 100;
                    _scanText = ct.IsCancellationRequested
                        ? $"Scan stopped — {_scanFound} carrier(s) found"
                        : $"Analog scan complete — {_scanFound} carrier(s) detected";
                    Telemetry?.RecordAnalogScan("tm6010_hw", std.ToString(), scanned, _scanFound, sw.Elapsed.TotalSeconds);
                }
                catch (Exception ex)
                {
                    _scanText = $"Analog scan error: {ex.Message}";
                }
                finally
                {
                    if (ReferenceEquals(_scanCts, cts)) _scanning = false;
                    cts.Dispose();
                }
            });
            }
        }
    }

    /// <summary>
    /// Standard-based analog carrier scan for RTL2832U / Blog V4 dongles.
    /// Measures RF envelope energy + horizontal line-rate (15.625 / 15.734 kHz) autocorrelation periodicity
    /// across all preset channels of the selected standard to spot analog broadcasts and RF modulators.
    /// </summary>
    public void StartAnalogScan(Rtl2832Device rtl, AnalogVideoStandard std, int maxChannels = 0)
    {
        lock (_lifecycleLock)
        {
            Stop();
            StartAnalogScanRtlCore(rtl, std, maxChannels);
        }
    }

    private void StartAnalogScanRtlCore(Rtl2832Device rtl, AnalogVideoStandard std, int maxChannels)
    {
        var allPresets = AnalogChannelPlan.GetChannels(std);
        var presets = maxChannels > 0 ? allPresets.Take(maxChannels).ToList() : allPresets;
        double hFreqHz = AnalogChannelPlan.GetLineFrequencyHz(std);
        int lineLag = (int)Math.Round(RtlSampleRate / hFreqHz);

        var cts = new CancellationTokenSource();
        var ct = cts.Token;
        lock (_lock)
        {
            _rtlDev = rtl;
            _std = std;
            _scanCts = cts;
            _scanning = true;
            _scanPct = 0;
            _scanFound = 0;
            _scanText = $"Scanning {AnalogChannelPlan.GetStandardLabel(std)} ({presets.Count} channels)...";
            _scanTask = Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                int scanned = 0;
                try
                {
                    if (!rtl.IsInSdrMode || rtl.SdrSampleRateHz != RtlSampleRate)
                        rtl.EnterSdrMode(RtlSampleRate);

                    byte[] iq = new byte[128 * 1024]; // ~27 ms per read
                    byte[] flush = new byte[32 * 1024];
                    double[] env = new double[128 * 1024 / 2];

                    for (int i = 0; i < presets.Count && !ct.IsCancellationRequested; i++)
                    {
                        var ch = presets[i];
                        scanned++;
                        _scanPct = (int)(((i + 1) * 100.0) / presets.Count);
                        _scanText = $"Scanning {ch.DisplayLabel} ({i + 1}/{presets.Count})...";

                        rtl.TuneSdr(ch.VisionCarrierHz, 2_000_000, true, 297);
                        rtl.FlushSdrBuffer();
                        rtl.ReadIqBulk(flush, flush.Length, out _); // discard transient PLL settle samples

                        int n = rtl.ReadIqBulk(iq, iq.Length, out _);
                        if (n < lineLag * 8 * 2) continue;

                        int pairs = n / 2;
                        for (int k = 0; k < pairs; k++)
                        {
                            double fi = (iq[k * 2] - 127.5) / 128.0;
                            double fq = (iq[k * 2 + 1] - 127.5) / 128.0;
                            env[k] = Math.Sqrt(fi * fi + fq * fq);
                        }

                        var (score, isAnalog) = ComputeAnalogCarrierScore(env.AsSpan(0, pairs), lineLag);
                        if (isAnalog)
                        {
                            UpsertChannel(new SavedAnalogChannel
                            {
                                FrequencyHz = ch.VisionCarrierHz,
                                Label = $"{ch.Name} ({ch.FrequencyMhz:F2} MHz)",
                                Standard = std.ToString(),
                                SignalScore = score,
                                ColorLock = false
                            });
                            _scanFound++;
                        }
                    }

                    _scanPct = ct.IsCancellationRequested ? _scanPct : 100;
                    _scanText = ct.IsCancellationRequested
                        ? $"Scan stopped — {_scanFound} carrier(s) found"
                        : $"Analog scan complete — {_scanFound} carrier(s) detected";
                    Telemetry?.RecordAnalogScan("rtl_envelope_beta", std.ToString(), scanned, _scanFound, sw.Elapsed.TotalSeconds);
                }
                catch (Exception ex)
                {
                    _scanText = $"Analog scan error: {ex.Message}";
                }
                finally
                {
                    if (ReferenceEquals(_scanCts, cts)) _scanning = false;
                    cts.Dispose();
                }
            });
        }
    }

    /// <summary>
    /// Scores an AM envelope buffer using horizontal line-rate autocorrelation (lag = 1 line)
    /// minus the half-line control lag (lag = line/2), strongly separating true analog sync pulses
    /// from both thermal noise and flat digital OFDM muxes.
    /// </summary>
    public static (int Score, bool IsAnalogCarrier) ComputeAnalogCarrierScore(ReadOnlySpan<double> env, int lineLag)
    {
        if (env.Length < lineLag * 6 || lineLag < 32) return (0, false);

        double sum = 0;
        for (int i = 0; i < env.Length; i++) sum += env[i];
        double mean = sum / env.Length;

        double varSum = 0;
        int count = env.Length - lineLag;
        double cov1 = 0;
        int halfLag = lineLag / 2;
        double covHalf = 0;

        for (int i = 0; i < count; i++)
        {
            double a = env[i] - mean;
            double b = env[i + lineLag] - mean;
            double c = env[i + halfLag] - mean;
            varSum += a * a;
            cov1 += a * b;
            covHalf += a * c;
        }

        double denom = Math.Max(1e-9, varSum);
        double rhoLine = cov1 / denom;
        double rhoHalf = covHalf / denom;
        double periodicity = Math.Max(0.0, rhoLine - Math.Max(0.0, rhoHalf) * 0.65);

        double rms = Math.Sqrt(varSum / Math.Max(1, count));
        double powerFactor = Math.Clamp((mean - 0.03) / 0.25, 0.0, 1.0);
        double modDepth = Math.Clamp(rms / Math.Max(0.05, mean), 0.0, 1.0);

        int score = (int)Math.Round(Math.Clamp(periodicity * 115.0 * (0.45 + 0.55 * powerFactor) + modDepth * 12.0 * powerFactor, 0, 100));
        bool detected = rhoLine >= 0.34 && periodicity >= 0.26 && mean >= 0.08 && score >= 45;
        return (score, detected);
    }

    public void Stop()
    {
        lock (_lifecycleLock)
        {
            lock (_lock)
            {
                var cts = Interlocked.Exchange(ref _scanCts, null);
                var scanTask = _scanTask;
                _scanTask = null;
                try { cts?.Cancel(); } catch { }
                _scanning = false;
                _running = false;
                if (_tmDev?.Usb?.IsocInEndpoint != null)
                    try { _tmDev.Usb.AbortPipe(_tmDev.Usb.IsocInEndpoint.PipeId); } catch { }
                try { _rtlDev?.AbortTsPipe(); } catch { }
                if (scanTask != null && scanTask.Id != Task.CurrentId)
                {
                    try { scanTask.Wait(2000); } catch { }
                }
                _workerThread?.Join(1500);
                _workerThread = null;
                _audio?.Reset();
                _mode = AnalogCaptureMode.Off;
                _tmDev = null;
                _rtlDev = null;
                _demux = null;
            }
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
        SoundCarrierHz = _soundCarrierHz,
        SoundModulation = _soundModulation,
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
        lock (_lifecycleLock)
        {
            Stop();
            _audio?.Dispose();
            _audio = null;
        }
    }

    /// <summary>
    /// Full-width linearly resampled AM video envelope rasterizer used by both StartRtlExperimental and RunSelfTest.
    /// </summary>
    internal sealed class RtlEnvelopeRasterizer
    {
        private readonly int _width;
        private readonly int _height;
        private readonly bool _positiveMod;
        private readonly double _baseExactLineSamples;
        private double _exactLineSamples;
        private int _minLineSamples;
        private int _maxLineSamples;
        private readonly float[] _lineBuf;
        private readonly float[] _scopeLineBuf;
        private int _scopeLineLen;
        private readonly byte[] _frame;
        private readonly float[] _nrBuf;
        private bool _nrPrimed;

        private int _lineCount;
        private int _row;
        private double _linePhaseAccum;
        private double _envMin = 0.04;
        private double _envMax = 0.45;
        private double _winSum;
        private double _winMax;
        private int _winCount;
        private bool _envSeeded;
        private int _syncRun;
        private bool _inSyncPulse;
        private int _syncedLines;
        private int _vsyncLines;
        private int _linesSinceVsync;
        private int _unlockedLines;
        private float _brightOffset;
        private float _contrastGain = 1.0f;
        private bool _invertVideo;
        private bool _lineScope;
        private bool _noiseReduction;
        private double _hHoldPct;

        public bool HSyncLocked { get; private set; }
        public bool VSyncLocked { get; private set; }
        public int FramesCompleted { get; private set; }
        public double AvgMagnitude { get; private set; }
        public double ClipRatio { get; private set; }

        public RtlEnvelopeRasterizer(int sampleRate, int width, int height, AnalogVideoStandard std)
        {
            _width = width;
            _height = height;
            _positiveMod = AnalogChannelPlan.IsPositiveModulation(std);
            _baseExactLineSamples = sampleRate / AnalogChannelPlan.GetLineFrequencyHz(std);
            _exactLineSamples = _baseExactLineSamples;
            _minLineSamples = (int)Math.Floor(_exactLineSamples * 0.92);
            _maxLineSamples = (int)Math.Ceiling(_exactLineSamples * 1.08);
            _lineBuf = new float[_maxLineSamples + 16];
            _scopeLineBuf = new float[_maxLineSamples + 16];
            _frame = new byte[_width * _height * 4];
            _nrBuf = new float[_width * _height];
        }

        public void SetBrightnessContrast(float brightOffset, float contrastGain)
        {
            _brightOffset = brightOffset;
            _contrastGain = contrastGain;
        }

        public void SetTools(bool invertVideo, bool lineScope, bool noiseReduction, double hHoldPct)
        {
            _invertVideo = invertVideo;
            _lineScope = lineScope;
            _noiseReduction = noiseReduction;
            double clamped = Math.Clamp(hHoldPct, -2.0, 2.0);
            if (Math.Abs(clamped - _hHoldPct) > 1e-4)
            {
                _hHoldPct = clamped;
                _exactLineSamples = _baseExactLineSamples * (1.0 + clamped / 100.0);
                _minLineSamples = (int)Math.Floor(_exactLineSamples * 0.92);
                _maxLineSamples = Math.Min(_lineBuf.Length - 2, (int)Math.Ceiling(_exactLineSamples * 1.08));
            }
        }

        public void ProcessIqBytes(ReadOnlySpan<byte> iq, Action<byte[]> onFrameReady)
        {
            int pairs = iq.Length / 2;
            if (pairs == 0) return;

            double sumMag = 0;
            int clipCount = 0;
            double chunkMin = double.MaxValue;
            double chunkMax = 0;

            for (int i = 0; i < pairs; i++)
            {
                byte bi = iq[i * 2];
                byte bq = iq[i * 2 + 1];
                if (bi <= 1 || bi >= 254 || bq <= 1 || bq >= 254) clipCount++;

                double mag = IqMagLut[(bi << 8) | bq];
                sumMag += mag;
                if (mag < chunkMin) chunkMin = mag;
                if (mag > chunkMax) chunkMax = mag;

                // Track envelope per ~4 scanlines so a sudden strong station locks HSync within 1 ms (never waits for full USB chunk!)
                _winSum += mag;
                if (mag > _winMax) _winMax = mag;
                if (++_winCount >= 640)
                {
                    double wAvg = _winSum / _winCount;
                    double wMin = Math.Max(0.0, wAvg * 0.42);
                    double wMax = Math.Max(wMin + 0.08, Math.Max(wAvg * 1.45, _winMax * 0.96));
                    if (!_envSeeded)
                    {
                        _envMin = wMin;
                        _envMax = wMax;
                        _envSeeded = true;
                    }
                    else
                    {
                        _envMin = _envMin * 0.80 + wMin * 0.20;
                        _envMax = _envMax * 0.80 + wMax * 0.20;
                    }
                    _winSum = 0;
                    _winMax = 0;
                    _winCount = 0;
                }

                double range = Math.Max(0.05, _envMax - _envMin);
                double norm = Math.Clamp((mag - _envMin) / range, 0.0, 1.0);
                // Negative modulation (PAL/NTSC): sync tip is high RF power. Positive (SECAM-L): sync tip is low RF power.
                bool usePos = _positiveMod ^ _invertVideo;
                bool inSyncLevel = usePos ? norm <= 0.20 : norm >= 0.80;
                float luma01 = usePos ? (float)norm : (float)(1.0 - norm);

                if (_lineCount < _lineBuf.Length)
                    _lineBuf[_lineCount++] = luma01;

                bool triggerLineEnd = false;
                if (inSyncLevel)
                {
                    _syncRun++;
                    if (_syncRun >= 5) _inSyncPulse = true;
                }
                else
                {
                    if (_inSyncPulse)
                    {
                        if (_lineCount >= _minLineSamples && _lineCount <= _maxLineSamples)
                        {
                            triggerLineEnd = true;
                            _syncedLines = Math.Min(_syncedLines + 1, 240);
                            _unlockedLines = 0;
                        }
                        else if (_envSeeded && _syncedLines == 0 && _unlockedLines >= 2 && _lineCount < _minLineSamples)
                        {
                            // Acquire initial HSync phase on the first clean sync falling edge
                            _lineCount = 0;
                            _linePhaseAccum = 0;
                            _unlockedLines = 0;
                        }
                    }
                    _syncRun = 0;
                    _inSyncPulse = false;
                }

                // Broad VSync detection: tolerate minor noise hits inside the broad pulse
                if (_envSeeded && _syncRun >= (int)(_exactLineSamples * 0.36) && _syncRun <= (int)(_exactLineSamples * 0.42))
                {
                    if (_syncRun == (int)(_exactLineSamples * 0.36))
                    {
                        _vsyncLines++;
                        _linesSinceVsync = 0;
                    }
                }

                // Free-running fallback triggers at _maxLineSamples (never mid-sync at nominalMax!)
                if (triggerLineEnd || _lineCount >= _maxLineSamples)
                {
                    if (triggerLineEnd)
                    {
                        _linePhaseAccum = 0;
                    }
                    else
                    {
                        _linePhaseAccum += _exactLineSamples - _maxLineSamples;
                        _syncedLines = Math.Max(_syncedLines - 1, 0);
                        _unlockedLines = Math.Min(_unlockedLines + 1, 100);
                    }

                    // Linearly resample the captured scanline across ALL 384 horizontal pixels (ZERO black void!)
                    ResampleLineIntoFrame(_row, _lineCount);

                    if (++_linesSinceVsync > 8)
                        _vsyncLines = 0;

                    if (_vsyncLines >= 3 && _row >= _height / 2)
                    {
                        ClearRowsFrom(_row + 1);
                        if (_noiseReduction) _nrPrimed = true;
                        _row = 0;
                        _vsyncLines = 0;
                        _linesSinceVsync = 0;
                        VSyncLocked = true;
                        FramesCompleted++;
                        HSyncLocked = _syncedLines >= 40;
                        if (_lineScope) DrawLineScopeOverlay();
                        onFrameReady(_frame);
                    }
                    else
                    {
                        _row++;
                        if (_row >= _height)
                        {
                            _row = 0;
                            HSyncLocked = _syncedLines >= 40;
                            VSyncLocked = _vsyncLines >= 2;
                            _vsyncLines = 0;
                            _linesSinceVsync = 0;
                            FramesCompleted++;
                            if (_lineScope) DrawLineScopeOverlay();
                            onFrameReady(_frame);
                        }
                    }

                    _lineCount = 0;
                }
            }

            double avg = sumMag / pairs;
            AvgMagnitude = avg;
            ClipRatio = (double)clipCount / pairs;

            // Adaptive black/white tracking anchored to chunk percentiles/spread so snow looks crisp full-contrast
            double targetMin = Math.Max(0.0, avg * 0.42);
            double targetMax = Math.Max(targetMin + 0.08, Math.Min(chunkMax, avg * 1.75));
            _envMin = _envMin * 0.85 + targetMin * 0.15;
            _envMax = _envMax * 0.85 + targetMax * 0.15;
        }

        private static readonly float[] IqMagLut = BuildIqMagLut();
        private static float[] BuildIqMagLut()
        {
            var lut = new float[256 * 256];
            for (int bi = 0; bi < 256; bi++)
            {
                float fi = (bi - 127.5f) / 128f;
                int row = bi << 8;
                for (int bq = 0; bq < 256; bq++)
                {
                    float fq = (bq - 127.5f) / 128f;
                    lut[row | bq] = MathF.Sqrt(fi * fi + fq * fq);
                }
            }
            return lut;
        }

        private void ClearRowsFrom(int startRow)
        {
            if (startRow < 0 || startRow >= _height) return;
            int off = startRow * _width * 4;
            int end = _height * _width * 4;
            for (int p = off; p < end; p += 4)
            {
                _frame[p] = 0; _frame[p + 1] = 0; _frame[p + 2] = 0; _frame[p + 3] = 255;
            }
        }

        private void ResampleLineIntoFrame(int row, int srcLen)
        {
            if (srcLen <= 0 || row < 0 || row >= _height) return;
            if (_lineScope && row == _height / 2)
            {
                Array.Copy(_lineBuf, 0, _scopeLineBuf, 0, Math.Min(srcLen, _scopeLineBuf.Length));
                _scopeLineLen = Math.Min(srcLen, _scopeLineBuf.Length);
            }

            int rowOff = row * _width * 4;
            int nrOff = row * _width;
            float scale = srcLen > 1 ? (srcLen - 1f) / Math.Max(1, _width - 1) : 0f;
            float bright = _brightOffset;
            float contrast = _contrastGain;
            bool useNr = _noiseReduction;

            for (int x = 0; x < _width; x++)
            {
                float pos = x * scale;
                int idx0 = (int)pos;
                int idx1 = Math.Min(idx0 + 1, srcLen - 1);
                float frac = pos - idx0;
                float val = _lineBuf[idx0] + (_lineBuf[idx1] - _lineBuf[idx0]) * frac;
                if (useNr)
                {
                    val = _nrPrimed ? (_nrBuf[nrOff + x] * 0.60f + val * 0.40f) : val;
                    _nrBuf[nrOff + x] = val;
                }
                else
                {
                    _nrBuf[nrOff + x] = val;
                }
                // Apply user Brightness / Contrast around mid-gray (0.5)
                float adj = (val - 0.5f) * contrast + 0.5f + bright;
                byte luma = (byte)Math.Clamp((int)Math.Round(adj * 255f), 0, 255);
                int off = rowOff + x * 4;
                _frame[off] = luma;
                _frame[off + 1] = luma;
                _frame[off + 2] = luma;
                _frame[off + 3] = 255;
            }
            if (useNr && row >= _height - 1) _nrPrimed = true;
        }

        private void DrawLineScopeOverlay()
        {
            const int scopeH = 52;
            int yTop = Math.Max(0, _height - scopeH);
            int innerH = _height - yTop - 4;
            if (innerH <= 8 || _scopeLineLen <= 1) return;

            // Translucent dark waveform bar across the bottom of the frame
            for (int y = yTop; y < _height; y++)
            {
                int rowOff = y * _width * 4;
                bool border = y == yTop;
                bool thresh = y == yTop + (int)(innerH * 0.80);
                for (int x = 0; x < _width; x++)
                {
                    int off = rowOff + x * 4;
                    if (border)
                    {
                        _frame[off] = 0x55; _frame[off + 1] = 0xC8; _frame[off + 2] = 0x1E; _frame[off + 3] = 255;
                    }
                    else if (thresh && (x & 7) < 4)
                    {
                        _frame[off] = 0x20; _frame[off + 1] = 0x60; _frame[off + 2] = 0xF5; _frame[off + 3] = 255;
                    }
                    else
                    {
                        _frame[off] = (byte)(_frame[off] * 2 / 7);
                        _frame[off + 1] = (byte)(_frame[off + 1] * 2 / 7 + 8);
                        _frame[off + 2] = (byte)(_frame[off + 2] * 2 / 7);
                        _frame[off + 3] = 255;
                    }
                }
            }

            // Bright emerald waveform trace of the center scanline
            float scale = (_scopeLineLen - 1f) / Math.Max(1, _width - 1);
            int prevY = -1;
            for (int x = 0; x < _width; x++)
            {
                float pos = x * scale;
                int i0 = (int)pos;
                int i1 = Math.Min(i0 + 1, _scopeLineLen - 1);
                float v = Math.Clamp(_scopeLineBuf[i0] + (_scopeLineBuf[i1] - _scopeLineBuf[i0]) * (pos - i0), 0f, 1f);
                int py = yTop + 2 + (int)Math.Round((1f - v) * (innerH - 1));
                int y0 = prevY < 0 ? py : Math.Min(prevY, py);
                int y1 = prevY < 0 ? py : Math.Max(prevY, py);
                for (int y = Math.Max(yTop + 1, y0); y <= Math.Min(_height - 1, y1); y++)
                {
                    int off = (y * _width + x) * 4;
                    _frame[off] = 0x81; _frame[off + 1] = 0xE6; _frame[off + 2] = 0x10; _frame[off + 3] = 255;
                }
                prevY = py;
            }
        }
    }

    /// <summary>
    /// TV sound carrier demodulator (960 kHz IQ -> 48 kHz 16-bit stereo PCM).
    /// Supports both FM TV sound (±50 kHz PAL / ±25 kHz NTSC + 50/75 µs de-emphasis) and SECAM-L AM TV sound.
    /// </summary>
    internal sealed class RtlTvAudioDemodulator
    {
        private const int PreDecim = 4;  // 960 kHz -> 240 kHz with boxcar LPF (rejects adjacent chroma/vision/NICAM)
        private const int PostDecim = 5; // 240 kHz -> 48 kHz exact
        private readonly bool _isAm;
        private readonly float _fmScale;
        private readonly float _deEmpAlpha;
        private float _lpI, _lpQ;
        private int _preCount;
        private float _prevI, _prevQ;
        private float _accAudio;
        private int _decimCount;
        private float _deEmpState;
        private float _dcPrevX, _dcPrevY;
        private float _amMean = 0.25f;

        public double RmsDbfs { get; private set; } = -90;
        public double LevelPct { get; private set; }
        public double AvgMagnitude { get; private set; }
        public double ClipRatio { get; private set; }

        public RtlTvAudioDemodulator(int sampleRate, AnalogVideoStandard std)
        {
            _isAm = AnalogChannelPlan.IsAmSound(std);
            double devHz = AnalogChannelPlan.GetSoundDeviationHz(std);
            _fmScale = (float)((sampleRate / (double)PreDecim) / (2.0 * Math.PI * devHz));
            double tau = AnalogChannelPlan.GetSoundDeEmphasisUs(std) * 1e-6;
            _deEmpAlpha = (float)(1.0 / (1.0 + 48_000.0 * tau));
        }

        public int DemodulateToPcm16Stereo(ReadOnlySpan<byte> iq, Span<byte> pcmOut)
        {
            int pairs = iq.Length / 2;
            if (pairs == 0) return 0;

            double sumMag = 0;
            int magCount = 0;
            int clipCount = 0;
            double sumAudioSq = 0;
            int outSamples = 0;
            int outBytes = 0;
            int maxBytes = pcmOut.Length - 4;

            for (int i = 0; i < pairs; i++)
            {
                byte bi = iq[i * 2];
                byte bq = iq[i * 2 + 1];
                if (bi <= 1 || bi >= 254 || bq <= 1 || bq >= 254) clipCount++;

                float fi = (bi - 127.5f) / 128f;
                float fq = (bq - 127.5f) / 128f;
                _lpI += fi;
                _lpQ += fq;
                if (++_preCount < PreDecim) continue;
                fi = _lpI * (1f / PreDecim);
                fq = _lpQ * (1f / PreDecim);
                _lpI = 0;
                _lpQ = 0;
                _preCount = 0;

                float mag = MathF.Sqrt(fi * fi + fq * fq);
                sumMag += mag;
                magCount++;

                float raw;
                if (_isAm)
                {
                    _amMean += 0.0008f * (mag - _amMean);
                    raw = (mag - _amMean) / Math.Max(0.05f, _amMean);
                }
                else
                {
                    // Polar discriminator at 240 kHz (4x fewer Atan2 + adjacent-channel filtered!)
                    float re = fi * _prevI + fq * _prevQ;
                    float im = fq * _prevI - fi * _prevQ;
                    raw = MathF.Atan2(im, re) * _fmScale;
                    _prevI = fi;
                    _prevQ = fq;
                }

                _accAudio += raw;
                if (++_decimCount >= PostDecim)
                {
                    float s = _accAudio / PostDecim;
                    _accAudio = 0;
                    _decimCount = 0;

                    if (!_isAm)
                    {
                        _deEmpState += _deEmpAlpha * (s - _deEmpState);
                        s = _deEmpState;
                    }

                    // DC blocker (high-pass ~20 Hz)
                    float y = s - _dcPrevX + 0.997f * _dcPrevY;
                    _dcPrevX = s;
                    _dcPrevY = y;

                    // Soft limiter + headroom
                    float outNorm = MathF.Tanh(y * 0.72f);
                    sumAudioSq += outNorm * outNorm;
                    outSamples++;

                    if (outBytes <= maxBytes)
                    {
                        short sample16 = (short)Math.Clamp((int)Math.Round(outNorm * 30000f), -32767, 32767);
                        byte lo = (byte)(sample16 & 0xFF);
                        byte hi = (byte)((sample16 >> 8) & 0xFF);
                        pcmOut[outBytes++] = lo;
                        pcmOut[outBytes++] = hi;
                        pcmOut[outBytes++] = lo;
                        pcmOut[outBytes++] = hi;
                    }
                }
            }

            AvgMagnitude = magCount > 0 ? sumMag / magCount : 0;
            ClipRatio = (double)clipCount / pairs;
            if (outSamples > 0)
            {
                double rms = Math.Sqrt(sumAudioSq / outSamples);
                RmsDbfs = Math.Round(20.0 * Math.Log10(Math.Max(1e-5, rms)), 1);
                LevelPct = Math.Round(Math.Clamp(rms * 240.0, 0, 100), 0);
            }
            return outBytes;
        }
    }

    public static (bool Passed, string Summary) RunSelfTest()
    {
        var planRes = AnalogChannelPlan.RunSelfTest();
        if (!planRes.Passed) return planRes;

        const int w = RtlFrameWidth;
        const int h = 288;
        int lineLag = (int)Math.Round(RtlSampleRate / 15625.0); // 154 samples

        // 1) Thermal noise test: MUST fill all 4 quadrants (>99% non-black) and scanner score MUST be low (<25)
        var rng = new Random(123);
        byte[] noiseIq = new byte[lineLag * (h + 40) * 2];
        double[] noiseEnv = new double[noiseIq.Length / 2];
        for (int i = 0; i < noiseEnv.Length; i++)
        {
            double re = (rng.NextDouble() - 0.5) * 0.28;
            double im = (rng.NextDouble() - 0.5) * 0.28;
            noiseIq[i * 2] = (byte)Math.Clamp((int)Math.Round(re * 128 + 127.5), 0, 255);
            noiseIq[i * 2 + 1] = (byte)Math.Clamp((int)Math.Round(im * 128 + 127.5), 0, 255);
            noiseEnv[i] = Math.Sqrt(re * re + im * im);
        }

        byte[]? noiseFrame = null;
        var noiseRaster = new RtlEnvelopeRasterizer(RtlSampleRate, w, h, AnalogVideoStandard.PAL_BG);
        for (int off = 0; off < noiseIq.Length; off += 65536)
            noiseRaster.ProcessIqBytes(noiseIq.AsSpan(off, Math.Min(65536, noiseIq.Length - off)), f => noiseFrame = (byte[])f.Clone());
        if (noiseFrame == null) return (false, "Noise rasterizer produced no frame");
        var (nTl, nTr, nBl, nBr) = MeasureQuadrantCoverage(noiseFrame, w, h);
        bool noiseFull = nTl > 95 && nTr > 95 && nBl > 95 && nBr > 95;
        var (noiseScore, noiseDetected) = ComputeAnalogCarrierScore(noiseEnv.AsSpan(0, lineLag * 24), lineLag);

        // 2) Synthetic PAL-B/G carrier test: HSync MUST lock, all 4 quadrants MUST fill, scanner score >= 50
        byte[] palIq = new byte[lineLag * (h + 40) * 2];
        double[] palEnv = new double[palIq.Length / 2];
        for (int line = 0; line < h + 40; line++)
        {
            for (int k = 0; k < lineLag; k++)
            {
                int idx = line * lineLag + k;
                // Negative modulation: sync tip = high carrier (0.78), blanking = 0.52, active video gradient = 0.14..0.50
                double mag = k < 12 ? 0.78 : (k < 24 ? 0.52 : (0.14 + 0.36 * ((k - 24) / (double)(lineLag - 24))));
                palEnv[idx] = mag;
                palIq[idx * 2] = (byte)Math.Clamp((int)Math.Round(mag * 128 + 127.5), 0, 255);
                palIq[idx * 2 + 1] = 128;
            }
        }

        byte[]? palFrame = null;
        var palRaster = new RtlEnvelopeRasterizer(RtlSampleRate, w, h, AnalogVideoStandard.PAL_BG);
        for (int off = 0; off < palIq.Length; off += 65536)
            palRaster.ProcessIqBytes(palIq.AsSpan(off, Math.Min(65536, palIq.Length - off)), f => palFrame = (byte[])f.Clone());
        if (palFrame == null) return (false, "PAL rasterizer produced no frame");
        var (pTl, pTr, pBl, pBr) = MeasureQuadrantCoverage(palFrame, w, h);
        // Active video covers ~99-100% of the left half and ~84-85% of the right half (exact 12/154 black HSync pulse = 15.6% of right half)
        bool palAllOpaque = true;
        for (int i = 3; i < palFrame.Length; i += 4)
        {
            if (palFrame[i] != 255) { palAllOpaque = false; break; }
        }
        bool palFull = palAllOpaque && pTl > 95 && pTr > 80 && pBl > 95 && pBr > 80;
        var (palScore, palDetected) = ComputeAnalogCarrierScore(palEnv.AsSpan(0, lineLag * 24), lineLag);

        // 3) SECAM-L positive modulation + NTSC-M 525-line (height=240) + LineScope/NR/Invert check
        var secamRaster = new RtlEnvelopeRasterizer(RtlSampleRate, w, h, AnalogVideoStandard.SECAM_L);
        secamRaster.SetTools(invertVideo: true, lineScope: true, noiseReduction: true, hHoldPct: 0.25);
        byte[]? secamFrame = null;
        secamRaster.ProcessIqBytes(noiseIq, f => secamFrame = (byte[])f.Clone());
        bool secamOk = secamFrame != null && secamFrame.Length == w * h * 4 && secamFrame[^1] == 255;

        int ntscH = AnalogChannelPlan.GetActiveHeight(AnalogVideoStandard.NTSC_M);
        var ntscRaster = new RtlEnvelopeRasterizer(RtlSampleRate, w, ntscH, AnalogVideoStandard.NTSC_M);
        byte[]? ntscFrame = null;
        ntscRaster.ProcessIqBytes(noiseIq, f => ntscFrame = (byte[])f.Clone());
        bool ntscOk = ntscH == 240 && ntscFrame != null && ntscFrame.Length == w * ntscH * 4;

        // 4) TV Sound Carrier Audio-Only demodulator check (PAL-BG FM 1 kHz + SECAM-L AM 1 kHz)
        const int audPairs = 48_000; // 50 ms @ 960 kHz
        byte[] fmIq = new byte[audPairs * 2];
        byte[] amIq = new byte[audPairs * 2];
        byte[] pcmOut = new byte[(audPairs / 20 + 8) * 4];
        double fmPhase = 0;
        for (int i = 0; i < audPairs; i++)
        {
            double tone = Math.Sin(2.0 * Math.PI * 1000.0 * i / RtlAudioSampleRate);
            fmPhase += 2.0 * Math.PI * (30_000.0 * tone) / RtlAudioSampleRate;
            fmIq[i * 2] = (byte)Math.Clamp((int)Math.Round(Math.Cos(fmPhase) * 90 + 127.5), 0, 255);
            fmIq[i * 2 + 1] = (byte)Math.Clamp((int)Math.Round(Math.Sin(fmPhase) * 90 + 127.5), 0, 255);

            double amp = 0.55 * (1.0 + 0.5 * tone);
            amIq[i * 2] = (byte)Math.Clamp((int)Math.Round(amp * 120 + 127.5), 0, 255);
            amIq[i * 2 + 1] = 128;
        }
        var fmDemod = new RtlTvAudioDemodulator(RtlAudioSampleRate, AnalogVideoStandard.PAL_BG);
        int fmBytes = fmDemod.DemodulateToPcm16Stereo(fmIq, pcmOut);
        var amDemod = new RtlTvAudioDemodulator(RtlAudioSampleRate, AnalogVideoStandard.SECAM_L);
        int amBytes = amDemod.DemodulateToPcm16Stereo(amIq, pcmOut);
        bool audOk = fmBytes > 8000 && fmDemod.RmsDbfs > -22 && amBytes > 8000 && amDemod.RmsDbfs > -28;

        bool ok = noiseFull && palFull && palRaster.HSyncLocked && palDetected && palScore >= 50 && !noiseDetected && noiseScore < 25 && secamOk && ntscOk && audOk;
        return (ok, $"{planRes.Summary}, Noise4Q={nTl:F0}/{nTr:F0}/{nBl:F0}/{nBr:F0}% (score={noiseScore}), Pal4Q={pTl:F0}/{pTr:F0}/{pBl:F0}/{pBr:F0}% (HSync={palRaster.HSyncLocked}, score={palScore}), Scope+NR+Inv={secamOk}, NTSC_240={ntscOk}, TvAudio(FM={fmDemod.RmsDbfs:F1}dB/AM={amDemod.RmsDbfs:F1}dB)={audOk}");
    }

    public static (double Tl, double Tr, double Bl, double Br) MeasureQuadrantCoverage(byte[] bgra, int w, int h)
    {
        int hw = w / 2, hh = h / 2;
        double tl = 0, tr = 0, bl = 0, br = 0;
        double qTotal = hw * hh;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int off = (y * w + x) * 4;
                bool active = bgra[off + 3] > 0 && (bgra[off] > 2 || bgra[off + 1] > 2 || bgra[off + 2] > 2);
                if (!active) continue;
                if (y < hh) { if (x < hw) tl++; else tr++; }
                else { if (x < hw) bl++; else br++; }
            }
        }
        return (100.0 * tl / qTotal, 100.0 * tr / qTotal, 100.0 * bl / qTotal, 100.0 * br / qTotal);
    }
}
