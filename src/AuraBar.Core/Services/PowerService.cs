using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using AuraBar.Core.Interop;

namespace AuraBar.Core.Services;

/// <summary>What the Power tab can do to the session or the machine.</summary>
public enum PowerAction
{
    /// <summary>Lock the workstation (like Win+L).</summary>
    Lock,

    /// <summary>Sleep.</summary>
    Sleep,

    /// <summary>Hibernate.</summary>
    Hibernate,

    /// <summary>Sign the current user out.</summary>
    SignOut,

    /// <summary>Restart Windows.</summary>
    Restart,

    /// <summary>Shut the PC down.</summary>
    ShutDown,
}

/// <summary>
/// Performs power actions for a standard (non-admin) user. This class only executes — every
/// caller must have confirmed with the user first (the Power tab's hold-to-confirm tiles).
/// </summary>
public sealed class PowerService
{
    private const string ShutdownPrivilege = "SeShutdownPrivilege";

    /// <summary>Whether this PC can hibernate; the Hibernate tile is hidden when it cannot.</summary>
    public static bool IsHibernateAvailable => NativeMethods.IsPwrHibernateAllowed();

    /// <summary>Arguments for <c>shutdown.exe</c> that power the PC off after a delay.</summary>
    public static string ScheduleArguments(TimeSpan delay)
    {
        var seconds = (long)Math.Clamp(Math.Round(delay.TotalSeconds), 0, 315_360_000); // shutdown.exe's own limit: 10 years
        return string.Create(CultureInfo.InvariantCulture, $"/s /t {seconds}");
    }

    /// <summary>Executes <paramref name="action"/> immediately.</summary>
    /// <exception cref="Win32Exception">Windows refused the request.</exception>
    public void Execute(PowerAction action)
    {
        var ok = action switch
        {
            PowerAction.Lock => NativeMethods.LockWorkStation(),
            PowerAction.Sleep => NativeMethods.SetSuspendState(false, false, false),
            PowerAction.Hibernate => NativeMethods.SetSuspendState(true, false, false),
            PowerAction.SignOut => NativeMethods.ExitWindowsEx(NativeMethods.EWX_LOGOFF, NativeMethods.SHTDN_REASON_PLANNED),
            PowerAction.Restart => Exit(NativeMethods.EWX_REBOOT),
            PowerAction.ShutDown => Exit(NativeMethods.EWX_POWEROFF),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        if (!ok)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    /// <summary>Asks Windows to shut down after <paramref name="delay"/> (replacing an earlier timer).</summary>
    public async Task ScheduleShutdownAsync(TimeSpan delay)
    {
        await RunShutdownAsync("/a").ConfigureAwait(false); // an existing timer would make /s fail
        var exitCode = await RunShutdownAsync(ScheduleArguments(delay)).ConfigureAwait(false);
        if (exitCode != 0)
            throw new Win32Exception(exitCode);
    }

    /// <summary>Cancels a pending timed shutdown. Does nothing if there is none.</summary>
    public Task CancelScheduledShutdownAsync() => RunShutdownAsync("/a");

    private static bool Exit(uint flags)
    {
        EnableShutdownPrivilege();
        return NativeMethods.ExitWindowsEx(flags, NativeMethods.SHTDN_REASON_PLANNED);
    }

    // Restart and power-off need SeShutdownPrivilege, which a standard user holds but has disabled.
    private static void EnableShutdownPrivilege()
    {
        if (!NativeMethods.OpenProcessToken(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.TOKEN_ADJUST_PRIVILEGES | NativeMethods.TOKEN_QUERY,
                out var token))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            if (!NativeMethods.LookupPrivilegeValue(null, ShutdownPrivilege, out var luid))
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            var privileges = new NativeMethods.TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = NativeMethods.SE_PRIVILEGE_ENABLED,
            };
            if (!NativeMethods.AdjustTokenPrivileges(token, false, in privileges, 0, 0, 0))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }

    private static async Task<int> RunShutdownAsync(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("shutdown.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("shutdown.exe could not be started.");
        await process.WaitForExitAsync().ConfigureAwait(false);
        return process.ExitCode;
    }
}
