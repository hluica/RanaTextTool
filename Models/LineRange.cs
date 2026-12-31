using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace RanaTextTool.Models;

/// <summary>
/// 类区间语法表示的行区间。正整数从头算，负整数从尾算；端点在解析阶段完成校验。
/// </summary>
public sealed record LineRange(
    BigInteger Start,
    BigInteger End,
    bool LeftInclusive,
    bool RightInclusive)
{
    private static readonly Regex Syntax = new(
        @"^\s*(?<left>[\(\[])\s*(?<start>[+-]?[0-9]+)\s*,\s*(?<end>[+-]?[0-9]+)\s*(?<right>[\)\]])\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool TryParse(string? value, out LineRange? range, out string? error)
    {
        range = null;
        error = null;

        if (string.IsNullOrEmpty(value))
        {
            error = "无效的行区间；应形如 (1, 12)、[1, 12]、(1, 12] 或 [1, 12)";
            return false;
        }

        Match match = Syntax.Match(value);
        if (!match.Success)
        {
            error = $"无效的行区间 '{value}'；应形如 (1, 12)、[1, 12]、(1, 12] 或 [1, 12)";
            return false;
        }

        BigInteger start;
        BigInteger end;
        try
        {
            start = BigInteger.Parse(match.Groups["start"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            end = BigInteger.Parse(match.Groups["end"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            error = $"无效的行区间 '{value}'";
            return false;
        }

        if (start.IsZero || end.IsZero)
        {
            error = $"行号不能为 0（首行是 +1，末行是 -1）：{value}";
            return false;
        }

        if ((start.Sign < 0) != (end.Sign < 0))
        {
            error = $"行区间不能跨过零点：{value}";
            return false;
        }

        if (BigInteger.Abs(start) > BigInteger.Abs(end))
        {
            error = $"行区间顺序错误：应按绝对值小的在前（如 (1, 12)、(-2, -13]）：{value}";
            return false;
        }

        range = new LineRange(
            start,
            end,
            match.Groups["left"].Value == "[",
            match.Groups["right"].Value == "]");
        return true;
    }

    /// <summary>换算为 1 起算的闭区间并裁剪到文件边界；没有选中行时返回 null。</summary>
    public (int Low, int High)? Resolve(int lineCount)
    {
        if (lineCount <= 0)
        {
            return null;
        }

        BigInteger low;
        BigInteger high;

        if (Start.Sign > 0)
        {
            low = Start + (LeftInclusive ? BigInteger.Zero : BigInteger.One);
            high = End - (RightInclusive ? BigInteger.Zero : BigInteger.One);
        }
        else
        {
            BigInteger leftLine = (BigInteger)lineCount + Start + BigInteger.One;
            BigInteger rightLine = (BigInteger)lineCount + End + BigInteger.One;
            low = RightInclusive ? rightLine : rightLine + BigInteger.One;
            high = LeftInclusive ? leftLine : leftLine - BigInteger.One;
        }

        if (low < BigInteger.One)
        {
            low = BigInteger.One;
        }

        if (high > lineCount)
        {
            high = lineCount;
        }

        if (low > high)
        {
            return null;
        }

        return ((int)low, (int)high);
    }
}
