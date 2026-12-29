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
    private bool _initLang = true;

    public OnboardingWindow(AppSettings settings, TelemetryService? telemetry)
    {
        _settings = settings;
        _telemetry = telemetry;
        _selectedRegion = settings.DefaultRegion;

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();

        TxtHeaderTitle.Text = $"WinDvb {WinDvbEngine.CurrentVersion}";
        Title = $"WinDvb {WinDvbEngine.CurrentVersion}";

        CmbWizardLang.Items.Clear();
        foreach (var (code, native) in Strings.SupportedLanguages)
        {
            CmbWizardLang.Items.Add(new ComboBoxItem { Content = native, Tag = code });
            if (string.Equals(code, settings.Language, StringComparison.OrdinalIgnoreCase))
                CmbWizardLang.SelectedIndex = CmbWizardLang.Items.Count - 1;
        }
        if (CmbWizardLang.SelectedIndex < 0 && CmbWizardLang.Items.Count > 0)
            CmbWizardLang.SelectedIndex = 0;

        foreach (var child in WizRegionGrid.Children)
        {
            if (child is RadioButton rb && string.Equals(rb.Tag as string, _selectedRegion, StringComparison.OrdinalIgnoreCase))
                rb.IsChecked = true;
        }
        _initLang = false;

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

    private void OnLangChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initLang || !IsLoaded) return;
        if (CmbWizardLang.SelectedItem is ComboBoxItem item && item.Tag is string code)
        {
            _settings.Language = AppSettings.NormalizeLanguage(code);
            Strings.Instance.Language = _settings.Language;
            UpdateActionButtonLabel();
        }
    }

    private void UpdateActionButtonLabel()
    {
        BtnNext.Content = _step == 3 ? Strings.Instance.OnboardingLaunch : Strings.Instance.OnboardingNext;
    }

    private void OnRegionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tag)
            _selectedRegion = tag;
    }

    private void OnInstallDriverClick(object sender, RoutedEventArgs e)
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
                        if (!Dispatcher.HasShutdownStarted)
                            Dispatcher.BeginInvoke(() => { if (IsLoaded) RunUsbCheck(); });
                    });
                }
            }
        }
        catch
        {
            RunUsbCheck();
        }
    }

    private void OnRescanUsb(object sender, RoutedEventArgs e) => RunUsbCheck();

    private async void RunUsbCheck()
    {
        if (!IsLoaded) return;
        try
        {
            TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            TunerStatusTitle.Text = "Scanning USB...";
            TunerStatusDetail.Text = "";

            var physical = await Task.Run(() => DvbDeviceRegistry.DiscoverAllPhysicalTuners());
            if (!IsLoaded) return;
            var ready = physical.Where(t => t.IsDriverReady).ToList();
            var needInstall = physical.Where(t => !t.IsDirectShowAnalog && !t.IsDriverReady).ToList();

            if (ready.Count > 0 && needInstall.Count == 0)
            {
                TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
                TunerStatusTitle.Text = $"{ready[0].CurrentDriverService} — {ready[0].Name}";
                TunerStatusDetail.Text = $"{ready[0].VidPid} ({ready.Count} ready)";
            }
            else if (needInstall.Count > 0)
            {
                TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
                TunerStatusTitle.Text = $"{needInstall[0].Name} → {needInstall[0].RequiredDriver}";
                TunerStatusDetail.Text = $"{needInstall[0].CurrentDriverService} ({needInstall[0].VidPid})";
            }
            else
            {
                TunerLed.Fill = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
                TunerStatusTitle.Text = Strings.Instance.NoDevices;
                TunerStatusDetail.Text = "";
            }
        }
        catch { }
    }

    private void ShowStep(int target, bool animate = true)
    {
        _step = target;

        UIElement[] steps = [Step0, Step1, Step2, Step3];
        Ellipse[] dots = [Dot0, Dot1, Dot2, Dot3];

        for (int i = 0; i < steps.Length; i++)
        {
            steps[i].Visibility = i == _step ? Visibility.Visible : Visibility.Collapsed;
            dots[i].Fill = new SolidColorBrush(i == _step
                ? Color.FromRgb(0x60, 0xA5, 0xFA)
                : i < _step ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x29, 0x32, 0x4A));
        }

        BtnBack.Visibility = _step > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateActionButtonLabel();

        if (_step == 1) RunUsbCheck();

        if (animate)
        {
            StepContainer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.5, 1, TimeSpan.FromMilliseconds(140)));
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
