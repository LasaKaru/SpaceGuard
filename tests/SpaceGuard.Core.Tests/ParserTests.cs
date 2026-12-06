using System.Text;
using SpaceGuard.Core.Services.Reports;
using SpaceGuard.Core.Services.Scanning.Providers;
using SpaceGuard.Core.Services.Startup;

namespace SpaceGuard.Core.Tests;

public class ParserTests
{
    private static byte[] InfoFileV2(string originalPath, long size, DateTime deletedUtc)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(2L);
        w.Write(size);
        w.Write(deletedUtc.ToFileTimeUtc());
        w.Write(originalPath.Length + 1);
        w.Write(Encoding.Unicode.GetBytes(originalPath + "\0"));
        return ms.ToArray();
    }

    [Fact]
    public void Parses_recycle_bin_v2_info_file()
    {
        var deleted = new DateTime(2025, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var parsed = RecycleBinProvider.ParseInfo(InfoFileV2(@"C:\Users\Dev\Documents\report.docx", 12345, deleted));
        Assert.NotNull(parsed);
        Assert.Equal(@"C:\Users\Dev\Documents\report.docx", parsed!.Value.OriginalPath);
        Assert.Equal(12345, parsed.Value.Size);
        Assert.Equal(deleted, parsed.Value.DeletedUtc);
    }

    [Fact]
    public void Parses_recycle_bin_v1_info_file()
    {
        var data = new byte[24 + 520];
        BitConverter.GetBytes(1L).CopyTo(data, 0);
        BitConverter.GetBytes(77L).CopyTo(data, 8);
        Encoding.Unicode.GetBytes(@"D:\old.txt").CopyTo(data, 24);
        var parsed = RecycleBinProvider.ParseInfo(data);
        Assert.Equal(@"D:\old.txt", parsed!.Value.OriginalPath);
        Assert.Equal(77, parsed.Value.Size);
    }

    [Fact]
    public void Rejects_garbage_info_files()
    {
        Assert.Null(RecycleBinProvider.ParseInfo(new byte[5]));
        Assert.Null(RecycleBinProvider.ParseInfo(new byte[40]));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(new byte[] { 0x02, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 0x06, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 0x03, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 0x01, 0, 0, 0 }, false)]
    public void Startup_approved_flags(byte[]? value, bool enabled) =>
        Assert.Equal(enabled, StartupService.IsApprovedEnabled(value));

    [Fact]
    public void Startup_approved_value_round_trips()
    {
        Assert.True(StartupService.IsApprovedEnabled(StartupService.CreateApprovedValue(true, DateTime.UtcNow)));
        var disabled = StartupService.CreateApprovedValue(false, DateTime.UtcNow);
        Assert.False(StartupService.IsApprovedEnabled(disabled));
        Assert.Equal(12, disabled.Length);
        Assert.NotEqual(0L, BitConverter.ToInt64(disabled, 4));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --tray", "C:\\Program Files\\App\\app.exe")]
    [InlineData("C:\\Tools\\tool.exe /silent", "C:\\Tools\\tool.exe")]
    [InlineData("rundll32.exe shell32.dll,Control_RunDLL", "rundll32.exe")]
    public void Extracts_startup_executable(string command, string expected) =>
        Assert.Equal(expected, StartupService.ExtractExecutable(command));

    [Fact]
    public void Parses_driver_store_folder_names()
    {
        var parsed = DriverStoreProvider.ParseFolderName("nv_dispi.inf_amd64_8a2b3c4d5e6f7a8b");
        Assert.Equal(("nv_dispi.inf", "amd64"), parsed);
        Assert.Null(DriverStoreProvider.ParseFolderName("not-a-driver-folder"));
    }

    [Fact]
    public void Parses_driver_version()
    {
        var (date, version) = DriverStoreProvider.ParseDriverVer("[Version]\r\nSignature=\"$Windows NT$\"\r\nDriverVer = 05/14/2024, 31.0.15.5244\r\n");
        Assert.Equal(new DateTime(2024, 5, 14), date);
        Assert.Equal(new Version(31, 0, 15, 5244), version);
    }

    [Theory]
    [InlineData("OldToolThatWasUninstalled", false)]
    [InlineData("JetBrains", true)]
    [InlineData("Microsoft", true)]
    [InlineData("Contoso Editor", true)]
    [InlineData("contoso", true)]
    public void Residual_matcher(string folder, bool belongsToInstalledApp)
    {
        var tokens = new[] { "contosoeditor", "contoso", "jetbrainssro", "notepadplusplus" }.ToHashSet();
        Assert.Equal(!belongsToInstalledApp, ResidualFilesProvider.IsLikelyOrphan(folder, tokens));
    }

    [Fact]
    public void Csv_escaping()
    {
        Assert.Equal("a,\"b,c\",\"say \"\"hi\"\"\"", ReportService.Csv("a", "b,c", "say \"hi\""));
    }
}
