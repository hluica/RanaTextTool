using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;
using RanaTextTool.Utils;

namespace RanaTextTool.Services;

/// <summary>单行规范化流水线：trim 阶段 → fwidth → replace；拆行与选区由 TextTransformer 负责。</summary>
public sealed class TextNormalizer : ITextNormalizer
{
    public string NormalizeLine(string content, NormalizationModules modules)
    {
        if (modules.HasTrim)
        {
            content = TextSemantics.CleanLine(content, modules.TrimStart, modules.TrimEnd, modules.TrimZw);
        }

        if (modules.Fwidth)
        {
            content = TextSemantics.ToHalfwidthAlphanumeric(content);
        }

        if (modules.Replace)
        {
            content = TextSemantics.ReplaceSymbolsAndDots(content);
        }

        return content;
    }
}
