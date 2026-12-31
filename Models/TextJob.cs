namespace RanaTextTool.Models;

/// <summary>一个经过输出映射和冲突检查的文件任务。</summary>
public sealed record TextJob(string SourcePath, string DestinationPath, bool InPlace);

/// <summary>有序任务计划；DiffReportPath 为 null 表示没有报告文件（diff 直接到 stdout）。</summary>
public sealed record JobPlan(IReadOnlyList<TextJob> Jobs, string? DiffReportPath);
