using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace WinDvb.Installer;

public partial class SetupWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly bool _uninstallMode;
    private readonly string _installDir;
    private bool _es;
    private int _page;
    private bool _busy;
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

        if (_uninstallMode)
        {
            SideSteps.Visibility = Visibility.Collapsed;
            ShowPage(3, animate: false);
        }
        else
        {
            ShowPage(0, animate: false);
        }
        ApplyLocalization();
    }

    private void OnSetEn(object sender, RoutedEventArgs e) { _es = false; ApplyLocalization(); }
    private void OnSetEs(object sender, RoutedEventArgs e) { _es = true; ApplyLocalization(); }

    private void ApplyLocalization()
    {
        BtnLangEn.Foreground = new SolidColorBrush(_es ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0x7D, 0xD3, 0xFC));
        BtnLangEn.BorderBrush = new SolidColorBrush(_es ? Color.FromRgb(0x26, 0x38, 0x59) : Color.FromRgb(0x38, 0xBD, 0xF8));
        BtnLangEs.Foreground = new SolidColorBrush(_es ? Color.FromRgb(0x7D, 0xD3, 0xFC) : Color.FromRgb(0x94, 0xA3, 0xB8));
        BtnLangEs.BorderBrush = new SolidColorBrush(_es ? Color.FromRgb(0x38, 0xBD, 0xF8) : Color.FromRgb(0x26, 0x38, 0x59));

        SideBlurb.Text = _es
            ? "Reproductor nativo de TV Digital para Windows con LibVLC integrado y drivers WinUSB."
            : "Native Windows Digital TV Player with Embedded LibVLC & WinUSB Drivers.";
        FolderLabel.Text = _es ? "Carpeta de instalación" : "Install location";
        ChkAccept.Content = _es ? "Acepto los términos de la licencia GPL-3.0" : "I accept the GPL-3.0 license terms";
        ChkDesktop.Content = _es ? "Crear acceso directo en el Escritorio" : "Create Desktop shortcut";
        ChkStartMenu.Content = _es ? "Crear acceso directo en el Menú Inicio" : "Create Start Menu shortcut";
        ChkLaunch.Content = _es ? "Abrir WinDvb al finalizar" : "Launch WinDvb after installation";
        BtnBack.Content = _es ? "Atrás" : "Back";
        BtnCancel.Content = _es ? "Cancelar" : "Cancel";

        P0Sub.Text = _es
            ? "Este asistente instala WinDvb 3.0.0 en tu perfil de usuario sin pedir permisos de administrador."
            : "This wizard installs WinDvb 3.0.0 cleanly into your user profile — zero administrator UAC prompts required.";
        P0H.Text = _es ? "Novedades en WinDvb 3.0.0:" : "What's new in WinDvb 3.0.0:";
        P0F1.Text = _es
            ? "•  Interfaz 100% WPF nativa + LibVLC integrado (H.264, MPEG-2 y Dolby E-AC-3)"
            : "•  100% Native WPF UI + Embedded LibVLC (H.264, MPEG-2 & Dolby E-AC-3)";
        P0F2.Text = _es
            ? "•  Guía inicial animada con comprobación en vivo del sintonizador WinUSB"
            : "•  Animated first-run setup guide with live WinUSB tuner check";
        P0F3.Text = _es
            ? "•  Arreglada detección EEPROM en frío y bloqueo PLL del RTL-SDR Blog V4"
            : "•  Fixed RTL-SDR Blog V4 cold-boot EEPROM & R828D PLL locking";
        P0F4.Text = _es
            ? "•  Actualizador automático, reproducción DVR integrada y diagnóstico opcional"
            : "•  Auto-update checker, DVR in-app playback & optional opt-in diagnostics";

        P1Sub.Text = _es
            ? "WinDvb es software libre de código abierto bajo licencia GNU GPL-3.0:"
            : "WinDvb is free open-source software licensed under the GNU General Public License v3.0:";
        P4Title.Text = _es ? "✓ ¡Instalación completada!" : "✓ Installation Complete!";
        P4Sub.Text = _es
            ? "WinDvb 3.0.0 se ha instalado correctamente. Al abrirlo, la guía animada te ayudará a comprobar tu receptor USB."
            : "WinDvb 3.0.0 is installed with Start Menu and Desktop shortcuts. When you open it, the animated setup guide will help you check your USB tuner.";
        P4ZadigTip.Text = _es
            ? "¿Primera vez usando un pincho DVB en Windows? Pulsa WinUSB (Zadig) para vincular el driver una sola vez."
            : "First time using a DVB USB dongle on Windows? Click WinUSB (Zadig) below to bind the WinUSB driver once.";

        string[] labels = _es
            ? ["Bienvenida", "Licencia (GPL-3.0)", "Carpeta y opciones", "Instalación", "Finalizado"]
            : ["Welcome", "License (GPL-3.0)", "Options & Folder", "Install", "Complete"];
        TextBlock[] sts = [St0, St1, St2, St3, St4];
        for (int i = 0; i < sts.Length; i++)
        {
            string sym = i < _page ? "✓  " : i == _page ? "●  " : "○  ";
            sts[i].Text = sym + labels[i];
            sts[i].Foreground = new SolidColorBrush(i == _page
                ? Color.FromRgb(0x38, 0xBD, 0xF8)
                : i < _page ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0x64, 0x74, 0x8B));
            sts[i].FontWeight = i == _page ? FontWeights.SemiBold : FontWeights.Normal;
        }

        if (_uninstallMode)
        {
            Title = _es ? "Desinstalar WinDvb" : "Uninstall WinDvb";
            TitleText.Text = Title;
            if (!_busy && !_finished)
            {
                StatusText.Text = _es ? "Se eliminará WinDvb y sus accesos directos." : "Removes WinDvb, shortcuts, and registry entry.";
                DetailText.Text = _es ? "Tus grabaciones .TS en Vídeos\\WinDvb se conservarán." : "Your .TS recordings in Videos\\WinDvb will be kept.";
                BtnAction.Content = _es ? "Desinstalar" : "Uninstall";
            }
            else if (_finished)
            {
                BtnAction.Content = _es ? "Finalizar" : "Finish";
            }
        }
        else
        {
            Title = _es ? "Instalador de WinDvb 3.0.0" : "WinDvb 3.0.0 Setup";
            TitleText.Text = _es ? "Instalar WinDvb 3.0.0" : "Install WinDvb 3.0.0";
            BtnAction.Content = _page switch
            {
                2 => _es ? "Instalar" : "Install",
                4 => _es ? "Finalizar" : "Finish",
                _ => _es ? "Siguiente" : "Next"
            };
        }
    }

    private void ShowPage(int target, bool animate = true)
    {
        int dir = target >= _page ? 1 : -1;
        _page = target;

        UIElement[] pages = [Page0, Page1, Page2, Page3, Page4];
        for (int i = 0; i < pages.Length; i++)
            pages[i].Visibility = i == _page ? Visibility.Visible : Visibility.Collapsed;

        BtnBack.Visibility = (!_uninstallMode && _page is 1 or 2) ? Visibility.Visible : Visibility.Collapsed;
        BtnCancel.Visibility = (_page == 4 || (_uninstallMode && _finished)) ? Visibility.Collapsed : Visibility.Visible;
        ApplyLocalization();

        if (animate)
        {
            PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            PageSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dir * 26, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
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

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (!_busy && _page > 0 && _page <= 2) ShowPage(_page - 1);
    }

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if (_finished)
        {
            if (!_uninstallMode && ChkLaunch.IsChecked == true)
            {
                string exe = Path.Combine(_installDir, "WinDvb.exe");
                if (File.Exists(exe))
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = _installDir, UseShellExecute = true });
            }
            Close();
            return;
        }

        if (_uninstallMode)
        {
            _busy = true;
            BtnAction.IsEnabled = false;
            BtnCancel.IsEnabled = false;
            await RunUninstallAsync();
            _busy = false;
            _finished = true;
            BtnAction.IsEnabled = true;
            BtnCancel.Visibility = Visibility.Collapsed;
            ApplyLocalization();
            return;
        }

        if (_page == 0) { ShowPage(1); return; }
        if (_page == 1)
        {
            if (ChkAccept.IsChecked != true)
            {
                MessageBox.Show(_es ? "Debes aceptar la licencia GPL-3.0 para continuar." : "Please accept the GPL-3.0 license to continue.", "WinDvb Setup");
                return;
            }
            ShowPage(2);
            return;
        }
        if (_page == 2)
        {
            ShowPage(3);
            _busy = true;
            BtnAction.IsEnabled = false;
            BtnBack.IsEnabled = false;
            BtnCancel.IsEnabled = false;
            try
            {
                await RunInstallAsync();
                _busy = false;
                _finished = true;
                ShowPage(4);
                BtnAction.IsEnabled = true;
            }
            catch (Exception ex)
            {
                _busy = false;
                StatusText.Text = "Error: " + ex.Message;
                BtnCancel.IsEnabled = true;
                MessageBox.Show(ex.Message, "WinDvb Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private async Task RunInstallAsync()
    {
        bool desktop = ChkDesktop.IsChecked == true;
        bool startMenu = ChkStartMenu.IsChecked == true;

        await Task.Run(() =>
        {
            Dispatcher.Invoke(() =>
            {
                ProgressBar.Value = 15;
                StatusText.Text = _es ? "Cerrando instancias previas..." : "Closing running instances...";
            });
            foreach (var p in Process.GetProcessesByName("WinDvb"))
            {
                try { p.Kill(); p.WaitForExit(1500); } catch { }
            }

            Dispatcher.Invoke(() =>
            {
                ProgressBar.Value = 35;
                StatusText.Text = _es ? "Extrayendo WinDvb 3.0.0 y LibVLC integrado..." : "Extracting WinDvb 3.0.0 & embedded LibVLC...";
            });
            Directory.CreateDirectory(_installDir);

            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinDvb.Installer.payload.zip")
                ?? throw new InvalidOperationException("Embedded payload.zip not found.");
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            zip.ExtractToDirectory(_installDir, overwriteFiles: true);

            Dispatcher.Invoke(() =>
            {
                ProgressBar.Value = 82;
                StatusText.Text = _es ? "Creando accesos directos y desinstalador..." : "Creating shortcuts and uninstaller...";
            });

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
            key.SetValue("DisplayVersion", "3.0.0");
            key.SetValue("Publisher", "virutas7");
            key.SetValue("InstallLocation", _installDir);
            key.SetValue("DisplayIcon", exePath);
            key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
            key.SetValue("URLInfoAbout", "https://virutas7.github.io/WinDvb/");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

            Dispatcher.Invoke(() => ProgressBar.Value = 100);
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
