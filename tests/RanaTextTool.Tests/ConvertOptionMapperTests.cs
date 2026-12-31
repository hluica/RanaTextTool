using RanaTextTool.Models;
using RanaTextTool.Services;
using RanaTextTool.Settings;

namespace RanaTextTool.Tests;

public class ConvertOptionMapperTests
{
    [Fact]
    public void Convert_DefaultsToNoNormalization_AndSetsKindAndDirection()
    {
        TextJobRequest request = OptionMapper.CreateRequest(new ConvertSettings
        {
            Inputs = ["x.txt"],
            S2T = true,
        });

        Assert.Equal(TextJobKind.Convert, request.Kind);
        Assert.Equal(NormalizationModules.None, request.Transform.Modules);
        Assert.Equal(ScriptDirection.SimplifiedToTraditional, request.Transform.ScriptConversion);
        Assert.Null(request.Selection);
        Assert.Equal(67, request.Extensions!.Count);
        Assert.False(request.Diff);
        Assert.False(request.DryRun);
    }

    [Fact]
    public void AllThreeDirectionSpellings_ResolveToTargetScript()
    {
        Assert.Equal(
            ScriptDirection.SimplifiedToTraditional,
            OptionMapper.CreateRequest(new ConvertSettings { Inputs = ["x.txt"], S2T = true }).Transform.ScriptConversion);
        Assert.Equal(
            ScriptDirection.TraditionalToSimplified,
            OptionMapper.CreateRequest(new ConvertSettings { Inputs = ["x.txt"], T2S = true }).Transform.ScriptConversion);
        Assert.Equal(
            ScriptDirection.TraditionalToSimplified,
            OptionMapper.CreateRequest(new ConvertSettings { Inputs = ["x.txt"], To = "simplified" }).Transform.ScriptConversion);
        Assert.Equal(
            ScriptDirection.SimplifiedToTraditional,
            OptionMapper.CreateRequest(new ConvertSettings { Inputs = ["x.txt"], To = " TRADITIONAL " }).Transform.ScriptConversion);
    }

    [Fact]
    public void MissingConflictingOrInvalidDirections_AreUsageErrors()
    {
        UsageException missing = Assert.Throws<UsageException>(
            () => OptionMapper.CreateRequest(new ConvertSettings { Inputs = ["x.txt"] }));
        UsageException conflict = Assert.Throws<UsageException>(
            () => OptionMapper.CreateRequest(new ConvertSettings { Inputs = ["x.txt"], S2T = true, T2S = true }));
        UsageException invalid = Assert.Throws<UsageException>(
            () => OptionMapper.CreateRequest(new ConvertSettings { Inputs = ["x.txt"], To = "traditionalish" }));

        Assert.Contains("缺少转换方向", missing.Message);
        Assert.Contains("只能同时指定一个", conflict.Message);
        Assert.Contains("无效的 --to", invalid.Message);
    }

    [Fact]
    public void ExplicitModules_UseExistingClosure_AndAllIncludesEveryNormalizationModule()
    {
        TextJobRequest selected = OptionMapper.CreateRequest(new ConvertSettings
        {
            Inputs = ["x.txt"],
            T2S = true,
            ModuleGroups = ["replace,fwidth", "trim_start"],
        });
        TextJobRequest all = OptionMapper.CreateRequest(new ConvertSettings
        {
            Inputs = ["x.txt"],
            T2S = true,
            ModuleGroups = ["all"],
        });

        Assert.Equal(TestData.Modules("replace,fwidth,trim_start"), selected.Transform.Modules);
        Assert.Equal(NormalizationModules.All, all.Transform.Modules);
        Assert.Equal(ScriptDirection.TraditionalToSimplified, selected.Transform.ScriptConversion);
    }

    [Fact]
    public void SharedOptions_AreMappedForConvert()
    {
        var settings = new ConvertSettings
        {
            Inputs = ["x.txt"],
            T2S = true,
            Output = "out.txt",
            DiffOutput = "changes.diff",
            Recursive = true,
            AllFiles = true,
            DecodeEncoding = "gbk",
            EncodeEncoding = "utf-8-sig",
            Force = true,
            Quiet = true,
            Includes = ["[1, 2]"],
            Excludes = ["[2, 2]"],
        };

        TextJobRequest request = OptionMapper.CreateRequest(settings);

        Assert.True(request.Diff);
        Assert.Equal("changes.diff", request.DiffOutput);
        Assert.Equal("out.txt", request.OutputPath);
        Assert.True(request.Recursive);
        Assert.True(request.AllFiles);
        Assert.Null(request.Extensions);
        Assert.Equal("gbk", request.DecodeEncodingName);
        Assert.Equal("utf-8-sig", request.EncodeEncodingName);
        Assert.True(request.Force);
        Assert.True(request.Quiet);
        Assert.NotNull(request.Selection);
    }

    [Fact]
    public void CommonConflicts_StillApplyToConvert()
    {
        Assert.Throws<UsageException>(() => OptionMapper.CreateRequest(new ConvertSettings
        {
            Inputs = ["x.txt"],
            S2T = true,
            InPlace = true,
            Output = "out.txt",
        }));
    }

    [Fact]
    public void Normalize_RejectsConvertOnlyOptions_AndSuggestsConvert()
    {
        NormalizeSettings[] settings =
        [
            new() { Inputs = ["x.txt"], To = "traditional" },
            new() { Inputs = ["x.txt"], S2T = true },
            new() { Inputs = ["x.txt"], T2S = true },
        ];

        foreach (NormalizeSettings item in settings)
        {
            UsageException exception = Assert.Throws<UsageException>(() => OptionMapper.CreateRequest(item));
            Assert.Contains("convert 命令专用选项", exception.Message);
            Assert.Contains("请更换为 convert 命令", exception.Message);
            Assert.False(item.Validate().Successful);
        }
    }

    [Fact]
    public void ConvertSettings_Validate_ChecksDirectionAndCommonOptions()
    {
        Assert.True(new ConvertSettings { Inputs = ["x.txt"], S2T = true }.Validate().Successful);
        Assert.False(new ConvertSettings { Inputs = ["x.txt"] }.Validate().Successful);
        Assert.False(new ConvertSettings { Inputs = ["x.txt"], To = "nope" }.Validate().Successful);
        Assert.False(new ConvertSettings { Inputs = ["x.txt"], S2T = true, T2S = true }.Validate().Successful);
    }
}
