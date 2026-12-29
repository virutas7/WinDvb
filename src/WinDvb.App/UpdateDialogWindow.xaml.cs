using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinDvb.App.Localization;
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
    private CancellationTokenSource? _cts;
    private object? _laterOrigContent;
    private bool _installing;

    public bool UpdateLaunched { get; private set; }
    public bool DismissedThisVersion { get; private set; }

    public UpdateDialogWindow(UpdateService updater, UpdateInfo info)
    {
        _updater = updater;
        _info = info;

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        Loaded += (_, _) =>
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(150)));
        };
        Closing += OnWindowClosing;

        var loc = Strings.Instance;
        Title = $"WinDvb — v{_info.LatestVersion}";
        TxtVersionJump.Text = $"WinDvb v{WinDvbEngine.CurrentVersion}  →  v{_info.LatestVersion}";
        TxtHeadline.Text = !string.IsNullOrWhiteSpace(_info.ReleaseName) ? _info.ReleaseName : loc.UpdateHeadlineDefault;
        TxtSizeTag.Text = _info.ZipSizeBytes > 0 ? $"{_info.ZipSizeBytes / (1024.0 * 1024.0):F1} MB" : "";
        TxtReleaseNotes.Text = UpdateService.FormatReleaseNotesForUi(_info.ReleaseNotes);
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

    private void OnGitHubClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_info.ReleaseUrl))
        {
            try { Process.Start(new ProcessStartInfo(_info.ReleaseUrl) { UseShellExecute = true }); } catch { }
        }
    }

    private void OnLaterClick(object sender, RoutedEventArgs e)
    {
        if (_installing)
        {
            try { _cts?.Cancel(); } catch { }
            BtnLater.IsEnabled = false;
            return;
        }
        DismissedThisVersion = true;
        Close();
    }

    private async void OnUpdateNowClick(object sender, RoutedEventArgs e)
    {
        if (_installing) return;
        var loc = Strings.Instance;
        _installing = true;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _laterOrigContent ??= BtnLater.Content;
        BtnUpdateNow.IsEnabled = false;
        BtnLater.Content = "Cancel";
        BtnLater.IsEnabled = true;
        ProgressPanel.Visibility = Visibility.Visible;
        TxtProgressStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0xE7, 0xB7));
        TxtProgressStatus.Text = string.Format(loc.UpdateDownloading, _info.LatestVersion);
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
                    TxtProgressStatus.Text = $"{string.Format(loc.UpdateDownloading, _info.LatestVersion)} ({gotMb:F1} / {totMb:F1} MB)";
                }
                else
                {
                    TxtProgressStatus.Text = string.Format(loc.UpdateDownloading, _info.LatestVersion);
                }
            }
            else if (p.Stage == "verifying")
            {
                TxtProgressStatus.Text = loc.UpdateVerifying;
            }
            else if (p.Stage == "launching")
            {
                TxtProgressStatus.Text = loc.UpdateLaunching;
            }
        });

        try
        {
            var (launched, cancelledUac, error) = await _updater.DownloadAndApplyInPlaceAsync(_info, progress, ct);

            if (launched)
            {
                UpdateLaunched = true;
                _installing = false;
                Close();
                return;
            }

            TxtProgressStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
            TxtProgressStatus.Text = cancelledUac ? loc.UpdateUacCancelled : $"{loc.UpdateFailedPrefix}{error}";
        }
        catch (Exception ex)
        {
            TxtProgressStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
            TxtProgressStatus.Text = $"{loc.UpdateFailedPrefix}{ex.Message}";
        }
        finally
        {
            if (!UpdateLaunched)
            {
                _installing = false;
                _cts?.Dispose();
                _cts = null;
                BtnUpdateNow.IsEnabled = true;
                BtnLater.Content = _laterOrigContent ?? "Later";
                BtnLater.IsEnabled = true;
            }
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
            DismissedThisVersion = true;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }
}
