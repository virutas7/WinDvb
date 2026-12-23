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
        Title = es ? "WinDvb 3.2.0 — Guía inicial" : "WinDvb 3.2.0 — Setup Guide";
        TxtHeaderSub.Text = es ? "Guía rápida de bienvenida" : "Quick First-Run Guide";
        S0Title.Text = es ? "Bienvenido a WinDvb 3.2" : "Welcome to WinDvb 3.2";
        S0Sub.Text = es
            ? "Reproductor de hardware RF y TV Digital para Windows — arranque instantáneo, LibVLC integrado (H.264, MPEG-2 y Dolby E-AC-3), Lab RF y drivers WinUSB."
            : "Real RF hardware TV player for Windows — instant native startup, embedded LibVLC (H.264, MPEG-2 & Dolby E-AC-3), RF Lab, and direct WinUSB drivers.";
        S1Title.Text = es ? "Sintonizador USB y WinUSB" : "USB Tuner & WinUSB Check";
        S1Sub.Text = es
            ? "WinDvb controla tu receptor USB DVB-T/T2 directamente sobre Microsoft WinUSB. Comprobando puertos ahora..."
            : "WinDvb drives compatible USB DVB-T/T2 tuners directly over Microsoft WinUSB. Checking your USB ports now...";
        BtnRescanUsb.Content = es ? "Volver a buscar" : "Rescan USB";
        BtnOpenZadig.Content = es ? "Abrir / Descargar Zadig" : "Open / Download Zadig";
        S1Hint.Text = es
            ? "En Zadig: Options → List All Devices → Interface 0 → WinUSB → Replace Driver."
            : "In Zadig: Options → List All Devices → Interface 0 → WinUSB → Replace Driver.";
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
        S3Rec2.Text = es ? "•  Abre Lab RF y barre el espectro UHF." : "•  Open RF Lab to sweep the UHF spectrum.";
        S3Rec3.Text = es ? "•  Afina imagen y audio con EQ de 10 bandas." : "•  Tune picture & audio with the 10-band EQ.";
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
        try { Process.Start(new ProcessStartInfo("https://zadig.akeo.ie/") { UseShellExecute = true }); } catch { }
    }

    private void OnRescanUsb(object sender, RoutedEventArgs e) => RunUsbCheck();

    private async void RunUsbCheck()
    {
        bool es = _settings.Language == "es";
        TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
        TunerStatusTitle.Text = es ? "Buscando dispositivos USB..." : "Scanning USB devices...";
        TunerStatusDetail.Text = "";

        var physical = await Task.Run(() => DvbDeviceRegistry.DiscoverAllPhysicalTuners());
        var winUsb = physical.Where(t => t.IsWinUsbBound).ToList();
        if (winUsb.Count > 0)
        {
            TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
            TunerStatusTitle.Text = es
                ? $"¡Listo con WinUSB! {winUsb[0].Name} ({winUsb[0].VidPid})"
                : $"WinUSB Ready! {winUsb[0].Name} ({winUsb[0].VidPid})";
            TunerStatusDetail.Text = es
                ? $"Se encontraron {winUsb.Count} receptor(es) listos para funcionar sin hacer nada más."
                : $"Found {winUsb.Count} compatible WinUSB tuner(s) ready to go.";
        }
        else if (physical.Count > 0)
        {
            TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            TunerStatusTitle.Text = es
                ? $"Detectado: {physical[0].Name} — necesita WinUSB"
                : $"Detected: {physical[0].Name} — needs WinUSB";
            TunerStatusDetail.Text = es
                ? $"Driver actual: '{physical[0].CurrentDriverService}'. Pulsa Abrir Zadig y reemplaza Interface 0 por WinUSB."
                : $"Current driver: '{physical[0].CurrentDriverService}'. Open Zadig and replace Interface 0 with WinUSB.";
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
