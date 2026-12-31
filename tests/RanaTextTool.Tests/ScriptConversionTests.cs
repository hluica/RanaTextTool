using RanaTextTool.Models;
using RanaTextTool.Services;
using RanaTextTool.Services.Interfaces;

namespace RanaTextTool.Tests;

public class ScriptConversionTests
{
    private static readonly OpenCcScriptConverter Converter = new();
    private static readonly TextTransformer Transformer = new(new TextNormalizer(), Converter);

    [Theory]
    [InlineData("汉字转换测试", "漢字轉換測試")]
    [InlineData("头发很黑，发现理发店的发财机会。", "頭髮很黑，發現理髮店的發財機會。")]
    [InlineData("𬴂马", "騑馬")]
    [InlineData("abc 123，。！？", "abc 123，。！？")]
    public void SimplifiedToTraditional_UsesPhrasesAndLeavesOtherTextAlone(string input, string expected)
    {
        Assert.Equal(expected, Converter.ConvertLine(input, ScriptDirection.SimplifiedToTraditional));
    }

    [Theory]
    [InlineData("漢字轉換測試", "汉字转换测试")]
    [InlineData("頭髮很黑，發現理髮店的發財機會。", "头发很黑，发现理发店的发财机会。")]
    [InlineData("驂騑", "骖𬴂")]
    public void TraditionalToSimplified_ConvertsBack(string input, string expected)
    {
        Assert.Equal(expected, Converter.ConvertLine(input, ScriptDirection.TraditionalToSimplified));
    }

    [Fact]
    public void PunctuationIsNotConvertedByDefault()
    {
        string input = "“汉字”转换。";

        string result = Converter.ConvertLine(input, ScriptDirection.SimplifiedToTraditional);

        Assert.Equal("“漢字”轉換。", result);
        Assert.DoesNotContain("「", result);
    }

    [Fact]
    public void EmptyContent_IsReturnedForBothDirections()
    {
        Assert.Equal(string.Empty, Converter.ConvertLine(string.Empty, ScriptDirection.SimplifiedToTraditional));
        Assert.Equal(string.Empty, Converter.ConvertLine(string.Empty, ScriptDirection.TraditionalToSimplified));
    }

    [Fact]
    public void UnknownDirection_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => Converter.ConvertLine("汉", (ScriptDirection)99));
    }

    [Fact]
    public void ConvertOnly_DoesNotNormalizeWhitespaceOrSymbols()
    {
        const string input = "  汉字...  \r\n  发财  ";
        var plan = new TextTransformPlan(NormalizationModules.None, ScriptDirection.SimplifiedToTraditional);

        string result = Transformer.Transform(input, plan, null);

        Assert.Equal("  漢字...  \r\n  發財  ", result);
    }

    [Fact]
    public void ExplicitModules_RunInExistingOrderBeforeConversion()
    {
        const string input = "  头\u200b发...  \n";
        var plan = new TextTransformPlan(
            TestData.Modules("trim,replace"),
            ScriptDirection.SimplifiedToTraditional);

        string result = Transformer.Transform(input, plan, null);

        Assert.Equal("頭髮……\n", result);
    }

    [Fact]
    public void NormalizeOnlyPlan_DoesNotChangeTheScript()
    {
        const string input = "  Ａ１~*# 汉字...  \n";
        var plan = new TextTransformPlan(NormalizationModules.All);

        string result = Transformer.Transform(input, plan, null);

        Assert.Equal("A1〜＊＃ 汉字……\n", result);
    }

    [Fact]
    public void SelectedLines_AreConverted_AndUnselectedLinesAreUntouched()
    {
        const string input = "汉字\n汉字\n";
        var selection = new LineSelection([TestData.Range("[2, 2]")], []);
        var plan = new TextTransformPlan(NormalizationModules.None, ScriptDirection.SimplifiedToTraditional);

        string result = Transformer.Transform(input, plan, selection);

        Assert.Equal("汉字\n漢字\n", result);
    }

    [Fact]
    public void ConversionKeepsLineEndings_AndDoesNotMatchPhrasesAcrossLines()
    {
        const string input = "头发\r\n头\n发\r";
        var plan = new TextTransformPlan(NormalizationModules.None, ScriptDirection.SimplifiedToTraditional);

        string result = Transformer.Transform(input, plan, null);

        Assert.Equal("頭髮\r\n頭\n發\r", result);
    }

    [Fact]
    public void NormalizationRunsBeforeConversion_AndBlankLinesDoNotCallTheConverter()
    {
        var converter = new RecordingScriptConverter();
        var transformer = new TextTransformer(new TextNormalizer(), converter);
        var plan = new TextTransformPlan(TestData.Modules("trim"), ScriptDirection.SimplifiedToTraditional);

        string result = transformer.Transform("  汉字  \n\n  汉字  ", plan, null);

        Assert.Equal("[汉字]\n\n[汉字]", result);
        Assert.Equal(["汉字", "汉字"], converter.Inputs);
        Assert.All(converter.Directions, direction => Assert.Equal(ScriptDirection.SimplifiedToTraditional, direction));
    }

    private sealed class RecordingScriptConverter : IScriptConverter
    {
        public List<string> Inputs { get; } = [];
        public List<ScriptDirection> Directions { get; } = [];

        public string ConvertLine(string content, ScriptDirection direction)
        {
            Inputs.Add(content);
            Directions.Add(direction);
            return $"[{content}]";
        }
    }
}
