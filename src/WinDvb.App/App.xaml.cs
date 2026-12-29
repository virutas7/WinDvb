using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using WinDvb.App.Localization;
using WinDvb.Core.Analog;
using WinDvb.Core.Drivers;
using WinDvb.Core.Drivers.Af9035;
using WinDvb.Core.Drivers.Tm6010;
using WinDvb.Core.Radio;
using WinDvb.Core.Server;
using WinDvb.Core.Services;
using WinDvb.Core.Ts;
using WinDvb.Core.Usb;

namespace WinDvb.App;

public partial class App : Application
{
    public Stopwatch StartupWatch { get; } = Stopwatch.StartNew();
    public AppSettings Settings { get; private set; } = new();
    public TelemetryService? Telemetry { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            RunSelfTestsAndExit();
            return;
        }

        if (e.Args.Any(a => a.Equals("--test-hvr900h", StringComparison.OrdinalIgnoreCase)))
        {
            RunLiveHvr900hTestAndExit();
            return;
        }

        if (e.Args.Any(a => a.Equals("--test-rtl-analog", StringComparison.OrdinalIgnoreCase)))
        {
            RunLiveRtlAnalogTestAndExit();
            return;
        }

        if (e.Args.Any(a => a.Equals("--install-driver", StringComparison.OrdinalIgnoreCase)))
        {
            Settings = AppSettings.Load();
            Strings.Instance.Language = Settings.Language;
            ushort? vid = ParseHexArg(e.Args, "--vid=");
            ushort? pid = ParseHexArg(e.Args, "--pid=");
            bool auto = e.Args.Any(a => a.Equals("--auto", StringComparison.OrdinalIgnoreCase));
            var win = new DriverInstallWindow(vid, pid, auto);
            MainWindow = win;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            win.Show();
            return;
        }

        Settings = AppSettings.Load();
        Strings.Instance.Language = Settings.Language;
        Telemetry = new TelemetryService(Settings, WinDvbEngine.CurrentVersion);

        DispatcherUnhandledException += OnUnhandledUiException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledDomainException;

        // Ingest installer completion marker once and record session start off the critical UI path
        _ = Task.Run(() =>
        {
            Telemetry?.CheckAndIngestPendingInstallMeta();
            Telemetry?.RecordSessionStart();
        });

        bool showOnboarding = !Settings.FirstRunCompleted ||
                              e.Args.Any(a => a.Equals("--onboarding", StringComparison.OrdinalIgnoreCase));

        // Prevent WPF from auto-shutting down when OnboardingWindow (the only window) closes before MainWindow opens
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        if (showOnboarding)
        {
            var wizard = new OnboardingWindow(Settings, Telemetry);
            bool? ok = wizard.ShowDialog();
            if (ok != true)
            {
                Shutdown();
                return;
            }
        }

        // Restart timer after onboarding so startup_perf measures true MainWindow load latency
        StartupWatch.Restart();

