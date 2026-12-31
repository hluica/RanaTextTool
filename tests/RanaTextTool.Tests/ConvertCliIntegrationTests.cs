using System.Diagnostics;
using System.Text;

namespace RanaTextTool.Tests;

public class ConvertCliIntegrationTests
{
    [Fact]
    public async Task ShortFlag_WritesConvertedDefaultOutput_AndLeavesSourceAndStdoutUntouched()
    {
        using var temp = new TempDirectory();
        const string original = "  汉字转换测试...  \n";
        string source = temp.WriteFile("note.txt", original);

        CliResult result = await RunCliAsync(temp.Path, "convert", "note.txt", "--s2t");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.StdoutBytes);
        Assert.Equal(original, File.ReadAllText(source));
        Assert.Equal("  漢字轉換測試...  \n", File.ReadAllText(temp.FileName("note.converted.txt")));
        Assert.Contains("[OK] note.txt -> note.converted.txt", result.StderrText);
    }

    [Fact]
    public async Task TargetNameAndEqualsSyntax_HandleBothDirections()
    {
        using var temp = new TempDirectory();
        string simplified = temp.WriteFile("a.txt", "汉字\n");
        string traditional = temp.WriteFile("b.txt", "漢字\n");

        CliResult toTraditional = await RunCliAsync(
            temp.Path, "convert", "a.txt", "--to", "traditional", "--in-place");
        Assert.Equal(0, toTraditional.ExitCode);
        Assert.Equal("漢字\n", File.ReadAllText(simplified));

        CliResult toSimplified = await RunCliAsync(
            temp.Path, "convert", "b.txt", "--to=simplified", "--in-place");
        Assert.Equal(0, toSimplified.ExitCode);
        Assert.Equal("汉字\n", File.ReadAllText(traditional));

        CliResult t2s = await RunCliAsync(temp.Path, "convert", "a.txt", "--t2s", "--in-place");
        Assert.Equal(0, t2s.ExitCode);
        Assert.Equal("汉字\n", File.ReadAllText(simplified));
    }

    [Fact]
    public async Task MissingConflictingOrInvalidDirections_ExitTwo_WithNoWrites()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "汉字\n");

        CliResult[] results =
        [
            await RunCliAsync(temp.Path, "convert", "note.txt"),
            await RunCliAsync(temp.Path, "convert", "note.txt", "--s2t", "--t2s"),
            await RunCliAsync(temp.Path, "convert", "note.txt", "--to", "traditional", "--s2t"),
            await RunCliAsync(temp.Path, "convert", "note.txt", "--to", "nope"),
        ];

        Assert.All(results, result =>
        {
            Assert.Equal(2, result.ExitCode);
            Assert.Empty(result.StdoutBytes);
            Assert.NotEqual(string.Empty, result.StderrText);
        });
        Assert.Contains("缺少转换方向", results[0].StderrText);
        Assert.Contains("只能同时指定一个", results[1].StderrText);
        Assert.Contains("只能同时指定一个", results[2].StderrText);
        Assert.Contains("无效的 --to", results[3].StderrText);
        Assert.Equal("汉字\n", File.ReadAllText(source));
        Assert.False(File.Exists(temp.FileName("note.converted.txt")));
    }

    [Fact]
    public async Task Normalize_RejectsConvertOnlyOptions_AndSuggestsChangingCommand()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "汉字\n");
        string[][] cases =
        [
            ["--s2t"],
            ["--t2s"],
            ["--to", "traditional"],
            ["--to=simplified"],
        ];

        foreach (string[] options in cases)
        {
            string[] arguments = ["normalize", "note.txt", .. options];
            CliResult result = await RunCliAsync(temp.Path, arguments);

            Assert.Equal(2, result.ExitCode);
            Assert.Empty(result.StdoutBytes);
            Assert.Contains("convert 命令专用选项", result.StderrText);
            Assert.Contains("请更换为 convert 命令", result.StderrText);
            Assert.Contains(options[0].Split('=')[0], result.StderrText);
        }

        Assert.Equal("汉字\n", File.ReadAllText(source));
        Assert.False(File.Exists(temp.FileName("note.normalized.txt")));
        Assert.False(File.Exists(temp.FileName("note.converted.txt")));
    }

    [Fact]
    public async Task Help_ListsConvertAndDirectionOptions_ButHidesThemFromNormalizeHelp()
    {
        using var temp = new TempDirectory();
        CliResult root = await RunCliAsync(temp.Path, "--help");
        CliResult convert = await RunCliAsync(temp.Path, "convert", "--help");
        CliResult normalize = await RunCliAsync(temp.Path, "normalize", "--help");

        Assert.Equal(0, root.ExitCode);
        Assert.Contains("convert", root.StdoutText);
        Assert.Equal(0, convert.ExitCode);
        Assert.Contains("--to <SCRIPT>", convert.StdoutText);
        Assert.Contains("--s2t", convert.StdoutText);
        Assert.Contains("--t2s", convert.StdoutText);
        Assert.Contains("--module", convert.StdoutText);
        Assert.Contains("--diff-output", convert.StdoutText);
        Assert.Contains("--in-place", convert.StdoutText);
        Assert.Contains("--decode <ENC>", convert.StdoutText);
        Assert.Contains("--encode <ENC>", convert.StdoutText);
        Assert.Contains("--decode <ENC>", normalize.StdoutText);
        Assert.Contains("--encode <ENC>", normalize.StdoutText);
        Assert.DoesNotContain("--encoding", convert.StdoutText);
        Assert.DoesNotContain("--encoding", normalize.StdoutText);
        Assert.DoesNotContain("--s2t", normalize.StdoutText);
        Assert.DoesNotContain("--t2s", normalize.StdoutText);
        Assert.DoesNotContain("--to <SCRIPT>", normalize.StdoutText);
    }

    [Fact]
    public async Task Convert_NormalizationIsOptional_AndExplicitModulesRunBeforeConversion()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("raw.txt", "  头\u200b发...  \n");

        CliResult only = await RunCliAsync(
            temp.Path, "convert", "raw.txt", "--s2t", "--output", "only.txt");
        CliResult preprocessing = await RunCliAsync(
            temp.Path, "convert", "raw.txt", "--s2t", "--modules", "trim,replace", "--output", "pre.txt");

        Assert.Equal(0, only.ExitCode);
        Assert.Equal("  頭\u200b發...  \n", File.ReadAllText(temp.FileName("only.txt")));
        Assert.Equal(0, preprocessing.ExitCode);
        Assert.Equal("頭髮……\n", File.ReadAllText(temp.FileName("pre.txt")));
    }

    [Fact]
    public async Task IncludeAndExclude_UseOriginalLineNumbers_ForConversion()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "汉字\n汉字\n汉字\n");

        CliResult result = await RunCliAsync(
            temp.Path, "convert", "note.txt", "--s2t", "--in-place",
            "--include-lines", "[1,2]", "--exclude", "[1,1]");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("汉字\n漢字\n汉字\n", File.ReadAllText(source));
    }

    [Fact]
    public async Task DiffIsReadOnly_AndDiffOutputSavesConvertedComparison()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "汉字\n");

        CliResult diff = await RunCliAsync(temp.Path, "convert", "note.txt", "--s2t", "--diff");
        Assert.Equal(0, diff.ExitCode);
        Assert.Contains("--- a/note.txt\n+++ b/note.txt\n", diff.StdoutText);
        Assert.Contains("-汉字\n+漢字\n", diff.StdoutText);
        Assert.False(File.Exists(temp.FileName("note.converted.txt")));
        Assert.Equal("汉字\n", File.ReadAllText(source));

        CliResult report = await RunCliAsync(
            temp.Path, "convert", "note.txt", "--s2t", "--diff-output", "changes.diff");
        Assert.Equal(0, report.ExitCode);
        Assert.Empty(report.StdoutBytes);
        Assert.Contains("-汉字\n+漢字\n", File.ReadAllText(temp.FileName("changes.diff")));
        Assert.Contains("[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个；diff 报告：changes.diff。[diff 预览，未修改文本文件]", report.StderrText);
        Assert.False(File.Exists(temp.FileName("note.converted.txt")));
    }

    [Fact]
    public async Task DryRunAndQuiet_ComputeConversionButWriteNothing()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "汉字\n");

        CliResult result = await RunCliAsync(
            temp.Path, "convert", "note.txt", "--s2t", "--dry-run", "--quiet");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.StdoutBytes);
        Assert.DoesNotContain("[DRY]", result.StderrText);
        Assert.Contains("[SUCCESS] 完成：更新 1 个，无变化 0 个，跳过 0 个，失败 0 个。[预览模式，未写入文件]", result.StderrText);
        Assert.Equal("汉字\n", File.ReadAllText(source));
        Assert.False(File.Exists(temp.FileName("note.converted.txt")));
    }

    [Fact]
    public async Task ExplicitOutput_AndExistingTargetForce_FollowSharedRules()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("note.txt", "汉字\n");

        CliResult explicitOutput = await RunCliAsync(
            temp.Path, "convert", "note.txt", "--s2t", "-o", "custom.txt");
        Assert.Equal(0, explicitOutput.ExitCode);
        Assert.Equal("漢字\n", File.ReadAllText(temp.FileName("custom.txt")));

        temp.WriteFile("note.converted.txt", "old");
        CliResult skipped = await RunCliAsync(temp.Path, "convert", "note.txt", "--s2t");
        Assert.Equal(0, skipped.ExitCode);
        Assert.Contains("[SKIP]", skipped.StderrText);
        Assert.Equal("old", File.ReadAllText(temp.FileName("note.converted.txt")));

        CliResult forced = await RunCliAsync(
            temp.Path, "convert", "note.txt", "--s2t", "--force");
        Assert.Equal(0, forced.ExitCode);
        Assert.Equal("漢字\n", File.ReadAllText(temp.FileName("note.converted.txt")));
    }

    [Fact]
    public async Task RecursiveOutdirExtAndAllFiles_FollowSharedScanningRules()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("src/file2.txt", "汉字\n");
        temp.WriteFile("src/sub/file10.md", "发财\n");
        temp.WriteFile("src/raw.bin", "汉字\n");

        CliResult withExt = await RunCliAsync(
            temp.Path, "convert", "src", "-r", "--ext", ".txt", "--s2t", "--outdir", "filtered");
        Assert.Equal(0, withExt.ExitCode);
        Assert.Equal("漢字\n", File.ReadAllText(temp.FileName("filtered/file2.txt")));
        Assert.False(File.Exists(temp.FileName("filtered/sub/file10.md")));
        Assert.False(File.Exists(temp.FileName("filtered/raw.bin")));

        CliResult allFiles = await RunCliAsync(
            temp.Path, "convert", "src", "-r", "--all-files", "--s2t", "--outdir", "all");
        Assert.Equal(0, allFiles.ExitCode);
        Assert.Equal("漢字\n", File.ReadAllText(temp.FileName("all/file2.txt")));
        Assert.Equal("發財\n", File.ReadAllText(temp.FileName("all/sub/file10.md")));
        Assert.Equal("漢字\n", File.ReadAllText(temp.FileName("all/raw.bin")));
    }

    [Fact]
    public async Task MultipleInputs_EachGetTheirOwnDefaultConvertedOutput()
    {
        using var temp = new TempDirectory();
        string first = temp.WriteFile("a.txt", "汉字\n");
        string second = temp.WriteFile("b.txt", "发财\n");

        CliResult result = await RunCliAsync(temp.Path, "convert", "a.txt", "b.txt", "--s2t");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("汉字\n", File.ReadAllText(first));
        Assert.Equal("发财\n", File.ReadAllText(second));
        Assert.Equal("漢字\n", File.ReadAllText(temp.FileName("a.converted.txt")));
        Assert.Equal("發財\n", File.ReadAllText(temp.FileName("b.converted.txt")));
    }

    [Fact]
    public async Task DecodeOnlyRoundTrips_AndUnencodableOutputIsAPerFileFailureWithEncodeHint()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var temp = new TempDirectory();
        var utf16 = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
        string utf16Path = temp.WriteBytes("utf16.txt", utf16.GetBytes("汉字\n"));

        CliResult utf16Result = await RunCliAsync(
            temp.Path, "convert", "utf16.txt", "--s2t", "--decode", "utf-16-le", "--in-place");
        Assert.Equal(0, utf16Result.ExitCode);
        Assert.Equal("漢字\n", utf16.GetString(File.ReadAllBytes(utf16Path)));

        byte[] originalBig5 = Encoding.GetEncoding(950).GetBytes("漢字\n");
        string big5Path = temp.WriteBytes("big5.txt", originalBig5);
        CliResult big5Result = await RunCliAsync(
            temp.Path, "convert", "big5.txt", "--t2s", "--decode", "big5", "--in-place");

        Assert.Equal(1, big5Result.ExitCode);
        Assert.Contains("[ERR] big5.txt：", big5Result.StderrText);
        Assert.Contains("无法按编码 big5 写出结果", big5Result.StderrText);
        Assert.Contains("请用 --encode 手动指定输出编码", big5Result.StderrText);
        Assert.Contains("[ERROR] 完成：", big5Result.StderrText);
        Assert.Equal(originalBig5, File.ReadAllBytes(big5Path));
    }

    private static async Task<CliResult> RunCliAsync(string workingDirectory, params string[] arguments)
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
        startInfo.ArgumentList.Add(typeof(RanaTextTool.Program).Assembly.Location);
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
