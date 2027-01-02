using System.Numerics;

using RanaTextTool.Models;
using RanaTextTool.Services;
using RanaTextTool.Utils;

namespace RanaTextTool.Tests;

public class TextNormalizerTests
{
    private static readonly TextTransformer Transformer = new(new TextNormalizer(), new OpenCcScriptConverter());

    private static string Normalize(string input, NormalizationModules modules, LineSelection? selection = null)
        => Transformer.Transform(input, new TextTransformPlan(modules), selection);

    [Fact]
    public void Document_ModuleExamples()
    {
        const string INPUT = "  \u200bＡ１~*# 标题...  \u200b ";

        var cases = new (string[] Groups, string Expected)[]
        {
            (["trim_zw"], "  Ａ１~*# 标题...   "),
            (["trim_start"], "Ａ１~*# 标题...   "),
            (["trim_end"], "  Ａ１~*# 标题..."),
            (["trim"], "Ａ１~*# 标题..."),
            (["trim_start", "fwidth"], "A1~*# 标题...   "),
            (["trim_end", "replace"], "  Ａ１〜＊＃ 标题……"),
            (["fwidth"], "  \u200bA1~*# 标题...  \u200b "),
            (["replace"], "  \u200bＡ１〜＊＃ 标题……  \u200b "),
            ([], "A1〜＊＃ 标题……"),
        };

        foreach ((string[] groups, string expected) in cases)
        {
            var modules = TestData.Modules(groups);
            Assert.Equal(expected, Normalize(INPUT, modules, null));
        }
    }

    [Fact]
    public void Document_CombinedExample()
    {
        const string INPUT = "  \t ~*# Ａ１标题...  \n　　第一段。。第二句";
        const string EXPECTED = "〜＊＃ A1标题……\n第一段……第二句";

        Assert.Equal(EXPECTED, Normalize(INPUT, TestData.Modules(), null));
    }

    [Fact]
    public void ModuleClosure_MatchesDocumentedHierarchy()
    {
        Assert.Equal(TestData.Modules("trim"), TestData.Modules("trim_start", "trim_end", "trim_zw"));
        Assert.Equal(TestData.Modules("trim"), TestData.Modules("trim"));
        Assert.Equal(TestData.Modules("trim_start"), TestData.Modules("trim_start", "trim_zw"));
        Assert.Equal(TestData.Modules("trim_end"), TestData.Modules("trim_end", "trim_zw"));
        Assert.Equal(NormalizationModules.All, TestData.Modules());
        Assert.Equal(NormalizationModules.All, TestData.Modules("all"));
        Assert.Equal(TestData.Modules("trim_start", "fwidth"), TestData.Modules("fwidth,trim_start"));
        Assert.Equal(TestData.Modules("replace", "trim"), TestData.Modules("replace，trim"));
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("replace,,fwidth")]
    [InlineData("")]
    public void InvalidModuleName_ThrowsUsageException(string group) => Assert.Throws<UsageException>(() => TestData.Modules(group));

    [Fact]
    public void TrimStart_ImpliesZeroWidthCleanup_OnWholeLine()
    {
        const string INPUT = "  \u200bHello\u200b  ";
        var modules = TestData.Modules("trim_start");

        Assert.Equal("Hello  ", Normalize(INPUT, modules, null));
    }

    [Fact]
    public void TrimZeroWidth_RemovesItEverywhere_ButKeepsAttachedCharacters()
    {
        const string FAMILY = "👨‍👩‍👧‍👦";
        const string HEART = "❤️";
        const string COMBINING = "e\u0301";
        const string INPUT = "\u200b\u200dabc\u200b " + FAMILY + " " + HEART + " " + COMBINING + "\u200b";
        var modules = TestData.Modules("trim_zw");

        string result = Normalize(INPUT, modules, null);

        Assert.Equal("abc " + FAMILY + " " + HEART + " " + COMBINING, result);
        Assert.True(TextSemantics.StripStrayZeroWidth("\u200d").Length == 0);
        Assert.Equal("a\u200db", TextSemantics.StripStrayZeroWidth("a\u200db"));
        Assert.Equal("ab", TextSemantics.StripStrayZeroWidth("a\U0001D173b"));
        Assert.Equal("a\U000E0061", TextSemantics.StripStrayZeroWidth("a\U000E0061"));
    }

