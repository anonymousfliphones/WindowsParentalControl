using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;

namespace ParentalControl.Service;

public sealed class UsageMonitorWorker : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(5);
    private const int FirstGraceSeconds = 120;
    // Shorter countdown after a lock, so unlocking again doesn't earn another 2 free minutes.
    private const int RepeatGraceSeconds = 30;

    private readonly SessionTracker _sessionTracker;
    private readonly EnforcementState _state;
    private readonly TrustedClock _clock;
    private readonly Serilog.ILogger _logger;
    private DateOnly _lastCleanupDate = DateOnly.MinValue;

    public UsageMonitorWorker(SessionTracker sessionTracker, EnforcementState state, TrustedClock clock, Serilog.ILogger logger)
    {
        _sessionTracker = sessionTracker;
        _state = state;
        _clock = clock;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.Information("Usage monitor worker started");

        while (!stoppingToken.IsCancellationRequested)
        {
            if (_sessionTracker.IsAwake)
            {
                try { await _clock.CheckAsync(RestrictedUnlockedSids(), stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex) { _logger.Error(ex, "Error during clock check"); }

                try { ProcessTick(); }
                catch (Exception ex) { _logger.Error(ex, "Error during tick"); }
            }
            await _state.WaitForCheckAsync(TickInterval, stoppingToken);
        }
    }

    // Restricted users with an unlocked session: a clock change now counts as tampering for them.
    private List<string> RestrictedUnlockedSids() =>
        _sessionTracker.ActiveSessions.Values
            .Where(s => !s.Paused && UserRepository.GetBySid(s.UserSid) is { IsRestricted: true })
            .Select(s => s.UserSid)
            .Distinct()
            .ToList();

    private void ProcessTick()
    {
        // Date and time come from the service clock, not the PC clock (see TrustedClock).
        var today = _clock.Today;
        // Until internet time confirms the clock after a restart, limits also apply at the held time.
        var held = _clock.HeldNow;
        DateOnly? heldDay = held is { } h ? DateOnly.FromDateTime(h) : null;
        TimeOnly? heldTime = held is { } t ? TimeOnly.FromDateTime(t) : null;

        // Keep the held day's usage too, while it's still being checked.
        var keepFrom = heldDay is { } hd && hd < today ? hd : today;
        if (keepFrom > _lastCleanupDate)
        {
            UsageRepository.DeleteBefore(keepFrom);
            _lastCleanupDate = keepFrom;
        }

        _sessionTracker.TickAllSessions();

        var now = TimeOnly.FromDateTime(_clock.Now);

        foreach (var (sessionId, session) in _sessionTracker.ActiveSessions.ToArray())
        {
            if (session.Paused) continue;

            var user = UserRepository.GetBySid(session.UserSid);
            var reason = user is { IsRestricted: true } ? GetReason(user.Id, session.UserSid, today, now, heldDay, heldTime) : null;

            if (reason is null)
            {
                _state.ClearPrompt(sessionId);
                _state.ClearCountdown(session.UserSid);
                continue;
            }

            if (_state.HasGrant(session.UserSid))
            {
                _state.ClearPrompt(sessionId);
                continue;
            }

            var prompt = _state.GetPrompt(sessionId);
            if (prompt is null)
            {
                // Continues the user's countdown if they already had one today (signing out doesn't reset it);
                // after a lock, the next prompt is short and covers the whole screen.
                prompt = _state.StartPrompt(sessionId, session.UserSid, FirstGraceSeconds, RepeatGraceSeconds);
                prompt.ProcessId = UserSessionLauncher.LaunchPrompt(sessionId, reason, prompt.Seconds, prompt.Fullscreen, _logger);
                continue;
            }

            var remainingMs = _state.RemainingMs(prompt);
            if (remainingMs <= 0)
            {
                _logger.Information("No extra time given for {Username} - locking session", session.Username);
                _state.ClearPrompt(sessionId);
                _state.MarkLocked(session.UserSid);
                SessionManager.LockSession(sessionId);
                _sessionTracker.OnSessionPaused(sessionId);
            }
            else if (!EnforcementState.IsPromptRunning(prompt.ProcessId))
            {
                // Prompt was closed or killed; show it again with the time that's left.
                var seconds = (int)Math.Ceiling(remainingMs / 1000.0);
                prompt.ProcessId = UserSessionLauncher.LaunchPrompt(sessionId, reason, seconds, prompt.Fullscreen, _logger);
            }
        }
    }

    private string? GetReason(int userId, string userSid, DateOnly today, TimeOnly now, DateOnly? heldDay, TimeOnly? heldTime)
    {
        if (_clock.IsTampered(userSid, today))
            return "The clock or time zone was changed, so the computer is locked for the rest of today.";

        var limit = LimitRepository.GetByUserId(userId);
        if (limit is not null && (UsageRepository.GetMinutes(userId, today) >= limit.DailyMinutes
                                  || heldDay is { } day && day != today && UsageRepository.GetMinutes(userId, day) >= limit.DailyMinutes))
            return "You've used all of today's computer time.";

        LockoutWindow? window = LockoutWindowRepository.GetByUserId(userId)
            .FirstOrDefault(w => w.Contains(now) || heldTime is { } held && w.Contains(held));
        if (window is null) return null;

        var label = string.IsNullOrWhiteSpace(window.Label) ? "" : $" ({window.Label})";
        return $"The computer is locked from {window.WindowStart:h:mm tt} to {window.WindowEnd:h:mm tt}{label}.";
    }
}
