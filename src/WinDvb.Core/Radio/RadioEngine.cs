using System.Diagnostics;
using System.Threading.Channels;
using WinDvb.Core.Drivers;
using WinDvb.Core.Drivers.Rtl28xx;
using WinDvb.Core.Drivers.Tm6010;
using WinDvb.Core.Services;
using WinDvb.Core.Usb;

namespace WinDvb.Core.Radio;

/// <summary>
/// Unified native Radio engine for WinDvb v3.3.0:
/// - Wideband FM Stereo + full IEC 62106 RDS decoder + band scanner + persistent station list
/// - DAB / DAB+ Band III (5A-13F) OFDM/FIC decoder (modeled on welle.io) + ensemble scanner
/// - Smart Software AGC on top of R82xx 29-step gain table (or manual 0.0-49.6 dB control)
/// - Native 48 kHz Stereo PCM audio output via WinMM (zero external binaries).
/// </summary>
public sealed class RadioEngine : IDisposable
{
    private readonly object _lock = new();
    private readonly object _dspLock = new();
    private readonly FmDemodulator _fm = new();
    private readonly DabOfdmEngine _dab = new();
    private readonly IsdbtOfdmEngine _isdbt = new();
    private readonly RadioStoreData _store;
    private WinMmAudioOut? _audio;
    private float _volume = 0.85f;
    private bool _muted;

    private Rtl2832Device? _rtl;
    private HauppaugeTm6010Device? _tmDev;
    private Tm6010IsochDemuxer? _tmDemux;
    private Thread? _tmFmThread;
    private volatile bool _tmFmRunning;
    private double _tmAudioRmsDbfs = -90;
    private double _tmSnrDb;
    private ushort _tmAdcEnv;
    private long _tmAudioPackets;
    private Thread? _usbReaderThread;

    public long Tm6010AudioPackets => Interlocked.Read(ref _tmAudioPackets);
    public ushort Tm6010AdcEnv => _tmAdcEnv;
    private Thread? _dspWorkerThread;
    private CancellationTokenSource? _workerCts;
    private CancellationTokenSource? _scanCts;
    private Task? _scanTask;
    private int _scanTaskId = -1;
    private Channel<byte[]>? _iqChannel;
    private bool _reportedCurrentTuneTelemetry;
    private DateTime _radioTuneUtc = DateTime.UtcNow;

    public TelemetryService? Telemetry { get; set; }

    private volatile RadioBandMode _mode = RadioBandMode.Off;
    private long _freqHz = 97_900_000L;
    private string _dabChannel = "11B";
    private int _isdbtChannel = 23;
    private volatile bool _autoGain = true;
    private int _gainStepIdx = 16; // ~29.7 dB initial
    private volatile bool _scanning;
    private volatile int _scanPct;
    private volatile string _scanText = "";
    private volatile int _scanFound;
    private readonly float[] _fmSpectrum = new float[64];

    public bool IsActive => _mode != RadioBandMode.Off;
    public RadioBandMode Mode => _mode;

    public RadioEngine()
    {
        _store = RadioStore.Load();
    }

    public List<SavedFmStation> GetSavedFmStations()
    {
        lock (_store) return _store.FmStations.OrderBy(s => s.FrequencyHz).ToList();
    }

    public List<SavedDabService> GetSavedDabServices()
    {
        lock (_store) return _store.DabServices.OrderBy(s => s.Channel).ThenBy(s => s.ServiceLabel).ToList();
    }

    public List<SavedIsdbtChannel> GetSavedIsdbtChannels()
    {
        lock (_store) return _store.IsdbtChannels.OrderBy(c => c.Channel).ToList();
    }

    public void ClearIsdbtChannels()
    {
        lock (_store) { _store.IsdbtChannels.Clear(); RadioStore.Save(_store); }
    }

    private void UpsertIsdbtChannel(SavedIsdbtChannel ch)
    {
        lock (_store)
        {
            var ex = _store.IsdbtChannels.FirstOrDefault(x => x.Channel == ch.Channel);
            if (ex != null)
            {
                ex.GuardInterval = ch.GuardInterval;
                ex.Modulation = ch.Modulation;
                ex.CodeRate = ch.CodeRate;
                ex.SnrDb = Math.Max(ex.SnrDb, ch.SnrDb);
                ex.TmccLocked |= ch.TmccLocked;
            }
            else _store.IsdbtChannels.Add(ch);
            RadioStore.Save(_store);
        }
    }

    public void ToggleFmFavorite(long freqHz)
    {
        lock (_store)
        {
            var st = _store.FmStations.FirstOrDefault(s => s.FrequencyHz == freqHz);
            if (st != null) { st.Favorite = !st.Favorite; RadioStore.Save(_store); }
        }
    }

    public void SaveCurrentFmStation()
    {
        if (_mode != RadioBandMode.Fm) return;
        var rds = _fm.Rds.GetSnapshot();
        UpsertFmStation(new SavedFmStation
        {
            FrequencyHz = _freqHz,
            Name = !string.IsNullOrWhiteSpace(rds.PsName) ? rds.PsName : $"{_freqHz / 1_000_000.0:F1} MHz",
            PiHex = rds.PiHex,
            Pty = rds.Pty,
            RadioText = rds.RadioText,
            SnrDb = _fm.SnrDb,
            Stereo = _fm.StereoPilotLocked
        });
    }

    public void ClearFmStations()
    {
        lock (_store) { _store.FmStations.Clear(); RadioStore.Save(_store); }
    }

    public void ClearDabServices()
    {
        lock (_store) { _store.DabServices.Clear(); RadioStore.Save(_store); }
    }

    private void UpsertFmStation(SavedFmStation st)
    {
        lock (_store)
        {
            var existing = _store.FmStations.FirstOrDefault(x => Math.Abs(x.FrequencyHz - st.FrequencyHz) <= 50_000);
            if (existing != null)
            {
                if (!string.IsNullOrWhiteSpace(st.Name) && !st.Name.EndsWith("MHz")) existing.Name = st.Name;
                if (!string.IsNullOrWhiteSpace(st.PiHex)) existing.PiHex = st.PiHex;
                if (!string.IsNullOrWhiteSpace(st.Pty)) existing.Pty = st.Pty;
                if (!string.IsNullOrWhiteSpace(st.RadioText)) existing.RadioText = st.RadioText;
                existing.SnrDb = Math.Max(existing.SnrDb, st.SnrDb);
                existing.Stereo |= st.Stereo;
            }
            else
            {
                _store.FmStations.Add(st);
            }
            RadioStore.Save(_store);
        }
    }

    private void UpsertDabServices(List<SavedDabService> list)
    {
        if (list.Count == 0) return;
        lock (_store)
        {
            foreach (var svc in list)
            {
                var ex = _store.DabServices.FirstOrDefault(x => x.Channel == svc.Channel && x.ServiceId == svc.ServiceId);
                if (ex != null)
                {
                    ex.EnsembleLabel = svc.EnsembleLabel;
                    ex.ServiceLabel = svc.ServiceLabel;
                    ex.BitrateKbps = svc.BitrateKbps;
                    ex.IsDabPlus = svc.IsDabPlus;
                    ex.ProtectionLabel = svc.ProtectionLabel;
                }
                else
                {
                    _store.DabServices.Add(svc);
                }
            }
            RadioStore.Save(_store);
        }
    }

