using System.Globalization;
using System.Text;

namespace RanaTextTool.Utils;

/// <summary>
/// 不可视字符名册、空白与 Unicode 类别、全角映射和 diff 转义等文本规则常量。
/// 空白与类别判断直接使用 .NET 的 Unicode API；名册按设计文档固定。
/// </summary>
public static class TextSemantics
{
    private static readonly (int Start, int End)[] InvisibleDeleteRanges =
    [
        // C0 控制字符（保留制表符 U+0009 与换行 U+000A、U+000D）、DEL 及 C1 控制字符。
        (0x0000, 0x0008), (0x000B, 0x000C), (0x000E, 0x001F), (0x007F, 0x009F),
        // 零宽与不可视格式字符。
        (0x00AD, 0x00AD), (0x061C, 0x061C), (0x180E, 0x180E), (0x200B, 0x200B),
        (0x200E, 0x200F), (0x202A, 0x202E), (0x2060, 0x206F), (0xFEFF, 0xFEFF),
        // 高棉语固有元音、埃及圣书体格式控制、行间注释锚点与对象替换字符。
        (0x17B4, 0x17B5), (0x13430, 0x1343F), (0xFFF9, 0xFFFC),
        (0x1BCA0, 0x1BCA3), (0x1D173, 0x1D17A),
    ];

    private static readonly (int Start, int End)[] ZeroWidthAttachRanges =
    [
        (0x034F, 0x034F), (0x180B, 0x180D), (0x180F, 0x180F), (0x200C, 0x200D),
        (0xFE00, 0xFE0F), (0xE0001, 0xE0001), (0xE0020, 0xE007F), (0xE0100, 0xE01EF),
    ];

    private static readonly HashSet<Rune> InvisibleDelete = BuildSet(InvisibleDeleteRanges);
    private static readonly HashSet<Rune> ZeroWidthAttach = BuildSet(ZeroWidthAttachRanges);

    public static bool IsWhitespace(Rune rune) => Rune.IsWhiteSpace(rune);

    public static bool IsAlwaysDeleted(Rune rune) => InvisibleDelete.Contains(rune);

    public static bool IsAttachedZeroWidth(Rune rune) => ZeroWidthAttach.Contains(rune);

    public static bool IsDiffEscaped(Rune rune)
    {
        if (rune.Value == '\t')
        {
            return false;
        }

        UnicodeCategory category = Rune.GetUnicodeCategory(rune);
        return IsAlwaysDeleted(rune)
            || IsAttachedZeroWidth(rune)
            || category is UnicodeCategory.Control or UnicodeCategory.Format;
    }

    public static string StripStrayZeroWidth(string text)
    {
        var builder = new StringBuilder(text.Length);
        bool hasBase = false;

        foreach (Rune rune in text.EnumerateRunes())
        {
            if (IsAlwaysDeleted(rune))
            {
                continue;
            }

            if (IsAttachedZeroWidth(rune))
            {
                if (hasBase)
                {
                    AppendRune(builder, rune);
                }

                continue;
            }

            AppendRune(builder, rune);

            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (IsWhitespace(rune) || category == UnicodeCategory.Control)
            {
                hasBase = false;
            }
            else if (category is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark))
            {
                hasBase = true;
            }
        }

        return builder.ToString();
    }

    /// <summary>按启用的 trim_* 子模块反复清理，直到结果稳定。</summary>
    public static string CleanLine(string content, bool trimStart, bool trimEnd, bool trimZw)
    {
        string current = content;

        while (true)
        {
            string cleaned = current;
            if (trimZw)
            {
                cleaned = StripStrayZeroWidth(cleaned);
            }

            if (trimStart)
            {
                cleaned = cleaned.TrimStart();
            }

            if (trimEnd)
            {
                cleaned = cleaned.TrimEnd();
            }

            if (string.Equals(cleaned, current, StringComparison.Ordinal))
            {
                return cleaned;
            }

            current = cleaned;
        }
    }

    public static string ToHalfwidthAlphanumeric(string text)
    {
        var builder = new StringBuilder(text.Length);

        foreach (Rune rune in text.EnumerateRunes())
        {
            int value = rune.Value;
            if (value is >= 0xFF10 and <= 0xFF19
                or >= 0xFF21 and <= 0xFF3A
                or >= 0xFF41 and <= 0xFF5A)
            {
                AppendRune(builder, new Rune(value - 0xFEE0));
            }
            else
            {
                AppendRune(builder, rune);
            }
        }

        return builder.ToString();
    }

    public static string ReplaceSymbolsAndDots(string text)
    {
        var builder = new StringBuilder(text.Length);

        foreach (Rune rune in text.EnumerateRunes())
        {
            switch (rune.Value)
            {
                case '~':
                    AppendRune(builder, new Rune(0x301C));
                    break;
                case '*':
                    AppendRune(builder, new Rune(0xFF0A));
                    break;
                case '#':
                    AppendRune(builder, new Rune(0xFF03));
                    break;
                case '_':
                    AppendRune(builder, new Rune(0xFF3F));
                    break;
                case '$':
                    AppendRune(builder, new Rune(0xFF04));
                    break;
                default:
                    AppendRune(builder, rune);
                    break;
            }
        }

        // [.。．,，·]{2,} -> 一个 ……；%{2,} -> 一个 %；其余单字符不变。
        string mapped = builder.ToString();
        var result = new StringBuilder(mapped.Length);
        int index = 0;

        while (index < mapped.Length)
        {
            char ch = mapped[index];
            if (ch == '%')
            {
                // %%{2,} -> 一个 %；单个 % 不变。
                int end = index + 1;
                while (end < mapped.Length && mapped[end] == '%')
                {
                    end++;
                }

                result.Append('%');
                index = end;
            }
            else if (IsEllipsisTrigger(ch))
            {
                int end = index + 1;
                while (end < mapped.Length && IsEllipsisTrigger(mapped[end]))
                {
                    end++;
                }

                if (end - index >= 2)
                {
                    result.Append("……");
                }
                else
                {
                    result.Append(ch);
                }

                index = end;
            }
            else
            {
                result.Append(ch);
                index++;
            }
        }

        return result.ToString();
    }

    private static bool IsEllipsisTrigger(char ch) => ch is '.' or '。' or '．' or ',' or '，' or '·';

    /// <summary>把零宽／控制／格式字符转成小写十六进制转义，供 diff 阅读使用；制表符原样保留。</summary>
    public static string EscapeForDiff(string text)
    {
        var builder = new StringBuilder(text.Length);

        foreach (Rune rune in text.EnumerateRunes())
        {
            if (!IsDiffEscaped(rune))
            {
                AppendRune(builder, rune);
                continue;
            }

            if (rune.Value <= 0xFFFF)
            {
                builder.Append("\\u");
                builder.Append(rune.Value.ToString("x4", CultureInfo.InvariantCulture));
            }
            else
            {
                builder.Append("\\U");
                builder.Append(rune.Value.ToString("x8", CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }

    public static void AppendRune(StringBuilder builder, Rune rune)
    {
        Span<char> buffer = stackalloc char[2];
        int written = rune.EncodeToUtf16(buffer);
        builder.Append(buffer[..written]);
    }

    private static HashSet<Rune> BuildSet(IEnumerable<(int Start, int End)> ranges)
    {
        var set = new HashSet<Rune>();
        foreach ((int start, int end) in ranges)
        {
            for (int value = start; value <= end; value++)
            {
                set.Add(new Rune(value));
            }
        }

        return set;
    }
}
