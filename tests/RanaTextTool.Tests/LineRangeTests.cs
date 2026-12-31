using System.Numerics;

using RanaTextTool.Models;

namespace RanaTextTool.Tests;

public class LineRangeTests
{
    [Theory]
    [InlineData("[1, 12]", 1, 12, true, true)]
    [InlineData("(1, 12)", 1, 12, false, false)]
    [InlineData("(1, 12]", 1, 12, false, true)]
    [InlineData("[1, 12)", 1, 12, true, false)]
    [InlineData("  ( +1 , +12 ] ", 1, 12, false, true)]
    [InlineData("(-1, -2]", -1, -2, false, true)]
    public void ParsesValidRanges(
        string text, long start, long end, bool leftInclusive, bool rightInclusive)
    {
        Assert.True(LineRange.TryParse(text, out LineRange? parsed, out string? error), error);
        Assert.Equal(new BigInteger(start), parsed!.Start);
        Assert.Equal(new BigInteger(end), parsed.End);
        Assert.Equal(leftInclusive, parsed.LeftInclusive);
        Assert.Equal(rightInclusive, parsed.RightInclusive);
    }

    [Theory]
    [InlineData("1, 12")]
    [InlineData("[1, 12")]
    [InlineData("(0, 5)")]
    [InlineData("(1, 0)")]
    [InlineData("(12, 1)")]
    [InlineData("(-13, -2]")]
    [InlineData("(1, -2)")]
    [InlineData("(-2, 1)")]
    [InlineData("(1 12)")]
    [InlineData("")]
    public void RejectsMalformedOrInvalidRanges(string text)
    {
        Assert.False(LineRange.TryParse(text, out LineRange? parsed, out string? error));
        Assert.Null(parsed);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("(1, 100]", 5, 2, 5)]
    [InlineData("[5, 5]", 5, 5, 5)]
    [InlineData("(5, 5)", 5, null, null)]
    [InlineData("[5, 5)", 5, null, null)]
    [InlineData("(5, 5]", 5, null, null)]
    [InlineData("(-2, -13]", 20, 8, 18)]
    [InlineData("[-1, -2]", 5, 4, 5)]
    [InlineData("(-1, -2)", 5, null, null)]
    [InlineData("(1, 999999999999999999999999999999]", 5, 2, 5)]
    public void ResolvesAndClipsRanges(string text, int lineCount, int? low, int? high)
    {
        LineRange range = TestData.Range(text);
        (int Low, int High)? resolved = range.Resolve(lineCount);

        if (low is null)
        {
            Assert.Null(resolved);
        }
        else
        {
            Assert.Equal((low.Value, high!.Value), resolved!.Value);
        }
    }

    [Fact]
    public void LineSelection_UnionsIncludes_ThenExcludes()
    {
        var selection = new LineSelection(
            [TestData.Range("[1, 5]"), TestData.Range("(10, 20]"), TestData.Range("[4, 7]")],
            [TestData.Range("[3, 5]")]);

        Assert.Equal(new[] { (1, 2), (6, 7), (11, 20) }, selection.Resolve(20));
        Assert.Equal(new[] { (1, 2), (6, 7), (11, 15) }, selection.Resolve(15));
        Assert.Equal(new[] { (1, 2), (6, 7) }, selection.Resolve(10));
        Assert.Empty(selection.Resolve(0));
    }

    [Fact]
    public void LineSelection_WithoutIncludes_StartsFromWholeFile()
    {
        var selection = new LineSelection([], [TestData.Range("[3, 4]")]);
        Assert.Equal(new[] { (1, 2), (5, 6) }, selection.Resolve(6));
    }

    [Fact]
    public void LineSelection_MergesAdjacentIntervals()
    {
        var selection = new LineSelection(
            [TestData.Range("[1, 2]"), TestData.Range("[3, 4]")],
            []);
        Assert.Equal(new[] { (1, 4) }, selection.Resolve(6));
    }

    [Fact]
    public void HugeEndpoints_AreClampedRatherThanOverflowing()
    {
        LineRange range = TestData.Range("(1, 999999999999999999999999999999999999]");
        Assert.Equal((2, 100), range.Resolve(100));
    }
}
