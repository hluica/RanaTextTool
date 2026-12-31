namespace RanaTextTool.Models;

public enum TextJobKind
{
    Normalize,
    Convert,
}

/// <summary>已通过语法校验的文本作业请求；路径仍保留用户输入的形态，由计划器解析。</summary>
public sealed record TextJobRequest
{
    public required IReadOnlyList<string> Inputs { get; init; }
    public required TextTransformPlan Transform { get; init; }
    public TextJobKind Kind { get; init; } = TextJobKind.Normalize;
    public LineSelection? Selection { get; init; }
    public string? DecodeEncodingName { get; init; }
    public string? EncodeEncodingName { get; init; }

    public bool InPlace { get; init; }
    public bool Recursive { get; init; }
    public bool AllFiles { get; init; }
    public bool Force { get; init; }
    public bool DryRun { get; init; }
    public bool Diff { get; init; }
    public bool Quiet { get; init; }

    public string? OutputPath { get; init; }
    public string? OutputDirectory { get; init; }
    public IReadOnlySet<string>? Extensions { get; init; }
    public string? DiffOutput { get; init; }
}
