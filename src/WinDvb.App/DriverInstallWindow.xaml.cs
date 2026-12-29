using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WinDvb.Core.Drivers;
using WinDvb.Core.Usb;

namespace WinDvb.App;

public sealed class TunerInstallRowVm
{
    private static readonly SolidColorBrush BgOk = Freeze(Color.FromArgb(0x28, 0x10, 0xB9, 0x81));
    private static readonly SolidColorBrush BdOk = Freeze(Color.FromRgb(0x10, 0xB9, 0x81));
    private static readonly SolidColorBrush FgOk = Freeze(Color.FromRgb(0x34, 0xD3, 0x99));
    private static readonly SolidColorBrush BgWarn = Freeze(Color.FromArgb(0x28, 0xF5, 0x9E, 0x0B));
    private static readonly SolidColorBrush BdWarn = Freeze(Color.FromRgb(0xF5, 0x9E, 0x0B));
    private static readonly SolidColorBrush FgWarn = Freeze(Color.FromRgb(0xFC, 0xD3, 0x4D));
    private static readonly SolidColorBrush BgDs = Freeze(Color.FromArgb(0x28, 0x22, 0xD3, 0xEE));
    private static readonly SolidColorBrush BdDs = Freeze(Color.FromRgb(0x22, 0xD3, 0xEE));
    private static readonly SolidColorBrush FgDs = Freeze(Color.FromRgb(0x67, 0xE8, 0xF9));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public required DetectedUsbTuner Tuner { get; init; }
    public string Title => Tuner.Name;
    public string Subtitle => $"{Tuner.HardwareId} · Current: {Tuner.CurrentDriverService}" +
        (Tuner.ProblemCode != 0 ? $" (Code {Tuner.ProblemCode})" : "") +
        $" · Target: {Tuner.RequiredDriver}";

    public string BadgeText => Tuner.IsDirectShowAnalog
        ? "DIRECTSHOW OK"
        : (Tuner.IsDriverReady ? $"{Tuner.CurrentDriverService} READY" : $"NEEDS {Tuner.RequiredDriver.ToUpperInvariant()}");

    public Brush BadgeBg => Tuner.IsDirectShowAnalog ? BgDs : (Tuner.IsDriverReady ? BgOk : BgWarn);
    public Brush BadgeBorder => Tuner.IsDirectShowAnalog ? BdDs : (Tuner.IsDriverReady ? BdOk : BdWarn);
    public Brush BadgeFg => Tuner.IsDirectShowAnalog ? FgDs : (Tuner.IsDriverReady ? FgOk : FgWarn);
}

