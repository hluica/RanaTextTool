using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using RanaTextTool.Services.Interfaces;

using Spectre.Console;

namespace RanaTextTool.Infrastructure;

/// <summary>标准输出只写原始 UTF-8（无 BOM、LF）diff；状态、错误、汇总都写 stderr，并按标签语义着色。</summary>
public sealed class ConsoleReporter : IUserOutput
{
    private const string CanceledMessage = "已中断。";
    private const string SummaryCountsPatternText =
        @"^完成：更新 (?<updated>\d+) 个，无变化 (?<unchanged>\d+) 个，跳过 (?<skipped>\d+) 个，失败 (?<failed>\d+) 个$";
    private const string DiffReportMarker = "；diff 报告：";

    private static readonly Dictionary<string, string> TagStyles = new(StringComparer.Ordinal)
    {
        ["[OK]"] = "green",
        ["[SAME]"] = "gray",
        ["[SKIP]"] = "yellow",
        ["[DRY]"] = "blue",
        ["[DIFF]"] = "aqua",
        ["[ERR]"] = "red",
        ["[SUCCESS]"] = "green",
        ["[ERROR]"] = "red bold",
        ["[INFO]"] = "gray",
        ["[WARN]"] = "yellow",
    };

    private static readonly string[] SummaryPrefixes =
    [
        "diff 预览，未修改文本文件",
        "预览模式，未写入文件",
    ];

    private static readonly Regex SummaryCountsPattern = new(
        SummaryCountsPatternText,
        RegexOptions.CultureInvariant);

    private static readonly Regex SingleLineWhitespacePattern = new(@"[\r\n\t]+", RegexOptions.CultureInvariant);

    private readonly TextWriter _error;
    private readonly Stream _standardOutput;
    private readonly IAnsiConsole _console;
    private readonly bool _useColor;

    public ConsoleReporter()
        : this(Console.Error, Console.OpenStandardOutput(), ConsoleOutputCapabilities.DetectForStderr())
    {
    }

    public ConsoleReporter(TextWriter error, Stream standardOutput)
        : this(error, standardOutput, useColor: false)
    {
    }

