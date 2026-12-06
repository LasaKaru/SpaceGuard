namespace SpaceGuard.Core.Utilities;

public enum FileKind
{
    Other,
    Image,
    Video,
    Audio,
    Document,
    Archive,
    DiskImage,
    Executable,
    Code,
}

public static class FileTypeClassifier
{
    private static readonly Dictionary<string, FileKind> Map = Build();

    private static Dictionary<string, FileKind> Build()
    {
        var d = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind kind, params string[] exts) { foreach (var e in exts) d["." + e] = kind; }

        Add(FileKind.Image, "jpg", "jpeg", "png", "gif", "bmp", "tif", "tiff", "webp", "heic", "heif", "raw", "cr2", "nef", "arw", "dng", "psd", "svg", "ico", "jfif");
        Add(FileKind.Video, "mp4", "mkv", "avi", "mov", "wmv", "flv", "webm", "m4v", "mpg", "mpeg", "3gp", "ts", "vob", "mts", "m2ts");
        Add(FileKind.Audio, "mp3", "wav", "flac", "aac", "ogg", "wma", "m4a", "opus", "aiff", "mid");
        Add(FileKind.Document, "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "odp", "txt", "rtf", "md", "csv", "epub", "xps");
        Add(FileKind.Archive, "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "zst", "cab", "lz", "lzma");
        Add(FileKind.DiskImage, "iso", "img", "vhd", "vhdx", "vmdk", "vdi", "qcow2", "wim", "esd", "dmg");
        Add(FileKind.Executable, "exe", "msi", "msix", "msixbundle", "appx", "dll", "sys", "bat", "cmd", "ps1");
        Add(FileKind.Code, "cs", "js", "ts", "tsx", "jsx", "py", "java", "cpp", "c", "h", "go", "rs", "json", "xml", "xaml", "html", "css", "sql", "sln", "csproj");
        return d;
    }

    public static FileKind Classify(string pathOrExtension)
    {
        var ext = pathOrExtension.StartsWith('.') ? pathOrExtension : PathUtil.GetExtension(pathOrExtension);
        return Map.TryGetValue(ext, out var kind) ? kind : FileKind.Other;
    }

    public static bool IsPreviewableImage(string path) =>
        PathUtil.GetExtension(path) is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".tif" or ".tiff" or ".ico" or ".jfif" or ".webp";
}
