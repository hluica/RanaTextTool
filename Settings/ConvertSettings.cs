using System.ComponentModel;

using RanaTextTool.Models;

using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaTextTool.Settings;

/// <summary>convert 命令的设置；方向由 --to、--s2t、--t2s 三选一指定。</summary>
public sealed class ConvertSettings : TextJobSettings
{
    [CommandOption("--to <SCRIPT>")]
    [Description("转换目标：simplified（繁体→简体）或 traditional（简体→繁体）；与 --s2t、--t2s 三选一。")]
    public string? To { get; init; }

    [CommandOption("--s2t")]
    [Description("简体→繁体（简繁转换）；与 --t2s、--to 三选一。")]
    public bool S2T { get; init; }

    [CommandOption("--t2s")]
    [Description("繁体→简体（繁简转换）；与 --s2t、--to 三选一。")]
    public bool T2S { get; init; }

    public override ValidationResult Validate()
    {
        ValidationResult common = base.Validate();
        if (!common.Successful)
        {
            return common;
        }

        return ScriptDirectionOptions.TryResolve(To, S2T, T2S, out _, out string? error)
            ? ValidationResult.Success()
            : ValidationResult.Error(error!);
    }
}
