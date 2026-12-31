using System.Diagnostics;
using System.Text;

namespace RanaTextTool.Tests;

public class CliIntegrationTests
{
    private static string CliAssembly => typeof(RanaTextTool.Program).Assembly.Location;

    [Fact]
    public async Task Version_PrintsVersionAndExitsZero()
    {
        using var temp = new TempDirectory();
        CliResult result = await RunCliAsync(temp.Path, "--version");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("2.15.0", result.StdoutText.Trim());
        Assert.Equal(string.Empty, result.StderrText);
    }

    [Fact]
    public async Task DefaultMode_WritesDefaultOutput_KeepsStdoutEmpty()
    {
        using var temp = new TempDirectory();
        const string original = "  Ａ１~*# 标题...  \n";
        temp.WriteFile("note.txt", original);

        CliResult result = await RunCliAsync(temp.Path, "normalize", "note.txt");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.StdoutBytes);
        Assert.Contains("[OK] note.txt -> note.normalized.txt", result.StderrText);
        Assert.Equal(original, File.ReadAllText(temp.FileName("note.txt")));
        Assert.Equal("A1〜＊＃ 标题……\n", File.ReadAllText(temp.FileName("note.normalized.txt")));
        Assert.EndsWith("[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。", result.StderrText.Trim(), StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', result.StderrText);
    }

    [Fact]
    public async Task RedirectedOutput_StaysPlainText_UnderGitHubActionsEnvironment()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("note.txt", "  a  \n");
        var environment = new Dictionary<string, string>
        {
            ["GITHUB_ACTIONS"] = "true",
            ["CI"] = "true",
            ["TERM"] = "xterm-256color",
        };

        CliResult normalize = await RunCliAsync(temp.Path, environment, "normalize", "note.txt");

        Assert.Equal(0, normalize.ExitCode);
        Assert.DoesNotContain('\u001b', normalize.StderrText);
        Assert.Contains("[OK] note.txt -> note.normalized.txt", normalize.StderrText);
        Assert.Contains("[SUCCESS] 完成：", normalize.StderrText);

        CliResult help = await RunCliAsync(temp.Path, environment, "normalize", "--help");

