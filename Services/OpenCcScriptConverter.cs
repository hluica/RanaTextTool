using OpenccNetLib;

using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;

namespace RanaTextTool.Services;

/// <summary>OpenccNetLib 的隔离适配层；固定使用内嵌词典、冻结实例和方向专用 API。</summary>
public sealed class OpenCcScriptConverter : IScriptConverter
{
    private readonly Lazy<Opencc> _s2t = new(() => new Opencc(OpenccConfig.S2T, isFrozen: true));
    private readonly Lazy<Opencc> _t2s = new(() => new Opencc(OpenccConfig.T2S, isFrozen: true));

    public string ConvertLine(string content, ScriptDirection direction)
    {
        if (content.Length == 0)
        {
            return content;
        }

        bool simplifiedToTraditional = direction switch
        {
            ScriptDirection.SimplifiedToTraditional => true,
            ScriptDirection.TraditionalToSimplified => false,
            _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "未知的简繁转换方向。"),
        };

        try
        {
            return simplifiedToTraditional
                ? _s2t.Value.S2T(content, punctuation: false)
                : _t2s.Value.T2S(content, punctuation: false);
        }
        catch (TextProcessingException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new TextProcessingException($"简繁转换失败：{ex.Message}", ex);
        }
    }
}
