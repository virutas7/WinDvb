using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinDvb.App.Localization;
using WinDvb.Core.Radio;

namespace WinDvb.App;

public partial class MainWindow
{
    private bool _radioUiInit;
    private bool _radioMuted;
    private bool _fmSliderUpdating;
    private double _pendingFmMhz;
    private DispatcherTimer? _fmTuneDebounce;
    private Rectangle[]? _radioSpecBars;
    private string _lastFmListSig = "";
    private string _lastDabListSig = "";
    private string _lastIsdbtListSig = "";

    private void InitRadioTabUi()
    {
        if (!_radioUiInit)
        {
            _radioUiInit = true;
            CmbDabChannel.Items.Clear();
            foreach (var ch in DabConstants.BandIIIChannels)
            {
                CmbDabChannel.Items.Add(new ComboBoxItem
                {
                    Content = $"{ch.Name}  ({ch.FrequencyHz / 1_000_000.0:F3} MHz)",
                    Tag = ch.Name
                });
            }
            // Default to 11B (218.640 MHz)
            CmbDabChannel.SelectedIndex = 25;

            CmbIsdbtChannel.Items.Clear();
            foreach (var ch in IsdbtConstants.UhfChannels)
            {
                CmbIsdbtChannel.Items.Add(new ComboBoxItem
                {
                    Content = $"Ch {ch.Channel}  ({ch.FrequencyHz / 1_000_000.0:F3} MHz)",
                    Tag = ch.Channel
                });
            }
            CmbIsdbtChannel.SelectedIndex = 9; // Ch 23 (527.143 MHz)
        }
        ReloadSavedRadioLists(force: true);
    }

