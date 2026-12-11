using System.Collections.Concurrent;
using ParentalControl.Core.Data;
using ParentalControl.Core.Platform;

namespace ParentalControl.Service;

public sealed record ActiveSession(int SessionId, string UserSid, string Username, DateTime LastTick, bool Paused = false);

public sealed class SessionTracker
{
    private readonly ConcurrentDictionary<int, ActiveSession> _activeSessions = new();
    private volatile bool _isAwake = true;
    private readonly Serilog.ILogger _logger;

    public SessionTracker(Serilog.ILogger logger) { _logger = logger; }

    public bool IsAwake => _isAwake;
    public IReadOnlyDictionary<int, ActiveSession> ActiveSessions => _activeSessions;

    public void Initialize()
    {
        foreach (var (sessionId, username, sid) in SessionManager.GetActiveSessions())
        {
            if (sid is null) continue;
            if (UserRepository.GetBySid(sid) is null) UserRepository.Upsert(sid, username, false);
            _activeSessions.TryAdd(sessionId, new ActiveSession(sessionId, sid, username, DateTime.Now));
            _logger.Information("Recovered session: {Username} on {SessionId}", username, sessionId);
        }
    }

    public void OnUserLogon(int sessionId)
    {
        var username = SessionManager.GetSessionUsername(sessionId);
        var sid = SessionManager.GetSessionUserSid(sessionId);
        if (username is null || sid is null) { _logger.Warning("Could not resolve user for session {SessionId}", sessionId); return; }

        if (UserRepository.GetBySid(sid) is null) UserRepository.Upsert(sid, username, false);
        _activeSessions[sessionId] = new ActiveSession(sessionId, sid, username, DateTime.Now);
        _logger.Information("User logged in: {Username}", username);
    }

    public void OnUserLogoff(int sessionId)
    {
        if (_activeSessions.TryRemove(sessionId, out var session))
        {
            if (!session.Paused) FlushSessionTime(session);
            _logger.Information("User logged off: {Username}", session.Username);
        }
    }

    // Locked or disconnected: stop counting time until the session is unlocked.
    public void OnSessionPaused(int sessionId)
    {
        if (_activeSessions.TryGetValue(sessionId, out var session) && !session.Paused)
        {
            FlushSessionTime(session);
            _activeSessions[sessionId] = session with { Paused = true, LastTick = DateTime.Now };
            _logger.Information("Session paused (locked): {Username}", session.Username);
        }
    }

    public void OnSessionResumed(int sessionId)
    {
        if (_activeSessions.TryGetValue(sessionId, out var session))
        {
            _activeSessions[sessionId] = session with { Paused = false, LastTick = DateTime.Now };
            _logger.Information("Session resumed (unlocked): {Username}", session.Username);
        }
        else
        {
            OnUserLogon(sessionId);
        }
    }

    public void OnSleep()
    {
        _isAwake = false;
        _logger.Information("System entering sleep");
        var now = DateTime.Now;
        foreach (var (sessionId, session) in _activeSessions)
        {
            if (!session.Paused) FlushSessionTime(session);
            _activeSessions[sessionId] = session with { LastTick = now };
        }
    }

    public void OnWake()
    {
        _isAwake = true;
        _logger.Information("System resuming from sleep");
        var now = DateTime.Now;
        foreach (var (sessionId, session) in _activeSessions)
            _activeSessions[sessionId] = session with { LastTick = now };
    }

    public void TickAllSessions()
    {
        var now = DateTime.Now;
        foreach (var (sessionId, session) in _activeSessions)
        {
            if (session.Paused) continue;

            if (now < session.LastTick)
            {
                _logger.Warning("Clock moved backwards for {Username}: {LastTick} -> {Now}", session.Username, session.LastTick, now);
                var clockUser = UserRepository.GetBySid(session.UserSid);
                var clockLimit = clockUser is { IsRestricted: true } ? LimitRepository.GetByUserId(clockUser.Id) : null;
                if (clockUser is not null && clockLimit is not null)
                {
                    // Rolling the clock back is treated as tampering: today's allowance is used up.
                    UsageRepository.SetMinutes(clockUser.Id, DateOnly.FromDateTime(now), clockLimit.DailyMinutes);
                }
                _activeSessions[sessionId] = session with { LastTick = now };
                continue;
            }

            var elapsed = (int)(now - session.LastTick).TotalMinutes;
            if (elapsed < 1) continue;

            // A gap over 2 minutes means an undetected sleep/hibernate; count it as 1 minute.
            if (elapsed > 2) elapsed = 1;

            var user = UserRepository.GetBySid(session.UserSid);
            if (user is not null)
                UsageRepository.AddMinutes(user.Id, DateOnly.FromDateTime(now), elapsed);

            // Advance by whole minutes only, so partial minutes carry over to the next tick.
            _activeSessions[sessionId] = session with { LastTick = session.LastTick.AddMinutes((int)(now - session.LastTick).TotalMinutes) };
        }
    }

    private static void FlushSessionTime(ActiveSession session)
    {
        var now = DateTime.Now;
        if (now < session.LastTick) return;
        var elapsed = (int)(now - session.LastTick).TotalMinutes;
        if (elapsed < 1) return;
        if (elapsed > 2) elapsed = 1;

        var user = UserRepository.GetBySid(session.UserSid);
        if (user is not null)
            UsageRepository.AddMinutes(user.Id, DateOnly.FromDateTime(now), elapsed);
    }
}
