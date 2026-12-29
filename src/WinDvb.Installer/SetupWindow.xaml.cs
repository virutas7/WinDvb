using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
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
using WinDvb.Core.Usb;

using Path = System.IO.Path;

namespace WinDvb.Installer;

public partial class SetupWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const string SetupVersion = "4.4.0";

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly bool _uninstallMode;
    private readonly DispatcherTimer _usbPollTimer;
    private string _installDir;
    private bool _es;
    private int _page;
    private bool _busy;
    private bool _finished;
    private string? _pendingSelfDeletePath;

    public SetupWindow(bool uninstallMode)
    {
        _uninstallMode = uninstallMode;
        _es = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("es", StringComparison.OrdinalIgnoreCase);
        _installDir = ResolveInstalledDir();
        if (string.IsNullOrWhiteSpace(_installDir))
        {
            _installDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WinDvb");
        }

        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        Closing += (_, _) => SpawnPendingSelfDelete();
        TxtInstallDir.Text = _installDir;

        _usbPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _usbPollTimer.Tick += (_, _) => PollUsbTuners();

        if (_uninstallMode)
        {
            _installDir = ResolveInstalledDir();
            SideSteps.Visibility = Visibility.Collapsed;
            ShowPage(4, animate: false);
        }
        else
        {
            ShowPage(0, animate: false);
        }
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        ApplyLocalization();
    }

    private static string ResolveInstalledDir()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDvb");
            string? regDir = key?.GetValue("InstallLocation") as string;
            if (!string.IsNullOrWhiteSpace(regDir) && Directory.Exists(regDir))
                return regDir;
        }
        catch { }
        string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrWhiteSpace(exeDir) && File.Exists(Path.Combine(exeDir, "WinDvb.exe")))
            return exeDir;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinDvb");
    }

    private void OnSetEn(object sender, RoutedEventArgs e) { _es = false; ApplyLocalization(); }
    private void OnSetEs(object sender, RoutedEventArgs e) { _es = true; ApplyLocalization(); }

    private void ApplyLocalization()
    {
        SideVersionBadge.Text = $"v{SetupVersion} · RF Studio · x64";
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
            ? $"Instala WinDvb {SetupVersion} con soporte para 15 idiomas, nuevo tema oscuro refinado, navegación fluida sin lag y auto-actualización en 1 clic."
            : $"Installs WinDvb {SetupVersion} with 15-language auto-localization, refreshed dark studio theme, lag-free navigation & 1-click auto-updates.";
        P0H.Text = _es ? $"Novedades en WinDvb {SetupVersion}:" : $"What's new in WinDvb {SetupVersion}:";
        P0F1.Text = _es
            ? "•  15 idiomas con detección automática del sistema y selector desplegable en Ajustes"
            : "•  15 world languages with automatic OS detection & dropdown selector in Settings";
        P0F2.Text = _es
            ? "•  Nuevo tema Carbon Graphite + Electric Indigo, iconos vectoriales nítidos y barras de scroll oscuras"
            : "•  Refreshed Carbon Graphite + Indigo studio theme, razor-sharp vector icons & dark scrollbars";
        P0F3.Text = _es
            ? "•  Cambio de pestañas y sintonización asíncrona sin bloqueos ni lag en Radio y TV Analógica"
            : "•  Non-blocking async tuning, pooled radio spectrum bars & instant tab switching";
        P0F4.Text = _es
            ? "•  Auto-actualizador en 1 clic integrado y drivers automáticos WinUSB / libusbK"
            : "•  Built-in 1-click in-place auto-updater & automatic WinUSB / libusbK drivers";

        P1Sub.Text = _es
            ? "WinDvb es software libre de código abierto bajo licencia GNU GPL-3.0:"
            : "WinDvb is free open-source software licensed under GNU GPL-3.0:";
        P3Sub.Text = _es
            ? "Conecta tu receptor USB ahora. WinDvb instala WinUSB o libusbK automáticamente con 1 solo clic."
            : "Plug in your USB TV tuner now. WinDvb installs WinUSB or libusbK automatically in 1 click.";
        DriverInfoText.Text = _es
            ? "WinDvb incluye libusbK v3.1.0.0 firmado (148 KB) y usa el WinUSB nativo de Windows. Sin descargas externas ni Zadig."
            : "WinDvb embeds signed libusbK v3.1.0.0 (148 KB) and uses Windows inbox WinUSB — zero external downloads or Zadig.";
        BtnAutoInstallDriver.Content = _es
            ? "⚡ Instalar Driver USB automáticamente (1 clic)"
            : "⚡ Install USB Driver Automatically (1-Click)";
        DetailText.Text = _es
            ? $"Extrayendo WinDvb {SetupVersion} y LibVLC integrado en Archivos de programa..."
            : $"Extracting WinDvb {SetupVersion} & embedded LibVLC binaries to Program Files...";
        P5Title.Text = _es ? "✓ ¡Instalación completada!" : "✓ Installation Complete!";
        P5Sub.Text = _es
            ? $"WinDvb {SetupVersion} se ha instalado en Archivos de programa con accesos directos y desinstalador."
            : $"WinDvb {SetupVersion} is installed in Program Files with shortcuts and Windows uninstaller. Click Finish to launch!";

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
            Title = _es ? $"Instalador de WinDvb {SetupVersion} (Administrador)" : $"WinDvb {SetupVersion} Setup (Administrator)";
            TitleText.Text = _es ? $"Instalar WinDvb {SetupVersion}" : $"Install WinDvb {SetupVersion}";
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

        if (_page == 3) { BtnAction.IsEnabled = true; PollUsbTuners(); _usbPollTimer.Start(); }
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
        var ready = tuners.Where(t => t.IsDriverReady).ToList();
        var needK = tuners.Where(t => t.NeedsLibUsbK).ToList();
        var needInstall = tuners.Where(t => !t.IsDirectShowAnalog && !t.IsDriverReady).ToList();
        BtnAutoInstallDriver.IsEnabled = needInstall.Count > 0;

        if (needK.Count > 0)
        {
            UsbLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            UsbTitle.Text = _es
                ? $"⚠ {needK[0].Name} necesita libusbK"
                : $"⚠ {needK[0].Name} needs libusbK";
            UsbDetail.Text = _es
                ? $"Actual: {needK[0].CurrentDriverService}" + (needK[0].ProblemCode != 0 ? $" (Código {needK[0].ProblemCode})" : "") + ". Pulsa el botón de abajo para instalar libusbK automáticamente."
                : $"Current: {needK[0].CurrentDriverService}" + (needK[0].ProblemCode != 0 ? $" (Code {needK[0].ProblemCode})" : "") + ". Click below to install libusbK automatically.";
        }
        else if (needInstall.Count > 0)
        {
            UsbLed.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            UsbTitle.Text = _es
                ? $"Detectado: {needInstall[0].Name} (necesita {needInstall[0].RequiredDriver})"
                : $"Detected: {needInstall[0].Name} (needs {needInstall[0].RequiredDriver})";
            UsbDetail.Text = _es
                ? $"Driver actual: {needInstall[0].CurrentDriverService}. Pulsa el botón de abajo para instalar {needInstall[0].RequiredDriver}."
                : $"Current driver: {needInstall[0].CurrentDriverService}. Click below to install {needInstall[0].RequiredDriver}.";
        }
        else if (ready.Count > 0)
        {
            UsbLed.Fill = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
            UsbTitle.Text = _es
                ? $"{ready[0].CurrentDriverService} listo ✅ — {ready[0].Name}"
                : $"{ready[0].CurrentDriverService} Ready ✅ — {ready[0].Name}";
            UsbDetail.Text = _es
                ? $"VID:PID {ready[0].VidPid} ya está configurado correctamente. Puedes pulsar Instalar."
                : $"VID:PID {ready[0].VidPid} is configured properly. Click Install to continue.";
        }
        else
        {
            UsbLed.Fill = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
            UsbTitle.Text = _es ? "Ningún sintonizador DVB USB conectado ahora" : "No DVB USB tuner plugged in right now";
            UsbDetail.Text = _es
                ? "Puedes continuar igualmente y usar el botón 'Driver USB' dentro de WinDvb cuando conectes el pincho."
                : "You can install now and use the built-in 'USB Driver' button inside WinDvb later.";
        }
    }

    private async void OnAutoInstallDriverClick(object sender, RoutedEventArgs e)
    {
        var target = DvbDeviceRegistry.DiscoverAllPhysicalTuners()
            .FirstOrDefault(t => !t.IsDirectShowAnalog && !t.IsDriverReady);
        if (target == null) return;

        BtnAutoInstallDriver.IsEnabled = false;
        BtnAction.IsEnabled = false;
        BtnBack.IsEnabled = false;
        BtnCancel.IsEnabled = false;
        _busy = true;
        DriverProgressBar.Visibility = Visibility.Visible;
        DriverProgressBar.Value = 5;
        _usbPollTimer.Stop();

        var progress = new Progress<DriverInstallProgress>(p =>
        {
            DriverProgressBar.Value = p.Percent;
            DriverStepText.Text = p.Message;
        });

        try
        {
            var result = await UsbDriverInstaller.InstallDriverAsync(target, progress);
            DriverStepText.Text = result.Success ? $"✅ {result.Summary}" : $"❌ {result.Summary}";
        }
        catch (Exception ex)
        {
            DriverStepText.Text = "Error: " + ex.Message;
        }
        finally
        {
            _busy = false;
            BtnAction.IsEnabled = true;
            BtnBack.IsEnabled = true;
            BtnCancel.IsEnabled = true;
            PollUsbTuners();
            _usbPollTimer.Start();
        }
    }

    private void OnBrowseDir(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { InitialDirectory = Path.GetDirectoryName(_installDir) ?? "C:\\" };
        if (dlg.ShowDialog() == true)
        {
            string picked = dlg.FolderName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            _installDir = string.Equals(Path.GetFileName(picked), "WinDvb", StringComparison.OrdinalIgnoreCase)
                ? picked
                : Path.Combine(picked, "WinDvb");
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

    private void OnClose(object sender, RoutedEventArgs e)
    {
        _usbPollTimer.Stop();
        SpawnPendingSelfDelete();
        Close();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (!_busy && _page is >= 1 and <= 4) ShowPage(_page - 1);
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
                {
                    try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = true }); }
                    catch { try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = _installDir, UseShellExecute = true }); } catch { } }
                }
            }
            SpawnPendingSelfDelete();
            Close();
            return;
        }

        if (_uninstallMode)
        {
            _busy = true;
            BtnAction.IsEnabled = false;
            BtnCancel.IsEnabled = false;
            try
            {
                await RunUninstallAsync();
                _finished = true;
                BtnCancel.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Error: " + ex.Message;
                BtnCancel.IsEnabled = true;
                MessageBox.Show(ex.Message, "WinDvb Uninstall", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _busy = false;
                BtnAction.IsEnabled = true;
                ApplyLocalization();
            }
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
            string raw = (TxtInstallDir.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(raw) || !Path.IsPathFullyQualified(raw))
            {
                MessageBox.Show(_es ? "Introduce una ruta absoluta válida." : "Please enter a valid full install path.", "WinDvb Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string full = Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string? root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            {
                full = Path.Combine(full + Path.DirectorySeparatorChar, "WinDvb");
            }
            else if (!Path.GetFileName(full).Equals("WinDvb", StringComparison.OrdinalIgnoreCase) && Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any())
            {
                full = Path.Combine(full, "WinDvb");
            }
            _installDir = full;
            TxtInstallDir.Text = _installDir;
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
                BtnBack.Visibility = Visibility.Visible;
                BtnBack.IsEnabled = true;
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
                    using (p)
                    {
                        try
                        {
                            if (p.CloseMainWindow())
                                p.WaitForExit(2000);
                            if (!p.HasExited)
                            {
                                p.Kill();
                                p.WaitForExit(3000);
                            }
                        }
                        catch { }
                    }
                }

                try
                {
                    var tuners = DvbDeviceRegistry.DiscoverAllPhysicalTuners();
                    tunersDetected = tuners.Count;
                    winUsbReady = tuners.Any(t => t.IsDriverReady);
                }
                catch { }

                Dispatcher.Invoke(() =>
                {
                    ProgressBar.Value = 35;
                    StatusText.Text = _es ? $"Extrayendo WinDvb {SetupVersion} y LibVLC en Archivos de programa..." : $"Extracting WinDvb {SetupVersion} & embedded LibVLC...";
                });
                Directory.CreateDirectory(_installDir);

                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinDvb.Installer.payload.zip")
                    ?? throw new InvalidOperationException("Embedded payload.zip not found.");
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                // Stream per-entry extraction with real progress + record installed_files.txt manifest
                var manifest = new List<string>();
                string fullInstallRoot = Path.GetFullPath(_installDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                int totalEntries = Math.Max(1, zip.Entries.Count);
                int doneEntries = 0;
                int lastPct = 35;
                foreach (var entry in zip.Entries)
                {
                    doneEntries++;
                    string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    string destPath = Path.GetFullPath(Path.Combine(fullInstallRoot, rel));
                    if (!destPath.StartsWith(fullInstallRoot, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(destPath);
                        continue;
                    }
                    string? dd = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(dd)) Directory.CreateDirectory(dd);
                    for (int attempt = 1; ; attempt++)
                    {
                        try
                        {
                            entry.ExtractToFile(destPath, overwrite: true);
                            break;
                        }
                        catch (IOException) when (attempt < 5)
                        {
                            Thread.Sleep(500);
                        }
                    }
                    manifest.Add(rel);
                    int pct = 35 + (int)(doneEntries * 46.0 / totalEntries);
                    if (pct != lastPct)
                    {
                        lastPct = pct;
                        Dispatcher.Invoke(() => ProgressBar.Value = pct);
                    }
                }
                File.WriteAllLines(Path.Combine(_installDir, "installed_files.txt"), manifest, System.Text.Encoding.UTF8);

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
                key.SetValue("DisplayName", "WinDvb — Digital, Analog TV & Radio Studio");
                key.SetValue("DisplayVersion", SetupVersion);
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
        var payload = new
        {
            installedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            installerVersion = SetupVersion,
            installDurationMs = durationMs,
            winUsbReady,
            tunersDetected,
            success,
            error
        };
        string json = JsonSerializer.Serialize(payload);
        try
        {
            string metaDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinDvb");
            Directory.CreateDirectory(metaDir);
            File.WriteAllText(Path.Combine(metaDir, "install_meta.json"), json);
        }
        catch { }
        try
        {
            string progDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "WinDvb");
            Directory.CreateDirectory(progDir);
            File.WriteAllText(Path.Combine(progDir, "install_meta.json"), json);
        }
        catch { }
    }

    private async Task RunUninstallAsync()
    {
        string? selfPath = Environment.ProcessPath;
        bool needSelfDelete = false;
        await Task.Run(() =>
        {
            Dispatcher.Invoke(() => { ProgressBar.Value = 35; StatusText.Text = _es ? "Eliminando accesos directos y registro..." : "Removing shortcuts and registry..."; });
            foreach (var p in Process.GetProcessesByName("WinDvb"))
            {
                using (p)
                {
                    try
                    {
                        if (p.CloseMainWindow())
                            p.WaitForExit(2000);
                        if (!p.HasExited)
                        {
                            p.Kill();
                            p.WaitForExit(3000);
                        }
                    }
                    catch { }
                }
            }

            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "WinDvb.lnk")); } catch { }
            try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "WinDvb"), true); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDvb", false); } catch { }

            Dispatcher.Invoke(() => { ProgressBar.Value = 80; StatusText.Text = _es ? "Eliminando archivos..." : "Removing application files..."; });
            if (Directory.Exists(_installDir))
            {
                string manifestPath = Path.Combine(_installDir, "installed_files.txt");
                if (File.Exists(manifestPath))
                {
                    foreach (string rel in File.ReadAllLines(manifestPath))
                    {
                        if (string.IsNullOrWhiteSpace(rel)) continue;
                        string fp = Path.GetFullPath(Path.Combine(_installDir, rel.Trim()));
                        if (!fp.StartsWith(Path.GetFullPath(_installDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!string.IsNullOrEmpty(selfPath) && fp.Equals(selfPath, StringComparison.OrdinalIgnoreCase))
                        {
                            needSelfDelete = true;
                            continue;
                        }
                        try { if (File.Exists(fp)) File.Delete(fp); } catch { }
                    }
                    try { File.Delete(manifestPath); } catch { }
                    string uninst = Path.Combine(_installDir, "Uninstall-WinDvb.exe");
                    if (!string.IsNullOrEmpty(selfPath) && uninst.Equals(selfPath, StringComparison.OrdinalIgnoreCase))
                        needSelfDelete = true;
                    else
                        try { if (File.Exists(uninst)) File.Delete(uninst); } catch { }
                }
                else
                {
                    foreach (var file in Directory.GetFiles(_installDir, "*", SearchOption.AllDirectories))
                    {
                        if (!string.IsNullOrEmpty(selfPath) && file.Equals(selfPath, StringComparison.OrdinalIgnoreCase))
                        {
                            needSelfDelete = true;
                            continue;
                        }
                        try { File.Delete(file); } catch { }
                    }
                }
                foreach (var sub in Directory.GetDirectories(_installDir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                {
                    try { if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub, false); } catch { }
                }
                if (!needSelfDelete)
                {
                    try { if (!Directory.EnumerateFileSystemEntries(_installDir).Any()) Directory.Delete(_installDir, false); } catch { }
                }
            }

            if (needSelfDelete && !string.IsNullOrEmpty(selfPath))
                _pendingSelfDeletePath = selfPath;

            Dispatcher.Invoke(() => { ProgressBar.Value = 100; StatusText.Text = _es ? "WinDvb ha sido desinstalado." : "WinDvb has been uninstalled."; });
        });
    }

    private void SpawnPendingSelfDelete()
    {
        string? selfPath = _pendingSelfDeletePath;
        _pendingSelfDeletePath = null;
        if (string.IsNullOrEmpty(selfPath)) return;
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe",
                $"/c for /L %i in (1,1,15) do (del /f /q \"{selfPath}\" >nul 2>&1 & if not exist \"{selfPath}\" (rmdir \"{_installDir}\" >nul 2>&1 & exit /b 0) & ping -n 2 127.0.0.1 >nul)")
            {
                WorkingDirectory = Path.GetTempPath(),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch { }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string description, string args = "")
    {
        object? shellObj = null;
        object? lnkObj = null;
        try
        {
            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            shellObj = Activator.CreateInstance(shellType);
            if (shellObj == null) return;
            dynamic shell = shellObj;
            lnkObj = shell.CreateShortcut(shortcutPath);
            dynamic lnk = lnkObj;
            lnk.TargetPath = targetPath;
            lnk.WorkingDirectory = workingDir;
            lnk.Description = description;
            if (!string.IsNullOrEmpty(args)) lnk.Arguments = args;
            lnk.Save();
        }
        catch { }
        finally
        {
            if (lnkObj != null && Marshal.IsComObject(lnkObj)) try { Marshal.FinalReleaseComObject(lnkObj); } catch { }
            if (shellObj != null && Marshal.IsComObject(shellObj)) try { Marshal.FinalReleaseComObject(shellObj); } catch { }
        }
    }
}
