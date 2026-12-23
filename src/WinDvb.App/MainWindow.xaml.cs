using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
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
    public required SavedChannel Channel { get; init; }
    public string Name => string.IsNullOrWhiteSpace(Channel.Name) ? $"Service {Channel.ServiceId}" : Channel.Name;
    public string Subtitle => $"{(string.IsNullOrWhiteSpace(Channel.Provider) ? "DVB" : Channel.Provider)} · {Channel.FrequencyHz / 1_000_000L} MHz · {Channel.Group}";
    public Brush StarColor => Channel.Favorite
        ? new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24))
        : new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
}

public sealed class AudioTrackVm
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public override string ToString() => Name;
}

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly AppSettings _settings;
    private readonly TelemetryService? _telemetry;
    private readonly UpdateService _updater = new();
    private readonly WinDvbEngine _engine;
    private readonly DispatcherTimer _uiTimer;
    private readonly List<double> _snrHistory = Enumerable.Repeat(0.0, 60).ToList();

    private LibVLC? _libVlc;
    private LibVLCSharp.Shared.MediaPlayer? _mediaPlayer;
    private List<WinUsbDeviceInfo> _devices = [];
    private List<SavedChannel> _allChannels = [];
    private UpdateInfo? _pendingUpdate;
    private string _chFilter = "all";
    private string _scanRegion;
    private bool _settingsInitializing = true;
    private bool _isPlaying;
    private bool _isFullscreen;
    private bool _autoPlayedForCurrentTune;
    private int _selectedSid;
    private bool _isOpen;
    private bool _isRecording;
    private WindowState _prevWinState;
    private WindowStyle _prevWinStyle;

    public MainWindow(AppSettings settings, TelemetryService? telemetry)
    {
        _settings = settings;
        _telemetry = telemetry;
        _scanRegion = settings.DefaultRegion;

        int port = PickFreePort(8765);
        _engine = new WinDvbEngine(port, telemetry);
        _engine.SetBlogV4Options(settings.BlogV4VgaCode, settings.BlogV4NotchEnabled);

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        Loaded += OnLoaded;
        Closing += OnClosing;

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
        _uiTimer.Tick += (_, _) => RefreshUiTick();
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

    private static int PickFreePort(int preferred = 8765)
    {
        try
        {
            var probe = new TcpListener(IPAddress.Loopback, preferred);
            probe.Start();
            probe.Stop();
            return preferred;
        }
        catch
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _engine.StartServer();
            TxtStreamUrl.Text = _engine.GetCurrentStreamUrl();

            InitLibVlc();
            InitSettingsControls();
            RefreshDevices();
            ReloadChannels();
            ReloadRecordings();

            _uiTimer.Start();

            if (_settings.AutoCheckUpdates)
                _ = CheckUpdatesSilentlyAsync();
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("main_onloaded", ex);
            MessageBox.Show($"WinDvb failed to initialize:\n\n{ex.Message}", "WinDvb", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void InitLibVlc()
    {
        try
        {
            var opts = new List<string>
            {
                "--no-video-title-show",
                "--network-caching=900",
                "--live-caching=600"
            };
            if (!_settings.HardwareDecoding)
                opts.Add("--avcodec-hw=none");

            _libVlc = new LibVLC(opts.ToArray());
            _mediaPlayer = new LibVLCSharp.Shared.MediaPlayer(_libVlc)
            {
                Volume = Math.Clamp(_settings.Volume, 0, 100)
            };
            SldVolume.Value = Math.Clamp(_settings.Volume, 0, 100);

            _mediaPlayer.Playing += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                _isPlaying = true;
                StandbyCard.Visibility = Visibility.Collapsed;
                VlcVideoView.Visibility = Visibility.Visible;
                PopulateAudioTracks();
            });
            _mediaPlayer.EndReached += (_, _) => Dispatcher.BeginInvoke(() => ShowStandby(Strings.Instance.StandbyTitle, Strings.Instance.StandbySub));
            _mediaPlayer.EncounteredError += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                ShowStandby("Playback error", "Stream ended or could not be decoded. Try External VLC or retune.");
            });

            VlcVideoView.MediaPlayer = _mediaPlayer;
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("libvlc_create", ex);
        }
    }

    private void InitSettingsControls()
    {
        _settingsInitializing = true;
        RbLangEs.IsChecked = _settings.Language == "es";
        RbLangEn.IsChecked = _settings.Language != "es";
        SelectComboByTag(CmbSetLang, _settings.Language);
        SelectComboByTag(CmbSetRegion, _settings.DefaultRegion);
        SelectComboByTag(CmbDeint, _settings.DeinterlaceMode);
        ChkHwDecode.IsChecked = _settings.HardwareDecoding;
        ChkAutoUpdate.IsChecked = _settings.AutoCheckUpdates;
        ChkTelemetry.IsChecked = _settings.TelemetryEnabled;
        SldVga.Value = Math.Clamp(_settings.BlogV4VgaCode, 4, 15);
        TxtVgaHex.Text = $"0x{_settings.BlogV4VgaCode:X2}";
        ChkNotch.IsChecked = _settings.BlogV4NotchEnabled;
        TxtPendingEvents.Text = (_telemetry?.GetPendingCount() ?? 0).ToString();

        // Select matching scan region button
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

    private void RefreshDevices()
    {
        _devices = _engine.DiscoverDevices();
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

    private void OnRefreshDevices(object sender, RoutedEventArgs e) => RefreshDevices();

    private void OnToggleConnect(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_isOpen)
            {
                if (_devices.Count == 0) RefreshDevices();
                if (_devices.Count == 0)
                {
                    MessageBox.Show(Strings.Instance.NoDevices, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                int idx = Math.Clamp(CmbDevices.SelectedIndex, 0, _devices.Count - 1);
                _engine.OpenDeviceByInfo(_devices[idx]);
                _engine.SetBlogV4Options(_settings.BlogV4VgaCode, _settings.BlogV4NotchEnabled);
                TuneFromInputs();
            }
            else
            {
                StopPlayer();
                _engine.CloseDevice();
            }
            RefreshUiTick();
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("connect_toggle", ex);
            MessageBox.Show(ex.Message, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void TuneFromInputs()
    {
        if (!double.TryParse(TxtFreqMhz.Text, out double mhz) || mhz < 48 || mhz > 900)
            mhz = 538;
        int bwMhz = int.TryParse((CmbBw.SelectedItem as ComboBoxItem)?.Tag as string, out int b) ? b : 8;
        var sysStr = (CmbSys.SelectedItem as ComboBoxItem)?.Tag as string ?? "DVBT";
        var sys = Enum.TryParse<DeliverySystem>(sysStr, true, out var s) ? s : DeliverySystem.DVBT;
        _autoPlayedForCurrentTune = false;
        _engine.Tune((long)(mhz * 1_000_000.0), bwMhz * 1_000_000, sys);
        TxtOsdChannel.Text = $"{mhz:0.#} MHz · {sys}";
    }

    private void OnManualTune(object sender, RoutedEventArgs e)
    {
        try
        {
            _selectedSid = 0;
            TuneFromInputs();
            ShowStandby(Strings.Instance.BufferingTitle, Strings.Instance.BufferingSub);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void PlayStream(string mediaUri, int programSid = 0)
    {
        if (_libVlc == null || _mediaPlayer == null) return;
        ShowStandby(Strings.Instance.BufferingTitle, Strings.Instance.BufferingSub);

        try
        {
            bool isFile = !mediaUri.StartsWith("http", StringComparison.OrdinalIgnoreCase);
            using var media = new Media(_libVlc, mediaUri, isFile ? FromType.FromPath : FromType.FromLocation);
            if (programSid > 0)
                media.AddOption($":program={programSid}");
            if (_settings.DeinterlaceMode != "off")
            {
                media.AddOption(":deinterlace=1");
                media.AddOption(_settings.DeinterlaceMode == "yadif2x" ? ":deinterlace-mode=yadif2x" : ":deinterlace-mode=blend");
            }
            _mediaPlayer.Play(media);
        }
        catch (Exception ex)
        {
            _telemetry?.RecordError("libvlc_play", ex);
            ShowStandby("Playback error", ex.Message);
        }
    }

    private void StopPlayer()
    {
        _isPlaying = false;
        try { _mediaPlayer?.Stop(); } catch { }
        ShowStandby(Strings.Instance.StandbyTitle, Strings.Instance.StandbySub);
        CmbAudioTracks.Items.Clear();
    }

    private void ShowStandby(string title, string sub)
    {
        VlcVideoView.Visibility = Visibility.Collapsed;
        StandbyCard.Visibility = Visibility.Visible;
        TxtStandbyTitle.Text = title;
        TxtStandbySub.Text = sub;
    }

    private void PopulateAudioTracks()
    {
        if (_mediaPlayer == null) return;
        var descs = _mediaPlayer.AudioTrackDescription;
        CmbAudioTracks.Items.Clear();
        if (descs == null || descs.Length == 0) return;
        foreach (var d in descs)
        {
            CmbAudioTracks.Items.Add(new AudioTrackVm { Id = d.Id, Name = d.Name ?? $"Track {d.Id}" });
            if (d.Id == _mediaPlayer.AudioTrack)
                CmbAudioTracks.SelectedIndex = CmbAudioTracks.Items.Count - 1;
        }
    }

    private void OnAudioTrackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_mediaPlayer != null && CmbAudioTracks.SelectedItem is AudioTrackVm vm)
            _mediaPlayer.SetAudioTrack(vm.Id);
    }

    private void OnPlayLiveClick(object sender, RoutedEventArgs e)
    {
        PlayStream(_engine.GetCurrentStreamUrl(), _selectedSid);
    }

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
            _settings.Save();
        }
    }

    private void OnToggleRecord(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_isRecording)
                _engine.StartRecording();
            else
            {
                _engine.StopRecording();
                ReloadRecordings();
            }
            RefreshUiTick();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnOpenExternalVlc(object sender, RoutedEventArgs e)
    {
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

    private void OnToggleFullscreen(object sender, RoutedEventArgs e)
    {
        if (!_isFullscreen)
        {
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
            GuideDrawer.Visibility = Visibility.Visible;
            TopBarRow.Height = new GridLength(58);
            NavRailCol.Width = new GridLength(78);
            GuideCol.Width = new GridLength(320);
            _isFullscreen = false;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.D1: NavLiveBtn.IsChecked = true; e.Handled = true; return;
                case Key.D2: NavScanBtn.IsChecked = true; e.Handled = true; return;
                case Key.D3: NavDvrBtn.IsChecked = true; e.Handled = true; return;
                case Key.D4: NavSignalBtn.IsChecked = true; e.Handled = true; return;
                case Key.D5: NavSettingsBtn.IsChecked = true; e.Handled = true; return;
            }
        }

        switch (e.Key)
        {
            case Key.Space:
                if (_isPlaying) StopPlayer(); else OnPlayLiveClick(sender, e);
                e.Handled = true;
                break;
            case Key.M:
                OnToggleMute(sender, e);
                e.Handled = true;
                break;
            case Key.F:
            case Key.F11:
                OnToggleFullscreen(sender, e);
                e.Handled = true;
                break;
            case Key.Escape:
                if (_isFullscreen) { OnToggleFullscreen(sender, e); e.Handled = true; }
                break;
            case Key.R:
                OnToggleRecord(sender, e);
                e.Handled = true;
                break;
            case Key.PageUp:
                ZapChannel(-1);
                e.Handled = true;
                break;
            case Key.PageDown:
                ZapChannel(1);
                e.Handled = true;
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

    // Navigation & View Animation
    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is not string tag) return;
        ViewLive.Visibility = tag == "live" ? Visibility.Visible : Visibility.Collapsed;
        ViewScan.Visibility = tag == "scan" ? Visibility.Visible : Visibility.Collapsed;
        ViewDvr.Visibility = tag == "dvr" ? Visibility.Visible : Visibility.Collapsed;
        ViewSignal.Visibility = tag == "signal" ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;

        if (tag == "dvr") ReloadRecordings();
        if (tag == "settings") TxtPendingEvents.Text = (_telemetry?.GetPendingCount() ?? 0).ToString();

        var fade = new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(180));
        var slide = new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ViewsHost.BeginAnimation(OpacityProperty, fade);
        ViewSlide.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private void OnQuickGoScan(object sender, RoutedEventArgs e) => NavScanBtn.IsChecked = true;

    // Channel Guide
    private void ReloadChannels()
    {
        _allChannels = _engine.GetSavedChannels();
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

    private void OnChannelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstChannels.SelectedItem is not ChannelRowVm vm) return;
        var ch = vm.Channel;
        _selectedSid = ch.ServiceId;
        TxtFreqMhz.Text = (ch.FrequencyHz / 1_000_000L).ToString();
        TxtOsdChannel.Text = vm.Name;
        TxtStreamUrl.Text = _engine.GetCurrentStreamUrl(_selectedSid);

        try
        {
            _autoPlayedForCurrentTune = true;
            var sys = Enum.TryParse<DeliverySystem>(ch.DeliverySystem, true, out var s) ? s : DeliverySystem.DVBT;
            _engine.Tune(ch.FrequencyHz, ch.BandwidthHz, sys);
            PlayStream(_engine.GetCurrentStreamUrl(), ch.ServiceId);
        }
        catch (Exception ex)
        {
            ShowStandby(vm.Name, ex.Message);
        }
    }

    private void OnToggleFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ChannelRowVm vm)
        {
            _engine.ToggleFavorite(vm.Channel.ServiceId, vm.Channel.FrequencyHz);
            ReloadChannels();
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

    // Scan
    private void OnScanRegionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tag)
            _scanRegion = tag;
    }

    private void OnStartScan(object sender, RoutedEventArgs e)
    {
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
        _engine.ClearChannels();
        ReloadChannels();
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
            PlayStream(path);
        }
    }

    private void OnDeleteRecording(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string file)
        {
            _engine.DeleteRecording(file);
            ReloadRecordings();
        }
    }

    // Settings, Language, Updates, Telemetry
    private void OnTopLangChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        string lang = RbLangEs.IsChecked == true ? "es" : "en";
        _settings.Language = lang;
        _settings.Save();
        Strings.Instance.Language = lang;
        _settingsInitializing = true;
        SelectComboByTag(CmbSetLang, lang);
        _settingsInitializing = false;
        if (_devices.Count == 0) RefreshDevices();
    }

    private void OnSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_settingsInitializing || !IsLoaded) return;
        if (CmbSetLang.SelectedItem is ComboBoxItem li && li.Tag is string l)
        {
            _settings.Language = l;
            Strings.Instance.Language = l;
            RbLangEs.IsChecked = l == "es";
            RbLangEn.IsChecked = l != "es";
        }
        if (CmbSetRegion.SelectedItem is ComboBoxItem ri && ri.Tag is string r)
            _settings.DefaultRegion = r;
        if (CmbDeint.SelectedItem is ComboBoxItem di && di.Tag is string d)
            _settings.DeinterlaceMode = d;

        _settings.HardwareDecoding = ChkHwDecode.IsChecked == true;
        _settings.AutoCheckUpdates = ChkAutoUpdate.IsChecked == true;
        _settings.TelemetryEnabled = ChkTelemetry.IsChecked == true;
        _settings.Save();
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
        _settings.Save();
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
        try { Process.Start(new ProcessStartInfo("https://zadig.akeo.ie/") { UseShellExecute = true }); } catch { }
    }

    private void OnCopyStreamUrl(object sender, RoutedEventArgs e) =>
        Clipboard.SetText(TxtStreamUrl.Text);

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
        var info = await _updater.CheckForUpdateAsync(WinDvbEngine.CurrentVersion);
        if (info == null) return;
        Dispatcher.Invoke(() => ApplyUpdateInfo(info, silent: true));
    }

    private async void OnCheckUpdatesNow(object sender, RoutedEventArgs e)
    {
        TxtUpdateStatus.Text = _settings.Language == "es" ? "Buscando actualizaciones..." : "Checking GitHub Releases...";
        var info = await _updater.CheckForUpdateAsync(WinDvbEngine.CurrentVersion);
        if (info == null)
        {
            TxtUpdateStatus.Text = _settings.Language == "es" ? "No se pudo conectar con GitHub." : "Could not reach GitHub.";
            return;
        }
        ApplyUpdateInfo(info, silent: false);
    }

    private void ApplyUpdateInfo(UpdateInfo info, bool silent)
    {
        _pendingUpdate = info;
        if (info.IsUpdateAvailable)
        {
            TxtUpdatePill.Text = $"v{info.LatestVersion}";
            BtnUpdatePill.Visibility = Visibility.Visible;
            BtnInstallUpdate.Visibility = Visibility.Visible;
            TxtUpdateStatus.Text = _settings.Language == "es"
                ? $"Nueva versión disponible: v{info.LatestVersion}"
                : $"New version available: v{info.LatestVersion}";
        }
        else if (!silent)
        {
            TxtUpdateStatus.Text = _settings.Language == "es"
                ? $"Tienes la última versión (v{WinDvbEngine.CurrentVersion})."
                : $"You're up to date (v{WinDvbEngine.CurrentVersion}).";
        }
    }

    private void OnUpdatePillClick(object sender, RoutedEventArgs e) => OnInstallUpdate(sender, e);

    private async void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null) return;
        if (!string.IsNullOrEmpty(_pendingUpdate.InstallerUrl))
        {
            TxtUpdateStatus.Text = _settings.Language == "es" ? "Descargando instalador..." : "Downloading installer...";
            var progress = new Progress<int>(p => TxtUpdateStatus.Text = $"{p}%");
            string? path = await _updater.DownloadAndRunInstallerAsync(_pendingUpdate.InstallerUrl, progress);
            if (path != null) Close();
        }
        else if (!string.IsNullOrEmpty(_pendingUpdate.ReleaseUrl))
        {
            Process.Start(new ProcessStartInfo(_pendingUpdate.ReleaseUrl) { UseShellExecute = true });
        }
    }

    // 1 Hz Live Telemetry Tick
    private void RefreshUiTick()
    {
        var s = _engine.GetStatusSnapshot();
        _isOpen = s.Open;
        _isRecording = s.Recording;

        TopStatusDot.Fill = new SolidColorBrush(s.Open ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x47, 0x55, 0x69));
        LiveDot.Fill = new SolidColorBrush(s.HasLock ? Color.FromRgb(0x10, 0xB9, 0x81) : (s.Open ? Color.FromRgb(0xF5, 0x9E, 0x0B) : Color.FromRgb(0x47, 0x55, 0x69)));
        BtnConnect.Content = s.Open ? Strings.Instance.Disconnect : Strings.Instance.Connect;
        BtnConnect.Style = (Style)FindResource(s.Open ? "DangerButton" : "PrimaryButton");

        BadgeBlogV4.Visibility = s.IsBlogV4 ? Visibility.Visible : Visibility.Collapsed;
        CardBlogV4.Visibility = s.IsBlogV4 ? Visibility.Visible : Visibility.Collapsed;
        TxtDebugInfo.Text = s.Open ? s.DebugInfo : "No active device";

        TxtOsdFreq.Text = s.Open ? $"{s.FreqHz / 1_000_000.0:0.#} MHz · {s.DeliverySystem}" : "Standby";
        TxtOsdSnr.Text = $"{s.SnrDb:F1} dB";
        TxtOsdRate.Text = $"{s.BitrateMbps:F1} Mbps";
        TxtNowPlaying.Text = !string.IsNullOrEmpty(s.NowPlayingTitle) ? $"• {s.NowPlayingTitle}" : "";

        BtnRecord.Content = s.Recording ? $"■ {s.RecordingSec}s ({s.RecordingMb:F1} MB)" : Strings.Instance.Record;
        BtnRecord.Style = (Style)FindResource(s.Recording ? "DangerButton" : "DarkButton");

        // Signal Studio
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

        _snrHistory.Add(s.SnrDb);
        if (_snrHistory.Count > 60) _snrHistory.RemoveAt(0);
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

        // Scan progress
        PbScan.Value = s.ScanPct;
        TxtScanPct.Text = $"{s.ScanPct}%";
        if (!string.IsNullOrEmpty(s.ScanText))
            TxtScanStatus.Text = s.ScanText;

        // Live channels refresh
        if (s.LiveServices.Count > 0)
            ReloadChannels();

        // Auto-start embedded LibVLC once lock + video PID is ready
        if (s.HasLock && s.VideoPid > 0 && !_isPlaying && !_autoPlayedForCurrentTune && ViewLive.Visibility == Visibility.Visible)
        {
            _autoPlayedForCurrentTune = true;
            if (_selectedSid == 0) _selectedSid = s.ActiveSid;
            PlayStream(_engine.GetCurrentStreamUrl(), _selectedSid);
        }
    }

    private static void SetLed(Ellipse dot, Border box, bool on)
    {
        dot.Fill = new SolidColorBrush(on ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x47, 0x55, 0x69));
        box.BorderBrush = new SolidColorBrush(on ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x25, 0x36, 0x57));
        box.Background = new SolidColorBrush(on ? Color.FromArgb(0x28, 0x10, 0xB9, 0x81) : Color.FromRgb(0x12, 0x1D, 0x32));
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _uiTimer.Stop();
        try { _mediaPlayer?.Stop(); _mediaPlayer?.Dispose(); } catch { }
        try { _libVlc?.Dispose(); } catch { }
        try { _engine.Dispose(); } catch { }
    }
}