        Assert.Equal(0, help.ExitCode);
        Assert.DoesNotContain('\u001b', help.StdoutText);
        Assert.Contains("--decode <ENC>", help.StdoutText);
    }

    [Fact]
    public async Task Diff_GoesToStdoutAsRawUtf8NoBomLf_AndDoesNotWriteText()
    {
        using var temp = new TempDirectory();
        const string original = "  Ａ１~*# 标题...  \n";
        string input = temp.WriteFile("note.txt", original);

        CliResult result = await RunCliAsync(temp.Path, "normalize", "note.txt", "--diff");

        Assert.Equal(0, result.ExitCode);
        Assert.False(File.Exists(temp.FileName("note.normalized.txt")));
        Assert.Equal(original, File.ReadAllText(input));
        Assert.False(result.StdoutBytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.DoesNotContain((byte)0x1B, result.StdoutBytes);
        Assert.DoesNotContain((byte)'\r', result.StdoutBytes);
        Assert.Contains("--- a/note.txt\n+++ b/note.txt\n", result.StdoutText);
        Assert.Contains("-  Ａ１~*# 标题...  \n", result.StdoutText);
        Assert.Contains("+A1〜＊＃ 标题……\n", result.StdoutText);
        Assert.Contains("[DIFF] note.txt", result.StderrText);
        Assert.Contains("[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。[diff 预览，未修改文本文件]", result.StderrText);
    }

    [Fact]
    public async Task QuietDiff_HidesPerFileStatus_ButKeepsDiffAndSummary()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("note.txt", "  a  \n");

        CliResult result = await RunCliAsync(temp.Path, "normalize", "note.txt", "--diff", "--quiet");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("--- a/note.txt", result.StdoutText);
        Assert.DoesNotContain("[DIFF]", result.StderrText);
        Assert.DoesNotContain("[SAME]", result.StderrText);
        Assert.Contains("[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。[diff 预览，未修改文本文件]", result.StderrText);
    }

    [Fact]
    public async Task DiffOutAlias_WritesUtf8Report_NoBomLf_AndLeavesStdoutEmpty()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("note.txt", "  a  \n");

        CliResult result = await RunCliAsync(temp.Path, "normalize", "note.txt", "--diff-out", "changes.diff");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.StdoutBytes);
        byte[] report = File.ReadAllBytes(temp.FileName("changes.diff"));
        Assert.False(report.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.DoesNotContain((byte)'\r', report);
        Assert.Equal(report.ToArray(), Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(report)));
        string reportText = Encoding.UTF8.GetString(report);
        Assert.Contains("--- a/note.txt\n+++ b/note.txt\n", reportText);
        Assert.Contains("-  a  \n", reportText);
        Assert.Contains("+a\n", reportText);
        Assert.Contains("[OK] diff 报告已保存：changes.diff", result.StderrText);
        Assert.Contains("[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个；diff 报告：changes.diff。[diff 预览，未修改文本文件]", result.StderrText);
        Assert.False(File.Exists(temp.FileName("note.normalized.txt")));
    }

    [Fact]
    public async Task DiffOutputDash_WritesReportToStdout()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("note.txt", "  a  \n");

        CliResult result = await RunCliAsync(temp.Path, "normalize", "note.txt", "--diff-output", "-");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("--- a/note.txt", result.StdoutText);
        Assert.False(File.Exists(temp.FileName("-")));
        Assert.False(File.Exists(temp.FileName("note.normalized.txt")));
    }

    [Theory]
    [InlineData("--module", "nope")]
    [InlineData("--include", "(3, 1)")]
    [InlineData("--decode", "definitely-not-an-encoding")]
    [InlineData("--encode", "definitely-not-an-encoding")]
    public async Task InvalidArgumentValues_ExitTwo_WithNoFilesWritten(
        string option, string value)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("note.txt", "  a  \n");

        CliResult result = await RunCliAsync(temp.Path, "normalize", "note.txt", option, value);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.StdoutBytes);
        Assert.StartsWith("[ERR] ", result.StderrText, StringComparison.Ordinal);
        Assert.False(File.Exists(temp.FileName("note.normalized.txt")));
        Assert.Equal("  a  \n", File.ReadAllText(temp.FileName("note.txt")));
    }

    [Fact]
    public async Task InvalidOptionCombinations_ExitTwo_AndOutOfRangeErrorsDoNotStopPreflight()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("note.txt", "  a  \n");

        CliResult[] results =
        [
            await RunCliAsync(temp.Path, "normalize", "note.txt", "--in-place", "--output", "out.txt"),
            await RunCliAsync(temp.Path, "normalize", "note.txt", "--ext", ".txt", "--all-files"),
            await RunCliAsync(temp.Path, "normalize", "note.txt", "--not-an-option"),
            await RunCliAsync(temp.Path, "normalize", "note.txt", "--encoding", "utf-8"),
            await RunCliAsync(temp.Path, "normalize"),
            await RunCliAsync(temp.Path, "normalize", "missing.txt"),
        ];

        Assert.All(results, result => Assert.Equal(2, result.ExitCode));
        Assert.All(results, result => Assert.Empty(result.StdoutBytes));
        Assert.All(results, result => Assert.StartsWith("[ERR] ", result.StderrText, StringComparison.Ordinal));
        Assert.False(File.Exists(temp.FileName("out.txt")));
        Assert.False(File.Exists(temp.FileName("note.normalized.txt")));
    }

    [Fact]
    public async Task ModuleAndRangeAliases_AreAcceptedRepeatedly_AndApplyInFixedOrder()
    {
        using var temp = new TempDirectory();
        string original =
            "   Ａ１~# a...  \n" +
            "   x...  \n" +
            "   Ｂ２# b..  \n" +
            "   y...  \n";
        string path = temp.WriteFile("note.txt", original);

        CliResult result = await RunCliAsync(
            temp.Path,
            "normalize", "note.txt", "--in-place",
            "--module", "replace",
            "--modules", "trim_start",
            "--include-lines", "(1, 3]");

        // (1,3] 选原文件第 2、3 行；trim_start 隐含 trim_zw，只裁行首；replace 固定在此后执行。
        string expected =
            "   Ａ１~# a...  \n" +
            "x……  \n" +
            "Ｂ２＃ b……  \n" +
            "   y...  \n";
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, File.ReadAllText(path));
    }

    [Fact]
    public async Task PartialFailure_ExitsOne_ButGoodFileIsStillWritten()
    {
        using var temp = new TempDirectory();
        string bad = temp.WriteBytes("bad.txt", [0xFF, 0xFF, 0x80]);
        string good = temp.WriteFile("good.txt", "  ok  \n");

        CliResult result = await RunCliAsync(
            temp.Path, "normalize", "bad.txt", "good.txt", "--in-place", "--decode", "utf-8");

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.StdoutBytes);
        Assert.Contains("[ERR] bad.txt：", result.StderrText);
        Assert.Contains("[ERROR] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 1 个。", result.StderrText);
        Assert.Equal("ok\n", File.ReadAllText(good));
        Assert.Equal(new byte[] { 0xFF, 0xFF, 0x80 }, File.ReadAllBytes(bad));
    }

    [Fact]
    public async Task BinaryFile_IsSkippedWithExitZero()
    {
        using var temp = new TempDirectory();
        temp.WriteBytes("binary.txt", [0x41, 0x00, 0x42]);

        CliResult result = await RunCliAsync(temp.Path, "normalize", "binary.txt", "--in-place");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("疑似二进制文件", result.StderrText);
        Assert.Contains("跳过 1 个", result.StderrText);
    }

    [Fact]
    public async Task InPlaceReadOnly_WithoutForce_SkipsWithExitZero_ForceUpdatesAndRestoresMode()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  a  \n");
        UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        File.SetUnixFileMode(path, mode);

        CliResult skipped = await RunCliAsync(temp.Path, "normalize", "note.txt", "--in-place");

        Assert.Equal(0, skipped.ExitCode);
        Assert.Contains("[SKIP] note.txt", skipped.StderrText);
        Assert.Contains("写入权限", skipped.StderrText);
        Assert.Contains("跳过 1 个", skipped.StderrText);
        Assert.Equal("  a  \n", File.ReadAllText(path));

        CliResult forced = await RunCliAsync(temp.Path, "normalize", "note.txt", "--in-place", "--force");

        Assert.Equal(0, forced.ExitCode);
        Assert.Contains("[OK] note.txt", forced.StderrText);
        Assert.Equal("a\n", File.ReadAllText(path));
        Assert.Equal(mode, File.GetUnixFileMode(path));
    }

    [Fact]
    public async Task ExistsWithoutForce_SkipsAndExitsZero_ForceOverwrites()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("note.txt", "  a  \n");
        temp.WriteFile("note.normalized.txt", "old");

        CliResult skipped = await RunCliAsync(temp.Path, "normalize", "note.txt");
        Assert.Equal(0, skipped.ExitCode);
        Assert.Contains("[SKIP] note.txt", skipped.StderrText);
        Assert.Equal("old", File.ReadAllText(temp.FileName("note.normalized.txt")));

        CliResult forced = await RunCliAsync(temp.Path, "normalize", "note.txt", "--force");
        Assert.Equal(0, forced.ExitCode);
        Assert.Equal("a\n", File.ReadAllText(temp.FileName("note.normalized.txt")));
    }

    [Fact]
    public async Task DirectoryRecursive_UsesNaturalOrder_AndReportsInThatOrder()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("src/file10.txt", "  ten  \n");
        temp.WriteFile("src/file2.txt", "  two  \n");
        temp.WriteFile("src/file1.txt", "  one  \n");

        CliResult result = await RunCliAsync(
            temp.Path, "normalize", "src", "--recursive", "--in-place");

        Assert.Equal(0, result.ExitCode);
        int one = result.StderrText.IndexOf("[OK] " + Path.Combine("src", "file1.txt"), StringComparison.Ordinal);
        int two = result.StderrText.IndexOf("[OK] " + Path.Combine("src", "file2.txt"), StringComparison.Ordinal);
        int ten = result.StderrText.IndexOf("[OK] " + Path.Combine("src", "file10.txt"), StringComparison.Ordinal);
        Assert.True(one >= 0 && one < two && two < ten, result.StderrText);
        Assert.Equal("one\n", File.ReadAllText(temp.FileName("src/file1.txt")));
        Assert.Equal("two\n", File.ReadAllText(temp.FileName("src/file2.txt")));
        Assert.Equal("ten\n", File.ReadAllText(temp.FileName("src/file10.txt")));
    }

    [Fact]
    public async Task InPlaceNoChange_DoesNotTouchModificationTime()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("same.txt", "already\n");
        File.SetLastWriteTimeUtc(path, new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc));
        DateTime before = File.GetLastWriteTimeUtc(path);

        CliResult result = await RunCliAsync(temp.Path, "normalize", "same.txt", "--in-place");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("[SAME] same.txt", result.StderrText);
        Assert.Equal(before, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task Help_ExitsZero_AndListsNormalizeCommand()
    {
        using var temp = new TempDirectory();
        CliResult root = await RunCliAsync(temp.Path, "--help");
        CliResult command = await RunCliAsync(temp.Path, "normalize", "--help");

        Assert.Equal(0, root.ExitCode);
        Assert.Contains("normalize", root.StdoutText);
        Assert.Equal(0, command.ExitCode);
        Assert.Contains("--in-place", command.StdoutText);
        Assert.Contains("--module", command.StdoutText);
    }

    [Fact]
    public async Task DecodeAndEncode_AreIndependentAndDecodeStillFeedsOutput()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var gbk = (Encoding)Encoding.GetEncoding(
            "gbk", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).Clone();
        using var temp = new TempDirectory();

        string decodeOnly = temp.WriteBytes("decode-only.txt", gbk.GetBytes("  汉字  \n"));
        CliResult decodeOnlyResult = await RunCliAsync(
            temp.Path, "normalize", "decode-only.txt", "--decode", "gbk");
        Assert.Equal(0, decodeOnlyResult.ExitCode);
        Assert.Equal(gbk.GetBytes("汉字\n"), File.ReadAllBytes(temp.FileName("decode-only.normalized.txt")));
        Assert.False(File.ReadAllBytes(decodeOnly).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));

        temp.WriteFile("encode-only.txt", "  汉字  \n");
        CliResult encodeOnlyResult = await RunCliAsync(
            temp.Path, "normalize", "encode-only.txt", "--encode", "gbk");
        Assert.Equal(0, encodeOnlyResult.ExitCode);
        Assert.Equal(gbk.GetBytes("汉字\n"), File.ReadAllBytes(temp.FileName("encode-only.normalized.txt")));

        string both = temp.WriteBytes("both.txt", gbk.GetBytes("  汉字  \n"));
        CliResult bothResult = await RunCliAsync(
            temp.Path, "normalize", "both.txt", "--in-place", "--decode", "gbk", "--encode", "utf-8-sig");
        Assert.Equal(0, bothResult.ExitCode);
        Assert.Equal(
            new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("汉字\n")).ToArray(),
            File.ReadAllBytes(both));
    }

    [Fact]
    public async Task Help_ListsAllSelfRecognizedEncodingNames_AndFindingDotNetNames()
    {
        using var temp = new TempDirectory();
        CliResult help = await RunCliAsync(temp.Path, "normalize", "--help");

        Assert.Equal(0, help.ExitCode);
        Assert.Contains("--decode <ENC>", help.StdoutText);
        Assert.Contains("--encode <ENC>", help.StdoutText);
        Assert.DoesNotContain("--encoding", help.StdoutText);

        string compact = string.Concat(help.StdoutText.Where(c => !char.IsWhiteSpace(c)));
        string names = string.Join("、",
            "utf-8", "utf8", "utf-8-sig",
            "utf-16", "utf16", "utf-16-le", "utf-16le", "utf-16-be", "utf-16be",
            "utf-32", "utf32", "utf-32-le", "utf-32le", "utf-32-be", "utf-32be");
        Assert.Contains(names, compact);
        Assert.Contains(
            "https://learn.microsoft.com/zh-cn/dotnet/api/system.text.encoding?view=net-10.0#list-of-encodings",
            compact);
    }

    private static async Task<CliResult> RunCliAsync(string workingDirectory, params string[] arguments)
        => await RunCliCoreAsync(workingDirectory, null, arguments);

    private static async Task<CliResult> RunCliAsync(
        string workingDirectory,
        IReadOnlyDictionary<string, string> extraEnvironment,
        params string[] arguments)
        => await RunCliCoreAsync(workingDirectory, extraEnvironment, arguments);

    private static async Task<CliResult> RunCliCoreAsync(
        string workingDirectory,
        IReadOnlyDictionary<string, string>? extraEnvironment,
        string[] arguments)
    {
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        string runtimeTemp = Path.Combine(workingDirectory, ".ranatexttool-runtime-temp");
        Directory.CreateDirectory(runtimeTemp);
        var startInfo = new ProcessStartInfo
        {
            FileName = dotnet,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.Environment["TMPDIR"] = runtimeTemp;
        startInfo.Environment["TMP"] = runtimeTemp;
        startInfo.Environment["TEMP"] = runtimeTemp;
        startInfo.Environment["RANATEXTTOOL_BACKUP_ROOT"] = Path.Combine(runtimeTemp, "backup-root");
        if (extraEnvironment is not null)
        {
            foreach (KeyValuePair<string, string> pair in extraEnvironment)
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }
        }

        startInfo.ArgumentList.Add(CliAssembly);
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start CLI process.");
        var stdout = new MemoryStream();
        var stderr = new MemoryStream();
        Task copyOut = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        Task copyErr = process.StandardError.BaseStream.CopyToAsync(stderr);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        try
        {
            await Task.WhenAll(copyOut, copyErr, process.WaitForExitAsync(timeout.Token));
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw new TimeoutException("CLI process did not finish within 30 seconds.");
        }

        return new CliResult(process.ExitCode, stdout.ToArray(), stderr.ToArray());
    }

    private sealed record CliResult(int ExitCode, byte[] StdoutBytes, byte[] StderrBytes)
    {
        public string StdoutText => Encoding.UTF8.GetString(StdoutBytes);

        public string StderrText => Encoding.UTF8.GetString(StderrBytes);
    }
}
