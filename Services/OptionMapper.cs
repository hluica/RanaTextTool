using RanaTextTool.Models;
using RanaTextTool.Settings;

namespace RanaTextTool.Services;

/// <summary>把 Spectre 绑定的原始设置转换为已解析的文本作业请求。</summary>
public static class OptionMapper
{
    public static TextJobRequest CreateRequest(NormalizeSettings settings)
    {
        string? convertOnlyError = settings.GetConvertOnlyOptionError();
        if (convertOnlyError is not null)
        {
            throw new UsageException(convertOnlyError);
        }

        ValidateCommon(settings);
        NormalizationModules modules = NormalizationModules.FromOptionGroups(settings.ModuleGroups);
        return BuildRequest(settings, new TextTransformPlan(modules), TextJobKind.Normalize);
    }

    public static TextJobRequest CreateRequest(ConvertSettings settings)
    {
        ValidateCommon(settings);
        if (!ScriptDirectionOptions.TryResolve(
                settings.To, settings.S2T, settings.T2S, out ScriptDirection direction, out string? error))
        {
            throw new UsageException(error ?? "无效的转换方向。");
        }

        NormalizationModules modules = NormalizationModules.FromOptionGroups(
            settings.ModuleGroups, NormalizationModules.None);
        return BuildRequest(settings, new TextTransformPlan(modules, direction), TextJobKind.Convert);
    }

    private static void ValidateCommon(TextJobSettings settings)
    {
        if (settings.Inputs.Length == 0)
        {
            throw new UsageException("至少需要一个输入文件或目录。");
        }

        if (settings.InPlace && (settings.Output is not null || settings.OutDir is not null))
        {
            throw new UsageException("--in-place 不能与 --output/--outdir 同时使用。");
        }

        if (settings.Output is not null && settings.OutDir is not null)
        {
            throw new UsageException("--output 与 --outdir 不能同时使用。");
        }

        if (settings.Ext is not null && settings.AllFiles)
        {
            throw new UsageException("--ext 与 --all-files 不能同时使用。");
        }

        if (settings.Inputs.Length > 1 && settings.Output is not null)
        {
            throw new UsageException("--output 仅用于单个文件输入；批量处理请使用 --outdir。");
        }
    }

    private static TextJobRequest BuildRequest(
        TextJobSettings settings,
        TextTransformPlan transform,
        TextJobKind kind)
    {
        List<LineRange> includes = ParseRanges(settings.Includes);
        List<LineRange> excludes = ParseRanges(settings.Excludes);
        LineSelection? selection = LineSelection.CreateOrNull(includes, excludes);
        IReadOnlySet<string>? extensions = ExtensionFilter.Parse(settings.Ext, settings.AllFiles);
        bool diff = settings.Diff || settings.DiffOutput is not null;

        return new TextJobRequest
        {
            Inputs = settings.Inputs,
            Transform = transform,
            Kind = kind,
            Selection = selection,
            DecodeEncodingName = settings.DecodeEncoding,
            EncodeEncodingName = settings.EncodeEncoding,
            InPlace = settings.InPlace,
            Recursive = settings.Recursive,
            AllFiles = settings.AllFiles,
            Force = settings.Force,
            DryRun = settings.DryRun,
            Diff = diff,
            Quiet = settings.Quiet,
            OutputPath = settings.Output,
            OutputDirectory = settings.OutDir,
            Extensions = extensions,
            DiffOutput = settings.DiffOutput,
        };
    }

    private static List<LineRange> ParseRanges(IReadOnlyList<string> rawValues)
    {
        var ranges = new List<LineRange>(rawValues.Count);
        foreach (string raw in rawValues)
        {
            if (!LineRange.TryParse(raw, out LineRange? range, out string? error))
            {
                throw new UsageException(error ?? $"无效的行区间 '{raw}'");
            }

            ranges.Add(range!);
        }

        return ranges;
    }
}
