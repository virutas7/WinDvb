using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using WinDvb.Core.Analog;
using WinDvb.Core.Drivers;
using WinDvb.Core.Drivers.Tm6010;

namespace WinDvb.App;

public partial class MainWindow
{
    private bool _analogUiInit;
    private bool _analogPresetSyncing;
    private bool _analogMuted;
    private bool _analogEventsWired;
    private bool _analogDirectShowMode;
    private WriteableBitmap? _analogBmp;
    private int _pendingAnalogW, _pendingAnalogH;
    private readonly object _analogFrameLock = new();
    private int _analogRenderPending;
    private int _dshowRefreshSeq;
    private string _lastAnalogListSig = "";

    private LibVLCSharp.Shared.MediaPlayer? _dshowPlayer;
    private Media? _dshowMedia;

    private void InitAnalogTabUi()
    {
        if (!_analogUiInit)
        {
            _analogUiInit = true;
            _analogPresetSyncing = true;
            try
            {
                CmbAnalogStd.Items.Clear();
                foreach (var std in Enum.GetValues<AnalogVideoStandard>())
                    CmbAnalogStd.Items.Add(new ComboBoxItem { Content = AnalogChannelPlan.GetStandardLabel(std), Tag = std.ToString() });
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
            finally
            {
                _analogPresetSyncing = false;
            }
            PopulateAnalogChannelPresets(471_250_000L);
        }

        if (!_analogEventsWired)
        {
            _analogEventsWired = true;
            _engine.Analog.BgraFrameReady += OnAnalogFrameFromEngine;
        }

        _ = RefreshDirectShowDevicesAsync();
        _ = UpdateAnalogDriverBannerAsync();
        ReloadSavedAnalogList(force: true);
    }

    private void CleanupAnalogTab()
    {
        if (_analogEventsWired)
        {
            _analogEventsWired = false;
            _engine.Analog.BgraFrameReady -= OnAnalogFrameFromEngine;
        }
        StopDirectShowCapture();
    }

    private async Task RefreshDirectShowDevicesAsync()
    {
        int seq = Interlocked.Increment(ref _dshowRefreshSeq);
        var (vids, auds) = await Task.Run(() => (
            DirectShowAnalogHelper.EnumerateVideoDevices(),
            DirectShowAnalogHelper.EnumerateAudioDevices()));
        if (seq != _dshowRefreshSeq || _isClosing) return;

        CmbDshowVideo.Items.Clear();
        CmbDshowAudio.Items.Clear();
        CmbDshowAudio.Items.Add("(None — Video Only)");
        foreach (var v in vids) CmbDshowVideo.Items.Add(v.FriendlyName);
        foreach (var a in auds) CmbDshowAudio.Items.Add(a.FriendlyName);

        if (CmbDshowVideo.Items.Count > 0) CmbDshowVideo.SelectedIndex = 0;
        CmbDshowAudio.SelectedIndex = 0;
    }

    private void RefreshDirectShowDevices() => _ = RefreshDirectShowDevicesAsync();

    private async void OnAnalogSourceModeChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _analogDirectShowMode = RbAnalogDshow.IsChecked == true;
        PanelAnalogRf.Visibility = _analogDirectShowMode ? Visibility.Collapsed : Visibility.Visible;
        PanelAnalogDshow.Visibility = _analogDirectShowMode ? Visibility.Visible : Visibility.Collapsed;

        if (_analogDirectShowMode)
        {
            ImgAnalogVideo.Visibility = Visibility.Collapsed;
            RefreshDirectShowDevices();
            TxtAnalogModeBadge.Text = "DIRECTSHOW / UVC";
            TxtAnalogStandby.Text = "Select a DirectShow / UVC capture device (EasyCAP, EM28xx, CX231xx, USB-Live2, AV-to-USB) and press Start Capture.";
            TxtAnalogStandby.Visibility = Visibility.Visible;
            if (!_hwBusy)
            {
                _hwBusy = true;
                try { await Task.Run(() => _engine.StopAnalog()); }
                catch { }
                finally { _hwBusy = false; }
            }
        }
        else
        {
            StopDirectShowCapture();
            VlcAnalogView.Visibility = Visibility.Collapsed;
            ImgAnalogVideo.Visibility = Visibility.Visible;
            TxtAnalogModeBadge.Text = "STANDBY";
            TxtAnalogStandby.Text = "Analog TV ready (Hauppauge HVR-900H / TM6010 hardware color · RTL2832U full-frame envelope).\nPress Start to begin capture.";
            TxtAnalogStandby.Visibility = Visibility.Visible;
        }
    }

