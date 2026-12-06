using System.Diagnostics;
using System.Security.Principal;

namespace SpaceGuard.Core.Utilities;

public static class ElevationHelper
{
    private static readonly Lazy<bool> Elevated = new(() =>
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    });

    public static bool IsElevated => Elevated.Value;

    public static string? CurrentUserSid
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return identity.User?.Value;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Relaunches the current executable with the UAC "runas" verb. Returns false if the user declined.</summary>
    public static bool TryRestartElevated(string arguments = "")
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // user cancelled the UAC prompt
        }
    }
}
