using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using ParentalControl.Core.Platform;
using ParentalControl.Core.Security;

namespace ParentalControl.Service;

// Receives two lines and answers "OK" or "FAIL <message>":
// - "minutes / password" from the time's-up popup: give extra time
// - "UPDATE / (empty)" from the update notice or the Admin UI: install the waiting update (admins only)
public sealed class GrantPipeServer : BackgroundService
{
    public const string PipeName = "ParentalControl.Grant";

    private readonly SessionTracker _sessionTracker;
    private readonly EnforcementState _state;
    private readonly UpdateWorker _updates;
    private readonly Serilog.ILogger _logger;

    public GrantPipeServer(SessionTracker sessionTracker, EnforcementState state, UpdateWorker updates, Serilog.ILogger logger)
    {
        _sessionTracker = sessionTracker;
        _state = state;
        _updates = updates;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var server = CreateServer();
                await server.WaitForConnectionAsync(stoppingToken);
                await HandleAsync(server, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                _logger.Error(ex, "Grant pipe error");
                await Task.Delay(1000, stoppingToken);
            }
        }
    }

    private static NamedPipeServerStream CreateServer()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    private async Task HandleAsync(NamedPipeServerStream server, CancellationToken stoppingToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        using var reader = new StreamReader(server, leaveOpen: true);
        using var writer = new StreamWriter(server, leaveOpen: true) { AutoFlush = true };

        var minutesLine = await reader.ReadLineAsync(timeout.Token);
        var password = await reader.ReadLineAsync(timeout.Token) ?? "";

        string response;
        if (!GetNamedPipeClientSessionId(server.SafePipeHandle, out var clientSession))
            response = "FAIL Could not identify the session.";
        else if (minutesLine == "UPDATE")
            response = RequestUpdate((int)clientSession);
        else
            response = await TryGrantAsync((int)clientSession, minutesLine, password, timeout.Token);

        await writer.WriteLineAsync(response);
    }

    // Only from a session whose user is in the Administrators group.
    private string RequestUpdate(int sessionId)
    {
        var sid = SessionManager.GetSessionUserSid(sessionId);
        if (sid is null || !LocalAdmins.IsAdmin(sid))
        {
            _logger.Warning("Update install requested from a non-admin session {SessionId}; refused", sessionId);
            return "FAIL Only an administrator can install updates.";
        }
        return _updates.RequestInstall();
    }

    private async Task<string> TryGrantAsync(int sessionId, string? minutesLine, string password, CancellationToken ct)
    {
        if (!_sessionTracker.ActiveSessions.TryGetValue(sessionId, out var session))
            return "FAIL This account has no limits.";

        if (_state.IsPasswordLockedOut(sessionId, out var minutesLeft))
            return $"FAIL Too many wrong passwords. Try again in {minutesLeft} min.";

        if (!int.TryParse(minutesLine, out var minutes) || minutes < 1 || minutes > 1440)
            return "FAIL Enter between 1 and 1440 minutes.";

        if (!AdminPassword.Verify(password))
        {
            _state.RecordFailure(sessionId);
            _logger.Warning("Wrong admin password entered in prompt for {Username}", session.Username);
            await Task.Delay(1000, ct);
            return "FAIL Wrong password.";
        }

        _state.ResetFailures(sessionId);
        _state.Grant(session.UserSid, minutes);
        _state.ClearPrompt(sessionId, closeWindow: false);
        _logger.Information("Granted {Minutes} extra minutes to {Username}", minutes, session.Username);
        return "OK";
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint clientSessionId);
}
