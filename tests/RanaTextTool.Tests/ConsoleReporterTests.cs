using System.Text.RegularExpressions;

using RanaTextTool.Infrastructure;

namespace RanaTextTool.Tests;

public class ConsoleReporterTests
{
    private static string Capture(Action<ConsoleReporter> write, bool useColor)
    {
        using var writer = new StringWriter();
        using var stdout = new MemoryStream();
        var reporter = new ConsoleReporter(writer, stdout, useColor);
        write(reporter);
        return writer.ToString();
    }

    private static void WriteCanonicalLines(ConsoleReporter output)
    {
        output.Info("[OK] note.txt -> note.normalized.txt");
        output.Info("[SAME] same.txt（内容无需改动）");
        output.Info("[SKIP] skip.txt（疑似二进制文件）");
        output.Info("[DRY] dry.txt -> out.txt");
        output.Info("[DIFF] diff.txt（将修改）");
        output.Error("[ERR] bad.txt：无法解码");
        output.Summary("[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。[diff 预览，未修改文本文件]");
    }

    private static string StripAnsi(string text)
        => Regex.Replace(
            text,
            "\\x1B(?:\\[[0-?]*[ -/]*[@-~]|\\][^\\x07\\x1B]*(?:\\x07|\\x1B\\\\))",
            string.Empty);

    [Fact]
    public void PlainOutput_MatchesCanonicalWording_AndContainsNoAnsi()
    {
        string output = Capture(WriteCanonicalLines, useColor: false);

        Assert.Equal(
            "[OK] note.txt -> note.normalized.txt\n"
            + "[SAME] same.txt（内容无需改动）\n"
            + "[SKIP] skip.txt（疑似二进制文件）\n"
            + "[DRY] dry.txt -> out.txt\n"
            + "[DIFF] diff.txt（将修改）\n"
            + "[ERR] bad.txt：无法解码\n"
            + "[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。[diff 预览，未修改文本文件]\n",
            output);
        Assert.DoesNotContain('\u001b', output);
    }

    [Fact]
    public void ColorOutput_AddsAnsiButStripsBackToTheSameText()
    {
        string plain = Capture(WriteCanonicalLines, useColor: false);
        string colored = Capture(WriteCanonicalLines, useColor: true);

        Assert.Contains('\u001b', colored);
        Assert.NotEqual(plain, colored);
        Assert.Equal(plain, StripAnsi(colored));
    }

    [Fact]
    public void Summary_FailureUsesErrorTag_AndColorDoesNotChangeText()
    {
        const string failureSummary = "[ERROR] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 1 个。";
        string plain = Capture(output => output.Summary(failureSummary), useColor: false);
        string colored = Capture(output => output.Summary(failureSummary), useColor: true);

        Assert.Equal(failureSummary + "\n", plain);
        Assert.Contains('\u001b', colored);
        Assert.Equal(plain, StripAnsi(colored));
    }

    [Fact]
    public void ArtifactPath_IsHyperlinkedOnlyWhenItExists_AndOnlyWithColor()
    {
        using var temp = new TempDirectory();
        string existing = temp.WriteFile("out.txt", "x");
        string message = "[OK] in.txt -> " + existing;

        string colored = Capture(output => output.Info(message), useColor: true);
        string plain = Capture(output => output.Info(message), useColor: false);

        Assert.Contains("file://", colored);
        Assert.DoesNotContain("file://", plain);
        Assert.Equal(message + "\n", StripAnsi(colored));
        Assert.Equal(message + "\n", plain);

        string missing = "[OK] in.txt -> " + temp.FileName("missing.txt");
        string missingColored = Capture(output => output.Info(missing), useColor: true);
        Assert.DoesNotContain("file://", missingColored);
        Assert.Equal(missing + "\n", StripAnsi(missingColored));
    }

    [Fact]
    public void PathWithMarkupCharacters_IsEscapedAndLinked()
    {
        using var temp = new TempDirectory();
        string weird = temp.WriteFile("a[red] b.txt", "x");
        string message = "[OK] src.txt -> " + weird;

        string colored = Capture(output => output.Info(message), useColor: true);

        Assert.Contains("file://", colored);
        Assert.Equal(message + "\n", StripAnsi(colored));
    }

    [Fact]
    public void LongMessage_DoesNotWrapOrTruncate()
    {
        string message = new('x', 500);
        string output = Capture(rep => rep.Info(message), useColor: false);

        Assert.Equal(message + "\n", output);
        Assert.Equal(1, output.Count(c => c == '\n'));
    }

    [Fact]
    public void MultilineReason_IsCollapsedToOneLine()
    {
        string output = Capture(
            rep => rep.Error("[ERR] a.txt：line1\nline2\tline3"),
            useColor: false);

        Assert.Equal("[ERR] a.txt：line1 line2 line3\n", output);
    }

    [Fact]
    public void CanceledLine_IsYellowWithoutTag()
    {
        string colored = Capture(rep => rep.Info("已中断。"), useColor: true);

        Assert.Contains('\u001b', colored);
        Assert.Equal("已中断。\n", StripAnsi(colored));
    }

    [Theory]
    [InlineData(true, null, null, false)]
    [InlineData(false, "1", null, false)]
    [InlineData(false, null, "dumb", false)]
    [InlineData(false, null, "DUMB", false)]
    [InlineData(false, "", "xterm-256color", true)]
    [InlineData(false, null, null, true)]
    public void ColorCapability_RespectsRedirectAndEnvironment(
        bool isErrorRedirected,
        string? noColor,
        string? term,
        bool expected)
    {
        Assert.Equal(expected, ConsoleOutputCapabilities.ShouldUseColor(isErrorRedirected, noColor, term));
    }
}