    private void OnRadioSubBandChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        bool isFm = RbRadioFm.IsChecked == true;
        bool isDab = RbRadioDab.IsChecked == true;
        bool isIsdbt = RbRadioIsdbt.IsChecked == true;
        PanelRadioFm.Visibility = isFm ? Visibility.Visible : Visibility.Collapsed;
        PanelRadioDab.Visibility = isDab ? Visibility.Visible : Visibility.Collapsed;
        PanelRadioIsdbt.Visibility = isIsdbt ? Visibility.Visible : Visibility.Collapsed;
        LstFmStations.Visibility = isFm ? Visibility.Visible : Visibility.Collapsed;
        LstDabServices.Visibility = isDab ? Visibility.Visible : Visibility.Collapsed;
        LstIsdbtChannels.Visibility = isIsdbt ? Visibility.Visible : Visibility.Collapsed;
        if (!isFm) _fmTuneDebounce?.Stop();
        TxtRadioListHeader.Text = isFm ? Strings.Instance.SavedFmStations : (isDab ? Strings.Instance.SavedDabServices : Strings.Instance.SavedIsdbtChannels);
    }

    private void OnFmFreqKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OnFmTuneClick(sender, e);
            e.Handled = true;
        }
    }

    private void OnRadioSpectrumMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_engine.Radio.Mode != RadioBandMode.Fm) return;
        TuneFromSpectrumX(e.GetPosition(RadioSpectrumCanvas).X);
    }

    private void OnRadioSpectrumMouseMove(object sender, MouseEventArgs e)
    {
        if (_engine.Radio.Mode != RadioBandMode.Fm) return;
        double w = Math.Max(10, RadioSpectrumCanvas.ActualWidth);
        double rel = Math.Clamp(e.GetPosition(RadioSpectrumCanvas).X / w, 0.0, 1.0);
        double offsetMhz = (rel - 0.5) * 0.96; // ±480 kHz live FFT span
        double targetMhz = Math.Clamp(Math.Round(SldFmFreq.Value + offsetMhz, 1), 87.5, 108.0);
        RadioSpectrumCanvas.ToolTip = $"{targetMhz:F1} MHz · Click to tune · Scroll ±0.1 MHz";
        if (e.LeftButton == MouseButtonState.Pressed)
            TuneFromSpectrumX(e.GetPosition(RadioSpectrumCanvas).X);
    }

    private void OnRadioSpectrumMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_engine.Radio.Mode != RadioBandMode.Fm) return;
        double delta = e.Delta > 0 ? 0.1 : -0.1;
        SldFmFreq.Value = Math.Clamp(Math.Round(SldFmFreq.Value + delta, 1), 87.5, 108.0);
        e.Handled = true;
    }

    private void TuneFromSpectrumX(double x)
    {
        double w = Math.Max(10, RadioSpectrumCanvas.ActualWidth);
        double rel = Math.Clamp(x / w, 0.0, 1.0);
        double offsetMhz = (rel - 0.5) * 0.96;
        double mhz = Math.Clamp(Math.Round(SldFmFreq.Value + offsetMhz, 1), 87.5, 108.0);
        if (Math.Abs(mhz - SldFmFreq.Value) >= 0.09)
            SldFmFreq.Value = mhz;
    }

    private void OnFmSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _fmSliderUpdating) return;
        double mhz = Math.Round(SldFmFreq.Value, 1);
        TxtFmFreq.Text = mhz.ToString("F1", CultureInfo.InvariantCulture);
        TxtFmFreqInput.Text = mhz.ToString("F1", CultureInfo.InvariantCulture);
        if (_engine.Radio.Mode == RadioBandMode.Fm)
        {
            _pendingFmMhz = mhz;
            if (_fmTuneDebounce == null)
            {
                _fmTuneDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
                _fmTuneDebounce.Tick += (_, _) =>
                {
                    _fmTuneDebounce.Stop();
                    long hz = (long)Math.Round(_pendingFmMhz * 1_000_000.0);
                    _ = Task.Run(() => { try { _engine.Radio.TuneFm(hz); } catch { } });
                };
            }
            _fmTuneDebounce.Stop();
            _fmTuneDebounce.Start();
        }
    }

    private void OnFmStepDown(object sender, RoutedEventArgs e)
    {
        SldFmFreq.Value = Math.Max(87.5, Math.Round(SldFmFreq.Value - 0.1, 1));
    }

    private void OnFmStepUp(object sender, RoutedEventArgs e)
    {
        SldFmFreq.Value = Math.Min(108.0, Math.Round(SldFmFreq.Value + 0.1, 1));
    }

    private void OnFmTuneClick(object sender, RoutedEventArgs e)
    {
        string raw = (TxtFmFreqInput.Text ?? "92.9").Trim().Replace(',', '.');
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz))
            mhz = SldFmFreq.Value;
        mhz = Math.Clamp(Math.Round(mhz, 1), 64.0, 108.0);
        TuneFmFrequency(mhz);
    }

    private async void TuneFmFrequency(double mhz)
    {
        if (_hwBusy) return;
        _hwBusy = true;
        _fmSliderUpdating = true;
        SldFmFreq.Value = Math.Clamp(mhz, 87.5, 108.0);
        TxtFmFreq.Text = mhz.ToString("F1", CultureInfo.InvariantCulture);
        TxtFmFreqInput.Text = mhz.ToString("F1", CultureInfo.InvariantCulture);
        _fmSliderUpdating = false;

        try
        {
            StopPlayer();
            long hz = (long)Math.Round(mhz * 1_000_000.0);
            TxtRadioScanStatus.Text = $"Tuning FM {mhz:F1} MHz...";
            await Task.Run(() => _engine.StartFmRadio(hz));
            ApplyCurrentRadioAudioAndGain();
            TxtRadioScanStatus.Text = $"FM {mhz:F1} MHz";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb Radio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _hwBusy = false;
        }
    }

    private void OnFmScanClick(object sender, RoutedEventArgs e)
    {
        try
        {
            StopPlayer();
            _engine.StartFmBandScan(87.5, 108.0);
            TxtRadioScanStatus.Text = "Scanning FM band 87.5 – 108.0 MHz...";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb Radio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnFmSaveCurrentClick(object sender, RoutedEventArgs e)
    {
        _engine.Radio.SaveCurrentFmStation();
        ReloadSavedRadioLists(force: true);
    }

    private void OnFmStationSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstFmStations.SelectedItem is SavedFmStation st)
            TuneFmFrequency(st.FrequencyMhz);
    }

    private void OnDabTuneClick(object sender, RoutedEventArgs e)
    {
        string ch = (CmbDabChannel.SelectedItem as ComboBoxItem)?.Tag as string ?? "11B";
        TuneDabChannel(ch);
    }

    private async void TuneDabChannel(string ch)
    {
        if (_hwBusy) return;
        _hwBusy = true;
        try
        {
            StopPlayer();
            TxtDabChBig.Text = ch;
            TxtDabFreqBig.Text = $" · {DabConstants.GetFrequencyHz(ch) / 1_000_000.0:F3} MHz";
            TxtRadioScanStatus.Text = $"Tuning DAB {ch}...";
            await Task.Run(() => _engine.StartDabRadio(ch));
            ApplyCurrentRadioAudioAndGain();
            TxtRadioScanStatus.Text = $"DAB {ch}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb DAB+", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _hwBusy = false;
        }
    }

    private void OnDabScanClick(object sender, RoutedEventArgs e)
    {
        try
        {
            StopPlayer();
            _engine.StartDabBandScan();
            TxtRadioScanStatus.Text = "Scanning Band III (5A – 13F)...";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb DAB+", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnDabSelfTestClick(object sender, RoutedEventArgs e)
    {
        var (passed, summary) = DabFicDecoder.RunSelfTest();
        MessageBox.Show(
            $"ETSI EN 300 401 Mode I DAB/DAB+ Pipeline Self-Test:\n\n" +
            $"Result: {(passed ? "PASS (Bit-Exact)" : "FAIL")}\n" +
            $"Details: {summary}\n\n" +
            $"Verified: Depuncturing (PI_16/PI_15/PI_X) -> 64-state Rate-1/4 Viterbi -> PRBS -> CRC-16-CCITT -> FIG 0/1, 0/2, 1/0, 1/1.",
            "WinDvb DAB+ Engine Verification",
            MessageBoxButton.OK,
            passed ? MessageBoxImage.Information : MessageBoxImage.Error);
    }

    private void OnDabServiceSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstDabServices.SelectedItem is SavedDabService svc)
            TuneDabChannel(svc.Channel);
    }

    private void OnIsdbtTuneClick(object sender, RoutedEventArgs e)
    {
        int ch = (CmbIsdbtChannel.SelectedItem as ComboBoxItem)?.Tag is int c ? c : 23;
        TuneIsdbtChannel(ch);
    }

    private async void TuneIsdbtChannel(int ch)
    {
        if (_hwBusy) return;
        _hwBusy = true;
        try
        {
            StopPlayer();
            TxtIsdbtChBig.Text = $"Ch {ch}";
            TxtIsdbtFreqBig.Text = $" · {IsdbtConstants.GetFrequencyHz(ch) / 1_000_000.0:F3} MHz";
            TxtRadioScanStatus.Text = $"Tuning ISDB-T Ch {ch}...";
            await Task.Run(() => _engine.StartIsdbt1Seg(ch));
            ApplyCurrentRadioAudioAndGain();
            TxtRadioScanStatus.Text = $"ISDB-T Ch {ch}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb ISDB-T 1-Seg", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _hwBusy = false;
        }
    }

    private void OnIsdbtScanClick(object sender, RoutedEventArgs e)
    {
        try
        {
            StopPlayer();
            _engine.StartIsdbt1SegScan(14, 69);
            TxtRadioScanStatus.Text = "Scanning ISDB-T 1-Seg UHF (Ch 14–69)...";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb ISDB-T 1-Seg", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnIsdbtSelfTestClick(object sender, RoutedEventArgs e)
    {
        var (passed, summary) = IsdbtOfdmEngine.RunSelfTest();
        MessageBox.Show(
            $"ARIB STD-B31 / ABNT NBR 15601 ISDB-T 1-Seg Mode 3 Self-Test:\n\n" +
            $"Result: {(passed ? "PASS (Bit-Exact)" : "FAIL")}\n" +
            $"Details: {summary}\n\n" +
            $"Verified: 2.031746 MS/s Mode 3 2048-FFT -> Cyclic-Prefix GI auto-detect -> +125 Hz offset estimation -> 204-bit TMCC sync & Layer A parameter decoding.",
            "WinDvb ISDB-T 1-Seg Verification",
            MessageBoxButton.OK,
            passed ? MessageBoxImage.Information : MessageBoxImage.Error);
    }

    private void OnIsdbtChannelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstIsdbtChannels.SelectedItem is SavedIsdbtChannel ch)
            TuneIsdbtChannel(ch.Channel);
    }

    private void OnRadioStopClick(object sender, RoutedEventArgs e)
    {
        _fmTuneDebounce?.Stop();
        _engine.StopRadio();
        TxtRadioScanStatus.Text = "Stopped";
    }

    private void OnRadioClearListClick(object sender, RoutedEventArgs e)
    {
        if (RbRadioFm.IsChecked == true) _engine.Radio.ClearFmStations();
        else if (RbRadioDab.IsChecked == true) _engine.Radio.ClearDabServices();
        else _engine.Radio.ClearIsdbtChannels();
        ReloadSavedRadioLists(force: true);
    }

    private void OnRadioGainChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        bool agc = ChkRadioAgc.IsChecked == true;
        SldRadioGain.IsEnabled = !agc;
        try { _engine.Radio.SetGain(agc, SldRadioGain.Value); }
        catch (Exception ex) { TxtRadioScanStatus.Text = ex.Message; }
    }

    private void OnRadioGainSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || ChkRadioAgc.IsChecked == true) return;
        TxtRadioGainDb.Text = $"{SldRadioGain.Value:F1} dB";
        try { _engine.Radio.SetGain(false, SldRadioGain.Value); }
        catch (Exception ex) { TxtRadioScanStatus.Text = ex.Message; }
    }

    private void OnRadioVolChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        TxtRadioVol.Text = $"{(int)SldRadioVol.Value}%";
        _engine.Radio.SetAudioVolume((float)(SldRadioVol.Value / 100.0), _radioMuted);
    }

    private void OnRadioMuteClick(object sender, RoutedEventArgs e)
    {
        _radioMuted = !_radioMuted;
        BtnRadioMute.Content = _radioMuted ? "🔇" : "🔊";
        _engine.Radio.SetAudioVolume((float)(SldRadioVol.Value / 100.0), _radioMuted);
    }

    private void OnFmOptionChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        int deEmp = (CmbDeEmp.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "75" ? 75 : 50;
        _engine.Radio.SetFmOptions(ChkFmMono.IsChecked == true, deEmp);
    }

    private void ApplyCurrentRadioAudioAndGain()
    {
        _engine.Radio.SetAudioVolume((float)(SldRadioVol.Value / 100.0), _radioMuted);
        try { _engine.Radio.SetGain(ChkRadioAgc.IsChecked == true, SldRadioGain.Value); }
        catch (Exception ex) { TxtRadioScanStatus.Text = ex.Message; }
        int deEmp = (CmbDeEmp.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "75" ? 75 : 50;
        _engine.Radio.SetFmOptions(ChkFmMono.IsChecked == true, deEmp);
    }

    private void ReloadSavedRadioLists(bool force = false)
    {
        var fm = _engine.Radio.GetSavedFmStations();
        string fmSig = $"{fm.Count}:{string.Join(",", fm.Select(x => $"{x.FrequencyHz}:{x.Name}"))}";
        if (force || fmSig != _lastFmListSig)
        {
            _lastFmListSig = fmSig;
            LstFmStations.ItemsSource = fm;
        }

        var dab = _engine.Radio.GetSavedDabServices();
        string dabSig = $"{dab.Count}:{string.Join(",", dab.Select(x => $"{x.Channel}:{x.ServiceId}:{x.ServiceLabel}"))}";
        if (force || dabSig != _lastDabListSig)
        {
            _lastDabListSig = dabSig;
            LstDabServices.ItemsSource = dab;
        }

        var isdbt = _engine.Radio.GetSavedIsdbtChannels();
        string isdbtSig = $"{isdbt.Count}:{string.Join(",", isdbt.Select(x => $"{x.Channel}:{x.GuardInterval}:{x.Modulation}"))}";
        if (force || isdbtSig != _lastIsdbtListSig)
        {
            _lastIsdbtListSig = isdbtSig;
            LstIsdbtChannels.ItemsSource = isdbt;
        }
    }

    private void RefreshRadioUiTick()
    {
        var r = _engine.Radio.GetSnapshot();
        TxtRadioGainDb.Text = $"{r.GainDb:F1} dB";
        PbRadioScan.Value = r.ScanPct;
        if (!string.IsNullOrEmpty(r.ScanText)) TxtRadioScanStatus.Text = r.ScanText;

        if (r.Mode == RadioBandMode.Fm)
        {
            TxtFmFreq.Text = r.FrequencyMhz.ToString("F1", CultureInfo.InvariantCulture);
            TxtFmSnr.Text = $"{r.SnrDb:F1} dB";
            TxtFmDbfs.Text = $"{r.SignalDbfs:F1} dBFS ({r.ClipPct:F1}%)";
            PbVuL.Value = r.AudioLevelL;
            PbVuR.Value = r.AudioLevelR;

            bool st = r.StereoPilotLocked && !r.ForceMono;
            TxtPillStereo.Text = st ? "STEREO" : "MONO";
            TxtPillStereo.Foreground = st ? BrushGreen : BrushSlate;
            PillFmStereo.BorderBrush = st ? BrushGreen : BrushBorderDim2;

            var rds = r.Rds;
            TxtPillRds.Text = rds.Synced ? $"RDS {rds.QualityPct:F0}%" : "RDS —";
            TxtPillRds.Foreground = rds.Synced ? BrushCyan : BrushSlate;
            PillRdsSync.BorderBrush = rds.Synced ? BrushCyan : BrushBorderDim2;

            TxtRdsPs.Text = !string.IsNullOrWhiteSpace(rds.PsName) ? rds.PsName : (r.Active ? "LISTENING" : "READY");
            TxtRdsRt.Text = !string.IsNullOrWhiteSpace(rds.RadioText) ? rds.RadioText : (rds.Synced ? "RDS locked — waiting for RadioText (Group 2A/2B)..." : "Waiting for 57 kHz RDS subcarrier...");
            TxtRdsPi.Text = $"PI: {(string.IsNullOrEmpty(rds.PiHex) ? "----" : rds.PiHex)}";
            TxtRdsPty.Text = $"PTY: {(string.IsNullOrEmpty(rds.Pty) ? "—" : rds.Pty)}";
            TxtRdsMeta.Text = $"{(rds.IsMusic ? "MUSIC" : "SPEECH")}{(rds.TrafficProgram ? " · TP" : "")}{(rds.TrafficAnnouncement ? " · TA!" : "")}";
            TxtRdsStats.Text = $"RDS Quality: {rds.QualityPct:F0}% · Groups: {rds.GoodGroups} · CT: {(string.IsNullOrEmpty(rds.ClockTimeUtc) ? "—" : rds.ClockTimeUtc)}";
            TxtRdsAf.Text = rds.AlternativeFreqsMhz.Count > 0 ? $"AF: {string.Join(", ", rds.AlternativeFreqsMhz.Take(5).Select(f => $"{f:F1}"))}" : "";
        }
        else if (r.Mode == RadioBandMode.Dab)
        {
            TxtDabChBig.Text = r.DabChannel;
            TxtDabFreqBig.Text = $" · {r.FrequencyMhz:F3} MHz";
            TxtDabEnsemble.Text = !string.IsNullOrWhiteSpace(r.DabEnsembleLabel) ? r.DabEnsembleLabel : (r.DabTimeSync ? "Syncing FIC..." : "No Ensemble");
            TxtDabEid.Text = $"EId: {(string.IsNullOrEmpty(r.DabEnsembleIdHex) ? "----" : r.DabEnsembleIdHex)}";
            TxtDabSnr.Text = $"{r.DabSnrDb:F1} dB";
            TxtDabOffset.Text = $"{r.DabFreqOffsetHz:+0.0;-0.0;0.0} Hz";
            TxtDabCrc.Text = $"{r.DabFicCrcPass} / {r.DabFicCrcPass + r.DabFicCrcFail}";
            TxtDabDbfs.Text = $"{r.SignalDbfs:F1} dBFS";

            bool sync = r.DabFicSync || r.DabTimeSync;
            TxtPillDabSync.Text = r.DabFicSync ? "FIC LOCK" : (r.DabTimeSync ? "OFDM SYNC" : "NO SYNC");
            TxtPillDabSync.Foreground = sync ? BrushGreen : BrushSlate;
            PillDabSync.BorderBrush = sync ? BrushGreen : BrushBorderDim2;
        }
        else if (r.Mode == RadioBandMode.Isdbt)
        {
            TxtIsdbtChBig.Text = $"Ch {r.IsdbtChannel}";
            TxtIsdbtFreqBig.Text = $" · {r.FrequencyMhz:F3} MHz";
            TxtIsdbtSnr.Text = $"{r.IsdbtSnrDb:F1} dB";
            TxtIsdbtGi.Text = r.IsdbtGuardInterval;
            TxtIsdbtModCr.Text = r.IsdbtTmccLocked ? $"{r.IsdbtModulation} {r.IsdbtCodeRate}" : "—";
            TxtIsdbtOffset.Text = $"{r.IsdbtFreqOffsetHz:+0.0;-0.0;0.0} Hz";
            TxtIsdbtTmcc.Text = r.IsdbtTmccLocked ? $"TMCC OK ({r.IsdbtTmccFrames})" : "TMCC: —";

            bool sync = r.IsdbtTmccLocked || r.IsdbtOfdmSync;
            TxtPillIsdbtSync.Text = r.IsdbtTmccLocked ? "TMCC LOCK" : (r.IsdbtOfdmSync ? "OFDM SYNC" : "NO SYNC");
            TxtPillIsdbtSync.Foreground = sync ? BrushGreen : BrushSlate;
            PillIsdbtSync.BorderBrush = sync ? BrushGreen : BrushBorderDim2;
        }

        RenderRadioSpectrum(r.SpectrumBins);
        ReloadSavedRadioLists(force: false);
    }

    private void RenderRadioSpectrum(float[] bins)
    {
        if (bins == null || bins.Length == 0) return;

        double w = RadioSpectrumCanvas.ActualWidth > 10 ? RadioSpectrumCanvas.ActualWidth : 640;
        double h = RadioSpectrumCanvas.ActualHeight > 10 ? RadioSpectrumCanvas.ActualHeight : 94;
        double step = w / bins.Length;
        double barW = Math.Max(2.0, step - 2.0);
        double maxBarH = Math.Max(10.0, h - 6.0);

        // GPU-accelerated ScaleTransform pool (zero Height/Canvas.Top layout thrash per tick!)
        if (_radioSpecBars == null || _radioSpecBars.Length != bins.Length)
        {
            RadioSpectrumCanvas.Children.Clear();
            _radioSpecBars = new Rectangle[bins.Length];
            for (int i = 0; i < bins.Length; i++)
            {
                var r = new Rectangle
                {
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = BrushCyan,
                    Height = maxBarH,
                    Width = barW,
                    RenderTransformOrigin = new Point(0.5, 1.0),
                    RenderTransform = new ScaleTransform(1.0, 0.05)
                };
                Canvas.SetLeft(r, i * step);
                Canvas.SetTop(r, h - maxBarH);
                _radioSpecBars[i] = r;
                RadioSpectrumCanvas.Children.Add(r);
            }
        }

        for (int i = 0; i < bins.Length; i++)
        {
            double pct = Math.Clamp(bins[i], 3.0, 100.0) / 100.0;
            var rect = _radioSpecBars[i];
            rect.Width = barW;
            rect.Fill = pct > 0.7 ? BrushGreen : BrushCyan;
            Canvas.SetLeft(rect, i * step);
            if (rect.RenderTransform is ScaleTransform st)
                st.ScaleY = Math.Max(0.03, pct);
        }
    }
}
