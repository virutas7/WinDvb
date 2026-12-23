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
    public bool HardwareDecoding { get; set; } = true;
    public string DeinterlaceMode { get; set; } = "auto";
    public int Volume { get; set; } = 85;
    public int BlogV4VgaCode { get; set; } = 10;
    public bool BlogV4NotchEnabled { get; set; } = true;

    /// <summary>
    /// Strict opt-in anonymous RF and crash diagnostics. Always false until the user enables it.
    /// </summary>
    public bool TelemetryEnabled { get; set; }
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
                    if (string.IsNullOrWhiteSpace(s.AnonymousInstallId))
                        s.AnonymousInstallId = Guid.NewGuid().ToString("N");
                    if (s.Language != "es" && s.Language != "en")
                        s.Language = DetectDefaultLanguage();
                    if (string.IsNullOrWhiteSpace(s.TelemetryEndpoint))
                        s.TelemetryEndpoint = "https://windvb-telemetry.virutas7.workers.dev/v1/event";
                    return s;
                }
            }
        }
        catch { }
        return new AppSettings();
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
