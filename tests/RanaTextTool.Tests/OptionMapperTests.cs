using RanaTextTool.Models;
using RanaTextTool.Services;
using RanaTextTool.Settings;

namespace RanaTextTool.Tests;

public class OptionMapperTests
{
    private static NormalizeSettings Settings(params string[] inputs)
        => new() { Inputs = inputs };

    [Fact]
    public void Defaults_EnableAllModules_DefaultExtensions_NoSelection()
    {
        TextJobRequest request = OptionMapper.CreateRequest(Settings("x.txt"));

        Assert.Equal(NormalizationModules.All, request.Transform.Modules);
        Assert.Null(request.Selection);
        Assert.NotNull(request.Extensions);
        Assert.Equal(67, request.Extensions!.Count);
        Assert.True(request.Extensions.Contains(".txt"));
        Assert.True(request.Extensions.Contains(".md"));
        Assert.False(request.Diff);
        Assert.False(request.DryRun);
        Assert.Null(request.DecodeEncodingName);
        Assert.Null(request.EncodeEncodingName);
    }

    [Fact]
    public void DecodeAndEncodeOptions_AreMappedIndependently()
    {
        TextJobRequest request = OptionMapper.CreateRequest(new NormalizeSettings
        {
            Inputs = ["x.txt"],
            DecodeEncoding = "gbk",
            EncodeEncoding = "utf-8-sig",
        });

        Assert.Equal("gbk", request.DecodeEncodingName);
        Assert.Equal("utf-8-sig", request.EncodeEncodingName);
    }

    [Fact]
    public void Modules_RepeatedAndCommaSeparatedGroups_AreUnionedAndExpanded()
    {
        NormalizeSettings settings = new()
        {
            Inputs = ["x.txt"],
            ModuleGroups = ["replace,fwidth", "trim_start"],
        };

        TextJobRequest request = OptionMapper.CreateRequest(settings);

        Assert.Equal(TestData.Modules("replace,fwidth,trim_start"), request.Transform.Modules);
    }

    [Fact]
    public void DiffOutput_EnablesDiffMode_AndRetainsOutputPath()
    {
        NormalizeSettings settings = new()
        {
            Inputs = ["x.txt"],
            DiffOutput = "changes.diff",
            Output = "out.txt",
        };

        TextJobRequest request = OptionMapper.CreateRequest(settings);

        Assert.True(request.Diff);
        Assert.Equal("changes.diff", request.DiffOutput);
        Assert.Equal("out.txt", request.OutputPath);
    }

    [Fact]
    public void AllFiles_ProducesNoExtensionFilter()
    {
        TextJobRequest request = OptionMapper.CreateRequest(new NormalizeSettings
        {
            Inputs = ["x.txt"],
            AllFiles = true,
        });

        Assert.Null(request.Extensions);
    }

    [Fact]
    public void IncludesAndExcludes_AreParsedIntoSelection()
    {
        NormalizeSettings settings = new()
        {
            Inputs = ["x.txt"],
            Includes = ["[1, 2]", "(10, 20]"],
            Excludes = ["[2, 2]"],
        };

        LineSelection? selection = OptionMapper.CreateRequest(settings).Selection;

        Assert.NotNull(selection);
        Assert.Equal(2, selection!.Includes.Count);
        Assert.Single(selection.Excludes);
    }

    [Fact]
    public void ConflictingOptions_ThrowUsageException()
    {
        Assert.Throws<UsageException>(() => OptionMapper.CreateRequest(new NormalizeSettings
        {
            Inputs = ["x.txt"],
            InPlace = true,
            Output = "out.txt",
        }));
        Assert.Throws<UsageException>(() => OptionMapper.CreateRequest(new NormalizeSettings
        {
            Inputs = ["x.txt"],
            InPlace = true,
            OutDir = "out",
        }));
        Assert.Throws<UsageException>(() => OptionMapper.CreateRequest(new NormalizeSettings
        {
            Inputs = ["x.txt"],
            Output = "out.txt",
            OutDir = "out",
        }));
        Assert.Throws<UsageException>(() => OptionMapper.CreateRequest(new NormalizeSettings
        {
            Inputs = ["x.txt"],
            Ext = ".txt",
            AllFiles = true,
        }));
    }

    [Fact]
    public void MultipleInputsWithOutput_AndInvalidRanges_AreUsageErrors()
    {
        Assert.Throws<UsageException>(() => OptionMapper.CreateRequest(new NormalizeSettings
        {
            Inputs = ["a.txt", "b.txt"],
            Output = "out.txt",
        }));
        Assert.Throws<UsageException>(() => OptionMapper.CreateRequest(new NormalizeSettings
        {
            Inputs = ["a.txt"],
            Includes = ["(3, 1)"],
        }));
        Assert.Throws<UsageException>(() => OptionMapper.CreateRequest(new NormalizeSettings
        {
            Inputs = ["a.txt"],
            Excludes = ["nope"],
        }));
    }

    [Fact]
    public void ExtensionFilter_ParsesWhitespaceCaseAndDots()
    {
        IReadOnlySet<string>? parsed = ExtensionFilter.Parse(" .txt, md, ,.TXT ", allFiles: false);

        Assert.Equal(new HashSet<string>(StringComparer.Ordinal) { ".txt", ".md" }, parsed);
        Assert.Throws<UsageException>(() => ExtensionFilter.Parse(" , ", allFiles: false));
        Assert.Null(ExtensionFilter.Parse("txt", allFiles: true));
    }
}
