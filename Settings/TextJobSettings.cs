using System.ComponentModel;

using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaTextTool.Settings;

/// <summary>normalize 与 convert 共用的文件作业选项；只做无 I/O 的语法与互斥校验。</summary>
public abstract class TextJobSettings : CommandSettings
{
    private const string SelfRecognizedEncodingNames =
        "utf-8、utf8、utf-8-sig、utf-16、utf16、utf-16-le、utf-16le、utf-16-be、utf-16be、"
        + "utf-32、utf32、utf-32-le、utf-32le、utf-32-be、utf-32be";

    private const string DotNetEncodingDocsUrl =
        "https://learn.microsoft.com/zh-cn/dotnet/api/system.text.encoding?view=net-10.0#list-of-encodings";

    [CommandArgument(0, "<INPUT>")]
    [Description("输入文件或目录；可一次指定多个，目录扫描按自然顺序处理。")]
    public string[] Inputs { get; init; } = [];

    [CommandOption("-i|--in-place")]
    [Description("原地覆盖源文件（原子替换并尽力保留元数据；无写入权限时跳过，--force 可临时授权并恢复原权限）。")]
    public bool InPlace { get; init; }

    [CommandOption("-o|--output <PATH>")]
    [Description("输出文件路径，仅用于单个文件输入；与 --outdir 互斥。")]
    public string? Output { get; init; }

    [CommandOption("--outdir <DIR>")]
    [Description("批量输出目录（保留目录内相对路径）；与 --output 互斥。")]
    public string? OutDir { get; init; }

    [CommandOption("-r|--recursive")]
    [Description("递归处理目录的子目录。")]
    public bool Recursive { get; init; }

    [CommandOption("--ext <LIST>")]
    [Description("目录扫描的扩展名白名单，逗号分隔（如 .txt,.md）；与 --all-files 互斥。")]
    public string? Ext { get; init; }

    [CommandOption("--all-files")]
    [Description("目录扫描时不限制扩展名，但仍跳过隐藏项和疑似二进制文件。")]
    public bool AllFiles { get; init; }

    [CommandOption("-m|--module|--modules <LIST>")]
    [Description("启用指定规范化模块：replace、fwidth、trim、trim_start、trim_end、trim_zw；可重复，可逗号分隔。normalize 未指定时默认全部；convert 未指定时不启用规范化，只做简繁转换。")]
    public string[] ModuleGroups { get; init; } = [];

    [CommandOption("--include|--include-lines|--lines-include <RANGE>")]
    [Description("只处理 RANGE 内的行（可重复，多个区间取并集）；左右括号可混用，如 (1, 12)。")]
    public string[] Includes { get; init; } = [];

    [CommandOption("--exclude|--exclude-lines|--lines-exclude <RANGE>")]
    [Description("不处理 RANGE 内的行（可重复，多个区间取并集）；排除优先于包含。")]
    public string[] Excludes { get; init; } = [];

    [CommandOption("--decode <ENC>")]
    [Description(
        "强制输入解码编码；指定后不做自动识别，并跳过二进制检测。未指定 --encode 时，该编码也用于输出。"
        + "程序自行识别的名称（忽略大小写、首尾空白，并支持下划线写法）："
        + SelfRecognizedEncodingNames + "。其他名称交给 .NET Encoding.GetEncoding；"
        + ".NET 支持的编码名称列表见 Microsoft 官方文档：" + DotNetEncodingDocsUrl + "。")]
    public string? DecodeEncoding { get; init; }

    [CommandOption("--encode <ENC>")]
    [Description(
        "强制输出编码；不影响输入自动识别与二进制检测。未指定时沿用输入编码。"
        + "编码名称规则、程序自行识别的名称列表及 .NET 官方编码列表链接见 --decode；"
        + "其他名称交给 .NET Encoding.GetEncoding。")]
    public string? EncodeEncoding { get; init; }

    [CommandOption("--force")]
    [Description("允许覆盖已存在的另存目标或 diff 报告；允许临时调整读写权限以处理原权限不足的文件（结束后恢复原权限）；不能越过不得覆盖输入的保护。")]
    public bool Force { get; init; }

    [CommandOption("--dry-run")]
    [Description("只显示将修改的文件（不输出 diff），不写入任何文件。")]
    public bool DryRun { get; init; }

    [CommandOption("--diff")]
    [Description("只读预览：列出将修改的文件并输出 unified diff，不修改任何文本文件。")]
    public bool Diff { get; init; }

    [CommandOption("--diff-output|--diff-out <PATH>")]
    [Description("把 diff 报告保存为 UTF-8 文件（自动启用 --diff）；PATH 为 - 时写 stdout。")]
    public string? DiffOutput { get; init; }

    [CommandOption("-q|--quiet")]
    [Description("不打印逐个文件的结果，只显示错误和汇总。")]
    public bool Quiet { get; init; }

    public override ValidationResult Validate()
    {
        if (Inputs.Length == 0)
        {
            return ValidationResult.Error("至少需要一个输入文件或目录。");
        }

        if (InPlace && (Output is not null || OutDir is not null))
        {
            return ValidationResult.Error("--in-place 不能与 --output/--outdir 同时使用。");
        }

        if (Output is not null && OutDir is not null)
        {
            return ValidationResult.Error("--output 与 --outdir 不能同时使用。");
        }

        if (Ext is not null && AllFiles)
        {
            return ValidationResult.Error("--ext 与 --all-files 不能同时使用。");
        }

        if (Inputs.Length > 1 && Output is not null)
        {
            return ValidationResult.Error("--output 仅用于单个文件输入；批量处理请使用 --outdir。");
        }

        return ValidationResult.Success();
    }
}