    public void SetAudioVolume(float vol01, bool muted)
    {
        _volume = Math.Clamp(vol01, 0f, 1f);
        _muted = muted;
        if (_audio != null)
        {
            _audio.Volume = _volume;
            _audio.Muted = _muted;
        }
    }

    private void EnsureAudioOut(int sampleRate)
    {
        _audio ??= new WinMmAudioOut(sampleRate, 2, 32768);
        _audio.Volume = _volume;
        _audio.Muted = _muted;
    }

    public void SetFmOptions(bool forceMono, int deEmphasisUs)
    {
        _fm.ForceMono = forceMono;
        _fm.DeEmphasisUs = deEmphasisUs;
    }

    public void SetGain(bool autoGain, double gainDb)
    {
        bool wasAuto = _autoGain;
        _autoGain = autoGain;
        // Preserve the AGC-adapted gain step across automatic retunes (do not reset to slider default!)
        if (autoGain && wasAuto)
            return;

        int targetTenths = (int)Math.Round(gainDb * 10.0);
        int bestIdx = 0;
        int bestDiff = int.MaxValue;
        for (int i = 0; i < R82xxTuner.GainStepsTenthsDb.Length; i++)
        {
            int d = Math.Abs(R82xxTuner.GainStepsTenthsDb[i] - targetTenths);
            if (d < bestDiff) { bestDiff = d; bestIdx = i; }
        }
        _gainStepIdx = bestIdx;
        lock (_lock)
        {
            if (_rtl != null && _rtl.IsInSdrMode)
            {
                try { _rtl.SetSdrGain(true, R82xxTuner.GainStepsTenthsDb[_gainStepIdx]); }
                catch { /* ignore transient USB hiccup / unplug during live UI gain change */ }
            }
        }
    }

    public void StartFm(Rtl2832Device rtl, long freqHz)
    {
        StopScan();
        StopWorkerOnly();

        lock (_lock)
        {
            _rtl = rtl;
            _freqHz = Math.Clamp(freqHz, 64_000_000L, 108_000_000L);
            _fm.Reset();
            if (!_rtl.IsInSdrMode || _rtl.SdrSampleRateHz != FmDemodulator.IqSampleRate)
                _rtl.EnterSdrMode(FmDemodulator.IqSampleRate);
            _rtl.TuneSdr(_freqHz, 350_000, true, R82xxTuner.GainStepsTenthsDb[_gainStepIdx]);
            _rtl.FlushSdrBuffer();
            EnsureAudioOut(FmDemodulator.AudioSampleRate);
            _mode = RadioBandMode.Fm;
            _reportedCurrentTuneTelemetry = false;
            _radioTuneUtc = DateTime.UtcNow;
        }

        StartWorkerLoop();
    }

    public void StartTm6010Fm(HauppaugeTm6010Device dev, long freqHz)
    {
        StopScan();
        StopWorkerOnly();

        var tm = dev.Controller ?? throw new InvalidOperationException("TM6010 controller not initialized.");
        var tuner = dev.Tuner ?? throw new InvalidOperationException("XC3028L tuner not initialized.");
        var usb = dev.Usb ?? throw new InvalidOperationException("libusbK handle not open.");
        if (usb.IsocInEndpoint == null)
            throw new IOException("No Isochronous IN endpoint exposed by TM6010.");

        lock (_lock)
        {
            _tmDev = dev;
            _freqHz = Math.Clamp(freqHz, 65_000_000L, 108_000_000L);
            _tmAudioRmsDbfs = -90;
            _tmSnrDb = 0;
            _tmAdcEnv = 0;
            Interlocked.Exchange(ref _tmAudioPackets, 0);

            // Exact verified HVR-900H FM sequence (matches hauppauge-sdr-tv-radio WebServer.cs):
            // 1) InitAnalogMode with radioMode=false so TM6010 clocks prime cleanly
            // 2) TuneFmRadio with useInput1=true (HVR-900H FM antenna path!)
            // 3) ConfigureFmSifAudio disables video snow DMA (0x41) so 100% Isoch serves 48 kHz steady stereo audio!
            tm.InitAnalogMode(AnalogVideoStandard.PAL_BG, AnalogInputSource.TV_Tuner, radioMode: false, amux: AudioMuxSource.SIF1);
            tuner.TuneFmRadio((uint)_freqHz, useInput1: true, settleMs: 90);
            tm.ConfigureFmSifAudio(stereo: true, gainVol: 8);
            var st0 = tuner.ReadStatus();
            _tmAdcEnv = st0.AdcEnv;
            _tmSnrDb = Math.Round(st0.Snr * 4.0, 1);

            EnsureAudioOut(48_000);
            _tmDemux = new Tm6010IsochDemuxer(tm.VideoWidth, tm.VideoHeight);
            _tmDemux.AudioReady += OnTm6010FmAudioReady;

            _mode = RadioBandMode.Fm;
            _tmFmRunning = true;
            _reportedCurrentTuneTelemetry = false;
            _radioTuneUtc = DateTime.UtcNow;
        }

        _tmFmThread = new Thread(() =>
        {
            var statusSw = Stopwatch.StartNew();
            var isocThread = new Thread(() =>
            {
                usb.RunIsochLoop(usb.IsocInEndpoint, () => _tmFmRunning,
                    (buf, off, len) => _tmDemux?.ProcessPacket(buf, off, len), null);
            }) { IsBackground = true, Name = "WinDvb-TM6010-FM-Isoch", Priority = ThreadPriority.Highest };
            isocThread.Start();

            while (_tmFmRunning)
            {
                Thread.Sleep(250);
                if (!_tmFmRunning) break;
                if (statusSw.ElapsedMilliseconds >= 1000)
                {
                    statusSw.Restart();
                    try
                    {
                        var ts = tuner.ReadStatus();
                        _tmAdcEnv = ts.AdcEnv;
                        _tmSnrDb = Math.Round(ts.Snr * 4.0, 1);
                        if (!_reportedCurrentTuneTelemetry && (DateTime.UtcNow - _radioTuneUtc).TotalSeconds >= 5.0)
                        {
                            _reportedCurrentTuneTelemetry = true;
                            Telemetry?.RecordFmRds(_freqHz, _tmSnrDb, -20.0, 0.0, 0.0, false, false,
                                "", "TM6010 HW FM", "", "", 0, 0, null, "TM6010", _tmAudioRmsDbfs);
                        }
                    }
                    catch { }
                }
            }

            usb.AbortPipe(usb.IsocInEndpoint.PipeId);
            isocThread.Join(800);
        }) { IsBackground = true, Name = "WinDvb-TM6010-FM" };
        _tmFmThread.Start();
    }