    private void OnRefreshDshowClick(object sender, RoutedEventArgs e) => RefreshDirectShowDevices();

    private async void OnDshowStartClick(object sender, RoutedEventArgs e)
    {
        if (_libVlc == null)
        {
            MessageBox.Show("LibVLC is still initializing. Wait a second and try again.", "WinDvb Analog Capture", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (CmbDshowVideo.SelectedItem is not string vdev || string.IsNullOrWhiteSpace(vdev))
        {
            MessageBox.Show("No DirectShow / UVC capture device selected.", "WinDvb Analog Capture", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_hwBusy) return;

        string adev = (CmbDshowAudio.SelectedIndex > 0 && CmbDshowAudio.SelectedItem is string a) ? a : "none";
        _hwBusy = true;
        try
        {
            StopPlayer();
            StopDirectShowCapture();
            await Task.Run(() => _engine.StopAnalog());
            if (_isClosing || !_analogDirectShowMode) return;

            _dshowPlayer = new LibVLCSharp.Shared.MediaPlayer(_libVlc)
            {
                Volume = (int)Math.Clamp(SldAnalogVol.Value, 0, 100),
                Mute = _analogMuted,
                EnableKeyInput = false,
                EnableMouseInput = false
            };
            VlcAnalogView.MediaPlayer = _dshowPlayer;

            _dshowMedia = new Media(_libVlc, "dshow://", FromType.FromLocation);
            _dshowMedia.AddOption($":dshow-vdev={vdev}");
            _dshowMedia.AddOption($":dshow-adev={adev}");
            _dshowMedia.AddOption(":live-caching=250");

            ImgAnalogVideo.Visibility = Visibility.Collapsed;
            TxtAnalogStandby.Visibility = Visibility.Collapsed;
            VlcAnalogView.Visibility = Visibility.Visible;
            _dshowPlayer.Play(_dshowMedia);

            TxtAnalogModeBadge.Text = "DIRECTSHOW / UVC";
            TxtAnalogStatus.Text = $"Capturing '{vdev}'" + (adev != "none" ? $" + '{adev}'" : "");
            TxtAnalogResFps.Text = "LIVE DSHOW";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb DirectShow Capture", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _hwBusy = false;
        }
    }

    private void OnDshowStopClick(object sender, RoutedEventArgs e)
    {
        StopDirectShowCapture();
        TxtAnalogStandby.Text = "DirectShow capture stopped.";
        TxtAnalogStandby.Visibility = Visibility.Visible;
        TxtAnalogStatus.Text = "Stopped";
        TxtAnalogResFps.Text = "IDLE";
    }

    private void StopDirectShowCapture()
    {
        var mp = _dshowPlayer;
        var med = _dshowMedia;
        _dshowPlayer = null;
        _dshowMedia = null;
        try { if (VlcAnalogView != null) { VlcAnalogView.MediaPlayer = null; VlcAnalogView.Visibility = Visibility.Collapsed; } } catch { }
        if (mp != null || med != null)
        {
            _ = Task.Run(() =>
            {
                try { mp?.Stop(); } catch { }
                try { med?.Dispose(); } catch { }
                try { mp?.Dispose(); } catch { }
            });
        }
    }

    private async Task UpdateAnalogDriverBannerAsync()
    {
        try
        {
            var tuners = await Task.Run(() => DvbDeviceRegistry.DiscoverAllPhysicalTuners());
            if (_isClosing) return;
            var badTm = tuners.FirstOrDefault(t => t.NeedsLibUsbK);
            if (badTm != null)
            {
                BannerAnalogLibUsbK.Visibility = Visibility.Visible;
                TxtAnalogBanner.Text = $"{badTm.Name} ({badTm.VidPid}) — '{badTm.CurrentDriverService}'" +
                    (badTm.ProblemCode != 0 ? $" (Code {badTm.ProblemCode})" : "") +
                    " → libusbK";
            }
            else
            {
                BannerAnalogLibUsbK.Visibility = Visibility.Collapsed;
            }
        }
        catch { }
    }

    private void UpdateAnalogDriverBanner() => _ = UpdateAnalogDriverBannerAsync();

    private void OnAnalogFreqKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OnAnalogStartClick(sender, e);
            e.Handled = true;
        }
    }

    private byte[]? _analogFrontBuf;
    private byte[]? _analogBackBuf;

    private void OnAnalogFrameFromEngine(byte[] bgra, int w, int h)
    {
        if (_analogDirectShowMode || _isClosing) return;
        int len = w * h * 4;
        if (len <= 0 || bgra.Length < len) return;
        lock (_analogFrameLock)
        {
            if (_analogBackBuf == null || _analogBackBuf.Length != len)
                _analogBackBuf = new byte[len];
            Buffer.BlockCopy(bgra, 0, _analogBackBuf, 0, len);
            _pendingAnalogW = w;
            _pendingAnalogH = h;
        }

        if (Interlocked.CompareExchange(ref _analogRenderPending, 1, 0) == 0)
        {
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (_isClosing) return;
                    byte[]? frame;
                    int fw, fh;
                    lock (_analogFrameLock)
                    {
                        if (_analogBackBuf == null) return;
                        // Ping-pong swap so capture thread never tears the buffer while WritePixels reads it!
                        (_analogFrontBuf, _analogBackBuf) = (_analogBackBuf, _analogFrontBuf);
                        frame = _analogFrontBuf;
                        fw = _pendingAnalogW;
                        fh = _pendingAnalogH;
                    }
                    if (frame == null || fw <= 0 || fh <= 0 || frame.Length < fw * fh * 4) return;

                    if (_analogBmp == null || _analogBmp.PixelWidth != fw || _analogBmp.PixelHeight != fh)
                    {
                        _analogBmp = new WriteableBitmap(fw, fh, 96, 96, PixelFormats.Bgra32, null);
                        ImgAnalogVideo.Source = _analogBmp;
                    }
                    _analogBmp.WritePixels(new Int32Rect(0, 0, fw, fh), frame, fw * 4, 0);
                    ImgAnalogVideo.Visibility = Visibility.Visible;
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

    private void PopulateAnalogChannelPresets(long preferredFreqHz)
    {
        var std = GetSelectedAnalogStd();
        var presets = AnalogChannelPlan.GetChannels(std);
        _analogPresetSyncing = true;
        try
        {
            CmbAnalogChannel.Items.Clear();
            foreach (var ch in presets)
                CmbAnalogChannel.Items.Add(new ComboBoxItem { Content = ch.DisplayLabel, Tag = ch.VisionCarrierHz });
            int idx = AnalogChannelPlan.FindNearestIndex(std, preferredFreqHz);
            if (idx >= 0 && idx < CmbAnalogChannel.Items.Count)
                CmbAnalogChannel.SelectedIndex = idx;
        }
        finally
        {
            _analogPresetSyncing = false;
        }
    }

    private void OnAnalogStdChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_analogUiInit || _analogPresetSyncing) return;
        string raw = (TxtAnalogFreq.Text ?? "471.25").Trim().Replace(',', '.');
        long curHz = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
            ? (long)Math.Round(v * 1_000_000.0) : 471_250_000L;
        PopulateAnalogChannelPresets(curHz);
        if (CmbAnalogChannel.SelectedItem is ComboBoxItem ci && ci.Tag is long chHz)
        {
            TxtAnalogFreq.Text = (chHz / 1_000_000.0).ToString("F2", CultureInfo.InvariantCulture);
            if (_engine.Analog.IsActive && !_engine.Analog.IsScanning)
                StartAnalogFrequency(chHz / 1_000_000.0);
        }
    }

    private void OnAnalogPresetSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_analogUiInit || _analogPresetSyncing) return;
        if (CmbAnalogChannel.SelectedItem is ComboBoxItem ci && ci.Tag is long hz)
        {
            double mhz = hz / 1_000_000.0;
            TxtAnalogFreq.Text = mhz.ToString("F2", CultureInfo.InvariantCulture);
            if (_engine.Analog.IsActive && !_engine.Analog.IsScanning)
                StartAnalogFrequency(mhz);
        }
    }

    private void OnAnalogChDown(object sender, RoutedEventArgs e) => StepAnalogPreset(-1);
    private void OnAnalogChUp(object sender, RoutedEventArgs e) => StepAnalogPreset(+1);

    private void StepAnalogPreset(int delta)
    {
        if (_hwBusy || CmbAnalogChannel.Items.Count == 0) return;
        int next = CmbAnalogChannel.SelectedIndex + delta;
        if (next < 0) next = CmbAnalogChannel.Items.Count - 1;
        if (next >= CmbAnalogChannel.Items.Count) next = 0;

        _analogPresetSyncing = true;
        try { CmbAnalogChannel.SelectedIndex = next; }
        finally { _analogPresetSyncing = false; }

        if (CmbAnalogChannel.SelectedItem is ComboBoxItem ci && ci.Tag is long hz)
            StartAnalogFrequency(hz / 1_000_000.0);
    }

    private void OnAnalogStartClick(object sender, RoutedEventArgs e)
    {
        string raw = (TxtAnalogFreq.Text ?? "471.25").Trim().Replace(',', '.');
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz))
            mhz = 471.25;
        mhz = Math.Clamp(mhz, 42.0, 864.0);
        StartAnalogFrequency(mhz);
    }

    private async void StartAnalogFrequency(double mhz)
    {
        if (_hwBusy) return;
        _hwBusy = true;
        TxtAnalogFreq.Text = mhz.ToString("F2", CultureInfo.InvariantCulture);
        try
        {
            StopDirectShowCapture();
            StopPlayer();
            var std = GetSelectedAnalogStd();
            var input = GetSelectedAnalogInput();
            var amux = GetSelectedAnalogAudio();
            bool rtlAudioOnly = RbRtlAudio?.IsChecked == true;
            _engine.Analog.SwapUv = ChkAnalogSwapUv.IsChecked == true;
            ApplyAnalogRtlOptions();
            _engine.Analog.SetAudioVolume((float)(SldAnalogVol.Value / 100.0), _analogMuted);
            long hz = (long)Math.Round(mhz * 1_000_000.0);

            if (rtlAudioOnly)
            {
                long sndOff = AnalogChannelPlan.GetSoundOffsetHz(std, hz);
                long sndHz = hz + sndOff;
                string mod = AnalogChannelPlan.IsAmSound(std) ? "AM" : "FM";
                ImgAnalogVideo.Visibility = Visibility.Collapsed;
                TxtAnalogStandby.Text = $"🔊 TV Audio-Only Mode\nVision: {mhz:F2} MHz → Sound Carrier: {sndHz / 1_000_000.0:F2} MHz ({sndOff / 1_000_000.0:+0.0;-0.0} MHz {mod})\nSwitch back to Video (B/W) anytime.";
                TxtAnalogStandby.Visibility = Visibility.Visible;
            }
            else
            {
                ImgAnalogVideo.Visibility = Visibility.Visible;
                TxtAnalogStandby.Text = $"Starting Analog TV @ {mhz:F2} MHz...";
                TxtAnalogStandby.Visibility = Visibility.Visible;
            }

            await Task.Run(() => _engine.StartAnalogTv(hz, std, input, amux, rtlAudioOnly));
            TxtAnalogStatus.Text = rtlAudioOnly
                ? $"Audio-Only @ {(hz + AnalogChannelPlan.GetSoundOffsetHz(std, hz)) / 1_000_000.0:F2} MHz ({AnalogChannelPlan.GetStandardLabel(std)})"
                : $"Active @ {mhz:F2} MHz ({AnalogChannelPlan.GetStandardLabel(std)})";
        }
        catch (Exception ex)
        {
            TxtAnalogStandby.Text = $"Failed to start Analog TV: {ex.Message}";
            TxtAnalogStandby.Visibility = Visibility.Visible;
            MessageBox.Show(ex.Message, "WinDvb Analog TV", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _hwBusy = false; }
    }

    private void OnRtlOutputModeChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || !_analogUiInit) return;
        if (_engine.Analog.IsActive && !_engine.Analog.IsScanning && !_hwBusy)
        {
            string raw = (TxtAnalogFreq.Text ?? "471.25").Trim().Replace(',', '.');
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz))
                mhz = 471.25;
            StartAnalogFrequency(Math.Clamp(mhz, 42.0, 864.0));
        }
    }

    private void ApplyAnalogRtlOptions()
    {
        _engine.Analog.RtlInvertVideo = ChkAnalogInvert?.IsChecked == true;
        _engine.Analog.RtlLineScope = ChkAnalogScope?.IsChecked == true;
        _engine.Analog.RtlNoiseReduction = ChkAnalogNr?.IsChecked == true;
        double hh = SldAnalogHHold?.Value ?? 0.0;
        _engine.Analog.RtlHHoldPct = hh;
        if (TxtAnalogHHold != null)
            TxtAnalogHHold.Text = $"{hh:+0.00;-0.00;0.00}%";
    }

    private void OnAnalogRtlOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || !_analogUiInit) return;
        ApplyAnalogRtlOptions();
    }

    private async void OnAnalogStopClick(object sender, RoutedEventArgs e)
    {
        if (_hwBusy) return;
        _hwBusy = true;
        try
        {
            await Task.Run(() => _engine.StopAnalog());
            TxtAnalogStandby.Text = "Analog TV stopped. Press Start to capture.";
            TxtAnalogStandby.Visibility = Visibility.Visible;
            TxtAnalogStatus.Text = "Stopped";
            PbAnalogScan.Value = 0;
        }
        finally { _hwBusy = false; }
    }

    private async void OnAnalogScanClick(object sender, RoutedEventArgs e)
    {
        if (_hwBusy) return;
        _hwBusy = true;
        try
        {
            StopDirectShowCapture();
            StopPlayer();
            var std = GetSelectedAnalogStd();
            ImgAnalogVideo.Visibility = Visibility.Visible;
            TxtAnalogStandby.Text = $"Scanning {AnalogChannelPlan.GetStandardLabel(std)} channels...";
            TxtAnalogStandby.Visibility = Visibility.Visible;
            TxtAnalogStatus.Text = $"Scanning {AnalogChannelPlan.GetStandardLabel(std)} channels...";
            await Task.Run(() => _engine.StartAnalogScan(std));
        }
        catch (Exception ex)
        {
            TxtAnalogStandby.Text = $"Analog scan failed: {ex.Message}";
            TxtAnalogStandby.Visibility = Visibility.Visible;
            MessageBox.Show(ex.Message, "WinDvb Analog TV", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _hwBusy = false; }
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
        if (_analogDirectShowMode)
        {
            if (_dshowPlayer == null)
            {
                MessageBox.Show("DirectShow capture is not active.", "WinDvb Snapshot", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "WinDvb");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, $"WinDvb_Capture_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                bool ok = _dshowPlayer.TakeSnapshot(0, file, 0, 0);
                TxtAnalogStatus.Text = ok ? $"Saved local snapshot: {Path.GetFileName(file)}" : "Snapshot failed (no active video frame).";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "WinDvb Snapshot", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return;
        }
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
        if (_dshowPlayer != null) _dshowPlayer.Volume = (int)Math.Clamp(SldAnalogVol.Value, 0, 100);
    }

    private void OnAnalogMuteClick(object sender, RoutedEventArgs e)
    {
        _analogMuted = !_analogMuted;
        BtnAnalogMute.Content = _analogMuted ? "🔇" : "🔊";
        _engine.Analog.SetAudioVolume((float)(SldAnalogVol.Value / 100.0), _analogMuted);
        if (_dshowPlayer != null) _dshowPlayer.Mute = _analogMuted;
    }

    private void OnAnalogClearListClick(object sender, RoutedEventArgs e)
    {
        _engine.Analog.ClearChannels();
        ReloadSavedAnalogList(force: true);
    }

    private void OnAnalogChannelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_hwBusy) return;
        if (LstAnalogChannels.SelectedItem is SavedAnalogChannel ch)
        {
            if (Enum.TryParse<AnalogVideoStandard>(ch.Standard, out var chStd))
            {
                _analogPresetSyncing = true;
                try
                {
                    for (int i = 0; i < CmbAnalogStd.Items.Count; i++)
                    {
                        if (CmbAnalogStd.Items[i] is ComboBoxItem ci && string.Equals(ci.Tag as string, chStd.ToString(), StringComparison.OrdinalIgnoreCase))
                        {
                            CmbAnalogStd.SelectedIndex = i;
                            break;
                        }
                    }
                }
                finally { _analogPresetSyncing = false; }
                PopulateAnalogChannelPresets(ch.FrequencyHz);
            }
            StartAnalogFrequency(ch.FrequencyMhz);
        }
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
        if (_analogDirectShowMode)
        {
            TxtAnalogModeBadge.Text = "DIRECTSHOW / UVC";
            return;
        }
        var a = _engine.Analog.GetSnapshot();
        TxtAnalogResFps.Text = a.Mode switch
        {
            AnalogCaptureMode.RtlExperimentalAudioOnly => $"{a.SoundCarrierHz / 1_000_000.0:F2} MHz · {a.SoundModulation}",
            _ when a.Active => $"{a.Width}×{a.Height} · {a.Fps:F1} FPS",
            _ => "IDLE"
        };
        TxtAnalogModeBadge.Text = a.Mode switch
        {
            AnalogCaptureMode.Tm6010Hardware => "TM6010 HW COLOR",
            AnalogCaptureMode.RtlExperimentalEnvelope => "RTL B/W VIDEO",
            AnalogCaptureMode.RtlExperimentalAudioOnly => "RTL TV AUDIO",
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
