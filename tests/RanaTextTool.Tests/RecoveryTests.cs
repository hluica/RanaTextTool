using System.Text;
using System.Text.Json;

using RanaTextTool.Models;
using RanaTextTool.Services;
using RanaTextTool.Services.Interfaces;
using RanaTextTool.Utils;

namespace RanaTextTool.Tests;

public class RecoveryTests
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

    private static RecoveryService Recovery(TempDirectory temp, params string[] arguments)
        => new(temp.FileName("recovery-root"), new InvocationContext(arguments));

    private static TextJobRunner Runner(RecordingOutput output, IRecoveryService? recovery = null)
        => new(
            new TextCodecService(),
            new TextTransformer(new TextNormalizer(), new OpenCcScriptConverter()),
            new UnifiedDiffService(),
            new AtomicFileWriter(new FileMetadataPreserver()),
            output,
            new FilePermissionService(),
            new FileMetadataPreserver(),
            recovery);

    private static RecoveryRestoreResult Restore(
        RecoveryService recovery,
        RecordingOutput? output = null,
        bool dryRun = false)
        => recovery.Restore(dryRun, output ?? new RecordingOutput(), CancellationToken.None);

    [Fact]
    public void InPlace_Restore_RestoresBytesAndMetadata_AndStatusReportsInvocation()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \r\n");
        DateTime oldTime = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, oldTime);
        UnixFileMode? oldMode = null;
        if (!OperatingSystem.IsWindows())
        {
            oldMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
            File.SetUnixFileMode(path, oldMode.Value);
        }

        RecoveryService recovery = Recovery(temp, "normalize", "note.txt", "--in-place");
        var output = new RecordingOutput();
        TextJobRequest request = Request(path) with { InPlace = true };
        RunSummary summary = Runner(output, recovery).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Equal("original\r\n", File.ReadAllText(path));
        RecoveryStatusResult status = recovery.GetStatus();
        Assert.True(status.IsUsable);
        Assert.NotNull(status.Manifest);
        Assert.Equal("normalize", status.Manifest!.Invocation.Command);
        Assert.Equal(["note.txt", "--in-place"], status.Manifest.Invocation.Arguments);
        Assert.Contains(status.Manifest.Entries, entry => entry.Affected && entry.Existed);

        RecoveryRestoreResult restored = Restore(recovery);
        Assert.False(restored.HasFailures);
        Assert.Equal(1, restored.Restored);
        Assert.Equal("  original  \r\n", File.ReadAllText(path));
        Assert.Equal(oldTime, File.GetLastWriteTimeUtc(path));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(oldMode!.Value, File.GetUnixFileMode(path));
        }

        Assert.Equal(status.Manifest.CommittedAt, recovery.GetStatus().Manifest!.CommittedAt);
    }

    [Fact]
    public void NewDefaultOutput_IsDeletedOnRestore_SourceIsUntouched()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", source);
        TextJobRequest request = Request(source);
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        string destination = temp.FileName("note.normalized.txt");
        Assert.True(File.Exists(destination));

        RecoveryRestoreResult result = Restore(recovery);

        Assert.Equal(0, result.Failed);
        Assert.Equal(1, result.Deleted);
        Assert.False(File.Exists(destination));
        Assert.Equal("  original  \n", File.ReadAllText(source));
    }

    [Fact]
    public void ExistingDestination_WithForce_IsRestored()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("in/note.txt", "  new text  \n");
        string destination = temp.FileName("out/existing.normalized.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllText(destination, "old target\n");
        RecoveryService recovery = Recovery(temp, "normalize", source, "--output", destination, "--force");
        TextJobRequest request = Request(source) with { OutputPath = destination, Force = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal("new text\n", File.ReadAllText(destination));
        RecoveryRestoreResult result = Restore(recovery);

        Assert.False(result.HasFailures);
        Assert.Equal(1, result.Restored);
        Assert.Equal("old target\n", File.ReadAllText(destination));
    }

    [Fact]
    public void NewOutputDirectories_AreRemoved_WhenEmpty()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "  new text  \n");
        string outDir = temp.FileName("created/deep");
        RecoveryService recovery = Recovery(temp, "normalize", source, "--outdir", outDir);
        TextJobRequest request = Request(source) with { OutputDirectory = outDir };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(outDir, "note.txt")));

        RecoveryRestoreResult restored = Restore(recovery);

        Assert.Equal(0, restored.Failed);
        Assert.Equal(1, restored.Deleted);
        Assert.Equal(2, restored.RemovedDirectories);
        Assert.False(Directory.Exists(temp.FileName("created")));
    }

    [Fact]
    public void Restore_RecreatesMissingOriginalParentDirectory()
    {
        using var temp = new TempDirectory();
        string directory = temp.FileName("original/sub");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "note.txt");
        File.WriteAllText(path, "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest request = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        Directory.Delete(temp.FileName("original"), recursive: true);

        var output = new RecordingOutput();
        RecoveryRestoreResult result = Restore(recovery, output);

        Assert.Equal(0, result.Failed);
        Assert.True(result.CreatedDirectories > 0);
        Assert.Equal("  original  \n", File.ReadAllText(path));
        Assert.Contains(output.Infos, line => line.StartsWith("[OK] 创建目录：", StringComparison.Ordinal));

        RecoveryRestoreResult repeated = Restore(recovery);
        Assert.Equal(0, repeated.Failed);
        Assert.Equal("  original  \n", File.ReadAllText(path));
    }

    [Fact]
    public void NoWriteRun_DoesNotReplacePreviousRecoveryPoint()
    {
        using var temp = new TempDirectory();
        string first = temp.WriteFile("first.txt", "  first  \n");
        RecoveryService recovery = Recovery(temp, "normalize", first, "--in-place");
        TextJobRequest firstRequest = Request(first) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(firstRequest, Plan(firstRequest), CancellationToken.None);
        RecoveryManifest before = recovery.GetStatus().Manifest!;

        string second = temp.WriteFile("second.txt", "already\n");
        TextJobRequest secondRequest = Request(second) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(secondRequest, Plan(secondRequest), CancellationToken.None);
        RecoveryManifest after = recovery.GetStatus().Manifest!;

        Assert.Equal(before.RunId, after.RunId);
        Assert.Equal(before.CommittedAt, after.CommittedAt);
        Restore(recovery);
        Assert.Equal("  first  \n", File.ReadAllText(first));
        Assert.Equal("already\n", File.ReadAllText(second));
    }

    [Fact]
    public void SecondMutatingRun_ReplacesPreviousRecoveryPoint()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  first  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest request = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        string firstRunId = recovery.GetStatus().Manifest!.RunId;

        File.WriteAllText(path, "  second  \n");
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        RecoveryManifest secondManifest = recovery.GetStatus().Manifest!;

        Assert.NotEqual(firstRunId, secondManifest.RunId);
        Restore(recovery);
        Assert.Equal("  second  \n", File.ReadAllText(path));
    }

    [Fact]
    public void DryRunAndDiffPreview_DoNotCreateOrReplaceBackup()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest write = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(write, Plan(write), CancellationToken.None);
        string runId = recovery.GetStatus().Manifest!.RunId;

        TextJobRequest preview = Request(path) with { InPlace = true, DryRun = true };
        Runner(new RecordingOutput(), recovery).Run(preview, Plan(preview), CancellationToken.None);
        Assert.Equal(runId, recovery.GetStatus().Manifest!.RunId);

        TextJobRequest diff = Request(path) with { InPlace = true, Diff = true };
        Runner(new RecordingOutput(), recovery).Run(diff, Plan(diff), CancellationToken.None);
        Assert.Equal(runId, recovery.GetStatus().Manifest!.RunId);
        Assert.Equal("original\n", File.ReadAllText(path));
    }

    [Fact]
    public void DiffReport_IsBackedUpAndRestored()
    {
        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "  changed  \n");
        string report = temp.WriteFile("changes.diff", "old report\n");
        RecoveryService recovery = Recovery(temp, "normalize", source, "--diff-output", report, "--force");
        TextJobRequest request = Request(source) with { Diff = true, DiffOutput = report, Force = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        Assert.NotEqual("old report\n", File.ReadAllText(report));

        RecoveryRestoreResult result = Restore(recovery);

        Assert.Equal(1, result.Restored);
        Assert.Equal("old report\n", File.ReadAllText(report));
        Assert.Equal("  changed  \n", File.ReadAllText(source));
    }

    [Fact]
    public void CorruptPayload_FailsBeforeChangingAnyRestoreTarget()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest request = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        string normalized = File.ReadAllText(path);
        RecoveryManifest manifest = recovery.GetStatus().Manifest!;
        RecoveryEntry entry = manifest.Entries.Single(item => item.Affected);
        string payload = Path.Combine(temp.FileName("recovery-root"), entry.PayloadPath!);
        File.WriteAllBytes(payload, [0x00, 0x01, 0x02]);

        Assert.False(recovery.GetStatus().IsUsable);
        RecoveryRestoreResult result = Restore(recovery);

        Assert.True(result.HasFailures);
        Assert.Equal(normalized, File.ReadAllText(path));
    }

    [Fact]
    public void LockContention_RejectsSecondRunBeforeAnyWrite()
    {
        using var temp = new TempDirectory();
        string firstPath = temp.WriteFile("first.txt", "  first  \n");
        string secondPath = temp.WriteFile("second.txt", "  second  \n");
        RecoveryService recovery = Recovery(temp, "normalize", firstPath, "--in-place");
        TextJobRequest first = Request(firstPath) with { InPlace = true };
        IRunBackupSession? session = recovery.BeginBackup(first, Plan(first));
        Assert.NotNull(session);
        try
        {
            TextJobRequest second = Request(secondPath) with { InPlace = true };
            RecoveryException error = Assert.Throws<RecoveryException>(
                () => recovery.BeginBackup(second, Plan(second)));
            Assert.Contains("另一个 RanaTextTool", error.Message);
            Assert.Equal("  second  \n", File.ReadAllText(secondPath));
        }
        finally
        {
            session!.Dispose();
        }
    }

    [Fact]
    public void StatusRead_ReportsBusyInsteadOfMixingWithAnActiveWriter()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  first  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        string root = Path.GetFullPath(temp.FileName("recovery-root"));
        TextJobRequest request = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        Assert.True(recovery.GetStatus().IsUsable);

        IRunBackupSession active = recovery.BeginBackup(request, Plan(request))!;
        try
        {
            RecoveryStatusResult busy = recovery.GetStatus();
            Assert.True(busy.HasBackup);
            Assert.False(busy.IsUsable);
            Assert.Equal(root, busy.BackupPath);
            Assert.Contains("另一个 RanaTextTool", busy.Error);
        }
        finally
        {
            active.Dispose();
        }

        Assert.True(recovery.GetStatus().IsUsable);
        Assert.Equal(root, recovery.GetStatus().BackupPath);
    }

    [Fact]
    public void StatusResult_ReportsBackupPath_WhenNoBackupOrManifestIsCorrupt()
    {
        using var temp = new TempDirectory();
        string root = Path.GetFullPath(temp.FileName("recovery-root"));
        string path = temp.WriteFile("note.txt", "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", "note.txt", "--in-place");

        RecoveryStatusResult empty = recovery.GetStatus();
        Assert.False(empty.HasBackup);
        Assert.Null(empty.Error);
        Assert.Equal(root, empty.BackupPath);

        TextJobRequest request = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        File.WriteAllText(Path.Combine(root, "recovery.json"), "{ not valid json");
        RecoveryStatusResult corrupt = recovery.GetStatus();
        Assert.True(corrupt.HasBackup);
        Assert.False(corrupt.IsUsable);
        Assert.Equal(root, corrupt.BackupPath);
        Assert.NotNull(corrupt.Error);
    }

    [Fact]
    public void StatusRead_RecreatesMissingLockFileInsteadOfReportingBusy()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest request = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        string lockPath = Path.Combine(temp.FileName("recovery-root"), "recovery.lock");
        File.Delete(lockPath);

        RecoveryStatusResult status = recovery.GetStatus();
        RecoveryRestoreResult preview = Restore(recovery, dryRun: true);

        Assert.True(status.IsUsable);
        Assert.False(preview.HasFailures);
        Assert.True(File.Exists(lockPath));
    }

    [Fact]
    public void RegisteredTemporaryFile_IsCleanedOnRestore_OnlyWhenIdentityMatches()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest request = Request(path) with { InPlace = true };
        IRunBackupSession session = recovery.BeginBackup(request, Plan(request))!;
        string scratch = temp.FileName(".note.tmp");
        try
        {
            session.RecordMutation(path);
            session.BeforeCreateTemporaryFile(scratch);
            File.WriteAllText(scratch, "partial");
            session.TemporaryFileCreated(scratch);
        }
        finally
        {
            session.Dispose();
        }

        var preview = new RecordingOutput();
        RecoveryRestoreResult plan = Restore(recovery, preview, dryRun: true);
        Assert.Contains(preview.Infos, line => line.Contains("删除已登记的临时文件", StringComparison.Ordinal));
        Assert.Equal(1, plan.CleanedTemporaryFiles);
        Assert.True(File.Exists(scratch));

        RecoveryRestoreResult result = Restore(recovery);
        Assert.Equal(1, result.CleanedTemporaryFiles);
        Assert.False(File.Exists(scratch));
        Assert.Equal("  original  \n", File.ReadAllText(path));
    }

    [Fact]
    public void ExistingSymlinkTarget_IsRestoredAsSymlink()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string source = temp.WriteFile("note.txt", "  changed  \n");
        string target = temp.WriteFile("target.txt", "target unchanged\n");
        string destination = temp.FileName("note.normalized.txt");
        File.CreateSymbolicLink(destination, "target.txt");
        RecoveryService recovery = Recovery(temp, "normalize", source, "--force");
        TextJobRequest request = Request(source) with { Force = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        Assert.Null(new FileInfo(destination).LinkTarget);

        RecoveryRestoreResult result = Restore(recovery);

        Assert.False(result.HasFailures);
        Assert.Equal("target.txt", new FileInfo(destination).LinkTarget);
        Assert.Equal("target unchanged\n", File.ReadAllText(target));
    }

    [Fact]
    public void RegisteredTemporaryFile_WithChangedIdentity_IsNotDeleted()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest request = Request(path) with { InPlace = true };
        IRunBackupSession session = recovery.BeginBackup(request, Plan(request))!;
        string scratch = temp.FileName(".note.tmp");
        try
        {
            session.RecordMutation(path);
            session.BeforeCreateTemporaryFile(scratch);
            File.WriteAllText(scratch, "owned temp");
            session.TemporaryFileCreated(scratch);
        }
        finally
        {
            session.Dispose();
        }

        File.Move(scratch, scratch + ".old", overwrite: true);
        File.WriteAllText(scratch, "someone else");
        RecoveryRestoreResult result = Restore(recovery);

        Assert.Equal(0, result.CleanedTemporaryFiles);
        Assert.True(File.Exists(scratch));
        Assert.Equal("someone else", File.ReadAllText(scratch));
    }

    [Fact]
    public void RestoreCleanupRecord_IsIndependentFromRecoveryPoint_AndIsCleaned()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest request = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        RecoveryManifest before = recovery.GetStatus().Manifest!;

        string scratch = temp.FileName("restore-leftover.tmp");
        File.WriteAllText(scratch, "partial restored file");
        Assert.True(PlatformFileIdentity.TryGet(scratch, out FileIdentity identity));
        string restoreScratch = Path.Combine(temp.FileName("recovery-root"), "restore-scratch.json");
        File.WriteAllText(
            restoreScratch,
            JsonSerializer.Serialize(new List<RecoveryScratchEntry>
            {
                new() { Path = scratch, Created = true, Identity = identity },
            }));

        var preview = new RecordingOutput();
        RecoveryRestoreResult dryRun = Restore(recovery, preview, dryRun: true);
        Assert.Equal(1, dryRun.CleanedTemporaryFiles);
        Assert.True(File.Exists(scratch));
        Assert.Contains(preview.Infos, line => line.Contains("删除已登记的临时文件", StringComparison.Ordinal));

        RecoveryRestoreResult restored = Restore(recovery);
        Assert.Equal(1, restored.CleanedTemporaryFiles);
        Assert.False(File.Exists(scratch));
        Assert.False(File.Exists(restoreScratch));
        Assert.Equal(before.CommittedAt, recovery.GetStatus().Manifest!.CommittedAt);
    }

    [Fact]
    public void ForceInPlaceOnUnreadableFile_BacksUpOriginalMetadataBeforeGrant()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \n");
        File.SetUnixFileMode(path, UnixFileMode.None);
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place", "--force");
        TextJobRequest request = Request(path) with { InPlace = true, Force = true };
        RunSummary summary = Runner(new RecordingOutput(), recovery).Run(
            request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(path));
        RecoveryEntry entry = recovery.GetStatus().Manifest!.Entries.Single(item => item.Affected);
        Assert.Equal(UnixFileMode.None, entry.Metadata?.UnixMode);

        RecoveryRestoreResult restored = Restore(recovery);
        Assert.Equal(0, restored.Failed);
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(path));
        File.SetUnixFileMode(path, UnixFileMode.UserRead);
        Assert.Equal("  original  \n", File.ReadAllText(path));
    }

    [Fact]
    public void Restore_RejectsChangedOriginalParentDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string originalDirectory = temp.FileName("original");
        Directory.CreateDirectory(originalDirectory);
        string path = Path.Combine(originalDirectory, "note.txt");
        File.WriteAllText(path, "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest request = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);

        string movedDirectory = temp.FileName("original-moved");
        Directory.Move(originalDirectory, movedDirectory);
        Directory.CreateDirectory(originalDirectory);
        string decoy = Path.Combine(originalDirectory, "note.txt");
        File.WriteAllText(decoy, "do not overwrite me\n");

        var output = new RecordingOutput();
        RecoveryRestoreResult result = Restore(recovery, output);

        Assert.Equal(1, result.Failed);
        Assert.Equal("do not overwrite me\n", File.ReadAllText(decoy));
        Assert.Contains(output.Errors, line => line.Contains("祖先目录已变化", StringComparison.Ordinal));
    }

    [Fact]
    public void BackupRoot_IsRejectedWhenItIsASymlink()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string victim = temp.FileName("victim");
        Directory.CreateDirectory(victim);
        string root = temp.FileName("backup-root-link");
        Directory.CreateSymbolicLink(root, victim);
        string path = temp.WriteFile("note.txt", "  original  \n");
        var recovery = new RecoveryService(root, new InvocationContext(["normalize", path, "--in-place"]));
        var output = new RecordingOutput();
        TextJobRequest request = Request(path) with { InPlace = true };

        RunSummary summary = Runner(output, recovery).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Failed);
        Assert.Contains(output.Errors, line => line.Contains("备份根目录", StringComparison.Ordinal));
        Assert.Empty(Directory.EnumerateFileSystemEntries(victim));
        Assert.Equal("  original  \n", File.ReadAllText(path));
        RecoveryStatusResult status = recovery.GetStatus();
        Assert.Equal(Path.GetFullPath(root), status.BackupPath);
        Assert.False(status.IsUsable);
        Assert.Contains("备份根目录", status.Error);
    }

    [Fact]
    public void BackupRoot_IsRejectedWhenPermissionsAreNotPrivate()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string root = temp.FileName("backup-root");
        Directory.CreateDirectory(root);
        File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        string path = temp.WriteFile("note.txt", "  original  \n");
        var recovery = new RecoveryService(root, new InvocationContext(["normalize", path, "--in-place"]));
        var output = new RecordingOutput();
        TextJobRequest request = Request(path) with { InPlace = true };

        RunSummary summary = Runner(output, recovery).Run(request, Plan(request), CancellationToken.None);

        Assert.Equal(1, summary.Failed);
        Assert.Contains(output.Errors, line => line.Contains("权限过宽", StringComparison.Ordinal));
        Assert.Equal("  original  \n", File.ReadAllText(path));
        RecoveryStatusResult status = recovery.GetStatus();
        Assert.Equal(Path.GetFullPath(root), status.BackupPath);
        Assert.False(status.IsUsable);
        Assert.Contains("权限过宽", status.Error);
    }

    [Fact]
    public void RestoreCleanupPersistenceFailure_PreventsTemporaryCreationAndReportsFailure()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "  original  \n");
        RecoveryService recovery = Recovery(temp, "normalize", path, "--in-place");
        TextJobRequest request = Request(path) with { InPlace = true };
        Runner(new RecordingOutput(), recovery).Run(request, Plan(request), CancellationToken.None);
        string normalized = File.ReadAllText(path);
        Directory.CreateDirectory(Path.Combine(temp.FileName("recovery-root"), "restore-scratch.json"));

        var output = new RecordingOutput();
        RecoveryRestoreResult result = Restore(recovery, output);

        Assert.Equal(1, result.Failed);
        Assert.Equal(normalized, File.ReadAllText(path));
        Assert.Contains(output.Errors, line => line.Contains("无法保存恢复清理记录", StringComparison.Ordinal));
    }
}
