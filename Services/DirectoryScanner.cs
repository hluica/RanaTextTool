using NaturalSort.Extension;

namespace RanaTextTool.Services;

/// <summary>递归发现目录内可处理的文件；文件／子目录均使用自然排序，并跳过隐藏项和符号链接。</summary>
public sealed class DirectoryScanner
{
    private static readonly HashSet<string> SkipDirNames = new(StringComparer.Ordinal)
    {
        ".git", ".hg", ".svn", ".venv", "venv", "env", "node_modules",
        "__pycache__", ".tox", ".mypy_cache", ".ruff_cache", ".pytest_cache",
        ".idea", ".vscode",
    };

    private static readonly IComparer<string> NaturalComparer =
        StringComparer.OrdinalIgnoreCase.WithNaturalSort();

    public IReadOnlyList<string> Scan(string root, bool recursive, IReadOnlySet<string>? extensions)
    {
        var found = new List<string>();
        Walk(root, recursive, extensions, found);
        return found;
    }

    private static void Walk(
        string directory,
        bool recursive,
        IReadOnlySet<string>? extensions,
        List<string> found)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
        };

        List<string> files;
        try
        {
            files = Directory.EnumerateFiles(directory, "*", options).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        IEnumerable<(string Path, string Name)> fileCandidates = files
            .Select(f => (Path: f, Name: Path.GetFileName(f)));

        foreach ((string file, string name) in SortNatural(fileCandidates))
        {
            if (name.StartsWith('.') || IsReparsePoint(file))
            {
                continue;
            }

            if (extensions is not null)
            {
                string extension = Path.GetExtension(name).ToLowerInvariant();
                if (!extensions.Contains(extension))
                {
                    continue;
                }
            }

            found.Add(file);
        }

        if (!recursive)
        {
            return;
        }

        List<string> subdirectories;
        try
        {
            subdirectories = Directory.EnumerateDirectories(directory, "*", options).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        IEnumerable<(string Path, string Name)> subdirectoryCandidates = subdirectories
            .Select(d => (Path: d, Name: Path.GetFileName(d)))
            .Where(d => !d.Name.StartsWith('.') && !SkipDirNames.Contains(d.Name))
            .Where(d => !IsReparsePoint(d.Path));

        foreach ((string path, string _) in SortNatural(subdirectoryCandidates))
        {
            Walk(path, recursive: true, extensions, found);
        }
    }

    private static IEnumerable<(string Path, string Name)> SortNatural(
        IEnumerable<(string Path, string Name)> entries)
    {
        return entries
            .OrderBy(e => e.Name, NaturalComparer)
            .ThenBy(e => e.Name, StringComparer.Ordinal);
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
