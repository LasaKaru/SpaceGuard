using System.Runtime.InteropServices;

namespace SpaceGuard.Core.Utilities;

/// <summary>Shell interop for sending files to the Recycle Bin and querying it.</summary>
public static class RecycleBinNative
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct64
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct ShFileOpStruct32
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation64(ref ShFileOpStruct64 op);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation32(ref ShFileOpStruct32 op);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ShQueryRbInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    /// <summary>Moves a file or folder to the Recycle Bin silently. Throws <see cref="IOException"/> on failure.</summary>
    public static void SendToRecycleBin(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The Recycle Bin is only available on Windows.");
        const ushort flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI;
        int result;
        bool aborted;
        if (IntPtr.Size == 8)
        {
            var op = new ShFileOpStruct64 { wFunc = FO_DELETE, pFrom = path + '\0', fFlags = flags };
            result = SHFileOperation64(ref op);
            aborted = op.fAnyOperationsAborted;
        }
        else
        {
            var op = new ShFileOpStruct32 { wFunc = FO_DELETE, pFrom = path + '\0', fFlags = flags };
            result = SHFileOperation32(ref op);
            aborted = op.fAnyOperationsAborted;
        }

        if (result != 0 || aborted)
            throw new IOException($"Could not move to Recycle Bin (code 0x{result:X}).");
    }

    /// <summary>Size and item count of the Recycle Bin for one drive (or all drives when root is null).</summary>
    public static (long Bytes, long Items) Query(string? driveRoot)
    {
        if (!OperatingSystem.IsWindows()) return (0, 0);
        var info = new ShQueryRbInfo { cbSize = Marshal.SizeOf<ShQueryRbInfo>() };
        return SHQueryRecycleBin(driveRoot, ref info) == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }
}
