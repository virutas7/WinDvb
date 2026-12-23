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
        ChkAutoUpdate.IsChecked = settings.AutoCheckUpdates;
        ChkTelemetry.IsChecked = settings.TelemetryEnabled;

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
        Title = es ? "WinDvb 3.1.0 — Guía inicial" : "WinDvb 3.1.0 — Setup Guide";
        TxtHeaderSub.Text = es ? "Configuración rápida inicial" : "Quick First-Run Setup";
        S0Title.Text = es ? "Bienvenido a WinDvb 3.1" : "Welcome to WinDvb 3.1";
        S0Sub.Text = es
            ? "Reproductor 100% nativo de TV Digital (cero HTTP, cero navegador) con LibVLC integrado (H.264, MPEG-2 y Dolby E-AC-3), Lab RF y drivers WinUSB."
            : "100% native Digital TV player (zero HTTP, zero browser) with embedded LibVLC (H.264, MPEG-2 & Dolby E-AC-3), RF Lab, and direct WinUSB drivers.";
        S1Title.Text = es ? "Sintonizador USB y WinUSB" : "USB Tuner & WinUSB Check";
        S1Sub.Text = es
            ? "WinDvb se comunica directamente sobre Microsoft WinUSB. Vamos a comprobar si tienes un receptor conectado ahora."
            : "WinDvb communicates directly over Microsoft WinUSB. Let's check if a compatible USB tuner is connected right now.";
        BtnRescanUsb.Content = es ? "Volver a buscar" : "Rescan USB";
        BtnOpenZadig.Content = es ? "Descargar / Abrir Zadig" : "Download / Open Zadig";
        S1Hint.Text = es
            ? "En Zadig: Options → List All Devices → Interface 0 → WinUSB → Replace Driver."
            : "In Zadig: Options → List All Devices → Interface 0 → WinUSB → Replace Driver.";
        S2Title.Text = es ? "Elige tu región de emisión" : "Select Your Broadcast Region";
        S2Sub.Text = es
            ? "Se usará como plan de frecuencias predeterminado al buscar canales."
            : "Used as the default channel plan when you scan for TV and Radio stations.";
        S3Title.Text = es ? "Actualizaciones y diagnóstico" : "Updates & Diagnostics";
        S3Sub.Text = es
            ? "Tú siempre tienes el control. Puedes cambiar estas opciones en Ajustes."
            : "You are always in control. Change these anytime in Settings.";
        ChkAutoUpdate.Content = es
            ? "Buscar nuevas versiones automáticamente (GitHub Releases)"
            : "Check for WinDvb updates automatically (GitHub Releases)";
        S3UpdDesc.Text = es
            ? "Te avisa discretamente cuando salga una actualización, sin interrumpir la reproducción."
            : "Quietly notifies you when a new version is available — never interrupts playback.";
        ChkTelemetry.Content = es
            ? "Enviar métricas RF, estado de decodificación y errores anónimos"
            : "Share anonymous RF metrics, decode stats & crash diagnostics";
        S3TelDesc.Text = es
            ? "Activado por defecto (puedes desmarcarlo aquí o en Ajustes). Guarda cola offline (OS, VID:PID, frecuencia, SNR/BER, frames decodificados y errores sin rutas). Nunca envía IP, usuario, capturas ni vídeo/audio."
            : "Enabled by default (uncheck anytime here or in Settings). Queues offline JSONL diagnostics (OS, USB VID:PID, frequency, SNR/BER, LibVLC decode counters, and scrubbed error traces). Never sends IP, usernames, screenshots, or video/audio.";
        S4Title.Text = es ? "¡Todo listo!" : "You're All Set!";
        S4Sub.Text = es
            ? "WinDvb está listo con reproducción nativa LibVLC y atajos de teclado."
            : "WinDvb is ready with native LibVLC playback and full keyboard shortcuts.";
        Sc1.Text = es ? "Reproducir / Detener TV" : "Play / Stop live TV";
        Sc2.Text = es ? "Silenciar / Activar audio" : "Mute / Unmute audio";
        Sc3.Text = es ? "Pantalla completa" : "Toggle Fullscreen";
        Sc4.Text = es ? "Iniciar / Detener grabación .TS" : "Start / Stop .TS Recording";
        Sc5.Text = es ? "Canal siguiente / anterior" : "Zap Next / Previous Channel";
        Sc6.Text = es ? "Cambiar de sección" : "Switch Navigation Views";
        BtnBack.Content = es ? "Atrás" : "Back";
        BtnNext.Content = _step == 4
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
        TunerStatusTitle.Text = es ? "Buscando dispositivos WinUSB..." : "Scanning WinUSB devices...";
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
                ? $"Driver actual: '{physical[0].CurrentDriverService}'. Pulsa Abrir Zadig y reemplaza el driver de Interface 0 por WinUSB."
                : $"Current driver: '{physical[0].CurrentDriverService}'. Open Zadig and replace Interface 0's driver with WinUSB.";
        }
        else
        {
            TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
            TunerStatusTitle.Text = es
                ? "No se detectó ningún receptor DVB USB ahora"
                : "No DVB USB tuner detected right now";
            TunerStatusDetail.Text = es
                ? "No pasa nada: puedes continuar y conectar el pincho más tarde (usa Zadig una vez para vincular WinUSB)."
                : "No problem — you can finish setup now and plug your tuner in later (use Zadig once to bind WinUSB).";
        }
    }

    private void ShowStep(int target, bool animate = true)
    {
        int dir = target >= _step ? 1 : -1;
        _step = target;

        UIElement[] steps = [Step0, Step1, Step2, Step3, Step4];
        Ellipse[] dots = [Dot0, Dot1, Dot2, Dot3, Dot4];

        for (int i = 0; i < steps.Length; i++)
        {
            steps[i].Visibility = i == _step ? Visibility.Visible : Visibility.Collapsed;
            dots[i].Fill = new SolidColorBrush(i == _step
                ? Color.FromRgb(0x38, 0xBD, 0xF8)
                : i < _step ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x29, 0x3B, 0x5C));
        }

        BtnBack.Visibility = _step > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyTexts();

        if (_step == 1) RunUsbCheck();

        if (animate)
        {
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var slide = new DoubleAnimation(dir * 28, 0, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            StepContainer.BeginAnimation(OpacityProperty, fade);
            StepSlide.BeginAnimation(TranslateTransform.XProperty, slide);
        }
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (_step > 0) ShowStep(_step - 1);
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (_step < 4)
        {
            ShowStep(_step + 1);
            return;
        }

        _settings.DefaultRegion = _selectedRegion;
        _settings.AutoCheckUpdates = ChkAutoUpdate.IsChecked == true;
        _settings.TelemetryEnabled = ChkTelemetry.IsChecked == true;
        _settings.FirstRunCompleted = true;
        _settings.Save();

        if (_settings.TelemetryEnabled)
            _telemetry?.RecordSessionStart();

        DialogResult = true;
        Close();
    }
}
