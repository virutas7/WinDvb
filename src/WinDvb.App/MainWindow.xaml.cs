using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using WinDvb.App.Localization;
using WinDvb.Core.Drivers;
using WinDvb.Core.Server;
using WinDvb.Core.Services;
using WinDvb.Core.Ts;
using WinDvb.Core.Usb;

namespace WinDvb.App;

public sealed class ChannelRowVm
{
    private static readonly SolidColorBrush StarOn = FreezeBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
    private static readonly SolidColorBrush StarOff = FreezeBrush(Color.FromRgb(0x47, 0x55, 0x69));
    private static SolidColorBrush FreezeBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public required SavedChannel Channel { get; init; }
    public string Name => string.IsNullOrWhiteSpace(Channel.Name) ? $"Service {Channel.ServiceId}" : Channel.Name;
    public string Subtitle => $"{(string.IsNullOrWhiteSpace(Channel.Provider) ? "DVB" : Channel.Provider)} · {Channel.FrequencyHz / 1_000_000L} MHz · {Channel.Group}";
    public Brush StarColor => Channel.Favorite ? StarOn : StarOff;
}

public sealed class TrackVm
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public override string ToString() => Name;
}

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    // Static frozen brushes eliminate per-tick GC allocations across Live, Radio, and Analog views
    private static readonly SolidColorBrush BrushGreen = Freeze(Color.FromRgb(0x10, 0xB9, 0x81));
    private static readonly SolidColorBrush BrushMint = Freeze(Color.FromRgb(0x34, 0xD3, 0x99));
    private static readonly SolidColorBrush BrushCyan = Freeze(Color.FromRgb(0x60, 0xA5, 0xFA));
    private static readonly SolidColorBrush BrushAmber = Freeze(Color.FromRgb(0xF5, 0x9E, 0x0B));
    private static readonly SolidColorBrush BrushSlate = Freeze(Color.FromRgb(0x47, 0x55, 0x69));
    private static readonly SolidColorBrush BrushBorderDim = Freeze(Color.FromRgb(0x28, 0x31, 0x4A));
    private static readonly SolidColorBrush BrushBorderDim2 = Freeze(Color.FromRgb(0x28, 0x31, 0x4A));
    private static readonly SolidColorBrush BrushGreenBg = Freeze(Color.FromArgb(0x26, 0x10, 0xB9, 0x81));
    private static readonly SolidColorBrush BrushLedOffBg = Freeze(Color.FromRgb(0x12, 0x17, 0x26));
    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private int _activeProofReads;
    private readonly DispatcherTimer _settingsSaveTimer;
    private DispatcherTimer? _toastTimer;
    private bool _settingsDirty;
    private ChannelRowVm? _pendingZapVm;
    private ChannelRowVm? _currentChannelVm;
    private ChannelRowVm? _previousChannelVm;
    private bool _guideCollapsed;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly Stopwatch _startupWatch;
    private readonly AppSettings _settings;
    private readonly TelemetryService? _telemetry;
    private readonly UpdateService _updater = new();
    private readonly WinDvbEngine _engine;
    private readonly DispatcherTimer _uiTimer;
    private readonly List<double> _snrHistory = Enumerable.Repeat(0.0, 60).ToList();
    private readonly List<Slider> _eqBandSliders = [];
    private readonly List<SpectrumPoint> _spectrumPoints = [];

    private long _uiReadyMs;
    private long _libVlcReadyMs;
    private long _usbScanMs;
    private bool _videoTweaksInitializing = true;

    private LibVLC? _libVlc;
    private LibVLCSharp.Shared.MediaPlayer? _mediaPlayer;
    private EventHandler<EventArgs>? _mpPlayingHandler;
    private EventHandler<EventArgs>? _mpEndReachedHandler;
    private EventHandler<EventArgs>? _mpErrorHandler;
    private LiveTsPipeStream? _activePipe;
    private StreamMediaInput? _activeInput;
    private Media? _activeMedia;
    private Equalizer? _activeEq;
    private CancellationTokenSource? _sweepCts;
    private CancellationTokenSource? _proofCts;
    private volatile bool _isClosing;

    private List<WinUsbDeviceInfo> _devices = [];
    private List<SavedChannel> _allChannels = [];
    private UpdateInfo? _pendingUpdate;
    private bool _updateDialogOpen;
    private bool _hwBusy;
    private string _lastChannelsSignature = "";
    private string _chFilter = "all";
    private string _scanRegion;
    private bool _settingsInitializing = true;
    private bool _eqInitializing = true;
    private bool _isPlaying;
    private bool _isFullscreen;
    private bool _autoPlayedForCurrentTune;
    private int _selectedSid;
    private bool _isOpen;
    private bool _isRecording;
    private string _lastRecordingFile = "";
    private WindowState _prevWinState;
    private WindowStyle _prevWinStyle;

    public MainWindow(AppSettings settings, TelemetryService? telemetry, Stopwatch? startupWatch = null)
    {
        _startupWatch = startupWatch ?? Stopwatch.StartNew();
        _settings = settings;
        _telemetry = telemetry;
        _scanRegion = settings.DefaultRegion;

        _engine = new WinDvbEngine(settings.LanServerPort, telemetry);
        _engine.SetBlogV4Options(settings.BlogV4VgaCode, settings.BlogV4NotchEnabled);

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        Loaded += OnLoaded;
        Closing += OnClosing;

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
        _uiTimer.Tick += (_, _) => RefreshUiTick();

        _settingsSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _settingsSaveTimer.Tick += (_, _) => FlushSettingsSave();
    }

    private void QueueSettingsSave()
    {
        _settingsDirty = true;
        _settingsSaveTimer.Stop();
        _settingsSaveTimer.Start();
    }

    private void FlushSettingsSave()
    {
        _settingsSaveTimer.Stop();
        if (_settingsDirty)
        {
            _settingsDirty = false;
            _settings.Save();
        }
    }

    private void EnableDarkTitleBar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int dark = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        }
        catch { }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _uiReadyMs = _startupWatch.ElapsedMilliseconds;

            // Smooth subtle Aero entrance animation (220 ms)
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });

            if (_settings.LanServerEnabled)
            {
                try
                {
                    _engine.StartLanServer(_settings.LanServerPort);
                    TxtStreamUrl.Text = _engine.GetCurrentStreamUrl();
                }
                catch (Exception lanEx)
                {
                    _telemetry?.RecordError("lan_server_start", lanEx);
                    _settings.LanServerEnabled = false;
                    ShowToast($"LAN HTTP port {_settings.LanServerPort} busy");
                }
            }

            InitSettingsControls();
            ReloadChannels(force: true);
            ReloadRecordings();
            _uiTimer.Start();

            // Initialize LibVLC + USB discovery ASYNCHRONOUSLY off the UI thread so window is instant!
            _ = InitializeSubsystemsAsync();

            // Always check GitHub Releases for updates on every startup (cannot be disabled)
            _ = CheckUpdatesSilentlyAsync();
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("main_onloaded", ex);
            MessageBox.Show($"WinDvb failed to initialize:\n\n{ex.Message}", "WinDvb", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task InitializeSubsystemsAsync()
    {
        var usbTask = Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var list = _engine.DiscoverDevices();
            sw.Stop();
            return (list, sw.ElapsedMilliseconds);
        });

        var vlcTask = Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            LibVLCSharp.Shared.Core.Initialize();
            var opts = new List<string>
            {
                "--no-video-title-show",
                $"--live-caching={Math.Clamp(_settings.BufferMs, 300, 2000)}",
                "--file-caching=600"
            };
            if (!_settings.HardwareDecoding)
                opts.Add("--avcodec-hw=none");
            var lib = new LibVLC(opts.ToArray());
            var presets = new List<string> { "Flat" };
            using (var eqTmp = new Equalizer())
            {
                for (uint i = 0; i < eqTmp.PresetCount; i++)
                {
                    string? pName = eqTmp.PresetName(i);
                    if (!string.IsNullOrEmpty(pName))
                        presets.Add(pName);
                }
            }
            sw.Stop();
            return (lib, presets, sw.ElapsedMilliseconds);
        });

        try
        {
            var (devs, usbMs) = await usbTask;
            if (_isClosing) return;
            _usbScanMs = usbMs;
            Dispatcher.Invoke(() => { if (!_isClosing) ApplyDiscoveredDevices(devs); });
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("usb_scan_async", ex);
        }

        try
        {
            var (lib, presets, vlcMs) = await vlcTask;
            if (_isClosing)
            {
                try { lib.Dispose(); } catch { }
                return;
            }
            _libVlcReadyMs = vlcMs;
            Dispatcher.Invoke(() =>
            {
                if (_isClosing)
                {
                    try { lib.Dispose(); } catch { }
                    return;
                }
                _libVlc = lib;
                AttachMediaPlayerOnUiThread();
                InitEqualizerUi(presets);
                long totalMs = _startupWatch.ElapsedMilliseconds;
                TxtStartupPerf.Text = $"UI: {_uiReadyMs} ms  ·  LibVLC: {_libVlcReadyMs} ms  ·  USB: {_usbScanMs} ms  ·  Total: {totalMs} ms";
                _telemetry?.RecordStartupPerf(_uiReadyMs, _libVlcReadyMs, _usbScanMs, totalMs, _settings.HardwareDecoding);
                TxtPendingEvents.Text = (_telemetry?.GetPendingCount() ?? 0).ToString();
            });
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("libvlc_async_init", ex);
        }
    }

    private void AttachMediaPlayerOnUiThread()
    {
        if (_libVlc == null) return;
        _mediaPlayer = new LibVLCSharp.Shared.MediaPlayer(_libVlc)
        {
            Volume = Math.Clamp(_settings.Volume, 0, 100),
            EnableKeyInput = false,
            EnableMouseInput = false
        };
        SldVolume.Value = Math.Clamp(_settings.Volume, 0, 100);

        _mpPlayingHandler = (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_isClosing) return;
            _isPlaying = true;
            StandbyCard.Visibility = Visibility.Collapsed;
            VlcVideoView.Visibility = Visibility.Visible;
            PopulateTracks();
            ApplyAspectRatio();
            ApplyVideoAdjustments();
            ApplyAudioDelay();
            SchedulePlaybackProofTelemetry();
        });
        _mpEndReachedHandler = (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_isClosing) return;
            ShowStandby(Strings.Instance.StandbyTitle, Strings.Instance.StandbySub);
        });
        _mpErrorHandler = (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_isClosing) return;
            ShowStandby("Playback error", "Stream ended or could not be decoded. Retune or try External VLC.");
        });
        _mediaPlayer.Playing += _mpPlayingHandler;
        _mediaPlayer.EndReached += _mpEndReachedHandler;
        _mediaPlayer.EncounteredError += _mpErrorHandler;

        VlcVideoView.MediaPlayer = _mediaPlayer;
    }

    private void InitEqualizerUi(List<string> presetNames)
    {
        _eqInitializing = true;
        CmbEqPreset.Items.Clear();
        foreach (var p in presetNames) CmbEqPreset.Items.Add(p);

        string[] freqs = ["31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"];
        EqBandsGrid.Children.Clear();
        _eqBandSliders.Clear();
        for (int i = 0; i < 10; i++)
        {
            var stack = new StackPanel { Margin = new Thickness(3, 2, 3, 2) };
            var lbl = new TextBlock { Text = freqs[i], FontSize = 10, Foreground = (Brush)FindResource("TextMuted"), HorizontalAlignment = HorizontalAlignment.Center };
            var sld = new Slider
            {
                Minimum = -12, Maximum = 12, Value = 0,
                Orientation = Orientation.Vertical, Height = 58,
                HorizontalAlignment = HorizontalAlignment.Center, Tag = i
            };
            sld.ValueChanged += OnEqSliderChanged;
            stack.Children.Add(sld);
            stack.Children.Add(lbl);
            EqBandsGrid.Children.Add(stack);
            _eqBandSliders.Add(sld);
        }

        int savedIdx = Math.Clamp(_settings.EqPresetIndex, 0, Math.Max(0, CmbEqPreset.Items.Count - 1));
        CmbEqPreset.SelectedIndex = savedIdx;
        _eqInitializing = false;
    }

    private void OnEqPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_mediaPlayer == null || _eqInitializing) return;
        int idx = CmbEqPreset.SelectedIndex;
        if (idx <= 0)
        {
            _mediaPlayer.UnsetEqualizer();
            _activeEq?.Dispose();
            _activeEq = null;
            _eqInitializing = true;
            SldEqPreamp.Value = 0;
            foreach (var s in _eqBandSliders) s.Value = 0;
            TxtEqPreamp.Text = "0 dB";
            _eqInitializing = false;
        }
        else
        {
            _activeEq?.Dispose();
            _activeEq = new Equalizer((uint)(idx - 1));
            _eqInitializing = true;
            SldEqPreamp.Value = _activeEq.Preamp;
            TxtEqPreamp.Text = $"{_activeEq.Preamp:0.#} dB";
            for (int i = 0; i < _eqBandSliders.Count; i++)
                _eqBandSliders[i].Value = _activeEq.Amp((uint)i);
            _eqInitializing = false;
            _mediaPlayer.SetEqualizer(_activeEq);
        }
        _settings.EqPresetIndex = idx;
        _settings.Save();
    }

    private void OnEqSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_mediaPlayer == null || _eqInitializing) return;
        _activeEq ??= new Equalizer();
        _activeEq.SetPreamp((float)SldEqPreamp.Value);
        TxtEqPreamp.Text = $"{SldEqPreamp.Value:0.#} dB";
        for (int i = 0; i < _eqBandSliders.Count; i++)
            _activeEq.SetAmp((float)_eqBandSliders[i].Value, (uint)i);
        _mediaPlayer.SetEqualizer(_activeEq);
    }

    private void InitSettingsControls()
    {
        _settingsInitializing = true;
        CmbSetLang.Items.Clear();
        foreach (var (code, native) in Strings.SupportedLanguages)
            CmbSetLang.Items.Add(new ComboBoxItem { Content = native, Tag = code });
        SelectComboByTag(CmbSetLang, _settings.Language);
        SelectComboByTag(CmbSetRegion, _settings.DefaultRegion);
        SelectComboByTag(CmbDeint, _settings.DeinterlaceMode);
        SelectComboByTag(CmbAspect, _settings.AspectRatio);
        ChkHwDecode.IsChecked = _settings.HardwareDecoding;
        ChkTelemetry.IsChecked = _settings.TelemetryEnabled;
        ChkLanServer.IsChecked = _settings.LanServerEnabled;
        TxtPostRecScript.Text = _settings.PostRecordScriptPath;
        SldBufferMs.Value = Math.Clamp(_settings.BufferMs, 300, 2000);
        TxtBufferMs.Text = $"{_settings.BufferMs} ms";
        TxtHwBadge.Text = _settings.HardwareDecoding ? "HW ON" : "SW";
        SldVga.Value = Math.Clamp(_settings.BlogV4VgaCode, 4, 15);
        TxtVgaHex.Text = $"0x{_settings.BlogV4VgaCode:X2}";
        ChkNotch.IsChecked = _settings.BlogV4NotchEnabled;
        TxtPendingEvents.Text = (_telemetry?.GetPendingCount() ?? 0).ToString();

        _videoTweaksInitializing = true;
        SldBright.Value = Math.Clamp(_settings.Brightness, 0.5f, 1.5f);
        SldContrast.Value = Math.Clamp(_settings.Contrast, 0.5f, 1.5f);
        SldSat.Value = Math.Clamp(_settings.Saturation, 0.0f, 2.0f);
        SldGamma.Value = Math.Clamp(_settings.Gamma, 0.5f, 2.0f);
        SldAudioDelay.Value = Math.Clamp(_settings.AudioDelayMs, -500, 500);
        TxtAudioDelay.Text = $"{_settings.AudioDelayMs} ms";
        _videoTweaksInitializing = false;

        foreach (var child in RegionGrid.Children)
        {
            if (child is RadioButton rb && string.Equals(rb.Tag as string, _settings.DefaultRegion, StringComparison.OrdinalIgnoreCase))
                rb.IsChecked = true;
        }
        _settingsInitializing = false;
    }

    private static void SelectComboByTag(ComboBox cb, string tag)
    {
        foreach (ComboBoxItem item in cb.Items)
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                cb.SelectedItem = item;
                return;
            }
        }
        if (cb.Items.Count > 0) cb.SelectedIndex = 0;
    }

    private void ApplyDiscoveredDevices(List<WinUsbDeviceInfo> devs)
    {
        _devices = devs;
        CmbDevices.Items.Clear();
        if (_devices.Count == 0)
        {
            CmbDevices.Items.Add(Strings.Instance.NoDevices);
            CmbDevices.SelectedIndex = 0;
            return;
        }
        foreach (var d in _devices)
            CmbDevices.Items.Add(d.DisplayName);
        CmbDevices.SelectedIndex = 0;
    }

    private async Task RefreshDevicesAsync()
    {
        var devs = await Task.Run(() => _engine.DiscoverDevices());
        ApplyDiscoveredDevices(devs);
    }

    private void RefreshDevices() => _ = RefreshDevicesAsync();

    private async void OnRefreshDevices(object sender, RoutedEventArgs e)
    {
        try { await RefreshDevicesAsync(); }
        catch (Exception ex) { ShowToast(ex.Message); }
    }

    private async void OnToggleConnect(object sender, RoutedEventArgs e)
    {
        if (_hwBusy) return;
        _hwBusy = true;
        BtnConnect.IsEnabled = false;
        try
        {
            if (!_isOpen)
            {
                if (_devices.Count == 0) await RefreshDevicesAsync();
                if (_devices.Count == 0)
                {
                    MessageBox.Show(Strings.Instance.NoDevices, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                int idx = Math.Clamp(CmbDevices.SelectedIndex, 0, _devices.Count - 1);
                var chosen = _devices[idx];
                var (freqHz, bwHz, sys, mhz) = ReadTuneInputs();
                _autoPlayedForCurrentTune = false;
                await Task.Run(() =>
                {
                    _engine.OpenDeviceByInfo(chosen);
                    _engine.SetBlogV4Options(_settings.BlogV4VgaCode, _settings.BlogV4NotchEnabled);
                    _engine.Tune(freqHz, bwHz, sys);
                });
                TxtOsdChannel.Text = $"{mhz:0.#} MHz · {sys}";
            }
            else
            {
                StopPlayer();
                await Task.Run(() => _engine.CloseDevice());
            }
            RefreshUiTick();
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("connect_toggle", ex);
            MessageBox.Show(ex.Message, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _hwBusy = false;
            BtnConnect.IsEnabled = true;
        }
    }

    private (long FreqHz, int BwHz, DeliverySystem Sys, double Mhz) ReadTuneInputs()
    {
        string norm = (TxtFreqMhz.Text ?? "").Trim().Replace(',', '.');
        if (!double.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz) || mhz < 48 || mhz > 900)
            mhz = 538;
        int bwMhz = int.TryParse((CmbBw.SelectedItem as ComboBoxItem)?.Tag as string, out int b) ? b : 8;
        var sysStr = (CmbSys.SelectedItem as ComboBoxItem)?.Tag as string ?? "DVBT";
        var sys = Enum.TryParse<DeliverySystem>(sysStr, true, out var s) ? s : DeliverySystem.DVBT;
        return ((long)(mhz * 1_000_000.0), bwMhz * 1_000_000, sys, mhz);
    }

    private void TuneFromInputs()
    {
        var (freqHz, bwHz, sys, mhz) = ReadTuneInputs();
        _autoPlayedForCurrentTune = false;
        _engine.Tune(freqHz, bwHz, sys);
        TxtOsdChannel.Text = $"{mhz:0.#} MHz · {sys}";
    }

    private async void OnManualTune(object sender, RoutedEventArgs e)
    {
        if (_hwBusy) return;
        _hwBusy = true;
        try
        {
            StopPlayer();
            _selectedSid = 0;
            var (freqHz, bwHz, sys, mhz) = ReadTuneInputs();
            _autoPlayedForCurrentTune = false;
            ShowStandby(Strings.Instance.BufferingTitle, Strings.Instance.BufferingSub);
            await Task.Run(() => _engine.Tune(freqHz, bwHz, sys));
            TxtOsdChannel.Text = $"{mhz:0.#} MHz · {sys}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _hwBusy = false;
        }
    }

    /// <summary>
    /// Pure in-memory native playback via LiveTsPipeStream + StreamMediaInput (ZERO HTTP!).
    /// </summary>
    private void PlayNativeLive(int programSid = 0)
    {
        if (_libVlc == null || _mediaPlayer == null) return;
        ReleaseActivePlaybackResources();
        ShowStandby(Strings.Instance.BufferingTitle, Strings.Instance.BufferingSub);

        try
        {
            _activePipe = _engine.AttachNativePlayerPipe();
            _activeInput = new StreamMediaInput(_activePipe);
            _activeMedia = new Media(_libVlc, _activeInput, ":demux=ts");
            if (programSid > 0)
                _activeMedia.AddOption($":program={programSid}");
            ApplyDeinterlaceOption(_activeMedia);
            _mediaPlayer.Play(_activeMedia);
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("libvlc_native_play", ex);
            ShowStandby("Playback error", ex.Message);
        }
    }

    private void PlayLocalFile(string filePath)
    {
        if (_libVlc == null || _mediaPlayer == null) return;
        ReleaseActivePlaybackResources();
        ShowStandby(Strings.Instance.BufferingTitle, filePath);

        try
        {
            _activeMedia = new Media(_libVlc, filePath, FromType.FromPath);
            ApplyDeinterlaceOption(_activeMedia);
            _mediaPlayer.Play(_activeMedia);
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("libvlc_file_play", ex);
            ShowStandby("Playback error", ex.Message);
        }
    }

    private void ApplyDeinterlaceOption(Media media)
    {
        // Per-media HW decoding & live buffer (Bug #3 fix: instant apply without restart!)
        media.AddOption(_settings.HardwareDecoding ? ":avcodec-hw=any" : ":avcodec-hw=none");
        media.AddOption($":live-caching={Math.Clamp(_settings.BufferMs, 300, 2000)}");
        if (_settings.DeinterlaceMode != "off")
        {
            media.AddOption(":deinterlace=1");
            media.AddOption(_settings.DeinterlaceMode == "yadif2x" ? ":deinterlace-mode=yadif2x" : ":deinterlace-mode=blend");
        }
    }

    private void ApplyVideoAdjustments()
    {
        if (_mediaPlayer == null || !_isPlaying) return;
        try
        {
            bool modified = Math.Abs(_settings.Brightness - 1f) > 0.01f ||
                            Math.Abs(_settings.Contrast - 1f) > 0.01f ||
                            Math.Abs(_settings.Saturation - 1f) > 0.01f ||
                            Math.Abs(_settings.Gamma - 1f) > 0.01f;
            _mediaPlayer.SetAdjustInt(VideoAdjustOption.Enable, modified ? 1 : 0);
            if (modified)
            {
                _mediaPlayer.SetAdjustFloat(VideoAdjustOption.Brightness, _settings.Brightness);
                _mediaPlayer.SetAdjustFloat(VideoAdjustOption.Contrast, _settings.Contrast);
                _mediaPlayer.SetAdjustFloat(VideoAdjustOption.Saturation, _settings.Saturation);
                _mediaPlayer.SetAdjustFloat(VideoAdjustOption.Gamma, _settings.Gamma);
            }
        }
        catch { }
    }

    private void ApplyAudioDelay()
    {
        if (_mediaPlayer == null || !_isPlaying) return;
        try { _mediaPlayer.SetAudioDelay(_settings.AudioDelayMs * 1000L); } catch { }
    }

    private void OnVideoAdjustChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_videoTweaksInitializing || !IsLoaded) return;
        _settings.Brightness = (float)SldBright.Value;
        _settings.Contrast = (float)SldContrast.Value;
        _settings.Saturation = (float)SldSat.Value;
        _settings.Gamma = (float)SldGamma.Value;
        QueueSettingsSave();
        ApplyVideoAdjustments();
    }

    private void OnAudioDelayChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_videoTweaksInitializing || !IsLoaded) return;
        int ms = (int)Math.Round(SldAudioDelay.Value);
        _settings.AudioDelayMs = ms;
        TxtAudioDelay.Text = $"{ms} ms";
        QueueSettingsSave();
        ApplyAudioDelay();
    }

    private void OnResetVideoTweaks(object sender, RoutedEventArgs e)
    {
        _videoTweaksInitializing = true;
        SldBright.Value = 1.0; SldContrast.Value = 1.0; SldSat.Value = 1.0; SldGamma.Value = 1.0; SldAudioDelay.Value = 0;
        TxtAudioDelay.Text = "0 ms";
        _videoTweaksInitializing = false;
        _settings.Brightness = 1f; _settings.Contrast = 1f; _settings.Saturation = 1f; _settings.Gamma = 1f; _settings.AudioDelayMs = 0;
        _settings.Save();
        ApplyVideoAdjustments();
        ApplyAudioDelay();
    }

    private void ReleaseActivePlaybackResources()
    {
        var oldProof = _proofCts;
        _proofCts = null;
        try { oldProof?.Cancel(); oldProof?.Dispose(); } catch { }
        _engine.DetachNativePlayerPipe();
        var mp = _mediaPlayer;
        var med = Interlocked.Exchange(ref _activeMedia, null);
        var inp = _activeInput;
        _activeInput = null;
        _activePipe = null;
        // Wait synchronously (bounded) before returning so Play() NEVER races a fire-and-forget Stop()!
        if (mp != null || med != null || inp != null)
        {
            var swWait = Stopwatch.StartNew();
            while (Volatile.Read(ref _activeProofReads) > 0 && swWait.ElapsedMilliseconds < 250)
                Thread.Sleep(5);
            try
            {
                var stopTask = Task.Run(() =>
                {
                    try { mp?.Stop(); } catch { }
                    try { med?.Dispose(); } catch { }
                    try { inp?.Dispose(); } catch { }
                });
                stopTask.Wait(1200);
            }
            catch { }
        }
    }

    private async Task ReleaseActivePlaybackResourcesAsync()
    {
        var oldProof = _proofCts;
        _proofCts = null;
        try { oldProof?.Cancel(); oldProof?.Dispose(); } catch { }
        _engine.DetachNativePlayerPipe();
        var mp = _mediaPlayer;
        var med = Interlocked.Exchange(ref _activeMedia, null);
        var inp = _activeInput;
        _activeInput = null;
        _activePipe = null;
        if (mp != null || med != null || inp != null)
        {
            var swWait = Stopwatch.StartNew();
            while (Volatile.Read(ref _activeProofReads) > 0 && swWait.ElapsedMilliseconds < 250)
                await Task.Delay(5);
            await Task.Run(() =>
            {
                if (mp != null) { try { mp.Stop(); } catch { } }
                try { med?.Dispose(); } catch { }
                try { inp?.Dispose(); } catch { }
            });
        }
    }

    private void StopPlayer()
    {
        _isPlaying = false;
        ReleaseActivePlaybackResources();
        ShowStandby(Strings.Instance.StandbyTitle, Strings.Instance.StandbySub);
        CmbAudioTracks.Items.Clear();
        CmbSubtitles.Items.Clear();
    }

    private void ShowStandby(string title, string sub)
    {
        VlcVideoView.Visibility = Visibility.Collapsed;
        StandbyCard.Visibility = Visibility.Visible;
        TxtStandbyTitle.Text = title;
        TxtStandbySub.Text = sub;
    }

    private void PopulateTracks()
    {
        if (_mediaPlayer == null) return;
        CmbAudioTracks.Items.Clear();
        var aDescs = _mediaPlayer.AudioTrackDescription;
        if (aDescs != null)
        {
            foreach (var d in aDescs)
            {
                CmbAudioTracks.Items.Add(new TrackVm { Id = d.Id, Name = d.Name ?? $"Audio {d.Id}" });
                if (d.Id == _mediaPlayer.AudioTrack)
                    CmbAudioTracks.SelectedIndex = CmbAudioTracks.Items.Count - 1;
            }
        }

        CmbSubtitles.Items.Clear();
        var sDescs = _mediaPlayer.SpuDescription;
        if (sDescs != null)
        {
            foreach (var d in sDescs)
            {
                CmbSubtitles.Items.Add(new TrackVm { Id = d.Id, Name = d.Name ?? $"Sub {d.Id}" });
                if (d.Id == _mediaPlayer.Spu)
                    CmbSubtitles.SelectedIndex = CmbSubtitles.Items.Count - 1;
            }
        }
    }

    private void OnAudioTrackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_mediaPlayer != null && CmbAudioTracks.SelectedItem is TrackVm vm)
            _mediaPlayer.SetAudioTrack(vm.Id);
    }

    private void OnSubtitleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_mediaPlayer != null && CmbSubtitles.SelectedItem is TrackVm vm)
            _mediaPlayer.SetSpu(vm.Id);
    }

    private void OnAspectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingsInitializing || !IsLoaded) return;
        if (CmbAspect.SelectedItem is ComboBoxItem ci && ci.Tag is string tag)
        {
            _settings.AspectRatio = tag;
            _settings.Save();
            ApplyAspectRatio();
        }
    }

    private void ApplyAspectRatio()
    {
        if (_mediaPlayer == null) return;
        _mediaPlayer.AspectRatio = _settings.AspectRatio == "Default" ? null : _settings.AspectRatio;
    }

    private void OnTakeSnapshot(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer == null || !_isPlaying) return;
        string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "WinDvb");
        Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, $"WinDvb_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        _mediaPlayer.TakeSnapshot(0, path, 0, 0);
    }

    private void SchedulePlaybackProofTelemetry()
    {
        if (_telemetry == null || !_settings.TelemetryEnabled || _isClosing) return;
        var mp = _mediaPlayer;
        var media = _activeMedia;
        if (mp == null || media == null) return;

        var oldCts = _proofCts;
        _proofCts = new CancellationTokenSource();
        try { oldCts?.Cancel(); oldCts?.Dispose(); } catch { }
        var ct = _proofCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(8000, ct);
                if (ct.IsCancellationRequested || _isClosing || !_isPlaying)
                    return;
                Interlocked.Increment(ref _activeProofReads);
                try
                {
                    if (ct.IsCancellationRequested || _isClosing || !ReferenceEquals(mp, Volatile.Read(ref _mediaPlayer)) || !ReferenceEquals(media, Volatile.Read(ref _activeMedia)))
                        return;

                    var stats = media.Statistics;
                    uint w = 0, h = 0;
                    if (!mp.Size(0, ref w, ref h) || w == 0 || h == 0)
                    {
                        var tracks = media.Tracks;
                        if (tracks != null)
                        {
                            int vTrackId = mp.VideoTrack;
                            MediaTrack? chosen = null;
                            foreach (var tr in tracks)
                            {
                                if (tr.TrackType != TrackType.Video) continue;
                                if (tr.Data.Video.Width == 0 || tr.Data.Video.Height == 0) continue;
                                if (tr.Id == vTrackId) { chosen = tr; break; }
                                chosen ??= tr;
                            }
                            if (chosen.HasValue)
                            {
                                w = chosen.Value.Data.Video.Width;
                                h = chosen.Value.Data.Video.Height;
                            }
                        }
                    }
                    var snap = _engine.GetStatusSnapshot();
                    _telemetry.RecordPlaybackProof(
                        snap.FreqHz, _selectedSid > 0 ? _selectedSid : snap.ActiveSid,
                        mp.IsPlaying, (int)w, (int)h,
                        stats.DecodedVideo, stats.DisplayedPictures, stats.LostPictures,
                        stats.DecodedAudio, stats.DemuxBitrate, snap.DriverFamily);
                }
                finally
                {
                    Interlocked.Decrement(ref _activeProofReads);
                }
            }
            catch { }
        }, ct);
    }

    private void OnPlayLiveClick(object sender, RoutedEventArgs e) => PlayNativeLive(_selectedSid);
    private void OnStopPlayerClick(object sender, RoutedEventArgs e) => StopPlayer();

    private void OnToggleMute(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer == null) return;
        _mediaPlayer.Mute = !_mediaPlayer.Mute;
        BtnMute.Content = _mediaPlayer.Mute ? "🔇" : "🔊";
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int v = (int)Math.Clamp(e.NewValue, 0, 100);
        if (_mediaPlayer != null) _mediaPlayer.Volume = v;
        if (!_settingsInitializing)
        {
            _settings.Volume = v;
            QueueSettingsSave();
        }
    }

    private void OnToggleRecord(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_isRecording)
            {
                _lastRecordingFile = _engine.StartRecording(_selectedSid);
                ShowToast(_selectedSid > 0 ? "Recording active channel (SPTS)" : "Recording full mux");
            }
            else
            {
                string finishedFile = _lastRecordingFile;
                _engine.StopRecording();
                ReloadRecordings();
                RunPostRecordHook(finishedFile);
            }
            RefreshUiTick();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RunPostRecordHook(string tsFile)
    {
        string script = (_settings.PostRecordScriptPath ?? "").Trim();
        if (string.IsNullOrEmpty(script) || string.IsNullOrEmpty(tsFile)) return;
        try
        {
            string cmd = script.Contains("{file}") ? script.Replace("{file}", $"\"{tsFile}\"") : $"{script} \"{tsFile}\"";
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c {cmd}") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("post_record_hook", ex);
        }
    }

    private void OnOpenExternalVlc(object sender, RoutedEventArgs e)
    {
        // Auto-start optional LAN HTTP server only when user explicitly clicks External VLC
        if (!_engine.IsLanServerRunning)
        {
            _engine.StartLanServer(_settings.LanServerPort);
            ChkLanServer.IsChecked = true;
            TxtStreamUrl.Text = _engine.GetCurrentStreamUrl(_selectedSid);
        }
        string url = _engine.GetCurrentStreamUrl(_selectedSid);
        string[] candidates =
        [
            @"C:\Program Files\VideoLAN\VLC\vlc.exe",
            @"C:\Program Files (x86)\VideoLAN\VLC\vlc.exe"
        ];
        string? vlc = candidates.FirstOrDefault(File.Exists);
        try
        {
            if (vlc != null)
                Process.Start(new ProcessStartInfo(vlc, url) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo($"{_engine.BaseUrl}playlist.m3u") { UseShellExecute = true });
        }
        catch { }
    }

    private void ShowToast(string message, int durationMs = 2800)
    {
        if (_isClosing) return;
        TxtToast.Text = message;
        ToastPill.Visibility = Visibility.Visible;
        _toastTimer ??= new DispatcherTimer();
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
        _toastTimer.Tick -= OnToastTick;
        _toastTimer.Tick += OnToastTick;
        _toastTimer.Start();
    }

    private void OnToastTick(object? sender, EventArgs e)
    {
        _toastTimer?.Stop();
        ToastPill.Visibility = Visibility.Collapsed;
    }

    private void OnToggleCmdBar(object sender, RoutedEventArgs e)
    {
        if (CmdBarBox.Visibility == Visibility.Visible)
        {
            CmdBarBox.Visibility = Visibility.Collapsed;
            return;
        }
        CmdBarBox.Visibility = Visibility.Visible;
        TxtCmdBar.Clear();
        TxtCmdBar.Focus();
    }

    private void OnCmdBarLostFocus(object sender, RoutedEventArgs e)
    {
        CmdBarBox.Visibility = Visibility.Collapsed;
    }

    private void OnCmdBarKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CmdBarBox.Visibility = Visibility.Collapsed;
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        string raw = (TxtCmdBar.Text ?? "").Trim();
        CmdBarBox.Visibility = Visibility.Collapsed;
        if (string.IsNullOrEmpty(raw)) return;

        string lower = raw.ToLowerInvariant();
        if (lower is "rec" or "record") { OnToggleRecord(sender, e); return; }
        if (lower is "snap" or "shot") { OnTakeSnapshot(sender, e); return; }
        if (lower is "scan") { NavScanBtn.IsChecked = true; return; }
        if (lower is "live" or "tv") { NavLiveBtn.IsChecked = true; return; }
        if (lower is "radio" or "fm" or "dab") { NavRadioBtn.IsChecked = true; return; }
        if (lower is "analog") { NavAnalogBtn.IsChecked = true; return; }
        if (lower is "dvr") { NavDvrBtn.IsChecked = true; return; }
        if (lower is "signal" or "rf") { NavSignalBtn.IsChecked = true; return; }
        if (lower is "lab") { NavLabBtn.IsChecked = true; return; }
        if (lower is "settings" or "cfg") { NavSettingsBtn.IsChecked = true; return; }
        if (lower is "hw" or "driver") { OnOpenZadig(sender, e); return; }

        if (double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double freqMhz))
        {
            if (freqMhz is >= 64.0 and <= 108.0)
            {
                NavRadioBtn.IsChecked = true;
                RbRadioFm.IsChecked = true;
                TuneFmFrequency(Math.Round(freqMhz, 1));
                ShowToast($"FM → {freqMhz:F1} MHz");
                return;
            }
            if (freqMhz is >= 170.0 and <= 900.0)
            {
                NavLiveBtn.IsChecked = true;
                TxtFreqMhz.Text = freqMhz.ToString("0.#", CultureInfo.InvariantCulture);
                OnManualTune(sender, e);
                ShowToast($"DVB-T → {freqMhz:0.#} MHz");
                return;
            }
        }

        var match = _allChannels.FirstOrDefault(c => c.Name.Contains(raw, StringComparison.OrdinalIgnoreCase));
        if (match != null)
        {
            NavLiveBtn.IsChecked = true;
            _ = TuneAndPlayChannelAsync(new ChannelRowVm { Channel = match });
            ShowToast($"→ {match.Name}");
        }
        else
        {
            ShowToast($"No match: {raw}");
        }
    }

    private void OnToggleFullscreen(object sender, RoutedEventArgs e)
    {
        if (!_isFullscreen)
        {
            if (ViewLive.Visibility != Visibility.Visible && ViewAnalog.Visibility != Visibility.Visible)
                return;
            _prevWinState = WindowState;
            _prevWinStyle = WindowStyle;
            TopBar.Visibility = Visibility.Collapsed;
            NavRail.Visibility = Visibility.Collapsed;
            GuideDrawer.Visibility = Visibility.Collapsed;
            TopBarRow.Height = new GridLength(0);
            NavRailCol.Width = new GridLength(0);
            GuideCol.Width = new GridLength(0);
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            _isFullscreen = true;
        }
        else
        {
            WindowStyle = _prevWinStyle;
            WindowState = _prevWinState;
            TopBar.Visibility = Visibility.Visible;
            NavRail.Visibility = Visibility.Visible;
            GuideDrawer.Visibility = _guideCollapsed ? Visibility.Collapsed : Visibility.Visible;
            TopBarRow.Height = new GridLength(58);
            NavRailCol.Width = new GridLength(78);
            GuideCol.Width = new GridLength(_guideCollapsed ? 0 : 320);
            _isFullscreen = false;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.K)
        {
            OnToggleCmdBar(sender, e);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            NavLiveBtn.IsChecked = true;
            TxtChSearch.Focus();
            TxtChSearch.SelectAll();
            e.Handled = true;
            return;
        }
        if (Keyboard.FocusedElement is TextBox) return;

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.D1: NavLiveBtn.IsChecked = true; e.Handled = true; return;
                case Key.D2: NavRadioBtn.IsChecked = true; e.Handled = true; return;
                case Key.D3: NavAnalogBtn.IsChecked = true; e.Handled = true; return;
                case Key.D4: NavScanBtn.IsChecked = true; e.Handled = true; return;
                case Key.D5: NavDvrBtn.IsChecked = true; e.Handled = true; return;
                case Key.D6: NavSignalBtn.IsChecked = true; e.Handled = true; return;
                case Key.D7: NavLabBtn.IsChecked = true; e.Handled = true; return;
                case Key.D8: NavSettingsBtn.IsChecked = true; e.Handled = true; return;
            }
        }

        switch (e.Key)
        {
            case Key.F:
            case Key.F11: OnToggleFullscreen(sender, e); e.Handled = true; break;
            case Key.Escape: if (_isFullscreen) { OnToggleFullscreen(sender, e); e.Handled = true; } break;
            case Key.G:
                if (ViewLive.Visibility == Visibility.Visible && !_isFullscreen)
                {
                    _guideCollapsed = !_guideCollapsed;
                    GuideDrawer.Visibility = _guideCollapsed ? Visibility.Collapsed : Visibility.Visible;
                    GuideCol.Width = new GridLength(_guideCollapsed ? 0 : 320);
                    e.Handled = true;
                }
                break;
            case Key.Back:
                if (ViewLive.Visibility == Visibility.Visible && _previousChannelVm != null)
                {
                    _ = TuneAndPlayChannelAsync(_previousChannelVm);
                    e.Handled = true;
                }
                break;
            case Key.OemPlus:
            case Key.Add:
                SldVolume.Value = Math.Min(100, SldVolume.Value + 5);
                e.Handled = true;
                break;
            case Key.OemMinus:
            case Key.Subtract:
                SldVolume.Value = Math.Max(0, SldVolume.Value - 5);
                e.Handled = true;
                break;
            case Key.Space:
                if (ViewLive.Visibility == Visibility.Visible &&
                    Keyboard.FocusedElement is not ButtonBase and not ComboBox and not Slider)
                {
                    if (_isPlaying) StopPlayer(); else OnPlayLiveClick(sender, e);
                    e.Handled = true;
                }
                break;
            case Key.M:
                if (ViewLive.Visibility == Visibility.Visible) { OnToggleMute(sender, e); e.Handled = true; }
                break;
            case Key.S:
                if (ViewLive.Visibility == Visibility.Visible) { OnTakeSnapshot(sender, e); e.Handled = true; }
                break;
            case Key.R:
                if (ViewLive.Visibility == Visibility.Visible) { OnToggleRecord(sender, e); e.Handled = true; }
                break;
            case Key.PageUp:
                if (ViewLive.Visibility == Visibility.Visible) { ZapChannel(-1); e.Handled = true; }
                break;
            case Key.PageDown:
                if (ViewLive.Visibility == Visibility.Visible) { ZapChannel(1); e.Handled = true; }
                break;
        }
    }

    private void ZapChannel(int delta)
    {
        if (LstChannels.Items.Count == 0) return;
        int idx = LstChannels.SelectedIndex + delta;
        if (idx < 0) idx = LstChannels.Items.Count - 1;
        if (idx >= LstChannels.Items.Count) idx = 0;
        LstChannels.SelectedIndex = idx;
        LstChannels.ScrollIntoView(LstChannels.SelectedItem);
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is not string tag) return;
        ViewLive.Visibility = tag == "live" ? Visibility.Visible : Visibility.Collapsed;
        ViewRadio.Visibility = tag == "radio" ? Visibility.Visible : Visibility.Collapsed;
        ViewAnalog.Visibility = tag == "analog" ? Visibility.Visible : Visibility.Collapsed;
        ViewScan.Visibility = tag == "scan" ? Visibility.Visible : Visibility.Collapsed;
        ViewDvr.Visibility = tag == "dvr" ? Visibility.Visible : Visibility.Collapsed;
        ViewSignal.Visibility = tag == "signal" ? Visibility.Visible : Visibility.Collapsed;
        ViewLab.Visibility = tag == "lab" ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;

        if (_isFullscreen && tag != "live" && tag != "analog")
            OnToggleFullscreen(sender, e);
        if (tag == "live" || tag == "radio" || tag == "scan") StopDirectShowCapture();
        if (tag == "radio") InitRadioTabUi();
        if (tag == "analog") InitAnalogTabUi();
        if (tag == "dvr") ReloadRecordings();
        if (tag == "settings") TxtPendingEvents.Text = (_telemetry?.GetPendingCount() ?? 0).ToString();
    }

    private void OnQuickGoScan(object sender, RoutedEventArgs e) => NavScanBtn.IsChecked = true;

    // Channel Guide (Bug D fix: only rebind ListBox when signature changes!)
    private void ReloadChannels(bool force = false)
    {
        var list = _engine.GetSavedChannels();
        string sig = $"{list.Count}:{string.Join(",", list.Select(c => $"{c.ServiceId}:{c.FrequencyHz}:{(c.Favorite ? 1 : 0)}"))}";
        if (!force && sig == _lastChannelsSignature) return;
        _lastChannelsSignature = sig;
        _allChannels = list;
        RenderFilteredChannels();
    }

    private void RenderFilteredChannels()
    {
        string q = (TxtChSearch.Text ?? "").Trim().ToLowerInvariant();
        var filtered = _allChannels.Where(c =>
        {
            if (_chFilter == "fav" && !c.Favorite) return false;
            if (_chFilter == "tv" && string.Equals(c.Group, "Radio", StringComparison.OrdinalIgnoreCase)) return false;
            if (_chFilter == "radio" && !string.Equals(c.Group, "Radio", StringComparison.OrdinalIgnoreCase)) return false;
            if (q.Length > 0 &&
                !c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !c.Provider.Contains(q, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        })
        .Select(c => new ChannelRowVm { Channel = c })
        .ToList();

        LstChannels.ItemsSource = filtered;
        TxtNoChannels.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnChannelSearchChanged(object sender, TextChangedEventArgs e) => RenderFilteredChannels();

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is not string tag) return;
        _chFilter = tag;
        RenderFilteredChannels();
    }

    private async void OnChannelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstChannels.SelectedItem is not ChannelRowVm vm) return;
        await TuneAndPlayChannelAsync(vm);
    }

    private async void OnChannelDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LstChannels.SelectedItem is not ChannelRowVm vm) return;
        await TuneAndPlayChannelAsync(vm);
    }

    private async Task TuneAndPlayChannelAsync(ChannelRowVm vm)
    {
        if (_hwBusy)
        {
            _pendingZapVm = vm; // latest-wins queue: never drop rapid PageUp/PageDown!
            return;
        }
        _pendingZapVm = null;
        if (_currentChannelVm != null &&
            (_currentChannelVm.Channel.ServiceId != vm.Channel.ServiceId ||
             _currentChannelVm.Channel.FrequencyHz != vm.Channel.FrequencyHz))
        {
            _previousChannelVm = _currentChannelVm;
        }
        _currentChannelVm = vm;
        var ch = vm.Channel;
        _selectedSid = ch.ServiceId;
        TxtFreqMhz.Text = (ch.FrequencyHz / 1_000_000L).ToString(CultureInfo.InvariantCulture);
        TxtOsdChannel.Text = vm.Name;
        if (_engine.IsLanServerRunning)
            TxtStreamUrl.Text = _engine.GetCurrentStreamUrl(_selectedSid);

        _hwBusy = true;
        try
        {
            _autoPlayedForCurrentTune = true;
            var sys = Enum.TryParse<DeliverySystem>(ch.DeliverySystem, true, out var s) ? s : DeliverySystem.DVBT;
            ShowStandby(Strings.Instance.BufferingTitle, Strings.Instance.BufferingSub);
            await ReleaseActivePlaybackResourcesAsync();
            await Task.Run(() => _engine.Tune(ch.FrequencyHz, ch.BandwidthHz, sys));
            if (!_isClosing) PlayNativeLive(ch.ServiceId);
        }
        catch (Exception ex)
        {
            ShowStandby(vm.Name, ex.Message);
        }
        finally
        {
            _hwBusy = false;
            var next = _pendingZapVm;
            _pendingZapVm = null;
            if (next != null && !_isClosing)
                await TuneAndPlayChannelAsync(next);
        }
    }

    private void OnToggleFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ChannelRowVm vm)
        {
            _engine.ToggleFavorite(vm.Channel.ServiceId, vm.Channel.FrequencyHz);
            ReloadChannels(force: true);
            e.Handled = true;
        }
    }

    private void OnExportM3u(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "M3U Playlist (*.m3u)|*.m3u", FileName = "WinDvb.m3u" };
        if (dlg.ShowDialog() != true) return;
        var lines = new List<string> { "#EXTM3U" };
        foreach (var ch in _engine.GetSavedChannels())
        {
            lines.Add($"#EXTINF:-1 group-title=\"{ch.Group}\",{ch.Name}");
            lines.Add($"{_engine.BaseUrl}stream.ts?freq={ch.FrequencyHz / 1_000_000L}&sid={ch.ServiceId}");
        }
        File.WriteAllLines(dlg.FileName, lines);
    }

    // Experimental RF Lab: UHF Spectrum Sweep
    private async void OnSweepSpectrum(object sender, RoutedEventArgs e)
    {
        if (_hwBusy || _isClosing) return;
        _sweepCts?.Cancel();
        _sweepCts?.Dispose();
        _sweepCts = new CancellationTokenSource();
        _hwBusy = true;
        _spectrumPoints.Clear();
        SpectrumCanvas.Children.Clear();
        BtnSweep.IsEnabled = false;
        TxtSweepStatus.Text = "Sweeping Ch 21–60...";

        var progress = new Progress<SpectrumPoint>(pt =>
        {
            if (_isClosing) return;
            _spectrumPoints.Add(pt);
            TxtSweepStatus.Text = $"Ch {pt.Channel} ({pt.FreqMhz:0} MHz) · {(pt.HasLock ? $"LOCK {pt.SnrDb:F1} dB" : $"RF {pt.RfStrengthPct}%")}";
            DrawSpectrumBars();
        });

        try
        {
            await _engine.RunUhfSpectrumSweepAsync(21, 60, progress, _sweepCts.Token);
            if (!_isClosing)
                TxtSweepStatus.Text = $"Done · {_spectrumPoints.Count(p => p.HasLock)} locked mux(es)";
        }
        catch (OperationCanceledException) { if (!_isClosing) TxtSweepStatus.Text = "Sweep stopped"; }
        catch (Exception ex) { if (!_isClosing) TxtSweepStatus.Text = ex.Message; }
        finally { _hwBusy = false; if (!_isClosing) BtnSweep.IsEnabled = true; }
    }

    private void OnStopSweep(object sender, RoutedEventArgs e) => _sweepCts?.Cancel();

    private void DrawSpectrumBars()
    {
        SpectrumCanvas.Children.Clear();
        double w = Math.Max(300, SpectrumCanvas.ActualWidth > 0 ? SpectrumCanvas.ActualWidth : 880);
        double h = 142;
        int slots = 40;
        double barW = Math.Max(6, (w / slots) - 3);

        for (int i = 0; i < _spectrumPoints.Count; i++)
        {
            var pt = _spectrumPoints[i];
            double x = i * (w / slots);
            double bh = Math.Max(6, (pt.RfStrengthPct / 100.0) * (h - 24));
            var rect = new Rectangle
            {
                Width = barW,
                Height = bh,
                RadiusX = 3, RadiusY = 3,
                Cursor = Cursors.Hand,
                Fill = pt.HasLock
                    ? new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81))
                    : new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
                ToolTip = $"Ch {pt.Channel} ({pt.FreqMhz:0} MHz)\nRF: {pt.RfStrengthPct}% · SNR: {pt.SnrDb:F1} dB · FSM: {pt.FsmStage}",
                Tag = pt.FreqHz
            };
            rect.MouseLeftButtonDown += (s, _) =>
            {
                if (s is Rectangle r && r.Tag is long fHz)
                {
                    TxtFreqMhz.Text = (fHz / 1_000_000L).ToString(CultureInfo.InvariantCulture);
                    NavLiveBtn.IsChecked = true;
                    OnManualTune(r, new RoutedEventArgs());
                }
            };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, h - 18 - bh);
            SpectrumCanvas.Children.Add(rect);

            if (i % 5 == 0)
            {
                var lbl = new TextBlock { Text = pt.Channel.ToString(), FontSize = 10, Foreground = (Brush)FindResource("TextMuted") };
                Canvas.SetLeft(lbl, x);
                Canvas.SetTop(lbl, h - 15);
                SpectrumCanvas.Children.Add(lbl);
            }
        }
    }

    // Optional LAN HTTP Server
    private void OnLanServerToggled(object sender, RoutedEventArgs e)
    {
        if (_settingsInitializing || !IsLoaded) return;
        bool on = ChkLanServer.IsChecked == true;
        _settings.LanServerEnabled = on;
        _settings.Save();
        if (on)
        {
            try
            {
                _engine.StartLanServer(_settings.LanServerPort);
                TxtStreamUrl.Text = _engine.GetCurrentStreamUrl(_selectedSid);
            }
            catch (Exception ex) { TxtStreamUrl.Text = ex.Message; }
        }
        else
        {
            _engine.StopLanServer();
            TxtStreamUrl.Text = "LAN HTTP server stopped (pure native RAM mode)";
        }
    }

    // Plugins / Channel Packs / Post-Record Hook
    private static string GetPluginsDir() =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinDvb", "plugins");

    private void OnImportChannelPack(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "WinDvb Channel Pack (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            int added = _engine.ImportChannelPack(dlg.FileName);
            ReloadChannels(force: true);
            MessageBox.Show($"Imported {added} new channel(s).", "WinDvb", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnOpenPluginsFolder(object sender, RoutedEventArgs e)
    {
        string dir = GetPluginsDir();
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }

    private void OnPostRecScriptChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingsInitializing || !IsLoaded) return;
        _settings.PostRecordScriptPath = TxtPostRecScript.Text;
        _settings.Save();
    }

    private void OnBrowsePostRecScript(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Scripts & Executables (*.bat;*.cmd;*.ps1;*.exe)|*.bat;*.cmd;*.ps1;*.exe|All Files (*.*)|*.*" };
        if (dlg.ShowDialog() == true)
            TxtPostRecScript.Text = dlg.FileName;
    }

    // Scan
    private void OnScanRegionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tag)
            _scanRegion = tag;
    }

    private void OnStartScan(object sender, RoutedEventArgs e)
    {
        if (string.Equals(_scanRegion, "isdbt", StringComparison.OrdinalIgnoreCase))
        {
            NavRadioBtn.IsChecked = true;
            RbRadioIsdbt.IsChecked = true;
            InitRadioTabUi();
            OnIsdbtScanClick(sender, e);
            return;
        }
        try
        {
            _engine.StartRegionScan(_scanRegion);
            TxtScanStatus.Text = $"Scanning ({_scanRegion.ToUpperInvariant()})...";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnStopScan(object sender, RoutedEventArgs e) => _engine.StopScan();

    private void OnClearChannels(object sender, RoutedEventArgs e)
    {
        if (_allChannels.Count == 0) return;
        if (MessageBox.Show("Clear all saved channels?", "WinDvb", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _engine.ClearChannels();
        ReloadChannels(force: true);
    }

    // DVR Recordings
    private void ReloadRecordings()
    {
        var items = _engine.GetRecordings();
        IcRecordings.ItemsSource = items;
        EmptyDvrCard.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRefreshDvr(object sender, RoutedEventArgs e) => ReloadRecordings();
    private void OnOpenDvrFolder(object sender, RoutedEventArgs e) => _engine.OpenRecordingsFolder();

    private void OnPlayRecordingInApp(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string path && File.Exists(path))
        {
            NavLiveBtn.IsChecked = true;
            TxtOsdChannel.Text = System.IO.Path.GetFileName(path);
            PlayLocalFile(path);
        }
    }

    private void OnDeleteRecording(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string file)
        {
            if (MessageBox.Show($"Delete recording '{file}'?", "WinDvb", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            _engine.DeleteRecording(file);
            ReloadRecordings();
        }
    }

    // Settings, Language, Updates, Telemetry
    private void OnSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_settingsInitializing || !IsLoaded) return;
        if (CmbSetLang.SelectedItem is ComboBoxItem li && li.Tag is string l)
        {
            string norm = AppSettings.NormalizeLanguage(l);
            _settings.Language = norm;
            Strings.Instance.Language = norm;
            if (_devices.Count == 0)
            {
                CmbDevices.Items.Clear();
                CmbDevices.Items.Add(Strings.Instance.NoDevices);
                CmbDevices.SelectedIndex = 0;
            }
        }
        if (CmbSetRegion.SelectedItem is ComboBoxItem ri && ri.Tag is string r)
        {
            _settings.DefaultRegion = r;
            _scanRegion = r;
            foreach (var child in RegionGrid.Children)
            {
                if (child is RadioButton rb && string.Equals(rb.Tag as string, r, StringComparison.OrdinalIgnoreCase))
                    rb.IsChecked = true;
            }
        }
        if (CmbDeint.SelectedItem is ComboBoxItem di && di.Tag is string d)
            _settings.DeinterlaceMode = d;

        _settings.HardwareDecoding = ChkHwDecode.IsChecked == true;
        _settings.BufferMs = (int)Math.Clamp(SldBufferMs.Value, 300, 2000);
        TxtBufferMs.Text = $"{_settings.BufferMs} ms";
        TxtHwBadge.Text = _settings.HardwareDecoding ? "HW ON" : "SW";
        _settings.TelemetryEnabled = ChkTelemetry.IsChecked == true;
        if (sender is Slider) QueueSettingsSave(); else _settings.Save();
        TxtPendingEvents.Text = (_telemetry?.GetPendingCount() ?? 0).ToString();
    }

    private void OnBlogV4OptionsChanged(object sender, RoutedEventArgs e)
    {
        if (_settingsInitializing || !IsLoaded) return;
        int vga = (int)Math.Clamp(SldVga.Value, 4, 15);
        bool notch = ChkNotch.IsChecked == true;
        TxtVgaHex.Text = $"0x{vga:X2}";
        _settings.BlogV4VgaCode = vga;
        _settings.BlogV4NotchEnabled = notch;
        if (sender is Slider) QueueSettingsSave(); else _settings.Save();
        _engine.SetBlogV4Options(vga, notch);
    }

    private void OnOpenWizard(object sender, RoutedEventArgs e)
    {
        var wiz = new OnboardingWindow(_settings, _telemetry) { Owner = this };
        if (wiz.ShowDialog() == true)
            InitSettingsControls();
    }

    private void OnOpenZadig(object sender, RoutedEventArgs e)
    {
        var win = new DriverInstallWindow { Owner = this };
        win.ShowDialog();
        RefreshDevices();
        if (ViewAnalog.Visibility == Visibility.Visible)
            UpdateAnalogDriverBanner();
    }

    private void OnCopyStreamUrl(object sender, RoutedEventArgs e)
    {
        if (_engine.IsLanServerRunning)
            Clipboard.SetText(TxtStreamUrl.Text);
    }

    private void OnOpenTelemetryQueue(object sender, RoutedEventArgs e)
    {
        if (_telemetry == null) return;
        string path = _telemetry.GetQueuePath();
        string dir = System.IO.Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }

    private async Task CheckUpdatesSilentlyAsync()
    {
        try
        {
            var info = await _updater.CheckForUpdateAsync(WinDvbEngine.CurrentVersion);
            if (info == null || _isClosing) return;
            _ = Dispatcher.BeginInvoke(() => { if (!_isClosing) ApplyUpdateInfo(info, silent: true); });
        }
        catch { }
    }

    private async void OnCheckUpdatesNow(object sender, RoutedEventArgs e)
    {
        try
        {
            TxtUpdateStatus.Text = Strings.Instance.CheckingUpdates;
            var info = await _updater.CheckForUpdateAsync(WinDvbEngine.CurrentVersion);
            if (_isClosing) return;
            if (info == null)
            {
                TxtUpdateStatus.Text = Strings.Instance.UpdateCheckFailed;
                return;
            }
            ApplyUpdateInfo(info, silent: false);
        }
        catch (Exception ex)
        {
            if (!_isClosing) TxtUpdateStatus.Text = ex.Message;
        }
    }

    private void ApplyUpdateInfo(UpdateInfo info, bool silent)
    {
        _pendingUpdate = info;
        if (info.IsUpdateAvailable)
        {
            TxtUpdatePill.Text = $"v{info.LatestVersion}";
            BtnUpdatePill.Visibility = Visibility.Visible;
            BtnInstallUpdate.Visibility = Visibility.Visible;
            TxtUpdateStatus.Text = string.Format(Strings.Instance.UpdateAvailableFmt, info.LatestVersion);

            if (!silent || UpdateService.ShouldShowUpdatePopup(info, _settings.DismissedUpdateVersion))
                ShowUpdateDialog(info);
        }
        else if (!silent)
        {
            TxtUpdateStatus.Text = string.Format(Strings.Instance.UpToDateFmt, WinDvbEngine.CurrentVersion);
        }
    }

    private void OnUpdatePillClick(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate != null && _pendingUpdate.IsUpdateAvailable)
            ShowUpdateDialog(_pendingUpdate);
    }

    private void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate != null && _pendingUpdate.IsUpdateAvailable)
            ShowUpdateDialog(_pendingUpdate);
    }

    private void ShowUpdateDialog(UpdateInfo info)
    {
        if (_updateDialogOpen) return;
        _updateDialogOpen = true;
        try
        {
            var dlg = new UpdateDialogWindow(_updater, info) { Owner = this };
            dlg.ShowDialog();
            if (dlg.UpdateLaunched)
            {
                Close();
            }
            else if (dlg.DismissedThisVersion)
            {
                _settings.DismissedUpdateVersion = info.LatestVersion;
                _settings.Save();
            }
        }
        finally
        {
            _updateDialogOpen = false;
        }
    }

    private void RefreshUiTick()
    {
        var s = _engine.GetStatusSnapshot();
        _isOpen = s.Open;
        _isRecording = s.Recording;

        TopStatusDot.Fill = s.Open ? BrushGreen : BrushSlate;
        BtnConnect.Content = s.Open ? Strings.Instance.Disconnect : Strings.Instance.Connect;
        BtnConnect.Style = (Style)FindResource(s.Open ? "DangerButton" : "PrimaryButton");
        BadgeBlogV4.Visibility = s.IsBlogV4 ? Visibility.Visible : Visibility.Collapsed;

        // Track SNR history cheaply even when Signal view is hidden
        _snrHistory.Add(s.SnrDb);
        if (_snrHistory.Count > 60) _snrHistory.RemoveAt(0);

        if (ViewLive.Visibility == Visibility.Visible)
        {
            LiveDot.Fill = s.HasLock ? BrushGreen : (s.Open ? BrushAmber : BrushSlate);
            TxtOsdFreq.Text = s.Open ? $"{s.FreqHz / 1_000_000.0:0.#} MHz · {s.DeliverySystem}" : Strings.Instance.LiveStandbyLabel;
            TxtOsdSnr.Text = $"{s.SnrDb:F1} dB";
            TxtOsdRate.Text = $"{s.BitrateMbps:F1} Mbps";
            TxtClock.Text = DateTime.Now.ToString("HH:mm");
            TxtNowPlaying.Text = !string.IsNullOrEmpty(s.NowPlayingTitle) ? $"• {s.NowPlayingTitle}" : "";
            BtnRecord.Content = s.Recording ? $"■ {s.RecordingSec}s ({s.RecordingMb:F1} MB)" : Strings.Instance.Record;
            BtnRecord.Style = (Style)FindResource(s.Recording ? "DangerButton" : "DarkButton");

            if (s.HasLock && s.VideoPid > 0 && !_isPlaying && !_autoPlayedForCurrentTune)
            {
                _autoPlayedForCurrentTune = true;
                if (_selectedSid == 0) _selectedSid = s.ActiveSid;
                PlayNativeLive(_selectedSid);
            }
        }

        if (ViewSettings.Visibility == Visibility.Visible)
        {
            CardBlogV4.Visibility = s.IsBlogV4 ? Visibility.Visible : Visibility.Collapsed;
            TxtDebugInfo.Text = s.Open ? s.DebugInfo : "—";
        }

        if (ViewSignal.Visibility == Visibility.Visible)
        {
            TxtAdvice.Text = Strings.Instance.FormatAdvice(s.AdviceCode, s.SnrDb, s.Ber, s.FreqHz, s.QuarterWaveCm);
            TxtRfPct.Text = $"{s.RfStrengthPct}%";
            PbRf.Value = s.RfStrengthPct;
            TxtSnrBar.Text = $"{s.SnrDb:F1} dB";
            PbSnr.Value = Math.Clamp(s.SnrDb, 0, 32);
            TxtDipoleQ.Text = $"{s.QuarterWaveCm:F1} cm";
            TxtDipoleFull.Text = $"{s.QuarterWaveCm * 2:F1} cm";

            SetLed(DotPll, LedPll, s.PllLocked);
            SetLed(DotSig, LedSig, s.HasSignal);
            SetLed(DotCar, LedCar, s.HasCarrier);
            SetLed(DotVit, LedVit, s.HasViterbi);
            SetLed(DotLock, LedLock, s.HasLock);

            MSnr.Text = $"{s.SnrDb:F1} dB";
            MBer.Text = s.Open ? s.Ber.ToString() : "—";
            MRate.Text = $"{s.BitrateMbps:F2} Mbps";
            MAgc.Text = s.Open ? $"{s.Dagc} / {s.IfAgc}" : "—";
            MTps.Text = s.HasCarrier ? $"{s.Constellation} {s.FftMode} {s.CodeRate}" : "—";
            MPkts.Text = s.ValidTsPackets.ToString("N0");

            var pts = new PointCollection(60);
            double w = Math.Max(100, SnrScopeCanvas.ActualWidth > 0 ? SnrScopeCanvas.ActualWidth : 880);
            double h = 130;
            for (int i = 0; i < _snrHistory.Count; i++)
            {
                double x = (i / 59.0) * w;
                double y = h - (Math.Clamp(_snrHistory[i], 0, 32) / 32.0) * (h - 10) - 5;
                pts.Add(new Point(x, y));
            }
            SnrLine.Points = pts;
        }

        if (ViewLab.Visibility == Visibility.Visible)
            LvPids.ItemsSource = _engine.GetPidStats();

        if (ViewScan.Visibility == Visibility.Visible)
        {
            PbScan.Value = s.ScanPct;
            TxtScanPct.Text = $"{s.ScanPct}%";
            if (!string.IsNullOrEmpty(s.ScanText))
                TxtScanStatus.Text = s.ScanText;

            var activeDev = _engine.GetActiveDevice();
            bool supportsT2 = activeDev == null || activeDev.SupportedSystems.Contains(DeliverySystem.DVBT2);
            bool supportsC = activeDev == null || activeDev.SupportedSystems.Contains(DeliverySystem.DVBC);
            RbScanDe.Opacity = supportsT2 ? 1.0 : 0.55;
            RbScanDvbc.Opacity = supportsC ? 1.0 : 0.55;
            if (activeDev == null)
            {
                TxtScanCapNote.Text = Strings.Instance.ExperimentalNote;
            }
            else if (!supportsT2 || !supportsC)
            {
                TxtScanCapNote.Text = string.Format(Strings.Instance.ScanCapRtlOnlyFmt, activeDev.DeviceName);
            }
            else
            {
                TxtScanCapNote.Text = string.Format(Strings.Instance.ScanCapAllFmt, activeDev.DeviceName, string.Join(" / ", activeDev.SupportedSystems));
            }
        }

        if (ViewRadio.Visibility == Visibility.Visible)
            RefreshRadioUiTick();

        if (ViewAnalog.Visibility == Visibility.Visible)
            RefreshAnalogUiTick();

        if (s.LiveServices.Count > 0)
            ReloadChannels();
    }

    private static void SetLed(Ellipse dot, Border box, bool on)
    {
        dot.Fill = on ? BrushGreen : BrushSlate;
        box.BorderBrush = on ? BrushGreen : BrushBorderDim;
        box.Background = on ? BrushGreenBg : BrushLedOffBg;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _isClosing = true;
        FlushSettingsSave();
        _fmTuneDebounce?.Stop();
        _toastTimer?.Stop();
        var oldSweep = _sweepCts; _sweepCts = null;
        try { oldSweep?.Cancel(); oldSweep?.Dispose(); } catch { }
        var oldProof = _proofCts; _proofCts = null;
        try { oldProof?.Cancel(); oldProof?.Dispose(); } catch { }
        _uiTimer.Stop();
        CleanupAnalogTab();
        _engine.DetachNativePlayerPipe();

        var mp = Interlocked.Exchange(ref _mediaPlayer, null);
        var med = Interlocked.Exchange(ref _activeMedia, null);
        var inp = _activeInput;
        var eq = _activeEq;
        var lib = _libVlc;
        _activeInput = null;
        _activeEq = null;
        _libVlc = null;
        _activePipe = null;

        if (mp != null)
        {
            if (_mpPlayingHandler != null) mp.Playing -= _mpPlayingHandler;
            if (_mpEndReachedHandler != null) mp.EndReached -= _mpEndReachedHandler;
            if (_mpErrorHandler != null) mp.EncounteredError -= _mpErrorHandler;
        }
        try { VlcVideoView.MediaPlayer = null; } catch { }
        try { VlcAnalogView.MediaPlayer = null; } catch { }

        if (mp != null || med != null || inp != null || eq != null || lib != null)
        {
            var swWait = Stopwatch.StartNew();
            while (Volatile.Read(ref _activeProofReads) > 0 && swWait.ElapsedMilliseconds < 250)
                Thread.Sleep(5);
            try
            {
                var cleanup = Task.Run(() =>
                {
                    try { mp?.Stop(); } catch { }
                    try { med?.Dispose(); } catch { }
                    try { inp?.Dispose(); } catch { }
                    try { eq?.Dispose(); } catch { }
                    try { mp?.Dispose(); } catch { }
                    try { lib?.Dispose(); } catch { }
                });
                cleanup.Wait(2500);
            }
            catch { }
        }

        try { _updater.Dispose(); } catch { }
        try { _engine.Dispose(); } catch { }
    }
}
