using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using WinDvb.App.Localization;
using WinDvb.Core.Server;
using WinDvb.Core.Services;

namespace WinDvb.App;

public partial class App : Application
{
    public Stopwatch StartupWatch { get; } = Stopwatch.StartNew();
    public AppSettings Settings { get; private set; } = new();
    public TelemetryService? Telemetry { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
}
