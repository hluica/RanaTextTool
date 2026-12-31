using System.Runtime.Versioning;

using RanaTextTool.Services.Interfaces;
using RanaTextTool.Services.Platform;

namespace RanaTextTool.Services;

/// <summary>
/// 读取源文件前的权限预检，以及 --force 下的临时授权与恢复。
/// Unix 使用 access(2)（覆盖权限位与扩展 ACL）；Windows 通过尝试打开文件判断
/// （覆盖 ACL 与只读属性）。与权限无关的错误不在此处改变语义，交给真实 I/O 报错。
/// </summary>
public sealed class FilePermissionService : IFilePermissionService
{
    public FilePermissionStatus Check(string path, bool includeWrite)
    {
        if (OperatingSystem.IsWindows())
        {
            bool canRead = CanOpenOnWindows(path, FileAccess.Read) != false;
            bool canWrite = includeWrite && CanOpenOnWindows(path, FileAccess.Write) != false;
            return new FilePermissionStatus(canRead, canWrite);
        }

        bool canReadUnix = UnixMetadataNative.TryCheckAccess(path, write: false) != false;
        bool canWriteUnix = includeWrite && UnixMetadataNative.TryCheckAccess(path, write: true) != false;
        return new FilePermissionStatus(canReadUnix, canWriteUnix);
    }

    public IFilePermissionGrant Grant(string path, bool needRead, bool needWrite)
    {
        if (!needRead && !needWrite)
        {
            return NoOpPermissionGrant.Instance;
        }

        return OperatingSystem.IsWindows()
            ? GrantOnWindows(path, needRead, needWrite)
            : GrantOnUnix(path, needRead, needWrite);
    }

    [UnsupportedOSPlatform("windows")]
    private static IFilePermissionGrant GrantOnUnix(string path, bool needRead, bool needWrite)
    {
        UnixFileMode originalMode = File.GetUnixFileMode(path);
        UnixFileMode elevatedMode = originalMode;
        if (needRead)
        {
            elevatedMode |= UnixFileMode.UserRead;
        }

        if (needWrite)
        {
            elevatedMode |= UnixFileMode.UserWrite;
        }

        if (elevatedMode == originalMode)
        {
            throw new UnauthorizedAccessException("当前用户不是文件所有者，或访问被 ACL 拒绝，无法通过补充权限位放行");
        }

        File.SetUnixFileMode(path, elevatedMode);
        var grant = new UnixPermissionGrant(path, originalMode);
        try
        {
            bool readStillDenied = needRead && UnixMetadataNative.TryCheckAccess(path, write: false) == false;
            bool writeStillDenied = needWrite && UnixMetadataNative.TryCheckAccess(path, write: true) == false;
            if (readStillDenied || writeStillDenied)
            {
                throw new UnauthorizedAccessException("补充文件所有者读写权限后仍被 ACL 或系统策略拒绝");
            }

            return grant;
        }
        catch
        {
            grant.Dispose();
            throw;
        }
    }

