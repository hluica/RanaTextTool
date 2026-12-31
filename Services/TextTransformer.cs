using System.Text;

using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;
using RanaTextTool.Utils;

namespace RanaTextTool.Services;

/// <summary>拆行并解析原行号选区，对选中行执行规范化 → 简繁转换，行尾和未选中行原样保留。</summary>
public sealed class TextTransformer(
    ITextNormalizer textNormalizer,
    IScriptConverter scriptConverter) : ITextTransformer
{
    private readonly ITextNormalizer _textNormalizer = textNormalizer;
    private readonly IScriptConverter _scriptConverter = scriptConverter;

    public string Transform(string text, TextTransformPlan plan, LineSelection? selection)
    {
        List<LinePart> lines = LineSplitter.Split(text);
        IReadOnlyList<(int Low, int High)>? selectedRanges = selection?.Resolve(lines.Count);
        var builder = new StringBuilder(text.Length);
        int rangeIndex = 0;

        for (int index = 0; index < lines.Count; index++)
        {
            int lineNumber = index + 1;
            bool selected = true;

            if (selectedRanges is not null)
            {
                while (rangeIndex < selectedRanges.Count && lineNumber > selectedRanges[rangeIndex].High)
                {
                    rangeIndex++;
                }

                selected = rangeIndex < selectedRanges.Count
                    && lineNumber >= selectedRanges[rangeIndex].Low
                    && lineNumber <= selectedRanges[rangeIndex].High;
            }

            LinePart line = lines[index];
            if (!selected)
            {
                builder.Append(line.Content);
                builder.Append(line.Ending);
                continue;
            }

            string content = _textNormalizer.NormalizeLine(line.Content, plan.Modules);
            if (plan.ScriptConversion is { } direction && content.Length > 0)
            {
                content = _scriptConverter.ConvertLine(content, direction);
            }

            builder.Append(content);
            builder.Append(line.Ending);
        }

        return builder.ToString();
    }
}
