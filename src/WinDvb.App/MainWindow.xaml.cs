using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using WinDvb.Core.Server;

namespace WinDvb.App;

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private WinDvbEngine? _engine;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        Loaded += OnLoaded;
        Closing += OnClosing;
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

    private static int PickFreePort(int preferred = 8765)
    {
        try
        {
            var probe = new TcpListener(IPAddress.Loopback, preferred);
            probe.Start();
            probe.Stop();
            return preferred;
        }
        catch
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            int port = PickFreePort(8765);
            string uiPath = Path.Combine(AppContext.BaseDirectory, "ui", "index.html");
            if (!File.Exists(uiPath))
                throw new FileNotFoundException("No se encontró la interfaz ui/index.html", uiPath);

            _engine = new WinDvbEngine(port);
            _engine.StartServer(uiPath);

            string userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WinDvb", "WebView2");
            Directory.CreateDirectory(userDataDir);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
            await WebView.EnsureCoreWebView2Async(env);

            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            WebView.CoreWebView2.Settings.AreDevToolsEnabled = true;
            WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;

            WebView.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                if (!string.IsNullOrEmpty(args.Uri) &&
                    (args.Uri.StartsWith("http://") || args.Uri.StartsWith("https://")) &&
                    !args.Uri.StartsWith(_engine.BaseUrl))
                {
                    args.Handled = true;
                    Process.Start(new ProcessStartInfo(args.Uri) { UseShellExecute = true });
                }
            };

            WebView.NavigationCompleted += (_, _) => LoadingOverlay.Visibility = Visibility.Collapsed;
            WebView.Source = new Uri(_engine.BaseUrl);
        }
        catch (Exception ex)
        {
            LoadingText.Text = "Error al iniciar WinDvb: " + ex.Message;
            MessageBox.Show(
                "No se pudo iniciar WinDvb:\n\n" + ex.Message +
                "\n\nAsegúrate de tener Microsoft Edge WebView2 Runtime instalado (incluido en Windows 11).",
                "WinDvb — Error de inicio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        try { _engine?.Dispose(); } catch { }
    }
}
