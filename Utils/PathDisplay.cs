namespace RanaTextTool.Utils;

public static class PathDisplay
{
    /// <summary>优先返回相对当前工作目录的路径；不在当前目录下时返回完整路径。</summary>
    public static string Display(string path)
    {
        try
        {
            string cwd = Directory.GetCurrentDirectory();
            string relative = Path.GetRelativePath(cwd, path);

            if (relative == ".")
            {
                return ".";
            }

            if (relative == ".."
                || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal)
                || Path.IsPathRooted(relative))
            {
                return path;
            }

            return relative;
        }
        catch (Exception)
        {
            return path;
        }
    }
}
