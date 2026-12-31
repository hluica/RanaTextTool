namespace RanaTextTool.Models;

/// <summary>一次文本变换：可选的规范化模块，以及可选的简繁转换方向。</summary>
public sealed record TextTransformPlan(
    NormalizationModules Modules,
    ScriptDirection? ScriptConversion = null);
