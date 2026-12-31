namespace RanaTextTool.Utils;

/// <summary>
/// 判断两个已存在的文件是否指向同一个文件（硬链接保护）。
/// 当前实现先比较路径，再在支持的平台上按文件身份兜底。
/// </summary>
public static class PathIdentity
{
    public static bool AreSameFile(string left, string right)
    {
        if (string.Equals(Path.TrimEndingDirectorySeparator(left), Path.TrimEndingDirectorySeparator(right),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return true;
        }

        return PlatformFileIdentity.TryGet(left, out FileIdentity leftId)
            && PlatformFileIdentity.TryGet(right, out FileIdentity rightId)
            && leftId == rightId;
    }
}

public readonly record struct FileIdentity(ulong Device, ulong Inode);

/// <summary>平台文件身份获取；无法获取时返回 false，由调用方按普通路径比较处理。</summary>
public static partial class PlatformFileIdentity
{
    public static bool TryGet(string path, out FileIdentity identity)
    {
        if (OperatingSystem.IsWindows())
        {
            return TryGetWindows(path, out identity);
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            return TryGetUnix(path, out identity);
        }

        identity = default;
        return false;
    }

    private static bool TryGetWindows(string path, out FileIdentity identity)
    {
        identity = default;
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (GetFileInformationByHandle(stream.SafeFileHandle, out ByHandleFileInformation info))
            {
                identity = new FileIdentity(info.VolumeSerialNumber,
                    ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow);
                return true;
            }
        }
        catch
        {
            // 无权限或平台无法取得句柄时退化为路径比较。
        }

        return false;
    }

    private static unsafe bool TryGetUnix(string path, out FileIdentity identity)
    {
        identity = default;
        try
        {
            byte* buffer = stackalloc byte[256];
            if (stat(path, buffer) != 0)
            {
                return false;
            }

            if (OperatingSystem.IsMacOS())
            {
                ulong device = *(uint*)buffer;
                ulong inode = *(ulong*)(buffer + 8);
                identity = new FileIdentity(device, inode);
                return true;
            }

            // Linux: st_dev 与 st_ino 在常见 64 位 ABI 中位于前两个 64 位字段。
            ulong linuxDevice = *(ulong*)buffer;
            ulong linuxInode = *(ulong*)(buffer + 8);
            identity = new FileIdentity(linuxDevice, linuxInode);
            return true;
        }
        catch
        {
            return false;
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(
        Microsoft.Win32.SafeHandles.SafeFileHandle hFile,
        out ByHandleFileInformation fileInformation);

    [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
    private static extern unsafe int stat(
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path,
        byte* buffer);
}
