namespace RanaTextTool.Services.Interfaces;

/// <summary>当前用户对某个文件的有效权限（Unix 权限位／ACL，或 Windows ACL／只读属性）。</summary>
public readonly record struct FilePermissionStatus(bool CanRead, bool CanWrite);

/// <summary>--force 临时授权租约；Dispose 时把权限恢复到授权前的状态。</summary>
public interface IFilePermissionGrant : IDisposable
{
}

public interface IFilePermissionService
{
    /// <summary>探测当前用户的有效权限；includeWrite 为 false 时 CanWrite 无意义。</summary>
    FilePermissionStatus Check(string path, bool includeWrite);

    /// <summary>
    /// 在 --force 下临时补足所缺的权限。无法获得访问时抛出异常。
    /// 返回的租约必须被 Dispose，以恢复授权前的权限。
    /// </summary>
    IFilePermissionGrant Grant(string path, bool needRead, bool needWrite);
}
