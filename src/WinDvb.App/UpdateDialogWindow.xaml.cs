using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinDvb.Core.Server;
using WinDvb.Core.Services;

namespace WinDvb.App;

public partial class UpdateDialogWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly UpdateService _updater;
    private readonly UpdateInfo _info;
    private readonly bool _es;
    private readonly CancellationTokenSource _cts = new();
    private bool _installing;

    public bool UpdateLaunched { get; private set; }
    public bool DismissedThisVersion { get; private set; }

    public UpdateDialogWindow(UpdateService updater, UpdateInfo info, bool isSpanish)
    {
        _updater = updater;
        _info = info;
        _es = isSpanish;

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        Loaded += (_, _) =>
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(190))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        };
        Closing += OnWindowClosing;

        ApplyContent();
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

    private void ApplyContent()
    {
        Title = _es
            ? $"WinDvb — ¡Actualización v{_info.LatestVersion} disponible!"
            : $"WinDvb — Update v{_info.LatestVersion} Available!";

        TxtBadge.Text = _es ? "⚡ ¡NUEVA ACTUALIZACIÓN DISPONIBLE!" : "⚡ NEW UPDATE AVAILABLE";
        TxtVersionJump.Text = $"WinDvb v{WinDvbEngine.CurrentVersion}  →  v{_info.LatestVersion}";

        string headline = !string.IsNullOrWhiteSpace(_info.ReleaseName)
            ? _info.ReleaseName
            : (_es ? "Mejoras de señal, drivers y estabilidad" : "Signal, driver & stability improvements");
        TxtHeadline.Text = headline;

        TxtSub.Text = _es
            ? "Se descarga e instala automáticamente en 1 clic y reinicia WinDvb — sin abrir ningún instalador."
            : "Downloads and installs automatically in 1 click and restarts WinDvb — no Setup wizard needed.";

        TxtNotesHeader.Text = _es ? "Novedades y mejoras incluidas" : "What's new in this update";
        TxtSizeTag.Text = _info.ZipSizeBytes > 0
            ? $"{_info.ZipSizeBytes / (1024.0 * 1024.0):F1} MB"
            : "";
        TxtGitHubLink.Text = _es ? "Ver release completa en GitHub" : "View full release on GitHub";
        TxtReleaseNotes.Text = UpdateService.FormatReleaseNotesForUi(_info.ReleaseNotes);
        BtnLater.Content = _es ? "Más tarde" : "Later";
        TxtUpdateBtn.Text = _es ? "⚡ Actualizar y Reiniciar ahora (1 clic)" : "⚡ Update & Restart Now (1-Click)";
    }

    private void OnGitHubClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_info.ReleaseUrl))
        {
            try { Process.Start(new ProcessStartInfo(_info.ReleaseUrl) { UseShellExecute = true }); } catch { }
        }
    }

    private void OnLaterClick(object sender, RoutedEventArgs e)
    {
        if (_installing) return;
        DismissedThisVersion = true;
        Close();
    }

    private async void OnUpdateNowClick(object sender, RoutedEventArgs e)
    {
        if (_installing) return;
        _installing = true;
        BtnUpdateNow.IsEnabled = false;
        BtnLater.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        TxtProgressStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0xE7, 0xB7));
        TxtProgressStatus.Text = _es ? $"Descargando WinDvb v{_info.LatestVersion}..." : $"Downloading WinDvb v{_info.LatestVersion}...";
        TxtProgressPct.Text = "0%";
        PbDownload.Value = 0;

        var progress = new Progress<UpdateProgress>(p =>
        {
            PbDownload.Value = p.Percent;
            TxtProgressPct.Text = $"{p.Percent}%";
            if (p.Stage == "downloading")
            {
                if (p.TotalBytes > 0)
                {
                    double gotMb = p.BytesDownloaded / (1024.0 * 1024.0);
                    double totMb = p.TotalBytes / (1024.0 * 1024.0);
                    TxtProgressStatus.Text = _es
                        ? $"Descargando v{_info.LatestVersion}... ({gotMb:F1} / {totMb:F1} MB)"
                        : $"Downloading v{_info.LatestVersion}... ({gotMb:F1} / {totMb:F1} MB)";
                }
                else
                {
                    TxtProgressStatus.Text = _es ? $"Descargando v{_info.LatestVersion}..." : $"Downloading v{_info.LatestVersion}...";
                }
            }
            else if (p.Stage == "verifying")
            {
                TxtProgressStatus.Text = _es ? "Verificando paquete ZIP..." : "Verifying update archive...";
            }
            else if (p.Stage == "launching")
            {
                TxtProgressStatus.Text = _es ? "Aplicando actualización y reiniciando WinDvb..." : "Applying update & restarting WinDvb...";
            }
        });

        var (launched, cancelledUac, error) = await _updater.DownloadAndApplyInPlaceAsync(_info, progress, _cts.Token);

        if (launched)
        {
            UpdateLaunched = true;
            _installing = false;
            Close();
            return;
        }

        _installing = false;
        BtnUpdateNow.IsEnabled = true;
        BtnLater.IsEnabled = true;
        TxtProgressStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));

        if (cancelledUac)
        {
            TxtProgressStatus.Text = _es
                ? "Permiso de administrador cancelado — pulsa Actualizar para reintentarlo."
                : "Administrator permission cancelled — click Update to try again.";
        }
        else
        {
            TxtProgressStatus.Text = _es
                ? $"Error al actualizar: {error}"
                : $"Update failed: {error}";
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_installing)
        {
            e.Cancel = true;
            return;
        }
        if (!UpdateLaunched)
        {
            // Pressing X or Later dismisses ONLY this version; newer versions will pop up again.
            DismissedThisVersion = true;
        }
        _cts.Cancel();
        _cts.Dispose();
    }
}
