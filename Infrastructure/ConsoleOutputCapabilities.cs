namespace RanaTextTool.Infrastructure;

/// <summary>控制台颜色能力探测：只在交互式 stderr、且未禁用颜色时启用 ANSI。</summary>
public static class ConsoleOutputCapabilities
{
    public static bool ShouldUseColor(bool isErrorRedirected, string? noColor, string? term)
    {
        if (isErrorRedirected)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(noColor))
        {
            return false;
        }

        return !string.Equals(term, "dumb", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>按当前 stderr 的终端与 NO_COLOR／TERM 环境判断是否启用颜色。</summary>
    public static bool DetectForStderr()
        => ShouldUseColor(
            Console.IsErrorRedirected,
            Environment.GetEnvironmentVariable("NO_COLOR"),
            Environment.GetEnvironmentVariable("TERM"));

    /// <summary>按当前 stdout 的终端与 NO_COLOR／TERM 环境判断是否启用颜色（帮助输出使用）。</summary>
    public static bool DetectForStdout()
        => ShouldUseColor(
            Console.IsOutputRedirected,
            Environment.GetEnvironmentVariable("NO_COLOR"),
            Environment.GetEnvironmentVariable("TERM"));
}
