using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaTextTool.Settings;

/// <summary>normalize 命令的选项；仅接住 convert 专用方向选项并提示更换命令，不在帮助中显示。</summary>
public sealed class NormalizeSettings : TextJobSettings
{
    [CommandOption("--to <SCRIPT>", IsHidden = true)]
    public string? To { get; init; }

    [CommandOption("--s2t", IsHidden = true)]
    public bool S2T { get; init; }

    [CommandOption("--t2s", IsHidden = true)]
    public bool T2S { get; init; }

    public string? GetConvertOnlyOptionError()
    {
        if (To is not null)
        {
            return "--to 是 convert 命令专用选项；请更换为 convert 命令：RanaTextTool convert <INPUT...> --to <simplified|traditional> [选项]。";
        }

        if (S2T)
        {
            return "--s2t 是 convert 命令专用选项；请更换为 convert 命令：RanaTextTool convert <INPUT...> --s2t [选项]。";
        }

        if (T2S)
        {
            return "--t2s 是 convert 命令专用选项；请更换为 convert 命令：RanaTextTool convert <INPUT...> --t2s [选项]。";
        }

        return null;
    }

    public override ValidationResult Validate()
    {
        string? convertOnlyError = GetConvertOnlyOptionError();
        if (convertOnlyError is not null)
        {
            return ValidationResult.Error(convertOnlyError);
        }

        return base.Validate();
    }
}
