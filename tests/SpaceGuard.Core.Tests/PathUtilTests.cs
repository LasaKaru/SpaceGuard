using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Tests;

public class PathUtilTests
{
    [Theory]
    [InlineData(@"c:\Users\Dev\", @"C:\Users\Dev")]
    [InlineData(@"C:/Users//Dev/./src/../repo", @"C:\Users\Dev\repo")]
    [InlineData(@"C:", @"C:\")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData(@"\\?\C:\Temp\x", @"C:\Temp\x")]
    [InlineData(@"\\server\share\dir\", @"\\server\share\dir")]
    public void Normalize_windows_paths(string input, string expected) =>
        Assert.Equal(expected, PathUtil.Normalize(input));

    [Theory]
    [InlineData(@"C:\Users\Dev\Downloads\file.zip", @"C:\Users\Dev\Downloads", true)]
    [InlineData(@"C:\Users\Dev\Downloads", @"C:\Users\Dev\Downloads", true)]
    [InlineData(@"C:\Users\Dev\Downloads2\file.zip", @"C:\Users\Dev\Downloads", false)]
    [InlineData(@"c:\users\dev\downloads\x", @"C:\Users\Dev\Downloads", true)]
    [InlineData(@"C:\anything", @"C:\", true)]
    public void IsSameOrUnder_respects_segment_boundaries(string path, string root, bool expected) =>
        Assert.Equal(expected, PathUtil.IsSameOrUnder(path, root));

    [Fact]
    public void File_name_directory_extension() 
    {
        Assert.Equal("a.TXT", PathUtil.GetFileName(@"C:\x\a.TXT"));
        Assert.Equal(".txt", PathUtil.GetExtension(@"C:\x\a.TXT"));
        Assert.Equal(@"C:\x", PathUtil.GetDirectory(@"C:\x\a.txt"));
        Assert.Equal(@"C:\", PathUtil.GetDirectory(@"C:\a.txt"));
        Assert.Equal(@"D:\", PathUtil.GetRoot(@"d:\folder\file"));
    }

    [Fact]
    public void Drive_root_detection()
    {
        Assert.True(PathUtil.IsDriveRoot(@"C:\"));
        Assert.False(PathUtil.IsDriveRoot(@"C:\Windows"));
    }

    [Fact]
    public void Compact_keeps_root_and_file_name()
    {
        var compact = PathUtil.Compact(@"C:\Users\Someone\AppData\Local\Some\Very\Deep\Folder\Structure\That\Goes\On\file.tmp", 50);
        Assert.StartsWith(@"C:\", compact);
        Assert.EndsWith("file.tmp", compact);
        Assert.True(compact.Length <= 52);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(10L * 1024 * 1024 * 1024, "10.0 GB")]
    public void ByteSize_formats(long bytes, string expected) =>
        Assert.Equal(expected, ByteSize.Format(bytes).Replace(',', '.'));
}
