using RanaTextTool.Services.Platform;

namespace RanaTextTool.Services;

public sealed record FileMetadataSnapshot(
    string SourcePath,
    UnixFileMode? UnixMode,
    bool? WindowsReadOnly,
    DateTime? CreationTimeUtc,
    MacStatMetadata? MacStat,
    IReadOnlyList<ExtendedAttribute>? ExtendedAttributes,
    byte[]? WindowsAcl)
{
    /// <summary>供恢复点在还原时尽力写回；普通文本写入流程不使用这两项。</summary>
    public DateTime? LastWriteTimeUtc { get; init; }

    public DateTime? LastAccessTimeUtc { get; init; }
}

/// <summary>
/// 原地替换时尽力保留元数据：权限位、所有者／组、扩展属性、ACL、创建时间、flags。
/// Windows 额外复制只读属性、创建时间与 DACL（不复制所有者、组、SACL）。
/// 权限位属于主写入步骤，设置失败向上抛出；其余可选项尽力而为。
/// </summary>
public sealed class FileMetadataPreserver
{
    public FileMetadataSnapshot? Capture(string sourcePath)
    {
        try
        {
            if (!File.Exists(sourcePath))
            {
                return null;
            }

            UnixFileMode? mode = null;
            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    mode = File.GetUnixFileMode(sourcePath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    mode = null;
                }
            }

            bool? readOnly = null;
            DateTime? creation = null;
            byte[]? windowsAcl = null;

            if (OperatingSystem.IsWindows())
            {
                try
                {
                    readOnly = (File.GetAttributes(sourcePath) & FileAttributes.ReadOnly) != 0;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    readOnly = null;
                }

                try
                {
                    creation = File.GetCreationTimeUtc(sourcePath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    creation = null;
                }

                windowsAcl = WindowsAcl.TryCapture(sourcePath);
            }

            MacStatMetadata? macStat = UnixMetadataNative.TryGetMacStat(sourcePath, out MacStatMetadata stat)
                ? stat
                : null;
            ExtendedAttribute[] attributes = UnixMetadataNative.ReadExtendedAttributes(sourcePath);
            DateTime? lastWrite = null;
            DateTime? lastAccess = null;
            try
            {
                lastWrite = File.GetLastWriteTimeUtc(sourcePath);
                lastAccess = File.GetLastAccessTimeUtc(sourcePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 时间戳只用于恢复时的尽力还原。
            }

            return new FileMetadataSnapshot(sourcePath, mode, readOnly, creation, macStat, attributes, windowsAcl)
            {
                LastWriteTimeUtc = lastWrite,
                LastAccessTimeUtc = lastAccess,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>把原地替换可复制的元数据应用到同目录临时文件。</summary>
    public void ApplyBeforeReplace(FileMetadataSnapshot snapshot, string temporaryPath)
    {
        if (OperatingSystem.IsWindows())
        {
            if (snapshot.WindowsReadOnly == true)
            {
                FileAttributes attributes = File.GetAttributes(temporaryPath);
                File.SetAttributes(temporaryPath, attributes | FileAttributes.ReadOnly);
            }
        }
        else
        {
            // 顺序按原脚本：所有权 → 扩展属性 → ACL → 权限位 → 创建时间。
            if (snapshot.MacStat is { } macStat)
            {
                UnixMetadataNative.TryApplyOwnership(temporaryPath, macStat.UserId, macStat.GroupId);
            }

            UnixMetadataNative.TryCopyExtendedAttributes(temporaryPath, snapshot.ExtendedAttributes);
            UnixMetadataNative.TryCopyMacAcl(snapshot.SourcePath, temporaryPath);

            if (snapshot.UnixMode is { } mode)
            {
                File.SetUnixFileMode(temporaryPath, mode);
            }

            if (snapshot.MacStat is { } birth)
            {
                UnixMetadataNative.TryApplyMacBirthTime(temporaryPath, birth.BirthSeconds, birth.BirthNanoseconds);
            }
        }

        if (snapshot.CreationTimeUtc is { } creation)
        {
            try
            {
                File.SetCreationTimeUtc(temporaryPath, creation);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // 时间元数据是尽力而为。
            }
        }
    }

    public void ApplyAfterReplace(FileMetadataSnapshot snapshot, string destinationPath)
    {
        if (snapshot.MacStat is { Flags: > 0 } macStat)
        {
            UnixMetadataNative.TryApplyMacFlags(destinationPath, macStat.Flags);
        }

        // Windows DACL 在替换完成后恢复：即使恢复失败（或源 ACL 限制访问），
        // 也不会回头影响已经成功的原子替换；失败时目标文件保留临时文件的默认 ACL。
        WindowsAcl.TryApply(destinationPath, snapshot.WindowsAcl);
    }

    /// <summary>普通另存仅沿用源文件权限位；无法取得源模式时不强行设置。</summary>
    public void ApplySourceModeOnly(string sourcePath, string temporaryPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(temporaryPath, File.GetUnixFileMode(sourcePath));
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // 源在读取后消失时忽略权限复制，让后续原子替换给出真实错误。
            }

            return;
        }

        try
        {
            bool readOnly = (File.GetAttributes(sourcePath) & FileAttributes.ReadOnly) != 0;
            if (readOnly)
            {
                File.SetAttributes(temporaryPath, File.GetAttributes(temporaryPath) | FileAttributes.ReadOnly);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
        }
    }
}