    public void StartTm6010FmScan(HauppaugeTm6010Device dev, double startMhz = 87.5, double endMhz = 108.0)
    {
        StopScan();
        StopWorkerOnly();
        _scanning = true;
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        _scanTask = Task.Run(() =>
        {
            _scanTaskId = Task.CurrentId ?? -1;
            _scanPct = 0;
            _scanFound = 0;
            _scanText = "Initializing HVR-900H FM hardware scan...";
            var swAll = Stopwatch.StartNew();
            var rawHits = new List<(double Mhz, ushort Env, bool Lock, ushort Snr)>();
            var allEnvs = new List<ushort>();
            try
            {
                var tm = dev.Controller ?? throw new InvalidOperationException("TM6010 controller not initialized.");
                var tuner = dev.Tuner ?? throw new InvalidOperationException("XC3028L tuner not initialized.");
                tm.InitAnalogMode(AnalogVideoStandard.PAL_BG, AnalogInputSource.TV_Tuner, radioMode: false, amux: AudioMuxSource.SIF1);
                tuner.TuneFmRadio((uint)Math.Round(startMhz * 1_000_000.0), useInput1: true, settleMs: 90);

                int steps = Math.Max(1, (int)Math.Round((endMhz - startMhz) * 10.0));
                for (int k = 0; k <= steps && !ct.IsCancellationRequested; k++)
                {
                    double mhz = Math.Round(startMhz + k * 0.1, 1);
                    _scanPct = (int)((k * 100.0) / steps);
                    _scanText = $"Scanning HVR-900H FM {mhz:F1} MHz...";
                    tuner.FastRetune((uint)Math.Round(mhz * 1_000_000.0), 30);
                    var st = tuner.ReadStatus();
                    allEnvs.Add(st.AdcEnv);
                    rawHits.Add((mhz, st.AdcEnv, st.Lock == 1, st.Snr));
                }

                allEnvs.Sort();
                ushort median = allEnvs.Count > 0 ? allEnvs[allEnvs.Count / 2] : (ushort)30000;
                int thresh = Math.Max(median + 3500, 32000);

                var peaks = new List<(double Mhz, ushort Env, ushort Snr)>();
                foreach (var cur in rawHits)
                {
                    if (cur.Env < thresh) continue;
                    if (peaks.Count > 0 && Math.Abs(cur.Mhz - peaks[^1].Mhz) <= 0.25)
                    {
                        if (cur.Env > peaks[^1].Env) peaks[^1] = (cur.Mhz, cur.Env, cur.Snr);
                    }
                    else peaks.Add((cur.Mhz, cur.Env, cur.Snr));
                }

                peaks.Sort((a, b) => b.Env.CompareTo(a.Env));
                foreach (var pk in peaks)
                {
                    UpsertFmStation(new SavedFmStation
                    {
                        FrequencyHz = (long)Math.Round(pk.Mhz * 1_000_000.0),
                        Name = $"FM {pk.Mhz:F1} MHz",
                        SnrDb = Math.Round(Math.Max(pk.Snr * 4.0, (pk.Env - median) / 1000.0), 1),
                        Stereo = true
                    });
                }
                _scanFound = peaks.Count;
                _scanPct = 100;
                _scanText = $"FM scan complete — {peaks.Count} station(s) saved (floor={median})";
                Telemetry?.RecordFmScan(startMhz, endMhz, peaks.Count, swAll.Elapsed.TotalSeconds,
                    peaks.Select(p => new { freqMhz = p.Mhz, env = p.Env, snr = p.Snr }).ToList());

                if (!ct.IsCancellationRequested && peaks.Count > 0)
                    StartTm6010Fm(dev, (long)Math.Round(peaks[0].Mhz * 1_000_000.0));
            }
            catch (Exception ex)
            {
                _scanText = $"FM scan error: {ex.Message}";
            }
            finally { _scanning = false; }
        }, ct);
    }

    private void OnTm6010FmAudioReady(byte[] pcm16, int len)
    {
        if (!_tmFmRunning) return;
        Interlocked.Increment(ref _tmAudioPackets);
        _audio?.WritePcm16(pcm16.AsSpan(0, len));

        // Update RMS & visualizer smoothly (every 4th packet to stay ultra-lightweight)
        if ((_tmAudioPackets & 3) != 0) return;
        int samples = len / 2;
        if (samples <= 0) return;
        double sumSq = 0;
        for (int i = 0; i + 1 < len; i += 2)
        {
            short s = (short)(pcm16[i] | (pcm16[i + 1] << 8));
            double norm = s / 32768.0;
            sumSq += norm * norm;
        }
        double rms = Math.Sqrt(sumSq / samples);
        _tmAudioRmsDbfs = Math.Round(20.0 * Math.Log10(Math.Max(1e-5, rms)), 1);

        for (int b = 0; b < 64; b++)
        {
            int idx = (b * 2) % Math.Max(2, len - 2);
            short sample = (short)(pcm16[idx] | (pcm16[idx + 1] << 8));
            float mag = Math.Clamp(MathF.Abs(sample) / 327.68f, 4f, 100f);
            _fmSpectrum[b] = _fmSpectrum[b] * 0.7f + mag * 0.3f;
        }
    }

    public void TuneFm(long freqHz)
    {
        lock (_lock)
        {
            if (_mode != RadioBandMode.Fm) return;
            _freqHz = Math.Clamp(freqHz, 64_000_000L, 108_000_000L);
            if (_tmDev != null && _tmFmRunning)
            {
                if (_tmDev.Tuner != null)
                {
                    if (_tmDev.Tuner.IsActive) _tmDev.Tuner.FastRetune((uint)_freqHz, 25);
                    else _tmDev.Tuner.TuneFmRadio((uint)_freqHz, useInput1: true, settleMs: 80);
                    _tmAdcEnv = _tmDev.Tuner.ReadStatus().AdcEnv;
                }
                _reportedCurrentTuneTelemetry = false;
                _radioTuneUtc = DateTime.UtcNow;
                return;
            }
            if (_rtl == null) return;
            lock (_dspLock) { _fm.Reset(); }
            DrainIqChannel();
            _audio?.Reset();
            _rtl.TuneSdr(_freqHz, 350_000, true, R82xxTuner.GainStepsTenthsDb[_gainStepIdx]);
            _rtl.FlushSdrBuffer();
            _reportedCurrentTuneTelemetry = false;
            _radioTuneUtc = DateTime.UtcNow;
        }
    }

    private void DrainIqChannel()
    {
        var ch = _iqChannel;
        if (ch == null) return;
        while (ch.Reader.TryRead(out _)) { }
    }

    public void StartDab(Rtl2832Device rtl, string channelName)
    {
        StopScan();
        StopWorkerOnly();

        lock (_lock)
        {
            _rtl = rtl;
            _dabChannel = channelName;
            _freqHz = DabConstants.GetFrequencyHz(channelName);
            _dab.Reset(_dabChannel, _freqHz);
            if (!_rtl.IsInSdrMode || _rtl.SdrSampleRateHz != DabConstants.SampleRate)
                _rtl.EnterSdrMode(DabConstants.SampleRate);
            _rtl.TuneSdr(_freqHz, 1_700_000, true, R82xxTuner.GainStepsTenthsDb[_gainStepIdx]);
            _rtl.FlushSdrBuffer();
            _mode = RadioBandMode.Dab;
            _reportedCurrentTuneTelemetry = false;
            _radioTuneUtc = DateTime.UtcNow;
        }

        StartWorkerLoop();
    }

    public void TuneDab(string channelName)
    {
        lock (_lock)
        {
            if (_rtl == null || _mode != RadioBandMode.Dab) return;
            _dabChannel = channelName;
            _freqHz = DabConstants.GetFrequencyHz(channelName);
            lock (_dspLock) { _dab.Reset(_dabChannel, _freqHz); }
            DrainIqChannel();
            _rtl.TuneSdr(_freqHz, 1_700_000, true, R82xxTuner.GainStepsTenthsDb[_gainStepIdx]);
            _rtl.FlushSdrBuffer();
            _reportedCurrentTuneTelemetry = false;
            _radioTuneUtc = DateTime.UtcNow;
        }
    }

