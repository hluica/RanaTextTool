using System.Text;

using RanaTextTool.Models;
using RanaTextTool.Services;

namespace RanaTextTool.Tests;

public class RunnerTests
{
    private static TextJobRequest Request(params string[] inputs)
        => new()
        {
            Inputs = inputs,
            Transform = new TextTransformPlan(NormalizationModules.All),
            Extensions = ExtensionFilter.Defaults,
        };

    private static JobPlan Plan(TextJobRequest request)
        => new JobPlanner(new DirectoryScanner()).Build(request);

    private static TextJobRunner Runner(RecordingOutput output)
        => new(
            new TextCodecService(),
            new TextTransformer(new TextNormalizer(), new OpenCcScriptConverter()),
            new UnifiedDiffService(),
            new AtomicFileWriter(new FileMetadataPreserver()),
            output);

    [Fact]
    public void DefaultCopy_WritesEvenWhenContentIsUnchanged()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("same.txt", "already\n");
        var output = new RecordingOutput();
        TextJobRequest request = Request(input);
        JobPlan plan = Plan(request);

        RunSummary summary = Runner(output).Run(request, plan, CancellationToken.None);

        string destination = temp.FileName("same.normalized.txt");
        Assert.Equal(1, summary.Updated);
        Assert.Equal(0, summary.Unchanged);
        Assert.Equal("already\n", File.ReadAllText(destination));
        Assert.Contains(output.Infos, line => line.StartsWith("[OK] ", StringComparison.Ordinal));
        Assert.Equal("[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。", output.LastSummary);
        Assert.Empty(output.Errors);
    }

    [Fact]
    public void InPlace_Unchanged_DoesNotWriteOrTouchModificationTime()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("same.txt", "already\n");
        DateTime oldTime = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(input, oldTime);
        DateTime before = File.GetLastWriteTimeUtc(input);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { InPlace = true };
        JobPlan plan = Plan(request);

        RunSummary summary = Runner(output).Run(request, plan, CancellationToken.None);

        Assert.Equal(1, summary.Unchanged);
        Assert.Equal("already\n", File.ReadAllText(input));
        Assert.Equal(before, File.GetLastWriteTimeUtc(input));
        Assert.Contains(output.Infos, line => line.StartsWith("[SAME] ", StringComparison.Ordinal));
    }

    [Fact]
    public void DefaultCopy_InheritsSourceUnixPermissionsOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  a  \n");
        UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(input, mode);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input);

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Equal(mode, File.GetUnixFileMode(temp.FileName("a.normalized.txt")));
        Assert.Equal("a\n", File.ReadAllText(temp.FileName("a.normalized.txt")));
    }

    [Fact]
    public void InPlace_Changed_PreservesUnixPermissions()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(input, mode);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { InPlace = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Equal("x\n", File.ReadAllText(input));
        Assert.Equal(mode, File.GetUnixFileMode(input));
    }

    [Fact]
    public void InPlace_ReadOnlyFile_WithoutForce_IsSkippedWithWritePermissionHint()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        File.SetUnixFileMode(input, mode);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { InPlace = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Skipped);
        Assert.Equal(0, summary.Updated);
        Assert.Empty(output.Errors);
        Assert.Equal("  x  \n", File.ReadAllText(input));
        Assert.Equal(mode, File.GetUnixFileMode(input));
        Assert.Contains(
            output.Infos,
            line => line.StartsWith("[SKIP] ", StringComparison.Ordinal)
                && line.Contains("写入权限", StringComparison.Ordinal)
                && line.Contains("另存", StringComparison.Ordinal));
    }

    [Fact]
    public void InPlace_ReadOnlyFile_WithForce_IsReplacedAndRestoresOriginalMode()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        File.SetUnixFileMode(input, mode);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { InPlace = true, Force = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Empty(output.Errors);
        Assert.Equal("x\n", File.ReadAllText(input));
        Assert.Equal(mode, File.GetUnixFileMode(input));
    }

    [Fact]
    public void DryRun_ComputesButWritesNothing()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  a  \n");
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { DryRun = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.False(File.Exists(temp.FileName("a.normalized.txt")));
        Assert.Equal("  a  \n", File.ReadAllText(input));
        Assert.Contains(output.Infos, line => line.StartsWith("[DRY] ", StringComparison.Ordinal));
        Assert.StartsWith("[SUCCESS] 完成：", output.LastSummary, StringComparison.Ordinal);
        Assert.EndsWith("[预览模式，未写入文件]", output.LastSummary, StringComparison.Ordinal);
        Assert.Equal(string.Empty, output.DiffText);
    }

    [Fact]
    public void Diff_IsReadOnly_IgnoresExistingDestination_AndWritesUnifiedDiff()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  a  \n");
        string existingDestination = temp.WriteFile("a.normalized.txt", "old-dest");
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { Diff = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Equal("  a  \n", File.ReadAllText(input));
        Assert.Equal("old-dest", File.ReadAllText(existingDestination));
        Assert.Contains("--- a/", output.DiffText);
        Assert.Contains("-  a  \n", output.DiffText);
        Assert.Contains("+a\n", output.DiffText);
        Assert.Contains(output.Infos, line => line.StartsWith("[DIFF] ", StringComparison.Ordinal));
        Assert.StartsWith("[SUCCESS] 完成：", output.LastSummary, StringComparison.Ordinal);
        Assert.EndsWith("[diff 预览，未修改文本文件]", output.LastSummary, StringComparison.Ordinal);
        Assert.Empty(output.Errors);
    }

    [Fact]
    public void DiffOutput_ToFile_WritesEmptyReportWhenEverythingIsUnchanged()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("ok.txt", "ok\n");
        string report = temp.FileName("changes.diff");
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { Diff = true, DiffOutput = report };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Unchanged);
        Assert.True(File.Exists(report));
        Assert.Equal(0, new FileInfo(report).Length);
        Assert.Equal(string.Empty, output.DiffText);
        Assert.Contains(output.Infos, line => line.StartsWith("[OK] diff 报告已保存", StringComparison.Ordinal));
        Assert.Contains(output.Infos, line => line.StartsWith("[SAME] ", StringComparison.Ordinal));
        Assert.Contains("；diff 报告：", output.LastSummary);
        Assert.EndsWith("[diff 预览，未修改文本文件]", output.LastSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void ExistingDestination_WithoutForceIsSkipped_WithForceIsOverwritten()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  a  \n");
        string destination = temp.WriteFile("a.normalized.txt", "old");

        var skippedOutput = new RecordingOutput();
        TextJobRequest noForce = Request(input);
        RunSummary skipped = Runner(skippedOutput).Run(noForce, Plan(noForce), CancellationToken.None);

        Assert.Equal(1, skipped.Skipped);
        Assert.Equal("old", File.ReadAllText(destination));
        Assert.Contains(skippedOutput.Infos, line => line.StartsWith("[SKIP] ", StringComparison.Ordinal));

        var forcedOutput = new RecordingOutput();
        TextJobRequest force = noForce with { Force = true };
        RunSummary updated = Runner(forcedOutput).Run(force, Plan(force), CancellationToken.None);

        Assert.Equal(1, updated.Updated);
        Assert.Equal("a\n", File.ReadAllText(destination));
    }

    [Fact]
    public void BinaryFile_IsSkipped_ButExplicitEncodingBypassesBinaryDetection()
    {
        using var temp = new TempDirectory();
        byte[] utf16Le = new UnicodeEncoding(false, false).GetBytes(" A ");
        string input = temp.WriteBytes("utf16.txt", utf16Le);

        var skippedOutput = new RecordingOutput();
        TextJobRequest auto = Request(input) with { InPlace = true };
        RunSummary skipped = Runner(skippedOutput).Run(auto, Plan(auto), CancellationToken.None);

        Assert.Equal(1, skipped.Skipped);
        Assert.Contains(skippedOutput.Infos, line => line.Contains("疑似二进制文件", StringComparison.Ordinal));
        Assert.Equal(utf16Le, File.ReadAllBytes(input));

        var encodeOnlyOutput = new RecordingOutput();
        TextJobRequest encodeOnly = auto with { EncodeEncodingName = "utf-8" };
        RunSummary encodeOnlySkipped = Runner(encodeOnlyOutput).Run(encodeOnly, Plan(encodeOnly), CancellationToken.None);

        Assert.Equal(1, encodeOnlySkipped.Skipped);
        Assert.Contains(encodeOnlyOutput.Infos, line => line.Contains("疑似二进制文件", StringComparison.Ordinal));
        Assert.Equal(utf16Le, File.ReadAllBytes(input));

        var forcedOutput = new RecordingOutput();
        TextJobRequest explicitUtf16 = auto with { DecodeEncodingName = "utf-16-le" };
        RunSummary updated = Runner(forcedOutput).Run(explicitUtf16, Plan(explicitUtf16), CancellationToken.None);

        Assert.Equal(1, updated.Updated);
        Assert.Equal("A", new UnicodeEncoding(false, false).GetString(File.ReadAllBytes(input)));
    }

    [Fact]
    public void PerFileFailure_IsRecorded_AndLaterFilesStillRun()
    {
        using var temp = new TempDirectory();
        string bad = temp.WriteBytes("bad.txt", [0xFF, 0xFF, 0x80]);
        string good = temp.WriteFile("good.txt", "  ok  \n");
        var output = new RecordingOutput();
        TextJobRequest request = Request(bad, good) with { InPlace = true, DecodeEncodingName = "utf-8" };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Updated);
        Assert.Contains(output.Errors, line => line.StartsWith("[ERR] ", StringComparison.Ordinal) && line.Contains("bad.txt"));
        Assert.Equal("ok\n", File.ReadAllText(good));
        Assert.StartsWith("[ERROR] 完成：", output.LastSummary, StringComparison.Ordinal);
        Assert.Contains("失败 1 个", output.LastSummary);
    }

    [Fact]
    public void Utf16Bom_AndCrlf_ArePreservedThroughTheFullRunner()
    {
        using var temp = new TempDirectory();
        const string original = "  Ａ１~*# 标题...  \r\n";
        UnicodeEncoding bodyEncoding = new(bigEndian: false, byteOrderMark: false);
        byte[] bytes = new byte[] { 0xFF, 0xFE }.Concat(bodyEncoding.GetBytes(original)).ToArray();
        string input = temp.WriteBytes("utf16.txt", bytes);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { InPlace = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        byte[] actualBytes = File.ReadAllBytes(input);
        Assert.Equal(new byte[] { 0xFF, 0xFE }, actualBytes[..2]);
        Assert.Equal("A1〜＊＃ 标题……\r\n", bodyEncoding.GetString(actualBytes.AsSpan(2)));
    }

    [Fact]
    public void DiffReportWriteFailure_CountsAsFailure_ButKeepsChangedFileStats()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  a  \n");
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { Diff = true };
        JobPlan plan = Plan(request) with { DiffReportPath = temp.Path }; // 目标是一个目录，写入必须失败。

        RunSummary summary = Runner(output).Run(request, plan, CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Equal(1, summary.Failed);
        Assert.Contains(output.Errors, line => line.Contains("无法写入 diff 报告", StringComparison.Ordinal));
        Assert.DoesNotContain(output.Summaries, line => line.Contains("diff 报告：", StringComparison.Ordinal));
    }

    [Fact]
    public void Quiet_HidesPerFileLines_ButKeepsErrorsAndSummary()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  a  \n");
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { Quiet = true };

        Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Empty(output.Infos);
        Assert.Single(output.Summaries);
        Assert.Empty(output.Errors);
    }
}
