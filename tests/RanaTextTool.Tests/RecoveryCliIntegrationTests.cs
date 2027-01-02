using System.Diagnostics;
using System.Text;

namespace RanaTextTool.Tests;

public class RecoveryCliIntegrationTests
{
    [Fact]
    public async Task StatusWithoutBackup_ExitsZero_AndRestoreWithoutBackupExitsOne()
    {
        using var temp = new TempDirectory();
        string backupPath = BackupRootFor(temp.Path);

        var status = await RunCliAsync(temp.Path, "fuck", "--status");
        Assert.Equal(0, status.ExitCode);
        Assert.Empty(status.StdoutBytes);
        Assert.Contains($"[INFO] 备份路径：{backupPath}", status.StderrText);
        Assert.Contains("尚无备份", status.StderrText);

        var restore = await RunCliAsync(temp.Path, "fuck");
        Assert.Equal(1, restore.ExitCode);
        Assert.Empty(restore.StdoutBytes);
        Assert.Contains("没有可用的备份", restore.StderrText);

        var preview = await RunCliAsync(temp.Path, "fuck", "--dry-run");
        Assert.Equal(1, preview.ExitCode);
        Assert.Contains("没有可用的备份", preview.StderrText);
    }

    [Fact]
    public async Task NormalizeInPlace_CanBePreviewedAndRestored()
    {
        using var temp = new TempDirectory();
        const string ORIGINAL = "  original  \n";
        string path = temp.WriteFile("note.txt", ORIGINAL);
        string backupPath = BackupRootFor(temp.Path);

        var normalized = await RunCliAsync(temp.Path, "normalize", "note.txt", "--in-place");
        Assert.Equal(0, normalized.ExitCode);
        Assert.Equal("original\n", File.ReadAllText(path));

        var status = await RunCliAsync(temp.Path, "fuck", "--status");
        Assert.Equal(0, status.ExitCode);
        Assert.Empty(status.StdoutBytes);
        Assert.StartsWith($"[INFO] 备份路径：{backupPath}", status.StderrText, StringComparison.Ordinal);
        Assert.Contains("备份时间：", status.StderrText);
        Assert.Contains("命令：normalize", status.StderrText);
        Assert.Contains("参数：note.txt --in-place", status.StderrText);

        var statusAndPreview = await RunCliAsync(temp.Path, "fuck", "--status", "--dry-run");
        Assert.Equal(0, statusAndPreview.ExitCode);
        Assert.Contains("备份时间：", statusAndPreview.StderrText);
        Assert.Contains($"[INFO] 备份路径：{backupPath}", statusAndPreview.StderrText);
        Assert.DoesNotContain("[DRY]", statusAndPreview.StderrText);
        Assert.Equal("original\n", File.ReadAllText(path));

        var preview = await RunCliAsync(temp.Path, "fuck", "--dry-run");
        Assert.Equal(0, preview.ExitCode);
        Assert.Empty(preview.StdoutBytes);
        Assert.Contains("[DRY] 恢复文件：", preview.StderrText);
        Assert.Contains("note.txt", preview.StderrText);
        Assert.Contains("未恢复文件", preview.StderrText);
        Assert.Equal("original\n", File.ReadAllText(path));

        var restored = await RunCliAsync(temp.Path, "fuck");
        Assert.Equal(0, restored.ExitCode);
        Assert.Empty(restored.StdoutBytes);
        Assert.Contains("[OK] 恢复文件：", restored.StderrText);
        Assert.Equal(ORIGINAL, File.ReadAllText(path));
        Assert.Contains("恢复完成", restored.StderrText);
    }

