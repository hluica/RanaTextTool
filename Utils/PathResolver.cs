using RanaTextTool.Models;

namespace RanaTextTool.Utils;

/// <summary>把用户给出的路径展开 ~ 并转换为当前工作目录下的绝对路径。</summary>
public static class PathResolver
{
    public static string ExpandHome(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return raw;
        }

        if (raw == "~")
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        if (raw.StartsWith("~/", StringComparison.Ordinal) || raw.StartsWith("~\\", StringComparison.Ordinal))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, raw[2..]);
        }

        return raw;
    }

    public static string ResolveFullPath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new UsageException("路径不能为空。");
        }

        try
        {
            return Path.GetFullPath(ExpandHome(raw));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new UsageException($"无效的路径 '{raw}'：{ex.Message}");
        }
    }

    public static string ResolveInput(string raw)
    {
        string fullPath = ResolveFullPath(raw);

        FileSystemInfo? info = null;
        if (Directory.Exists(fullPath))
        {
            info = new DirectoryInfo(fullPath);
        }
        else if (File.Exists(fullPath))
        {
            info = new FileInfo(fullPath);
        }

        if (info is null)
        {
            throw new UsageException($"输入不存在或不可访问：{raw}");
        }

        try
        {
            // 显式输入解析到符号链接的最终目标（与目录扫描主动跳过符号链接相区别）。
            FileSystemInfo? target = info.ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null)
            {
                string targetPath = Path.GetFullPath(target.FullName);
                if (File.Exists(targetPath) || Directory.Exists(targetPath))
                {
                    return targetPath;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // 不能解析链接目标时仍按原路径报告后续错误。
        }

        return fullPath;
    }
}
