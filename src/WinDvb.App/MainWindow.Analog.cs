using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinDvb.Core.Analog;
using WinDvb.Core.Drivers;
using WinDvb.Core.Drivers.Tm6010;

namespace WinDvb.App;

public partial class MainWindow
{
    private bool _analogUiInit;
    private bool _analogMuted;
    private bool _analogEventsWired;
    private WriteableBitmap? _analogBmp;
    private byte[]? _pendingAnalogFrame;
    private int _pendingAnalogW, _pendingAnalogH;
    private readonly object _analogFrameLock = new();
    private int _analogRenderPending;
    private string _lastAnalogListSig = "";

    private void InitAnalogTabUi()
    {
        if (!_analogUiInit)
        {
            _analogUiInit = true;
            CmbAnalogStd.Items.Clear();
            foreach (var name in Enum.GetNames<AnalogVideoStandard>())
                CmbAnalogStd.Items.Add(new ComboBoxItem { Content = name.Replace('_', '-'), Tag = name });
            CmbAnalogStd.SelectedIndex = 0;

            CmbAnalogInput.Items.Clear();
            CmbAnalogInput.Items.Add(new ComboBoxItem { Content = "RF Tuner", Tag = "TV_Tuner" });
            CmbAnalogInput.Items.Add(new ComboBoxItem { Content = "Composite (CVBS)", Tag = "Composite" });
            CmbAnalogInput.Items.Add(new ComboBoxItem { Content = "S-Video (Y/C)", Tag = "SVideo" });
            CmbAnalogInput.SelectedIndex = 0;

            CmbAnalogAudio.Items.Clear();
            CmbAnalogAudio.Items.Add(new ComboBoxItem { Content = "SIF1 (TV Audio)", Tag = "SIF1" });
            CmbAnalogAudio.Items.Add(new ComboBoxItem { Content = "ADC1 (Line In)", Tag = "ADC1" });
            CmbAnalogAudio.Items.Add(new ComboBoxItem { Content = "ADC2 (Aux In)", Tag = "ADC2" });
            CmbAnalogAudio.SelectedIndex = 0;
        }

        if (!_analogEventsWired)
        {
            _analogEventsWired = true;
            _engine.Analog.BgraFrameReady += OnAnalogFrameFromEngine;
        }

        UpdateAnalogDriverBanner();
        ReloadSavedAnalogList(force: true);
    }

    private void UpdateAnalogDriverBanner()
    {
        var tuners = DvbDeviceRegistry.DiscoverAllPhysicalTuners();
        var badTm = tuners.FirstOrDefault(t => t.NeedsLibUsbK);
        if (badTm != null)
        {
            BannerAnalogLibUsbK.Visibility = Visibility.Visible;
            TxtAnalogBanner.Text = $"⚠ {badTm.Name} ({badTm.VidPid}) is bound to '{badTm.CurrentDriverService}'" +
                (badTm.ProblemCode != 0 ? $" (Windows Code {badTm.ProblemCode})" : "") +
                ". TM6010 needs 'libusbK' (NOT WinUSB) in Zadig for Analog TV, DVB-T & FM.";
        }
        else
        {
            BannerAnalogLibUsbK.Visibility = Visibility.Collapsed;
        }
    }

