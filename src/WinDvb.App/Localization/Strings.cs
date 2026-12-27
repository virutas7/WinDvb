using System.ComponentModel;
using WinDvb.Core.Services;

namespace WinDvb.App.Localization;

public sealed class Strings : INotifyPropertyChanged
{
    public static Strings Instance { get; } = new();

    public static readonly (string Code, string NativeName)[] SupportedLanguages =
    [
        ("en", "English"),
        ("es", "Español"),
        ("zh", "中文 (简体)"),
        ("hi", "हिन्दी"),
        ("ar", "العربية"),
        ("pt", "Português"),
        ("fr", "Français"),
        ("de", "Deutsch"),
        ("ru", "Русский"),
        ("ja", "日本語"),
        ("ko", "한국어"),
        ("it", "Italiano"),
        ("tr", "Türkçe"),
        ("pl", "Polski"),
        ("nl", "Nederlands")
    ];

    private string _lang = "en";
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Language
    {
        get => _lang;
        set
        {
            string normalized = AppSettings.NormalizeLanguage(value);
            if (_lang == normalized) return;
            _lang = normalized;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public string T(string key)
    {
        if (Translations.TryGetValue(_lang, out var dict) && dict.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val))
            return val;
        if (Translations.TryGetValue("en", out var en) && en.TryGetValue(key, out var fallback))
            return fallback;
        return key;
    }

    // Top bar & actions
    public string Connect => T(nameof(Connect));
    public string Disconnect => T(nameof(Disconnect));
    public string Refresh => T(nameof(Refresh));
    public string UsbDriver => T(nameof(UsbDriver));
    public string Zadig => UsbDriver;
    public string UpdateAvailable => T(nameof(UpdateAvailable));

    // Nav rail
    public string NavLive => T(nameof(NavLive));
    public string NavRadio => T(nameof(NavRadio));
    public string NavAnalog => T(nameof(NavAnalog));
    public string NavScan => T(nameof(NavScan));
    public string NavDvr => T(nameof(NavDvr));
    public string NavSignal => T(nameof(NavSignal));
    public string NavLab => T(nameof(NavLab));
    public string NavSettings => T(nameof(NavSettings));

    // Live TV
    public string LiveStandbyLabel => T(nameof(LiveStandbyLabel));
    public string StandbyTitle => T(nameof(StandbyTitle));
    public string StandbySub => T(nameof(StandbySub));
    public string BufferingTitle => T(nameof(BufferingTitle));
    public string BufferingSub => T(nameof(BufferingSub));
    public string WatchStream => T(nameof(WatchStream));
    public string ScanChannels => T(nameof(ScanChannels));
    public string OpenExternalVlc => T(nameof(OpenExternalVlc));
    public string Record => T(nameof(Record));
    public string StopRecord => T(nameof(StopRecord));
    public string Fullscreen => T(nameof(Fullscreen));
    public string AudioTrack => T(nameof(AudioTrack));
    public string Subtitles => T(nameof(Subtitles));
    public string Aspect => T(nameof(Aspect));
    public string Snapshot => T(nameof(Snapshot));
    public string ChannelGuide => T(nameof(ChannelGuide));
    public string SearchHint => T(nameof(SearchHint));
    public string FilterAll => T(nameof(FilterAll));
    public string FilterFav => T(nameof(FilterFav));
    public string FilterTv => T(nameof(FilterTv));
    public string FilterRadio => T(nameof(FilterRadio));
    public string DirectTune => T(nameof(DirectTune));
    public string TuneBtn => T(nameof(TuneBtn));
    public string NoChannels => T(nameof(NoChannels));
    public string NoDevices => T(nameof(NoDevices));
    public string ShortcutsTip => T(nameof(ShortcutsTip));

    // Radio & Analog
    public string RadioTitle => T(nameof(RadioTitle));
    public string RadioSub => T(nameof(RadioSub));
    public string FmBand => T(nameof(FmBand));
    public string DabBand => T(nameof(DabBand));
    public string IsdbtBand => T(nameof(IsdbtBand));
    public string AutoScanFm => T(nameof(AutoScanFm));
    public string SaveStation => T(nameof(SaveStation));
    public string SavedFmStations => T(nameof(SavedFmStations));
    public string SavedDabServices => T(nameof(SavedDabServices));
    public string SavedIsdbtChannels => T(nameof(SavedIsdbtChannels));
    public string ClearList => T(nameof(ClearList));
    public string AutoGainLabel => T(nameof(AutoGainLabel));
    public string ForceMonoLabel => T(nameof(ForceMonoLabel));
    public string DeEmphasisLabel => T(nameof(DeEmphasisLabel));
    public string AnalogTitle => T(nameof(AnalogTitle));
    public string AnalogStandby => T(nameof(AnalogStandby));
    public string StartCapture => T(nameof(StartCapture));
    public string StopBtn => T(nameof(StopBtn));

    // Scan
    public string ScanTitle => T(nameof(ScanTitle));
    public string ScanDesc => T(nameof(ScanDesc));
    public string StartScan => T(nameof(StartScan));
    public string StopScan => T(nameof(StopScan));
    public string ClearChannels => T(nameof(ClearChannels));
    public string ScanIdle => T(nameof(ScanIdle));
    public string ExperimentalNote => T(nameof(ExperimentalNote));
    public string ScanCapRtlOnlyFmt => T(nameof(ScanCapRtlOnlyFmt));
    public string ScanCapAllFmt => T(nameof(ScanCapAllFmt));
    public string ScanUnsupportedFmt => T(nameof(ScanUnsupportedFmt));

    // DVR
    public string DvrTitle => T(nameof(DvrTitle));
    public string DvrDesc => T(nameof(DvrDesc));
    public string OpenFolder => T(nameof(OpenFolder));
    public string PlayInApp => T(nameof(PlayInApp));
    public string Delete => T(nameof(Delete));
    public string NoRecordings => T(nameof(NoRecordings));

    // Signal
    public string SignalTitle => T(nameof(SignalTitle));
    public string SignalDesc => T(nameof(SignalDesc));
    public string ReceptionStatus => T(nameof(ReceptionStatus));
    public string SigStrength => T(nameof(SigStrength));
    public string SigQuality => T(nameof(SigQuality));
    public string DipoleCalc => T(nameof(DipoleCalc));
    public string EachElement => T(nameof(EachElement));
    public string TotalSpan => T(nameof(TotalSpan));
    public string Oscilloscope => T(nameof(Oscilloscope));
    public string DemodTel => T(nameof(DemodTel));

    // Lab
    public string LabTitle => T(nameof(LabTitle));
    public string LabDesc => T(nameof(LabDesc));
    public string SweepTitle => T(nameof(SweepTitle));
    public string SweepBtn => T(nameof(SweepBtn));
    public string SweepStop => T(nameof(SweepStop));
    public string SweepHint => T(nameof(SweepHint));
    public string PidTitle => T(nameof(PidTitle));
    public string EqTitle => T(nameof(EqTitle));
    public string EqPreset => T(nameof(EqPreset));
    public string LanCardTitle => T(nameof(LanCardTitle));
    public string LanToggle => T(nameof(LanToggle));
    public string LanHint => T(nameof(LanHint));
    public string PluginsTitle => T(nameof(PluginsTitle));
    public string ImportPack => T(nameof(ImportPack));
    public string OpenPlugins => T(nameof(OpenPlugins));
    public string PostRecLabel => T(nameof(PostRecLabel));
    public string Browse => T(nameof(Browse));
    public string VideoTweaksTitle => T(nameof(VideoTweaksTitle));
    public string ResetBtn => T(nameof(ResetBtn));
    public string AudioSyncLabel => T(nameof(AudioSyncLabel));
    public string BufferLabel => T(nameof(BufferLabel));

    // Settings
    public string SettingsTitle => T(nameof(SettingsTitle));
    public string SettingsDesc => T(nameof(SettingsDesc));
    public string GeneralCard => T(nameof(GeneralCard));
    public string LangLabel => T(nameof(LangLabel));
    public string DefaultRegionLabel => T(nameof(DefaultRegionLabel));
    public string HwDecodeLabel => T(nameof(HwDecodeLabel));
    public string DeinterlaceLabel => T(nameof(DeinterlaceLabel));
    public string RunWizard => T(nameof(RunWizard));
    public string UpdatesCard => T(nameof(UpdatesCard));
    public string AutoUpdateAlwaysOn => T(nameof(AutoUpdateAlwaysOn));
    public string CheckNow => T(nameof(CheckNow));
    public string InstallUpdate => T(nameof(InstallUpdate));
    public string CheckingUpdates => T(nameof(CheckingUpdates));
    public string UpdateCheckFailed => T(nameof(UpdateCheckFailed));
    public string UpToDateFmt => T(nameof(UpToDateFmt));
    public string UpdateAvailableFmt => T(nameof(UpdateAvailableFmt));
    public string AdvDiagTitle => T(nameof(AdvDiagTitle));
    public string TelemetryToggle => T(nameof(TelemetryToggle));
    public string TelemetryDesc => T(nameof(TelemetryDesc));
    public string OpenTelemetryLog => T(nameof(OpenTelemetryLog));
    public string PendingEventsLabel => T(nameof(PendingEventsLabel));
    public string CopyUrl => T(nameof(CopyUrl));
    public string V4CardTitle => T(nameof(V4CardTitle));
    public string VgaLabel => T(nameof(VgaLabel));
    public string NotchLabel => T(nameof(NotchLabel));

    // Update modal
    public string UpdateBadge => T(nameof(UpdateBadge));
    public string UpdateHeadlineDefault => T(nameof(UpdateHeadlineDefault));
    public string UpdateSub => T(nameof(UpdateSub));
    public string UpdateNotesHeader => T(nameof(UpdateNotesHeader));
    public string UpdateViewGitHub => T(nameof(UpdateViewGitHub));
    public string UpdateLater => T(nameof(UpdateLater));
    public string UpdateNowBtn => T(nameof(UpdateNowBtn));
    public string UpdateDownloading => T(nameof(UpdateDownloading));
    public string UpdateVerifying => T(nameof(UpdateVerifying));
    public string UpdateLaunching => T(nameof(UpdateLaunching));
    public string UpdateUacCancelled => T(nameof(UpdateUacCancelled));
    public string UpdateFailedPrefix => T(nameof(UpdateFailedPrefix));

    // Onboarding
    public string OnboardingSub => T(nameof(OnboardingSub));
    public string OnboardingWelcome => T(nameof(OnboardingWelcome));
    public string OnboardingWelcomeSub => T(nameof(OnboardingWelcomeSub));
    public string OnboardingLangPrompt => T(nameof(OnboardingLangPrompt));
    public string OnboardingUsbTitle => T(nameof(OnboardingUsbTitle));
    public string OnboardingUsbSub => T(nameof(OnboardingUsbSub));
    public string OnboardingDriverBtn => T(nameof(OnboardingDriverBtn));
    public string OnboardingDriverHint => T(nameof(OnboardingDriverHint));
    public string OnboardingRegionTitle => T(nameof(OnboardingRegionTitle));
    public string OnboardingRegionSub => T(nameof(OnboardingRegionSub));
    public string OnboardingReadyTitle => T(nameof(OnboardingReadyTitle));
    public string OnboardingReadySub => T(nameof(OnboardingReadySub));
    public string OnboardingBack => T(nameof(OnboardingBack));
    public string OnboardingNext => T(nameof(OnboardingNext));
    public string OnboardingLaunch => T(nameof(OnboardingLaunch));

    public string FormatAdvice(string code, double snrDb, int ber, long freqHz, double qcm)
    {
        double mhz = freqHz / 1_000_000.0;
        return code switch
        {
            "excellent" => string.Format(T("AdviceExcellent"), snrDb, ber),
            "marginal" => string.Format(T("AdviceMarginal"), snrDb, qcm),
            "no_rf" => string.Format(T("AdviceNoRf"), mhz),
            "searching" => string.Format(T("AdviceSearching"), mhz),
            _ => T("AdviceIdle")
        };
    }

    public static (bool Passed, string Summary) RunSelfTest()
    {
        if (SupportedLanguages.Length < 15)
            return (false, $"Expected >= 15 languages, got {SupportedLanguages.Length}");

        string[] requiredKeys =
        [
            "NavLive", "NavRadio", "NavAnalog", "NavScan", "NavDvr", "NavSignal", "NavLab", "NavSettings",
            "Connect", "Disconnect", "UsbDriver", "StandbyTitle", "WatchStream", "ScanChannels",
            "SettingsTitle", "LangLabel", "UpdateNowBtn", "UpdateLater", "OnboardingWelcome"
        ];

        foreach (var (code, _) in SupportedLanguages)
        {
            if (!Translations.TryGetValue(code, out var dict))
                return (false, $"Missing translation dictionary for '{code}'");
            foreach (var k in requiredKeys)
            {
                if (!dict.TryGetValue(k, out var val) || string.IsNullOrWhiteSpace(val))
                    return (false, $"Missing key '{k}' in language '{code}'");
            }
        }

        if (AppSettings.NormalizeLanguage("xx-YY") != "en")
            return (false, "Unknown locale fallback did not return 'en'");
        if (AppSettings.NormalizeLanguage("ja-JP") != "ja")
            return (false, "Locale normalization failed for 'ja-JP'");
        if (AppSettings.NormalizeLanguage("zh-CN") != "zh")
            return (false, "Locale normalization failed for 'zh-CN'");

        return (true, $"Languages={SupportedLanguages.Length}/15, Keys={requiredKeys.Length}/lang, AutoDetect+Fallback=OK");
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Translations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = new()
        {
            ["Connect"] = "Connect", ["Disconnect"] = "Disconnect", ["Refresh"] = "Refresh", ["UsbDriver"] = "USB Driver", ["UpdateAvailable"] = "Update available",
            ["NavLive"] = "Live TV", ["NavRadio"] = "Radio", ["NavAnalog"] = "Analog", ["NavScan"] = "Scan", ["NavDvr"] = "DVR", ["NavSignal"] = "Signal", ["NavLab"] = "RF Lab", ["NavSettings"] = "Settings",
            ["LiveStandbyLabel"] = "STANDBY",
            ["StandbyTitle"] = "Ready to watch Live TV",
            ["StandbySub"] = "Connect a compatible USB tuner, scan your region, or select a saved channel to start playback.",
            ["BufferingTitle"] = "Buffering live broadcast...",
            ["BufferingSub"] = "Waiting for PAT/PMT tables and video keyframe...",
            ["WatchStream"] = "Watch Live", ["ScanChannels"] = "Scan Channels", ["OpenExternalVlc"] = "External VLC",
            ["Record"] = "Record", ["StopRecord"] = "Stop", ["Fullscreen"] = "Fullscreen",
            ["AudioTrack"] = "Audio", ["Subtitles"] = "Subs", ["Aspect"] = "Aspect", ["Snapshot"] = "Snapshot",
            ["ChannelGuide"] = "Channel Guide", ["SearchHint"] = "Search channels...",
            ["FilterAll"] = "All", ["FilterFav"] = "Favs", ["FilterTv"] = "TV", ["FilterRadio"] = "Radio",
            ["DirectTune"] = "DIRECT TUNE", ["TuneBtn"] = "Tune",
            ["NoChannels"] = "No channels in this view. Run a scan or tune an active frequency.",
            ["NoDevices"] = "No tuner detected — click USB Driver to configure",
            ["ShortcutsTip"] = "Space Play/Stop · M Mute · F Fullscreen · R Record · S Snapshot · PgUp/PgDn Zap",
            ["RadioTitle"] = "Radio", ["RadioSub"] = "FM Stereo RDS, Band III DAB/DAB+, and ISDB-T 1-Seg receiver",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "Scan FM (87.5–108)", ["SaveStation"] = "Save Station",
            ["SavedFmStations"] = "Saved FM Stations", ["SavedDabServices"] = "Saved DAB Services", ["SavedIsdbtChannels"] = "Saved ISDB-T Channels", ["ClearList"] = "Clear",
            ["AutoGainLabel"] = "Auto RF Gain", ["ForceMonoLabel"] = "Force Mono", ["DeEmphasisLabel"] = "De-emphasis:",
            ["AnalogTitle"] = "Analog TV & Capture", ["AnalogStandby"] = "Select a tuner or DirectShow capture device and press Start.",
            ["StartCapture"] = "Start Capture", ["StopBtn"] = "Stop",
            ["ScanTitle"] = "Channel Scan", ["ScanDesc"] = "Choose your region or broadcast standard to scan and save channels.",
            ["StartScan"] = "Start Scan", ["StopScan"] = "Stop", ["ClearChannels"] = "Clear Saved", ["ScanIdle"] = "Ready to scan",
            ["ExperimentalNote"] = "Note: RTL2832U / Blog V4 and Hauppauge HVR-900H are hardware-verified. AF9035 and CXUSB tuners are beta.",
            ["ScanCapRtlOnlyFmt"] = "Connected tuner: {0} — supports DVB-T (VHF/UHF), FM RDS, DAB+ & ISDB-T 1-Seg. DVB-T2 / DVB-C presets require a DVB-T2/C tuner (e.g. MyGica T230C / Si2168).",
            ["ScanCapAllFmt"] = "Connected tuner: {0} — supports {1}.",
            ["ScanUnsupportedFmt"] = "Your connected tuner ({0}) supports {1} only. This preset requires {2}.",
            ["DvrTitle"] = "Recordings", ["DvrDesc"] = "Lossless MPEG-TS recordings stored in Videos\\WinDvb.",
            ["OpenFolder"] = "Open Folder", ["PlayInApp"] = "Play", ["Delete"] = "Delete",
            ["NoRecordings"] = "No recordings yet. Press Record in Live TV to capture a broadcast.",
            ["SignalTitle"] = "Signal Diagnostics", ["SignalDesc"] = "Demodulator telemetry, 60-second SNR scope, and dipole calculator.",
            ["ReceptionStatus"] = "Reception Status", ["SigStrength"] = "Signal Strength (DAGC)", ["SigQuality"] = "Signal Quality (SNR)",
            ["DipoleCalc"] = "Quarter-Wave Antenna (λ/4)", ["EachElement"] = "Element (λ/4)", ["TotalSpan"] = "Full Dipole",
            ["Oscilloscope"] = "SNR History (60 s · green = 15 dB)", ["DemodTel"] = "Demodulator Telemetry",
            ["LabTitle"] = "RF & Audio Lab", ["LabDesc"] = "UHF spectrum sweep, MPEG-TS PID inspector, 10-band equalizer, and optional LAN server.",
            ["SweepTitle"] = "UHF Spectrum Sweep (Ch 21–60)", ["SweepBtn"] = "Start Sweep", ["SweepStop"] = "Stop",
            ["SweepHint"] = "Click any bar to tune that frequency in Live TV.", ["PidTitle"] = "MPEG-TS PID Inspector",
            ["EqTitle"] = "10-Band Audio Equalizer", ["EqPreset"] = "Preset:",
            ["LanCardTitle"] = "LAN HTTP Server (Optional)", ["LanToggle"] = "Enable local HTTP stream (/stream.ts & .m3u for VLC/Kodi)",
            ["LanHint"] = "Local playback runs directly in memory. Enable this only to share streams on your LAN.",
            ["PluginsTitle"] = "Channel Packs & Post-Record Hook", ["ImportPack"] = "Import .JSON", ["OpenPlugins"] = "Plugins Folder",
            ["PostRecLabel"] = "Script to run after recording stops (use {file}):", ["Browse"] = "Browse...",
            ["VideoTweaksTitle"] = "Picture Controls", ["ResetBtn"] = "Reset", ["AudioSyncLabel"] = "Audio Delay:", ["BufferLabel"] = "Live Buffer (ms)",
            ["SettingsTitle"] = "Settings", ["SettingsDesc"] = "Language, decoding, updates, and hardware diagnostics.",
            ["GeneralCard"] = "General & Playback", ["LangLabel"] = "Language", ["DefaultRegionLabel"] = "Default broadcast region",
            ["HwDecodeLabel"] = "Hardware video decoding (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Deinterlace mode", ["RunWizard"] = "Setup Guide",
            ["UpdatesCard"] = "Updates", ["AutoUpdateAlwaysOn"] = "Automatic update checks are always enabled on startup.",
            ["CheckNow"] = "Check Now", ["InstallUpdate"] = "Update Now", ["CheckingUpdates"] = "Checking for updates...",
            ["UpdateCheckFailed"] = "Could not reach GitHub.", ["UpToDateFmt"] = "You're up to date (v{0}).", ["UpdateAvailableFmt"] = "Update available: v{0}",
            ["AdvDiagTitle"] = "Diagnostics & Telemetry",
            ["TelemetryToggle"] = "Send anonymous RF metrics, decode stats, and error reports",
            ["TelemetryDesc"] = "Sends technical metadata only (OS, VID:PID, frequency, SNR/BER, decode counts, and scrubbed traces). No IPs, usernames, or media.",
            ["OpenTelemetryLog"] = "Open Local Queue", ["PendingEventsLabel"] = "Queued events:", ["CopyUrl"] = "Copy URL",
            ["V4CardTitle"] = "RTL-SDR Blog V4 Tuning", ["VgaLabel"] = "VGA Gain (reg 0x0C)", ["NotchLabel"] = "UHF Broadcast Notch (reg 0x17)",
            ["UpdateBadge"] = "UPDATE AVAILABLE", ["UpdateHeadlineDefault"] = "Stability, signal, and performance improvements",
            ["UpdateSub"] = "Downloads and installs automatically in place, then restarts WinDvb.",
            ["UpdateNotesHeader"] = "Release highlights", ["UpdateViewGitHub"] = "View full release on GitHub",
            ["UpdateLater"] = "Later", ["UpdateNowBtn"] = "Update & Restart Now",
            ["UpdateDownloading"] = "Downloading v{0}...", ["UpdateVerifying"] = "Verifying package...",
            ["UpdateLaunching"] = "Installing and restarting WinDvb...",
            ["UpdateUacCancelled"] = "Administrator permission cancelled — click Update to retry.",
            ["UpdateFailedPrefix"] = "Update failed: ",
            ["OnboardingSub"] = "First-Run Setup", ["OnboardingWelcome"] = "Welcome to WinDvb",
            ["OnboardingWelcomeSub"] = "Watch DVB-T/T2/C and Analog TV, listen to FM Stereo RDS and DAB+, with built-in USB drivers.",
            ["OnboardingLangPrompt"] = "Language", ["OnboardingUsbTitle"] = "USB Tuner & Drivers",
            ["OnboardingUsbSub"] = "WinDvb configures WinUSB or libusbK automatically with a single click.",
            ["OnboardingDriverBtn"] = "Install USB Driver", ["OnboardingDriverHint"] = "Installs WinUSB or embedded libusbK with one UAC prompt.",
            ["OnboardingRegionTitle"] = "Broadcast Region", ["OnboardingRegionSub"] = "Choose your region so scanning uses the right channel grid.",
            ["OnboardingReadyTitle"] = "Ready to go", ["OnboardingReadySub"] = "Hardware decoding and automatic updates are enabled.",
            ["OnboardingBack"] = "Back", ["OnboardingNext"] = "Next", ["OnboardingLaunch"] = "Launch WinDvb",
            ["AdviceExcellent"] = "Strong signal ({0:F1} dB · BER {1}). Ready for playback and recording.",
            ["AdviceMarginal"] = "Marginal signal ({0:F1} dB). Adjust antenna (~{1:F1} cm/element) or move near a window.",
            ["AdviceNoRf"] = "No usable RF signal at {0:0.#} MHz. Check antenna and frequency.",
            ["AdviceSearching"] = "Searching for OFDM carrier at {0:0.#} MHz...",
            ["AdviceIdle"] = "Connect your USB tuner and click USB Driver to configure it in one click."
        },
        ["es"] = new()
        {
            ["Connect"] = "Conectar", ["Disconnect"] = "Desconectar", ["Refresh"] = "Actualizar", ["UsbDriver"] = "Driver USB", ["UpdateAvailable"] = "Actualización disponible",
            ["NavLive"] = "TV Directo", ["NavRadio"] = "Radio", ["NavAnalog"] = "Analógico", ["NavScan"] = "Escáner", ["NavDvr"] = "DVR", ["NavSignal"] = "Señal RF", ["NavLab"] = "Lab RF", ["NavSettings"] = "Ajustes",
            ["LiveStandbyLabel"] = "EN ESPERA",
            ["StandbyTitle"] = "Listo para ver Televisión",
            ["StandbySub"] = "Conecta un receptor USB compatible, escanea tu región o elige un canal guardado para empezar.",
            ["BufferingTitle"] = "Sincronizando emisión...", ["BufferingSub"] = "Esperando tablas PAT/PMT y fotograma clave...",
            ["WatchStream"] = "Ver directo", ["ScanChannels"] = "Buscar canales", ["OpenExternalVlc"] = "VLC externo",
            ["Record"] = "Grabar", ["StopRecord"] = "Detener", ["Fullscreen"] = "Pantalla completa",
            ["AudioTrack"] = "Audio", ["Subtitles"] = "Subs", ["Aspect"] = "Formato", ["Snapshot"] = "Captura",
            ["ChannelGuide"] = "Guía de canales", ["SearchHint"] = "Buscar canal...",
            ["FilterAll"] = "Todos", ["FilterFav"] = "Favs", ["FilterTv"] = "TV", ["FilterRadio"] = "Radio",
            ["DirectTune"] = "SINTONÍA DIRECTA", ["TuneBtn"] = "Ir",
            ["NoChannels"] = "Sin canales en esta vista. Inicia un escaneo o sintoniza una frecuencia.",
            ["NoDevices"] = "Sin sintonizador — pulsa Driver USB para configurar",
            ["ShortcutsTip"] = "Espacio Play/Stop · M Silencio · F Pantalla completa · R Grabar · S Captura · RePág/AvPág Zapping",
            ["RadioTitle"] = "Radio", ["RadioSub"] = "Receptor FM Estéreo RDS, DAB/DAB+ Banda III e ISDB-T 1-Seg",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "Escanear FM (87.5–108)", ["SaveStation"] = "Guardar emisora",
            ["SavedFmStations"] = "Emisoras FM guardadas", ["SavedDabServices"] = "Servicios DAB guardados", ["SavedIsdbtChannels"] = "Canales ISDB-T guardados", ["ClearList"] = "Borrar",
            ["AutoGainLabel"] = "Ganancia RF automática", ["ForceMonoLabel"] = "Forzar Mono", ["DeEmphasisLabel"] = "De-énfasis:",
            ["AnalogTitle"] = "TV Analógica y Captura", ["AnalogStandby"] = "Elige un sintonizador o capturadora DirectShow y pulsa Iniciar.",
            ["StartCapture"] = "Iniciar captura", ["StopBtn"] = "Detener",
            ["ScanTitle"] = "Escáner de canales", ["ScanDesc"] = "Elige tu región o estándar de emisión para buscar y guardar canales.",
            ["StartScan"] = "Iniciar escaneo", ["StopScan"] = "Detener", ["ClearChannels"] = "Borrar lista", ["ScanIdle"] = "Listo para escanear",
            ["ExperimentalNote"] = "Nota: RTL2832U / Blog V4 y Hauppauge HVR-900H están verificados en hardware real. AF9035 y CXUSB están en beta.",
            ["ScanCapRtlOnlyFmt"] = "Sintonizador conectado: {0} — soporta DVB-T (VHF/UHF), FM RDS, DAB+ e ISDB-T 1-Seg. Los perfiles DVB-T2 / DVB-C requieren un pincho DVB-T2/C (ej. MyGica T230C / Si2168).",
            ["ScanCapAllFmt"] = "Sintonizador conectado: {0} — soporta {1}.",
            ["ScanUnsupportedFmt"] = "Tu sintonizador conectado ({0}) solo soporta {1}. Este perfil requiere {2}.",
            ["DvrTitle"] = "Grabaciones", ["DvrDesc"] = "Grabaciones MPEG-TS sin pérdida en Vídeos\\WinDvb.",
            ["OpenFolder"] = "Abrir carpeta", ["PlayInApp"] = "Reproducir", ["Delete"] = "Borrar",
            ["NoRecordings"] = "Todavía no hay grabaciones. Pulsa Grabar en TV Directo para capturar una emisión.",
            ["SignalTitle"] = "Diagnóstico de señal", ["SignalDesc"] = "Telemetría del demodulador, histórico SNR de 60 s y calculadora de dipolo.",
            ["ReceptionStatus"] = "Estado de recepción", ["SigStrength"] = "Fuerza de señal (DAGC)", ["SigQuality"] = "Calidad (SNR)",
            ["DipoleCalc"] = "Antena cuarto de onda (λ/4)", ["EachElement"] = "Cada varilla (λ/4)", ["TotalSpan"] = "Dipolo completo",
            ["Oscilloscope"] = "Histórico SNR (60 s · verde = 15 dB)", ["DemodTel"] = "Telemetría del demodulador",
            ["LabTitle"] = "Laboratorio RF y Audio", ["LabDesc"] = "Barrido UHF, inspector PID MPEG-TS, ecualizador de 10 bandas y servidor LAN opcional.",
            ["SweepTitle"] = "Espectro UHF (Ch 21–60)", ["SweepBtn"] = "Iniciar barrido", ["SweepStop"] = "Detener",
            ["SweepHint"] = "Haz clic en una barra para sintonizar esa frecuencia en TV Directo.", ["PidTitle"] = "Inspector PID MPEG-TS",
            ["EqTitle"] = "Ecualizador de audio (10 bandas)", ["EqPreset"] = "Perfil:",
            ["LanCardTitle"] = "Servidor HTTP LAN (Opcional)", ["LanToggle"] = "Activar stream HTTP local (/stream.ts y .m3u para VLC/Kodi)",
            ["LanHint"] = "La reproducción local va directa en memoria. Actívalo solo para compartir en red.",
            ["PluginsTitle"] = "Listas de canales y Script post-grabación", ["ImportPack"] = "Importar .JSON", ["OpenPlugins"] = "Carpeta plugins",
            ["PostRecLabel"] = "Script al terminar la grabación (usa {file}):", ["Browse"] = "Examinar...",
            ["VideoTweaksTitle"] = "Ajustes de imagen", ["ResetBtn"] = "Restablecer", ["AudioSyncLabel"] = "Retardo audio:", ["BufferLabel"] = "Búfer en vivo (ms)",
            ["SettingsTitle"] = "Ajustes", ["SettingsDesc"] = "Idioma, decodificación, actualizaciones y diagnóstico.",
            ["GeneralCard"] = "General y reproducción", ["LangLabel"] = "Idioma", ["DefaultRegionLabel"] = "Región predeterminada",
            ["HwDecodeLabel"] = "Aceleración por hardware (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Desentrelazado", ["RunWizard"] = "Guía inicial",
            ["UpdatesCard"] = "Actualizaciones", ["AutoUpdateAlwaysOn"] = "La búsqueda automática de actualizaciones siempre está activa al iniciar.",
            ["CheckNow"] = "Buscar ahora", ["InstallUpdate"] = "Actualizar ahora", ["CheckingUpdates"] = "Buscando actualizaciones...",
            ["UpdateCheckFailed"] = "No se pudo conectar con GitHub.", ["UpToDateFmt"] = "Tienes la última versión (v{0}).", ["UpdateAvailableFmt"] = "Actualización disponible: v{0}",
            ["AdvDiagTitle"] = "Diagnóstico y telemetría",
            ["TelemetryToggle"] = "Enviar métricas RF, decodificación y errores anónimos",
            ["TelemetryDesc"] = "Solo datos técnicos (SO, VID:PID, frecuencia, SNR/BER, conteo de frames y trazas limpias). Sin IP, usuario ni vídeo/audio.",
            ["OpenTelemetryLog"] = "Ver cola local", ["PendingEventsLabel"] = "Eventos en cola:", ["CopyUrl"] = "Copiar URL",
            ["V4CardTitle"] = "Ajustes RTL-SDR Blog V4", ["VgaLabel"] = "Ganancia VGA (reg 0x0C)", ["NotchLabel"] = "Filtro Notch UHF (reg 0x17)",
            ["UpdateBadge"] = "ACTUALIZACIÓN DISPONIBLE", ["UpdateHeadlineDefault"] = "Mejoras de señal, estabilidad y rendimiento",
            ["UpdateSub"] = "Se descarga e instala automáticamente y reinicia WinDvb.",
            ["UpdateNotesHeader"] = "Novedades de esta versión", ["UpdateViewGitHub"] = "Ver release completa en GitHub",
            ["UpdateLater"] = "Más tarde", ["UpdateNowBtn"] = "Actualizar y Reiniciar",
            ["UpdateDownloading"] = "Descargando v{0}...", ["UpdateVerifying"] = "Verificando paquete...",
            ["UpdateLaunching"] = "Instalando y reiniciando WinDvb...",
            ["UpdateUacCancelled"] = "Permiso de administrador cancelado — pulsa Actualizar para reintentar.",
            ["UpdateFailedPrefix"] = "Error al actualizar: ",
            ["OnboardingSub"] = "Configuración inicial", ["OnboardingWelcome"] = "Bienvenido a WinDvb",
            ["OnboardingWelcomeSub"] = "TV DVB-T/T2/C y Analógica, Radio FM Estéreo RDS y DAB+, con drivers USB integrados.",
            ["OnboardingLangPrompt"] = "Idioma", ["OnboardingUsbTitle"] = "Sintonizador USB y drivers",
            ["OnboardingUsbSub"] = "WinDvb instala WinUSB o libusbK automáticamente con un solo clic.",
            ["OnboardingDriverBtn"] = "Instalar Driver USB", ["OnboardingDriverHint"] = "Instala WinUSB o libusbK integrado con un permiso UAC.",
            ["OnboardingRegionTitle"] = "Región de emisión", ["OnboardingRegionSub"] = "Elige tu región para usar el plan de frecuencias adecuado.",
            ["OnboardingReadyTitle"] = "Todo listo", ["OnboardingReadySub"] = "Aceleración por hardware y actualizaciones automáticas activadas.",
            ["OnboardingBack"] = "Atrás", ["OnboardingNext"] = "Siguiente", ["OnboardingLaunch"] = "Iniciar WinDvb",
            ["AdviceExcellent"] = "Señal excelente ({0:F1} dB · BER {1}). Lista para ver y grabar.",
            ["AdviceMarginal"] = "Señal justa ({0:F1} dB). Orienta la antena (~{1:F1} cm/varilla) o acércala a una ventana.",
            ["AdviceNoRf"] = "Sin señal RF útil en {0:0.#} MHz. Revisa antena y frecuencia.",
            ["AdviceSearching"] = "Buscando portadora OFDM en {0:0.#} MHz...",
            ["AdviceIdle"] = "Conecta tu sintonizador USB y pulsa Driver USB para configurarlo en un clic."
        },
        ["zh"] = new()
        {
            ["Connect"] = "连接", ["Disconnect"] = "断开", ["Refresh"] = "刷新", ["UsbDriver"] = "USB 驱动", ["UpdateAvailable"] = "有可用更新",
            ["NavLive"] = "直播电视", ["NavRadio"] = "广播", ["NavAnalog"] = "模拟电视", ["NavScan"] = "搜台", ["NavDvr"] = "录像", ["NavSignal"] = "信号", ["NavLab"] = "射频实验室", ["NavSettings"] = "设置",
            ["LiveStandbyLabel"] = "待机",
            ["StandbyTitle"] = "准备观看直播电视",
            ["StandbySub"] = "连接兼容的 USB 调谐器，扫描区域频道或选择已保存的频道开始播放。",
            ["BufferingTitle"] = "正在缓冲直播...", ["BufferingSub"] = "正在等待 PAT/PMT 表与视频关键帧...",
            ["WatchStream"] = "观看直播", ["ScanChannels"] = "扫描频道", ["OpenExternalVlc"] = "外部 VLC",
            ["Record"] = "录制", ["StopRecord"] = "停止", ["Fullscreen"] = "全屏",
            ["AudioTrack"] = "音轨", ["Subtitles"] = "字幕", ["Aspect"] = "比例", ["Snapshot"] = "截图",
            ["ChannelGuide"] = "频道列表", ["SearchHint"] = "搜索频道...",
            ["FilterAll"] = "全部", ["FilterFav"] = "收藏", ["FilterTv"] = "电视", ["FilterRadio"] = "广播",
            ["DirectTune"] = "直接调谐", ["TuneBtn"] = "调谐",
            ["NoChannels"] = "暂无频道。请执行扫描或直接输入频率。",
            ["NoDevices"] = "未检测到调谐器 — 点击 USB 驱动进行配置",
            ["ShortcutsTip"] = "空格 播放/停止 · M 静音 · F 全屏 · R 录制 · S 截图 · PgUp/PgDn 换台",
            ["RadioTitle"] = "广播", ["RadioSub"] = "FM 立体声 RDS、DAB/DAB+ 与 ISDB-T 1-Seg 接收器",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "扫描 FM (87.5–108)", ["SaveStation"] = "保存电台",
            ["SavedFmStations"] = "已保存的 FM 电台", ["SavedDabServices"] = "已保存的 DAB 服务", ["SavedIsdbtChannels"] = "已保存的 ISDB-T 频道", ["ClearList"] = "清空",
            ["AutoGainLabel"] = "自动射频增益", ["ForceMonoLabel"] = "强制单声道", ["DeEmphasisLabel"] = "去加重:",
            ["AnalogTitle"] = "模拟电视与采集", ["AnalogStandby"] = "请选择调谐器或 DirectShow 采集设备并点击开始。",
            ["StartCapture"] = "开始采集", ["StopBtn"] = "停止",
            ["ScanTitle"] = "频道扫描", ["ScanDesc"] = "选择地区或广播标准以自动搜索并保存频道。",
            ["StartScan"] = "开始扫描", ["StopScan"] = "停止", ["ClearChannels"] = "清空已保存", ["ScanIdle"] = "准备扫描",
            ["DvrTitle"] = "录像记录", ["DvrDesc"] = "保存在 Videos\\WinDvb 的无损 MPEG-TS 录像。",
            ["OpenFolder"] = "打开文件夹", ["PlayInApp"] = "播放", ["Delete"] = "删除",
            ["NoRecordings"] = "暂无录像。在直播电视中点击录制即可保存。",
            ["SignalTitle"] = "信号诊断", ["SignalDesc"] = "解调器遥测、60 秒 SNR 示波器与偶极子天线计算器。",
            ["ReceptionStatus"] = "接收状态", ["SigStrength"] = "信号强度 (DAGC)", ["SigQuality"] = "信号质量 (SNR)",
            ["DipoleCalc"] = "四分之一波长天线 (λ/4)", ["EachElement"] = "单臂长度 (λ/4)", ["TotalSpan"] = "总长度",
            ["Oscilloscope"] = "SNR 历史 (60秒 · 绿线=15 dB)", ["DemodTel"] = "解调器遥测",
            ["LabTitle"] = "射频与音频实验室", ["LabDesc"] = "UHF 频谱扫描、MPEG-TS PID 查看器、10 段均衡器与可选局域网服务。",
            ["SweepTitle"] = "UHF 频谱扫描 (21–60)", ["SweepBtn"] = "开始扫描", ["SweepStop"] = "停止",
            ["SweepHint"] = "点击任意柱条即可在直播电视中调谐该频率。", ["PidTitle"] = "MPEG-TS PID 查看器",
            ["EqTitle"] = "10 段音频均衡器", ["EqPreset"] = "预设:",
            ["LanCardTitle"] = "局域网 HTTP 服务（可选）", ["LanToggle"] = "启用本地 HTTP 流 (/stream.ts 与 .m3u)",
            ["LanHint"] = "本地播放直接在内存中进行，仅在需要局域网共享时启用。",
            ["PluginsTitle"] = "频道包与录后脚本", ["ImportPack"] = "导入 .JSON", ["OpenPlugins"] = "插件目录",
            ["PostRecLabel"] = "录制完成后运行的脚本（使用 {file}）:", ["Browse"] = "浏览...",
            ["VideoTweaksTitle"] = "画面调节", ["ResetBtn"] = "重置", ["AudioSyncLabel"] = "音频延迟:", ["BufferLabel"] = "直播缓冲 (ms)",
            ["SettingsTitle"] = "设置", ["SettingsDesc"] = "语言、解码、更新与硬件诊断。",
            ["GeneralCard"] = "常规与播放", ["LangLabel"] = "界面语言", ["DefaultRegionLabel"] = "默认广播地区",
            ["HwDecodeLabel"] = "硬件视频解码 (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "去隔行模式", ["RunWizard"] = "设置向导",
            ["UpdatesCard"] = "更新", ["AutoUpdateAlwaysOn"] = "启动时始终自动检查更新。",
            ["CheckNow"] = "立即检查", ["InstallUpdate"] = "立即更新", ["CheckingUpdates"] = "正在检查更新...",
            ["UpdateCheckFailed"] = "无法连接 GitHub。", ["UpToDateFmt"] = "已是最新版本 (v{0})。", ["UpdateAvailableFmt"] = "发现新版本：v{0}",
            ["AdvDiagTitle"] = "诊断与遥测", ["TelemetryToggle"] = "发送匿名射频指标、解码统计与错误报告",
            ["TelemetryDesc"] = "仅发送技术信息（系统、VID:PID、频率、SNR/BER），不包含 IP、用户名或音视频。",
            ["OpenTelemetryLog"] = "打开本地队列", ["PendingEventsLabel"] = "待发送事件:", ["CopyUrl"] = "复制链接",
            ["V4CardTitle"] = "RTL-SDR Blog V4 调优", ["VgaLabel"] = "VGA 增益 (reg 0x0C)", ["NotchLabel"] = "UHF 陷波滤波 (reg 0x17)",
            ["UpdateBadge"] = "有可用更新", ["UpdateHeadlineDefault"] = "稳定性、信号与性能优化",
            ["UpdateSub"] = "自动下载并原地安装，然后重启 WinDvb。",
            ["UpdateNotesHeader"] = "更新内容", ["UpdateViewGitHub"] = "在 GitHub 查看完整版本",
            ["UpdateLater"] = "稍后", ["UpdateNowBtn"] = "立即更新并重启",
            ["UpdateDownloading"] = "正在下载 v{0}...", ["UpdateVerifying"] = "正在校验安装包...",
            ["UpdateLaunching"] = "正在安装并重启 WinDvb...", ["UpdateUacCancelled"] = "已取消管理员授权 — 点击更新重试。", ["UpdateFailedPrefix"] = "更新失败: ",
            ["OnboardingSub"] = "初始设置", ["OnboardingWelcome"] = "欢迎使用 WinDvb",
            ["OnboardingWelcomeSub"] = "支持 DVB-T/T2/C 与模拟电视、FM RDS 与 DAB+ 广播，内置 USB 驱动。",
            ["OnboardingLangPrompt"] = "选择语言", ["OnboardingUsbTitle"] = "USB 调谐器与驱动",
            ["OnboardingUsbSub"] = "一键自动安装 WinUSB 或 libusbK 驱动。",
            ["OnboardingDriverBtn"] = "安装 USB 驱动", ["OnboardingDriverHint"] = "仅需一次 UAC 确认即可完成驱动安装。",
            ["OnboardingRegionTitle"] = "广播地区", ["OnboardingRegionSub"] = "选择所在地区以匹配正确的频道频表。",
            ["OnboardingReadyTitle"] = "准备就绪", ["OnboardingReadySub"] = "硬件解码与自动更新已启用。",
            ["OnboardingBack"] = "上一步", ["OnboardingNext"] = "下一步", ["OnboardingLaunch"] = "启动 WinDvb"
        },
        ["hi"] = new()
        {
            ["Connect"] = "कनेक्ट", ["Disconnect"] = "डिस्कनेक्ट", ["Refresh"] = "रीफ़्रेश", ["UsbDriver"] = "USB ड्राइवर", ["UpdateAvailable"] = "अपडेट उपलब्ध",
            ["NavLive"] = "लाइव टीवी", ["NavRadio"] = "रेडियो", ["NavAnalog"] = "एनालॉग", ["NavScan"] = "स्कैन", ["NavDvr"] = "DVR", ["NavSignal"] = "सिग्नल", ["NavLab"] = "RF लैब", ["NavSettings"] = "सेटिंग्स",
            ["LiveStandbyLabel"] = "स्टैंडबाय",
            ["StandbyTitle"] = "लाइव टीवी देखने के लिए तैयार",
            ["StandbySub"] = "USB ट्यूनर कनेक्ट करें, अपना क्षेत्र स्कैन करें या सहेजा गया चैनल चुनें।",
            ["BufferingTitle"] = "लाइव प्रसारण बफ़र हो रहा है...", ["BufferingSub"] = "PAT/PMT और वीडियो कीफ़्रेम की प्रतीक्षा...",
            ["WatchStream"] = "लाइव देखें", ["ScanChannels"] = "चैनल स्कैन", ["OpenExternalVlc"] = "बाहरी VLC",
            ["Record"] = "रिकॉर्ड", ["StopRecord"] = "रोकें", ["Fullscreen"] = "फ़ुलस्क्रीन",
            ["AudioTrack"] = "ऑडियो", ["Subtitles"] = "सबटाइटल", ["Aspect"] = "अनुपात", ["Snapshot"] = "स्नैपशॉट",
            ["ChannelGuide"] = "चैनल सूची", ["SearchHint"] = "चैनल खोजें...",
            ["FilterAll"] = "सभी", ["FilterFav"] = "पसंदीदा", ["FilterTv"] = "टीवी", ["FilterRadio"] = "रेडियो",
            ["DirectTune"] = "डायरेक्ट ट्यून", ["TuneBtn"] = "ट्यून",
            ["NoChannels"] = "इस दृश्य में कोई चैनल नहीं। स्कैन चलाएँ या फ़्रीक्वेंसी डालें।",
            ["NoDevices"] = "कोई ट्यूनर नहीं मिला — USB ड्राइवर पर क्लिक करें",
            ["RadioTitle"] = "रेडियो", ["RadioSub"] = "FM स्टीरियो RDS, DAB/DAB+ और ISDB-T 1-Seg रिसीवर",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "FM स्कैन (87.5–108)", ["SaveStation"] = "स्टेशन सहेजें",
            ["SavedFmStations"] = "सहेजे गए FM स्टेशन", ["SavedDabServices"] = "सहेजी गई DAB सेवाएँ", ["SavedIsdbtChannels"] = "सहेजे गए ISDB-T चैनल", ["ClearList"] = "साफ़ करें",
            ["AutoGainLabel"] = "ऑटो RF गेन", ["ForceMonoLabel"] = "मोनो", ["DeEmphasisLabel"] = "डी-एम्फ़ेसिस:",
            ["AnalogTitle"] = "एनालॉग टीवी और कैप्चर", ["AnalogStandby"] = "ट्यूनर या DirectShow डिवाइस चुनें और शुरू करें दबाएँ।",
            ["StartCapture"] = "शुरू करें", ["StopBtn"] = "रोकें",
            ["ScanTitle"] = "चैनल स्कैन", ["ScanDesc"] = "अपना क्षेत्र या प्रसारण मानक चुनकर चैनल खोजें।",
            ["StartScan"] = "स्कैन शुरू", ["StopScan"] = "रोकें", ["ClearChannels"] = "साफ़ करें", ["ScanIdle"] = "स्कैन के लिए तैयार",
            ["DvrTitle"] = "रिकॉर्डिंग", ["DvrDesc"] = "Videos\\WinDvb में सहेजी गई MPEG-TS रिकॉर्डिंग।",
            ["OpenFolder"] = "फ़ोल्डर खोलें", ["PlayInApp"] = "चलाएँ", ["Delete"] = "हटाएँ",
            ["NoRecordings"] = "अभी कोई रिकॉर्डिंग नहीं है।",
            ["SignalTitle"] = "सिग्नल निदान", ["SignalDesc"] = "डिमोड्यूलेटर टेलीमेट्री, SNR ग्राफ़ और एंटीना कैलकुलेटर।",
            ["LabTitle"] = "RF और ऑडियो लैब", ["LabDesc"] = "UHF स्पेक्ट्रम स्वीप, PID इंस्पेक्टर और 10-बैंड इक्वलाइज़र।",
            ["SettingsTitle"] = "सेटिंग्स", ["SettingsDesc"] = "भाषा, डिकोडिंग, अपडेट और डायग्नोस्टिक्स।",
            ["GeneralCard"] = "सामान्य और प्लेबैक", ["LangLabel"] = "भाषा", ["DefaultRegionLabel"] = "डिफ़ॉल्ट क्षेत्र",
            ["HwDecodeLabel"] = "हार्डवेयर वीडियो डिकोडिंग (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "डीइंटरलेस", ["RunWizard"] = "सेटअप गाइड",
            ["UpdatesCard"] = "अपडेट", ["AutoUpdateAlwaysOn"] = "स्टार्टअप पर ऑटो अपडेट जाँच हमेशा चालू रहती है।",
            ["CheckNow"] = "अभी जाँचें", ["InstallUpdate"] = "अभी अपडेट करें",
            ["UpdateBadge"] = "नया अपडेट उपलब्ध", ["UpdateLater"] = "बाद में", ["UpdateNowBtn"] = "अपडेट और रीस्टार्ट करें",
            ["OnboardingWelcome"] = "WinDvb में आपका स्वागत है", ["OnboardingLangPrompt"] = "भाषा चुनें",
            ["OnboardingDriverBtn"] = "USB ड्राइवर इंस्टॉल करें", ["OnboardingBack"] = "पीछे", ["OnboardingNext"] = "आगे", ["OnboardingLaunch"] = "WinDvb शुरू करें"
        },
        ["ar"] = new()
        {
            ["Connect"] = "اتصال", ["Disconnect"] = "قطع الاتصال", ["Refresh"] = "تحديث", ["UsbDriver"] = "تعريف USB", ["UpdateAvailable"] = "تحديث متوفر",
            ["NavLive"] = "البث المباشر", ["NavRadio"] = "الراديو", ["NavAnalog"] = "تناظري", ["NavScan"] = "بحث", ["NavDvr"] = "التسجيلات", ["NavSignal"] = "الإشارة", ["NavLab"] = "مختبر RF", ["NavSettings"] = "الإعدادات",
            ["LiveStandbyLabel"] = "استعداد",
            ["StandbyTitle"] = "جاهز لمشاهدة البث المباشر",
            ["StandbySub"] = "وصّل موالف USB متوافقاً، وابحث عن قنوات منطقتك أو اختر قناة محفوظة.",
            ["BufferingTitle"] = "جاري تحميل البث...", ["BufferingSub"] = "بانتظار جداول PAT/PMT والإطار الرئيسي...",
            ["WatchStream"] = "مشاهدة", ["ScanChannels"] = "بحث القنوات", ["OpenExternalVlc"] = "VLC خارجي",
            ["Record"] = "تسجيل", ["StopRecord"] = "إيقاف", ["Fullscreen"] = "ملء الشاشة",
            ["AudioTrack"] = "الصوت", ["Subtitles"] = "الترجمة", ["Aspect"] = "الأبعاد", ["Snapshot"] = "لقطة",
            ["ChannelGuide"] = "دليل القنوات", ["SearchHint"] = "بحث عن قناة...",
            ["FilterAll"] = "الكل", ["FilterFav"] = "المفضلة", ["FilterTv"] = "تلفاز", ["FilterRadio"] = "راديو",
            ["DirectTune"] = "ضبط مباشر", ["TuneBtn"] = "ضبط",
            ["NoChannels"] = "لا توجد قنوات حالياً. ابدأ البحث أو اضبط تردداً نشطاً.",
            ["NoDevices"] = "لم يتم العثور على موالف — اضغط تعريف USB",
            ["RadioTitle"] = "الراديو", ["RadioSub"] = "مستقبل FM RDS و DAB/DAB+ و ISDB-T 1-Seg",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "مسح FM (87.5–108)", ["SaveStation"] = "حفظ المحطة",
            ["SavedFmStations"] = "محطات FM المحفوظة", ["SavedDabServices"] = "خدمات DAB المحفوظة", ["SavedIsdbtChannels"] = "قنوات ISDB-T المحفوظة", ["ClearList"] = "مسح",
            ["AutoGainLabel"] = "كسب RF تلقائي", ["ForceMonoLabel"] = "أحادي (Mono)", ["DeEmphasisLabel"] = "إزالة التوكيد:",
            ["AnalogTitle"] = "التلفاز التناظري والالتقاط", ["AnalogStandby"] = "اختر موالفاً أو جهاز DirectShow واضغط بدء.",
            ["StartCapture"] = "بدء الالتقاط", ["StopBtn"] = "إيقاف",
            ["ScanTitle"] = "مسح القنوات", ["ScanDesc"] = "اختر منطقتك أو معيار البث للبحث عن القنوات وحفظها.",
            ["StartScan"] = "بدء البحث", ["StopScan"] = "إيقاف", ["ClearChannels"] = "مسح القائمة", ["ScanIdle"] = "جاهز للبحث",
            ["DvrTitle"] = "التسجيلات", ["DvrDesc"] = "تسجيلات MPEG-TS المحفوظة في Videos\\WinDvb.",
            ["OpenFolder"] = "فتح المجلد", ["PlayInApp"] = "تشغيل", ["Delete"] = "حذف",
            ["NoRecordings"] = "لا توجد تسجيلات بعد.",
            ["SignalTitle"] = "تشخيص الإشارة", ["SignalDesc"] = "بيانات الإشارة ومخطط SNR وحاسبة الهوائي.",
            ["LabTitle"] = "مختبر RF والصوت", ["LabDesc"] = "مسح طيف UHF وفاحص PID وموازن صوت 10 نطاقات.",
            ["SettingsTitle"] = "الإعدادات", ["SettingsDesc"] = "اللغة وفك الترميز والتحديثات والتشخيص.",
            ["GeneralCard"] = "عام والتشغيل", ["LangLabel"] = "اللغة", ["DefaultRegionLabel"] = "المنطقة الافتراضية",
            ["HwDecodeLabel"] = "تسريع الفيديو بالعتاد (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "إزالة التشابك", ["RunWizard"] = "دليل الإعداد",
            ["UpdatesCard"] = "التحديثات", ["AutoUpdateAlwaysOn"] = "فحص التحديثات التلقائي مفعّل دائماً عند التشغيل.",
            ["CheckNow"] = "فحص الآن", ["InstallUpdate"] = "تحديث الآن",
            ["UpdateBadge"] = "تحديث جديد متوفر", ["UpdateLater"] = "لاحقاً", ["UpdateNowBtn"] = "تحديث وإعادة تشغيل",
            ["OnboardingWelcome"] = "مرحباً بك في WinDvb", ["OnboardingLangPrompt"] = "اللغة",
            ["OnboardingDriverBtn"] = "تثبيت تعريف USB", ["OnboardingBack"] = "السابق", ["OnboardingNext"] = "التالي", ["OnboardingLaunch"] = "تشغيل WinDvb"
        },
        ["pt"] = new()
        {
            ["Connect"] = "Conectar", ["Disconnect"] = "Desconectar", ["Refresh"] = "Atualizar", ["UsbDriver"] = "Driver USB", ["UpdateAvailable"] = "Atualização disponível",
            ["NavLive"] = "TV ao Vivo", ["NavRadio"] = "Rádio", ["NavAnalog"] = "Analógica", ["NavScan"] = "Buscar", ["NavDvr"] = "DVR", ["NavSignal"] = "Sinal", ["NavLab"] = "Lab RF", ["NavSettings"] = "Ajustes",
            ["LiveStandbyLabel"] = "ESPERA",
            ["StandbyTitle"] = "Pronto para ver TV ao Vivo",
            ["StandbySub"] = "Conecte um sintonizador USB compatível, faça uma busca ou escolha um canal salvo.",
            ["BufferingTitle"] = "Carregando transmissão...", ["BufferingSub"] = "Aguardando tabelas PAT/PMT e quadro-chave...",
            ["WatchStream"] = "Assistir", ["ScanChannels"] = "Buscar canais", ["OpenExternalVlc"] = "VLC externo",
            ["Record"] = "Gravar", ["StopRecord"] = "Parar", ["Fullscreen"] = "Tela cheia",
            ["AudioTrack"] = "Áudio", ["Subtitles"] = "Legendas", ["Aspect"] = "Proporção", ["Snapshot"] = "Captura",
            ["ChannelGuide"] = "Guia de canais", ["SearchHint"] = "Pesquisar canal...",
            ["FilterAll"] = "Todos", ["FilterFav"] = "Favs", ["FilterTv"] = "TV", ["FilterRadio"] = "Rádio",
            ["DirectTune"] = "SINTONIA DIRETA", ["TuneBtn"] = "Ir",
            ["NoChannels"] = "Nenhum canal aqui. Faça uma busca ou sintonize uma frequência.",
            ["NoDevices"] = "Nenhum sintonizador — clique em Driver USB",
            ["RadioTitle"] = "Rádio", ["RadioSub"] = "Receptor FM Estéreo RDS, DAB/DAB+ e ISDB-T 1-Seg",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "Buscar FM (87.5–108)", ["SaveStation"] = "Salvar estação",
            ["SavedFmStations"] = "Estações FM salvas", ["SavedDabServices"] = "Serviços DAB salvos", ["SavedIsdbtChannels"] = "Canais ISDB-T salvos", ["ClearList"] = "Limpar",
            ["AutoGainLabel"] = "Ganho RF automático", ["ForceMonoLabel"] = "Forçar Mono", ["DeEmphasisLabel"] = "De-ênfase:",
            ["AnalogTitle"] = "TV Analógica e Captura", ["AnalogStandby"] = "Selecione um sintonizador ou captura DirectShow e clique em Iniciar.",
            ["StartCapture"] = "Iniciar", ["StopBtn"] = "Parar",
            ["ScanTitle"] = "Busca de canais", ["ScanDesc"] = "Escolha sua região ou padrão de transmissão.",
            ["StartScan"] = "Iniciar busca", ["StopScan"] = "Parar", ["ClearChannels"] = "Limpar lista", ["ScanIdle"] = "Pronto para buscar",
            ["DvrTitle"] = "Gravações", ["DvrDesc"] = "Gravações MPEG-TS sem perdas em Vídeos\\WinDvb.",
            ["OpenFolder"] = "Abrir pasta", ["PlayInApp"] = "Reproduzir", ["Delete"] = "Excluir",
            ["NoRecordings"] = "Nenhuma gravação ainda.",
            ["SignalTitle"] = "Diagnóstico de sinal", ["SignalDesc"] = "Telemetria, gráfico SNR de 60 s e calculadora de antena.",
            ["LabTitle"] = "Laboratório RF e Áudio", ["LabDesc"] = "Varredura UHF, inspetor PID e equalizador de 10 bandas.",
            ["SettingsTitle"] = "Configurações", ["SettingsDesc"] = "Idioma, decodificação, atualizações e diagnóstico.",
            ["GeneralCard"] = "Geral e reprodução", ["LangLabel"] = "Idioma", ["DefaultRegionLabel"] = "Região padrão",
            ["HwDecodeLabel"] = "Decodificação por hardware (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Desentrelaçamento", ["RunWizard"] = "Guia inicial",
            ["UpdatesCard"] = "Atualizações", ["AutoUpdateAlwaysOn"] = "A verificação automática está sempre ativa ao iniciar.",
            ["CheckNow"] = "Verificar agora", ["InstallUpdate"] = "Atualizar agora",
            ["UpdateBadge"] = "ATUALIZAÇÃO DISPONÍVEL", ["UpdateLater"] = "Depois", ["UpdateNowBtn"] = "Atualizar e Reiniciar",
            ["OnboardingWelcome"] = "Bem-vindo ao WinDvb", ["OnboardingLangPrompt"] = "Idioma",
            ["OnboardingDriverBtn"] = "Instalar Driver USB", ["OnboardingBack"] = "Voltar", ["OnboardingNext"] = "Avançar", ["OnboardingLaunch"] = "Iniciar WinDvb"
        },
        ["fr"] = new()
        {
            ["Connect"] = "Connecter", ["Disconnect"] = "Déconnecter", ["Refresh"] = "Actualiser", ["UsbDriver"] = "Pilote USB", ["UpdateAvailable"] = "Mise à jour disponible",
            ["NavLive"] = "TV Direct", ["NavRadio"] = "Radio", ["NavAnalog"] = "Analogique", ["NavScan"] = "Scan", ["NavDvr"] = "DVR", ["NavSignal"] = "Signal", ["NavLab"] = "Lab RF", ["NavSettings"] = "Réglages",
            ["LiveStandbyLabel"] = "VEILLE",
            ["StandbyTitle"] = "Prêt à regarder la TV",
            ["StandbySub"] = "Branchez un tuner USB compatible, lancez un scan ou sélectionnez une chaîne enregistrée.",
            ["BufferingTitle"] = "Mise en mémoire tampon...", ["BufferingSub"] = "En attente des tables PAT/PMT et d'une image clé...",
            ["WatchStream"] = "Regarder", ["ScanChannels"] = "Scanner", ["OpenExternalVlc"] = "VLC externe",
            ["Record"] = "Enregistrer", ["StopRecord"] = "Arrêter", ["Fullscreen"] = "Plein écran",
            ["AudioTrack"] = "Audio", ["Subtitles"] = "Sous-titres", ["Aspect"] = "Format", ["Snapshot"] = "Capture",
            ["ChannelGuide"] = "Guide des chaînes", ["SearchHint"] = "Rechercher...",
            ["FilterAll"] = "Toutes", ["FilterFav"] = "Favs", ["FilterTv"] = "TV", ["FilterRadio"] = "Radio",
            ["DirectTune"] = "ACCORD DIRECT", ["TuneBtn"] = "OK",
            ["NoChannels"] = "Aucune chaîne ici. Lancez un scan ou saisissez une fréquence.",
            ["NoDevices"] = "Aucun tuner détecté — cliquez sur Pilote USB",
            ["RadioTitle"] = "Radio", ["RadioSub"] = "Récepteur FM Stéréo RDS, DAB/DAB+ et ISDB-T 1-Seg",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "Scanner FM (87.5–108)", ["SaveStation"] = "Enregistrer",
            ["SavedFmStations"] = "Stations FM enregistrées", ["SavedDabServices"] = "Services DAB enregistrés", ["SavedIsdbtChannels"] = "Chaînes ISDB-T enregistrées", ["ClearList"] = "Effacer",
            ["AutoGainLabel"] = "Gain RF auto", ["ForceMonoLabel"] = "Forcer Mono", ["DeEmphasisLabel"] = "Désaccentuation :",
            ["AnalogTitle"] = "TV Analogique & Capture", ["AnalogStandby"] = "Choisissez un tuner ou périphérique DirectShow puis Démarrer.",
            ["StartCapture"] = "Démarrer", ["StopBtn"] = "Arrêter",
            ["ScanTitle"] = "Scan des chaînes", ["ScanDesc"] = "Sélectionnez votre région ou norme de diffusion.",
            ["StartScan"] = "Lancer le scan", ["StopScan"] = "Arrêter", ["ClearChannels"] = "Tout effacer", ["ScanIdle"] = "Prêt à scanner",
            ["DvrTitle"] = "Enregistrements", ["DvrDesc"] = "Fichiers MPEG-TS sans perte dans Vidéos\\WinDvb.",
            ["OpenFolder"] = "Ouvrir le dossier", ["PlayInApp"] = "Lire", ["Delete"] = "Supprimer",
            ["NoRecordings"] = "Aucun enregistrement pour le moment.",
            ["SignalTitle"] = "Diagnostic signal", ["SignalDesc"] = "Télémétrie du démodulateur, graphe SNR et calcul d'antenne.",
            ["LabTitle"] = "Labo RF & Audio", ["LabDesc"] = "Balayage UHF, inspecteur PID et égaliseur 10 bandes.",
            ["SettingsTitle"] = "Réglages", ["SettingsDesc"] = "Langue, décodage, mises à jour et diagnostic.",
            ["GeneralCard"] = "Général & lecture", ["LangLabel"] = "Langue", ["DefaultRegionLabel"] = "Région par défaut",
            ["HwDecodeLabel"] = "Décodage matériel (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Désentrelacement", ["RunWizard"] = "Assistant",
            ["UpdatesCard"] = "Mises à jour", ["AutoUpdateAlwaysOn"] = "La vérification des mises à jour est toujours active au démarrage.",
            ["CheckNow"] = "Vérifier", ["InstallUpdate"] = "Mettre à jour",
            ["UpdateBadge"] = "MISE À JOUR DISPONIBLE", ["UpdateLater"] = "Plus tard", ["UpdateNowBtn"] = "Mettre à jour et relancer",
            ["OnboardingWelcome"] = "Bienvenue dans WinDvb", ["OnboardingLangPrompt"] = "Langue",
            ["OnboardingDriverBtn"] = "Installer le pilote USB", ["OnboardingBack"] = "Retour", ["OnboardingNext"] = "Suivant", ["OnboardingLaunch"] = "Lancer WinDvb"
        },
        ["de"] = new()
        {
            ["Connect"] = "Verbinden", ["Disconnect"] = "Trennen", ["Refresh"] = "Aktualisieren", ["UsbDriver"] = "USB-Treiber", ["UpdateAvailable"] = "Update verfügbar",
            ["NavLive"] = "Live-TV", ["NavRadio"] = "Radio", ["NavAnalog"] = "Analog", ["NavScan"] = "Suchlauf", ["NavDvr"] = "DVR", ["NavSignal"] = "Signal", ["NavLab"] = "RF-Labor", ["NavSettings"] = "Einstellungen",
            ["LiveStandbyLabel"] = "BEREIT",
            ["StandbyTitle"] = "Bereit für Live-TV",
            ["StandbySub"] = "Kompatiblen USB-Tuner verbinden, Suchlauf starten oder gespeicherten Sender wählen.",
            ["BufferingTitle"] = "Stream wird gepuffert...", ["BufferingSub"] = "Warte auf PAT/PMT-Tabellen und Keyframe...",
            ["WatchStream"] = "Live ansehen", ["ScanChannels"] = "Suchlauf", ["OpenExternalVlc"] = "Externer VLC",
            ["Record"] = "Aufnehmen", ["StopRecord"] = "Stopp", ["Fullscreen"] = "Vollbild",
            ["AudioTrack"] = "Audio", ["Subtitles"] = "Untertitel", ["Aspect"] = "Format", ["Snapshot"] = "Foto",
            ["ChannelGuide"] = "Senderliste", ["SearchHint"] = "Sender suchen...",
            ["FilterAll"] = "Alle", ["FilterFav"] = "Favs", ["FilterTv"] = "TV", ["FilterRadio"] = "Radio",
            ["DirectTune"] = "DIREKTWAHL", ["TuneBtn"] = "Tuning",
            ["NoChannels"] = "Keine Sender gefunden. Suchlauf starten oder Frequenz eingeben.",
            ["NoDevices"] = "Kein Tuner erkannt — USB-Treiber anklicken",
            ["RadioTitle"] = "Radio", ["RadioSub"] = "UKW Stereo RDS, DAB/DAB+ und ISDB-T 1-Seg Empfänger",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "UKW-Suchlauf (87.5–108)", ["SaveStation"] = "Speichern",
            ["SavedFmStations"] = "Gespeicherte UKW-Sender", ["SavedDabServices"] = "Gespeicherte DAB-Dienste", ["SavedIsdbtChannels"] = "Gespeicherte ISDB-T-Kanäle", ["ClearList"] = "Leeren",
            ["AutoGainLabel"] = "Auto-RF-Verstärkung", ["ForceMonoLabel"] = "Mono erzwingen", ["DeEmphasisLabel"] = "Deemphasis:",
            ["AnalogTitle"] = "Analog-TV & Capture", ["AnalogStandby"] = "Tuner oder DirectShow-Gerät wählen und Start drücken.",
            ["StartCapture"] = "Starten", ["StopBtn"] = "Stopp",
            ["ScanTitle"] = "Sendersuchlauf", ["ScanDesc"] = "Region oder Übertragungsstandard wählen.",
            ["StartScan"] = "Suchlauf starten", ["StopScan"] = "Stopp", ["ClearChannels"] = "Liste leeren", ["ScanIdle"] = "Bereit zum Suchlauf",
            ["DvrTitle"] = "Aufnahmen", ["DvrDesc"] = "Verlustfreie MPEG-TS-Aufnahmen in Videos\\WinDvb.",
            ["OpenFolder"] = "Ordner öffnen", ["PlayInApp"] = "Abspielen", ["Delete"] = "Löschen",
            ["NoRecordings"] = "Noch keine Aufnahmen vorhanden.",
            ["SignalTitle"] = "Signaldiagnose", ["SignalDesc"] = "Demodulator-Telemetrie, 60-s-SNR-Verlauf und Dipol-Rechner.",
            ["LabTitle"] = "RF- & Audiolabor", ["LabDesc"] = "UHF-Spektrum, PID-Inspektor und 10-Band-Equalizer.",
            ["SettingsTitle"] = "Einstellungen", ["SettingsDesc"] = "Sprache, Dekodierung, Updates und Diagnose.",
            ["GeneralCard"] = "Allgemein & Wiedergabe", ["LangLabel"] = "Sprache", ["DefaultRegionLabel"] = "Standardregion",
            ["HwDecodeLabel"] = "Hardware-Videodekodierung (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Deinterlacing", ["RunWizard"] = "Einrichtungsassistent",
            ["UpdatesCard"] = "Updates", ["AutoUpdateAlwaysOn"] = "Automatische Update-Prüfung ist beim Start immer aktiv.",
            ["CheckNow"] = "Jetzt prüfen", ["InstallUpdate"] = "Jetzt aktualisieren",
            ["UpdateBadge"] = "UPDATE VERFÜGBAR", ["UpdateLater"] = "Später", ["UpdateNowBtn"] = "Aktualisieren & neu starten",
            ["OnboardingWelcome"] = "Willkommen bei WinDvb", ["OnboardingLangPrompt"] = "Sprache",
            ["OnboardingDriverBtn"] = "USB-Treiber installieren", ["OnboardingBack"] = "Zurück", ["OnboardingNext"] = "Weiter", ["OnboardingLaunch"] = "WinDvb starten"
        },
        ["ru"] = new()
        {
            ["Connect"] = "Подключить", ["Disconnect"] = "Отключить", ["Refresh"] = "Обновить", ["UsbDriver"] = "Драйвер USB", ["UpdateAvailable"] = "Доступно обновление",
            ["NavLive"] = "ТВ эфир", ["NavRadio"] = "Радио", ["NavAnalog"] = "Аналог", ["NavScan"] = "Поиск", ["NavDvr"] = "Записи", ["NavSignal"] = "Сигнал", ["NavLab"] = "RF Лаб", ["NavSettings"] = "Настройки",
            ["LiveStandbyLabel"] = "ОЖИДАНИЕ",
            ["StandbyTitle"] = "Готово к просмотру ТВ",
            ["StandbySub"] = "Подключите совместимый USB-тюнер, выполните поиск каналов или выберите сохранённый.",
            ["BufferingTitle"] = "Буферизация эфира...", ["BufferingSub"] = "Ожидание таблиц PAT/PMT и ключевого кадра...",
            ["WatchStream"] = "Смотреть", ["ScanChannels"] = "Поиск каналов", ["OpenExternalVlc"] = "Внешний VLC",
            ["Record"] = "Запись", ["StopRecord"] = "Стоп", ["Fullscreen"] = "Полный экран",
            ["AudioTrack"] = "Аудио", ["Subtitles"] = "Субтитры", ["Aspect"] = "Формат", ["Snapshot"] = "Снимок",
            ["ChannelGuide"] = "Список каналов", ["SearchHint"] = "Поиск канала...",
            ["FilterAll"] = "Все", ["FilterFav"] = "Избр.", ["FilterTv"] = "ТВ", ["FilterRadio"] = "Радио",
            ["DirectTune"] = "ПРЯМАЯ НАСТРОЙКА", ["TuneBtn"] = "Пуск",
            ["NoChannels"] = "Каналы не найдены. Запустите поиск или введите частоту.",
            ["NoDevices"] = "Тюнер не найден — нажмите Драйвер USB",
            ["RadioTitle"] = "Радио", ["RadioSub"] = "FM стерео RDS, DAB/DAB+ и ISDB-T 1-Seg",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "Скан FM (87.5–108)", ["SaveStation"] = "Сохранить",
            ["SavedFmStations"] = "Сохранённые FM-станции", ["SavedDabServices"] = "Сохранённые DAB-сервисы", ["SavedIsdbtChannels"] = "Каналы ISDB-T", ["ClearList"] = "Очистить",
            ["AutoGainLabel"] = "Автоусиление RF", ["ForceMonoLabel"] = "Моно", ["DeEmphasisLabel"] = "Деэмфазис:",
            ["AnalogTitle"] = "Аналоговое ТВ и захват", ["AnalogStandby"] = "Выберите тюнер или устройство DirectShow и нажмите Старт.",
            ["StartCapture"] = "Старт", ["StopBtn"] = "Стоп",
            ["ScanTitle"] = "Поиск каналов", ["ScanDesc"] = "Выберите регион или стандарт вещания.",
            ["StartScan"] = "Начать поиск", ["StopScan"] = "Стоп", ["ClearChannels"] = "Очистить", ["ScanIdle"] = "Готово к поиску",
            ["DvrTitle"] = "Записи", ["DvrDesc"] = "Записи MPEG-TS без потерь в Videos\\WinDvb.",
            ["OpenFolder"] = "Открыть папку", ["PlayInApp"] = "Воспроизвести", ["Delete"] = "Удалить",
            ["NoRecordings"] = "Записей пока нет.",
            ["SignalTitle"] = "Диагностика сигнала", ["SignalDesc"] = "Телеметрия, график SNR и расчёт антенны.",
            ["LabTitle"] = "Лаборатория RF и аудио", ["LabDesc"] = "Спектр UHF, инспектор PID и 10-полосный эквалайзер.",
            ["SettingsTitle"] = "Настройки", ["SettingsDesc"] = "Язык, декодирование, обновления и диагностика.",
            ["GeneralCard"] = "Общие и воспроизведение", ["LangLabel"] = "Язык", ["DefaultRegionLabel"] = "Регион по умолчанию",
            ["HwDecodeLabel"] = "Аппаратное декодирование (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Деинтерлейсинг", ["RunWizard"] = "Мастер настройки",
            ["UpdatesCard"] = "Обновления", ["AutoUpdateAlwaysOn"] = "Автопроверка обновлений при запуске всегда включена.",
            ["CheckNow"] = "Проверить", ["InstallUpdate"] = "Обновить сейчас",
            ["UpdateBadge"] = "ДОСТУПНО ОБНОВЛЕНИЕ", ["UpdateLater"] = "Позже", ["UpdateNowBtn"] = "Обновить и перезапустить",
            ["OnboardingWelcome"] = "Добро пожаловать в WinDvb", ["OnboardingLangPrompt"] = "Язык",
            ["OnboardingDriverBtn"] = "Установить драйвер USB", ["OnboardingBack"] = "Назад", ["OnboardingNext"] = "Далее", ["OnboardingLaunch"] = "Запустить WinDvb"
        },
        ["ja"] = new()
        {
            ["Connect"] = "接続", ["Disconnect"] = "切断", ["Refresh"] = "更新", ["UsbDriver"] = "USB ドライバ", ["UpdateAvailable"] = "更新あり",
            ["NavLive"] = "テレビ", ["NavRadio"] = "ラジオ", ["NavAnalog"] = "アナログ", ["NavScan"] = "スキャン", ["NavDvr"] = "録画", ["NavSignal"] = "信号", ["NavLab"] = "RF ラボ", ["NavSettings"] = "設定",
            ["LiveStandbyLabel"] = "待機中",
            ["StandbyTitle"] = "テレビ視聴の準備完了",
            ["StandbySub"] = "対応 USB チューナーを接続し、地域スキャンを実行するか保存済みチャンネルを選択してください。",
            ["BufferingTitle"] = "放送をバッファ中...", ["BufferingSub"] = "PAT/PMT とキーフレームを待機中...",
            ["WatchStream"] = "視聴開始", ["ScanChannels"] = "チャンネルスキャン", ["OpenExternalVlc"] = "外部 VLC",
            ["Record"] = "録画", ["StopRecord"] = "停止", ["Fullscreen"] = "全画面",
            ["AudioTrack"] = "音声", ["Subtitles"] = "字幕", ["Aspect"] = "比率", ["Snapshot"] = "静止画",
            ["ChannelGuide"] = "チャンネル一覧", ["SearchHint"] = "検索...",
            ["FilterAll"] = "すべて", ["FilterFav"] = "お気に入り", ["FilterTv"] = "TV", ["FilterRadio"] = "ラジオ",
            ["DirectTune"] = "直接選局", ["TuneBtn"] = "選局",
            ["NoChannels"] = "チャンネルがありません。スキャンを実行してください。",
            ["NoDevices"] = "チューナー未検出 — USB ドライバをクリック",
            ["RadioTitle"] = "ラジオ", ["RadioSub"] = "FM ステレオ RDS / DAB+ / ISDB-T ワンセグ受信",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "FM スキャン (87.5–108)", ["SaveStation"] = "保存",
            ["SavedFmStations"] = "保存済み FM 局", ["SavedDabServices"] = "保存済み DAB 局", ["SavedIsdbtChannels"] = "保存済み ISDB-T 局", ["ClearList"] = "クリア",
            ["AutoGainLabel"] = "自動 RF ゲイン", ["ForceMonoLabel"] = "モノラル", ["DeEmphasisLabel"] = "ディエンファシス:",
            ["AnalogTitle"] = "アナログ TV / キャプチャ", ["AnalogStandby"] = "チューナーまたは DirectShow 機器を選び開始してください。",
            ["StartCapture"] = "開始", ["StopBtn"] = "停止",
            ["ScanTitle"] = "チャンネルスキャン", ["ScanDesc"] = "地域または放送方式を選択して検索します。",
            ["StartScan"] = "スキャン開始", ["StopScan"] = "停止", ["ClearChannels"] = "消去", ["ScanIdle"] = "準備完了",
            ["DvrTitle"] = "録画一覧", ["DvrDesc"] = "Videos\\WinDvb に保存された無劣化 MPEG-TS。",
            ["OpenFolder"] = "フォルダを開く", ["PlayInApp"] = "再生", ["Delete"] = "削除",
            ["NoRecordings"] = "録画はまだありません。",
            ["SignalTitle"] = "信号診断", ["SignalDesc"] = "復調器テレメトリ・60秒 SNR 波形・アンテナ計算機。",
            ["LabTitle"] = "RF・オーディオラボ", ["LabDesc"] = "UHF スペクトル・PID インスペクタ・10 バンド EQ。",
            ["SettingsTitle"] = "設定", ["SettingsDesc"] = "言語・デコード・更新・診断設定。",
            ["GeneralCard"] = "一般と再生", ["LangLabel"] = "言語", ["DefaultRegionLabel"] = "既定の地域",
            ["HwDecodeLabel"] = "ハードウェアデコード (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "デインターレース", ["RunWizard"] = "セットアップガイド",
            ["UpdatesCard"] = "アップデート", ["AutoUpdateAlwaysOn"] = "起動時の自動更新チェックは常に有効です。",
            ["CheckNow"] = "今すぐ確認", ["InstallUpdate"] = "今すぐ更新",
            ["UpdateBadge"] = "アップデート利用可能", ["UpdateLater"] = "後で", ["UpdateNowBtn"] = "更新して再起動",
            ["OnboardingWelcome"] = "WinDvb へようこそ", ["OnboardingLangPrompt"] = "言語",
            ["OnboardingDriverBtn"] = "USB ドライバをインストール", ["OnboardingBack"] = "戻る", ["OnboardingNext"] = "次へ", ["OnboardingLaunch"] = "WinDvb を起動"
        },
        ["ko"] = new()
        {
            ["Connect"] = "연결", ["Disconnect"] = "연결 해제", ["Refresh"] = "새로고침", ["UsbDriver"] = "USB 드라이버", ["UpdateAvailable"] = "업데이트 가능",
            ["NavLive"] = "실시간 TV", ["NavRadio"] = "라디오", ["NavAnalog"] = "아날로그", ["NavScan"] = "검색", ["NavDvr"] = "녹화", ["NavSignal"] = "신호", ["NavLab"] = "RF 랩", ["NavSettings"] = "설정",
            ["LiveStandbyLabel"] = "대기",
            ["StandbyTitle"] = "TV 시청 준비 완료",
            ["StandbySub"] = "호환 USB 튜너를 연결하고 채널 검색을 실행하거나 저장된 채널을 선택하세요.",
            ["BufferingTitle"] = "방송 버퍼링 중...", ["BufferingSub"] = "PAT/PMT 및 키프레임 대기 중...",
            ["WatchStream"] = "시청 시작", ["ScanChannels"] = "채널 검색", ["OpenExternalVlc"] = "외부 VLC",
            ["Record"] = "녹화", ["StopRecord"] = "중지", ["Fullscreen"] = "전체화면",
            ["AudioTrack"] = "오디오", ["Subtitles"] = "자막", ["Aspect"] = "비율", ["Snapshot"] = "캡처",
            ["ChannelGuide"] = "채널 목록", ["SearchHint"] = "채널 검색...",
            ["FilterAll"] = "전체", ["FilterFav"] = "즐겨찾기", ["FilterTv"] = "TV", ["FilterRadio"] = "라디오",
            ["DirectTune"] = "직접 선국", ["TuneBtn"] = "이동",
            ["NoChannels"] = "채널이 없습니다. 검색을 실행하세요.",
            ["NoDevices"] = "튜너 없음 — USB 드라이버를 클릭하세요",
            ["RadioTitle"] = "라디오", ["RadioSub"] = "FM 스테레오 RDS, DAB/DAB+ 및 ISDB-T 1-Seg 수신기",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "FM 검색 (87.5–108)", ["SaveStation"] = "저장",
            ["SavedFmStations"] = "저장된 FM 방송국", ["SavedDabServices"] = "저장된 DAB 서비스", ["SavedIsdbtChannels"] = "저장된 ISDB-T 채널", ["ClearList"] = "지우기",
            ["AutoGainLabel"] = "자동 RF 게인", ["ForceMonoLabel"] = "모노 고정", ["DeEmphasisLabel"] = "디엠퍼시스:",
            ["AnalogTitle"] = "아날로그 TV 및 캡처", ["AnalogStandby"] = "튜너 또는 DirectShow 장치를 선택하고 시작하세요.",
            ["StartCapture"] = "시작", ["StopBtn"] = "중지",
            ["ScanTitle"] = "채널 검색", ["ScanDesc"] = "지역 또는 방송 표준을 선택하세요.",
            ["StartScan"] = "검색 시작", ["StopScan"] = "중지", ["ClearChannels"] = "비우기", ["ScanIdle"] = "준비 완료",
            ["DvrTitle"] = "녹화 목록", ["DvrDesc"] = "Videos\\WinDvb 에 저장된 무손실 MPEG-TS 파일.",
            ["OpenFolder"] = "폴더 열기", ["PlayInApp"] = "재생", ["Delete"] = "삭제",
            ["NoRecordings"] = "녹화된 파일이 없습니다.",
            ["SignalTitle"] = "신호 진단", ["SignalDesc"] = "복조기 텔레메트리, SNR 그래프 및 안테나 계산기.",
            ["LabTitle"] = "RF 및 오디오 랩", ["LabDesc"] = "UHF 스펙트럼, PID 분석기 및 10밴드 EQ.",
            ["SettingsTitle"] = "설정", ["SettingsDesc"] = "언어, 디코딩, 업데이트 및 진단.",
            ["GeneralCard"] = "일반 및 재생", ["LangLabel"] = "언어", ["DefaultRegionLabel"] = "기본 지역",
            ["HwDecodeLabel"] = "하드웨어 디코딩 (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "디인터레이스", ["RunWizard"] = "설정 가이드",
            ["UpdatesCard"] = "업데이트", ["AutoUpdateAlwaysOn"] = "시작 시 자동 업데이트 확인이 항상 켜져 있습니다.",
            ["CheckNow"] = "지금 확인", ["InstallUpdate"] = "지금 업데이트",
            ["UpdateBadge"] = "새 업데이트 있음", ["UpdateLater"] = "나중에", ["UpdateNowBtn"] = "업데이트 및 재시작",
            ["OnboardingWelcome"] = "WinDvb에 오신 것을 환영합니다", ["OnboardingLangPrompt"] = "언어",
            ["OnboardingDriverBtn"] = "USB 드라이버 설치", ["OnboardingBack"] = "이전", ["OnboardingNext"] = "다음", ["OnboardingLaunch"] = "WinDvb 시작"
        },
        ["it"] = new()
        {
            ["Connect"] = "Connetti", ["Disconnect"] = "Disconnetti", ["Refresh"] = "Aggiorna", ["UsbDriver"] = "Driver USB", ["UpdateAvailable"] = "Aggiornamento disponibile",
            ["NavLive"] = "TV Live", ["NavRadio"] = "Radio", ["NavAnalog"] = "Analogico", ["NavScan"] = "Ricerca", ["NavDvr"] = "DVR", ["NavSignal"] = "Segnale", ["NavLab"] = "Lab RF", ["NavSettings"] = "Impostazioni",
            ["LiveStandbyLabel"] = "ATTESA",
            ["StandbyTitle"] = "Pronto per guardare la TV",
            ["StandbySub"] = "Collega un tuner USB compatibile, avvia la ricerca canali o scegli un canale salvato.",
            ["BufferingTitle"] = "Caricamento trasmissione...", ["BufferingSub"] = "In attesa delle tabelle PAT/PMT e del keyframe...",
            ["WatchStream"] = "Guarda", ["ScanChannels"] = "Cerca canali", ["OpenExternalVlc"] = "VLC esterno",
            ["Record"] = "Registra", ["StopRecord"] = "Stop", ["Fullscreen"] = "Schermo intero",
            ["AudioTrack"] = "Audio", ["Subtitles"] = "Sottotitoli", ["Aspect"] = "Formato", ["Snapshot"] = "Istantanea",
            ["ChannelGuide"] = "Guida canali", ["SearchHint"] = "Cerca canale...",
            ["FilterAll"] = "Tutti", ["FilterFav"] = "Pref.", ["FilterTv"] = "TV", ["FilterRadio"] = "Radio",
            ["DirectTune"] = "SINTONIA DIRETTA", ["TuneBtn"] = "Vai",
            ["NoChannels"] = "Nessun canale in questa vista. Avvia una ricerca o imposta una frequenza.",
            ["NoDevices"] = "Nessun tuner rilevato — clicca Driver USB",
            ["RadioTitle"] = "Radio", ["RadioSub"] = "Ricevitore FM Stereo RDS, DAB/DAB+ e ISDB-T 1-Seg",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "Scansione FM (87.5–108)", ["SaveStation"] = "Salva",
            ["SavedFmStations"] = "Stazioni FM salvate", ["SavedDabServices"] = "Servizi DAB salvati", ["SavedIsdbtChannels"] = "Canali ISDB-T salvati", ["ClearList"] = "Svuota",
            ["AutoGainLabel"] = "Guadagno RF auto", ["ForceMonoLabel"] = "Forza Mono", ["DeEmphasisLabel"] = "De-enfasi:",
            ["AnalogTitle"] = "TV Analogica e Acquisizione", ["AnalogStandby"] = "Seleziona un tuner o dispositivo DirectShow e premi Avvia.",
            ["StartCapture"] = "Avvia", ["StopBtn"] = "Stop",
            ["ScanTitle"] = "Ricerca canali", ["ScanDesc"] = "Scegli la regione o lo standard di trasmissione.",
            ["StartScan"] = "Avvia ricerca", ["StopScan"] = "Stop", ["ClearChannels"] = "Cancella lista", ["ScanIdle"] = "Pronto",
            ["DvrTitle"] = "Registrazioni", ["DvrDesc"] = "Registrazioni MPEG-TS in Video\\WinDvb.",
            ["OpenFolder"] = "Apri cartella", ["PlayInApp"] = "Riproduci", ["Delete"] = "Elimina",
            ["NoRecordings"] = "Nessuna registrazione presente.",
            ["SignalTitle"] = "Diagnostica segnale", ["SignalDesc"] = "Telemetria demodulatore, grafico SNR e calcolatore dipolo.",
            ["LabTitle"] = "Lab RF e Audio", ["LabDesc"] = "Scansione UHF, ispettore PID ed equalizzatore 10 bande.",
            ["SettingsTitle"] = "Impostazioni", ["SettingsDesc"] = "Lingua, decodifica, aggiornamenti e diagnostica.",
            ["GeneralCard"] = "Generale e riproduzione", ["LangLabel"] = "Lingua", ["DefaultRegionLabel"] = "Regione predefinita",
            ["HwDecodeLabel"] = "Decodifica hardware (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Deinterlacciamento", ["RunWizard"] = "Guida iniziale",
            ["UpdatesCard"] = "Aggiornamenti", ["AutoUpdateAlwaysOn"] = "Il controllo aggiornamenti all'avvio è sempre attivo.",
            ["CheckNow"] = "Controlla ora", ["InstallUpdate"] = "Aggiorna ora",
            ["UpdateBadge"] = "AGGIORNAMENTO DISPONIBILE", ["UpdateLater"] = "Più tardi", ["UpdateNowBtn"] = "Aggiorna e riavvia",
            ["OnboardingWelcome"] = "Benvenuto in WinDvb", ["OnboardingLangPrompt"] = "Lingua",
            ["OnboardingDriverBtn"] = "Installa Driver USB", ["OnboardingBack"] = "Indietro", ["OnboardingNext"] = "Avanti", ["OnboardingLaunch"] = "Avvia WinDvb"
        },
        ["tr"] = new()
        {
            ["Connect"] = "Bağlan", ["Disconnect"] = "Kes", ["Refresh"] = "Yenile", ["UsbDriver"] = "USB Sürücü", ["UpdateAvailable"] = "Güncelleme var",
            ["NavLive"] = "Canlı TV", ["NavRadio"] = "Radyo", ["NavAnalog"] = "Analog", ["NavScan"] = "Tarama", ["NavDvr"] = "DVR", ["NavSignal"] = "Sinyal", ["NavLab"] = "RF Lab", ["NavSettings"] = "Ayarlar",
            ["LiveStandbyLabel"] = "BEKLEMEDE",
            ["StandbyTitle"] = "Canlı TV izlemeye hazır",
            ["StandbySub"] = "Uyumlu bir USB alıcı bağlayın, bölge taraması yapın veya kayıtlı bir kanal seçin.",
            ["BufferingTitle"] = "Yayın arabelleğe alınıyor...", ["BufferingSub"] = "PAT/PMT tabloları ve ana kare bekleniyor...",
            ["WatchStream"] = "İzle", ["ScanChannels"] = "Kanal tara", ["OpenExternalVlc"] = "Harici VLC",
            ["Record"] = "Kaydet", ["StopRecord"] = "Durdur", ["Fullscreen"] = "Tam ekran",
            ["AudioTrack"] = "Ses", ["Subtitles"] = "Altyazı", ["Aspect"] = "Oran", ["Snapshot"] = "Görüntü",
            ["ChannelGuide"] = "Kanal Rehberi", ["SearchHint"] = "Kanal ara...",
            ["FilterAll"] = "Tümü", ["FilterFav"] = "Favori", ["FilterTv"] = "TV", ["FilterRadio"] = "Radyo",
            ["DirectTune"] = "DOĞRUDAN AYAR", ["TuneBtn"] = "Git",
            ["NoChannels"] = "Bu görünümde kanal yok. Tarama başlatın veya frekans girin.",
            ["NoDevices"] = "Alıcı bulunamadı — USB Sürücü'ye tıklayın",
            ["RadioTitle"] = "Radyo", ["RadioSub"] = "FM Stereo RDS, DAB/DAB+ ve ISDB-T 1-Seg alıcı",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "FM Tara (87.5–108)", ["SaveStation"] = "Kaydet",
            ["SavedFmStations"] = "Kayıtlı FM İstasyonları", ["SavedDabServices"] = "Kayıtlı DAB Servisleri", ["SavedIsdbtChannels"] = "Kayıtlı ISDB-T Kanalları", ["ClearList"] = "Temizle",
            ["AutoGainLabel"] = "Otomatik RF Kazanç", ["ForceMonoLabel"] = "Mono", ["DeEmphasisLabel"] = "De-emphasis:",
            ["AnalogTitle"] = "Analog TV ve Yakalama", ["AnalogStandby"] = "Bir alıcı veya DirectShow cihazı seçip Başlat'a basın.",
            ["StartCapture"] = "Başlat", ["StopBtn"] = "Durdur",
            ["ScanTitle"] = "Kanal Tarama", ["ScanDesc"] = "Bölgenizi veya yayın standardını seçin.",
            ["StartScan"] = "Taramayı başlat", ["StopScan"] = "Durdur", ["ClearChannels"] = "Temizle", ["ScanIdle"] = "Taramaya hazır",
            ["DvrTitle"] = "Kayıtlar", ["DvrDesc"] = "Videos\\WinDvb klasöründeki kayıpsız MPEG-TS dosyaları.",
            ["OpenFolder"] = "Klasörü aç", ["PlayInApp"] = "Oynat", ["Delete"] = "Sil",
            ["NoRecordings"] = "Henüz kayıt yok.",
            ["SignalTitle"] = "Sinyal Tanılama", ["SignalDesc"] = "Demodülatör telemetrisi, SNR grafiği ve anten hesaplayıcı.",
            ["LabTitle"] = "RF ve Ses Laboratuvarı", ["LabDesc"] = "UHF spektrum, PID inceleyici ve 10 bant ekolayzer.",
            ["SettingsTitle"] = "Ayarlar", ["SettingsDesc"] = "Dil, kod çözme, güncellemeler ve tanılama.",
            ["GeneralCard"] = "Genel ve Oynatma", ["LangLabel"] = "Dil", ["DefaultRegionLabel"] = "Varsayılan bölge",
            ["HwDecodeLabel"] = "Donanım video çözme (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Deinterlace", ["RunWizard"] = "Kurulum rehberi",
            ["UpdatesCard"] = "Güncellemeler", ["AutoUpdateAlwaysOn"] = "Açılışta otomatik güncelleme kontrolü her zaman etkindir.",
            ["CheckNow"] = "Şimdi kontrol et", ["InstallUpdate"] = "Şimdi güncelle",
            ["UpdateBadge"] = "GÜNCELLEME MEVCUT", ["UpdateLater"] = "Sonra", ["UpdateNowBtn"] = "Güncelle ve yeniden başlat",
            ["OnboardingWelcome"] = "WinDvb'ye hoş geldiniz", ["OnboardingLangPrompt"] = "Dil",
            ["OnboardingDriverBtn"] = "USB Sürücü Kur", ["OnboardingBack"] = "Geri", ["OnboardingNext"] = "İleri", ["OnboardingLaunch"] = "WinDvb'yi başlat"
        },
        ["pl"] = new()
        {
            ["Connect"] = "Połącz", ["Disconnect"] = "Rozłącz", ["Refresh"] = "Odśwież", ["UsbDriver"] = "Sterownik USB", ["UpdateAvailable"] = "Dostępna aktualizacja",
            ["NavLive"] = "TV na żywo", ["NavRadio"] = "Radio", ["NavAnalog"] = "Analog", ["NavScan"] = "Skanuj", ["NavDvr"] = "DVR", ["NavSignal"] = "Sygnał", ["NavLab"] = "Lab RF", ["NavSettings"] = "Ustawienia",
            ["LiveStandbyLabel"] = "GOTOWY",
            ["StandbyTitle"] = "Gotowy do oglądania TV",
            ["StandbySub"] = "Podłącz zgodny tuner USB, przeskanuj region lub wybierz zapisany kanał.",
            ["BufferingTitle"] = "Buforowanie transmisji...", ["BufferingSub"] = "Oczekiwanie na tablice PAT/PMT i klatkę kluczową...",
            ["WatchStream"] = "Oglądaj", ["ScanChannels"] = "Skanuj kanały", ["OpenExternalVlc"] = "Zewnętrzny VLC",
            ["Record"] = "Nagrywaj", ["StopRecord"] = "Stop", ["Fullscreen"] = "Pełny ekran",
            ["AudioTrack"] = "Audio", ["Subtitles"] = "Napisy", ["Aspect"] = "Proporcje", ["Snapshot"] = "Zrzut",
            ["ChannelGuide"] = "Lista kanałów", ["SearchHint"] = "Szukaj kanału...",
            ["FilterAll"] = "Wszystkie", ["FilterFav"] = "Ulub.", ["FilterTv"] = "TV", ["FilterRadio"] = "Radio",
            ["DirectTune"] = "STROJENIE", ["TuneBtn"] = "Ustaw",
            ["NoChannels"] = "Brak kanałów. Uruchom skanowanie lub wpisz częstotliwość.",
            ["NoDevices"] = "Brak tunera — kliknij Sterownik USB",
            ["RadioTitle"] = "Radio", ["RadioSub"] = "Odbiornik FM Stereo RDS, DAB/DAB+ i ISDB-T 1-Seg",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "Skanuj FM (87.5–108)", ["SaveStation"] = "Zapisz",
            ["SavedFmStations"] = "Zapisane stacje FM", ["SavedDabServices"] = "Zapisane usługi DAB", ["SavedIsdbtChannels"] = "Zapisane kanały ISDB-T", ["ClearList"] = "Wyczyść",
            ["AutoGainLabel"] = "Auto wzmocnienie RF", ["ForceMonoLabel"] = "Wymuś Mono", ["DeEmphasisLabel"] = "De-emfaza:",
            ["AnalogTitle"] = "TV Analogowa i przechwytywanie", ["AnalogStandby"] = "Wybierz tuner lub urządzenie DirectShow i kliknij Start.",
            ["StartCapture"] = "Start", ["StopBtn"] = "Stop",
            ["ScanTitle"] = "Skanowanie kanałów", ["ScanDesc"] = "Wybierz region lub standard nadawania.",
            ["StartScan"] = "Rozpocznij skan", ["StopScan"] = "Stop", ["ClearChannels"] = "Wyczyść", ["ScanIdle"] = "Gotowy",
            ["DvrTitle"] = "Nagrania", ["DvrDesc"] = "Bezstratne nagrania MPEG-TS w Wideo\\WinDvb.",
            ["OpenFolder"] = "Otwórz folder", ["PlayInApp"] = "Odtwórz", ["Delete"] = "Usuń",
            ["NoRecordings"] = "Brak nagrań.",
            ["SignalTitle"] = "Diagnostyka sygnału", ["SignalDesc"] = "Telemetria demodulatora, wykres SNR i kalkulator anteny.",
            ["LabTitle"] = "Laboratorium RF i Audio", ["LabDesc"] = "Widmo UHF, inspektor PID i 10-pasmowy korektor.",
            ["SettingsTitle"] = "Ustawienia", ["SettingsDesc"] = "Język, dekodowanie, aktualizacje i diagnostyka.",
            ["GeneralCard"] = "Ogólne i odtwarzanie", ["LangLabel"] = "Język", ["DefaultRegionLabel"] = "Domyślny region",
            ["HwDecodeLabel"] = "Sprzętowe dekodowanie wideo (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Usuwanie przeplotu", ["RunWizard"] = "Kreator",
            ["UpdatesCard"] = "Aktualizacje", ["AutoUpdateAlwaysOn"] = "Automatyczne sprawdzanie aktualizacji jest zawsze włączone.",
            ["CheckNow"] = "Sprawdź teraz", ["InstallUpdate"] = "Aktualizuj teraz",
            ["UpdateBadge"] = "DOSTĘPNA AKTUALIZACJA", ["UpdateLater"] = "Później", ["UpdateNowBtn"] = "Aktualizuj i uruchom ponownie",
            ["OnboardingWelcome"] = "Witamy w WinDvb", ["OnboardingLangPrompt"] = "Język",
            ["OnboardingDriverBtn"] = "Zainstaluj sterownik USB", ["OnboardingBack"] = "Wstecz", ["OnboardingNext"] = "Dalej", ["OnboardingLaunch"] = "Uruchom WinDvb"
        },
        ["nl"] = new()
        {
            ["Connect"] = "Verbinden", ["Disconnect"] = "Verbreken", ["Refresh"] = "Vernieuwen", ["UsbDriver"] = "USB-driver", ["UpdateAvailable"] = "Update beschikbaar",
            ["NavLive"] = "Live TV", ["NavRadio"] = "Radio", ["NavAnalog"] = "Analoog", ["NavScan"] = "Scannen", ["NavDvr"] = "DVR", ["NavSignal"] = "Signaal", ["NavLab"] = "RF Lab", ["NavSettings"] = "Instellingen",
            ["LiveStandbyLabel"] = "STAND-BY",
            ["StandbyTitle"] = "Klaar om Live TV te kijken",
            ["StandbySub"] = "Sluit een geschikte USB-tuner aan, scan je regio of kies een opgeslagen zender.",
            ["BufferingTitle"] = "Uitzending bufferen...", ["BufferingSub"] = "Wachten op PAT/PMT-tabellen en keyframe...",
            ["WatchStream"] = "Live kijken", ["ScanChannels"] = "Zenders zoeken", ["OpenExternalVlc"] = "Externe VLC",
            ["Record"] = "Opnemen", ["StopRecord"] = "Stop", ["Fullscreen"] = "Volledig scherm",
            ["AudioTrack"] = "Audio", ["Subtitles"] = "Ondertitels", ["Aspect"] = "Beeld", ["Snapshot"] = "Momentopname",
            ["ChannelGuide"] = "Zendergids", ["SearchHint"] = "Zender zoeken...",
            ["FilterAll"] = "Alles", ["FilterFav"] = "Fav.", ["FilterTv"] = "TV", ["FilterRadio"] = "Radio",
            ["DirectTune"] = "DIRECT AFSTEMMEN", ["TuneBtn"] = "Ga",
            ["NoChannels"] = "Geen zenders in dit overzicht. Scan of stem een frequentie af.",
            ["NoDevices"] = "Geen tuner gevonden — klik op USB-driver",
            ["RadioTitle"] = "Radio", ["RadioSub"] = "FM Stereo RDS, DAB/DAB+ en ISDB-T 1-Seg ontvanger",
            ["FmBand"] = "FM RDS", ["DabBand"] = "DAB / DAB+", ["IsdbtBand"] = "ISDB-T 1-Seg",
            ["AutoScanFm"] = "FM scannen (87.5–108)", ["SaveStation"] = "Opslaan",
            ["SavedFmStations"] = "Opgeslagen FM-zenders", ["SavedDabServices"] = "Opgeslagen DAB-diensten", ["SavedIsdbtChannels"] = "Opgeslagen ISDB-T-kanalen", ["ClearList"] = "Wissen",
            ["AutoGainLabel"] = "Auto RF-versterking", ["ForceMonoLabel"] = "Forceer Mono", ["DeEmphasisLabel"] = "De-emphasis:",
            ["AnalogTitle"] = "Analoge TV & Opname", ["AnalogStandby"] = "Kies een tuner of DirectShow-apparaat en druk op Start.",
            ["StartCapture"] = "Starten", ["StopBtn"] = "Stop",
            ["ScanTitle"] = "Zenders scannen", ["ScanDesc"] = "Kies je regio of uitzendstandaard.",
            ["StartScan"] = "Scan starten", ["StopScan"] = "Stop", ["ClearChannels"] = "Lijst wissen", ["ScanIdle"] = "Klaar om te scannen",
            ["DvrTitle"] = "Opnames", ["DvrDesc"] = "Verliesvrije MPEG-TS-opnames in Video's\\WinDvb.",
            ["OpenFolder"] = "Map openen", ["PlayInApp"] = "Afspelen", ["Delete"] = "Verwijderen",
            ["NoRecordings"] = "Nog geen opnames.",
            ["SignalTitle"] = "Signaaldiagnose", ["SignalDesc"] = "Demodulatortelemetrie, SNR-grafiek en antennecalculator.",
            ["LabTitle"] = "RF- & Audiolab", ["LabDesc"] = "UHF-spectrum, PID-inspector en 10-bands equalizer.",
            ["SettingsTitle"] = "Instellingen", ["SettingsDesc"] = "Taal, decodering, updates en diagnose.",
            ["GeneralCard"] = "Algemeen & afspelen", ["LangLabel"] = "Taal", ["DefaultRegionLabel"] = "Standaardregio",
            ["HwDecodeLabel"] = "Hardwarematige videodecodering (DXVA2 / D3D11VA)", ["DeinterlaceLabel"] = "Deinterlace", ["RunWizard"] = "Configuratiewizard",
            ["UpdatesCard"] = "Updates", ["AutoUpdateAlwaysOn"] = "Automatisch controleren op updates staat altijd aan bij opstarten.",
            ["CheckNow"] = "Nu controleren", ["InstallUpdate"] = "Nu bijwerken",
            ["UpdateBadge"] = "UPDATE BESCHIKBAAR", ["UpdateLater"] = "Later", ["UpdateNowBtn"] = "Bijwerken en herstarten",
            ["OnboardingWelcome"] = "Welkom bij WinDvb", ["OnboardingLangPrompt"] = "Taal",
            ["OnboardingDriverBtn"] = "USB-driver installeren", ["OnboardingBack"] = "Terug", ["OnboardingNext"] = "Volgende", ["OnboardingLaunch"] = "WinDvb starten"
        }
    };
}
