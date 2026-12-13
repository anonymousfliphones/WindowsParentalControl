using System.Diagnostics;
using ParentalControl.Core.Data;

namespace ParentalControl.Service;

// The service's own clock. Limits and lockout windows use it instead of the PC clock.
// - UTC time = a trusted starting point + Environment.TickCount64 (which the clock can't change),
//   corrected from internet time (the Date header of an HTTPS response).
// - Local time = that UTC time in the saved time zone, so daylight saving only switches at the
//   zone's real switch times; changing the time zone or the daylight saving setting has no effect.
// A clock or time zone change while a restricted user is signed in (and unlocked) locks that user
// for the rest of the day. A change made while only admins are signed in, or nobody, has no penalty.
public sealed class TrustedClock
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan OnlineInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan OfflineRetry = TimeSpan.FromMinutes(5);
    private static readonly string[] TimeSources =
        ["https://www.microsoft.com/", "https://www.cloudflare.com/", "https://www.google.com/"];

    private readonly object _lock = new();
    private readonly Serilog.ILogger _logger;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly ClockState _state;

    private DateTime _anchorUtc;
    private long _anchorTick;
    private TimeZoneInfo _zone;
    private string _seenZone;            // Windows time zone as last handled
    private TimeSpan _seenDrift;         // PC clock minus this clock, as last handled
    private long _nextOnlineTick;        // when to check internet time next
    private bool _justWoke;              // the first check after sleep doesn't count as tampering

    public TrustedClock(Serilog.ILogger logger)
    {
        _logger = logger;
        _state = ClockStateFile.Load();
        _anchorUtc = DateTime.UtcNow;
        _anchorTick = Environment.TickCount64;

        TimeZoneInfo.ClearCachedData();
        var local = TimeZoneInfo.Local;
        _seenZone = local.ToSerializedString();
        _zone = LoadZone(_state.Zone) ?? local;
        _state.Zone = _zone.ToSerializedString();
        SaveState();
        _logger.Information("Trusted clock started; saved time zone {Zone}", _zone.Id);
    }

    public DateTime UtcNow
    {
        get { lock (_lock) return _anchorUtc.AddMilliseconds(Environment.TickCount64 - _anchorTick); }
    }

    public DateTime Now
    {
        get { lock (_lock) return TimeZoneInfo.ConvertTimeFromUtc(UtcNow, _zone); }
    }

    public DateOnly Today => DateOnly.FromDateTime(Now);

    public bool IsTampered(string userSid, DateOnly today)
    {
        lock (_lock)
            return _state.TamperedDays.TryGetValue(userSid, out var day) && day == today.ToString("yyyy-MM-dd");
    }

    public void OnWake()
    {
        lock (_lock)
        {
            _justWoke = true;
            _nextOnlineTick = 0;
        }
    }

    // Called by the monitor loop. restrictedSids = restricted users with an unlocked session right now.
    public async Task CheckAsync(IReadOnlyCollection<string> restrictedSids, CancellationToken ct)
    {
        CheckTimeZone(restrictedSids);

        bool jumped, onlineDue, wakeGrace;
        lock (_lock)
        {
            jumped = (DateTime.UtcNow - UtcNow - _seenDrift).Duration() >= Tolerance;
            onlineDue = Environment.TickCount64 >= _nextOnlineTick;
            wakeGrace = _justWoke;
        }

        if (jumped || onlineDue)
        {
            var internet = await GetInternetUtcAsync(ct);
            var penalize = jumped && !wakeGrace && restrictedSids.Count > 0;

            lock (_lock)
            {
                if (internet is { } net)
                {
                    // Internet time always wins. A jump only counts if the PC clock is now wrong;
                    // if it now matches internet time, Windows just corrected it.
                    Reanchor(net);
                    _nextOnlineTick = Environment.TickCount64 + (long)OnlineInterval.TotalMilliseconds;
                    penalize &= (DateTime.UtcNow - net).Duration() >= Tolerance;
                }
                else
                {
                    _nextOnlineTick = Environment.TickCount64 + (long)OfflineRetry.TotalMilliseconds;
                    // Offline: keep this clock if a restricted user is on; otherwise accept the change.
                    if (jumped && !penalize) Reanchor(DateTime.UtcNow);
                }
                _seenDrift = DateTime.UtcNow - UtcNow;
                _justWoke = false;
            }

            if (penalize)
                Tamper(restrictedSids, $"PC clock changed to {DateTime.Now:yyyy-MM-dd h:mm tt}");
        }

        SaveTodayIfChanged();
    }

    private void CheckTimeZone(IReadOnlyCollection<string> restrictedSids)
    {
        TimeZoneInfo.ClearCachedData();
        var local = TimeZoneInfo.Local;
        var serialized = local.ToSerializedString();

        bool penalize;
        lock (_lock)
        {
            if (serialized == _seenZone) return;
            _seenZone = serialized;

            var utc = UtcNow;
            // Same zone, same offset and same daylight saving setting: e.g. a Windows update to the zone's rules.
            var sameZone = local.Id == _zone.Id
                           && local.GetUtcOffset(utc) == _zone.GetUtcOffset(utc)
                           && local.SupportsDaylightSavingTime == _zone.SupportsDaylightSavingTime;
            penalize = !sameZone && restrictedSids.Count > 0;
            if (!penalize)
            {
                _zone = local;
                _state.Zone = serialized;
                SaveState();
                _logger.Information("Time zone saved: {Zone}", local.Id);
            }
        }

        if (penalize)
            Tamper(restrictedSids, $"time zone changed to {local.Id} (daylight saving {(local.SupportsDaylightSavingTime ? "on" : "off")})");
    }

    private void Tamper(IReadOnlyCollection<string> restrictedSids, string what)
    {
        lock (_lock)
        {
            var today = Today.ToString("yyyy-MM-dd");
            foreach (var key in _state.TamperedDays.Where(kv => kv.Value != today).Select(kv => kv.Key).ToList())
                _state.TamperedDays.Remove(key);
            foreach (var sid in restrictedSids)
                _state.TamperedDays[sid] = today;
            SaveState();
        }
        _logger.Warning("Clock tampering caught ({What}); locking {Count} restricted user(s) for the rest of today",
            what, restrictedSids.Count);
    }

    private void Reanchor(DateTime utc)
    {
        _anchorUtc = utc;
        _anchorTick = Environment.TickCount64;
    }

    private void SaveTodayIfChanged()
    {
        lock (_lock)
        {
            var today = Today.ToString("yyyy-MM-dd");
            if (_state.Today == today) return;
            _state.Today = today;
            SaveState();
        }
    }

    private void SaveState()
    {
        try { ClockStateFile.Save(_state); }
        catch (Exception ex) { _logger.Error(ex, "Could not save clock state"); }
    }

    private async Task<DateTime?> GetInternetUtcAsync(CancellationToken ct)
    {
        foreach (var url in TimeSources)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, url);
                request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                var sw = Stopwatch.StartNew();
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.Headers.Date is { } date)
                    return date.UtcDateTime + sw.Elapsed / 2;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.Debug("Internet time from {Url} failed: {Message}", url, ex.Message);
            }
        }
        return null;
    }

    private static TimeZoneInfo? LoadZone(string? serialized)
    {
        if (string.IsNullOrEmpty(serialized)) return null;
        try { return TimeZoneInfo.FromSerializedString(serialized); }
        catch { return null; }
    }
}