    [Fact]
    public void Trim_RemovesControlsAndOtherInvisibleCharacters()
    {
        const string CONTROLS =
            "\u0000\u0001\u0007\u0008\u000B\u000C\u000E\u001B\u001F\u007F\u0080\u0085\u009F";
        const string INPUT = " a" + CONTROLS + "b\uFFFCc\uFFF9d\uFFFBe\U00013430f\u17B4g ";
        var modules = TestData.Modules("trim");

        Assert.Equal("abcdefg", Normalize(INPUT, modules, null));
        Assert.Equal("Hello  ", Normalize(" \uFFFC\u0000Hello  ", TestData.Modules("trim_start"), null));
        Assert.Equal("\\ufffc\\u0000", TextSemantics.EscapeForDiff("\uFFFC\u0000"));
    }

    [Fact]
    public void Trim_KeepsTabAndVisibleReplacementCharacter()
    {
        var modules = TestData.Modules("trim");

        Assert.Equal("A\tB", Normalize("\tA\tB\t", modules, null));
        Assert.Equal("a\uFFFD\u00A0b", Normalize(" a\uFFFD\u00A0b ", modules, null));
    }

    [Fact]
    public void Trim_UsesNativeUnicodeWhitespace()
    {
        const string INPUT = "\t\u3000\u00a0x\f ";
        var modules = TestData.Modules("trim");

        Assert.Equal("x", Normalize(INPUT, modules, null));
    }

    [Fact]
    public void Replace_HandlesMixedRuns_AndDoesNotTouchSinglesOrExistingEllipsis()
    {
        var modules = TestData.Modules("replace");

        Assert.Equal("a……b。c……d", Normalize("a...b。c..d", modules, null));
        Assert.Equal("a.b……c", Normalize("a.b....c", modules, null));
        Assert.Equal("……", Normalize("……", modules, null));
        Assert.Equal("……", Normalize("。。", modules, null));
    }

    [Fact]
    public void Replace_TreatsFullwidthFullStopAsEllipsisTrigger()
    {
        var modules = TestData.Modules("replace");

        Assert.Equal("……", Normalize("．．", modules, null));
        Assert.Equal("a……b", Normalize("a．．b", modules, null));
        Assert.Equal("……", Normalize(".．。", modules, null));
        Assert.Equal("a．b", Normalize("a．b", modules, null));
        Assert.Equal("……", Normalize("．.。．．", modules, null));
        Assert.Equal("a.\r\n．b", Normalize("a.\r\n．b", modules, null));
    }

    [Fact]
    public void Replace_TreatsCommaAndMiddleDotAsEllipsisTriggers()
    {
        var modules = TestData.Modules("replace");

        Assert.Equal("……", Normalize("，，", modules, null));
        Assert.Equal("a……b", Normalize("a,,b", modules, null));
        Assert.Equal("a……b", Normalize("a··b", modules, null));
        Assert.Equal("……", Normalize(",，·", modules, null));
        Assert.Equal("……", Normalize(",，·.。．", modules, null));
        Assert.Equal("a……b", Normalize("a.·,b", modules, null));
    }

    [Fact]
    public void Replace_KeepsSingleCommaAndMiddleDot_AndDoesNotJoinAcrossLines()
    {
        var modules = TestData.Modules("replace");

        Assert.Equal("a,b", Normalize("a,b", modules, null));
        Assert.Equal("a，b", Normalize("a，b", modules, null));
        Assert.Equal("a·b", Normalize("a·b", modules, null));
        Assert.Equal("……,", Normalize("……,", modules, null));
        Assert.Equal(",……", Normalize(",……", modules, null));
        Assert.Equal("a,\r\n·b", Normalize("a,\r\n·b", modules, null));
    }

    [Fact]
    public void Replace_KeepsExistingEllipsisAndSingleFullwidthFullStop()
    {
        var modules = TestData.Modules("replace");

        Assert.Equal("……．", Normalize("……．", modules, null));
        Assert.Equal("．……", Normalize("．……", modules, null));
        Assert.Equal("％％", Normalize("％％", modules, null));
    }

    [Fact]
    public void Replace_DoesNotJoinAcrossLineEndings()
    {
        var modules = TestData.Modules("replace");

        Assert.Equal("a.\r\n.b", Normalize("a.\r\n.b", modules, null));
    }

