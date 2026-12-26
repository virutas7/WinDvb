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

        if (e.Args.Any(a => a.Equals("--install-driver", StringComparison.OrdinalIgnoreCase)))
        {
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

                // 1) Analog TV test (2.5 s)
                int analogFrames = 0;
                using (var analog = new AnalogEngine())
                {
                    analog.BgraFrameReady += (_, _, _) => Interlocked.Increment(ref analogFrames);
                    analog.StartTm6010(tmDev, 471_250_000L, AnalogVideoStandard.PAL_BG, AnalogInputSource.TV_Tuner, AudioMuxSource.SIF1);
                    Thread.Sleep(2500);
                    var snap = analog.GetSnapshot();
                    analog.Stop();
                    lines.Add($"[{(snap.FramesCount > 0 ? "PASS" : "FAIL")}] Analog TV 471.25 MHz: frames={snap.FramesCount} (cb={analogFrames}) {snap.Width}x{snap.Height} fps={snap.Fps} H={snap.HSyncLock} V={snap.VSyncLock} C={snap.ColorLock} Audio={snap.AudioRmsDbfs:F1}dBFS AGC={snap.AgcAgain}");
                    allOk &= snap.FramesCount > 0;
                }

                // 2) Hardware FM Radio test (2.0 s)
                using (var radio = new RadioEngine())
                {
                    radio.StartTm6010Fm(tmDev, 92_900_000L);
                    Thread.Sleep(2000);
                    var rsnap = radio.GetSnapshot();
                    radio.Stop();
                    lines.Add($"[{(rsnap.Active ? "PASS" : "FAIL")}] Hardware FM 92.9 MHz: active={rsnap.Active} rms={rsnap.AudioRmsDbfs:F1}dBFS snr={rsnap.SnrDb:F1}dB ps={rsnap.Rds.PsName}");
                    allOk &= rsnap.Active;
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
}