        // Show main window IMMEDIATELY — LibVLC & USB scan initialize asynchronously inside MainWindow
        var main = new MainWindow(Settings, Telemetry, StartupWatch);
        MainWindow = main;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        main.Show();
    }

    private static ushort? ParseHexArg(string[] args, string prefix)
    {
        var hit = args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (hit == null) return null;
        return ushort.TryParse(hit[prefix.Length..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort v) ? v : null;
    }

    private void OnUnhandledUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Telemetry?.RecordError("ui_dispatcher", e.Exception);
        MessageBox.Show(
            e.Exception.Message,
            "WinDvb — Unexpected Error",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }

    private void OnUnhandledDomainException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            Telemetry?.RecordError("app_domain", ex);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { Telemetry?.Dispose(); } catch { }
        base.OnExit(e);
    }

    private void RunSelfTestsAndExit()
    {
        var lines = new List<string>();
        bool allOk = true;

        void Check(string name, (bool Passed, string Summary) res)
        {
            allOk &= res.Passed;
            lines.Add($"[{(res.Passed ? "PASS" : "FAIL")}] {name}: {res.Summary}");
        }

        Check("MpegTsEngine (CRC-32 + >64KB Align)", MpegTsEngine.RunSelfTest());
        Check("Af9035Device (Checksum + Firmwares)", Af9035Device.RunSelfTest());
        Check("Tm6010IsochDemuxer (Audio BE2LE + BT.601 + XC3028 FW)", Tm6010IsochDemuxer.RunSelfTest());
        Check("DabFicDecoder (ETSI EN 300 401 Mode I)", DabFicDecoder.RunSelfTest());
        Check("IsdbtOfdmEngine (Mode 3 GI + TMCC)", IsdbtOfdmEngine.RunSelfTest());
        Check("UsbDriverInstaller (WinUSB+libusbK INF/CAT/Sign)", UsbDriverInstaller.RunSelfTest());
        Check("DirectShowAnalogHelper (COM ICreateDevEnum)", DirectShowAnalogHelper.RunSelfTest());
        Check("UpdateService (Version + Dismiss + ZIP Self-Update)", UpdateService.RunSelfTest());
        Check("Localization (15 Languages + Auto-Detect + Fallback)", Strings.RunSelfTest());
        Check("TelemetryService (Sanitize + Dedup Window)", TelemetryService.RunSelfTest());
        Check("WinDvbEngine.BuildScanPlan (EU VHF+UHF + T2/C)", WinDvbEngine.RunScanPlanSelfTest());
        Check("AnalogEngine (11 World Standards + Full-Frame 4Q + Scan)", AnalogEngine.RunSelfTest());

        var phys = DvbDeviceRegistry.DiscoverAllPhysicalTuners();
        lines.Add($"[INFO] Physical USB Tuners Detected: {phys.Count}");
        foreach (var t in phys)
            lines.Add($"       - {t.Name} ({t.VidPid}) HwId={t.HardwareId} Current={t.CurrentDriverService} Required={t.RequiredDriver} Ready={t.IsDriverReady} ProblemCode={t.ProblemCode} NeedsLibUsbK={t.NeedsLibUsbK}");

        string report = string.Join(Environment.NewLine, lines);
        string outPath = Path.Combine(Path.GetTempPath(), "windvb_selftest.txt");
        File.WriteAllText(outPath, report);
        Console.WriteLine(report);
        Shutdown(allOk ? 0 : 1);
    }

    private void RunLiveHvr900hTestAndExit()
    {
        var lines = new List<string>();
        bool allOk = true;
        try
        {
            var devs = DvbDeviceRegistry.DiscoverDevices();
            lines.Add($"[INFO] DiscoverDevices count={devs.Count}");
            foreach (var d in devs)
                lines.Add($"       - {d.DisplayName} ({d.VendorId:X4}:{d.ProductId:X4}) Transport={d.Transport} Family={d.DriverFamily}");

            var hvr = devs.FirstOrDefault(d => d.DriverFamily == "TM6010");
            if (hvr == null)
            {
                lines.Add("[FAIL] No TM6010/HVR-900H discovered via LibUsbKDevice.EnumerateDevices()");
                allOk = false;
            }
            else
            {
                lines.Add($"[PASS] Discovered {hvr.DisplayName} ({hvr.VendorId:X4}:{hvr.ProductId:X4})");
                using var tmDev = new HauppaugeTm6010Device(hvr);
                tmDev.Open();
                lines.Add($"[PASS] Opened TM6010: {tmDev.DebugInfo}");
                uint effPkt = tmDev.Usb?.IsocInEndpoint?.EffectivePacketSize ?? 0;
                lines.Add($"[{(effPkt == 3072 ? "PASS" : "FAIL")}] Isoch EffectivePacketSize={effPkt} (expected 3072)");
                allOk &= effPkt == 3072;

                // 1) Analog TV test (2.5 s) + luma variance check
                int analogFrames = 0;
                double lastStdDev = 0;
                using (var analog = new AnalogEngine())
                {
                    analog.BgraFrameReady += (bgra, w, h) =>
                    {
                        Interlocked.Increment(ref analogFrames);
                        if (w > 0 && h > 0 && bgra.Length >= w * h * 4)
                        {
                            double sum = 0, sumSq = 0;
                            int samples = 0;
                            for (int i = 0; i < w * h * 4; i += 64)
                            {
                                double g = bgra[i + 1];
                                sum += g; sumSq += g * g; samples++;
                            }
                            if (samples > 0)
                            {
                                double mean = sum / samples;
                                lastStdDev = Math.Sqrt(Math.Max(0, sumSq / samples - mean * mean));
                            }
                        }
                    };
                    analog.StartTm6010(tmDev, 471_250_000L, AnalogVideoStandard.PAL_BG, AnalogInputSource.TV_Tuner, AudioMuxSource.SIF1);
                    Thread.Sleep(2500);
                    var snap = analog.GetSnapshot();
                    analog.Stop();
                    bool okAnalog = snap.FramesCount >= 50 && lastStdDev > 5.0;
                    lines.Add($"[{(okAnalog ? "PASS" : "FAIL")}] Analog TV 471.25 MHz: frames={snap.FramesCount} (cb={analogFrames}) {snap.Width}x{snap.Height} fps={snap.Fps} lumaStd={lastStdDev:F1} H={snap.HSyncLock} V={snap.VSyncLock} C={snap.ColorLock} Audio={snap.AudioRmsDbfs:F1}dBFS AGC={snap.AgcAgain}");
                    allOk &= okAnalog;
                }

                // 2) Hardware FM Radio test (2.5 s, INPUT1 + ConfigureFmSifAudio)
                using (var radio = new RadioEngine())
                {
                    radio.StartTm6010Fm(tmDev, 92_900_000L);
                    Thread.Sleep(2500);
                    var rsnap = radio.GetSnapshot();
                    long fmPkts = radio.Tm6010AudioPackets;
                    ushort fmEnv = radio.Tm6010AdcEnv;
                    radio.Stop();
                    double pktsPerSec = fmPkts / 2.5;
                    bool okFm = rsnap.Active && fmEnv > 0 && pktsPerSec >= 100;
                    lines.Add($"[{(okFm ? "PASS" : "FAIL")}] Hardware FM 92.9 MHz (INPUT1): active={rsnap.Active} env={fmEnv} pkts={fmPkts} ({pktsPerSec:F0}/s) rms={rsnap.AudioRmsDbfs:F1}dBFS snr={rsnap.SnrDb:F1}dB");
                    allOk &= okFm;
                }

                // 3) Analog TV 2nd pass (verify clean FM -> Analog transition with NO replug!)
                using (var analog2 = new AnalogEngine())
                {
                    analog2.StartTm6010(tmDev, 471_250_000L, AnalogVideoStandard.PAL_BG, AnalogInputSource.TV_Tuner, AudioMuxSource.SIF1);
                    Thread.Sleep(2200);
                    var snap2 = analog2.GetSnapshot();
                    analog2.Stop();
                    bool ok2 = snap2.FramesCount >= 40;
                    lines.Add($"[{(ok2 ? "PASS" : "FAIL")}] Analog TV 2nd Pass (FM->Analog): frames={snap2.FramesCount} {snap2.Width}x{snap2.Height} fps={snap2.Fps} Audio={snap2.AudioRmsDbfs:F1}dBFS");
                    allOk &= ok2;
                }
            }
        }
        catch (Exception ex)
        {
            lines.Add($"[FAIL] Exception: {ex}");
            allOk = false;
        }

        string report = string.Join(Environment.NewLine, lines);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "windvb_hvr900h_test.txt"), report);
        Console.WriteLine(report);
        Shutdown(allOk ? 0 : 1);
    }

    private void RunLiveRtlAnalogTestAndExit()
    {
        var lines = new List<string>();
        bool allOk = false;
        try
        {
            var devs = DvbDeviceRegistry.DiscoverDevices();
            var rtlInfo = devs.FirstOrDefault(d => string.Equals(d.DriverFamily, "RTL2832", StringComparison.OrdinalIgnoreCase));
            if (rtlInfo == null)
            {
                lines.Add("[FAIL] No RTL2832U / Blog V4 WinUSB device detected.");
            }
            else
            {
                lines.Add($"[INFO] Found: {rtlInfo.DisplayName}");
                using var rtl = new WinDvb.Core.Drivers.Rtl28xx.Rtl2832Device(rtlInfo);
                rtl.Open();
                bool biasSafe = rtl.BiasTeeSafelyOff;
                lines.Add($"[{(biasSafe ? "PASS" : "FAIL")}] RTL Open & Bias-T Safety: {rtl.DebugInfo} {rtl.ReadGpioDiagnostics()}");
                allOk = biasSafe;

                // 0) Real DVB-T Tune Bias-T safety check
                rtl.Tune(530_000_000L, 8_000_000, DeliverySystem.DVBT);
                bool dvbBiasSafe = rtl.BiasTeeSafelyOff;
                lines.Add($"[{(dvbBiasSafe ? "PASS" : "FAIL")}] RTL DVB-T Tune (530 MHz) Bias-T Safety: {rtl.ReadGpioDiagnostics()}");
                allOk &= dvbBiasSafe;

                using var analog = new AnalogEngine();
                byte[]? lastFrame = null;
                int lastW = 0, lastH = 0;
                int cbCount = 0;
                object fLock = new();
                analog.BgraFrameReady += (buf, w, h) =>
                {
                    lock (fLock)
                    {
                        if (lastFrame == null || lastFrame.Length != w * h * 4)
                            lastFrame = new byte[w * h * 4];
                        Buffer.BlockCopy(buf, 0, lastFrame, 0, w * h * 4);
                        lastW = w;
                        lastH = h;
                        cbCount++;
                    }
                };

                // 1) Full-frame live Video capture @ PAL E21 (471.25 MHz) with LineScope + NR enabled
                analog.RtlLineScope = true;
                analog.RtlNoiseReduction = true;
                analog.StartRtlExperimental(rtl, 471_250_000L, AnalogVideoStandard.PAL_BG);
                Thread.Sleep(2000);
                var snap = analog.GetSnapshot();
                analog.Stop();

                double qTl = 0, qTr = 0, qBl = 0, qBr = 0;
                byte[]? frameSnap;
                int fw, fh;
                lock (fLock) { frameSnap = lastFrame; fw = lastW; fh = lastH; }
                if (frameSnap != null && fw > 0 && fh > 0)
                    (qTl, qTr, qBl, qBr) = AnalogEngine.MeasureQuadrantCoverage(frameSnap, fw, fh);

                bool full4Q = fw == 384 && fh == 288 && snap.FramesCount >= 10 && qTl > 95 && qTr > 95 && qBl > 95 && qBr > 95;
                lines.Add($"[{(full4Q ? "PASS" : "FAIL")}] Live RTL Analog Video E21 (471.25 MHz, Scope+NR): frames={snap.FramesCount} (cb={cbCount}) {fw}x{fh} fps={snap.Fps} 4Q={qTl:F1}/{qTr:F1}/{qBl:F1}/{qBr:F1}% ADC={snap.AdcEnv}");
                allOk &= full4Q;

                // 2) Live Video -> Audio-Only switch @ E21 sound carrier (476.75 MHz, +5.5 MHz FM)
                analog.StartRtlAudioOnly(rtl, 471_250_000L, AnalogVideoStandard.PAL_BG);
                Thread.Sleep(1500);
                var audSnap = analog.GetSnapshot();
                analog.Stop();
                bool audModeOk = audSnap.Mode == AnalogCaptureMode.RtlExperimentalAudioOnly &&
                                 audSnap.SoundCarrierHz == 476_750_000L &&
                                 audSnap.SoundModulation == "FM" &&
                                 audSnap.AudioRmsDbfs > -85.0;
                lines.Add($"[{(audModeOk ? "PASS" : "FAIL")}] Live RTL TV Audio-Only E21 (476.75 MHz FM): mode={audSnap.Mode} snd={audSnap.SoundCarrierHz / 1_000_000.0:F2}MHz rms={audSnap.AudioRmsDbfs:F1}dBFS lvl={audSnap.AudioLevelPct}% ADC={audSnap.AdcEnv}");
                allOk &= audModeOk;

                // 3) Live Audio-Only -> Video return check
                analog.StartRtlExperimental(rtl, 471_250_000L, AnalogVideoStandard.PAL_BG);
                Thread.Sleep(1000);
                var retSnap = analog.GetSnapshot();
                analog.Stop();
                bool retOk = retSnap.Mode == AnalogCaptureMode.RtlExperimentalEnvelope && retSnap.FramesCount >= 5;
                lines.Add($"[{(retOk ? "PASS" : "FAIL")}] Live RTL Audio->Video Return: mode={retSnap.Mode} frames={retSnap.FramesCount} fps={retSnap.Fps}");
                allOk &= retOk;

                // 4) Multi-channel standard-based live scan (first 5 PAL-B/G presets)
                analog.StartAnalogScan(rtl, AnalogVideoStandard.PAL_BG, maxChannels: 5);
                var sw = Stopwatch.StartNew();
                while (analog.IsScanning && sw.Elapsed.TotalSeconds < 12)
                    Thread.Sleep(150);
                var scanSnap = analog.GetSnapshot();
                analog.Stop();
                bool scanOk = !scanSnap.Scanning && scanSnap.ScanPct == 100;
                lines.Add($"[{(scanOk ? "PASS" : "FAIL")}] Live RTL Analog Scan (5 PAL-B/G presets): pct={scanSnap.ScanPct}% found={scanSnap.FoundCount} elapsed={sw.Elapsed.TotalSeconds:F2}s text='{scanSnap.ScanText}'");
                allOk &= scanOk;

                // 5) Exit SDR back to DVB-T and verify GPIO0 remains actively driven LOW
                rtl.ExitSdrModeToDvbt();
                bool postBiasSafe = rtl.BiasTeeSafelyOff;
                lines.Add($"[{(postBiasSafe ? "PASS" : "FAIL")}] RTL Exit SDR->DVB-T Bias-T Safety: {rtl.ReadGpioDiagnostics()}");
                allOk &= postBiasSafe;
            }
        }
        catch (Exception ex)
        {
            lines.Add($"[FAIL] Exception: {ex}");
            allOk = false;
        }

        string report = string.Join(Environment.NewLine, lines);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "windvb_rtl_analog_test.txt"), report);
        Console.WriteLine(report);
        Shutdown(allOk ? 0 : 1);
    }
}
