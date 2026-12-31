using System.Runtime.InteropServices;
using System.Text;

namespace RanaTextTool.Services.Platform;

public sealed record ExtendedAttribute(string Name, byte[] Value);

public readonly record struct MacStatMetadata(
    uint UserId,
    uint GroupId,
    uint Flags,
    long BirthSeconds,
    long BirthNanoseconds);

/// <summary>
/// 仅通过平台 libc 提供扩展元数据与访问权限探测的辅助例程；所有调用方都按“尽力而为”处理失败。
/// 所有权、flags、birthtime 的 struct 偏移只对 macOS 已校验；Linux 只复制权限、扩展属性。
/// </summary>
internal static unsafe class UnixMetadataNative
{
    /// <summary>
    /// 用 POSIX access(2) 检查当前用户的有效访问权限（含权限位与扩展 ACL）。
    /// true＝允许，false＝明确被拒绝，null＝无法判断（留给后续真实 I/O 报错）。
    /// </summary>
    public static bool? TryCheckAccess(string path, bool write)
    {
        if (OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            const int readOk = 4;
            const int writeOk = 2;
            if (Access(path, write ? writeOk : readOk) == 0)
            {
                return true;
            }

            int error = Marshal.GetLastPInvokeError();
            return error is 13 or 1 ? false : null; // EACCES / EPERM；其它错误交由真实 I/O 报告。
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static bool TryGetMacStat(string path, out MacStatMetadata metadata)
    {
        metadata = default;
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        try
        {
            byte* buffer = stackalloc byte[144];
            if (StatMac(path, buffer) != 0)
            {
                return false;
            }

            metadata = new MacStatMetadata(
                UserId: *(uint*)(buffer + 16),
                GroupId: *(uint*)(buffer + 20),
                Flags: *(uint*)(buffer + 116),
                BirthSeconds: *(long*)(buffer + 80),
                BirthNanoseconds: *(long*)(buffer + 88));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void TryApplyOwnership(string path, uint userId, uint groupId)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        try
        {
            _ = Chown(path, userId, groupId);
        }
        catch (Exception)
        {
            // 所有权是尽力而为。
        }
    }

    public static void TryCopyExtendedAttributes(
        string destinationPath,
        IReadOnlyList<ExtendedAttribute>? attributes)
    {
        if (attributes is null || attributes.Count == 0 || OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            if (OperatingSystem.IsMacOS())
            {
                foreach (ExtendedAttribute attribute in attributes)
                {
                    fixed (byte* value = attribute.Value.Length == 0 ? null : attribute.Value)
                    {
                        _ = SetXAttrMac(destinationPath, attribute.Name, value, (nuint)attribute.Value.Length, 0, 0);
                    }
                }
            }
            else if (OperatingSystem.IsLinux())
            {
                foreach (ExtendedAttribute attribute in attributes)
                {
                    fixed (byte* value = attribute.Value.Length == 0 ? null : attribute.Value)
                    {
                        _ = SetXAttrLinux(destinationPath, attribute.Name, value, (nuint)attribute.Value.Length, 0);
                    }
                }
            }
        }
        catch (Exception)
        {
            // 扩展属性是尽力而为。
        }
    }

    public static ExtendedAttribute[] ReadExtendedAttributes(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return [];
        }

        try
        {
            if (OperatingSystem.IsMacOS())
            {
                return ReadXAttributes(
                    path,
                    static (string p, byte* buffer, nuint size, int option) => ListXAttrMac(p, buffer, size, option),
                    static (string p, string name, byte* buffer, nuint size) => GetXAttrMac(p, name, buffer, size, 0, 0));
            }

            if (OperatingSystem.IsLinux())
            {
                return ReadXAttributes(
                    path,
                    static (string p, byte* buffer, nuint size, int _) => ListXAttrLinux(p, buffer, size),
                    static (string p, string name, byte* buffer, nuint size) => GetXAttrLinux(p, name, buffer, size));
            }
        }
        catch (Exception)
        {
            // 读取失败视为没有可复制的扩展属性。
        }

        return [];
    }

    public static void TryCopyMacAcl(string sourcePath, string destinationPath)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        try
        {
            const uint aclType = 0x00000100; // ACL_TYPE_EXTENDED
            nint acl = AclGetFileMac(sourcePath, aclType);
            if (acl == 0)
            {
                return;
            }

            try
            {
                _ = AclSetFileMac(destinationPath, aclType, acl);
            }
            finally
            {
                _ = AclFree(acl);
            }
        }
        catch (Exception)
        {
            // ACL 是尽力而为。
        }
    }

    public static void TryApplyMacBirthTime(string path, long seconds, long nanoseconds)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        try
        {
            var attributes = new AttrList
            {
                BitmapCount = 5,
                CommonAttr = 0x00000200, // ATTR_CMN_CRTIME
            };
            var timespec = new Timespec { Seconds = seconds, Nanoseconds = nanoseconds };
            _ = SetAttrListMac(path, ref attributes, ref timespec,
                (nuint)Marshal.SizeOf<Timespec>(), 0);
        }
        catch (Exception)
        {
            // 出生时间是尽力而为。
        }
    }

