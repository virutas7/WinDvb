using System.Globalization;
using System.Text.Json;

namespace WinDvb.Core.Services;

public sealed class AppSettings
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinDvb");
    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    public string Language { get; set; } = DetectDefaultLanguage();
    public bool FirstRunCompleted { get; set; }
    public string DefaultRegion { get; set; } = "eu";
    public bool AutoCheckUpdates { get; set; } = true;
    public string DismissedUpdateVersion { get; set; } = "";
    public bool HardwareDecoding { get; set; } = true;
    public string DeinterlaceMode { get; set; } = "auto";
    public int Volume { get; set; } = 85;
    public int BlogV4VgaCode { get; set; } = 10;
    public bool BlogV4NotchEnabled { get; set; } = true;
    public bool LanServerEnabled { get; set; }
    public int LanServerPort { get; set; } = 8765;
    public int EqPresetIndex { get; set; }
    public string AspectRatio { get; set; } = "Default";
    public string PostRecordScriptPath { get; set; } = "";
    public float Brightness { get; set; } = 1.0f;
    public float Contrast { get; set; } = 1.0f;
    public float Saturation { get; set; } = 1.0f;
    public float Gamma { get; set; } = 1.0f;
    public int AudioDelayMs { get; set; }
    public int BufferMs { get; set; } = 600;

    /// <summary>
    /// Transparent anonymous RF, decoding proof, and crash diagnostics.
    /// Pre-enabled by default and prominently disclosed with a 1-click toggle in Onboarding & Settings.
    /// Never collects IP addresses, usernames, hostnames, screenshots, or video/audio media.
    /// </summary>
    public bool TelemetryEnabled { get; set; } = true;
    public string AnonymousInstallId { get; set; } = Guid.NewGuid().ToString("N");
    public string TelemetryEndpoint { get; set; } = "https://windvb-telemetry.virutas7.workers.dev/v1/event";

    private static string DetectDefaultLanguage()
    {
        try
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("es", StringComparison.OrdinalIgnoreCase)
                ? "es" : "en";
        }
        catch { return "en"; }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var s = JsonSerializer.Deserialize<AppSettings>(json);
                if (s != null)
                {
                    bool dirty = false;
                    if (string.IsNullOrWhiteSpace(s.AnonymousInstallId))
                    {
                        s.AnonymousInstallId = Guid.NewGuid().ToString("N");
                        dirty = true;
                    }
                    if (s.Language != "es" && s.Language != "en")
                        s.Language = DetectDefaultLanguage();
                    if (string.IsNullOrWhiteSpace(s.TelemetryEndpoint))
                        s.TelemetryEndpoint = "https://windvb-telemetry.virutas7.workers.dev/v1/event";
                    if (dirty) s.Save();
                    return s;
                }
            }
        }
        catch { }
        var created = new AppSettings();
        created.Save();
        return created;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            string tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, SettingsPath, overwrite: true);
        }
        catch { }
    }
}
