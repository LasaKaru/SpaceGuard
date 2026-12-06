namespace SpaceGuard.Core;

/// <summary>Publisher details shown in About, the sidebar, reports and the CLI.</summary>
public static class Brand
{
    public const string Product = "SpaceGuard";
    public const string Company = "HelaO2";
    public const string Website = "https://helao2.com/";
    public const string SupportEmail = "support@helao2.com";
    public const string ProductBy = "A product by HelaO2";

    /// <summary>GitHub repository whose Releases are checked for updates.</summary>
    public const string GitHubRepository = "LasaKaru/SpaceGuard";
    public const string ReleasesPage = "https://github.com/" + GitHubRepository + "/releases";
    public const string LatestReleaseApi = "https://api.github.com/repos/" + GitHubRepository + "/releases/latest";

    /// <summary>A mailto: link with an encoded subject and body.</summary>
    public static string Mailto(string subject, string? body = null)
    {
        var link = $"mailto:{SupportEmail}?subject={Uri.EscapeDataString(subject)}";
        return string.IsNullOrEmpty(body) ? link : link + "&body=" + Uri.EscapeDataString(body);
    }

    /// <summary>Support e-mail prefilled with version details, so issues can be reproduced quickly.</summary>
    public static string SupportMailto(string version) => Mailto(
        $"{Product} {version} support",
        $"Hi {Company} team,\n\n(Describe what happened and what you expected.)\n\n---\n{Product} {version}\n{Environment.OSVersion.VersionString}, {(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")}\n");

    public static string DevelopmentMailto() => Mailto(
        "Development / freelancing enquiry",
        $"Hi {Company} team,\n\nI found you through {Product}. I'd like to talk about:\n\n");
}
