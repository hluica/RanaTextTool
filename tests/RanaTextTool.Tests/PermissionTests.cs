using RanaTextTool.Models;
using RanaTextTool.Services;

namespace RanaTextTool.Tests;

public class PermissionTests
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
            output,
            new FilePermissionService(),
            new FileMetadataPreserver());

    [Fact]
    public void UnreadableFile_WithoutForce_IsSkippedWithReadPermissionHint()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        File.SetUnixFileMode(input, UnixFileMode.None);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input);

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Skipped);
        Assert.Equal(0, summary.Updated);
        Assert.Empty(output.Errors);
        Assert.False(File.Exists(temp.FileName("a.normalized.txt")));
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(input));
        Assert.Contains(
            output.Infos,
            line => line.StartsWith("[SKIP] ", StringComparison.Ordinal)
                && line.Contains("读取权限", StringComparison.Ordinal));
    }

    [Fact]
    public void UnreadableFile_WithForce_DefaultCopy_RestoresSourceAndCopiesOriginalMode()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        File.SetUnixFileMode(input, UnixFileMode.None);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { Force = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        string destination = temp.FileName("a.normalized.txt");
        Assert.Equal(1, summary.Updated);
        Assert.Empty(output.Errors);
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(input));
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(destination));
        File.SetUnixFileMode(destination, UnixFileMode.UserRead);
        Assert.Equal("x\n", File.ReadAllText(destination));
    }

    [Fact]
    public void UnreadableFile_InPlace_WithForce_IsUpdatedAndRestoresOriginalMode()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        File.SetUnixFileMode(input, UnixFileMode.None);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { InPlace = true, Force = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Empty(output.Errors);
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(input));
        File.SetUnixFileMode(input, UnixFileMode.UserRead);
        Assert.Equal("x\n", File.ReadAllText(input));
    }

    [Fact]
    public void UnreadableFile_InPlace_WithForce_WhenUnchanged_RestoresOriginalMode()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "x\n");
        File.SetUnixFileMode(input, UnixFileMode.None);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { InPlace = true, Force = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Unchanged);
        Assert.Empty(output.Errors);
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(input));
    }

    [Fact]
    public void InPlace_OnWindows_ReadOnlyFile_WithoutForce_IsSkipped()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        File.SetAttributes(input, File.GetAttributes(input) | FileAttributes.ReadOnly);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { InPlace = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Skipped);
        Assert.Empty(output.Errors);
        Assert.Equal("  x  \n", File.ReadAllText(input));
        Assert.NotEqual(0, (int)(File.GetAttributes(input) & FileAttributes.ReadOnly));
        Assert.Contains(
            output.Infos,
            line => line.StartsWith("[SKIP] ", StringComparison.Ordinal)
                && line.Contains("写入权限", StringComparison.Ordinal));
    }

    [Fact]
    public void InPlace_OnWindows_ReadOnlyFile_WithForce_ReplacesAndRestoresReadOnly()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        File.SetAttributes(input, File.GetAttributes(input) | FileAttributes.ReadOnly);
        var output = new RecordingOutput();
        TextJobRequest request = Request(input) with { InPlace = true, Force = true };

        RunSummary summary = Runner(output).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Empty(output.Errors);
        Assert.Equal("x\n", File.ReadAllText(input));
        Assert.NotEqual(0, (int)(File.GetAttributes(input) & FileAttributes.ReadOnly));
    }
}
