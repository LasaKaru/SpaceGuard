using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Protection;

/// <summary>
/// Built-in protection. Developer-friendly by default: package caches, VCS metadata, build outputs,
/// IDE state, credentials and virtual disks are never touched unless the user removes the rule.
/// </summary>
public static class DefaultProtectionRules
{
    public static IReadOnlyList<ProtectedRule> Create()
    {
        var rules = new List<ProtectedRule>();

        void Folder(string value, string description) =>
            rules.Add(new ProtectedRule { Value = value, Type = ProtectionRuleType.Folder, IsDefault = true, Description = description });
        void Name(string value, string description) =>
            rules.Add(new ProtectedRule { Value = value, Type = ProtectionRuleType.FolderName, IsDefault = true, Description = description });
        void Pattern(string value, string description) =>
            rules.Add(new ProtectedRule { Value = value, Type = ProtectionRuleType.FilePattern, IsDefault = true, Description = description });

        // User folders
        Folder(DownloadsRuleValue(), "Your Downloads folder");
        Folder(@"%USERPROFILE%\OneDrive", "OneDrive (deleting would sync to the cloud)");

        // Developer package caches & toolchains
        Folder(@"%USERPROFILE%\.nuget", "NuGet package cache");
        Folder(@"%USERPROFILE%\source", "Visual Studio projects (source\\repos)");
        Folder(@"%USERPROFILE%\.dotnet", ".NET tools and workloads");
        Folder(@"%USERPROFILE%\go", "Go workspace and module cache");
        Folder(@"%USERPROFILE%\.cargo", "Rust cargo registry");
        Folder(@"%USERPROFILE%\.rustup", "Rust toolchains");
        Folder(@"%USERPROFILE%\.gradle", "Gradle cache");
        Folder(@"%USERPROFILE%\.m2", "Maven repository");
        Folder(@"%APPDATA%\npm", "Global npm packages");
        Folder(@"%LOCALAPPDATA%\npm-cache", "npm cache");
        Folder(@"%LOCALAPPDATA%\pnpm", "pnpm store");
        Folder(@"%LOCALAPPDATA%\Yarn", "Yarn cache");
        Folder(@"%LOCALAPPDATA%\pip", "pip cache");
        Folder(@"%LOCALAPPDATA%\Android", "Android SDK");
        Folder(@"%LOCALAPPDATA%\Docker", "Docker Desktop data");
        Folder(@"%LOCALAPPDATA%\Programs", "Per-user installed applications");

        // Credentials
        Folder(@"%USERPROFILE%\.ssh", "SSH keys");
        Folder(@"%USERPROFILE%\.gnupg", "GPG keys");
        Folder(@"%USERPROFILE%\.aws", "AWS credentials");
        Folder(@"%USERPROFILE%\.azure", "Azure CLI credentials");
        Folder(@"%USERPROFILE%\.kube", "Kubernetes config");
        Folder(@"%USERPROFILE%\.docker", "Docker config");

        // Folder names anywhere
        Name("node_modules", "Node.js dependencies");
        Name(".git", "Git repositories");
        Name(".svn", "Subversion metadata");
        Name(".hg", "Mercurial metadata");
        Name(".vs", "Visual Studio solution state");
        Name(".vscode", "VS Code settings and extensions");
        Name(".idea", "JetBrains IDE settings");
        Name("bin", "Build output");
        Name("obj", "Build intermediates");
        Name(".nuget", "NuGet folders");
        Name("packages", "NuGet solution packages");
        Name(".venv", "Python virtual environments");
        Name("venv", "Python virtual environments");
        Name(".terraform", "Terraform providers and state");
        Name(".dart_tool", "Dart / Flutter tooling");
        Name(".gradle", "Gradle project cache");

        // Files that must never disappear
        Pattern("*.pfx", "Certificates");
        Pattern("*.p12", "Certificates");
        Pattern("*.pem", "Keys and certificates");
        Pattern("*.key", "Private keys");
        Pattern("*.kdbx", "KeePass databases");
        Pattern("*.vhdx", "Virtual disks (WSL, Docker, Hyper-V)");
        Pattern("*.vhd", "Virtual disks");
        Pattern("*.vmdk", "Virtual machine disks");
        Pattern("wallet.dat", "Crypto wallets");

        return rules;
    }

    private static string DownloadsRuleValue()
    {
        var downloads = KnownPaths.Downloads;
        var profile = KnownPaths.UserProfile;
        // Store portable form when Downloads lives in the default place.
        if (!string.IsNullOrEmpty(profile) &&
            PathUtil.Normalize(downloads).Equals(PathUtil.Normalize(Path.Combine(profile, "Downloads")), PathUtil.Comparison))
            return @"%USERPROFILE%\Downloads";
        return downloads;
    }
}
