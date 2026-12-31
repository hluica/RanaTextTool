using System.ComponentModel;

using Spectre.Console.Cli;

namespace RanaTextTool.Settings;

/// <summary>恢复命令的独立设置；只接受状态和预览开关，不接受任何目标路径或写法选项。</summary>
public sealed class FuckSettings : CommandSettings
{
    [CommandOption("--status")]
    [Description("只读显示当前备份路径、最近一次备份的提交时间、原命令和原始参数。")]
    public bool Status { get; init; }

    [CommandOption("--dry-run")]
    [Description("只列出恢复将执行的目录和文件操作，不修改文件。")]
    public bool DryRun { get; init; }
}
