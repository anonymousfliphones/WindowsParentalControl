using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using ParentalControl.Core.Data;

namespace ParentalControl.Service;

public sealed class PromptState
{
    public required string UserSid { get; init; }
    public int Seconds { get; init; }
    public bool Fullscreen { get; init; }
    public int ProcessId { get; set; }
}

// A user's countdown for today. Kept per user (not per session) and saved to disk, so signing out
// or restarting the PC doesn't start a fresh 2-minute countdown.
public sealed class UserCountdown
{
    public string Day { get; set; } = "";
    public DateTime DeadlineUtc { get; set; }
    public bool Locked { get; set; }   // short, full-screen countdown (after a lock or a missed one)
}

// Grants and password blocks use Environment.TickCount64; countdowns use the service clock
// (TrustedClock). Neither can be stretched by changing the PC clock.
public sealed class EnforcementState
{
    private static readonly string CountdownFile =
        Path.Combine(Path.GetDirectoryName(DatabaseManager.DatabasePath)!, "countdowns.json");

    private const int MaxFailures = 5;
    private static readonly long FailureLockoutMs = (long)TimeSpan.FromMinutes(10).TotalMilliseconds;

    private readonly ConcurrentDictionary<string, long> _grantUntilMs = new();
    private readonly ConcurrentDictionary<int, PromptState> _prompts = new();
    private readonly Dictionary<string, UserCountdown> _countdowns;
    private readonly object _countdownLock = new();
    private readonly TrustedClock _clock;
    private readonly ConcurrentDictionary<int, (int Count, long LockedUntilMs)> _failures = new();

    private readonly SemaphoreSlim _checkNow = new(0, 1);

    private static long Now => Environment.TickCount64;

    public EnforcementState(TrustedClock clock)
    {
        _clock = clock;
        _countdowns = LoadCountdowns();
    }

    // Wakes the monitor immediately (sign-in / unlock) instead of waiting for the next tick.
    public void RequestCheck()
    {
        try { if (_checkNow.CurrentCount == 0) _checkNow.Release(); }
        catch (SemaphoreFullException) { }
    }

    public Task WaitForCheckAsync(TimeSpan timeout, CancellationToken ct) => _checkNow.WaitAsync(timeout, ct);

    public bool HasGrant(string userSid) =>
        _grantUntilMs.TryGetValue(userSid, out var until) && Now < until;

    public void Grant(string userSid, int minutes)
    {
        _grantUntilMs[userSid] = Now + minutes * 60_000L;
        ClearCountdown(userSid);
    }

    public PromptState? GetPrompt(int sessionId) =>
        _prompts.TryGetValue(sessionId, out var p) ? p : null;

    // Shows the popup for this session, continuing the user's countdown if they already have one today:
    // - countdown still running (e.g. they signed out and back in) -> only the time that was left
    // - countdown ran out (locked, or signed out before the lock) -> the short countdown, full screen
    // - first time today -> the normal countdown
    public PromptState StartPrompt(int sessionId, string userSid, int firstSeconds, int repeatSeconds)
    {
        int seconds;
        bool fullscreen;
        lock (_countdownLock)
        {
            var nowUtc = _clock.UtcNow;
            var today = _clock.Today.ToString("yyyy-MM-dd");
            var c = _countdowns.TryGetValue(userSid, out var existing) && existing.Day == today ? existing : null;

            if (c is not null && c.DeadlineUtc > nowUtc)
            {
                seconds = Math.Max(1, (int)Math.Ceiling((c.DeadlineUtc - nowUtc).TotalSeconds));
                fullscreen = c.Locked;
            }
            else
            {
                var repeat = c is not null;
                seconds = repeat ? repeatSeconds : firstSeconds;
                fullscreen = repeat;
                _countdowns[userSid] = new UserCountdown { Day = today, DeadlineUtc = nowUtc.AddSeconds(seconds), Locked = repeat };
                SaveCountdowns();
            }
        }

        var prompt = new PromptState { UserSid = userSid, Seconds = seconds, Fullscreen = fullscreen };
        _prompts[sessionId] = prompt;
        return prompt;
    }

    public long RemainingMs(PromptState prompt)
    {
        lock (_countdownLock)
        {
            if (!_countdowns.TryGetValue(prompt.UserSid, out var c)) return 0;
            return (long)(c.DeadlineUtc - _clock.UtcNow).TotalMilliseconds;
        }
    }

    public void ClearPrompt(int sessionId, bool closeWindow = true)
    {
        if (_prompts.TryRemove(sessionId, out var prompt) && closeWindow)
            KillPrompt(prompt.ProcessId);
    }

    public void MarkLocked(string userSid)
    {
        lock (_countdownLock)
        {
            if (!_countdowns.TryGetValue(userSid, out var c)) return;
            c.Locked = true;
            SaveCountdowns();
        }
    }

    // The user isn't restricted right now (or was given time): the next popup starts fresh.
    public void ClearCountdown(string userSid)
    {
        lock (_countdownLock)
        {
            if (_countdowns.Remove(userSid)) SaveCountdowns();
        }
    }

    private static Dictionary<string, UserCountdown> LoadCountdowns()
    {
        try
        {
            if (File.Exists(CountdownFile))
                return JsonSerializer.Deserialize<Dictionary<string, UserCountdown>>(File.ReadAllText(CountdownFile)) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveCountdowns()
    {
        try
        {
            var temp = CountdownFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_countdowns));
            File.Move(temp, CountdownFile, overwrite: true);
        }
        catch { }
    }

    public bool IsPasswordLockedOut(int sessionId, out int minutesLeft)
    {
        minutesLeft = 0;
        if (!_failures.TryGetValue(sessionId, out var f) || Now >= f.LockedUntilMs) return false;
        minutesLeft = (int)Math.Ceiling((f.LockedUntilMs - Now) / 60_000.0);
        return true;
    }

    public void RecordFailure(int sessionId)
    {
        var f = _failures.GetValueOrDefault(sessionId);
        var count = f.Count + 1;
        _failures[sessionId] = count >= MaxFailures ? (0, Now + FailureLockoutMs) : (count, 0);
    }

    public void ResetFailures(int sessionId) => _failures.TryRemove(sessionId, out _);

    public static bool IsPromptRunning(int processId)
    {
        if (processId <= 0) return false;
        try
        {
            using var p = Process.GetProcessById(processId);
            return !p.HasExited && p.ProcessName.Equals("ParentalControl.Prompt", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void KillPrompt(int processId)
    {
        if (!IsPromptRunning(processId)) return;
        try
        {
            using var p = Process.GetProcessById(processId);
            p.Kill();
        }
        catch { }
    }
}
