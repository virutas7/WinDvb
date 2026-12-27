using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using WinDvb.App.Localization;
using WinDvb.Core.Drivers;
using WinDvb.Core.Server;
using WinDvb.Core.Services;

namespace WinDvb.App;

public partial class OnboardingWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly AppSettings _settings;
    private readonly TelemetryService? _telemetry;
    private int _step;
    private string _selectedRegion;

    public OnboardingWindow(AppSettings settings, TelemetryService? telemetry)
    {
        _settings = settings;
        _telemetry = telemetry;
        _selectedRegion = settings.DefaultRegion;

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();

        RbEs.IsChecked = settings.Language == "es";
        RbEn.IsChecked = settings.Language != "es";

        ApplyTexts();
        ShowStep(0, animate: false);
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

    private void ApplyTexts()
    {
        bool es = _settings.Language == "es";
        string ver = WinDvbEngine.CurrentVersion;
        Title = es ? $"WinDvb {ver} — Guía inicial" : $"WinDvb {ver} — Setup Guide";
        TxtHeaderTitle.Text = $"WinDvb {ver}";
        TxtHeaderSub.Text = es ? "Guía rápida de bienvenida" : "Quick First-Run Guide";
        S0Title.Text = es ? $"Bienvenido a WinDvb {ver}" : $"Welcome to WinDvb {ver}";
        S0Sub.Text = es
            ? "Estudio nativo de TV y Radio para Windows — DVB-T/T2/C, TV Analógica (TM6010 + DirectShow/UVC), FM Estéreo RDS, DAB/DAB+ e ISDB-T 1-Seg con drivers en 1 clic."
            : "Native Windows TV & Radio Studio — DVB-T/T2/C, Analog TV (TM6010 + DirectShow/UVC), FM Stereo RDS, DAB/DAB+ & ISDB-T 1-Seg with built-in 1-click USB drivers.";
        S1Title.Text = es ? "Sintonizador USB y drivers" : "USB Tuner & Driver Check";
        S1Sub.Text = es
            ? "WinDvb instala WinUSB o libusbK automáticamente con 1 solo clic (sin Zadig). Comprobando puertos USB ahora..."
            : "WinDvb configures compatible USB TV tuners automatically with built-in WinUSB / libusbK drivers (zero Zadig). Checking your USB ports now...";
        BtnRescanUsb.Content = es ? "Volver a buscar" : "Rescan USB";
        BtnOpenZadig.Content = es ? "Instalar Driver USB (1 clic)" : "Install USB Driver (1-Click)";
        S1Hint.Text = es
            ? "Instala WinUSB o libusbK v3.1.0.0 integrado con un solo permiso de administrador — sin abrir Zadig."
            : "Installs WinUSB or embedded libusbK v3.1.0.0 automatically with a single UAC prompt — no Zadig required.";
        S2Title.Text = es ? "Elige tu región de emisión" : "Select Your Broadcast Region";
        S2Sub.Text = es
            ? "Elige tu país o estándar para que el escáner encuentre canales a la primera."
            : "Pick your country or cable standard so scanning finds channels on the first try.";
        S3Title.Text = es ? "¡Todo listo para explorar!" : "All Set — Ready to Explore!";
        S3Sub.Text = es
            ? "Aceleración por hardware y actualizaciones automáticas activadas para ir fino."
            : "Hardware acceleration & automatic updates are enabled for the smoothest experience.";
        S3RecH.Text = es ? "Primeros pasos recomendados" : "Recommended First Steps";
        S3Rec1.Text = es ? "•  Lanza Escáner regional para llenar tu guía." : "•  Run Regional Scan to populate your Guide.";
        S3Rec2.Text = es ? "•  Abre Radio (FM RDS / DAB+) o TV Analógica." : "•  Open Radio (FM RDS / DAB+) or Analog TV.";
        S3Rec3.Text = es ? "•  Usa Lab RF y el EQ de 10 bandas." : "•  Use RF Lab & the 10-band LibVLC EQ.";
        S3ScH.Text = es ? "Atajos de teclado" : "Keyboard Shortcuts";
        BtnBack.Content = es ? "Atrás" : "Back";
        BtnNext.Content = _step == 3
            ? (es ? "Iniciar WinDvb" : "Launch WinDvb")
            : (es ? "Siguiente" : "Next");
    }

    private void OnLangRadioChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _settings.Language = RbEs.IsChecked == true ? "es" : "en";
        Strings.Instance.Language = _settings.Language;
        ApplyTexts();
    }

    private void OnRegionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tag)
            _selectedRegion = tag;
    }

    private void OnOpenZadig(object sender, RoutedEventArgs e)
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                var proc = Process.Start(new ProcessStartInfo(exe, "--install-driver")
                {
                    UseShellExecute = true,
                    Verb = "runas"
                });
                if (proc != null)
                {
                    _ = Task.Run(() =>
                    {
                        try { proc.WaitForExit(); } catch { }
                        Dispatcher.BeginInvoke(RunUsbCheck);
                    });
                }
            }
        }
        catch
        {
            // User cancelled UAC prompt or elevation failed
            RunUsbCheck();
        }
    }

    private void OnRescanUsb(object sender, RoutedEventArgs e) => RunUsbCheck();

    private async void RunUsbCheck()
    {
        bool es = _settings.Language == "es";
        TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
        TunerStatusTitle.Text = es ? "Buscando dispositivos USB..." : "Scanning USB devices...";
        TunerStatusDetail.Text = "";

        var physical = await Task.Run(() => DvbDeviceRegistry.DiscoverAllPhysicalTuners());
        var ready = physical.Where(t => t.IsDriverReady).ToList();
        var needInstall = physical.Where(t => !t.IsDirectShowAnalog && !t.IsDriverReady).ToList();
        if (ready.Count > 0 && needInstall.Count == 0)
        {
            TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
            TunerStatusTitle.Text = es
                ? $"¡Listo con {ready[0].CurrentDriverService}! {ready[0].Name} ({ready[0].VidPid})"
                : $"{ready[0].CurrentDriverService} Ready! {ready[0].Name} ({ready[0].VidPid})";
            TunerStatusDetail.Text = es
                ? $"Se encontraron {ready.Count} receptor(es) configurados y listos para usar."
                : $"Found {ready.Count} compatible tuner(s) ready to go.";
        }
        else if (needInstall.Count > 0)
        {
            TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            TunerStatusTitle.Text = es
                ? $"Detectado: {needInstall[0].Name} — necesita {needInstall[0].RequiredDriver}"
                : $"Detected: {needInstall[0].Name} — needs {needInstall[0].RequiredDriver}";
            TunerStatusDetail.Text = es
                ? $"Driver actual: '{needInstall[0].CurrentDriverService}'. Pulsa Instalar Driver USB (1 clic) para instalar {needInstall[0].RequiredDriver} automáticamente."
                : $"Current driver: '{needInstall[0].CurrentDriverService}'. Click Install USB Driver (1-Click) to install {needInstall[0].RequiredDriver} automatically.";
        }
        else
        {
            TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
            TunerStatusTitle.Text = es
                ? "No se detectó ningún receptor DVB USB ahora"
                : "No DVB USB tuner detected right now";
            TunerStatusDetail.Text = es
                ? "No pasa nada: puedes continuar y conectar el pincho cuando quieras."
                : "No problem — you can continue now and plug your tuner in later.";
        }
    }

    private void ShowStep(int target, bool animate = true)
    {
        int dir = target >= _step ? 1 : -1;
        _step = target;

        UIElement[] steps = [Step0, Step1, Step2, Step3];
        Ellipse[] dots = [Dot0, Dot1, Dot2, Dot3];

        for (int i = 0; i < steps.Length; i++)
        {
            steps[i].Visibility = i == _step ? Visibility.Visible : Visibility.Collapsed;
            dots[i].Fill = new SolidColorBrush(i == _step
                ? Color.FromRgb(0x38, 0xBD, 0xF8)
                : i < _step ? Color.FromRgb(0x10, 0xE3, 0xA2) : Color.FromRgb(0x29, 0x48, 0x6A));
        }

        BtnBack.Visibility = _step > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyTexts();

        if (_step == 1) RunUsbCheck();

        if (animate)
        {
            StepContainer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            StepSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dir * 28, 0, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (_step > 0) ShowStep(_step - 1);
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (_step < 3)
        {
            ShowStep(_step + 1);
            return;
        }

        _settings.DefaultRegion = _selectedRegion;
        _settings.FirstRunCompleted = true;
        _settings.Save();

        DialogResult = true;
        Close();
    }
}
