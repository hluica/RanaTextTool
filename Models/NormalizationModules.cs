namespace RanaTextTool.Models;

/// <summary>
/// 已经展开隐含关系的有效模块集合。trim 及 trim_start/trim_end 只在解析时出现，
/// 有效集合仅保留五个可执行开关。
/// </summary>
public sealed record NormalizationModules
{
    public static readonly string[] ModuleNames =
        ["replace", "trim", "fwidth", "trim_start", "trim_end", "trim_zw"];

    /// <summary>全部规范化开关关闭；convert 未传 --module 时使用。</summary>
    public static NormalizationModules None { get; } = new();

    public bool TrimStart { get; init; }
    public bool TrimEnd { get; init; }
    public bool TrimZw { get; init; }
    public bool Fwidth { get; init; }
    public bool Replace { get; init; }

    public bool HasTrim => TrimStart || TrimEnd || TrimZw;

    public static NormalizationModules All { get; } = new()
    {
        TrimStart = true,
        TrimEnd = true,
        TrimZw = true,
        Fwidth = true,
        Replace = true,
    };

    /// <summary>
    /// groups 为 null 或空时返回 defaultWhenEmpty（省略时为全部）；传了则只启用所列模块并展开隐含关系。
    /// </summary>
    public static NormalizationModules FromOptionGroups(
        IReadOnlyCollection<string>? groups,
        NormalizationModules? defaultWhenEmpty = null)
    {
        if (groups is null || groups.Count == 0)
        {
            return defaultWhenEmpty ?? All;
        }

        NormalizationModules flags = new();

        foreach (string group in groups)
        {
            foreach (string raw in group.Replace('，', ',').Split(','))
            {
                string name = raw.Trim().ToLowerInvariant();
                if (name.Length == 0)
                {
                    throw new UsageException(
                        $"模块列表不能为空；可选：{string.Join(", ", ModuleNames)}");
                }

                flags = name switch
                {
                    "all" => flags with { TrimStart = true, TrimEnd = true, TrimZw = true, Fwidth = true, Replace = true },
                    "trim" => flags with { TrimStart = true, TrimEnd = true, TrimZw = true },
                    "trim_start" => flags with { TrimStart = true, TrimZw = true },
                    "trim_end" => flags with { TrimEnd = true, TrimZw = true },
                    "trim_zw" => flags with { TrimZw = true },
                    "fwidth" => flags with { Fwidth = true },
                    "replace" => flags with { Replace = true },
                    _ => throw new UsageException(
                        $"未知模块 '{raw.Trim()}'；可选：{string.Join(", ", ModuleNames)}"),
                };
            }
        }

        return flags;
    }
}
