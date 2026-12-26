using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using WinDvb.App.Localization;
using WinDvb.Core.Drivers;
using WinDvb.Core.Drivers.Af9035;
using WinDvb.Core.Drivers.Tm6010;
using WinDvb.Core.Radio;
using WinDvb.Core.Server;
using WinDvb.Core.Services;
using WinDvb.Core.Ts;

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

        var phys = DvbDeviceRegistry.DiscoverAllPhysicalTuners();
        lines.Add($"[INFO] Physical USB Tuners Detected: {phys.Count}");
        foreach (var t in phys)
            lines.Add($"       - {t.Name} ({t.VidPid}) Current={t.CurrentDriverService} Required={t.RequiredDriver} Ready={t.IsDriverReady} ProblemCode={t.ProblemCode} NeedsLibUsbK={t.NeedsLibUsbK}");

        string report = string.Join(Environment.NewLine, lines);
        string outPath = Path.Combine(Path.GetTempPath(), "windvb_selftest.txt");
        File.WriteAllText(outPath, report);
        Console.WriteLine(report);
        Shutdown(allOk ? 0 : 1);
    }
}
