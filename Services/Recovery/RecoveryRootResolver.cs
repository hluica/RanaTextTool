using RanaTextTool.Models;

namespace RanaTextTool.Services.Recovery;

/// <summary>解析当前用户的备份根：环境变量覆盖、平台本地应用数据目录和主目录回退。</summary>
internal static class RecoveryRootResolver
{
    internal const string BACKUP_ROOT_ENVIRONMENT_VARIABLE = "RANATEXTTOOL_BACKUP_ROOT";

    private const string APPLICATION_DIRECTORY_NAME = "RanaTextTool";
    private const string FALLBACK_DIRECTORY_NAME = ".RanaTextTool";

    internal static string Resolve()
        => Resolve(Environment.GetEnvironmentVariable(BACKUP_ROOT_ENVIRONMENT_VARIABLE), Environment.GetFolderPath);

    internal static string Resolve(
        string? configuredRoot,
        Func<Environment.SpecialFolder, string?> getFolderPath)
    {
        if (!string.IsNullOrEmpty(configuredRoot))
        {
            return TryGetAbsolutePath(configuredRoot)
                ?? throw new RecoveryException(
                    $"环境变量 {BACKUP_ROOT_ENVIRONMENT_VARIABLE} 必须是有效的绝对目录路径，无法使用当前值。请修正或删除该环境变量后重试。");
        }

        string? localRoot = TryGetChildDirectory(
            getFolderPath,
            Environment.SpecialFolder.LocalApplicationData,
            APPLICATION_DIRECTORY_NAME);
        if (localRoot is not null)
        {
            return localRoot;
        }

        string? fallbackRoot = TryGetChildDirectory(
            getFolderPath,
            Environment.SpecialFolder.UserProfile,
            FALLBACK_DIRECTORY_NAME);
        return fallbackRoot ?? throw new RecoveryException(
            $"无法确定备份位置：本地应用数据目录和用户主目录均不可用。请将环境变量 {BACKUP_ROOT_ENVIRONMENT_VARIABLE} 设置为有效的绝对目录路径后重试。");
    }

    private static string? TryGetChildDirectory(
        Func<Environment.SpecialFolder, string?> getFolderPath,
        Environment.SpecialFolder folder,
        string childName)
    {
        string? baseDirectory = TryGetFolderPath(getFolderPath, folder);
        if (baseDirectory is null)
        {
            return null;
        }

        try
        {
            return TryGetAbsolutePath(Path.Combine(baseDirectory, childName));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string? TryGetFolderPath(
        Func<Environment.SpecialFolder, string?> getFolderPath,
        Environment.SpecialFolder folder)
    {
        string? value;
        try
        {
            value = getFolderPath(folder);
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or ArgumentException
            or IOException or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }

        return TryGetAbsolutePath(value);
    }

    private static string? TryGetAbsolutePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            return Path.IsPathFullyQualified(value) ? Path.GetFullPath(value) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException
            or PathTooLongException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