    [Fact]
    public async Task NewOutputAndCreatedDirectories_AreRemovedByRestore()
    {
        using var temp = new TempDirectory();
        const string ORIGINAL = "  keep source  \n";
        string source = temp.WriteFile("note.txt", ORIGINAL);
        string outDir = Path.Combine(temp.Path, "new", "deep");

        var normalized = await RunCliAsync(temp.Path, "normalize", source, "--outdir", outDir);
        Assert.Equal(0, normalized.ExitCode);
        string output = Path.Combine(outDir, "note.txt");
        Assert.True(File.Exists(output));

        var restored = await RunCliAsync(temp.Path, "fuck");
        Assert.Equal(0, restored.ExitCode);
        Assert.False(File.Exists(output));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "new")));
        Assert.Equal(ORIGINAL, File.ReadAllText(source));
    }

    [Fact]
    public async Task Fuck_RejectsAllUnsupportedArguments_AndHelpListsOnlyTheContract()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \n");
        _ = await RunCliAsync(temp.Path, "normalize", "note.txt", "--in-place");
        string normalized = File.ReadAllText(path);

        string[][] rejected =
        [
            ["fuck", "note.txt"],
            ["fuck", "--force"],
            ["fuck", "--quiet"],
            ["fuck", "--status=true"],
            ["fuck", "--dry-run=true"],
            ["fuck", "--help=true"],
            ["fuck", "-h"],
            ["fuck", "-?"],
            ["fuck", "--version"],
        ];
        foreach (string[] arguments in rejected)
        {
            var result = await RunCliAsync(temp.Path, arguments);
            Assert.Equal(2, result.ExitCode);
            Assert.Empty(result.StdoutBytes);
            Assert.Equal(normalized, File.ReadAllText(path));
        }

        var help = await RunCliAsync(temp.Path, "fuck", "--help");
        Assert.Equal(0, help.ExitCode);
        Assert.Contains("--status", help.StdoutText);
        Assert.Contains("--dry-run", help.StdoutText);
        Assert.Contains("备份路径", help.StdoutText);
        Assert.DoesNotContain("系统临时目录", help.StdoutText);

        var rootHelp = await RunCliAsync(temp.Path, "--help");
        Assert.Equal(0, rootHelp.ExitCode);
        Assert.Contains("fuck", rootHelp.StdoutText);
        Assert.DoesNotContain("系统临时目录", rootHelp.StdoutText);
    }

    [Fact]
    public async Task ExistingTarget_IsRestoredByForceBackup()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "  new text  \n");
        string output = temp.WriteFile("result.txt", "old result\n");

        var normalized = await RunCliAsync(
            temp.Path, "normalize", "note.txt", "--output", "result.txt", "--force");
        Assert.Equal(0, normalized.ExitCode);
        Assert.Equal("new text\n", File.ReadAllText(output));

        var restored = await RunCliAsync(temp.Path, "fuck");
        Assert.Equal(0, restored.ExitCode);
        Assert.Equal("old result\n", File.ReadAllText(output));
    }

    [Fact]
    public async Task InvalidBackupRoot_IsReportedWithoutFallback_AndDoesNotBlockPreviews()
    {
        using var temp = new TempDirectory();
        const string ORIGINAL = "  original  \n";
        string path = temp.WriteFile("note.txt", ORIGINAL);
        const string INVALID_ROOT = "relative-backup-root";

        var status = await RunCliCoreAsync(temp.Path, INVALID_ROOT, "fuck", "--status");
        Assert.Equal(1, status.ExitCode);
        Assert.Empty(status.StdoutBytes);
        Assert.Contains("RANATEXTTOOL_BACKUP_ROOT", status.StderrText);
        Assert.DoesNotContain("尚无备份", status.StderrText);
        Assert.DoesNotContain("[INFO] 备份路径：", status.StderrText);

        var restore = await RunCliCoreAsync(temp.Path, INVALID_ROOT, "fuck");
        Assert.Equal(1, restore.ExitCode);
        Assert.Contains("RANATEXTTOOL_BACKUP_ROOT", restore.StderrText);
        Assert.DoesNotContain("没有可用的备份", restore.StderrText);

        var dryRun = await RunCliCoreAsync(
            temp.Path, INVALID_ROOT, "normalize", "note.txt", "--dry-run");
        Assert.Equal(0, dryRun.ExitCode);
        Assert.Equal(ORIGINAL, File.ReadAllText(path));

        var write = await RunCliCoreAsync(
            temp.Path, INVALID_ROOT, "normalize", "note.txt", "--in-place");
        Assert.Equal(1, write.ExitCode);
        Assert.Contains("RANATEXTTOOL_BACKUP_ROOT", write.StderrText);
        Assert.Equal(ORIGINAL, File.ReadAllText(path));
    }

    private static async Task<CliResult> RunCliAsync(string workingDirectory, params string[] arguments)
        => await RunCliCoreAsync(workingDirectory, BackupRootFor(workingDirectory), arguments);

    private static string BackupRootFor(string workingDirectory)
        => Path.Combine(workingDirectory, ".ranatexttool-runtime-temp", "backup-root");

    private static async Task<CliResult> RunCliCoreAsync(
        string workingDirectory,
        string backupRoot,
        params string[] arguments)
    {
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        string runtimeTemp = Path.Combine(workingDirectory, ".ranatexttool-runtime-temp");
        _ = Directory.CreateDirectory(runtimeTemp);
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
        startInfo.Environment["RANATEXTTOOL_BACKUP_ROOT"] = backupRoot;
        startInfo.ArgumentList.Add(typeof(RanaTextTool.Program).Assembly.Location);
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start CLI process.");
        var stdout = new MemoryStream();
        var stderr = new MemoryStream();
        var copyOut = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        var copyErr = process.StandardError.BaseStream.CopyToAsync(stderr);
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
