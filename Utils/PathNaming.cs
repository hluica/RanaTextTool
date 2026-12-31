namespace RanaTextTool.Utils;

/// <summary>按 pathlib 的 stem／suffix 语义生成默认另存文件名。</summary>
public static class PathNaming
{
    public static string GetDefaultOutputPath(string sourcePath, string defaultSuffix)
    {
        string? directory = Path.GetDirectoryName(sourcePath);
        string name = Path.GetFileName(sourcePath);
        (string stem, string suffix) = SplitExtension(name);
        string outputName = stem + defaultSuffix + suffix;
        return string.IsNullOrEmpty(directory) ? outputName : Path.Combine(directory, outputName);
    }

    private static (string Stem, string Suffix) SplitExtension(string name)
    {
        int firstNonDot = 0;
        while (firstNonDot < name.Length && name[firstNonDot] == '.')
        {
            firstNonDot++;
        }

        if (firstNonDot == name.Length)
        {
            return (name, string.Empty);
        }

        int lastDot = name.LastIndexOf('.');
        if (lastDot < firstNonDot)
        {
            return (name, string.Empty);
        }

        return (name[..lastDot], name[lastDot..]);
    }
}
