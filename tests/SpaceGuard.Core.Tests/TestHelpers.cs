using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Protection;

namespace SpaceGuard.Core.Tests;

public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sg-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string relative, int bytes, byte fill = 1, DateTime? modifiedUtc = null)
    {
        var full = System.IO.Path.Combine(Path, relative.Replace('\\', System.IO.Path.DirectorySeparatorChar));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        var data = new byte[bytes];
        Array.Fill(data, fill);
        System.IO.File.WriteAllBytes(full, data);
        if (modifiedUtc is { } m) System.IO.File.SetLastWriteTimeUtc(full, m);
        return full;
    }

    public string Dir(string relative)
    {
        var full = System.IO.Path.Combine(Path, relative.Replace('\\', System.IO.Path.DirectorySeparatorChar));
        Directory.CreateDirectory(full);
        return full;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { /* best effort */ }
    }
}

public static class Protection
{
    public static ProtectionService With(params ProtectedRule[] rules) => new(rules, Array.Empty<string>());

    public static ProtectionService Defaults() => new(DefaultProtectionRules.Create(), Array.Empty<string>());

    public static ProtectedRule Folder(string path) => new() { Value = path, Type = ProtectionRuleType.Folder };
    public static ProtectedRule Name(string name) => new() { Value = name, Type = ProtectionRuleType.FolderName };
    public static ProtectedRule Pattern(string pattern) => new() { Value = pattern, Type = ProtectionRuleType.FilePattern };
}
