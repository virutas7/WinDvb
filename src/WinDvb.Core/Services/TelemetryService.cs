using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WinDvb.Core.Services;

/// <summary>
/// Offline-first, strictly opt-in anonymous RF diagnostic & crash telemetry service.
/// Never collects PII, usernames, hostnames, IP addresses, or video/audio content.
/// Queues JSONL events locally and flushes silently in the background when enabled and online.
/// </summary>
public sealed partial class TelemetryService : IDisposable
{
    private const int MaxQueueLines = 500;
    private const long MaxQueueBytes = 2 * 1024 * 1024;
    private const int MaxBatchPerFlush = 10;

    private readonly AppSettings _settings;
    private readonly string _appVersion;
    private readonly string _queuePath;
    private readonly object _fileLock = new();
    private readonly HttpClient _http;
    private readonly Timer _flushTimer;
    private readonly CancellationTokenSource _disposeCts = new();
    private int _flushing;
    private volatile bool _disposed;
    private string _lastSig = "";
    private DateTime _lastSigUtc = DateTime.MinValue;

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\/\r\n""]+", RegexOptions.IgnoreCase)]
    private static partial Regex WinUserPathRegex();

    public TelemetryService(AppSettings settings, string appVersion = "4.4.0")
    {
        _settings = settings;
        _appVersion = appVersion;
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinDvb");
        Directory.CreateDirectory(dir);
        _queuePath = Path.Combine(dir, "telemetry_queue.jsonl");

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"WinDvb/{appVersion}");

        _flushTimer = new Timer(_ => _ = FlushAsync(), null, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(60));
    }

    public string GetQueuePath() => _queuePath;

    public int GetPendingCount()
    {
        lock (_fileLock)
        {
            try
            {
                if (!File.Exists(_queuePath)) return 0;
                return File.ReadLines(_queuePath).Count(l => !string.IsNullOrWhiteSpace(l));
            }
            catch { return 0; }
        }
    }

    public void RecordSessionStart()
    {
        Enqueue("session_start", new
        {
            osDesc = Sanitize(RuntimeInformation.OSDescription),
            osArch = RuntimeInformation.OSArchitecture.ToString(),
            dotnet = RuntimeInformation.FrameworkDescription,
            uiCulture = CultureInfo.CurrentUICulture.Name,
            appLang = _settings.Language,
            defaultRegion = _settings.DefaultRegion
        });
    }

    public void RecordDeviceOpen(bool success, string driverFamily, ushort vid, ushort pid, bool isBlogV4, bool isExperimental, string? error = null, string? tunerModel = null)
    {
        Enqueue("device_open", new
        {
            success,
            driverFamily,
            vidPid = $"{vid:X4}:{pid:X4}",
            tunerModel = string.IsNullOrWhiteSpace(tunerModel) ? null : Sanitize(tunerModel, 80),
            isBlogV4,
            isExperimental,
            error = error != null ? Sanitize(error) : null
        });
    }

    public void RecordTuneSample(
        long freqHz, int bwHz, string deliverySystem,
        bool isBlogV4, int vgaCode, bool notchEnabled,
        bool pllLocked, int fsmStage, bool hasLock,
        double snrDb, int ber, int dagc, int ifAgc,
        string constellation, string fftMode, string codeRate,
        int servicesFound, string? error = null)
    {
        Enqueue("tune_sample", new
        {
            freqMhz = Math.Round(freqHz / 1_000_000.0, 2),
            bwMhz = bwHz / 1_000_000,
            deliverySystem,
            isBlogV4,
            vgaCode,
            notchEnabled,
            pllLocked,
            fsmStage,
            hasLock,
            snrDb = Math.Round(snrDb, 1),
            ber,
            dagc,
            ifAgc,
            constellation,
            fftMode,
            codeRate,
            servicesFound,
            error = error != null ? Sanitize(error) : null
        });
    }

    public void RecordScanSummary(string region, int scannedCount, int lockedMuxes, int channelsFound, long durationMs, bool cancelled = false)
    {
        Enqueue("scan_summary", new
        {
            region,
            scannedCount,
            lockedMuxes,
            channelsFound,
            durationMs,
            cancelled
        });
    }

    public void RecordInstallReport(
        string installedAtUtc, string installerVersion, long installDurationMs,
        bool winUsbReady, int tunersDetected, bool success, string? error = null)
    {
        Enqueue("install_complete", new
        {
            installedAtUtc,
            installerVersion,
            installDurationMs,
            winUsbReady,
            tunersDetected,
            success,
            error = error != null ? Sanitize(error) : null
        });
    }

    public void RecordStartupPerf(long uiReadyMs, long libVlcReadyMs, long usbScanMs, long totalReadyMs, bool hwDecoding)
    {
        Enqueue("startup_perf", new
        {
            uiReadyMs,
            libVlcReadyMs,
            usbScanMs,
            totalReadyMs,
            hwDecoding
        });
    }

    public void CheckAndIngestPendingInstallMeta()
    {
        if (!_settings.TelemetryEnabled) return;
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinDvb", "install_meta.json"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinDvb", "install_meta.json")
        ];
        foreach (string metaPath in candidates)
        {
            if (!File.Exists(metaPath)) continue;
            string claimPath = metaPath + $".{Environment.ProcessId}.tmp";
            try
            {
                File.Move(metaPath, claimPath);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                // Non-admin user cannot move ProgramData\install_meta.json; skip cleanly without crashing startup
                continue;
            }
            try
            {
                string json = File.ReadAllText(claimPath);
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                RecordInstallReport(
                    r.TryGetProperty("installedAtUtc", out var a) ? (a.GetString() ?? "") : DateTimeOffset.UtcNow.ToString("O"),
                    r.TryGetProperty("installerVersion", out var v) ? (v.GetString() ?? "") : "",
                    r.TryGetProperty("installDurationMs", out var d) ? d.GetInt64() : 0,
                    r.TryGetProperty("winUsbReady", out var w) && w.GetBoolean(),
                    r.TryGetProperty("tunersDetected", out var t) ? t.GetInt32() : 0,
                    !r.TryGetProperty("success", out var s) || s.GetBoolean(),
                    r.TryGetProperty("error", out var e) ? e.GetString() : null);
            }
            catch { }
            finally
            {
                try { File.Delete(claimPath); } catch { }
            }
        }
    }

    public void RecordPlaybackProof(
        long freqHz, int serviceId, bool playing,
        int width, int height,
        int decodedVideo, int displayedPictures, int lostPictures,
        int decodedAudio, float demuxBitrate, string driverFamily = "RTL2832")
    {
        Enqueue("playback_proof", new
        {
            freqMhz = Math.Round(freqHz / 1_000_000.0, 2),
            serviceId,
            playing,
            driverFamily,
            width,
            height,
            decodedVideo,
            displayedPictures,
            lostPictures,
            decodedAudio,
            demuxBitrateKbps = Math.Round(demuxBitrate * 8000.0, 1)
        });
    }

    public void RecordFmScan(double startMhz, double endMhz, int stationsFound, double durationSec, object stations)
    {
        Enqueue("fm_scan", new
        {
            startMhz,
            endMhz,
            stationsFound,
            durationSec = Math.Round(durationSec, 1),
            stations
        });
    }

    public void RecordFmRds(
        long freqHz, double snrDb, double dbfs, double clipPct, double gainDb,
        bool stereoPilot, bool rdsSynced, string piHex, string psName, string pty,
        string radioText, double rdsQualityPct, long rdsGroups, string? issue = null,
        string driverFamily = "RTL2832", double audioRmsDbfs = -90)
    {
        Enqueue("fm_rds", new
        {
            freqMhz = Math.Round(freqHz / 1_000_000.0, 2),
            driverFamily,
            snrDb = Math.Round(snrDb, 1),
            dbfs = Math.Round(dbfs, 1),
            audioRmsDbfs = Math.Round(audioRmsDbfs, 1),
            clipPct = Math.Round(clipPct, 2),
            gainDb = Math.Round(gainDb, 1),
            stereoPilot,
            rdsSynced,
            piHex,
            psName = Sanitize(psName, 16),
            pty = Sanitize(pty, 32),
            radioText = Sanitize(radioText, 64),
            rdsQualityPct = Math.Round(rdsQualityPct, 0),
            rdsGroups,
            issue = issue == null ? null : Sanitize(issue, 120)
        });
    }

    public void RecordAnalogTune(
        string mode, string driverFamily, long freqHz, string standard, string input,
        int width, int height, double fps, bool hsyncLock, bool vsyncLock, bool colorLock,
        int agcAgain, int chromaMag, int noise, int adcEnv, double audioRmsDbfs, string? issue = null)
    {
        Enqueue("analog_tune", new
        {
            mode,
            driverFamily,
            freqMhz = Math.Round(freqHz / 1_000_000.0, 2),
            standard,
            input,
            width,
            height,
            fps = Math.Round(fps, 1),
            hsyncLock,
            vsyncLock,
            colorLock,
            agcAgain,
            chromaMag,
            noise,
            adcEnv,
            audioRmsDbfs = Math.Round(audioRmsDbfs, 1),
            issue = issue == null ? null : Sanitize(issue, 120)
        });
    }

    public void RecordAnalogScan(string mode, string standard, int stepsScanned, int carriersFound, double durationSec)
    {
        Enqueue("analog_scan", new
        {
            mode,
            standard,
            stepsScanned,
            carriersFound,
            durationSec = Math.Round(durationSec, 1)
        });
    }

    public void RecordDabScan(int channelsScanned, int servicesFound, double durationSec, object services)
    {
        Enqueue("dab_scan", new
        {
            channelsScanned,
            servicesFound,
            durationSec = Math.Round(durationSec, 1),
            services
        });
    }

    public void RecordDabTune(
        string channel, long freqHz, double nullSnrDb, double dbfs, double freqOffsetHz,
        bool timeSync, bool ficSync, string ensembleLabel, string ensembleIdHex,
        int crcPass, int crcFail, int liveServicesCount, string? issue = null)
    {
        Enqueue("dab_tune", new
        {
            channel,
            freqMhz = Math.Round(freqHz / 1_000_000.0, 3),
            nullSnrDb = Math.Round(nullSnrDb, 1),
            dbfs = Math.Round(dbfs, 1),
            freqOffsetHz = Math.Round(freqOffsetHz, 1),
            timeSync,
            ficSync,
            ensembleLabel = Sanitize(ensembleLabel, 24),
            ensembleIdHex,
            crcPass,
            crcFail,
            liveServicesCount,
            issue = issue == null ? null : Sanitize(issue, 120)
        });
    }

    public void RecordIsdbtScan(int channelsScanned, int channelsFound, double durationSec, object channels)
    {
        Enqueue("isdbt_scan", new
        {
            channelsScanned,
            channelsFound,
            durationSec = Math.Round(durationSec, 1),
            channels
        });
    }

    public void RecordIsdbtTune(
        int channel, long freqHz, double snrDb, double dbfs, double freqOffsetHz,
        bool ofdmSync, bool tmccLocked, string guardInterval, string modulation, string codeRate,
        int tmccFrames, string? issue = null)
    {
        Enqueue("isdbt_tune", new
        {
            channel,
            freqMhz = Math.Round(freqHz / 1_000_000.0, 3),
            snrDb = Math.Round(snrDb, 1),
            dbfs = Math.Round(dbfs, 1),
            freqOffsetHz = Math.Round(freqOffsetHz, 1),
            ofdmSync,
            tmccLocked,
            guardInterval,
            modulation,
            codeRate,
            tmccFrames,
            issue = issue == null ? null : Sanitize(issue, 120)
        });
    }

    public void RecordError(string context, Exception ex)
    {
        Enqueue("error", new
        {
            context = Sanitize(context),
            exceptionType = ex.GetType().FullName,
            message = Sanitize(ex.Message),
            stackTrace = Sanitize(ex.StackTrace ?? "", 1600)
        });
    }

    public static string Sanitize(string input, int maxLen = 512)
    {
        if (string.IsNullOrEmpty(input)) return "";
        string scrubbed = WinUserPathRegex().Replace(input, @"C:\Users\<user>");
        return scrubbed.Length > maxLen ? scrubbed[..maxLen] : scrubbed;
    }

    public static bool ShouldSuppressDuplicate(string sig, ref string lastSig, ref DateTime lastUtc, DateTime nowUtc, double windowSeconds = 3.0)
    {
        if (sig == lastSig && (nowUtc - lastUtc).TotalSeconds < windowSeconds)
            return true;
        lastSig = sig;
        lastUtc = nowUtc;
        return false;
    }

    public static bool IsPermanentClientRejection(int statusCode) =>
        statusCode is >= 400 and < 500 and not 429;

    public static (bool Passed, string Summary) RunSelfTest()
    {
        string scrubbed = Sanitize(@"C:\Users\alice\AppData\WinDvb\err.log");
        bool sanitizeOk = scrubbed == @"C:\Users\<user>\AppData\WinDvb\err.log";

        string lastSig = "";
        DateTime lastUtc = DateTime.MinValue;
        DateTime t0 = new(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc);
        bool firstPasses = !ShouldSuppressDuplicate("tune_sample|{\"freq\":474}", ref lastSig, ref lastUtc, t0);
        bool dupSuppressed = ShouldSuppressDuplicate("tune_sample|{\"freq\":474}", ref lastSig, ref lastUtc, t0.AddSeconds(1.5));
        bool diffPasses = !ShouldSuppressDuplicate("tune_sample|{\"freq\":482}", ref lastSig, ref lastUtc, t0.AddSeconds(2.0));
        bool afterWindowPasses = !ShouldSuppressDuplicate("tune_sample|{\"freq\":482}", ref lastSig, ref lastUtc, t0.AddSeconds(6.0));
        bool poisonOk = IsPermanentClientRejection(413) && IsPermanentClientRejection(400) && !IsPermanentClientRejection(429) && !IsPermanentClientRejection(502);

        bool ok = sanitizeOk && firstPasses && dupSuppressed && diffPasses && afterWindowPasses && poisonOk;
        return (ok, $"sanitize={sanitizeOk}, dedup1.5s={dupSuppressed}, diff={diffPasses}, expire6s={afterWindowPasses}, drop4xx={poisonOk}");
    }

    private void Enqueue(string eventType, object data)
    {
        if (!_settings.TelemetryEnabled) return;
        try
        {
            string dataJson = JsonSerializer.Serialize(data);
            string sig = $"{eventType}|{dataJson}";
            string line;
            lock (_fileLock)
            {
                if (ShouldSuppressDuplicate(sig, ref _lastSig, ref _lastSigUtc, DateTime.UtcNow))
                    return;

                var envelope = new
                {
                    schema = 1,
                    type = eventType,
                    ts = DateTimeOffset.UtcNow.ToString("O"),
                    appVersion = _appVersion,
                    installId = _settings.AnonymousInstallId,
                    data
                };
                line = JsonSerializer.Serialize(envelope);

                File.AppendAllText(_queuePath, line + Environment.NewLine, Encoding.UTF8);
                var fi = new FileInfo(_queuePath);
                if (fi.Exists && fi.Length > MaxQueueBytes)
                {
                    var trimmed = File.ReadAllLines(_queuePath).Where(l => !string.IsNullOrWhiteSpace(l)).TakeLast(200).ToList();
                    File.WriteAllLines(_queuePath, trimmed, Encoding.UTF8);
                }
            }
        }
        catch { }
    }

    public async Task FlushAsync(CancellationToken ct = default)
    {
        if (_disposed || !_settings.TelemetryEnabled) return;
        string endpoint = _settings.TelemetryEndpoint;
        if (string.IsNullOrWhiteSpace(endpoint) || !endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return;

        if (Interlocked.CompareExchange(ref _flushing, 1, 0) != 0) return;
        var removedLines = new HashSet<string>(StringComparer.Ordinal);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _disposeCts.Token);
        try
        {
            List<string> lines;
            lock (_fileLock)
            {
                if (!File.Exists(_queuePath)) return;
                lines = File.ReadAllLines(_queuePath).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
                if (lines.Count == 0) return;
            }

            int attempted = 0;
            for (int i = 0; i < lines.Count && attempted < MaxBatchPerFlush && !linkedCts.IsCancellationRequested; i++)
            {
                using var content = new StringContent(lines[i], Encoding.UTF8, "application/json");
                using var resp = await _http.PostAsync(endpoint, content, linkedCts.Token).ConfigureAwait(false);
                int code = (int)resp.StatusCode;
                if (resp.IsSuccessStatusCode)
                {
                    removedLines.Add(lines[i]);
                    attempted++;
                }
                else if (IsPermanentClientRejection(code))
                {
                    // Drop permanent 4xx poison-pill (e.g. HTTP 413/400) so it never wedges the queue forever
                    removedLines.Add(lines[i]);
                    attempted++;
                }
                else
                {
                    break;
                }
            }
        }
        catch
        {
            // Stay silent when offline or endpoint is unavailable
        }
        finally
        {
            if (removedLines.Count > 0)
            {
                try
                {
                    lock (_fileLock)
                    {
                        var remaining = File.Exists(_queuePath)
                            ? File.ReadAllLines(_queuePath).Where(l => !string.IsNullOrWhiteSpace(l) && !removedLines.Contains(l)).ToList()
                            : new List<string>();
                        string tmp = _queuePath + $".{Guid.NewGuid():N}.tmp";
                        File.WriteAllLines(tmp, remaining, Encoding.UTF8);
                        File.Move(tmp, _queuePath, overwrite: true);
                    }
                }
                catch { }
            }
            Interlocked.Exchange(ref _flushing, 0);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _flushTimer.Dispose();
        try { _disposeCts.Cancel(); } catch { }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref _flushing) != 0 && sw.ElapsedMilliseconds < 400)
            Thread.Sleep(15);
        _disposeCts.Dispose();
        _http.Dispose();
    }
}
