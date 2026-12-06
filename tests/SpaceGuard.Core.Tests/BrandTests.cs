using SpaceGuard.Core;

namespace SpaceGuard.Core.Tests;

public class BrandTests
{
    [Fact]
    public void Mailto_encodes_subject_and_body()
    {
        var link = Brand.Mailto("Hello & welcome", "Line 1\nLine 2");
        Assert.Equal("mailto:support@helao2.com?subject=Hello%20%26%20welcome&body=Line%201%0ALine%202", link);
    }

    [Fact]
    public void Support_mail_includes_version_details()
    {
        var link = Uri.UnescapeDataString(Brand.SupportMailto("1.2.3"));
        Assert.StartsWith("mailto:support@helao2.com?subject=SpaceGuard 1.2.3 support", link);
        Assert.Contains("SpaceGuard 1.2.3", link[link.IndexOf("body=", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void Development_mail_goes_to_the_same_address()
    {
        Assert.StartsWith("mailto:support@helao2.com?subject=Development%20%2F%20freelancing%20enquiry", Brand.DevelopmentMailto());
    }

    [Fact]
    public void Report_footer_credits_the_publisher()
    {
        using var tmp = new TempDir();
        var path = Path.Combine(tmp.Path, "report.html");
        var scan = new SpaceGuard.Core.Models.ScanResult { Categories = Array.Empty<SpaceGuard.Core.Models.CategoryScanResult>(), Drives = new[] { "C:\\" } };
        new SpaceGuard.Core.Services.Reports.ReportService().ExportScan(scan, path);
        var html = File.ReadAllText(path);
        Assert.Contains("a product by HelaO2", html);
        Assert.Contains("mailto:support@helao2.com", html);
    }
}
