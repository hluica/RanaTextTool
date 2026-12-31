using System.Text.RegularExpressions;

using RanaTextTool.Services;

namespace RanaTextTool.Tests;

public class UnifiedDiffServiceTests
{
    private static readonly UnifiedDiffService Service = new();

    [Fact]
    public void UsesUnifiedHeadersAndThreeContextLines()
    {
        string before = "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\nk\n";
        string after = "a\nB\nc\nd\ne\nf\ng\nh\ni\nJ\nk\n";

        string diff = Service.Format("dir/file.txt", before, after);
        string[] lines = diff.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("--- a/dir/file.txt", lines[0]);
        Assert.Equal("+++ b/dir/file.txt", lines[1]);
        Assert.Equal(2, lines.Count(l => l.StartsWith("@@", StringComparison.Ordinal)));
        Assert.Contains("@@ -1,5 +1,5 @@", lines);
        Assert.Contains("@@ -7,5 +7,5 @@", lines);
        Assert.Contains("-b", lines);
        Assert.Contains("+B", lines);
        Assert.Contains("-j", lines);
        Assert.Contains("+J", lines);
        Assert.Contains(" c", lines);
        Assert.Contains(" i", lines);
        Assert.DoesNotContain('\r', diff);
        Assert.EndsWith("\n", diff, StringComparison.Ordinal);
        Assert.Equal(16, lines.Length);
    }

    [Fact]
    public void InsertionAndDeletionRangesAreValid()
    {
        string inserted = Service.Format("x", "", "new\n");
        Assert.Equal(
            "--- a/x\n+++ b/x\n@@ -1,0 +1,1 @@\n+new\n",
            inserted);

        string deleted = Service.Format("x", "old\n", "");
        Assert.Equal(
            "--- a/x\n+++ b/x\n@@ -1,1 +1,0 @@\n-old\n",
            deleted);

        string insertionWithContext = Service.Format("x", "a\n", "new\na\n");
        Assert.Equal(
            "--- a/x\n+++ b/x\n@@ -1,1 +1,2 @@\n+new\n a\n",
            insertionWithContext);
    }

    [Fact]
    public void EmptyLinesAndBlankOnlyFilesKeepExactLineCounts()
    {
        Assert.Equal(
            "--- a/x\n+++ b/x\n@@ -1,1 +1,0 @@\n-\n",
            Service.Format("x", "\n", ""));
        Assert.Equal(
            "--- a/x\n+++ b/x\n@@ -1,0 +1,1 @@\n+\n",
            Service.Format("x", "", "\n"));
        Assert.Equal(
            "--- a/x\n+++ b/x\n@@ -1,1 +1,2 @@\n a\n+\n",
            Service.Format("x", "a\n", "a\n\n"));
        Assert.Equal(
            "--- a/x\n+++ b/x\n@@ -1,5 +1,5 @@\n a\n \n-b\n+B\n \n c\n",
            Service.Format("x", "a\n\nb\n\nc\n", "a\n\nB\n\nc\n"));
    }

    [Fact]
    public void EqualTextAndLineEndingOnlyChangesProduceNoDiff()
    {
        Assert.Equal(string.Empty, Service.Format("x", "a\nb\n", "a\nb\n"));
        Assert.Equal(string.Empty, Service.Format("x", "a\r\nb", "a\nb"));
        Assert.Equal(string.Empty, Service.Format("x", "a", "a\n"));
        Assert.Equal(string.Empty, Service.Format("x", "", ""));
    }

    [Fact]
    public void EscapesInvisibleAndControlCharacters_ButKeepsTabs()
    {
        string diff = Service.Format("x", "a\u200bb\tc\n", "ab\tc\n");

        Assert.Contains("--- a/x\n+++ b/x\n", diff);
        Assert.Contains("-a\\u200bb\tc\n", diff);
        Assert.Contains("+ab\tc\n", diff);
        Assert.Contains("\\U000e0061", Service.Format("x", "a\U000E0061\n", "a\n"));
    }

    [Fact]
    public void ChangesWithinDoubleContextMergeIntoOneHunk()
    {
        string before = "a\nb\nc\nd\ne\nf\ng\nh\ni\n";
        string after = "a\nb\nC\nd\ne\nf\ng\nh\nI\n";

        string diff = Service.Format("x", before, after);

        Assert.Single(diff.Split('\n'), l => l.StartsWith("@@", StringComparison.Ordinal));
        Assert.Contains("@@ -1,9 +1,9 @@", diff);
    }

