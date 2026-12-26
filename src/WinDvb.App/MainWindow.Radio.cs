using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WinDvb.Core.Radio;

namespace WinDvb.App;

public partial class MainWindow
{
    private bool _radioUiInit;
    private bool _radioMuted;
    private bool _fmSliderUpdating;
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
        TxtRadioListHeader.Text = isFm ? "Saved FM Stations" : (isDab ? "Saved DAB / DAB+ Services" : "Saved ISDB-T 1-Seg Channels");
    }

    private void OnFmSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _fmSliderUpdating) return;
        double mhz = Math.Round(SldFmFreq.Value, 1);
        TxtFmFreq.Text = mhz.ToString("F1", CultureInfo.InvariantCulture);
        TxtFmFreqInput.Text = mhz.ToString("F1", CultureInfo.InvariantCulture);
        if (_engine.Radio.Mode == RadioBandMode.Fm)
        {
            try { _engine.Radio.TuneFm((long)Math.Round(mhz * 1_000_000.0)); } catch { }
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

    private void TuneFmFrequency(double mhz)
    {
        _fmSliderUpdating = true;
        SldFmFreq.Value = Math.Clamp(mhz, 87.5, 108.0);
        TxtFmFreq.Text = mhz.ToString("F1", CultureInfo.InvariantCulture);
        TxtFmFreqInput.Text = mhz.ToString("F1", CultureInfo.InvariantCulture);
        _fmSliderUpdating = false;

        try
        {
            StopPlayer();
            _engine.StartFmRadio((long)Math.Round(mhz * 1_000_000.0));
            ApplyCurrentRadioAudioAndGain();
            TxtRadioScanStatus.Text = $"Tuned FM {mhz:F1} MHz";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb Radio", MessageBoxButton.OK, MessageBoxImage.Warning);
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

    private void TuneDabChannel(string ch)
    {
        try
        {
            StopPlayer();
            _engine.StartDabRadio(ch);
            ApplyCurrentRadioAudioAndGain();
            TxtDabChBig.Text = ch;
            TxtDabFreqBig.Text = $" · {DabConstants.GetFrequencyHz(ch) / 1_000_000.0:F3} MHz";
            TxtRadioScanStatus.Text = $"Tuned DAB {ch}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb DAB+", MessageBoxButton.OK, MessageBoxImage.Warning);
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

    private void TuneIsdbtChannel(int ch)
    {
        try
        {
            StopPlayer();
            _engine.StartIsdbt1Seg(ch);
            ApplyCurrentRadioAudioAndGain();
            TxtIsdbtChBig.Text = $"Ch {ch}";
            TxtIsdbtFreqBig.Text = $" · {IsdbtConstants.GetFrequencyHz(ch) / 1_000_000.0:F3} MHz";
            TxtRadioScanStatus.Text = $"Tuned ISDB-T 1-Seg Ch {ch}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinDvb ISDB-T 1-Seg", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        _engine.Radio.SetGain(agc, SldRadioGain.Value);
    }

    private void OnRadioGainSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || ChkRadioAgc.IsChecked == true) return;
        TxtRadioGainDb.Text = $"{SldRadioGain.Value:F1} dB";
        _engine.Radio.SetGain(false, SldRadioGain.Value);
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
        _engine.Radio.SetGain(ChkRadioAgc.IsChecked == true, SldRadioGain.Value);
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
            TxtPillStereo.Foreground = new SolidColorBrush(st ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x64, 0x74, 0x8B));
            PillFmStereo.BorderBrush = new SolidColorBrush(st ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x28, 0x35, 0x4D));

            var rds = r.Rds;
            TxtPillRds.Text = rds.Synced ? $"RDS {rds.QualityPct:F0}%" : "RDS —";
            TxtPillRds.Foreground = new SolidColorBrush(rds.Synced ? Color.FromRgb(0x22, 0xD3, 0xEE) : Color.FromRgb(0x64, 0x74, 0x8B));
            PillRdsSync.BorderBrush = new SolidColorBrush(rds.Synced ? Color.FromRgb(0x22, 0xD3, 0xEE) : Color.FromRgb(0x28, 0x35, 0x4D));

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
            TxtPillDabSync.Foreground = new SolidColorBrush(sync ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x64, 0x74, 0x8B));
            PillDabSync.BorderBrush = new SolidColorBrush(sync ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x28, 0x35, 0x4D));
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
            TxtPillIsdbtSync.Foreground = new SolidColorBrush(sync ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x64, 0x74, 0x8B));
            PillIsdbtSync.BorderBrush = new SolidColorBrush(sync ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x28, 0x35, 0x4D));
        }

        RenderRadioSpectrum(r.SpectrumBins);
        ReloadSavedRadioLists(force: false);
    }

    private void RenderRadioSpectrum(float[] bins)
    {
        RadioSpectrumCanvas.Children.Clear();
        if (bins == null || bins.Length == 0) return;

        double w = RadioSpectrumCanvas.ActualWidth > 10 ? RadioSpectrumCanvas.ActualWidth : 640;
        double h = RadioSpectrumCanvas.ActualHeight > 10 ? RadioSpectrumCanvas.ActualHeight : 94;
        double barW = Math.Max(2.0, (w / bins.Length) - 2.0);

        for (int i = 0; i < bins.Length; i++)
        {
            double pct = Math.Clamp(bins[i], 3.0, 100.0) / 100.0;
            double bh = Math.Max(3.0, pct * (h - 6.0));
            var rect = new Rectangle
            {
                Width = barW,
                Height = bh,
                RadiusX = 2,
                RadiusY = 2,
                Fill = new SolidColorBrush(pct > 0.7 ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x22, 0xD3, 0xEE))
            };
            Canvas.SetLeft(rect, i * (w / bins.Length));
            Canvas.SetTop(rect, h - bh);
            RadioSpectrumCanvas.Children.Add(rect);
        }
    }
}
