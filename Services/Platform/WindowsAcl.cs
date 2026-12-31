using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace RanaTextTool.Services.Platform;

/// <summary>
/// Windows 原地替换时“尽力而为”地复制文件 DACL（访问控制列表）。
/// 只读取并写入 DACL，不触碰所有者、组、SACL（审计）或完整性标签，
/// 以免需要额外特权或意外改变其它安全状态。任何一步失败都会静默降级。
/// </summary>
internal static class WindowsAcl
{
    /// <summary>读取源文件的 DACL，返回自相对安全描述符的二进制形式；失败时返回 null。</summary>
    public static byte[]? TryCapture(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            FileSecurity security = new FileInfo(path).GetAccessControl(AccessControlSections.Access);
            byte[] descriptor = security.GetSecurityDescriptorBinaryForm();
            return descriptor.Length == 0 ? null : descriptor;
        }
        catch (Exception)
        {
            // 权限不足、文件系统不支持 ACL 或任何其它读取失败：视为没有可复制的 ACL。
            return null;
        }
    }

    /// <summary>把捕获到的 DACL 应用到目标文件；失败时保留目标文件当前的 ACL。</summary>
    public static void TryApply(string path, byte[]? securityDescriptor)
    {
        if (!OperatingSystem.IsWindows() || securityDescriptor is null || securityDescriptor.Length == 0)
        {
            return;
        }

        try
        {
            // 只把 Access 段写回，SetAccessControl 便只持久化 DACL；
            // 避免通过带默认段的重载操作所有者、组或 SACL。
            var security = new FileSecurity();
            security.SetSecurityDescriptorBinaryForm(securityDescriptor, AccessControlSections.Access);
            new FileInfo(path).SetAccessControl(security);
        }
        catch (Exception)
        {
            // ACL 是辅助元数据：权限不足、文件系统不支持或描述符无效时静默跳过，
            // 不影响已经完成的原子替换与其它元数据。
        }
    }

    /// <summary>
    /// --force 临时授权：在现有 DACL 上追加当前用户的完全控制允许 ACE。
    /// 成功只表示 ACE 已写入；调用方仍需重新探测访问是否真正放行。
    /// </summary>
    public static bool TryAllowCurrentUserFullControl(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            SecurityIdentifier? user = GetCurrentUser();
            if (user is null)
            {
                return false;
            }

            var info = new FileInfo(path);
            FileSecurity security = info.GetAccessControl(AccessControlSections.Access);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
            info.SetAccessControl(security);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// --force 临时授权的兜底：用只含当前用户（及系统／管理员）完全控制的受保护 DACL 替换原 DACL，
    /// 以绕过显式拒绝 ACE。调用方已备份原 DACL，结束后必须用 <see cref="TryApply"/> 恢复。
    /// </summary>
    public static bool TryReplaceDaclWithFullControlForCurrentUser(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            SecurityIdentifier? user = GetCurrentUser();
            if (user is null)
            {
                return false;
            }

            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl,
                AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl,
                AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(security);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier? GetCurrentUser()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return identity.User;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
