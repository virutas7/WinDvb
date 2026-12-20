using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace WinDvb.Installer;

public partial class SetupWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly bool _uninstallMode;
    private readonly string _installDir;
    private bool _finished;

    public SetupWindow(bool uninstallMode)
    {
        _uninstallMode = uninstallMode;
        _installDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinDvb");

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        InstallPathText.Text = _installDir;

        if (_uninstallMode)
        {
            Title = "Desinstalar WinDvb";
            TitleText.Text = "Desinstalar WinDvb";
            SubtitleText.Text = "Se eliminarán la aplicación, los accesos directos y la entrada del registro.";
            OptionsPanel.Visibility = Visibility.Collapsed;
            BtnAction.Content = "Desinstalar";
            StatusText.Text = "Tus grabaciones .TS en Vídeos\\WinDvb no se borrarán.";
        }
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

    private void OnOpenZadig(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://zadig.akeo.ie/") { UseShellExecute = true });
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if (_finished) { Close(); return; }

        BtnAction.IsEnabled = false;
        BtnCancel.IsEnabled = false;
        ProgressBar.Visibility = Visibility.Visible;

        try
        {
            if (_uninstallMode)
                await RunUninstallAsync();
            else
                await RunInstallAsync();

            _finished = true;
            BtnAction.Content = "Finalizar";
            BtnAction.IsEnabled = true;
            BtnCancel.IsEnabled = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Error: " + ex.Message;
            BtnAction.IsEnabled = true;
            BtnCancel.IsEnabled = true;
            MessageBox.Show(ex.Message, "WinDvb Setup", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task RunInstallAsync()
    {
        bool desktop = ChkDesktop.IsChecked == true;
        bool startMenu = ChkStartMenu.IsChecked == true;
        bool launch = ChkLaunch.IsChecked == true;

        await Task.Run(() =>
        {
            Dispatcher.Invoke(() => { ProgressBar.Value = 15; StatusText.Text = "Cerrando instancias previas de WinDvb..."; });
            foreach (var p in Process.GetProcessesByName("WinDvb"))
            {
                try { p.Kill(); p.WaitForExit(1500); } catch { }
            }

            Dispatcher.Invoke(() => { ProgressBar.Value = 35; StatusText.Text = "Extrayendo archivos nativos en " + _installDir + "..."; });
            Directory.CreateDirectory(_installDir);

            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinDvb.Installer.payload.zip")
                ?? throw new InvalidOperationException("No se encontró payload.zip embebido en el instalador.");
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            zip.ExtractToDirectory(_installDir, overwriteFiles: true);

            Dispatcher.Invoke(() => { ProgressBar.Value = 70; StatusText.Text = "Creando accesos directos y registro de desinstalación..."; });
            string exePath = Path.Combine(_installDir, "WinDvb.exe");
            string uninstallerPath = Path.Combine(_installDir, "Uninstall-WinDvb.exe");
            string? selfPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(selfPath) && File.Exists(selfPath) &&
                !selfPath.Equals(uninstallerPath, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(selfPath, uninstallerPath, overwrite: true);
            }

            if (desktop)
            {
                string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "WinDvb.lnk");
                CreateShortcut(lnk, exePath, _installDir, "WinDvb — Reproductor TV Digital (WinUSB)");
            }
            if (startMenu)
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "WinDvb");
                Directory.CreateDirectory(dir);
                CreateShortcut(Path.Combine(dir, "WinDvb.lnk"), exePath, _installDir, "WinDvb — Reproductor TV Digital (WinUSB)");
                CreateShortcut(Path.Combine(dir, "Desinstalar WinDvb.lnk"), uninstallerPath, _installDir, "Desinstalar WinDvb", "--uninstall");
            }

            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDvb");
            key.SetValue("DisplayName", "WinDvb — Reproductor TV Digital (WinUSB)");
            key.SetValue("DisplayVersion", "2.0.0");
            key.SetValue("Publisher", "virutas7");
            key.SetValue("InstallLocation", _installDir);
            key.SetValue("DisplayIcon", exePath);
            key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
            key.SetValue("URLInfoAbout", "https://virutas7.github.io/WinDvb/");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

            Dispatcher.Invoke(() => { ProgressBar.Value = 100; StatusText.Text = "¡WinDvb 2.0.0 instalado correctamente!"; });

            if (launch && File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = _installDir, UseShellExecute = true });
            }
        });
    }

    private async Task RunUninstallAsync()
    {
        await Task.Run(() =>
        {
            Dispatcher.Invoke(() => { ProgressBar.Value = 30; StatusText.Text = "Eliminando accesos directos y registro..."; });
            foreach (var p in Process.GetProcessesByName("WinDvb"))
            {
                try { p.Kill(); p.WaitForExit(1500); } catch { }
            }

            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "WinDvb.lnk")); } catch { }
            try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "WinDvb"), true); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDvb", false); } catch { }

            Dispatcher.Invoke(() => { ProgressBar.Value = 80; StatusText.Text = "Eliminando archivos de aplicación..."; });
            if (Directory.Exists(_installDir))
            {
                foreach (var file in Directory.GetFiles(_installDir, "*", SearchOption.AllDirectories))
                {
                    try { File.Delete(file); } catch { }
                }
            }

            Dispatcher.Invoke(() => { ProgressBar.Value = 100; StatusText.Text = "WinDvb ha sido desinstalado."; });
        });
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string description, string args = "")
    {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) return;
        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell == null) return;
        dynamic lnk = shell.CreateShortcut(shortcutPath);
        lnk.TargetPath = targetPath;
        lnk.WorkingDirectory = workingDir;
        lnk.Description = description;
        if (!string.IsNullOrEmpty(args)) lnk.Arguments = args;
        lnk.Save();
    }
}
