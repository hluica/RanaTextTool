using System.Globalization;
using System.Text;

using DiffPlex;
using DiffPlex.Model;
using DiffPlex.Renderer;

using RanaTextTool.Services.Interfaces;
using RanaTextTool.Utils;

namespace RanaTextTool.Services;

/// <summary>
/// 把两份文本格式化成阅读用 unified diff。算法、分块与 unified 渲染由 DiffPlex 1.9.0 提供；
/// 这里只负责保留本工具的按行拆分、行尾语义、可见字符转义和固定 LF 输出。
/// </summary>
public sealed class UnifiedDiffService : IUnifiedDiffService
{
    private const int ContextLines = 3;

    private static readonly IChunker Chunker = new EncodedLineChunker();
    private static readonly UnidiffRenderer Renderer = new(Differ.Instance, ContextLines);

    public string Format(string label, string before, string after)
    {
        List<string> oldLines = LineSplitter.Split(before)
            .Select(line => TextSemantics.EscapeForDiff(line.Content))
            .ToList();
        List<string> newLines = LineSplitter.Split(after)
            .Select(line => TextSemantics.EscapeForDiff(line.Content))
            .ToList();

        if (oldLines.SequenceEqual(newLines, StringComparer.Ordinal))
        {
            return string.Empty;
        }

        // DiffPlex 的默认 LineChunker 会把「末尾换行后的空串」当成额外一行；
        // 因此把已经拆好的行数组包装成带计数的无歧义编码，再交给同一个 Differ。
        DiffResult result = Differ.Instance.CreateDiffs(
            EncodeLines(oldLines),
            EncodeLines(newLines),
            ignoreWhiteSpace: false,
            ignoreCase: false,
            Chunker);

        if (result.DiffBlocks.Count == 0)
        {
            return string.Empty;
        }

        string diff = Renderer.Generate(result, "a/" + label, "b/" + label);
        if (string.IsNullOrEmpty(diff))
        {
            return string.Empty;
        }

        // 统一契约：无论宿主平台如何，diff 文本始终使用 LF。
        diff = diff.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return diff.EndsWith('\n') ? diff : diff + "\n";
    }

    private static string EncodeLines(IReadOnlyList<string> lines)
        => lines.Count.ToString(CultureInfo.InvariantCulture) + ":" + string.Join("\n", lines);

    /// <summary>
    /// 与成对调用的 EncodeLines 配合：从带计数的编码恢复精确行数组，保留空行、末尾空行和零行文本。
    /// 编码正文中的行由 EscapeForDiff 保证不包含原始换行符。
    /// </summary>
    private sealed class EncodedLineChunker : IChunker
    {
        public IReadOnlyList<string> Chunk(string text)
        {
            int delimiter = text.IndexOf(':');
            if (delimiter < 0
                || !int.TryParse(text.AsSpan(0, delimiter), NumberStyles.None, CultureInfo.InvariantCulture, out int count))
            {
                throw new InvalidOperationException("Invalid encoded diff input.");
            }

            if (count == 0)
            {
                return Array.Empty<string>();
            }

            string[] lines = text[(delimiter + 1)..].Split('\n');
            if (lines.Length != count)
            {
                throw new InvalidOperationException("Encoded diff line count mismatch.");
            }

            return lines;
        }
    }
}
