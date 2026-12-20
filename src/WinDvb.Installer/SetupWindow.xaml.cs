using System.Diagnostics;
using System.Globalization;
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
    private readonly bool _es;
    private readonly string _installDir;
    private bool _finished;

    public SetupWindow(bool uninstallMode)
    {
        _uninstallMode = uninstallMode;
        _es = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("es", StringComparison.OrdinalIgnoreCase);
        _installDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinDvb");

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        InstallPathText.Text = _installDir;
        ApplyLocalization();
    }

    private void ApplyLocalization()
    {
        if (_es)
        {
            SideBlurb.Text = "Reproductor nativo de Televisión Digital y drivers WinUSB para Windows.";
            FolderLabel.Text = "Carpeta de instalación";
            ChkDesktop.Content = "Crear acceso directo en el Escritorio";
            ChkStartMenu.Content = "Crear acceso directo en el Menú Inicio";
            ChkLaunch.Content = "Abrir WinDvb al finalizar";
            BtnCancel.Content = "Cerrar";
            if (_uninstallMode)
            {
                Title = "Desinstalar WinDvb";
                TitleText.Text = "Desinstalar WinDvb";
                SubtitleText.Text = "Se eliminará la aplicación y sus accesos directos.";
                OptionsPanel.Visibility = Visibility.Collapsed;
                BtnAction.Content = "Desinstalar";
                StatusText.Text = "Tus grabaciones .TS en Vídeos\\WinDvb se conservarán.";
            }
            else
            {
                Title = "Instalador de WinDvb 2.2.0";
                TitleText.Text = "Instalar WinDvb 2.2.0";
                SubtitleText.Text = "Reproductor nativo DVB-T / DVB-T2 / DVB-C sobre WinUSB.";
                BtnAction.Content = "Instalar";
                StatusText.Text = "Listo para instalar. No requiere permisos de administrador.";
            }
        }
        else if (_uninstallMode)
        {
            Title = "Uninstall WinDvb";
            TitleText.Text = "Uninstall WinDvb";
            SubtitleText.Text = "Removes the application, shortcuts, and registry entry.";
            OptionsPanel.Visibility = Visibility.Collapsed;
            BtnAction.Content = "Uninstall";
            StatusText.Text = "Your .TS recordings in Videos\\WinDvb will be kept.";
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

    private void OnOpenZadig(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://zadig.akeo.ie/") { UseShellExecute = true });

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if (_finished) { Close(); return; }

        BtnAction.IsEnabled = false;
        BtnCancel.IsEnabled = false;
        ProgressBar.Visibility = Visibility.Visible;

        try
        {
            if (_uninstallMode) await RunUninstallAsync();
            else await RunInstallAsync();

            _finished = true;
            BtnAction.Content = _es ? "Finalizar" : "Finish";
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
            Dispatcher.Invoke(() => { ProgressBar.Value = 15; StatusText.Text = _es ? "Cerrando instancias previas..." : "Closing running instances..."; });
            foreach (var p in Process.GetProcessesByName("WinDvb"))
            {
                try { p.Kill(); p.WaitForExit(1500); } catch { }
            }

            Dispatcher.Invoke(() => { ProgressBar.Value = 40; StatusText.Text = _es ? "Instalando archivos nativos..." : "Extracting native binaries..."; });
            Directory.CreateDirectory(_installDir);

            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinDvb.Installer.payload.zip")
                ?? throw new InvalidOperationException("Embedded payload.zip not found.");
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            zip.ExtractToDirectory(_installDir, overwriteFiles: true);

            Dispatcher.Invoke(() => { ProgressBar.Value = 75; StatusText.Text = _es ? "Creando accesos directos..." : "Creating shortcuts and uninstaller..."; });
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
                CreateShortcut(lnk, exePath, _installDir, "WinDvb Digital TV Player");
            }
            if (startMenu)
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "WinDvb");
                Directory.CreateDirectory(dir);
                CreateShortcut(Path.Combine(dir, "WinDvb.lnk"), exePath, _installDir, "WinDvb Digital TV Player");
                CreateShortcut(Path.Combine(dir, "Uninstall WinDvb.lnk"), uninstallerPath, _installDir, "Uninstall WinDvb", "--uninstall");
            }

            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDvb");
            key.SetValue("DisplayName", "WinDvb — Digital TV Player (WinUSB)");
            key.SetValue("DisplayVersion", "2.2.0");
            key.SetValue("Publisher", "virutas7");
            key.SetValue("InstallLocation", _installDir);
            key.SetValue("DisplayIcon", exePath);
            key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
            key.SetValue("URLInfoAbout", "https://virutas7.github.io/WinDvb/");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

            Dispatcher.Invoke(() => { ProgressBar.Value = 100; StatusText.Text = _es ? "¡WinDvb 2.2.0 instalado correctamente!" : "WinDvb 2.2.0 installed successfully!"; });

            if (launch && File.Exists(exePath))
                Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = _installDir, UseShellExecute = true });
        });
    }

    private async Task RunUninstallAsync()
    {
        await Task.Run(() =>
        {
            Dispatcher.Invoke(() => { ProgressBar.Value = 35; StatusText.Text = _es ? "Eliminando accesos directos..." : "Removing shortcuts and registry..."; });
            foreach (var p in Process.GetProcessesByName("WinDvb"))
            {
                try { p.Kill(); p.WaitForExit(1500); } catch { }
            }

            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "WinDvb.lnk")); } catch { }
            try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "WinDvb"), true); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDvb", false); } catch { }

            Dispatcher.Invoke(() => { ProgressBar.Value = 80; StatusText.Text = _es ? "Eliminando archivos..." : "Removing application files..."; });
            if (Directory.Exists(_installDir))
            {
                foreach (var file in Directory.GetFiles(_installDir, "*", SearchOption.AllDirectories))
                {
                    try { File.Delete(file); } catch { }
                }
            }

            Dispatcher.Invoke(() => { ProgressBar.Value = 100; StatusText.Text = _es ? "WinDvb ha sido desinstalado." : "WinDvb has been uninstalled."; });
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
