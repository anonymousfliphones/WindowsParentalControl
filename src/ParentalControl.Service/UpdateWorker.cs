using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using ParentalControl.Core.Data;

namespace ParentalControl.Service;

// Auto-update from GitHub Releases. A few minutes after start and then every 6 hours, the service
// looks at the latest release. If it's newer than this version, it downloads ParentalControlSetup.exe
// into C:\ProgramData\ParentalControl\update (SYSTEM and Administrators only), checks that it is signed
// with the AFPDevs certificate (UpdateVerifier), and runs it silently. Settings and data are kept.
// It waits while a restricted user is using the PC (at most 24 hours), since the update briefly stops
// the service.
public sealed class UpdateWorker : BackgroundService
{
    private const string LatestReleaseUrl =
        "https://api.github.com/repos/anonymousfliphones/WindowsParentalControl/releases/latest";
    // One universal installer for every PC; it installs the build that fits (64-bit, 32-bit, ARM64).
    private const string AssetName = "ParentalControlSetup.exe";

    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan BusyRetry = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan MaxWaitForIdle = TimeSpan.FromHours(24);
    private static readonly TimeSpan FailedVersionBackoff = TimeSpan.FromHours(24);

    private static readonly string UpdateDir =
        Path.Combine(Path.GetDirectoryName(DatabaseManager.DatabasePath)!, "update");
    private static readonly string StateFile = Path.Combine(UpdateDir, "state.json");

    private readonly SessionTracker _sessions;
    private readonly Serilog.ILogger _logger;
    private readonly HttpClient _http;
    private DateTime? _waitingSinceUtc;

    public static Version CurrentVersion { get; } = Normalize(typeof(UpdateWorker).Assembly.GetName().Version ?? new Version(0, 0, 0));

    public UpdateWorker(SessionTracker sessions, Serilog.ILogger logger)
    {
        _sessions = sessions;
        _logger = logger;
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ParentalControl-Updater", CurrentVersion.ToString()));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.Information("Updater started; this is version {Version}", CurrentVersion);
        try { await Task.Delay(FirstCheckDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan next;
            try { next = await CheckAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.Information("Update check failed: {Message}", ex.Message);
                next = RetryInterval;
            }

            try { await Task.Delay(next, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task<TimeSpan> CheckAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            _logger.Information("Update check: GitHub answered {Status}", (int)response.StatusCode);
            return RetryInterval;
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var tag = json.RootElement.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsed))
        {
            _logger.Information("Update check: latest release tag {Tag} isn't a version", tag);
            return CheckInterval;
        }
        var latest = Normalize(parsed);
        if (latest <= CurrentVersion)
        {
            _waitingSinceUtc = null;
            CleanUpdateDir();
            return CheckInterval;
        }

        var state = LoadState();
        if (state.FailedVersion == latest.ToString() && DateTime.UtcNow - state.FailedAtUtc < FailedVersionBackoff)
            return CheckInterval;

        string? url = null;
        foreach (var asset in json.RootElement.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() == AssetName)
                url = asset.GetProperty("browser_download_url").GetString();
        }
        if (url is null)
        {
            _logger.Information("Update {Version}: release has no {Asset}", latest, AssetName);
            return CheckInterval;
        }

        // The update briefly stops the service, so wait until no restricted user is using the PC.
        var busy = _sessions.ActiveSessions.Values.Any(s => !s.Paused && UserRepository.GetBySid(s.UserSid) is { IsRestricted: true });
        _waitingSinceUtc ??= DateTime.UtcNow;
        if (busy && DateTime.UtcNow - _waitingSinceUtc < MaxWaitForIdle)
        {
            _logger.Information("Update {Version} available; waiting until no restricted user is using the PC", latest);
            return BusyRetry;
        }

        Directory.CreateDirectory(UpdateDir);
        var installer = Path.Combine(UpdateDir, AssetName);
        if (File.Exists(installer)) File.Delete(installer);

        _logger.Information("Downloading update {Version}", latest);
        await using (var download = await _http.GetStreamAsync(url, ct))
        await using (var file = File.Create(installer))
            await download.CopyToAsync(file, ct);

        if (!UpdateVerifier.IsTrustedInstaller(installer, out var why))
        {
            _logger.Error("Update {Version} rejected: {Reason}. It was deleted and won't be run", latest, why);
            File.Delete(installer);
            SaveState(new UpdateState { FailedVersion = latest.ToString(), FailedAtUtc = DateTime.UtcNow });
            return CheckInterval;
        }

        _logger.Information("Installing update {Version} ({Reason}); the service will restart", latest, why);
        // Remember the attempt: if the install fails, the same version isn't retried for 24 hours.
        SaveState(new UpdateState { FailedVersion = latest.ToString(), FailedAtUtc = DateTime.UtcNow });
        Process.Start(new ProcessStartInfo(installer,
            $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /LOG=\"{Path.Combine(UpdateDir, "install.log")}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = UpdateDir,
        });
        return CheckInterval;
    }

    private void CleanUpdateDir()
    {
        try
        {
            var installer = Path.Combine(UpdateDir, AssetName);
            if (File.Exists(installer)) File.Delete(installer);
        }
        catch { }
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    private sealed class UpdateState
    {
        public string? FailedVersion { get; set; }
        public DateTime FailedAtUtc { get; set; }
    }

    private static UpdateState LoadState()
    {
        try
        {
            if (File.Exists(StateFile))
                return JsonSerializer.Deserialize<UpdateState>(File.ReadAllText(StateFile)) ?? new();
        }
        catch { }
        return new();
    }

    private static void SaveState(UpdateState state)
    {
        try
        {
            Directory.CreateDirectory(UpdateDir);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(state));
        }
        catch { }
    }
}
