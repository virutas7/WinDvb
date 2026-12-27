using System.ComponentModel;

namespace WinDvb.App.Localization;

public sealed class Strings : INotifyPropertyChanged
{
    public static Strings Instance { get; } = new();

    private string _lang = "en";
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Language
    {
        get => _lang;
        set
        {
            string normalized = value == "es" ? "es" : "en";
            if (_lang == normalized) return;
            _lang = normalized;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    private bool IsEs => _lang == "es";

    public string Connect => IsEs ? "Conectar" : "Connect";
    public string Disconnect => IsEs ? "Desconectar" : "Disconnect";
    public string Refresh => IsEs ? "Actualizar" : "Refresh";
    public string Zadig => IsEs ? "Driver USB" : "USB Driver";
    public string BiasSafe => IsEs ? "Bias-T 0V OFF" : "Bias-T 0V OFF";
    public string UpdateAvailable => IsEs ? "Actualización disponible" : "Update available";

    // Nav
    public string NavLive => IsEs ? "TV Directo" : "Live TV";
    public string NavScan => IsEs ? "Escáner" : "Scan";
    public string NavDvr => "DVR";
    public string NavSignal => IsEs ? "Señal RF" : "Signal";
    public string NavLab => IsEs ? "Lab Exp." : "RF Lab";
    public string NavSettings => IsEs ? "Ajustes" : "Settings";

    // Live TV
    public string StandbyTitle => IsEs ? "Listo para ver Televisión Digital" : "Ready to watch Digital TV";
    public string StandbySub => IsEs
        ? "Conecta un sintonizador USB DVB-T/T2 con driver WinUSB, escanea tu región o pulsa un canal guardado. Reproductor nativo LibVLC integrado (H.264, MPEG-2 y Dolby E-AC-3)."
        : "Connect a WinUSB DVB-T/T2 tuner, scan your region, or click any saved channel. Native LibVLC engine built in (H.264, MPEG-2, and Dolby E-AC-3).";
    public string BufferingTitle => IsEs ? "Sincronizando señal de vídeo..." : "Buffering live broadcast...";
    public string BufferingSub => IsEs
        ? "Esperando tabla PAT/PMT y fotograma clave en LibVLC nativo..."
        : "Waiting for PAT/PMT and keyframe in native LibVLC...";
    public string WatchStream => IsEs ? "Ver directo" : "Watch Live";
    public string ScanChannels => IsEs ? "Buscar canales" : "Scan Channels";
    public string OpenExternalVlc => IsEs ? "VLC externo" : "External VLC";
    public string Record => IsEs ? "Grabar" : "Record";
    public string StopRecord => IsEs ? "Detener" : "Stop Rec";
    public string Fullscreen => IsEs ? "Pantalla completa" : "Fullscreen";
    public string AudioTrack => IsEs ? "Audio" : "Audio";
    public string Subtitles => IsEs ? "Subs" : "Subs";
    public string Aspect => IsEs ? "Formato" : "Aspect";
    public string Snapshot => IsEs ? "Captura" : "Snap";
    public string ChannelGuide => IsEs ? "Guía de canales" : "Channel Guide";
    public string SearchHint => IsEs ? "Buscar canal..." : "Search channels...";
    public string FilterAll => IsEs ? "Todos" : "All";
    public string FilterFav => IsEs ? "★ Favs" : "★ Favs";
    public string FilterTv => "TV";
    public string FilterRadio => "Radio";
    public string DirectTune => IsEs ? "SINTONÍA DIRECTA" : "DIRECT TUNE";
    public string TuneBtn => IsEs ? "Ir" : "Tune";
    public string NoChannels => IsEs
        ? "No hay canales en esta vista. Usa Escáner o sintoniza un múltiplex con señal."
        : "No channels found in this view. Open Scan or tune an active multiplex.";
    public string NoDevices => IsEs
        ? "Ningún sintonizador listo (pulsa 'Driver USB' para auto-instalar)"
        : "No ready tuner detected (click 'USB Driver' to auto-install)";
    public string ShortcutsTip => IsEs
        ? "Atajos: Espacio Play/Stop · M Silenciar · S Captura · F Pantalla completa · R Grabar · RePág/AvPág Zapping · Ctrl+1..6"
        : "Shortcuts: Space Play/Stop · M Mute · S Snapshot · F Fullscreen · R Record · PgUp/PgDn Zap · Ctrl+1..6";

    // Scan
    public string ScanTitle => IsEs ? "Escáner de canales" : "Channel Scan";
    public string ScanDesc => IsEs
        ? "Elige tu país o estándar de emisión para buscar y guardar canales de TV y Radio automáticamente."
        : "Select your country or broadcast standard to automatically scan and save available TV & Radio channels.";
    public string StartScan => IsEs ? "Iniciar escaneo" : "Start Regional Scan";
    public string StopScan => IsEs ? "Detener" : "Stop";
    public string ClearChannels => IsEs ? "Borrar canales" : "Clear Saved Channels";
    public string ScanIdle => IsEs ? "Listo para escanear" : "Ready to scan";
    public string ExperimentalNote => IsEs
        ? "Nota: Los sintonizadores RTL2832U / RTL-SDR Blog V4 están verificados en hardware real. AF9035 y CXUSB (MyGica T230) figuran como experimentales en esta versión."
        : "Note: RTL2832U / RTL-SDR Blog V4 tuners are hardware-verified. AF9035 and CXUSB (MyGica T230) are currently experimental in this release.";

    // DVR
    public string DvrTitle => IsEs ? "Grabaciones (DVR)" : "Recordings (DVR)";
    public string DvrDesc => IsEs
        ? "Capturas MPEG-TS sin pérdida en tu carpeta Vídeos\\WinDvb. Reprodúcelas directamente dentro de WinDvb."
        : "Lossless MPEG-TS recordings saved in Videos\\WinDvb. Play them directly inside WinDvb.";
    public string OpenFolder => IsEs ? "Abrir carpeta" : "Open Folder";
    public string PlayInApp => IsEs ? "Reproducir" : "Play";
    public string Delete => IsEs ? "Borrar" : "Delete";
    public string NoRecordings => IsEs
        ? "Todavía no hay grabaciones. Pulsa Grabar en TV Directo para capturar un múltiplex completo."
        : "No recordings yet. Press Record in Live TV to capture lossless MPEG-TS video.";

    // Signal
    public string SignalTitle => IsEs ? "Señal y Laboratorio RF" : "Signal & RF Studio";
    public string SignalDesc => IsEs
        ? "Telemetría en tiempo real del demodulador, osciloscopio SNR de 60 s y calculadora de antena λ/4."
        : "Real-time demodulator telemetry, 60-second SNR oscilloscope, and λ/4 dipole calculator.";
    public string ReceptionStatus => IsEs ? "Estado de recepción" : "Reception Status";
    public string SigStrength => IsEs ? "Fuerza de señal (DAGC)" : "Signal Strength (DAGC)";
    public string SigQuality => IsEs ? "Calidad (SNR)" : "Signal Quality (SNR)";
    public string DipoleCalc => IsEs ? "Calculadora de antena (λ/4)" : "Quarter-Wave Antenna (λ/4)";
    public string EachElement => IsEs ? "Cada varilla (λ/4)" : "Each Element (λ/4)";
    public string TotalSpan => IsEs ? "Dipolo completo" : "Full Dipole Span";
    public string Oscilloscope => IsEs ? "Osciloscopio SNR (últimos 60 s · línea verde = 15 dB)" : "SNR Oscilloscope (60s · green line = 15 dB lock)";
    public string DemodTel => IsEs ? "Telemetría del demodulador" : "Demodulator Telemetry";

    // Settings
    public string SettingsTitle => IsEs ? "Ajustes y Configuración" : "Settings & Hardware";
    public string SettingsDesc => IsEs
        ? "Idioma, decodificación de vídeo, actualizaciones automáticas, diagnóstico opcional y stream HTTP."
        : "Language, video decoding, automatic updates, optional diagnostics, and HTTP stream server.";
    public string GeneralCard => IsEs ? "General y Reproducción" : "General & Playback";
    public string LangLabel => IsEs ? "Idioma de la interfaz" : "Interface language";
    public string DefaultRegionLabel => IsEs ? "Región predeterminada" : "Default broadcast region";
    public string HwDecodeLabel => IsEs ? "Aceleración por hardware (DXVA2 / D3D11VA)" : "Hardware video decoding (DXVA2 / D3D11VA)";
    public string DeinterlaceLabel => IsEs ? "Desentrelazado" : "Deinterlace mode";
    public string RunWizard => IsEs ? "Abrir guía inicial" : "Open Setup Guide";

    public string UpdatesCard => IsEs ? "Actualizaciones automáticas" : "Automatic Updates";
    public string AutoUpdateCheck => IsEs ? "Buscar nuevas versiones al iniciar (GitHub Releases)" : "Check for updates automatically on startup";
    public string AutoUpdateAlwaysOn => IsEs ? "✓ Búsqueda automática de actualizaciones siempre activa al iniciar (GitHub Releases)." : "✓ Automatic update checks are always enabled on startup (GitHub Releases).";
    public string CheckNow => IsEs ? "Buscar ahora" : "Check Now";
    public string InstallUpdate => IsEs ? "Instalar actualización" : "Download & Install";

    public string TelemetryCard => IsEs ? "Diagnóstico y telemetría anónima (Transparente)" : "Anonymous RF & Decode Diagnostics";
    public string TelemetryToggle => IsEs ? "Enviar métricas RF, estado de decodificación LibVLC y errores anónimos en segundo plano" : "Share anonymous RF metrics, LibVLC decode stats & crash diagnostics in background";
    public string TelemetryDesc => IsEs
        ? "Activado por defecto para mejorar la compatibilidad de drivers (puedes desactivarlo en 1 clic aquí o en la guía inicial). Envía solo datos técnicos: OS, VID:PID, frecuencia, SNR/BER, resolución/frames decodificados y errores sin rutas personales. Nunca envía IP, usuario ni vídeo/audio."
        : "Enabled by default to help improve tuner compatibility (disable in 1 click anytime here or in setup). Sends technical metadata only: OS, VID:PID, frequency, SNR/BER, decoded video/audio counters, and scrubbed error traces. Never sends IP, usernames, screenshots, or media.";

    // Experimental RF & Audio Lab
    public string LabTitle => IsEs ? "Laboratorio Experimental RF y Audio" : "Experimental RF & Audio Lab";
    public string LabDesc => IsEs
        ? "Barrido de espectro UHF, inspector de PIDs MPEG-TS en vivo, ecualizador LibVLC de 10 bandas, servidor LAN opcional y plugins."
        : "UHF spectrum sweep, live MPEG-TS PID inspector, native 10-band LibVLC equalizer, optional LAN HTTP server, and channel-pack plugins.";
    public string SweepTitle => IsEs ? "Espectro UHF (Ch 21–60)" : "UHF Spectrum Sweep (Ch 21–60)";
    public string SweepBtn => IsEs ? "Escanear espectro" : "Sweep UHF Band";
    public string SweepStop => IsEs ? "Parar barrido" : "Stop Sweep";
    public string SweepHint => IsEs ? "Haz clic en cualquier barra para sintonizar esa frecuencia directamente en TV Directo." : "Click any bar to tune that frequency straight into Live TV.";
    public string PidTitle => IsEs ? "Inspector de PIDs MPEG-TS en vivo" : "Live MPEG-TS PID Inspector";
    public string EqTitle => IsEs ? "Ecualizador de audio nativo (LibVLC 10 bandas)" : "Native Audio Equalizer (LibVLC 10-Band)";
    public string EqPreset => IsEs ? "Perfil:" : "Preset:";
    public string LanCardTitle => IsEs ? "Servidor de Streaming LAN (HTTP opcional)" : "Optional LAN HTTP Streaming Server";
    public string LanToggle => IsEs ? "Activar servidor HTTP local (/stream.ts y .m3u para VLC/Kodi en red)" : "Enable local HTTP server (/stream.ts & .m3u for VLC/Kodi on LAN)";
    public string LanHint => IsEs ? "WinDvb reproduce de forma 100% nativa en memoria (cero HTTP). Activa esto solo si quieres compartir la señal con VLC o Kodi." : "WinDvb plays 100% natively in RAM (zero HTTP). Enable this only if you want to share the stream with VLC or Kodi.";
    public string PluginsTitle => IsEs ? "Plugins, Listas de canales y Hook post-grabación" : "Plugins, Channel Packs & Post-Record Hook";
    public string ImportPack => IsEs ? "Importar lista .JSON" : "Import Channel Pack (.json)";
    public string OpenPlugins => IsEs ? "Abrir carpeta plugins" : "Open Plugins Folder";
    public string PostRecLabel => IsEs ? "Script opcional al terminar grabación .TS (usa {file}):" : "Optional script run after .TS recording stops (use {file}):";
    public string Browse => IsEs ? "Examinar..." : "Browse...";
    public string VideoTweaksTitle => IsEs ? "Ajustes de Imagen en Vivo (LibVLC)" : "Live Video Picture Controls (LibVLC)";
    public string ResetBtn => IsEs ? "Restablecer" : "Reset";
    public string AudioSyncLabel => IsEs ? "Sincronía Audio (Lip-Sync):" : "Audio Lip-Sync Delay:";
    public string BufferLabel => IsEs ? "Búfer en vivo (ms)" : "Live buffer (ms)";
    public string AdvDiagTitle => IsEs ? "Diagnóstico Avanzado y Rendimiento" : "Advanced Diagnostics & Telemetry";
    public string QuickStartTitle => IsEs ? "Estado de inicio rápido" : "Quick-Start Status";
    public string QsStep1 => IsEs ? "1. Receptor USB WinUSB" : "1. USB WinUSB Tuner";
    public string QsStep2 => IsEs ? "2. Escanear canales" : "2. Scan Channels";
    public string QsStep3 => IsEs ? "3. Reproducir TV" : "3. Watch Live TV";
    public string SmartTipLabel => IsEs
        ? "Consejo: Explora RF Lab para barrer el espectro UHF, ajustar el ecualizador de 10 bandas o calibrar color y sincronía."
        : "Tip: Open RF Lab to sweep the UHF spectrum, tweak the 10-band EQ, or calibrate picture & lip-sync.";
    public string OpenTelemetryLog => IsEs ? "Ver cola local" : "Open Local Queue";
    public string PendingEventsLabel => IsEs ? "Eventos en cola offline:" : "Queued offline events:";

    public string StreamCard => IsEs ? "Servidor HTTP Local (VLC / Kodi / MPV)" : "Local HTTP Stream (VLC / Kodi / MPV)";
    public string CopyUrl => IsEs ? "Copiar URL" : "Copy URL";
    public string ExportM3u => IsEs ? "Exportar .M3U" : "Export .M3U";
    public string V4CardTitle => "RTL-SDR Blog V4 — R828D Hardware Tuning";
    public string VgaLabel => IsEs ? "Ganancia VGA (reg 0x0C)" : "R828D VGA Gain (reg 0x0C)";
    public string NotchLabel => IsEs ? "Filtro Notch UHF Broadcast (reg 0x17)" : "UHF Broadcast Notch Filter (reg 0x17)";

    public string FormatAdvice(string code, double snrDb, int ber, long freqHz, double qcm) => code switch
    {
        "excellent" => IsEs
            ? $"Señal excelente ({snrDb:F1} dB · BER {ber}). Reproducción fluida y lista para grabar DVR."
            : $"Excellent signal ({snrDb:F1} dB · BER {ber}). Ready for smooth Live TV & DVR recording.",
        "marginal" => IsEs
            ? $"Señal al límite ({snrDb:F1} dB). Orienta la antena (~{qcm:F1} cm/varilla) o acércala a una ventana/toma de pared."
            : $"Marginal signal ({snrDb:F1} dB). Adjust antenna orientation (~{qcm:F1} cm/element) or move closer to a window/wall socket.",
        "no_rf" => IsEs
            ? $"Sin señal RF útil en {freqHz / 1_000_000.0:0.#} MHz (DAGC saturado). Revisa antena y frecuencia regional."
            : $"No usable RF signal at {freqHz / 1_000_000.0:0.#} MHz (DAGC saturated). Check antenna and regional frequency.",
        "searching" => IsEs
            ? $"Buscando portadora OFDM en {freqHz / 1_000_000.0:0.#} MHz..."
            : $"Searching for OFDM carrier at {freqHz / 1_000_000.0:0.#} MHz...",
        _ => IsEs
            ? "Conecta tu receptor USB y pulsa 'Driver USB' para instalar WinUSB/libusbK en 1 clic."
            : "Connect your USB tuner and click 'USB Driver' to auto-install WinUSB/libusbK in 1 click."
    };
}
