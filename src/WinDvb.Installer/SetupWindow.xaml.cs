using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using WinDvb.Core.Drivers;

using Path = System.IO.Path;

namespace WinDvb.Installer;

public partial class SetupWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const string OfficialZadigUrl = "https://github.com/pbatard/libwdi/releases/download/v1.5.1/zadig-2.9.exe";

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly bool _uninstallMode;
    private readonly DispatcherTimer _usbPollTimer;
    private string _installDir;
    private bool _es;
    private int _page;
    private bool _busy;
    private bool _finished;

    public SetupWindow(bool uninstallMode)
    {
        _uninstallMode = uninstallMode;
        _es = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("es", StringComparison.OrdinalIgnoreCase);
        _installDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "WinDvb");

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        TxtInstallDir.Text = _installDir;

        _usbPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _usbPollTimer.Tick += (_, _) => PollUsbTuners();

        if (_uninstallMode)
        {
            SideSteps.Visibility = Visibility.Collapsed;
            ShowPage(4, animate: false);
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
        BtnLangEn.Foreground = new SolidColorBrush(_es ? Color.FromRgb(0x9B, 0xB8, 0xD4) : Color.FromRgb(0x7E, 0xE8, 0xFA));
        BtnLangEs.Foreground = new SolidColorBrush(_es ? Color.FromRgb(0x7E, 0xE8, 0xFA) : Color.FromRgb(0x9B, 0xB8, 0xD4));

        SideBlurb.Text = _es
            ? "Reproductor nativo (cero HTTP) con LibVLC integrado, Lab RF y asistente WinUSB."
            : "Native Zero-HTTP Digital TV Player with Embedded LibVLC, RF Lab & WinUSB Driver Assistant.";
        FolderLabel.Text = _es ? "Carpeta de instalación (Archivos de programa)" : "Install location (Program Files)";
        BtnBrowseDir.Content = _es ? "Examinar..." : "Browse...";
        ChkAccept.Content = _es ? "Acepto los términos de la licencia GPL-3.0" : "I accept the GPL-3.0 license terms";
        P1DiagNote.Text = _es
            ? "El diagnóstico técnico anónimo de fallos y arranque está activado por defecto y se puede desactivar cuando quieras en Ajustes → Avanzado."
            : "Anonymous technical crash & startup diagnostics are enabled by default and can be disabled anytime in Settings → Advanced.";
        ChkDesktop.Content = _es ? "Crear acceso directo en el Escritorio (todos los usuarios)" : "Create Desktop shortcut (All Users)";
        ChkStartMenu.Content = _es ? "Crear acceso directo en el Menú Inicio" : "Create Start Menu shortcut (All Users)";
        ChkLaunch.Content = _es ? "Abrir WinDvb al finalizar" : "Launch WinDvb after installation";
        BtnBack.Content = _es ? "Atrás" : "Back";
        BtnCancel.Content = _es ? "Cancelar" : "Cancel";

        P0Sub.Text = _es
            ? "Instala WinDvb 3.3.0 en Archivos de programa con Radio Studio (FM RDS + DAB/DAB+), aceleración GPU activa y asistente WinUSB."
            : "Installs WinDvb 3.3.0 system-wide into Program Files with Radio Studio (FM RDS + DAB/DAB+), hardware decoding ON, and live WinUSB guidance.";
        P0H.Text = _es ? "Novedades en WinDvb 3.3.0 — Radio Studio (FM RDS + DAB/DAB+):" : "What's new in WinDvb 3.3.0 — Radio Studio (FM RDS + DAB/DAB+):";
        P0F1.Text = _es
            ? "•  Nuevo Radio Studio nativo: FM Estéreo + decodificador RDS completo (PI/PS/RT/PTY/AF) y escáner con guardado persistente"
            : "•  New native Radio Studio: WBFM Stereo + full IEC 62106 RDS decoder (PI/PS/RT/PTY/AF) with persistent station scanner";
        P0F2.Text = _es
            ? "•  Motor DAB / DAB+ Banda III (5A–13F) basado en welle.io (Mode I OFDM 2048-FFT + Viterbi FIC + auto-test integrado)"
            : "•  Band III DAB / DAB+ engine (5A–13F) modeled on welle.io (Mode I OFDM 2048-FFT + Viterbi FIC + built-in self-test)";
        P0F3.Text = _es
            ? "•  Nuevo diseño limpio Modern RF Studio (retirando el tema Frutiger Aero de la 3.2) con AGC inteligente y espectro en vivo"
            : "•  Clean new Modern RF Studio UI (retiring v3.2 Frutiger Aero) with Smart RF AGC, Stereo VU meters & live spectrum";
        P0F4.Text = _es
            ? "•  Reproducción LibVLC cero HTTP, Lab RF, actualizaciones auto y asistente WinUSB"
            : "•  Native zero-HTTP LibVLC playback, RF Lab, auto-updater & live WinUSB assistant";

        P1Sub.Text = _es
            ? "WinDvb es software libre de código abierto bajo licencia GNU GPL-3.0:"
            : "WinDvb is free open-source software licensed under GNU GPL-3.0:";
        P3Sub.Text = _es
            ? "Conecta tu receptor USB ahora. Este asistente revisa el registro cada 2 segundos."
            : "Plug in your USB DVB tuner now. This assistant automatically checks Windows Registry every 2 seconds.";
        ZadigGuide.Text = _es
            ? "1. Pulsa el botón para descargar y abrir Zadig 2.9 oficial firmado (ya elevado).\n2. Menú: Options → List All Devices → elige tu receptor (Interface 0).\n3. Selecciona WinUSB → Replace Driver. Esta pantalla se pondrá en verde sola."
            : "1. Click the button below to download & run official signed Zadig 2.9 (already elevated).\n2. Menu: Options → List All Devices → pick your tuner (Interface 0).\n3. Choose WinUSB → Replace Driver. This screen turns green automatically.";
        BtnLaunchZadig.Content = _es
            ? "Descargar y abrir Zadig 2.9 oficial (Admin)"
            : "Download & Launch Official Zadig 2.9 (Admin)";
        DetailText.Text = _es
            ? "Extrayendo WinDvb 3.3.0 y LibVLC integrado en Archivos de programa..."
            : "Extracting WinDvb 3.3.0 & embedded LibVLC binaries to Program Files...";
        P5Title.Text = _es ? "✓ ¡Instalación completada!" : "✓ Installation Complete!";
        P5Sub.Text = _es
            ? "WinDvb 3.3.0 se ha instalado en Archivos de programa con accesos directos y desinstalador."
            : "WinDvb 3.3.0 is installed in Program Files with shortcuts and Windows uninstaller. Click Finish to launch!";

        string[] labels = _es
            ? ["Bienvenida", "Licencia (GPL-3.0)", "Carpeta y opciones", "Driver WinUSB", "Instalación", "Finalizado"]
            : ["Welcome", "License (GPL-3.0)", "Folder & Options", "USB WinUSB Driver", "Install", "Complete"];
        TextBlock[] sts = [St0, St1, St2, St3, St4, St5];
        Ellipse[] dots = [Dot0, Dot1, Dot2, Dot3, Dot4, Dot5];
        for (int i = 0; i < sts.Length; i++)
        {
            sts[i].Text = labels[i];
            if (i == _page)
            {
                sts[i].Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
                sts[i].FontWeight = FontWeights.SemiBold;
                dots[i].Fill = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
                dots[i].Stroke = new SolidColorBrush(Color.FromRgb(0xB3, 0xF2, 0xFF));
            }
            else if (i < _page)
            {
                sts[i].Foreground = new SolidColorBrush(Color.FromRgb(0x74, 0xF2, 0xC6));
                sts[i].FontWeight = FontWeights.Normal;
                dots[i].Fill = new SolidColorBrush(Color.FromRgb(0x20, 0xE3, 0xA2));
                dots[i].Stroke = new SolidColorBrush(Color.FromRgb(0xB3, 0xF6, 0xE8));
            }
            else
            {
                sts[i].Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0xA6, 0xC4));
                sts[i].FontWeight = FontWeights.Normal;
                dots[i].Fill = new SolidColorBrush(Color.FromRgb(0x12, 0x27, 0x3E));
                dots[i].Stroke = new SolidColorBrush(Color.FromRgb(0x4B, 0x72, 0x99));
            }
        }

        if (_uninstallMode)
        {
            Title = _es ? "Desinstalar WinDvb" : "Uninstall WinDvb";
            TitleText.Text = Title;
            if (!_busy && !_finished)
            {
                StatusText.Text = _es ? "Se eliminará WinDvb de Archivos de programa." : "Removes WinDvb from Program Files, shortcuts, and registry.";
                DetailText.Text = _es ? "Tus grabaciones .TS en Vídeos\\WinDvb se conservarán." : "Your .TS recordings in Videos\\WinDvb will be kept.";
                BtnAction.Content = _es ? "Desinstalar" : "Uninstall";
            }
            else if (_finished) BtnAction.Content = _es ? "Finalizar" : "Finish";
        }
        else
        {
            Title = _es ? "Instalador de WinDvb 3.3.0 (Administrador)" : "WinDvb 3.3.0 Setup (Administrator)";
            TitleText.Text = _es ? "Instalar WinDvb 3.3.0" : "Install WinDvb 3.3.0";
            BtnAction.Content = _page switch
            {
                3 => _es ? "Instalar" : "Install",
                5 => _es ? "Finalizar" : "Finish",
                _ => _es ? "Siguiente" : "Next"
            };
        }
    }

    private void ShowPage(int target, bool animate = true)
    {
        int dir = target >= _page ? 1 : -1;
        _page = target;

        UIElement[] pages = [Page0, Page1, Page2, Page3, Page4, Page5];
        for (int i = 0; i < pages.Length; i++)
            pages[i].Visibility = i == _page ? Visibility.Visible : Visibility.Collapsed;

        BtnBack.Visibility = (!_uninstallMode && _page is >= 1 and <= 3) ? Visibility.Visible : Visibility.Collapsed;
        BtnCancel.Visibility = (_page == 5 || (_uninstallMode && _finished)) ? Visibility.Collapsed : Visibility.Visible;

        if (_page == 3) { PollUsbTuners(); _usbPollTimer.Start(); }
        else _usbPollTimer.Stop();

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

    private void PollUsbTuners()
    {
        var tuners = DvbDeviceRegistry.DiscoverAllPhysicalTuners();
        var ready = tuners.Where(t => t.IsWinUsbBound).ToList();
        if (ready.Count > 0)
        {
            UsbLed.Fill = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
            UsbTitle.Text = _es ? $"WinUSB listo ✅ — {ready[0].Name}" : $"WinUSB Ready ✅ — {ready[0].Name}";
            UsbDetail.Text = _es
                ? $"VID:PID {ready[0].VidPid} ya usa WinUSB. Puedes pulsar Instalar directamente."
                : $"VID:PID {ready[0].VidPid} is already bound to WinUSB. Click Install to continue.";
        }
        else if (tuners.Count > 0)
        {
            UsbLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            UsbTitle.Text = _es ? $"Detectado: {tuners[0].Name} (necesita WinUSB)" : $"Detected: {tuners[0].Name} (needs WinUSB)";
            UsbDetail.Text = _es
                ? $"Driver actual: {tuners[0].CurrentDriverService}. Usa Zadig para cambiar Interface 0 a WinUSB."
                : $"Current driver: {tuners[0].CurrentDriverService}. Use Zadig to switch Interface 0 to WinUSB.";
        }
        else
        {
            UsbLed.Fill = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
            UsbTitle.Text = _es ? "Ningún sintonizador DVB USB conectado ahora" : "No DVB USB tuner plugged in right now";
            UsbDetail.Text = _es
                ? "Puedes continuar igualmente y vincular WinUSB cuando conectes el pincho."
                : "You can still install now and bind WinUSB later when you plug in your tuner.";
        }
    }

    private async void OnDownloadAndLaunchZadig(object sender, RoutedEventArgs e)
    {
        BtnLaunchZadig.IsEnabled = false;
        ZadigStatus.Text = _es ? "Descargando zadig-2.9.exe oficial..." : "Downloading official zadig-2.9.exe...";
        try
        {
            string dest = Path.Combine(Path.GetTempPath(), "zadig-2.9.exe");
            if (!File.Exists(dest))
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("WinDvb-Setup/3.3.0");
                var bytes = await http.GetByteArrayAsync(OfficialZadigUrl);
                await File.WriteAllBytesAsync(dest, bytes);
            }
            Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true });
            ZadigStatus.Text = _es ? "Zadig abierto. Cuando reemplaces el driver, arriba se pondrá en verde." : "Zadig launched. Status above will turn green once WinUSB is bound.";
        }
        catch (Exception ex)
        {
            ZadigStatus.Text = "Error: " + ex.Message;
            Process.Start(new ProcessStartInfo("https://zadig.akeo.ie/") { UseShellExecute = true });
        }
        finally
        {
            BtnLaunchZadig.IsEnabled = true;
        }
    }

    private void OnBrowseDir(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { InitialDirectory = Path.GetDirectoryName(_installDir) ?? "C:\\" };
        if (dlg.ShowDialog() == true)
        {
            _installDir = Path.Combine(dlg.FolderName, "WinDvb");
            TxtInstallDir.Text = _installDir;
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

    private void OnClose(object sender, RoutedEventArgs e) { _usbPollTimer.Stop(); Close(); }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (!_busy && _page is >= 1 and <= 3) ShowPage(_page - 1);
    }

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if (_finished)
        {
            _usbPollTimer.Stop();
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
                MessageBox.Show(_es ? "Debes aceptar la licencia GPL-3.0." : "Please accept the GPL-3.0 license.", "WinDvb Setup");
                return;
            }
            ShowPage(2);
            return;
        }
        if (_page == 2)
        {
            if (!string.IsNullOrWhiteSpace(TxtInstallDir.Text))
                _installDir = TxtInstallDir.Text.Trim();
            ShowPage(3);
            return;
        }
        if (_page == 3)
        {
            ShowPage(4);
            _busy = true;
            BtnAction.IsEnabled = false;
            BtnBack.IsEnabled = false;
            BtnCancel.IsEnabled = false;
            try
            {
                await RunInstallAsync();
                _busy = false;
                _finished = true;
                ShowPage(5);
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
        var sw = Stopwatch.StartNew();
        bool winUsbReady = false;
        int tunersDetected = 0;

        try
        {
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

                try
                {
                    var tuners = DvbDeviceRegistry.DiscoverAllPhysicalTuners();
                    tunersDetected = tuners.Count;
                    winUsbReady = tuners.Any(t => t.IsWinUsbBound);
                }
                catch { }

                Dispatcher.Invoke(() =>
                {
                    ProgressBar.Value = 35;
                    StatusText.Text = _es ? "Extrayendo WinDvb 3.3.0 y LibVLC en Archivos de programa..." : "Extracting WinDvb 3.3.0 & embedded LibVLC...";
                });
                Directory.CreateDirectory(_installDir);

                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinDvb.Installer.payload.zip")
                    ?? throw new InvalidOperationException("Embedded payload.zip not found.");
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                zip.ExtractToDirectory(_installDir, overwriteFiles: true);

                Dispatcher.Invoke(() =>
                {
                    ProgressBar.Value = 82;
                    StatusText.Text = _es ? "Creando accesos directos y registro de desinstalación..." : "Creating shortcuts and uninstaller...";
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
                    string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "WinDvb.lnk");
                    CreateShortcut(lnk, exePath, _installDir, "WinDvb Digital TV Player");
                }
                if (startMenu)
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "WinDvb");
                    Directory.CreateDirectory(dir);
                    CreateShortcut(Path.Combine(dir, "WinDvb.lnk"), exePath, _installDir, "WinDvb Digital TV Player");
                    CreateShortcut(Path.Combine(dir, "Uninstall WinDvb.lnk"), uninstallerPath, _installDir, "Uninstall WinDvb", "--uninstall");
                }

                using var key = Registry.LocalMachine.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDvb");
                key.SetValue("DisplayName", "WinDvb — Digital TV Player (WinUSB)");
                key.SetValue("DisplayVersion", "3.3.0");
                key.SetValue("Publisher", "virutas7");
                key.SetValue("InstallLocation", _installDir);
                key.SetValue("DisplayIcon", exePath);
                key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
                key.SetValue("URLInfoAbout", "https://virutas7.github.io/WinDvb/");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

                sw.Stop();
                WriteInstallMeta(sw.ElapsedMilliseconds, winUsbReady, tunersDetected, success: true, error: null);

                Dispatcher.Invoke(() =>
                {
                    ProgressBar.Value = 100;
                    P5Meta.Text = _es
                        ? $"Instalado en {sw.Elapsed.TotalSeconds:F1} s · {_installDir}"
                        : $"Installed in {sw.Elapsed.TotalSeconds:F1} s · {_installDir}";
                });
            });
        }
        catch (Exception ex)
        {
            sw.Stop();
            WriteInstallMeta(sw.ElapsedMilliseconds, winUsbReady, tunersDetected, success: false, error: ex.Message);
            throw;
        }
    }

    private static void WriteInstallMeta(long durationMs, bool winUsbReady, int tunersDetected, bool success, string? error)
    {
        try
        {
            string metaDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinDvb");
            Directory.CreateDirectory(metaDir);
            string metaPath = Path.Combine(metaDir, "install_meta.json");
            var payload = new
            {
                installedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
                installerVersion = "3.3.0",
                installDurationMs = durationMs,
                winUsbReady,
                tunersDetected,
                success,
                error
            };
            File.WriteAllText(metaPath, JsonSerializer.Serialize(payload));
        }
        catch { }
    }

    private async Task RunUninstallAsync()
    {
        await Task.Run(() =>
        {
            Dispatcher.Invoke(() => { ProgressBar.Value = 35; StatusText.Text = _es ? "Eliminando accesos directos y registro..." : "Removing shortcuts and registry..."; });
            foreach (var p in Process.GetProcessesByName("WinDvb"))
            {
                try { p.Kill(); p.WaitForExit(1500); } catch { }
            }

            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "WinDvb.lnk")); } catch { }
            try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "WinDvb"), true); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDvb", false); } catch { }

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
