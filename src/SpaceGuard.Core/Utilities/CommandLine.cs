namespace SpaceGuard.Core.Utilities;

/// <summary>Helpers for the command lines Windows stores in the registry.</summary>
public static class CommandLine
{
    /// <summary>Splits a command into executable and arguments (handles quotes and unquoted paths with spaces).</summary>
    public static (string File, string Arguments) Split(string command)
    {
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            if (end > 1) return (command[1..end], command[(end + 1)..].Trim());
            return (command.Trim('"'), string.Empty);
        }

        // Earliest "<name>.exe" (or .com/.bat/.cmd) that ends the token, so "C:\my.executables\a.exe" isn't cut early.
        var best = -1;
        foreach (var ext in new[] { ".exe", ".com", ".bat", ".cmd" })
        {
            for (var idx = command.IndexOf(ext, StringComparison.OrdinalIgnoreCase); idx > 0; idx = command.IndexOf(ext, idx + 1, StringComparison.OrdinalIgnoreCase))
            {
                var cut = idx + ext.Length;
                if (cut == command.Length || command[cut] is ' ' or '"' or ',')
                {
                    if (best < 0 || cut < best) best = cut;
                    break;
                }
            }
        }
        if (best > 0) return (command[..best], command[best..].Trim());

        var space = command.IndexOf(' ');
        return space > 0 ? (command[..space], command[(space + 1)..].Trim()) : (command, string.Empty);
    }

    /// <summary>True for "C:\..." style absolute paths (works the same on any OS, so tests behave like Windows).</summary>
    public static bool IsAbsoluteWindowsPath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/');

    public static bool IsUncPath(string path) => path.StartsWith(@"\\", StringComparison.Ordinal);
}