    public void StartIsdbt(Rtl2832Device rtl, int channel)
    {
        StopScan();
        StopWorkerOnly();

        lock (_lock)
        {
            _rtl = rtl;
            _isdbtChannel = Math.Clamp(channel, 14, 69);
            _freqHz = IsdbtConstants.GetFrequencyHz(_isdbtChannel);
            _isdbt.Reset(_isdbtChannel);
            if (!_rtl.IsInSdrMode || _rtl.SdrSampleRateHz != IsdbtConstants.SampleRate)
                _rtl.EnterSdrMode(IsdbtConstants.SampleRate);
            _rtl.TuneSdr(_freqHz, 600_000, true, R82xxTuner.GainStepsTenthsDb[_gainStepIdx]);
            _rtl.FlushSdrBuffer();
            _mode = RadioBandMode.Isdbt;
            _reportedCurrentTuneTelemetry = false;
            _radioTuneUtc = DateTime.UtcNow;
        }

        StartWorkerLoop();
    }

    public void StartIsdbtBandScan(Rtl2832Device rtl, int startCh = 14, int endCh = 69)
    {
        StopScan();
        StopWorkerOnly();
        _scanning = true;
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        _scanTask = Task.Run(() =>
        {
            _scanTaskId = Task.CurrentId ?? -1;
            _scanPct = 0;
            _scanFound = 0;
            _scanText = "Initializing ISDB-T 1-Seg UHF scan (Ch 14-69)...";
            var swAll = Stopwatch.StartNew();

            try
            {
                lock (_lock)
                {
                    _rtl = rtl;
                    if (!_rtl.IsInSdrMode || _rtl.SdrSampleRateHz != IsdbtConstants.SampleRate)
                        _rtl.EnterSdrMode(IsdbtConstants.SampleRate);
                    _mode = RadioBandMode.Isdbt;
                }

                byte[] iqBuf = new byte[32 * 1024];
                int sCh = Math.Clamp(startCh, 14, 69);
                int eCh = Math.Clamp(endCh, sCh, 69);
                int total = eCh - sCh + 1;
                int scanned = 0;

                for (int ch = sCh; ch <= eCh && !ct.IsCancellationRequested; ch++)
                {
                    long fHz = IsdbtConstants.GetFrequencyHz(ch);
                    scanned++;
                    _scanPct = (int)(((ch - sCh + 1) * 100.0) / total);
                    _scanText = $"Scanning ISDB-T Ch {ch} ({fHz / 1_000_000.0:F3} MHz)...";

                    lock (_lock)
                    {
                        _isdbtChannel = ch;
                        _freqHz = fHz;
                        _rtl!.TuneSdr(fHz, 600_000, true, R82xxTuner.GainStepsTenthsDb[20]);
                        _rtl.FlushSdrBuffer();
                    }
                    _isdbt.Reset(ch);

                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 280 && !ct.IsCancellationRequested)
                    {
                        int n = _rtl.ReadIqBulk(iqBuf, iqBuf.Length, out _);
                        if (n > 0) _isdbt.ProcessIqBytes(iqBuf.AsSpan(0, n));
                    }

                    if (_isdbt.OfdmSynced)
                    {
                        while (sw.ElapsedMilliseconds < 1200 && !ct.IsCancellationRequested && !_isdbt.TmccLocked)
                        {
                            int n = _rtl.ReadIqBulk(iqBuf, iqBuf.Length, out _);
                            if (n > 0) _isdbt.ProcessIqBytes(iqBuf.AsSpan(0, n));
                        }
                        UpsertIsdbtChannel(new SavedIsdbtChannel
                        {
                            Channel = ch,
                            FrequencyHz = fHz,
                            GuardInterval = _isdbt.GuardInterval,
                            Modulation = _isdbt.Modulation,
                            CodeRate = _isdbt.CodeRate,
                            SnrDb = _isdbt.SnrDb,
                            TmccLocked = _isdbt.TmccLocked
                        });
                        _scanFound++;
                    }
                }

                if (ct.IsCancellationRequested)
                {
                    _scanText = $"ISDB-T 1-Seg scan cancelled ({scanned}/{total} scanned, {_scanFound} found)";
                }
                else
                {
                    _scanPct = 100;
                    _scanText = _scanFound > 0
                        ? $"ISDB-T 1-Seg scan complete — {_scanFound} channel(s) found"
                        : "ISDB-T 1-Seg scan complete — 0 channels in range (Ch 14-69)";
                    Telemetry?.RecordIsdbtScan(scanned, _scanFound, swAll.Elapsed.TotalSeconds,
                        GetSavedIsdbtChannels().Select(c => new { ch = c.Channel, gi = c.GuardInterval, mod = c.Modulation, cr = c.CodeRate, snrDb = c.SnrDb }).ToList());
                }
            }
            catch (Exception ex)
            {
                _scanText = $"ISDB-T scan error: {ex.Message}";
            }
            finally { _scanning = false; }
        }, ct);
    }

    public void Stop()
    {
        StopScan();
        StopWorkerOnly();
        _mode = RadioBandMode.Off;
        _audio?.Reset();
        _rtl = null;
    }

    private void StopWorkerOnly()
    {
        _tmFmRunning = false;
        if (_tmDev?.Usb?.IsocInEndpoint != null)
            try { _tmDev.Usb.AbortPipe(_tmDev.Usb.IsocInEndpoint.PipeId); } catch { }
        _tmFmThread?.Join(900);
        _tmFmThread = null;
        if (_tmDemux != null)
        {
            _tmDemux.AudioReady -= OnTm6010FmAudioReady;
            _tmDemux = null;
        }
        _tmDev = null;

        _workerCts?.Cancel();
        _iqChannel?.Writer.TryComplete();
        lock (_lock) { try { _rtl?.AbortTsPipe(); } catch { } }
        _usbReaderThread?.Join(900);
        _dspWorkerThread?.Join(900);
        _usbReaderThread = null;
        _dspWorkerThread = null;
        _iqChannel = null;
        _workerCts?.Dispose();
        _workerCts = null;
    }

    private void StartWorkerLoop()
    {
        _workerCts = new CancellationTokenSource();
        var ct = _workerCts.Token;

        // Decoupled 2-thread producer/consumer IQ pipeline:
        // Thread 1 (Highest priority) drains USB bulk pipe 0x81 continuously (64 KB chunks) with ZERO DSP/audio stalls.
        // Thread 2 runs WBFM/RDS/DAB DSP + smooth WinMM audio + calm 1.5 s AGC hysteresis.
        var iqCh = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(24)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = true
        });
        _iqChannel = iqCh;

        _usbReaderThread = new Thread(() =>
        {
            byte[] readBuf = new byte[64 * 1024]; // 32,768 IQ pairs (~34.1 ms @ 960 kHz, ~16 ms @ 2.048 MHz)
            while (!ct.IsCancellationRequested)
            {
                if (_scanning) { Thread.Sleep(40); continue; }
                Rtl2832Device? rtl;
                lock (_lock) rtl = _rtl;
                if (rtl == null || _mode == RadioBandMode.Off) break;

                int n = rtl.ReadIqBulk(readBuf, readBuf.Length, out int err);
                if (n > 0)
                {
                    byte[] copy = new byte[n];
                    Buffer.BlockCopy(readBuf, 0, copy, 0, n);
                    iqCh.Writer.TryWrite(copy);
                }
                else
                {
                    Thread.Sleep(err == 121 ? 5 : 20);
                }
            }
            iqCh.Writer.TryComplete();
        })
        { IsBackground = true, Name = "WinDvb-RadioUSB", Priority = ThreadPriority.Highest };

        _dspWorkerThread = new Thread(() =>
        {
            float[] audioOut = new float[8192];
            var agcTimer = Stopwatch.StartNew();
            var saveTimer = Stopwatch.StartNew();

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    if (!iqCh.Reader.WaitToReadAsync(ct).AsTask().GetAwaiter().GetResult())
                        break;

                    while (iqCh.Reader.TryRead(out byte[]? chunk))
                    {
                        if (ct.IsCancellationRequested || _scanning) continue;
                        Rtl2832Device? rtl;
                        RadioBandMode m;
                        lock (_lock) { rtl = _rtl; m = _mode; }
                        if (rtl == null || m == RadioBandMode.Off) break;

                        if (m == RadioBandMode.Fm)
                        {
                            int outSamples;
                            lock (_dspLock)
                            {
                                outSamples = _fm.ProcessIqBytes(chunk, audioOut);
                            }
                            if (outSamples > 0)
                                _audio?.WriteStereoFloats(audioOut.AsSpan(0, outSamples));

                            UpdateFmSpectrumPreview(chunk.AsSpan(0, Math.Min(chunk.Length, 512)));

                            if (saveTimer.ElapsedMilliseconds >= 3000)
                            {
                                saveTimer.Restart();
                                var rds = _fm.Rds.GetSnapshot();
                                if (rds.Synced && !string.IsNullOrWhiteSpace(rds.PsName))
                                {
                                    lock (_store)
                                    {
                                        var ex = _store.FmStations.FirstOrDefault(s => Math.Abs(s.FrequencyHz - _freqHz) <= 50_000);
                                        if (ex != null)
                                        {
                                            ex.Name = rds.PsName;
                                            ex.PiHex = rds.PiHex;
                                            ex.Pty = rds.Pty;
                                            if (!string.IsNullOrWhiteSpace(rds.RadioText)) ex.RadioText = rds.RadioText;
                                            ex.Stereo = _fm.StereoPilotLocked;
                                            RadioStore.Save(_store);
                                        }
                                    }
                                }
                            }

                            // Dual-speed AGC: fast 350 ms attack on clipping/overload, calm 1500 ms hysteresis otherwise
                            if (_autoGain)
                            {
                                bool overloaded = _fm.ClipPct > 0.25 || _fm.SignalDbfs > -6.0;
                                if (agcTimer.ElapsedMilliseconds >= (overloaded ? 350 : 1500))
                                {
                                    agcTimer.Restart();
                                    RunSmartAgc(rtl, _fm.SignalDbfs, _fm.ClipPct);
                                }
                            }

                            // Report FM/RDS telemetry once per tune (after 5 s dwell or once RDS locks with PS)
                            if (!_reportedCurrentTuneTelemetry && (DateTime.UtcNow - _radioTuneUtc).TotalSeconds >= 5.0)
                            {
                                _reportedCurrentTuneTelemetry = true;
                                var rds = _fm.Rds.GetSnapshot();
                                string? issue = _fm.ClipPct > 1.0 ? "adc_clipping" : (_fm.SnrDb < 6.0 ? "weak_rf_signal" : (!rds.Synced ? "no_rds_lock" : null));
                                Telemetry?.RecordFmRds(_freqHz, _fm.SnrDb, _fm.SignalDbfs, _fm.ClipPct,
                                    R82xxTuner.GainStepsTenthsDb[_gainStepIdx] / 10.0,
                                    _fm.StereoPilotLocked, rds.Synced, rds.PiHex, rds.PsName, rds.Pty,
                                    rds.RadioText, rds.QualityPct, rds.GoodGroups, issue,
                                    "RTL2832", _fm.AudioRmsDbfs);
                            }
                        }
                        else if (m == RadioBandMode.Dab)
                        {
                            lock (_dspLock) { _dab.ProcessIqBytes(chunk); }
                            if (_autoGain && agcTimer.ElapsedMilliseconds >= 1500)
                            {
                                agcTimer.Restart();
                                RunSmartAgc(rtl, _dab.SignalDbfs, _dab.ClipPct);
                            }
                            if (saveTimer.ElapsedMilliseconds >= 3000)
                            {
                                saveTimer.Restart();
                                var svcs = _dab.Fic.GetServicesSnapshot();
                                if (svcs.Count > 0) UpsertDabServices(svcs);
                            }
                            if (!_reportedCurrentTuneTelemetry && (DateTime.UtcNow - _radioTuneUtc).TotalSeconds >= 4.0)
                            {
                                _reportedCurrentTuneTelemetry = true;
                                var svcs = _dab.Fic.GetServicesSnapshot();
                                string? issue = !_dab.TimeSynced ? "no_dab_ofdm_signal" : (_dab.Fic.CrcPassCount == 0 ? "fic_crc_fail" : null);
                                Telemetry?.RecordDabTune(_dabChannel, _freqHz, _dab.SnrDb, _dab.SignalDbfs, _dab.FineFreqOffsetHz,
                                    _dab.TimeSynced, _dab.Fic.CrcPassCount > 0, _dab.Fic.EnsembleLabel,
                                    _dab.Fic.EnsembleId != 0 ? _dab.Fic.EnsembleId.ToString("X4") : "",
                                    _dab.Fic.CrcPassCount, _dab.Fic.CrcFailCount, svcs.Count, issue);
                            }
                        }
                        else if (m == RadioBandMode.Isdbt)
                        {
                            _isdbt.ProcessIqBytes(chunk);
                            if (_autoGain && agcTimer.ElapsedMilliseconds >= 1500)
                            {
                                agcTimer.Restart();
                                RunSmartAgc(rtl, _isdbt.SignalDbfs, _isdbt.ClipPct);
                            }
                            if (!_reportedCurrentTuneTelemetry && (DateTime.UtcNow - _radioTuneUtc).TotalSeconds >= 4.0)
                            {
                                _reportedCurrentTuneTelemetry = true;
                                string? issue = !_isdbt.OfdmSynced ? "no_isdbt_ofdm_signal" : (!_isdbt.TmccLocked ? "no_tmcc_lock" : null);
                                Telemetry?.RecordIsdbtTune(_isdbtChannel, _freqHz, _isdbt.SnrDb, _isdbt.SignalDbfs, _isdbt.FreqOffsetHz,
                                    _isdbt.OfdmSynced, _isdbt.TmccLocked, _isdbt.GuardInterval, _isdbt.Modulation, _isdbt.CodeRate,
                                    _isdbt.TmccFramesDecoded, issue);
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Telemetry?.RecordError("radio_dsp_loop", ex); }
        })
        { IsBackground = true, Name = "WinDvb-RadioDSP", Priority = ThreadPriority.AboveNormal };

        _usbReaderThread.Start();
        _dspWorkerThread.Start();
    }

    private void RunSmartAgc(Rtl2832Device rtl, double signalDbfs, double clipPct)
    {
        int nextIdx = _gainStepIdx;
        if (clipPct > 1.0 || signalDbfs > -4.0)
            nextIdx = Math.Max(0, _gainStepIdx - 4);
        else if (clipPct > 0.15 || signalDbfs > -8.5)
            nextIdx = Math.Max(0, _gainStepIdx - 2);
        else if (signalDbfs > -11.5)
            nextIdx = Math.Max(0, _gainStepIdx - 1);
        else if (signalDbfs < -23.0 && clipPct < 0.01)
            nextIdx = Math.Min(R82xxTuner.GainStepsTenthsDb.Length - 1, _gainStepIdx + 2);
        else if (signalDbfs < -17.5 && clipPct < 0.01)
            nextIdx = Math.Min(R82xxTuner.GainStepsTenthsDb.Length - 1, _gainStepIdx + 1);

        if (nextIdx != _gainStepIdx)
        {
            _gainStepIdx = nextIdx;
            try
            {
                lock (_lock)
                {
                    if (_rtl == rtl && _rtl.IsInSdrMode && !_scanning)
                        _rtl.SetSdrGain(true, R82xxTuner.GainStepsTenthsDb[_gainStepIdx]);
                }
            }
            catch { }
        }
    }

    private readonly float[] _fftRe = new float[256];
    private readonly float[] _fftIm = new float[256];
    private static readonly float[] Hann256 = BuildHann256();
    private static readonly int[] BitRev256 = BuildBitRev256();
    private static float[] BuildHann256()
    {
        var w = new float[256];
        for (int i = 0; i < 256; i++) w[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / 255f);
        return w;
    }
    private static int[] BuildBitRev256()
    {
        var r = new int[256];
        for (int i = 0; i < 256; i++)
        {
            int x = i, y = 0;
            for (int b = 0; b < 8; b++) { y = (y << 1) | (x & 1); x >>= 1; }
            r[i] = y;
        }
        return r;
    }
    private static void ComputeRadix2Fft(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 0; i < n; i++)
        {
            int j = BitRev256[i];
            if (j > i) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int size = 2; size <= n; size <<= 1)
        {
            int half = size >> 1;
            float ang = -2f * MathF.PI / size;
            float wStepRe = MathF.Cos(ang), wStepIm = MathF.Sin(ang);
            for (int start = 0; start < n; start += size)
            {
                float wRe = 1f, wIm = 0f;
                for (int k = 0; k < half; k++)
                {
                    int i0 = start + k, i1 = i0 + half;
                    float tRe = wRe * re[i1] - wIm * im[i1];
                    float tIm = wRe * im[i1] + wIm * re[i1];
                    re[i1] = re[i0] - tRe; im[i1] = im[i0] - tIm;
                    re[i0] += tRe; im[i0] += tIm;
                    float nextRe = wRe * wStepRe - wIm * wStepIm;
                    wIm = wRe * wStepIm + wIm * wStepRe;
                    wRe = nextRe;
                }
            }
        }
    }

    private void UpdateFmSpectrumPreview(ReadOnlySpan<byte> iq)
    {
        // Real 256-point radix-2 FFT -> 64-bin fftshifted RF power spectrum around tuned FM station
        if (iq.Length < 512) return;
        for (int i = 0; i < 256; i++)
        {
            float w = Hann256[i];
            _fftRe[i] = ((iq[i * 2] - 127.5f) / 128f) * w;
            _fftIm[i] = ((iq[i * 2 + 1] - 127.5f) / 128f) * w;
        }
        ComputeRadix2Fft(_fftRe, _fftIm);
        for (int b = 0; b < 64; b++)
        {
            int binStart = ((b + 32) & 63) * 4;
            float p = 0f;
            for (int k = 0; k < 4; k++)
            {
                int idx = binStart + k;
                p += _fftRe[idx] * _fftRe[idx] + _fftIm[idx] * _fftIm[idx];
            }
            float db = 10f * MathF.Log10(MathF.Max(1e-7f, p * 0.25f));
            float bar = Math.Clamp((db + 55f) * 2.0f, 3f, 100f);
            _fmSpectrum[b] = _fmSpectrum[b] * 0.72f + bar * 0.28f;
        }
    }

    /// <summary>
    /// Fast FM Band Auto-Scan (87.5 - 108.0 MHz, 100 kHz steps):
    /// 1) Quick RF SNR + Stereo Pilot sweep across the band
    /// 2) Dwell ~2.2 s on detected carrier peaks to decode RDS PI + PS + PTY
    /// 3) Persistently saves all found stations to radio_stations.json.
    /// </summary>
    public void StartFmBandScan(Rtl2832Device rtl, double startMhz = 87.5, double endMhz = 108.0)
    {
        StopScan();
        StopWorkerOnly();
        _scanning = true;
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        _scanTask = Task.Run(() =>
        {
            _scanTaskId = Task.CurrentId ?? -1;
            var swAll = Stopwatch.StartNew();
            _scanPct = 0;
            _scanFound = 0;
            _scanText = "Initializing FM scanner...";
            _audio?.Reset();

            var foundStations = new List<SavedFmStation>();
            try
            {
                const int scanSampleRate = 2_048_000;
                const long hopStepHz = 1_600_000L; // Exact 1.6 MHz step on 100 kHz FM grid (±800 kHz = zero blind spots!)
                lock (_lock)
                {
                    _rtl = rtl;
                    if (!_rtl.IsInSdrMode || _rtl.SdrSampleRateHz != scanSampleRate)
                        _rtl.EnterSdrMode(scanSampleRate);
                    _mode = RadioBandMode.Fm;
                }

                byte[] iqBuf = new byte[32 * 1024];
                float[] dummyAud = new float[4096];
                float[] fRe = new float[256], fIm = new float[256];
                float[] pwrAvg = new float[256];
                var peakMap = new Dictionary<long, double>();

                // Pass 1: Wideband 2.048 MS/s FFT hopped scan (~13 hops across 87.5-108 MHz -> ~1.6 s!)
                long startHz = (long)Math.Round(startMhz * 10.0) * 100_000L;
                long endHz = (long)Math.Round(endMhz * 10.0) * 100_000L;
                var hops = new List<long>();
                for (long c = startHz + 800_000L; c <= endHz + 700_000L; c += hopStepHz)
                    hops.Add(c);
                int totalSteps = hops.Count;
                int scannedSteps = 0;

                for (int h = 0; h < hops.Count && !ct.IsCancellationRequested; h++)
                {
                    long centerHz = hops[h];
                    scannedSteps++;
                    _scanPct = (int)((h * 55.0) / Math.Max(1, totalSteps));
                    _scanText = $"FFT sweeping {centerHz / 1_000_000.0:F1} MHz ({peakMap.Count} peaks)...";

                    lock (_lock)
                    {
                        _rtl!.TuneSdr(centerHz, 1_900_000, true, R82xxTuner.GainStepsTenthsDb[14]); // ~25.4 dB anti-clip scan gain
                        _rtl.FlushSdrBuffer();
                    }
                    // Discard PLL settle chunk, average 16 FFT frames
                    _rtl.ReadIqBulk(iqBuf, iqBuf.Length, out _);
                    Array.Clear(pwrAvg);
                    int frames = 0;
                    for (int c = 0; c < 2 && !ct.IsCancellationRequested; c++)
                    {
                        int n = _rtl.ReadIqBulk(iqBuf, iqBuf.Length, out _);
                        for (int off = 0; off + 512 <= n && frames < 16; off += 1024, frames++)
                        {
                            for (int i = 0; i < 256; i++)
                            {
                                float w = Hann256[i];
                                fRe[i] = ((iqBuf[off + i * 2] - 127.5f) / 128f) * w;
                                fIm[i] = ((iqBuf[off + i * 2 + 1] - 127.5f) / 128f) * w;
                            }
                            ComputeRadix2Fft(fRe, fIm);
                            for (int k = 0; k < 256; k++)
                                pwrAvg[k] += fRe[k] * fRe[k] + fIm[k] * fIm[k];
                        }
                    }
                    if (frames == 0) continue;
                    var dbBins = new float[256];
                    var sortedDb = new float[256];
                    for (int k = 0; k < 256; k++)
                    {
                        int sIdx = (k + 128) & 255; // fftshift
                        float db = 10f * MathF.Log10(MathF.Max(1e-8f, pwrAvg[sIdx] / frames));
                        dbBins[k] = db;
                        sortedDb[k] = db;
                    }
                    Array.Sort(sortedDb);
                    float noiseFloor = sortedDb[64]; // 25th percentile local noise floor

                    const double binHz = scanSampleRate / 256.0; // 8 kHz per bin
                    for (long fHz = centerHz - 800_000L; fHz <= centerHz + 800_000L; fHz += 100_000L)
                    {
                        if (fHz < startHz || fHz > endHz) continue;
                        int bin = (int)Math.Round(((fHz - centerHz) / binHz) + 128.0);
                        if (bin < 6 || bin > 249) continue;
                        // Average ±56 kHz carrier energy (7 bins each side)
                        float peak = -999f;
                        for (int k = bin - 6; k <= bin + 6; k++)
                            if (dbBins[k] > peak) peak = dbBins[k];
                        float snr = peak - noiseFloor;
                        if (snr >= 8.5f)
                        {
                            // Keep strongest SNR per exact 100 kHz grid channel
                            if (!peakMap.TryGetValue(fHz, out double prev) || snr > prev)
                                peakMap[fHz] = snr;
                        }
                    }
                }

                // Filter only strict local peaks (allows valid 200 kHz-spaced EU stations!)
                var sortedFreqs = peakMap.Keys.OrderBy(f => f).ToList();
                var peaks = new List<(long FreqHz, double SnrDb, bool Pilot)>();
                foreach (long fHz in sortedFreqs)
                {
                    double snr = peakMap[fHz];
                    bool leftHigher = peakMap.TryGetValue(fHz - 100_000L, out double lSnr) && lSnr > snr;
                    bool rightHigher = peakMap.TryGetValue(fHz + 100_000L, out double rSnr) && rSnr >= snr;
                    if (!leftHigher && !rightHigher)
                        peaks.Add((fHz, snr, false));
                }

                // Switch back to 960 kHz for Pass 2 RDS dwell
                lock (_lock)
                {
                    if (_rtl != null)
                        _rtl.EnterSdrMode(FmDemodulator.IqSampleRate);
                }

                // Pass 2: Dwell ~2.0 s on each peak to capture RDS PI + PS + PTY
                for (int p = 0; p < peaks.Count && !ct.IsCancellationRequested; p++)
                {
                    var pk = peaks[p];
                    _scanPct = 55 + (int)(((p + 1) * 45.0) / Math.Max(1, peaks.Count));
                    _scanText = $"Reading RDS on {pk.FreqHz / 1_000_000.0:F1} MHz ({p + 1}/{peaks.Count})...";

                    lock (_lock)
                    {
                        _rtl!.TuneSdr(pk.FreqHz, 350_000, true, R82xxTuner.GainStepsTenthsDb[16]);
                        _rtl.FlushSdrBuffer();
                    }
                    _fm.Reset();

                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 2800 && !ct.IsCancellationRequested)
                    {
                        int n = _rtl.ReadIqBulk(iqBuf, iqBuf.Length, out _);
                        if (n > 0) _fm.ProcessIqBytes(iqBuf.AsSpan(0, n), dummyAud);
                        var rdsNow = _fm.Rds.GetSnapshot();
                        if (rdsNow.Synced && rdsNow.PsName.Trim().Length >= 8 && rdsNow.GoodGroups >= 8)
                            break;
                    }

                    var rds = _fm.Rds.GetSnapshot();
                    var st = new SavedFmStation
                    {
                        FrequencyHz = pk.FreqHz,
                        Name = !string.IsNullOrWhiteSpace(rds.PsName) ? rds.PsName : $"{pk.FreqHz / 1_000_000.0:F1} MHz",
                        PiHex = rds.PiHex,
                        Pty = rds.Pty,
                        RadioText = rds.RadioText,
                        SnrDb = Math.Round(_fm.SnrDb, 1),
                        Stereo = _fm.StereoPilotLocked || pk.Pilot
                    };
                    UpsertFmStation(st);
                    foundStations.Add(st);
                    _scanFound = foundStations.Count;
                }

                if (ct.IsCancellationRequested)
                {
                    _scanText = $"FM scan cancelled ({scannedSteps}/{totalSteps} steps, {foundStations.Count} saved)";
                }
                else
                {
                    _scanPct = 100;
                    _scanText = $"FM scan complete — {foundStations.Count} station(s) saved";
                    Telemetry?.RecordFmScan(startMhz, endMhz, foundStations.Count, swAll.Elapsed.TotalSeconds,
                        foundStations.Select(s => new { freqMhz = Math.Round(s.FrequencyMhz, 1), name = s.Name, pi = s.PiHex, pty = s.Pty, snrDb = s.SnrDb, stereo = s.Stereo }).ToList());
                }
            }
            catch (Exception ex)
            {
                _scanText = $"FM scan error: {ex.Message}";
            }
            finally
            {
                _scanning = false;
                if (!ct.IsCancellationRequested && foundStations.Count > 0 && _rtl != null)
                {
                    var best = foundStations.OrderByDescending(s => s.SnrDb).First();
                    StartFm(_rtl, best.FrequencyHz);
                }
            }
        }, ct);
    }

    /// <summary>
    /// Full Band III DAB/DAB+ scanner (5A - 13F, 38 channels, modeled on welle.io).
    /// </summary>
    public void StartDabBandScan(Rtl2832Device rtl)
    {
        StopScan();
        StopWorkerOnly();
        _scanning = true;
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        _scanTask = Task.Run(() =>
        {
            _scanTaskId = Task.CurrentId ?? -1;
            var swAll = Stopwatch.StartNew();
            _scanPct = 0;
            _scanFound = 0;
            _scanText = "Initializing DAB/DAB+ Band III scan...";

            try
            {
                lock (_lock)
                {
                    _rtl = rtl;
                    if (!_rtl.IsInSdrMode || _rtl.SdrSampleRateHz != DabConstants.SampleRate)
                        _rtl.EnterSdrMode(DabConstants.SampleRate);
                    _mode = RadioBandMode.Dab;
                }

                byte[] iqBuf = new byte[32 * 1024];
                int total = DabConstants.BandIIIChannels.Length;
                int scanned = 0;

                for (int i = 0; i < total && !ct.IsCancellationRequested; i++)
                {
                    var ch = DabConstants.BandIIIChannels[i];
                    scanned++;
                    _scanPct = (int)(((i + 1) * 100.0) / total);
                    _scanText = $"Scanning DAB {ch.Name} ({ch.FrequencyHz / 1_000_000.0:F3} MHz)...";

                    lock (_lock)
                    {
                        _dabChannel = ch.Name;
                        _freqHz = ch.FrequencyHz;
                        _rtl!.TuneSdr(ch.FrequencyHz, 1_700_000, true, R82xxTuner.GainStepsTenthsDb[20]);
                        _rtl.FlushSdrBuffer();
                    }
                    _dab.Reset(ch.Name, ch.FrequencyHz);

                    // Collect ~350 ms (~3.5 DAB frames) first; if NULL sync appears, dwell up to 1.8 s for FIC labels
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 380 && !ct.IsCancellationRequested)
                    {
                        int n = _rtl.ReadIqBulk(iqBuf, iqBuf.Length, out _);
                        if (n > 0) _dab.ProcessIqBytes(iqBuf.AsSpan(0, n));
                    }

                    if (_dab.TimeSynced)
                    {
                        while (sw.ElapsedMilliseconds < 1800 && !ct.IsCancellationRequested)
                        {
                            int n = _rtl.ReadIqBulk(iqBuf, iqBuf.Length, out _);
                            if (n > 0) _dab.ProcessIqBytes(iqBuf.AsSpan(0, n));
                        }
                        var svcs = _dab.Fic.GetServicesSnapshot();
                        if (svcs.Count > 0)
                        {
                            UpsertDabServices(svcs);
                            _scanFound += svcs.Count;
                        }
                    }
                }

                if (ct.IsCancellationRequested)
                {
                    _scanText = $"DAB+ scan cancelled ({scanned}/{total} channels, {_scanFound} found)";
                }
                else
                {
                    _scanPct = 100;
                    _scanText = _scanFound > 0
                        ? $"DAB+ scan complete — {_scanFound} service(s) found"
                        : "DAB+ scan complete — 0 ensembles in range (Band III 5A-13F)";
                    Telemetry?.RecordDabScan(scanned, _scanFound, swAll.Elapsed.TotalSeconds,
                        GetSavedDabServices().Select(s => new { ch = s.Channel, ens = s.EnsembleLabel, svc = s.ServiceLabel, kbps = s.BitrateKbps, dabPlus = s.IsDabPlus }).ToList());
                }
            }
            catch (Exception ex)
            {
                _scanText = $"DAB scan error: {ex.Message}";
            }
            finally
            {
                _scanning = false;
            }
        }, ct);
    }

    public void StopScan()
    {
        var cts = Interlocked.Exchange(ref _scanCts, null);
        var task = Interlocked.Exchange(ref _scanTask, null);
        try { cts?.Cancel(); } catch { }
        // Wait briefly unless called from inside the scan task itself (e.g. StartFmBandScan finally -> StartFm)
        if (task != null && Task.CurrentId != _scanTaskId)
        {
            try { task.Wait(1500); } catch { }
        }
        try { cts?.Dispose(); } catch { }
        _scanning = false;
    }

    public RadioStatusSnapshot GetSnapshot()
    {
        return new RadioStatusSnapshot
        {
            Mode = _mode,
            Active = _mode != RadioBandMode.Off,
            FrequencyHz = Volatile.Read(ref _freqHz),
            AutoGain = _autoGain,
            GainDb = R82xxTuner.GainStepsTenthsDb[Math.Clamp(Volatile.Read(ref _gainStepIdx), 0, R82xxTuner.GainStepsTenthsDb.Length - 1)] / 10.0,
            ForceMono = _fm.ForceMono,
            DeEmphasisUs = _fm.DeEmphasisUs,
            SignalDbfs = _mode == RadioBandMode.Dab ? _dab.SignalDbfs : (_mode == RadioBandMode.Isdbt ? _isdbt.SignalDbfs : (_tmFmRunning ? _tmAudioRmsDbfs : _fm.SignalDbfs)),
            SnrDb = _mode == RadioBandMode.Dab ? _dab.SnrDb : (_mode == RadioBandMode.Isdbt ? _isdbt.SnrDb : (_tmFmRunning ? _tmSnrDb : _fm.SnrDb)),
            ClipPct = _mode == RadioBandMode.Dab ? _dab.ClipPct : (_mode == RadioBandMode.Isdbt ? _isdbt.ClipPct : (_tmFmRunning ? 0 : _fm.ClipPct)),
            StereoPilotLocked = !_tmFmRunning && _fm.StereoPilotLocked,
            PilotLevel = _tmFmRunning ? 0 : _fm.PilotLevel,
            AudioLevelL = _tmFmRunning ? Math.Clamp((_tmAudioRmsDbfs + 60.0) / 55.0, 0, 1) * 100.0 : _fm.AudioLevelL,
            AudioLevelR = _tmFmRunning ? Math.Clamp((_tmAudioRmsDbfs + 60.0) / 55.0, 0, 1) * 100.0 : _fm.AudioLevelR,
            AudioRmsDbfs = _tmFmRunning ? _tmAudioRmsDbfs : _fm.AudioRmsDbfs,
            Rds = _tmFmRunning
                ? new RdsSnapshot
                {
                    PsName = "TM6010 HW FM",
                    RadioText = $"Hauppauge HVR-900H SIF1 (INPUT1) · RF Env: {_tmAdcEnv} · Pkts: {_tmAudioPackets}"
                }
                : _fm.Rds.GetSnapshot(),
            DabChannel = _dabChannel,
            DabTimeSync = _dab.TimeSynced,
            DabFicSync = _dab.Fic.CrcPassCount > 0,
            DabSnrDb = _dab.SnrDb,
            DabFreqOffsetHz = _dab.FineFreqOffsetHz,
            DabEnsembleLabel = _dab.Fic.EnsembleLabel,
            DabEnsembleIdHex = _dab.Fic.EnsembleId != 0 ? _dab.Fic.EnsembleId.ToString("X4") : "",
            DabFicCrcPass = _dab.Fic.CrcPassCount,
            DabFicCrcFail = _dab.Fic.CrcFailCount,
            DabLiveServices = _dab.Fic.GetServicesSnapshot(),
            IsdbtChannel = _isdbtChannel,
            IsdbtOfdmSync = _isdbt.OfdmSynced,
            IsdbtTmccLocked = _isdbt.TmccLocked,
            IsdbtGuardInterval = _isdbt.GuardInterval,
            IsdbtModulation = _isdbt.Modulation,
            IsdbtCodeRate = _isdbt.CodeRate,
            IsdbtEws = _isdbt.EmergencyWarning,
            IsdbtSnrDb = _isdbt.SnrDb,
            IsdbtFreqOffsetHz = _isdbt.FreqOffsetHz,
            IsdbtTmccFrames = _isdbt.TmccFramesDecoded,
            Scanning = _scanning,
            ScanPct = _scanPct,
            ScanText = _scanText,
            ScanFound = _scanFound,
            SpectrumBins = _mode == RadioBandMode.Dab ? _dab.GetSpectrumBins() : (_mode == RadioBandMode.Isdbt ? _isdbt.GetSpectrumBins() : (float[])_fmSpectrum.Clone())
        };
    }

    public void Dispose()
    {
        Stop();
        _audio?.Dispose();
        _audio = null;
    }
}
