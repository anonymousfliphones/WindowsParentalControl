using System.Collections.Concurrent;
using System.Diagnostics;

namespace ParentalControl.Service;

public sealed class PromptState
{
    public long DeadlineMs { get; init; }
    public bool Fullscreen { get; init; }
    public int ProcessId { get; set; }
}

// Times use Environment.TickCount64 so changing the system clock can't stretch a grant or a countdown.
public sealed class EnforcementState
{
    private const int MaxFailures = 5;
    private static readonly long FailureLockoutMs = (long)TimeSpan.FromMinutes(10).TotalMilliseconds;

    private readonly ConcurrentDictionary<string, long> _grantUntilMs = new();
    private readonly ConcurrentDictionary<int, PromptState> _prompts = new();
    private readonly ConcurrentDictionary<string, bool> _lockedBefore = new();
    private readonly ConcurrentDictionary<int, (int Count, long LockedUntilMs)> _failures = new();

    private readonly SemaphoreSlim _checkNow = new(0, 1);

    private static long Now => Environment.TickCount64;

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
        _lockedBefore.TryRemove(userSid, out _);
    }

    public PromptState? GetPrompt(int sessionId) =>
        _prompts.TryGetValue(sessionId, out var p) ? p : null;

    public PromptState StartPrompt(int sessionId, int graceSeconds, bool fullscreen)
    {
        var prompt = new PromptState { DeadlineMs = Now + graceSeconds * 1000L, Fullscreen = fullscreen };
        _prompts[sessionId] = prompt;
        return prompt;
    }

    public static long RemainingMs(PromptState prompt) => prompt.DeadlineMs - Now;

    public void ClearPrompt(int sessionId, bool closeWindow = true)
    {
        if (_prompts.TryRemove(sessionId, out var prompt) && closeWindow)
            KillPrompt(prompt.ProcessId);
    }

    public bool WasLockedBefore(string userSid) => _lockedBefore.ContainsKey(userSid);
    public void MarkLocked(string userSid) => _lockedBefore[userSid] = true;
    public void ClearLocked(string userSid) => _lockedBefore.TryRemove(userSid, out _);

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