    public static void TryApplyMacFlags(string path, uint flags)
    {
        if (!OperatingSystem.IsMacOS() || flags == 0)
        {
            return;
        }

        try
        {
            _ = Chflags(path, flags);
        }
        catch (Exception)
        {
            // flags 是尽力而为。
        }
    }

    private static ExtendedAttribute[] ReadXAttributes(
        string path,
        ListXAttr list,
        GetXAttr get)
    {
        nint listSize = list(path, null, 0, 0);
        if (listSize <= 0 || listSize > 32 * 1024 * 1024)
        {
            return [];
        }

        byte[] names = new byte[(int)listSize];
        nint actualNames;
        fixed (byte* buffer = names)
        {
            actualNames = list(path, buffer, (nuint)names.Length, 0);
        }

        if (actualNames <= 0)
        {
            return [];
        }

        var attributes = new List<ExtendedAttribute>();
        int start = 0;
        for (int index = 0; index < actualNames; index++)
        {
            if (names[index] != 0)
            {
                continue;
            }

            if (index > start)
            {
                string name = Encoding.UTF8.GetString(names, start, index - start);
                nint valueSize = get(path, name, null, 0);
                if (valueSize >= 0 && valueSize <= 64 * 1024 * 1024)
                {
                    byte[] value = new byte[(int)valueSize];
                    if (valueSize == 0)
                    {
                        attributes.Add(new ExtendedAttribute(name, value));
                    }
                    else
                    {
                        fixed (byte* buffer = value)
                        {
                            nint actualValue = get(path, name, buffer, (nuint)value.Length);
                            if (actualValue >= 0)
                            {
                                if (actualValue != value.Length)
                                {
                                    Array.Resize(ref value, (int)actualValue);
                                }

                                attributes.Add(new ExtendedAttribute(name, value));
                            }
                        }
                    }
                }
            }

            start = index + 1;
        }

        return attributes.ToArray();
    }

    private delegate nint ListXAttr(string path, byte* buffer, nuint size, int options);

    private delegate nint GetXAttr(string path, string name, byte* buffer, nuint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct AttrList
    {
        public ushort BitmapCount;
        public ushort Reserved;
        public uint CommonAttr;
        public uint VolAttr;
        public uint DirAttr;
        public uint FileAttr;
        public uint ForkAttr;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Timespec
    {
        public long Seconds;
        public long Nanoseconds;
    }

    [DllImport("libc", EntryPoint = "access", SetLastError = true)]
    private static extern int Access(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int mode);

    [DllImport("libc", EntryPoint = "stat", SetLastError = true)]
    private static extern int StatMac(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        byte* buffer);

    [DllImport("libc", EntryPoint = "chown", SetLastError = true)]
    private static extern int Chown(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        uint owner,
        uint group);

    [DllImport("libc", EntryPoint = "listxattr", SetLastError = true)]
    private static extern nint ListXAttrMac(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        byte* nameBuffer,
        nuint size,
        int options);

    [DllImport("libc", EntryPoint = "getxattr", SetLastError = true)]
    private static extern nint GetXAttrMac(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        byte* valueBuffer,
        nuint size,
        uint position,
        int options);

    [DllImport("libc", EntryPoint = "setxattr", SetLastError = true)]
    private static extern int SetXAttrMac(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        byte* value,
        nuint size,
        uint position,
        int options);

    [DllImport("libc", EntryPoint = "listxattr", SetLastError = true)]
    private static extern nint ListXAttrLinux(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        byte* nameBuffer,
        nuint size);

    [DllImport("libc", EntryPoint = "getxattr", SetLastError = true)]
    private static extern nint GetXAttrLinux(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        byte* valueBuffer,
        nuint size);

    [DllImport("libc", EntryPoint = "setxattr", SetLastError = true)]
    private static extern int SetXAttrLinux(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        byte* value,
        nuint size,
        int flags);

    [DllImport("libc", EntryPoint = "acl_get_file", SetLastError = true)]
    private static extern nint AclGetFileMac(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        uint type);

    [DllImport("libc", EntryPoint = "acl_set_file", SetLastError = true)]
    private static extern int AclSetFileMac(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        uint type,
        nint acl);

    [DllImport("libc", EntryPoint = "acl_free", SetLastError = true)]
    private static extern int AclFree(nint acl);

    [DllImport("libc", EntryPoint = "setattrlist", SetLastError = true)]
    private static extern int SetAttrListMac(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        ref AttrList attributes,
        ref Timespec timespec,
        nuint size,
        ulong options);

    [DllImport("libc", EntryPoint = "chflags", SetLastError = true)]
    private static extern int Chflags(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        uint flags);
}