    [Fact]
    public void LargeDiffKeepsMidFileEqualLines_InsteadOfFallingBackToWholeReplacement()
    {
        var beforeLines = new List<string>();
        var afterLines = new List<string>();
        for (int i = 0; i < 1000; i++)
        {
            beforeLines.Add("old-" + i + "-1");
            beforeLines.Add("old-" + i + "-2");
            afterLines.Add("new-" + i + "-1");
            afterLines.Add("new-" + i + "-2");
            for (int j = 0; j < 2; j++)
            {
                string equal = "equal-" + i + "-" + j;
                beforeLines.Add(equal);
                afterLines.Add(equal);
            }
        }

        string before = string.Join("\n", beforeLines) + "\n";
        string after = string.Join("\n", afterLines) + "\n";
        string diff = Service.Format("big.txt", before, after);

        // 旧实现的 64MiB Myers 追踪上限会在此退化为整段替换，丢掉中间的 equal 行。
        Assert.Contains("\n equal-500-0\n", diff);
        Assert.Contains("\n equal-999-1\n", diff);
        Assert.True(diff.Split('\n').Count(l => l.StartsWith(" ", StringComparison.Ordinal)) > 1000);
    }

    [Fact]
    public void RandomDiffs_ApplyToOldTextAndProduceNewText()
    {
        var random = new Random(20261219);
        string[] alphabet = ["", "a", "b", "c", "same", "10"];

        for (int iteration = 0; iteration < 160; iteration++)
        {
            List<string> oldLines = Enumerable.Range(0, random.Next(0, 20))
                .Select(_ => alphabet[random.Next(alphabet.Length)])
                .ToList();
            List<string> newLines = Enumerable.Range(0, random.Next(0, 20))
                .Select(_ => alphabet[random.Next(alphabet.Length)])
                .ToList();

            string diff = Service.Format("f", ToText(oldLines), ToText(newLines));

            if (oldLines.SequenceEqual(newLines))
            {
                Assert.Equal(string.Empty, diff);
                continue;
            }

            Assert.NotEqual(string.Empty, diff);
            Assert.Equal(newLines, ApplyUnifiedDiff(oldLines, diff));
        }
    }

    private static string ToText(IReadOnlyList<string> lines)
        => lines.Count == 0 ? string.Empty : string.Join("\n", lines) + "\n";

    private static List<string> ApplyUnifiedDiff(IReadOnlyList<string> oldLines, string diff)
    {
        string[] lines = diff.Split('\n');
        Assert.Equal("", lines[^1]);
        lines = lines[..^1];
        Assert.StartsWith("--- a/f", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("+++ b/f", lines[1], StringComparison.Ordinal);

        var hunkHeader = new Regex(
            @"^@@ -(?<oldStart>\d+)(?:,(?<oldCount>\d+))? \+(?<newStart>\d+)(?:,(?<newCount>\d+))? @@$",
            RegexOptions.CultureInvariant);
        var produced = new List<string>();
        int oldCursor = 0;
        int index = 2;

        while (index < lines.Length)
        {
            Match match = hunkHeader.Match(lines[index]);
            Assert.True(match.Success, "Invalid hunk header: " + lines[index]);
            index++;

            int oldStart = int.Parse(match.Groups["oldStart"].Value);
            int oldCount = match.Groups["oldCount"].Success ? int.Parse(match.Groups["oldCount"].Value) : 1;
            int newCount = match.Groups["newCount"].Success ? int.Parse(match.Groups["newCount"].Value) : 1;
            int targetOldIndex = Math.Max(0, oldStart - 1);

            while (oldCursor < targetOldIndex)
            {
                produced.Add(oldLines[oldCursor++]);
            }

            int consumedOld = 0;
            int consumedNew = 0;
            while (consumedOld < oldCount || consumedNew < newCount)
            {
                Assert.True(index < lines.Length, "Truncated hunk.");
                string line = lines[index++];
                Assert.NotEqual(0, line.Length);
                char prefix = line[0];
                string content = line[1..];

                if (prefix is ' ' or '-')
                {
                    Assert.True(oldCursor < oldLines.Count);
                    Assert.Equal(oldLines[oldCursor], content);
                    oldCursor++;
                    consumedOld++;
                }

                if (prefix is ' ' or '+')
                {
                    produced.Add(content);
                    consumedNew++;
                }
                else if (prefix != '-')
                {
                    Assert.Fail("Unexpected diff body prefix: " + prefix);
                }
            }

            Assert.Equal(oldCount, consumedOld);
            Assert.Equal(newCount, consumedNew);
        }

        while (oldCursor < oldLines.Count)
        {
            produced.Add(oldLines[oldCursor++]);
        }

        return produced;
    }
}
