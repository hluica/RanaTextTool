namespace RanaTextTool.Utils;

/// <summary>与平台路径语义一致的字符串比较器及硬链接身份适配的公共入口。</summary>
public static class PathComparer
{
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static string Key(string fullPath)
    {
        string path = Path.GetFullPath(fullPath);
        return OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
    }
}