    [Fact]
    public void Replace_CollapsesConsecutivePercents()
    {
        var modules = TestData.Modules("replace");

        Assert.Equal("%", Normalize("%%", modules, null));
        Assert.Equal("%", Normalize("%%%", modules, null));
        Assert.Equal("a%b", Normalize("a%%%%b", modules, null));
        Assert.Equal("%a%", Normalize("%a%", modules, null));
        Assert.Equal("%……%", Normalize("%%...%%", modules, null));
        Assert.Equal("％％", Normalize("％％", modules, null));
    }

    [Fact]
    public void Replace_PercentRunDoesNotCrossLineEndings()
    {
        var modules = TestData.Modules("replace");

        Assert.Equal("a%\r\n%b", Normalize("a%\r\n%b", modules, null));
    }

    [Fact]
    public void Replace_MapsUnderscoreAndDollarToFullwidth()
    {
        var modules = TestData.Modules("replace");

        Assert.Equal("＿＄", Normalize("_$", modules, null));
        Assert.Equal("＿＄", Normalize("＿＄", modules, null));
        Assert.Equal("a_b$c", Normalize("a_b$c", TestData.Modules("trim"), null));
    }

    [Fact]
    public void Fwidth_OnlyMapsTheThreeFullwidthRanges()
    {
        var modules = TestData.Modules("fwidth");

        Assert.Equal("A1z9！？～＠＿－＋，．：；",
            Normalize("Ａ１ｚ９！？～＠＿－＋，．：；", modules, null));
    }

    [Fact]
    public void LineEndings_ArePreservedExactly_WithoutAddingTrailingEmptyLine()
    {
        const string INPUT = " a \r\nb \n c\rd ";
        var modules = TestData.Modules("trim");

        Assert.Equal("a\r\nb\nc\rd", Normalize(INPUT, modules, null));
        Assert.Equal(string.Empty, Normalize(string.Empty, TestData.Modules(), null));
        Assert.Equal("a\r\n\r\n", Normalize("a\r\n\r\n", TestData.Modules("trim"), null));
    }

    [Fact]
    public void VerticalTabAndLineSeparator_AreNotNewLineSplits()
    {
        _ = Assert.Single(LineSplitter.Split("a\vb"));
        _ = Assert.Single(LineSplitter.Split("a\u2028b"));

        var modules = TestData.Modules("trim");
        Assert.Equal("a b", Normalize(" a \vb ", modules, null));
        Assert.Equal("ab", Normalize(" a\vb ", modules, null));
        Assert.Equal("a\u2028b", Normalize(" a\u2028b ", modules, null));
    }

    [Fact]
    public void LineSelection_LeavesUnselectedLinesCompletelyUntouched()
    {
        const string INPUT = " a \n b \n c \n d \n e ";
        var selection = new LineSelection(
            [TestData.Range("(1, 3]"), TestData.Range("[5, 5]")],
            [TestData.Range("[2, 2]")]);

        string result = Normalize(INPUT, TestData.Modules("trim"), selection);

        Assert.Equal(" a \n b \nc\n d \ne", result);
    }

    [Fact]
    public void NegativeRanges_WorkAndClippedOutOfBoundsRangesDoNotThrow()
    {
        const string INPUT = "a\nb\nc\nd\ne";
        var selection = new LineSelection(
            [TestData.Range("[-1, -2]")],
            [TestData.Range("(-2, -3]")]);
        // [-1,-2] resolves to original lines 4–5；(-2,-3] resolves to line 3（不选中）。
        Assert.Equal(INPUT, Normalize(INPUT, TestData.Modules("trim"), selection));

        var huge = new LineSelection(
            [new LineRange(BigInteger.Parse("1"), BigInteger.Parse("999999999999999999999999"), true, true)],
            []);
        Assert.Equal("a\nb\nc\nd\ne", Normalize(INPUT, TestData.Modules("trim"), huge));
    }

    [Fact]
    public void EmptySelection_LeavesWholeTextUnchanged()
    {
        const string INPUT = " a \n b ";
        var selection = new LineSelection([TestData.Range("(1, 1)")], []);

        Assert.Equal(INPUT, Normalize(INPUT, TestData.Modules("trim"), selection));
        Assert.Equal(string.Empty, Normalize(string.Empty, TestData.Modules(), selection));
    }
}
