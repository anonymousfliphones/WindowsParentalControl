using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using ParentalControl.Core.Data;

namespace ParentalControl.Service;

// Updates from GitHub Releases, installed only when an admin says so.
// - A few minutes after start and then every 6 hours, the service looks at the latest release. If it's
//   newer, it downloads ParentalControlSetup.exe into C:\ProgramData\ParentalControl\update (SYSTEM and
//   Administrators only) and checks it is signed with the AFPDevs certificate (UpdateVerifier).
// - It never installs by itself. Admins who sign in get a small "update available" notice (once per
//   sign-in), and the Admin UI shows an "Update now" banner.
// - "Update now" sends UPDATE over the service pipe (accepted from admins only); the service checks the
//   signature again and runs the installer silently. Settings and data are kept.
public sealed class UpdateWorker : BackgroundService
{
    private const string LatestReleaseUrl =
        "https://api.github.com/repos/anonymousfliphones/WindowsParentalControl/releases/latest";
    // One universal installer for every PC; it installs the build that fits (64-bit, 32-bit, ARM64).
    private const string AssetName = "ParentalControlSetup.exe";

    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan NoticeTick = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RejectedVersionBackoff = TimeSpan.FromHours(24);

    private static readonly string StateFile = Path.Combine(UpdateInfoFile.Directory, "state.json");
    private static string InstallerPath => Path.Combine(UpdateInfoFile.Directory, AssetName);

    private readonly SessionTracker _sessions;
    private readonly Serilog.ILogger _logger;
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private readonly Dictionary<int, string> _noticeShown = new();   // session -> version it was told about
    private Version? _ready;                                         // downloaded + verified, waiting for an admin
    private long _nextCheckTick;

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
        RestoreReadyUpdate();
        _nextCheckTick = Environment.TickCount64 + (long)FirstCheckDelay.TotalMilliseconds;

        while (!stoppingToken.IsCancellationRequested)
        {
            if (Environment.TickCount64 >= _nextCheckTick)
            {
                TimeSpan next;
                try { next = await CheckAsync(stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    _logger.Information("Update check failed: {Message}", ex.Message);
                    next = RetryInterval;
                }
                _nextCheckTick = Environment.TickCount64 + (long)next.TotalMilliseconds;
            }

            try { NotifyAdmins(); }
            catch (Exception ex) { _logger.Error(ex, "Could not show the update notice"); }

            try { await Task.Delay(NoticeTick, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    // Called from the pipe (UPDATE), only for admins. Returns "OK" or "FAIL <message>".
    public string RequestInstall()
    {
        Version? version;
        lock (_lock) version = _ready;
        if (version is null)
            return "FAIL There is no update waiting.";

        if (!File.Exists(InstallerPath))
        {
            ClearReady();
            _nextCheckTick = 0;
            return "FAIL The update file is missing. It will be downloaded again.";
        }

        // Check again right before running it.
        if (!UpdateVerifier.IsTrustedInstaller(InstallerPath, out var why))
        {
            _logger.Error("Update {Version} rejected at install: {Reason}", version, why);
            TryDelete(InstallerPath);
            ClearReady();
            return "FAIL The update failed its signature check and was deleted.";
        }

        _logger.Information("An admin asked to install update {Version} ({Reason}); the service will restart", version, why);
        Process.Start(new ProcessStartInfo(InstallerPath,
            $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /LOG=\"{Path.Combine(UpdateInfoFile.Directory, "install.log")}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = UpdateInfoFile.Directory,
        });
        return "OK";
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
            ClearReady();
            TryDelete(InstallerPath);
            return CheckInterval;
        }

        lock (_lock)
        {
            if (_ready == latest && File.Exists(InstallerPath)) return CheckInterval;   // already waiting
        }

        var state = LoadState();
        if (state.RejectedVersion == latest.ToString() && DateTime.UtcNow - state.RejectedAtUtc < RejectedVersionBackoff)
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

        Directory.CreateDirectory(UpdateInfoFile.Directory);
        TryDelete(InstallerPath);
        _logger.Information("Downloading update {Version}", latest);
        await using (var download = await _http.GetStreamAsync(url, ct))
        await using (var file = File.Create(InstallerPath))
            await download.CopyToAsync(file, ct);

        if (!UpdateVerifier.IsTrustedInstaller(InstallerPath, out var why))
        {
            _logger.Error("Update {Version} rejected: {Reason}. It was deleted and won't be run", latest, why);
            TryDelete(InstallerPath);
            SaveState(new UpdateState { RejectedVersion = latest.ToString(), RejectedAtUtc = DateTime.UtcNow });
            return CheckInterval;
        }

        lock (_lock) _ready = latest;
        UpdateInfoFile.Save(latest.ToString());
        _logger.Information("Update {Version} downloaded ({Reason}); waiting for an admin to install it", latest, why);
        return CheckInterval;
    }

    // Shows the notice once per sign-in to each admin with an unlocked session.
    private void NotifyAdmins()
    {
        Version? version;
        lock (_lock) version = _ready;
        var active = _sessions.ActiveSessions;

        foreach (var gone in _noticeShown.Keys.Where(id => !active.ContainsKey(id)).ToList())
            _noticeShown.Remove(gone);   // signed out: tell them again next time
        if (version is null) return;

        var versionText = version.ToString();
        foreach (var (sessionId, session) in active)
        {
            if (session.Paused) continue;
            if (_noticeShown.TryGetValue(sessionId, out var shown) && shown == versionText) continue;
            _noticeShown[sessionId] = versionText;   // also for non-admins, so they aren't looked up every minute

            if (!LocalAdmins.IsAdmin(session.UserSid)) continue;
            UserSessionLauncher.LaunchUpdateNotice(sessionId, versionText, _logger);
        }
    }

    // After a restart: an update that was downloaded and verified earlier is still waiting.
    private void RestoreReadyUpdate()
    {
        if (UpdateInfoFile.ReadyVersion() is not { } text || !Version.TryParse(text, out var parsed)) return;
        var version = Normalize(parsed);
        if (version > CurrentVersion && File.Exists(InstallerPath) && UpdateVerifier.IsTrustedInstaller(InstallerPath, out _))
        {
            lock (_lock) _ready = version;
            _logger.Information("Update {Version} is waiting for an admin to install it", version);
        }
        else
        {
            ClearReady();
            TryDelete(InstallerPath);
        }
    }

    private void ClearReady()
    {
        lock (_lock) _ready = null;
        UpdateInfoFile.Clear();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    private sealed class UpdateState
    {
        public string? RejectedVersion { get; set; }
        public DateTime RejectedAtUtc { get; set; }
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
            Directory.CreateDirectory(UpdateInfoFile.Directory);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(state));
        }
        catch { }
    }
}