    private static IFilePermissionGrant GrantOnWindows(string path, bool needRead, bool needWrite)
    {
        FileAttributes originalAttributes = File.GetAttributes(path);
        byte[]? originalAcl = WindowsAcl.TryCapture(path);
        bool clearedReadOnly = false;
        bool changedAcl = false;

        try
        {
            if (needWrite && (originalAttributes & FileAttributes.ReadOnly) != 0)
            {
                try
                {
                    File.SetAttributes(path, originalAttributes & ~FileAttributes.ReadOnly);
                    clearedReadOnly = true;
                }
                catch (UnauthorizedAccessException)
                {
                    // 可能是 ACL 拒绝写属性；先尝试放行 ACL，下面会再次尝试。
                }
            }

            if (!IsSatisfiedOnWindows(path, needRead, needWrite))
            {
                if (originalAcl is null)
                {
                    throw new UnauthorizedAccessException("无法备份文件 ACL，已放弃临时授权");
                }

                changedAcl = WindowsAcl.TryAllowCurrentUserFullControl(path);
                if (!changedAcl || !IsSatisfiedOnWindows(path, needRead, needWrite))
                {
                    changedAcl = WindowsAcl.TryReplaceDaclWithFullControlForCurrentUser(path) || changedAcl;
                }

                if (needWrite && !clearedReadOnly && (originalAttributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(path, originalAttributes & ~FileAttributes.ReadOnly);
                    clearedReadOnly = true;
                }

                if (!IsSatisfiedOnWindows(path, needRead, needWrite))
                {
                    throw new UnauthorizedAccessException("临时调整 ACL 后仍无法访问该文件");
                }
            }

            return new WindowsPermissionGrant(
                path, originalAttributes, originalAcl, clearedReadOnly, changedAcl);
        }
        catch
        {
            RestoreWindowsState(path, originalAttributes, originalAcl, clearedReadOnly, changedAcl);
            throw;
        }
    }

    private static bool IsSatisfiedOnWindows(string path, bool needRead, bool needWrite)
    {
        if (needRead && CanOpenOnWindows(path, FileAccess.Read) == false)
        {
            return false;
        }

        return !needWrite || CanOpenOnWindows(path, FileAccess.Write) != false;
    }

    private static bool? CanOpenOnWindows(string path, FileAccess access)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                access,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1,
                FileOptions.None);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
        catch (IOException)
        {
            // 共享冲突、文件刚消失等不是权限结论；交给后续真实 I/O 报错。
            return null;
        }
    }

    private static void RestoreWindowsState(
        string path,
        FileAttributes originalAttributes,
        byte[]? originalAcl,
        bool clearedReadOnly,
        bool changedAcl)
    {
        bool originalReadOnly = (originalAttributes & FileAttributes.ReadOnly) != 0;

        try
        {
            if (clearedReadOnly && originalReadOnly)
            {
                try
                {
                    SetReadOnly(path, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 替换后原 ACL 可能已恢复，当前用户不再有写属性权限；
                    // 借助（已备份的）ACL 临时放行，设完属性后立刻恢复原 ACL。
                    if (originalAcl is not null && WindowsAcl.TryReplaceDaclWithFullControlForCurrentUser(path))
                    {
                        try
                        {
                            SetReadOnly(path, true);
                        }
                        finally
                        {
                            WindowsAcl.TryApply(path, originalAcl);
                        }
                    }
                }
            }
        }
        catch (Exception)
        {
            // 属性恢复同样是尽力而为。
        }

        if (changedAcl && originalAcl is not null)
        {
            WindowsAcl.TryApply(path, originalAcl);
        }
    }

    private static void SetReadOnly(string path, bool readOnly)
    {
        FileAttributes current = File.GetAttributes(path);
        FileAttributes target = readOnly
            ? current | FileAttributes.ReadOnly
            : current & ~FileAttributes.ReadOnly;
        if (target != current)
        {
            File.SetAttributes(path, target);
        }
    }

    private sealed class NoOpPermissionGrant : IFilePermissionGrant
    {
        public static NoOpPermissionGrant Instance { get; } = new();

        public void Dispose()
        {
        }
    }

    [UnsupportedOSPlatform("windows")]
    private sealed class UnixPermissionGrant(string path, UnixFileMode originalMode) : IFilePermissionGrant
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                File.SetUnixFileMode(path, originalMode);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // 恢复权限是尽力而为；不覆盖调用方的原始异常。
            }
        }
    }

    private sealed class WindowsPermissionGrant(
        string path,
        FileAttributes originalAttributes,
        byte[]? originalAcl,
        bool clearedReadOnly,
        bool changedAcl) : IFilePermissionGrant
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            RestoreWindowsState(path, originalAttributes, originalAcl, clearedReadOnly, changedAcl);
        }
    }
}
