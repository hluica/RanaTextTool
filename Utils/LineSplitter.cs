namespace RanaTextTool.Utils;

public readonly record struct LinePart(string Content, string Ending);

/// <summary>
/// 保留原始行尾的行拆分器。只识别 CRLF、LF、CR，CRLF 按最长匹配作为一个两字符行尾。
/// </summary>
public static class LineSplitter
{
    public static List<LinePart> Split(string text)
    {
        var lines = new List<LinePart>();
        int start = 0;
        int index = 0;

        while (index < text.Length)
        {
            char ch = text[index];

            if (ch is '\r' or '\n')
            {
                int endingEnd = index + 1;
                if (ch == '\r' && endingEnd < text.Length && text[endingEnd] == '\n')
                {
                    endingEnd++;
                }

                lines.Add(new LinePart(
                    text.Substring(start, index - start),
                    text.Substring(index, endingEnd - index)));
                start = endingEnd;
                index = endingEnd;
            }
            else
            {
                index++;
            }
        }

        if (start < text.Length)
        {
            lines.Add(new LinePart(text.Substring(start), string.Empty));
        }

        return lines;
    }
}
