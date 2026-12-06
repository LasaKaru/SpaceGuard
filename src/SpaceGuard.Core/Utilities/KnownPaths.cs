using System.Runtime.InteropServices;

namespace SpaceGuard.Core.Utilities;

/// <summary>Well-known Windows locations, resolved once.</summary>
public static class KnownPaths
{
    public static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static string System32 => Environment.SystemDirectory;
    public static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string RoamingAppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    public static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    public static string ProgramFilesX86 => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    public static string UserTemp => Path.GetTempPath();

    public static string SystemDriveRoot
    {
        get
        {
            var sys = Environment.GetEnvironmentVariable("SystemDrive");
            if (!string.IsNullOrEmpty(sys)) return PathUtil.Normalize(sys + "\\");
            return PathUtil.GetRoot(string.IsNullOrEmpty(Windows) ? "C:\\" : Windows);
        }
    }

    private static readonly Lazy<string> DownloadsLazy = new(ResolveDownloads);

    /// <summary>The real Downloads folder (honours relocation through the Known Folder API).</summary>
    public static string Downloads => DownloadsLazy.Value;

    private static string ResolveDownloads()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
                if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var ptr) == 0)
                {
                    try { return Marshal.PtrToStringUni(ptr) ?? Fallback(); }
                    finally { Marshal.FreeCoTaskMem(ptr); }
                }
            }
            catch
            {
                // fall back below
            }
        }
        return Fallback();

        static string Fallback() => Path.Combine(UserProfile, "Downloads");
    }

    /// <summary>Application data folder for SpaceGuard (settings, history, logs).</summary>
    public static string AppDataFolder => Path.Combine(LocalAppData, "SpaceGuard");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
}
