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
        Title = es ? "WinDvb 3.0.0 — Guía inicial" : "WinDvb 3.0.0 — Setup Guide";
        TxtHeaderSub.Text = es ? "Configuración rápida inicial" : "Quick First-Run Setup";
        S0Title.Text = es ? "Bienvenido a WinDvb 3.0" : "Welcome to WinDvb 3.0";
        S0Sub.Text = es
            ? "Reproductor nativo de TV Digital para Windows con LibVLC integrado (H.264, MPEG-2 y Dolby E-AC-3) y drivers WinUSB directos."
            : "Native Windows Digital TV player with embedded LibVLC (H.264, MPEG-2 & Dolby E-AC-3) and direct WinUSB hardware drivers.";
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
            ? "Enviar métricas RF y reportes de error anónimos (opcional)"
            : "Share anonymous RF metrics & crash diagnostics (optional opt-in)";
        S3TelDesc.Text = es
            ? "Desactivado por defecto. Si lo activas, guarda una cola offline (OS, VID:PID, frecuencia, SNR/BER y errores sin rutas de usuario). Nunca envía IP, usuario ni vídeo/audio."
            : "Off by default. When enabled, queues offline JSONL diagnostics (OS, USB VID:PID, frequency, SNR/BER, and scrubbed error traces) to improve driver compatibility. Never sends IP, usernames, or video/audio.";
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

        var devs = await Task.Run(() => DvbDeviceRegistry.DiscoverDevices());
        if (devs.Count > 0)
        {
            TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
            TunerStatusTitle.Text = es
                ? $"¡Detectado! {devs[0].DisplayName}"
                : $"Detected! {devs[0].DisplayName}";
            TunerStatusDetail.Text = es
                ? $"Se encontraron {devs.Count} dispositivo(s) WinUSB compatibles listos para usar."
                : $"Found {devs.Count} compatible WinUSB tuner(s) ready to use.";
        }
        else
        {
            TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            TunerStatusTitle.Text = es
                ? "No se detectó ningún receptor WinUSB ahora"
                : "No WinUSB tuner detected right now";
            TunerStatusDetail.Text = es
                ? "No pasa nada: puedes continuar igualmente y conectar el pincho más tarde (usa Zadig una sola vez para vincular WinUSB)."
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
