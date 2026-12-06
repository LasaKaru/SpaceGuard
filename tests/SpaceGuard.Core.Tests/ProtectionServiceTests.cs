using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Protection;

namespace SpaceGuard.Core.Tests;

public class ProtectionServiceTests
{
    [Theory]
    [InlineData(@"C:\code\app\node_modules\lodash\index.js")]
    [InlineData(@"C:\code\app\.git\objects\ab\cdef")]
    [InlineData(@"C:\code\app\.vs\app\v17\.suo")]
    [InlineData(@"C:\code\app\src\bin\Debug\app.dll")]
    [InlineData(@"C:\code\app\src\obj\project.assets.json")]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\proj\node_modules\a.js")]
    public void Developer_folders_are_protected_by_default(string path)
    {
        var protection = Protection.Defaults();
        var match = protection.Check(path);
        Assert.True(match.IsProtected, $"{path} should be protected");
        Assert.False(string.IsNullOrEmpty(match.Reason));
    }

    [Fact]
    public void Downloads_and_nuget_cache_are_protected_by_default()
    {
        if (!OperatingSystem.IsWindows()) return; // default rules use %USERPROFILE%, a Windows variable
        var protection = Protection.Defaults();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.True(protection.Check(Path.Combine(profile, ".nuget", "packages", "x", "1.0", "x.nupkg")).IsProtected);
        Assert.True(protection.Check(Path.Combine(Utilities.KnownPaths.Downloads, "setup.exe")).IsProtected);
    }

    [Fact]
    public void Folder_name_rule_does_not_match_a_file_with_that_name()
    {
        var protection = Protection.With(Protection.Name("bin"));
        Assert.False(protection.Check(@"C:\Temp\bin").IsProtected); // a file called "bin"
        Assert.True(protection.Check(@"C:\Temp\bin", isDirectory: true).IsProtected);
        Assert.True(protection.Check(@"C:\Temp\bin\x.dll").IsProtected);
    }

    [Fact]
    public void Similar_names_are_not_protected()
    {
        var protection = Protection.With(Protection.Name("bin"), Protection.Folder(@"C:\Users\Dev\Downloads"));
        Assert.False(protection.Check(@"C:\Temp\binaries\x.dll").IsProtected);
        Assert.False(protection.Check(@"C:\$Recycle.Bin\S-1\$R1.txt").IsProtected);
        Assert.False(protection.Check(@"C:\Users\Dev\Downloads-old\x.zip").IsProtected);
    }

    [Fact]
    public void File_patterns_and_wildcards()
    {
        var protection = Protection.With(Protection.Pattern("*.pfx"), Protection.Name("*.cache-keep"));
        Assert.True(protection.Check(@"C:\Temp\cert.PFX").IsProtected);
        Assert.False(protection.Check(@"C:\Temp\cert.pfx.txt").IsProtected);
        Assert.True(protection.Check(@"C:\Temp\my.cache-keep\a.bin").IsProtected);
    }

    [Fact]
    public void Disabled_rules_are_ignored()
    {
        var rule = Protection.Name("node_modules");
        rule.IsEnabled = false;
        Assert.False(Protection.With(rule).Check(@"C:\a\node_modules\b.js").IsProtected);
    }

    [Fact]
    public void Never_clean_list_and_environment_variables()
    {
        Environment.SetEnvironmentVariable("SG_TEST_ROOT", @"D:\Keep");
        var protection = new ProtectionService(new[] { Protection.Folder(@"%SG_TEST_ROOT%\Projects") }, new[] { @"E:\Important\file.iso" });
        Assert.True(protection.Check(@"D:\Keep\Projects\a\b.txt").IsProtected);
        Assert.True(protection.Check(@"E:\Important\file.iso").IsProtected);
        Assert.True(protection.CheckCritical(@"E:\Important\file.iso").IsProtected);
        Assert.False(protection.Check(@"E:\Important\other.iso").IsProtected);
    }

    [Fact]
    public void Critical_locations_cannot_be_overridden()
    {
        var critical = new CriticalPaths(new[] { @"C:\Windows\System32" }, new[] { @"C:\Windows\Temp" }, new[] { "pagefile.sys" });
        var protection = new ProtectionService(Array.Empty<ProtectedRule>(), Array.Empty<string>(), critical);

        Assert.True(protection.Check(@"C:\Windows\System32\drivers\etc\hosts").IsSystemCritical);
        Assert.True(protection.Check(@"C:\").IsProtected);
        Assert.True(protection.Check(@"D:\pagefile.sys").IsProtected);
        // The temp folder itself is protected, its contents are not.
        Assert.True(protection.Check(@"C:\Windows\Temp", isDirectory: true).IsProtected);
        Assert.False(protection.Check(@"C:\Windows\Temp\installer.log").IsProtected);
    }

    [Fact]
    public void ShouldRecurse_prunes_protected_trees()
    {
        var protection = Protection.With(Protection.Name(".git"));
        Assert.False(protection.ShouldRecurse(@"C:\repo\.git"));
        Assert.True(protection.ShouldRecurse(@"C:\repo\src"));
    }

    [Fact]
    public void Default_rules_cover_the_required_developer_folders()
    {
        var rules = DefaultProtectionRules.Create();
        foreach (var name in new[] { "node_modules", ".git", ".vs", "bin", "obj" })
            Assert.Contains(rules, r => r.Type == ProtectionRuleType.FolderName && r.Value == name);
        Assert.Contains(rules, r => r.Type == ProtectionRuleType.Folder && r.Value.Contains("Downloads"));
        Assert.Contains(rules, r => r.Type == ProtectionRuleType.Folder && r.Value.EndsWith(".nuget"));
        Assert.All(rules, r => Assert.True(r.IsDefault));
    }
}
