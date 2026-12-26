using System.Diagnostics;
using System.Text.Json;

namespace WinDvb.Core.Services;

public sealed class UpdateInfo
{
    public string LatestVersion { get; init; } = "";
    public string TagName { get; init; } = "";
    public string ReleaseUrl { get; init; } = "";
    public string ReleaseNotes { get; init; } = "";
    public string InstallerUrl { get; init; } = "";
    public bool IsUpdateAvailable { get; init; }
}

public sealed class UpdateService : IDisposable
{
    private const string LatestReleaseApi = "https://api.github.com/repos/virutas7/WinDvb/releases/latest";
    private readonly HttpClient _http;

    public UpdateService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"WinDvb/{WinDvb.Core.Server.WinDvbEngine.CurrentVersion}");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public void Dispose() => _http.Dispose();

    public async Task<UpdateInfo?> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default)
    {
        try
        {
            using var resp = await _http.GetAsync(LatestReleaseApi, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);

            var root = doc.RootElement;
            string tag = root.TryGetProperty("tag_name", out var tProp) ? (tProp.GetString() ?? "") : "";
            string cleanLatest = tag.TrimStart('v', 'V').Trim();
            string htmlUrl = root.TryGetProperty("html_url", out var hProp) ? (hProp.GetString() ?? "") : "";
            string body = root.TryGetProperty("body", out var bProp) ? (bProp.GetString() ?? "") : "";

            string installerUrl = "";
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nProp) ? (nProp.GetString() ?? "") : "";
                    if (name.StartsWith("WinDvb-Setup-", StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        installerUrl = asset.TryGetProperty("browser_download_url", out var uProp)
                            ? (uProp.GetString() ?? "") : "";
                        break;
                    }
                }
            }

            bool available = IsNewerVersion(cleanLatest, currentVersion);
            return new UpdateInfo
            {
                LatestVersion = cleanLatest,
                TagName = tag,
                ReleaseUrl = htmlUrl,
                ReleaseNotes = body,
                InstallerUrl = installerUrl,
                IsUpdateAvailable = available
            };
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> DownloadAndRunInstallerAsync(string installerUrl, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(installerUrl) || !installerUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            using var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            dlClient.DefaultRequestHeaders.UserAgent.ParseAdd($"WinDvb/{WinDvb.Core.Server.WinDvbEngine.CurrentVersion}");
            using var resp = await dlClient.GetAsync(installerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            string dest = Path.Combine(Path.GetTempPath(), "WinDvb-Setup-Update.exe");
            long? total = resp.Content.Headers.ContentLength;

            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

            byte[] buf = new byte[81920];
            long readTotal = 0;
            int read;
            while ((read = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                readTotal += read;
                if (total.HasValue && total.Value > 0)
                    progress?.Report((int)Math.Clamp(readTotal * 100L / total.Value, 0, 100));
            }
            fs.Close();

            Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true });
            return dest;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsNewerVersion(string candidate, string current)
    {
        if (Version.TryParse(Normalize(candidate), out var vCand) &&
            Version.TryParse(Normalize(current), out var vCur))
        {
            return vCand > vCur;
        }
        return false;
    }

    private static string Normalize(string v)
    {
        string s = v.Trim().TrimStart('v', 'V');
        int dash = s.IndexOf('-');
        if (dash >= 0) s = s[..dash];
        return s;
    }
}
