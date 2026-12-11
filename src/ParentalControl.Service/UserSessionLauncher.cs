using System.Runtime.InteropServices;
using System.Text;

namespace ParentalControl.Service;

// The service runs in session 0 and can't show windows; this starts the prompt as the
// signed-in user, on their desktop.
public static class UserSessionLauncher
{
    private static readonly string PromptExe =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "admin", "ParentalControl.Prompt.exe"));

    public static int LaunchPrompt(int sessionId, string reason, int seconds, bool fullscreen, Serilog.ILogger logger)
    {
        if (!File.Exists(PromptExe))
        {
            logger.Error("Prompt not found at {Path}", PromptExe);
            return 0;
        }

        var safeReason = reason.Replace("\"", "'");
        var cmd = new StringBuilder($"\"{PromptExe}\" --seconds {seconds} --reason \"{safeReason}\"");
        if (fullscreen) cmd.Append(" --fullscreen");

        IntPtr userToken = IntPtr.Zero, primaryToken = IntPtr.Zero, env = IntPtr.Zero;
        try
        {
            if (!WTSQueryUserToken((uint)sessionId, out userToken))
            {
                logger.Warning("WTSQueryUserToken failed for session {SessionId}: {Error}", sessionId, Marshal.GetLastWin32Error());
                return 0;
            }

            if (!DuplicateTokenEx(userToken, MAXIMUM_ALLOWED, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primaryToken))
            {
                logger.Warning("DuplicateTokenEx failed: {Error}", Marshal.GetLastWin32Error());
                return 0;
            }

            CreateEnvironmentBlock(out env, primaryToken, false);

            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"winsta0\default" };
            if (!CreateProcessAsUserW(primaryToken, null, cmd, IntPtr.Zero, IntPtr.Zero, false,
                    CREATE_UNICODE_ENVIRONMENT, env, Path.GetDirectoryName(PromptExe), ref si, out var pi))
            {
                logger.Warning("CreateProcessAsUser failed: {Error}", Marshal.GetLastWin32Error());
                return 0;
            }

            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            logger.Information("Prompt shown in session {SessionId} (pid {Pid}, {Seconds}s)", sessionId, pi.dwProcessId, seconds);
            return pi.dwProcessId;
        }
        finally
        {
            if (env != IntPtr.Zero) DestroyEnvironmentBlock(env);
            if (primaryToken != IntPtr.Zero) CloseHandle(primaryToken);
            if (userToken != IntPtr.Zero) CloseHandle(userToken);
        }
    }

    private const uint MAXIMUM_ALLOWED = 0x02000000;
    private const int SecurityImpersonation = 2;
    private const int TokenPrimary = 1;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr phToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr hExistingToken, uint dwDesiredAccess, IntPtr lpTokenAttributes,
        int impersonationLevel, int tokenType, out IntPtr phNewToken);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr lpEnvironment, IntPtr hToken, bool bInherit);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool DestroyEnvironmentBlock(IntPtr lpEnvironment);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUserW(IntPtr hToken, string? lpApplicationName, StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, bool bInheritHandles, uint dwCreationFlags,
        IntPtr lpEnvironment, string? lpCurrentDirectory, ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