public partial class DriverInstallWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly ushort? _preselectVid;
    private readonly ushort? _preselectPid;
    private readonly bool _autoStartOnLoad;
    private bool _busy;

    public bool InstalledAny { get; private set; }

    public DriverInstallWindow(ushort? preselectVid = null, ushort? preselectPid = null, bool autoStartOnLoad = false)
    {
        _preselectVid = preselectVid;
        _preselectPid = preselectPid;
        _autoStartOnLoad = autoStartOnLoad;

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        Loaded += OnLoaded;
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

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            bool elev = UsbDriverInstaller.IsElevated();
            TxtAdminBadge.Text = elev
                ? "🛡️ Running elevated (Administrator) — ready to install directly"
                : "🔒 One Windows UAC prompt will appear when installing";

            await RefreshDevicesAsync();

            if (_autoStartOnLoad && elev && LstTuners.SelectedItem is TunerInstallRowVm row && !row.Tuner.IsDirectShowAnalog)
                await RunInstallElevatedAsync(row.Tuner);
        }
        catch (Exception ex)
        {
            TxtStep.Text = $"Error: {ex.Message}";
        }
    }

    private async Task RefreshDevicesAsync()
    {
        var raw = await Task.Run(() => DvbDeviceRegistry.DiscoverAllPhysicalTuners());
        var tuners = raw.Select(t => new TunerInstallRowVm { Tuner = t }).ToList();
        LstTuners.ItemsSource = tuners;
        TxtEmpty.Visibility = tuners.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (tuners.Count > 0)
        {
            int idx = -1;
            if (_preselectVid.HasValue && _preselectPid.HasValue)
                idx = tuners.FindIndex(x => x.Tuner.Vid == _preselectVid.Value && x.Tuner.Pid == _preselectPid.Value);
            if (idx < 0)
                idx = tuners.FindIndex(x => !x.Tuner.IsDirectShowAnalog && !x.Tuner.IsDriverReady);
            LstTuners.SelectedIndex = idx >= 0 ? idx : 0;
        }
        UpdateInstallButtonState();
    }

    private void RefreshDevices() => _ = RefreshDevicesAsync();

    private void UpdateInstallButtonState()
    {
        if (_busy)
        {
            BtnInstall.IsEnabled = false;
            return;
        }
        if (LstTuners.SelectedItem is not TunerInstallRowVm vm)
        {
            BtnInstall.IsEnabled = false;
            BtnInstall.Content = "⚡ Auto-Install Driver (1-Click)";
            return;
        }
        if (vm.Tuner.IsDirectShowAnalog)
        {
            BtnInstall.IsEnabled = false;
            BtnInstall.Content = "Built-in DirectShow Ready";
            TxtStep.Text = "This capture stick uses Windows' built-in DirectShow/UVC driver — open Analog TV Studio to use it directly!";
        }
        else if (vm.Tuner.IsDriverReady)
        {
            BtnInstall.IsEnabled = true;
            BtnInstall.Content = $"↻ Reinstall {vm.Tuner.RequiredDriver}";
        }
        else
        {
            BtnInstall.IsEnabled = true;
            BtnInstall.Content = $"⚡ Auto-Install {vm.Tuner.RequiredDriver} (1-Click)";
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshDevices();
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateInstallButtonState();
    private void OnCloseClick(object sender, RoutedEventArgs e) { if (!_busy) Close(); }

    private async void OnInstallClick(object sender, RoutedEventArgs e)
    {
        if (_busy || LstTuners.SelectedItem is not TunerInstallRowVm vm) return;

        if (!UsbDriverInstaller.IsElevated())
        {
            // Re-launch ONLY this lightweight installer window elevated via single UAC prompt
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            try
            {
                _busy = true;
                UpdateInstallButtonState();
                TxtStep.Text = "Waiting for elevated driver installer window (UAC)...";
                var psi = new ProcessStartInfo(exe, $"--install-driver --vid={vm.Tuner.Vid:X4} --pid={vm.Tuner.Pid:X4} --auto")
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    await Task.Run(() => proc.WaitForExit());
                    if (proc.ExitCode == 0) InstalledAny = true;
                }
                RefreshDevices();
                TxtStep.Text = "Refresh complete. Check status badge above.";
            }
            catch (Exception ex)
            {
                TxtStep.Text = "UAC canceled or failed: " + ex.Message;
            }
            finally
            {
                _busy = false;
                UpdateInstallButtonState();
            }
            return;
        }

        await RunInstallElevatedAsync(vm.Tuner);
    }

    private async Task RunInstallElevatedAsync(DetectedUsbTuner tuner)
    {
        _busy = true;
        UpdateInstallButtonState();
        PbInstall.Value = 0;
        TxtPct.Text = "0%";
        TxtDetail.Text = "";

        var progress = new Progress<DriverInstallProgress>(p =>
        {
            PbInstall.Value = p.Percent;
            TxtPct.Text = $"{p.Percent}%";
            TxtStep.Text = p.Message;
        });

        var result = await UsbDriverInstaller.InstallDriverAsync(tuner, progress);
        InstalledAny = result.Success;
        TxtDetail.Text = result.ErrorDetail ?? result.Summary;
        PbInstall.Foreground = result.Success
            ? new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81))
            : new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));

        _busy = false;
        RefreshDevices();
        if (result.Success)
            TxtStep.Text = $"✅ {result.Summary}";
    }
}
