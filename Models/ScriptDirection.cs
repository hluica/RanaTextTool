namespace RanaTextTool.Models;

/// <summary>简繁转换的目标方向。</summary>
public enum ScriptDirection
{
    SimplifiedToTraditional,
    TraditionalToSimplified,
}

/// <summary>解析 convert 的三个互斥方向选项；设置校验和请求映射共用同一套规则。</summary>
public static class ScriptDirectionOptions
{
    public static bool TryResolve(
        string? to,
        bool s2t,
        bool t2s,
        out ScriptDirection direction,
        out string? error)
    {
        direction = default;
        error = null;

        int specified = (to is not null ? 1 : 0) + (s2t ? 1 : 0) + (t2s ? 1 : 0);
        if (specified == 0)
        {
            error = "缺少转换方向：请指定 --s2t、--t2s 或 --to simplified|traditional 之一。";
            return false;
        }

        if (specified > 1)
        {
            error = "--s2t、--t2s 与 --to 只能同时指定一个。";
            return false;
        }

        if (s2t)
        {
            direction = ScriptDirection.SimplifiedToTraditional;
            return true;
        }

        if (t2s)
        {
            direction = ScriptDirection.TraditionalToSimplified;
            return true;
        }

        string normalized = to!.Trim().ToLowerInvariant();
        if (normalized == "simplified")
        {
            direction = ScriptDirection.TraditionalToSimplified;
            return true;
        }

        if (normalized == "traditional")
        {
            direction = ScriptDirection.SimplifiedToTraditional;
            return true;
        }

        error = $"无效的 --to 值 '{to}'；可选 simplified（繁体→简体）或 traditional（简体→繁体）。";
        return false;
    }
}
