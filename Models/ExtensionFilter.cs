namespace RanaTextTool.Models;

/// <summary>目录扫描的默认扩展名白名单和 --ext 解析。</summary>
public static class ExtensionFilter
{
    public static readonly HashSet<string> Defaults = new(StringComparer.Ordinal)
    {
        ".txt", ".text", ".md", ".markdown", ".rst", ".org", ".tex", ".bib",
        ".csv", ".tsv", ".json", ".jsonl", ".yaml", ".yml", ".toml", ".ini",
        ".cfg", ".conf", ".properties", ".xml", ".html", ".htm", ".xhtml",
        ".svg", ".css", ".js", ".mjs", ".cjs", ".ts", ".tsx", ".jsx",
        ".py", ".pyi", ".java", ".kt", ".c", ".h", ".cc", ".cpp", ".hpp",
        ".cs", ".go", ".rs", ".rb", ".php", ".pl", ".lua", ".r", ".m",
        ".sh", ".bash", ".zsh", ".fish", ".bat", ".cmd", ".ps1", ".sql",
        ".srt", ".ass", ".ssa", ".vtt", ".lrc", ".po", ".pot",
        ".log", ".diff", ".patch",
    };

    public static IReadOnlySet<string>? Parse(string? raw, bool allFiles)
    {
        if (allFiles)
        {
            return null;
        }

        if (raw is null)
        {
            return Defaults;
        }

        var extensions = new HashSet<string>(StringComparer.Ordinal);
        foreach (string item in raw.Split(','))
        {
            string normalized = item.Trim().ToLowerInvariant();
            if (normalized.Length == 0)
            {
                continue;
            }

            extensions.Add(normalized.StartsWith('.') ? normalized : "." + normalized);
        }

        if (extensions.Count == 0)
        {
            throw new UsageException("扩展名列表不能为空。");
        }

        return extensions;
    }
}
