using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using ParentalControl.Core.Data;

namespace ParentalControl.Service;

// Safe Mode would skip all limits: the normal service needs Remote Desktop Services (to find,
// lock and show popups in sessions), and that doesn't run in Safe Mode. So in Safe Mode the
// service runs only this guard: when a restricted user signs in, the PC restarts into normal Windows.
// Admins (and anyone else not restricted) can use Safe Mode as usual.
public sealed class SafeModeGuard : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(3);
    private readonly Serilog.ILogger _logger;

    public SafeModeGuard(Serilog.ILogger logger) { _logger = logger; }

    // This key only exists while Windows is running in Safe Mode.
    public static bool IsSafeMode
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SafeBoot\Option");
            return key is not null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.Warning("Windows is in Safe Mode; restricted users will be restarted into normal Windows");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var username = FindRestrictedUser();
                if (username is not null)
                {
                    RestartIntoNormalMode(username);
                    return;
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Safe Mode check failed");
            }
            await Task.Delay(CheckInterval, stoppingToken);
        }
    }

    // Looks at who owns the programs running in user sessions (session 0 is services only).
    private static string? FindRestrictedUser()
    {
        var checkedSids = new HashSet<string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.SessionId == 0) continue;
                var sid = GetOwnerSid(process);
                if (sid is null || !checkedSids.Add(sid)) continue;

                if (UserRepository.GetBySid(sid) is { IsRestricted: true } user)
                    return user.Username;
            }
        }
        return null;
    }

    private void RestartIntoNormalMode(string username)
    {
        _logger.Warning("Restricted user {Username} signed in to Safe Mode; restarting into normal Windows", username);
        // If Safe Mode was set to stick (msconfig / bcdedit), turn that off so the restart is normal.
        Run("bcdedit.exe", "/deletevalue {current} safeboot");
        Run("shutdown.exe", "/r /f /t 0 /c \"Parental Control: Safe Mode isn't allowed for this account.\"");
    }

    private void Run(string exe, string args)
    {
        try
        {
            // A 32-bit service on 64-bit Windows (ARM64 Windows 10) must use Sysnative to reach the real
            // System32, where bcdedit.exe lives.
            var systemDir = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative")
                : Environment.SystemDirectory;
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(systemDir, exe), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            p?.WaitForExit(10_000);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not run {Exe}", exe);
        }
    }

    private static string? GetOwnerSid(Process process)
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(process.Handle, TOKEN_QUERY, out token)) return null;
            using var identity = new WindowsIdentity(token);
            return identity.User?.Value;
        }
        catch
        {
            return null; // protected or already exited
        }
        finally
        {
            if (token != IntPtr.Zero) CloseHandle(token);
        }
    }

    private const uint TOKEN_QUERY = 0x0008;

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