    private void OnAnalogFrameFromEngine(byte[] bgra, int w, int h)
    {
        lock (_analogFrameLock)
        {
            int len = w * h * 4;
            if (_pendingAnalogFrame == null || _pendingAnalogFrame.Length != len)
                _pendingAnalogFrame = new byte[len];
            Buffer.BlockCopy(bgra, 0, _pendingAnalogFrame, 0, len);
            _pendingAnalogW = w;
            _pendingAnalogH = h;
        }

        if (Interlocked.CompareExchange(ref _analogRenderPending, 1, 0) == 0)
        {
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    byte[]? frame;
                    int fw, fh;
                    lock (_analogFrameLock)
                    {
                        frame = _pendingAnalogFrame;
                        fw = _pendingAnalogW;
                        fh = _pendingAnalogH;
                    }
                    if (frame == null || fw <= 0 || fh <= 0) return;

                    if (_analogBmp == null || _analogBmp.PixelWidth != fw || _analogBmp.PixelHeight != fh)
                    {
                        _analogBmp = new WriteableBitmap(fw, fh, 96, 96, PixelFormats.Bgra32, null);
                        ImgAnalogVideo.Source = _analogBmp;
                    }
                    _analogBmp.WritePixels(new Int32Rect(0, 0, fw, fh), frame, fw * 4, 0);
                    TxtAnalogStandby.Visibility = Visibility.Collapsed;
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _analogRenderPending, 0);
                }
            });
        }
    }

    private AnalogVideoStandard GetSelectedAnalogStd() =>
        Enum.TryParse<AnalogVideoStandard>((CmbAnalogStd.SelectedItem as ComboBoxItem)?.Tag as string, out var s)
            ? s : AnalogVideoStandard.PAL_BG;

    private AnalogInputSource GetSelectedAnalogInput() =>
        Enum.TryParse<AnalogInputSource>((CmbAnalogInput.SelectedItem as ComboBoxItem)?.Tag as string, out var s)
            ? s : AnalogInputSource.TV_Tuner;

    private AudioMuxSource GetSelectedAnalogAudio() =>
        Enum.TryParse<AudioMuxSource>((CmbAnalogAudio.SelectedItem as ComboBoxItem)?.Tag as string, out var s)
            ? s : AudioMuxSource.SIF1;

    private void OnAnalogStartClick(object sender, RoutedEventArgs e)
    {
        string raw = (TxtAnalogFreq.Text ?? "471.25").Trim().Replace(',', '.');
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz))
            mhz = 471.25;
        mhz = Math.Clamp(mhz, 42.0, 864.0);
        StartAnalogFrequency(mhz);
    }

    private void StartAnalogFrequency(double mhz)
    {
        TxtAnalogFreq.Text = mhz.ToString("F2", CultureInfo.InvariantCulture);
        try
        {
            StopPlayer();
            _engine.StartAnalogTv((long)Math.Round(mhz * 1_000_000.0),
                GetSelectedAnalogStd(), GetSelectedAnalogInput(), GetSelectedAnalogAudio());
            _engine.Analog.SwapUv = ChkAnalogSwapUv.IsChecked == true;
            _engine.Analog.SetAudioVolume((float)(SldAnalogVol.Value / 100.0), _analogMuted);
            TxtAnalogStandby.Text = $"Starting Analog TV @ {mhz:F2} MHz...";
            TxtAnalogStandby.Visibility = Visibility.Visible;
            TxtAnalogStatus.Text = $"Active @ {mhz:F2} MHz ({GetSelectedAnalogStd()})";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb Analog TV", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnAnalogStopClick(object sender, RoutedEventArgs e)
    {
        _engine.StopAnalog();
        TxtAnalogStandby.Text = "Analog TV stopped. Press Start to capture.";
        TxtAnalogStandby.Visibility = Visibility.Visible;
        TxtAnalogStatus.Text = "Stopped";
    }

    private void OnAnalogScanClick(object sender, RoutedEventArgs e)
    {
        try
        {
            StopPlayer();
            _engine.StartAnalogScan(GetSelectedAnalogStd());
            TxtAnalogStatus.Text = "Scanning VHF + UHF analog carriers...";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb Analog TV", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnAnalogStepDown(object sender, RoutedEventArgs e)
    {
        string raw = (TxtAnalogFreq.Text ?? "471.25").Trim().Replace(',', '.');
        double mhz = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 471.25;
        StartAnalogFrequency(Math.Max(42.0, Math.Round(mhz - 0.25, 2)));
    }

    private void OnAnalogStepUp(object sender, RoutedEventArgs e)
    {
        string raw = (TxtAnalogFreq.Text ?? "471.25").Trim().Replace(',', '.');
        double mhz = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 471.25;
        StartAnalogFrequency(Math.Min(864.0, Math.Round(mhz + 0.25, 2)));
    }

    private void OnAnalogSnapshotClick(object sender, RoutedEventArgs e)
    {
        if (_analogBmp == null)
        {
            MessageBox.Show("No analog frame captured yet.", "WinDvb Analog TV", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "WinDvb");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"WinDvb_Analog_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(_analogBmp));
            using var fs = File.Create(file);
            enc.Save(fs);
            TxtAnalogStatus.Text = $"Saved local snapshot: {Path.GetFileName(file)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb Analog TV", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnAnalogColorChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || !_analogUiInit) return;
        _engine.Analog.SetColorControls(
            (byte)SldAnalogBright.Value,
            (byte)SldAnalogContrast.Value,
            (byte)SldAnalogSat.Value,
            (byte)SldAnalogHue.Value);
    }

    private void OnAnalogForceColorClick(object sender, RoutedEventArgs e) => _engine.Analog.ForceColorOn();

    private void OnAnalogSwapUvChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _engine.Analog.SwapUv = ChkAnalogSwapUv.IsChecked == true;
    }

    private void OnAnalogVolChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || !_analogUiInit) return;
        TxtAnalogVol.Text = $"{(int)SldAnalogVol.Value}%";
        _engine.Analog.SetAudioVolume((float)(SldAnalogVol.Value / 100.0), _analogMuted);
    }

    private void OnAnalogMuteClick(object sender, RoutedEventArgs e)
    {
        _analogMuted = !_analogMuted;
        BtnAnalogMute.Content = _analogMuted ? "🔇" : "🔊";
        _engine.Analog.SetAudioVolume((float)(SldAnalogVol.Value / 100.0), _analogMuted);
    }

    private void OnAnalogClearListClick(object sender, RoutedEventArgs e)
    {
        _engine.Analog.ClearChannels();
        ReloadSavedAnalogList(force: true);
    }

    private void OnAnalogChannelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstAnalogChannels.SelectedItem is SavedAnalogChannel ch)
            StartAnalogFrequency(ch.FrequencyMhz);
    }

    private void ReloadSavedAnalogList(bool force = false)
    {
        var list = _engine.Analog.GetSavedChannels();
        string sig = $"{list.Count}:{string.Join(",", list.Select(x => $"{x.FrequencyHz}:{x.SignalScore}"))}";
        if (!force && sig == _lastAnalogListSig) return;
        _lastAnalogListSig = sig;
        LstAnalogChannels.ItemsSource = list;
    }

    private void RefreshAnalogUiTick()
    {
        var a = _engine.Analog.GetSnapshot();
        TxtAnalogResFps.Text = a.Active ? $"{a.Width}×{a.Height} · {a.Fps:F1} FPS" : "IDLE";
        TxtAnalogModeBadge.Text = a.Mode switch
        {
            AnalogCaptureMode.Tm6010Hardware => "TM6010 HW COLOR",
            AnalogCaptureMode.RtlExperimentalEnvelope => "RTL ENVELOPE BETA",
            _ => "STANDBY"
        };
        SetAnalogLed(DotAnalogH, PillAnalogH, a.HSyncLock);
        SetAnalogLed(DotAnalogV, PillAnalogV, a.VSyncLock);
        SetAnalogLed(DotAnalogC, PillAnalogC, a.ColorLock);
        TxtAnalogMetrics.Text = $"AGC: {a.AgcAgain} · Chroma: {a.ChromaMag} · Noise: {a.Noise} · ADC: {a.AdcEnv} · Audio: {a.AudioRmsDbfs:F1} dBFS";
        PbAnalogVu.Value = a.AudioLevelPct;
        PbAnalogScan.Value = a.ScanPct;
        if (!string.IsNullOrEmpty(a.ScanText)) TxtAnalogStatus.Text = a.ScanText;
        ReloadSavedAnalogList(force: false);
    }

    private static void SetAnalogLed(System.Windows.Shapes.Ellipse dot, Border box, bool on)
    {
        dot.Fill = on ? BrushGreen : BrushSlate;
        box.BorderBrush = on ? BrushGreen : BrushBorderDim;
        box.Background = on ? BrushGreenBg : BrushLedOffBg;
    }
}
