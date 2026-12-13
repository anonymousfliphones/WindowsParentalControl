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
    private static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan HeldMaxUptime = TimeSpan.FromHours(12);
    private static readonly string[] TimeSources =
        ["https://www.microsoft.com/", "https://www.cloudflare.com/", "https://www.google.com/"];

    private readonly object _lock = new();
    private readonly Serilog.ILogger _logger;
    // Short timeout: the check runs inside the monitor loop, and the internet may be off for hours
    // (e.g. a filter that blocks it overnight). Offline, the service just keeps its own clock.
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly ClockState _state;

    private DateTime _anchorUtc;
    private long _anchorTick;
    private TimeZoneInfo _zone;
    private string _seenZone;            // Windows time zone as last handled
    private TimeSpan _seenDrift;         // PC clock minus this clock, as last handled
    private long _nextOnlineTick;        // when to check internet time next
    private bool _justWoke;              // the first check after sleep doesn't count as tampering
    private bool _offline;               // last internet check failed: try just one source next time
    private bool _anchorFromInternet;    // this clock was last set from internet time (so it's accurate)
    private bool _verified;              // internet time has confirmed the clock since the service started
    private DateTime? _heldStartUtc;     // last trusted time before this start, if the PC clock moved forward meanwhile
    private long _heldStartTick;
    private long _nextSaveTick;

    public TrustedClock(Serilog.ILogger logger)
    {
        _logger = logger;
        _state = ClockStateFile.Load();
        _anchorUtc = DateTime.UtcNow;
        _anchorTick = Environment.TickCount64;

        // After a restart, never start earlier than the last trusted time: moving the PC clock back
        // while the PC was off doesn't work, even with no internet.
        if (_state.LastTrustedUtc is { } last && _anchorUtc < last)
        {
            _logger.Warning("PC clock {Pc:u} is earlier than the last trusted time {Last:u}; using the last trusted time",
                _anchorUtc, last);
            _anchorUtc = last;
            _seenDrift = DateTime.UtcNow - _anchorUtc;
        }

        // The PC clock moved forward while the service wasn't running (PC off, or restarted). That's
        // normal, but the clock could also have been set forward in the BIOS. Until internet time confirms
        // the clock, HeldNow also gives the time as if the PC had only just been switched off.
        if (_state.LastTrustedUtc is { } prev && _anchorUtc - prev >= Tolerance)
        {
            _heldStartUtc = prev;
            _heldStartTick = Environment.TickCount64;
        }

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

    // After a restart, until internet time confirms the clock (at most 12 hours): the last trusted
    // time plus the time since the service started, in the saved time zone. Restricted users are
    // limited by this time as well as by Now, so setting the clock forward while the PC is off
    // (e.g. in the BIOS, during hours with no internet) doesn't end a lockout or start a new day.
    public DateTime? HeldNow
    {
        get
        {
            lock (_lock)
            {
                if (_verified || _heldStartUtc is not { } start) return null;
                var elapsedMs = Environment.TickCount64 - _heldStartTick;
                if (elapsedMs > HeldMaxUptime.TotalMilliseconds) return null;
                return TimeZoneInfo.ConvertTimeFromUtc(start.AddMilliseconds(elapsedMs), _zone);
            }
        }
    }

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
                // Once set from internet time, this clock stays within seconds of real time, so an
                // "internet time" 2+ minutes away from it can't be real (e.g. a web filter's block page
                // stamped with the PC's own clock). Ignore it and treat this check as offline.
                if (internet is { } check && _anchorFromInternet && !wakeGrace
                    && (check - UtcNow).Duration() >= Tolerance)
                {
                    _logger.Warning("Internet time {Net:u} disagrees with the service clock {Own:u}; ignoring it", check, UtcNow);
                    internet = null;
                }

                if (internet is { } net)
                {
                    // Internet time always wins. A jump only counts if the PC clock is now wrong;
                    // if it now matches internet time, Windows just corrected it.
                    Reanchor(net);
                    _anchorFromInternet = true;
                    if (!_verified && _heldStartUtc is not null)
                        _logger.Information("Clock confirmed by internet time; the held clock is no longer used");
                    _verified = true;
                    _nextOnlineTick = Environment.TickCount64 + (long)OnlineInterval.TotalMilliseconds;
                    penalize &= (DateTime.UtcNow - net).Duration() >= Tolerance;
                }
                else
                {
                    _nextOnlineTick = Environment.TickCount64 + (long)OfflineRetry.TotalMilliseconds;
                    // Offline: keep this clock if a restricted user is on; otherwise accept the change.
                    if (jumped && !penalize)
                    {
                        Reanchor(DateTime.UtcNow);
                        _anchorFromInternet = false;
                    }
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
            var dayChanged = _state.Today != today;
            if (!dayChanged && Environment.TickCount64 < _nextSaveTick) return;
            _state.Today = today;
            _state.LastTrustedUtc = UtcNow;
            _nextSaveTick = Environment.TickCount64 + (long)SaveInterval.TotalMilliseconds;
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
        // While offline, try one source only, so the monitor loop isn't held up.
        foreach (var url in _offline ? TimeSources.Take(1) : TimeSources)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, url);
                request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                var sw = Stopwatch.StartNew();
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.Headers.Date is { } date)
                {
                    if (_offline) _logger.Information("Internet time available again");
                    _offline = false;
                    return date.UtcDateTime + sw.Elapsed / 2;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.Debug("Internet time from {Url} failed: {Message}", url, ex.Message);
            }
        }
        if (!_offline) _logger.Information("Internet time unavailable; using the service's own clock");
        _offline = true;
        return null;
    }

    private static TimeZoneInfo? LoadZone(string? serialized)
    {
        if (string.IsNullOrEmpty(serialized)) return null;
        try { return TimeZoneInfo.FromSerializedString(serialized); }
        catch { return null; }
    }
}