    /// <summary>测试可通过 useColor 强制开启样式；默认能力探测与交互式终端绑定。</summary>
    public ConsoleReporter(TextWriter error, Stream standardOutput, bool useColor)
    {
        _error = error;
        _standardOutput = standardOutput;
        _useColor = useColor;
        _console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = useColor ? AnsiSupport.Yes : AnsiSupport.No,
            ColorSystem = useColor ? ColorSystemSupport.Standard : ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(error),
            // 禁用 Spectre 的 CI 环境探测：GitHub Actions 等环境的默认 enricher 会覆盖上方
            // 显式设置的 ANSI／链接能力，导致同一份输出在 CI 与本地行为不一致。
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
        });

        // 一条事件必须占一个物理行：固定宽度避免 Spectre 按默认终端宽度折行。
        _console.Profile.Width = int.MaxValue;
    }

    public void Info(string message) => WriteMessage(message, FormatMessage);

    public void Error(string message) => WriteMessage(message, FormatMessage);

    public void Summary(string message) => WriteMessage(message, FormatSummary);

    public void WriteDiff(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        _standardOutput.Write(bytes, 0, bytes.Length);
        _standardOutput.Flush();
    }

    private void WriteMessage(string message, Func<string, string> formatter)
    {
        string normalized = NormalizeSingleLine(message);
        try
        {
            _console.Write(new Markup(formatter(normalized)));
            _console.Profile.Out.Writer.Write('\n');
            _console.Profile.Out.Writer.Flush();
        }
        catch (Exception ex) when (ex is not IOException and not OutOfMemoryException)
        {
            // 样式渲染失败时降级为纯文本，不丢行、不改变退出码。
            _error.Write(normalized);
            _error.Write('\n');
            _error.Flush();
        }
    }

    private string FormatMessage(string message)
    {
        if (message == CanceledMessage)
        {
            return "[yellow]已中断。[/]";
        }

        if (!TrySplitTag(message, out string tag, out string body))
        {
            return Markup.Escape(message);
        }

        string styledTag = FormatTag(tag);
        string styledBody = tag switch
        {
            "[OK]" => FormatOkBody(body),
            "[SAME]" => $"[dim]{Markup.Escape(body)}[/]",
            _ => Markup.Escape(body),
        };

        return styledTag + styledBody;
    }

    private string FormatOkBody(string body)
    {
        const string reportSavedPrefix = " diff 报告已保存：";
        if (body.StartsWith(reportSavedPrefix, StringComparison.Ordinal))
        {
            return Markup.Escape(reportSavedPrefix) + FormatArtifactPath(body[reportSavedPrefix.Length..]);
        }

        const string inPlaceSuffix = "（已原地更新）";
        if (body.EndsWith(inPlaceSuffix, StringComparison.Ordinal) && body.Length > inPlaceSuffix.Length)
        {
            string pathPart = body[..^inPlaceSuffix.Length];
            if (pathPart.StartsWith(' '))
            {
                return " " + FormatArtifactPath(pathPart[1..]) + Markup.Escape(inPlaceSuffix);
            }
        }

        const string arrow = " -> ";
        int arrowIndex = body.LastIndexOf(arrow, StringComparison.Ordinal);
        if (arrowIndex >= 0)
        {
            return Markup.Escape(body[..arrowIndex]) + Markup.Escape(arrow)
                + FormatArtifactPath(body[(arrowIndex + arrow.Length)..]);
        }

        return Markup.Escape(body);
    }

    private string FormatArtifactPath(string path)
    {
        string escaped = Markup.Escape(path);
        if (!_useColor)
        {
            return escaped;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return escaped;
        }

        if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
        {
            return escaped;
        }

        string uri;
        try
        {
            uri = new Uri(fullPath).AbsoluteUri;
        }
        catch (UriFormatException)
        {
            return escaped;
        }

        // .NET 的 Uri 不保证转义方括号；Spectre 的 link 属性以 `]` 结束，必须自行编码。
        uri = uri.Replace("[", "%5B", StringComparison.Ordinal).Replace("]", "%5D", StringComparison.Ordinal);
        return $"[green underline][link={uri}]{escaped}[/][/]";
    }

    private string FormatSummary(string message)
    {
        if (!TrySplitTag(message, out string tag, out string body)
            || tag is not ("[SUCCESS]" or "[ERROR]")
            || !body.StartsWith(" 完成：", StringComparison.Ordinal))
        {
            return FormatMessage(message);
        }

        string remainder = body[1..];
        string? trailingPrefix = null;
        foreach (string candidate in SummaryPrefixes)
        {
            string suffix = "[" + candidate + "]";
            if (remainder.EndsWith(suffix, StringComparison.Ordinal))
            {
                trailingPrefix = candidate;
                remainder = remainder[..^suffix.Length];
                break;
            }
        }

        if (!remainder.EndsWith('。'))
        {
            return FormatMessage(message);
        }

        remainder = remainder[..^1];
        string? reportPath = null;
        int reportIndex = remainder.IndexOf(DiffReportMarker, StringComparison.Ordinal);
        if (reportIndex >= 0)
        {
            reportPath = remainder[(reportIndex + DiffReportMarker.Length)..];
            remainder = remainder[..reportIndex];
        }

        Match match = SummaryCountsPattern.Match(remainder);
        if (!match.Success
            || !TryParseInt(match.Groups["updated"].Value, out int updated)
            || !TryParseInt(match.Groups["unchanged"].Value, out int unchanged)
            || !TryParseInt(match.Groups["skipped"].Value, out int skipped)
            || !TryParseInt(match.Groups["failed"].Value, out int failed))
        {
            return FormatMessage(message);
        }

        var builder = new StringBuilder();
        _ = builder.Append(FormatTag(tag)).Append(' ').Append("[bold]完成：[/]");
        _ = builder.Append(FormatCount("更新", updated, "green")).Append('，');
        _ = builder.Append(FormatCount("无变化", unchanged, "gray")).Append('，');
        _ = builder.Append(FormatCount("跳过", skipped, "yellow")).Append('，');
        _ = builder.Append(FormatCount("失败", failed, "red bold"));
        if (reportPath is not null)
        {
            _ = builder.Append(Markup.Escape("；")).Append("[aqua]diff 报告：[/]").Append(FormatArtifactPath(reportPath));
        }

        _ = builder.Append('。');
        if (trailingPrefix is not null)
        {
            _ = builder.Append("[gray]").Append(Markup.Escape($"[{trailingPrefix}]")).Append("[/]");
        }

        return builder.ToString();
    }

    private static bool TryParseInt(string value, out int result)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);

    private static string FormatTag(string tag)
        => TagStyles.TryGetValue(tag, out string? style)
            ? $"[{style}]{Markup.Escape(tag)}[/]"
            : Markup.Escape(tag);

    private static string FormatCount(string label, int count, string color)
    {
        string text = $"{label} {count} 个";
        return count > 0 ? $"[{color}]{text}[/]" : text;
    }

    private static bool TrySplitTag(string message, out string tag, out string body)
    {
        tag = string.Empty;
        body = message;
        if (message.Length < 5 || message[0] != '[')
        {
            return false;
        }

        int closing = message.IndexOf(']');
        if (closing < 2 || closing + 1 >= message.Length || message[closing + 1] != ' ')
        {
            return false;
        }

        tag = message[..(closing + 1)];
        if (!TagStyles.ContainsKey(tag))
        {
            return false;
        }

        body = message[(closing + 1)..];
        return true;
    }

    private static string NormalizeSingleLine(string message)
        => SingleLineWhitespacePattern.Replace(message, " ");
}
