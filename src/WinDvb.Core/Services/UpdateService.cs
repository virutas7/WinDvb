using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WinDvb.Core.Services;

public sealed class UpdateInfo
{
    public string LatestVersion { get; init; } = "";
    public string TagName { get; init; } = "";
    public string ReleaseName { get; init; } = "";
    public string ReleaseUrl { get; init; } = "";
    public string ReleaseNotes { get; init; } = "";
    public string InstallerUrl { get; init; } = "";
    public string ZipUrl { get; init; } = "";
    public long ZipSizeBytes { get; init; }
    public bool IsUpdateAvailable { get; init; }
}

public sealed record UpdateProgress(int Percent, string Stage, long BytesDownloaded, long TotalBytes);

public sealed partial class UpdateService : IDisposable
{
    private const string LatestReleaseApi = "https://api.github.com/repos/virutas7/WinDvb/releases/latest";
    private readonly HttpClient _http;

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)]+)\)")]
    private static partial Regex MarkdownLinkRegex();

    [GeneratedRegex(@"`([^`]*)`")]
    private static partial Regex InlineCodeRegex();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex BoldRegex();

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+")]
    private static partial Regex HeadingPrefixRegex();

    [GeneratedRegex(@"^\s*[-*]\s+")]
    private static partial Regex BulletPrefixRegex();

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
            string releaseName = root.TryGetProperty("name", out var nmProp) ? (nmProp.GetString() ?? "") : "";
            string htmlUrl = root.TryGetProperty("html_url", out var hProp) ? (hProp.GetString() ?? "") : "";
            string body = root.TryGetProperty("body", out var bProp) ? (bProp.GetString() ?? "") : "";

            string installerUrl = "";
            string zipUrl = "";
            long zipSize = 0;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nProp) ? (nProp.GetString() ?? "") : "";
                    string url = asset.TryGetProperty("browser_download_url", out var uProp)
                        ? (uProp.GetString() ?? "") : "";
                    long size = asset.TryGetProperty("size", out var sProp) && sProp.ValueKind == JsonValueKind.Number
                        ? sProp.GetInt64() : 0;

                    if (name.StartsWith("WinDvb-Setup-", StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        installerUrl = url;
                    }
                    else if (name.StartsWith("WinDvb-", StringComparison.OrdinalIgnoreCase) &&
                             name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                    {
                        zipUrl = url;
                        zipSize = size;
                    }
                }
            }

            bool available = IsNewerVersion(cleanLatest, currentVersion);
            return new UpdateInfo
            {
                LatestVersion = cleanLatest,
                TagName = tag,
                ReleaseName = releaseName,
                ReleaseUrl = htmlUrl,
                ReleaseNotes = body,
                InstallerUrl = installerUrl,
                ZipUrl = zipUrl,
                ZipSizeBytes = zipSize,
                IsUpdateAvailable = available
            };
        }
        catch
        {
            return null;
        }
    }

    public static bool ShouldShowUpdatePopup(UpdateInfo? info, string? dismissedVersion)
    {
        if (info == null || !info.IsUpdateAvailable) return false;
        string latestNorm = Normalize(info.LatestVersion);
        string dismissedNorm = Normalize(dismissedVersion ?? "");
        if (string.IsNullOrEmpty(latestNorm)) return false;
        return !string.Equals(latestNorm, dismissedNorm, StringComparison.OrdinalIgnoreCase);
    }

    public static string FormatReleaseNotesForUi(string rawMarkdown)
    {
        if (string.IsNullOrWhiteSpace(rawMarkdown))
            return "• Bug fixes, stability improvements, and hardware optimizations.";

        var lines = rawMarkdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var outLines = new List<string>();
        bool skipSection = false;

        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.StartsWith('#'))
            {
                string headingText = HeadingPrefixRegex().Replace(trimmed, "").Trim();
                if (headingText.Equals("Downloads", StringComparison.OrdinalIgnoreCase) ||
                    headingText.Equals("Verification", StringComparison.OrdinalIgnoreCase) ||
                    headingText.Equals("Checksums", StringComparison.OrdinalIgnoreCase))
                {
                    skipSection = true;
                    continue;
                }
                skipSection = false;
                headingText = StripInlineMarkdown(headingText);
                if (!string.IsNullOrWhiteSpace(headingText))
                {
                    if (outLines.Count > 0 && outLines[^1].Length > 0)
                        outLines.Add("");
                    outLines.Add(headingText);
                }
                continue;
            }

            if (skipSection) continue;
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                if (outLines.Count > 0 && outLines[^1].Length > 0)
                    outLines.Add("");
                continue;
            }

            string clean = rawLine.TrimEnd();
            int indent = 0;
            while (indent < clean.Length && clean[indent] == ' ') indent++;
            bool isSubBullet = indent >= 2 && BulletPrefixRegex().IsMatch(clean);

            clean = BulletPrefixRegex().Replace(clean, isSubBullet ? "   ◦ " : "• ");
            clean = StripInlineMarkdown(clean).TrimEnd();
            outLines.Add(clean);
        }

        string joined = string.Join(Environment.NewLine, outLines).Trim();
        if (joined.Length > 2400)
            joined = joined[..2397].TrimEnd() + "...";
        return string.IsNullOrWhiteSpace(joined)
            ? "• Bug fixes, stability improvements, and hardware optimizations."
            : joined;
    }

    private static string StripInlineMarkdown(string s)
    {
        s = MarkdownLinkRegex().Replace(s, "$1");
        s = BoldRegex().Replace(s, "$1");
        s = InlineCodeRegex().Replace(s, "$1");
        return s.Replace("**", "");
    }

    public static bool ValidateUpdateZip(string zipPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath)) return false;
            string dummyRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "windvb_zip_check_root")) + Path.DirectorySeparatorChar;
            using var archive = ZipFile.OpenRead(zipPath);
            bool hasExe = false;
            bool hasCore = false;
            foreach (var entry in archive.Entries)
            {
                string norm = entry.FullName.Replace('\\', '/');
                if (norm.StartsWith('/') || norm.Contains(':') || norm.Split('/').Contains(".."))
                    return false;
                string full = Path.GetFullPath(Path.Combine(dummyRoot, entry.FullName));
                if (!full.StartsWith(dummyRoot, StringComparison.OrdinalIgnoreCase))
                    return false;

                if (norm.Equals("WinDvb.exe", StringComparison.OrdinalIgnoreCase) && entry.Length > 0)
                    hasExe = true;
                else if (norm.Equals("WinDvb.Core.dll", StringComparison.OrdinalIgnoreCase) && entry.Length > 0)
                    hasCore = true;
            }
            return hasExe && hasCore;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsDirectoryWritable(string dir)
    {
        try
        {
            string probe = Path.Combine(dir, $".windvb_write_probe_{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsAllowedDownloadHost(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        string h = uri.Host.ToLowerInvariant();
        return h is "github.com" or "api.github.com" or "objects.githubusercontent.com" or "release-assets.githubusercontent.com";
    }

    public async Task<(bool Launched, bool UserCancelledUac, string? Error)> DownloadAndApplyInPlaceAsync(
        UpdateInfo info,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.ZipUrl))
        {
            if (!string.IsNullOrWhiteSpace(info.InstallerUrl))
            {
                string? exe = await DownloadAndRunInstallerAsync(info.InstallerUrl, null, ct).ConfigureAwait(false);
                return exe != null ? (true, false, null) : (false, false, "Failed to download installer.");
            }
            return (false, false, "No update package URL found in release.");
        }

        if (!info.ZipUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !IsAllowedDownloadHost(info.ZipUrl))
            return (false, false, "Invalid update package URL.");

        string cleanVer = Normalize(info.LatestVersion);
        string zipPath = Path.Combine(Path.GetTempPath(), $"WinDvb-Update-{cleanVer}.zip");

        try
        {
            using var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(4) };
            dlClient.DefaultRequestHeaders.UserAgent.ParseAdd($"WinDvb/{WinDvb.Core.Server.WinDvbEngine.CurrentVersion}");
            using var resp = await dlClient.GetAsync(info.ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return (false, false, $"Download failed (HTTP {(int)resp.StatusCode}).");

            long total = resp.Content.Headers.ContentLength ?? info.ZipSizeBytes;
            progress?.Report(new UpdateProgress(0, "downloading", 0, total));

            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                byte[] buf = new byte[81920];
                long readTotal = 0;
                int read;
                int lastPct = -1;
                while ((read = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                    readTotal += read;
                    int pct = total > 0 ? (int)Math.Clamp(readTotal * 100L / total, 0, 100) : 0;
                    if (pct != lastPct || readTotal == total)
                    {
                        lastPct = pct;
                        progress?.Report(new UpdateProgress(pct, "downloading", readTotal, total));
                    }
                }
            }

            progress?.Report(new UpdateProgress(100, "verifying", total, total));
            if (!ValidateUpdateZip(zipPath))
            {
                try { File.Delete(zipPath); } catch { }
                return (false, false, "Downloaded update archive is invalid or incomplete.");
            }

            string targetDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
            string exePath = Path.Combine(targetDir, "WinDvb.exe");
            bool needsAdmin = !IsDirectoryWritable(targetDir);
            string scriptPath = Path.Combine(Path.GetTempPath(), "windvb_apply_update.ps1");

            string script = BuildUpdaterScript(
                Environment.ProcessId,
                zipPath,
                targetDir,
                exePath,
                cleanVer,
                needsAdmin,
                scriptPath);
            // Write UTF-8 WITH BOM so Windows PowerShell 5.1 preserves non-ASCII usernames & paths!
            await File.WriteAllTextAsync(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct).ConfigureAwait(false);

            progress?.Report(new UpdateProgress(100, "launching", total, total));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            if (needsAdmin)
                psi.Verb = "runas";

            Process.Start(psi);
            return (true, false, null);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, true, null);
        }
        catch (OperationCanceledException)
        {
            return (false, false, "Download cancelled.");
        }
        catch (Exception ex)
        {
            return (false, false, ex.Message);
        }
    }

    private static string BuildUpdaterScript(
        int parentPid,
        string zipPath,
        string targetDir,
        string exePath,
        string newVersion,
        bool needsAdmin,
        string scriptPath)
    {
        static string PsQuote(string v) => "'" + v.Replace("'", "''") + "'";
        string adminBool = needsAdmin ? "$true" : "$false";

        return $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            $parentPid = {{parentPid}}
            $zipPath = {{PsQuote(zipPath)}}
            $targetDir = {{PsQuote(targetDir)}}
            $exePath = {{PsQuote(exePath)}}
            $newVer = {{PsQuote(newVersion)}}
            $needsAdmin = {{adminBool}}
            $selfScript = {{PsQuote(scriptPath)}}

            try {
              # 1. Wait up to 10s for parent WinDvb process to close cleanly
              $waited = 0
              while ($waited -lt 40) {
                $p = Get-Process -Id $parentPid -ErrorAction SilentlyContinue
                if (-not $p) { break }
                Start-Sleep -Milliseconds 250
                $waited++
              }
              Get-Process -Name 'WinDvb' -ErrorAction SilentlyContinue | ForEach-Object {
                try {
                  if ($_.Path -and $_.Path.StartsWith($targetDir, [System.StringComparison]::OrdinalIgnoreCase)) {
                    $_.Kill()
                    $_.WaitForExit(1500) | Out-Null
                  }
                } catch {}
              }
              Start-Sleep -Milliseconds 300

              # 2. Transactional staged extraction + atomic swap with .bak rollback on locked files
              Add-Type -AssemblyName System.IO.Compression.FileSystem
              $logPath = Join-Path $env:TEMP 'windvb_update.log'
              $fullRoot = [System.IO.Path]::GetFullPath($targetDir).TrimEnd('\') + '\'
              $stageDir = Join-Path $targetDir '.update_stage'
              if (Test-Path $stageDir) { Remove-Item -Recurse -Force $stageDir -ErrorAction SilentlyContinue }
              New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
              $stageRoot = [System.IO.Path]::GetFullPath($stageDir).TrimEnd('\') + '\'
              $failedFiles = New-Object System.Collections.Generic.List[string]
              $stagedFiles = New-Object System.Collections.Generic.List[string]
              $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
              try {
                foreach ($entry in $archive.Entries) {
                  $rel = $entry.FullName.Replace('/', '\')
                  $stagePath = [System.IO.Path]::GetFullPath((Join-Path $stageRoot $rel))
                  if (-not $stagePath.StartsWith($stageRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
                    $failedFiles.Add("BLOCKED:$rel")
                    continue
                  }
                  if ($entry.FullName.EndsWith('/') -or $entry.FullName.EndsWith('\') -or [string]::IsNullOrEmpty($entry.Name)) {
                    if (-not (Test-Path $stagePath)) { New-Item -ItemType Directory -Force -Path $stagePath | Out-Null }
                    continue
                  }
                  $sd = Split-Path -Parent $stagePath
                  if ($sd -and -not (Test-Path $sd)) { New-Item -ItemType Directory -Force -Path $sd | Out-Null }
                  [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $stagePath, $true)
                  $stagedFiles.Add($rel)
                }
              } finally {
                $archive.Dispose()
              }

              $backups = New-Object System.Collections.Generic.List[object]
              if ($failedFiles.Count -eq 0) {
                foreach ($rel in $stagedFiles) {
                  $srcFile = Join-Path $stageRoot $rel
                  $destPath = [System.IO.Path]::GetFullPath((Join-Path $fullRoot $rel))
                  if (-not $destPath.StartsWith($fullRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
                    $failedFiles.Add("BLOCKED:$rel"); break
                  }
                  $dd = Split-Path -Parent $destPath
                  if ($dd -and -not (Test-Path $dd)) { New-Item -ItemType Directory -Force -Path $dd | Out-Null }
                  $bakPath = "$destPath.update_bak"
                  $hadOld = Test-Path $destPath
                  $swapped = $false
                  for ($attempt = 0; $attempt -lt 20; $attempt++) {
                    try {
                      if ($hadOld) {
                        if (Test-Path $bakPath) { Remove-Item -Force $bakPath -ErrorAction Stop }
                        Move-Item -Force -Path $destPath -Destination $bakPath -ErrorAction Stop
                      }
                      Move-Item -Force -Path $srcFile -Destination $destPath -ErrorAction Stop
                      $backups.Add([pscustomobject]@{ Dest = $destPath; Bak = $bakPath; HadOld = $hadOld })
                      $swapped = $true
                      break
                    } catch {
                      if ($hadOld -and -not (Test-Path $destPath) -and (Test-Path $bakPath)) {
                        try { Move-Item -Force -Path $bakPath -Destination $destPath -ErrorAction Stop } catch {}
                      }
                      Start-Sleep -Milliseconds 300
                    }
                  }
                  if (-not $swapped) {
                    $failedFiles.Add($rel)
                    Add-Content -Path $logPath -Value "$(Get-Date -Format o) FAILED: $destPath" -ErrorAction SilentlyContinue
                    break
                  }
                }
              }

              if ($failedFiles.Count -gt 0) {
                # Roll back every already-swapped file so the installation is never half-updated
                for ($i = $backups.Count - 1; $i -ge 0; $i--) {
                  $b = $backups[$i]
                  try {
                    if ($b.HadOld -and (Test-Path $b.Bak)) {
                      if (Test-Path $b.Dest) { Remove-Item -Force $b.Dest -ErrorAction Stop }
                      Move-Item -Force -Path $b.Bak -Destination $b.Dest -ErrorAction Stop
                    } elseif (-not $b.HadOld -and (Test-Path $b.Dest)) {
                      Remove-Item -Force $b.Dest -ErrorAction Stop
                    }
                  } catch {}
                }
              } else {
                foreach ($b in $backups) {
                  if (Test-Path $b.Bak) { Remove-Item -Force $b.Bak -ErrorAction SilentlyContinue }
                }
              }
              if (Test-Path $stageDir) { Remove-Item -Recurse -Force $stageDir -ErrorAction SilentlyContinue }

              # 3. Update Uninstall registry & clean up ZIP ONLY if every file extracted cleanly
              if ($failedFiles.Count -eq 0) {
                try {
                  $regPath = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDvb'
                  if (Test-Path $regPath) {
                    $instLoc = (Get-ItemProperty -Path $regPath -Name 'InstallLocation' -ErrorAction SilentlyContinue).InstallLocation
                    if ($instLoc -and $instLoc.TrimEnd('\').Equals($targetDir.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase)) {
                      Set-ItemProperty -Path $regPath -Name 'DisplayVersion' -Value $newVer -ErrorAction SilentlyContinue
                    }
                  }
                } catch {}
                if (Test-Path $zipPath) { Remove-Item -Force $zipPath -ErrorAction SilentlyContinue }
              }

              # 5. Relaunch updated WinDvb (non-elevated via explorer.exe when updater ran elevated)
              if (Test-Path $exePath) {
                if ($needsAdmin) {
                  Start-Process -FilePath 'explorer.exe' -ArgumentList ('"' + $exePath + '"')
                } else {
                  Start-Process -FilePath $exePath -WorkingDirectory $targetDir
                }
              }
            } finally {
              if (Test-Path $selfScript) { Remove-Item -Force $selfScript -ErrorAction SilentlyContinue }
            }
            """;
    }

    public async Task<string?> DownloadAndRunInstallerAsync(string installerUrl, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(installerUrl) || !installerUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !IsAllowedDownloadHost(installerUrl))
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

    public static bool IsNewerVersion(string candidate, string current)
    {
        if (Version.TryParse(Normalize(candidate), out var vCand) &&
            Version.TryParse(Normalize(current), out var vCur))
        {
            var nc = new Version(vCand.Major, Math.Max(0, vCand.Minor), Math.Max(0, vCand.Build), Math.Max(0, vCand.Revision));
            var ncur = new Version(vCur.Major, Math.Max(0, vCur.Minor), Math.Max(0, vCur.Build), Math.Max(0, vCur.Revision));
            return nc > ncur;
        }
        return false;
    }

    public static string Normalize(string v)
    {
        string s = v.Trim().TrimStart('v', 'V');
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        int dash = s.IndexOf('-');
        if (dash >= 0) s = s[..dash];
        return s;
    }

    public static (bool Passed, string Summary) RunSelfTest()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"windvb_upd_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            bool vNew = IsNewerVersion("4.1.4", "4.1.3");
            bool vSame = !IsNewerVersion("4.1.3", "4.1.3");
            bool vOld = !IsNewerVersion("4.1.2", "4.1.3");
            if (!vNew || !vSame || !vOld)
                return (false, $"Version compare failed: new={vNew}, same={vSame}, old={vOld}");

            var sampleInfo = new UpdateInfo { LatestVersion = "4.1.4", IsUpdateAvailable = true };
            bool p1 = ShouldShowUpdatePopup(sampleInfo, "");
            bool p2 = !ShouldShowUpdatePopup(sampleInfo, "4.1.4");
            bool p3 = ShouldShowUpdatePopup(new UpdateInfo { LatestVersion = "4.1.5", IsUpdateAvailable = true }, "4.1.4");
            if (!p1 || !p2 || !p3)
                return (false, $"Dismiss logic failed: empty={p1}, same={p2}, newer={p3}");

            string formatted = FormatReleaseNotesForUi("### Fixes\n- **Fast AGC** (`RadioEngine.cs`)\n- See [notes](https://example.com)\n### Downloads\n- file.exe");
            if (formatted.Contains("**") || formatted.Contains("file.exe") || !formatted.Contains("• Fast AGC"))
                return (false, $"Notes formatting failed: {formatted}");

            string validZip = Path.Combine(tmpDir, "valid.zip");
            using (var z = ZipFile.Open(validZip, ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("WinDvb.exe").Open()) s.WriteByte(0x4D);
                using (var s = z.CreateEntry("WinDvb.Core.dll").Open()) s.WriteByte(0x4D);
            }
            string invalidZip = Path.Combine(tmpDir, "invalid.zip");
            using (var z = ZipFile.Open(invalidZip, ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("readme.txt").Open()) s.WriteByte(0x41);
            }
            string slipZip = Path.Combine(tmpDir, "slip.zip");
            using (var z = ZipFile.Open(slipZip, ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("WinDvb.exe").Open()) s.WriteByte(0x4D);
                using (var s = z.CreateEntry("WinDvb.Core.dll").Open()) s.WriteByte(0x4D);
                using (var s = z.CreateEntry("../evil.dll").Open()) s.WriteByte(0x4D);
            }
            bool zOk = ValidateUpdateZip(validZip);
            bool zBad = !ValidateUpdateZip(invalidZip);
            bool zSlip = !ValidateUpdateZip(slipZip);
            if (!zOk || !zBad || !zSlip)
                return (false, $"ZIP validation failed: valid={zOk}, invalid={zBad}, slipBlocked={zSlip}");

            return (true, "VersionCmp=3/3, DismissLogic=3/3, NotesFormat=OK, ZipVerify+ZipSlip=3/3");
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }
}
