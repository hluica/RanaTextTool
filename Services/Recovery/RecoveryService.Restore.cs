using System.Security.Cryptography;
using System.Text.Json;

using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;
using RanaTextTool.Utils;

namespace RanaTextTool.Services;

public sealed partial class RecoveryService
{
    public RecoveryRestoreResult Restore(bool dryRun, IUserOutput output, CancellationToken cancellationToken)
    {
        var result = new RecoveryRestoreResult();
        bool hasManifest;
        try
        {
            hasManifest = File.Exists(_manifestPath);
        }
        catch (RecoveryException ex)
        {
            output.Error($"[ERR] {ex.Message}");
            result.Failed = 1;
            return result;
        }

        if (!hasManifest)
        {
            output.Error("[ERR] 没有可用的备份。");
            result.Failed = 1;
            return result;
        }

        if (dryRun)
        {
            RecoveryStatusResult status = GetStatus();
            if (!status.IsUsable || status.Manifest is null)
            {
                output.Error($"[ERR] 恢复点不可用：{status.Error ?? "没有可用的备份。"}");
                result.Failed = 1;
                return result;
            }

            RestorePlan plan;
            try
            {
                plan = BuildRestorePlan(status.Manifest);
            }
            catch (RecoveryException ex)
            {
                output.Error($"[ERR] {ex.Message}");
                result.Failed = 1;
                return result;
            }

            PrintDryRun(plan, output);
            CountPlan(plan, result);
            return result;
        }

        try
        {
            EnsureRoot();
        }
        catch (RecoveryException ex)
        {
            output.Error($"[ERR] {ex.Message}");
            result.Failed = 1;
            return result;
        }

        RecoveryLock heldLock;
        try
        {
            heldLock = AcquireExclusiveLock();
        }
        catch (RecoveryException ex)
        {
            output.Error($"[ERR] {ex.Message}");
            result.Failed = 1;
            return result;
        }

        try
        {
            RecoveryStatusResult status = GetStatusWhileLocked(_root);
            if (!status.IsUsable || status.Manifest is null)
            {
                output.Error($"[ERR] 恢复点不可用：{status.Error ?? "没有可用的备份。"}");
                result.Failed = 1;
                return result;
            }

            RestorePlan plan;
            try
            {
                plan = BuildRestorePlan(status.Manifest);
            }
            catch (RecoveryException ex)
            {
                output.Error($"[ERR] {ex.Message}");
                result.Failed = 1;
                return result;
            }

            result = ExecuteRestore(plan, output, cancellationToken);
            return result;
        }
        finally
        {
            heldLock.Dispose();
        }
    }

    private RestorePlan BuildRestorePlan(RecoveryManifest manifest)
    {
        var actions = new List<RestoreAction>();
        var affected = manifest.Entries.Where(entry => entry.Affected).ToList();

        foreach (RecoveryEntry entry in affected)
        {
            if (!entry.Existed)
            {
                continue;
            }

            AddCreateDirectoryActions(entry, actions);
        }

        foreach (RecoveryEntry entry in affected)
        {
            if (!entry.Existed)
            {
                if (ClassifyPath(entry.Path) != EntryKind.None)
                {
                    actions.Add(new RestoreAction(RestoreActionKind.DeleteFile, entry.Path, entry.Id));
                }

                continue;
            }

            RestoreActionKind kind = entry.Kind == "symlink"
                ? RestoreActionKind.RestoreSymlink
                : RestoreActionKind.RestoreFile;
            actions.Add(new RestoreAction(kind, entry.Path, entry.Id));
        }

        foreach (RecoveryScratchEntry scratch in manifest.ScratchEntries
                     .Concat(LoadRestoreScratchEntries()))
        {
            if (ScratchStillOwned(scratch))
            {
                actions.Add(new RestoreAction(RestoreActionKind.RemoveTemporaryFile, scratch.Path));
            }
        }

        var removals = new List<RestoreAction>();
        foreach (RecoveryEntry entry in affected)
        {
            foreach (string directory in entry.CreatedDirectories.Distinct(PathComparer.Comparer))
            {
                if (Directory.Exists(directory) && ClassifyPath(directory) != EntryKind.Symlink)
                {
                    removals.Add(new RestoreAction(
                        RestoreActionKind.RemoveDirectory, directory, entry.Id));
                }
            }
        }

        actions.AddRange(removals
            .OrderByDescending(action => GetPathDepth(action.Path)));

        return new RestorePlan { Manifest = manifest, Actions = actions };
    }

    private static void AddCreateDirectoryActions(
        RecoveryEntry entry,
        List<RestoreAction> actions)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(entry.Path));
        var missing = new Stack<string>();
        while (!string.IsNullOrEmpty(directory)
               && !Directory.Exists(directory))
        {
            EntryKind kind = ClassifyPath(directory);
            if (kind != EntryKind.None)
            {
                break;
            }

            missing.Push(directory);
            directory = Path.GetDirectoryName(directory);
        }

        while (missing.Count > 0)
        {
            string next = missing.Pop();
            actions.Add(new RestoreAction(RestoreActionKind.CreateDirectory, next, entry.Id));
        }
    }

    private static int GetPathDepth(string path)
        => path.Count(character => character == Path.DirectorySeparatorChar || character == Path.AltDirectorySeparatorChar);

    private static string? ValidateAncestorIdentities(
        RecoveryEntry entry,
        HashSet<string> recreatedDirectories,
        string runId,
        List<RecoveryRecreatedDirectory> recreatedAncestors)
    {
        if (entry.Ancestors.Count == 0)
        {
            return null;
        }

        string? directory = Path.GetDirectoryName(Path.GetFullPath(entry.Path));
        while (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            directory = Path.GetDirectoryName(directory);
        }

        while (!string.IsNullOrEmpty(directory))
        {
            if (recreatedDirectories.Contains(directory))
            {
                directory = Path.GetDirectoryName(directory);
                continue;
            }

            RecoveryRecreatedDirectory? recreated = recreatedAncestors.FirstOrDefault(
                candidate => string.Equals(candidate.RunId, runId, StringComparison.Ordinal)
                    && PathComparer.Comparer.Equals(candidate.Path, directory));
            if (recreated is not null)
            {
                if (!PlatformFileIdentity.TryGet(directory, out FileIdentity currentIdentity)
                    || currentIdentity != recreated.Identity)
                {
                    return $"恢复时重建的祖先目录在之后发生了变化：{directory}";
                }

                directory = Path.GetDirectoryName(directory);
                continue;
            }

            RecoveryAncestorIdentity? recorded = entry.Ancestors.FirstOrDefault(
                ancestor => PathComparer.Comparer.Equals(ancestor.Path, directory));
            if (recorded is not null)
            {
                return PlatformFileIdentity.TryGet(directory, out FileIdentity current)
                    && current == recorded.Identity
                    ? null
                    : $"祖先目录在备份后发生了变化：{directory}";
            }

            if (entry.CreatedDirectories.Any(
                    candidate => PathComparer.Comparer.Equals(candidate, directory)))
            {
                if (ClassifyPath(directory) == EntryKind.Symlink)
                {
                    return $"原本新建的目录现在被符号链接替代：{directory}";
                }

                directory = Path.GetDirectoryName(directory);
                continue;
            }

            return $"父目录不是备份时记录的目录：{directory}";
        }

        return "无法找到可验证的原始父目录。";
    }

    private static bool ScratchStillOwned(RecoveryScratchEntry scratch)
    {
        if (!scratch.Created)
        {
            return false;
        }

        if (scratch.IsSymbolicLink)
        {
            if (scratch.LinkTarget is null
                || ClassifyPath(scratch.Path, out string? linkTarget, out bool linkIsDirectory) != EntryKind.Symlink)
            {
                return false;
            }

            return string.Equals(linkTarget, scratch.LinkTarget, StringComparison.Ordinal)
                && linkIsDirectory == scratch.LinkIsDirectory;
        }

        if (scratch.Identity is null)
        {
            return false;
        }

        if (ClassifyPath(scratch.Path) != EntryKind.File)
        {
            return false;
        }

        return PlatformFileIdentity.TryGet(scratch.Path, out FileIdentity current)
            && current == scratch.Identity.Value;
    }

    private static void PrintDryRun(RestorePlan plan, IUserOutput output)
    {
        foreach (RestoreAction action in plan.Actions)
        {
            output.Info("[DRY] " + Describe(action));
        }

        if (plan.Actions.Count == 0)
        {
            output.Info("[INFO] 没有需要执行的恢复操作。");
        }
    }

    private static void CountPlan(RestorePlan plan, RecoveryRestoreResult result)
    {
        foreach (RestoreAction action in plan.Actions)
        {
            switch (action.Kind)
            {
                case RestoreActionKind.RestoreFile or RestoreActionKind.RestoreSymlink:
                    result.Restored++;
                    break;
                case RestoreActionKind.DeleteFile:
                    result.Deleted++;
                    break;
                case RestoreActionKind.CreateDirectory:
                    result.CreatedDirectories++;
                    break;
                case RestoreActionKind.RemoveDirectory:
                    result.RemovedDirectories++;
                    break;
                case RestoreActionKind.RemoveTemporaryFile:
                    result.CleanedTemporaryFiles++;
                    break;
            }
        }
    }

    private static string Describe(RestoreAction action) => action.Kind switch
    {
        RestoreActionKind.RestoreFile => $"恢复文件：{action.Path}",
        RestoreActionKind.RestoreSymlink => $"恢复符号链接：{action.Path}",
        RestoreActionKind.DeleteFile => $"删除本次运行新建的文件：{action.Path}",
        RestoreActionKind.CreateDirectory => $"创建目录：{action.Path}",
        RestoreActionKind.RemoveDirectory => $"移除本次运行新建的空目录：{action.Path}",
        RestoreActionKind.RemoveTemporaryFile => $"删除已登记的临时文件：{action.Path}",
        _ => action.Path,
    };

    private RecoveryRestoreResult ExecuteRestore(
        RestorePlan plan,
        IUserOutput output,
        CancellationToken cancellationToken)
    {
        var result = new RecoveryRestoreResult();
        var journal = new RestoreScratchJournal(this);
        var observer = new RestoreScratchObserver(journal);
        var invalidEntries = new HashSet<string>(StringComparer.Ordinal);
        var recreatedDirectories = new HashSet<string>(PathComparer.Comparer);
        var recreatedAncestors = LoadRecreatedDirectories();
        RecoveryEntry? FindEntry(string? id)
            => id is null ? null : plan.Manifest.Entries.FirstOrDefault(entry => entry.Id == id);

        foreach (RestoreAction action in plan.Actions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (action.EntryId is not null && action.Kind != RestoreActionKind.RemoveTemporaryFile)
                {
                    RecoveryEntry? actionEntry = FindEntry(action.EntryId);
                    if (actionEntry is not null)
                    {
                        if (invalidEntries.Contains(actionEntry.Id))
                        {
                            continue;
                        }

                        string? ancestorError = ValidateAncestorIdentities(
                            actionEntry,
                            recreatedDirectories,
                            plan.Manifest.RunId,
                            recreatedAncestors);
                        if (ancestorError is not null)
                        {
                            invalidEntries.Add(actionEntry.Id);
                            result.Failed++;
                            output.Error($"[ERR] 恢复路径的祖先目录已变化（{actionEntry.Path}）：{ancestorError}");
                            continue;
                        }
                    }
                }

                bool changed = false;
                switch (action.Kind)
                {
                    case RestoreActionKind.CreateDirectory:
                        if (!Directory.Exists(action.Path))
                        {
                            EnsureNoBlockingEntry(action.Path);
                            Directory.CreateDirectory(action.Path);
                            recreatedDirectories.Add(action.Path);
                            if (PlatformFileIdentity.TryGet(action.Path, out FileIdentity directoryIdentity))
                            {
                                recreatedAncestors.RemoveAll(
                                    candidate => string.Equals(
                                            candidate.RunId,
                                            plan.Manifest.RunId,
                                            StringComparison.Ordinal)
                                        && PathComparer.Comparer.Equals(candidate.Path, action.Path));
                                recreatedAncestors.Add(new RecoveryRecreatedDirectory
                                {
                                    RunId = plan.Manifest.RunId,
                                    Path = action.Path,
                                    Identity = directoryIdentity,
                                });
                                SaveRecreatedDirectories(recreatedAncestors);
                            }

                            result.CreatedDirectories++;
                            changed = true;
                        }

                        break;

                    case RestoreActionKind.RestoreFile:
                        {
                            RecoveryEntry entry = FindEntry(action.EntryId)
                                ?? throw new RecoveryException("恢复点缺少待恢复条目。");
                            RestoreRegularFile(entry, observer, output);
                            result.Restored++;
                            changed = true;
                            break;
                        }

                    case RestoreActionKind.RestoreSymlink:
                        {
                            RecoveryEntry entry = FindEntry(action.EntryId)
                                ?? throw new RecoveryException("恢复点缺少待恢复条目。");
                            RestoreSymbolicLink(entry, journal);
                            result.Restored++;
                            changed = true;
                            break;
                        }

                    case RestoreActionKind.DeleteFile:
                        changed = DeleteCreatedFile(action.Path);
                        if (changed)
                        {
                            result.Deleted++;
                        }

                        break;

                    case RestoreActionKind.RemoveTemporaryFile:
                        changed = DeleteOwnedScratch(action.Path, plan.Manifest, journal);
                        if (changed)
                        {
                            result.CleanedTemporaryFiles++;
                        }

                        break;

                    case RestoreActionKind.RemoveDirectory:
                        changed = RemoveCreatedDirectory(action.Path, output);
                        if (changed)
                        {
                            result.RemovedDirectories++;
                        }

                        break;
                }

                if (changed)
                {
                    output.Info("[OK] " + Describe(action));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (IsExpectedRestoreError(ex))
            {
                result.Failed++;
                output.Error($"[ERR] {Describe(action)}：{ex.Message}");
            }
        }

        return result;
    }

    private void RestoreRegularFile(
        RecoveryEntry entry,
        IAtomicWriteObserver observer,
        IUserOutput output)
    {
        if (entry.PayloadPath is null)
        {
            throw new RecoveryException("恢复点缺少文件载荷。");
        }

        string? payloadPath = ResolvePayloadPath(entry);
        if (payloadPath is null)
        {
            throw new RecoveryException("恢复点载荷路径无效。");
        }

        byte[] data = File.ReadAllBytes(payloadPath);
        if (data.LongLength != entry.Length
            || !string.Equals(ComputeSha256(data), entry.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new RecoveryException("恢复点载荷在恢复前校验失败。");
        }

        if (Directory.Exists(entry.Path) && ClassifyPath(entry.Path) != EntryKind.Symlink)
        {
            throw new RecoveryException("目标现在是一个目录，拒绝覆盖。");
        }

        FileAttributes? originalAttributes = null;
        if (OperatingSystem.IsWindows() && File.Exists(entry.Path))
        {
            originalAttributes = File.GetAttributes(entry.Path);
            if ((originalAttributes.Value & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(entry.Path, originalAttributes.Value & ~FileAttributes.ReadOnly);
            }
        }

        try
        {
            var writer = new AtomicFileWriter(_metadataPreserver);
            writer.WriteAllBytes(
                entry.Path,
                data,
                entry.Metadata?.SourcePath,
                preserveMetadata: entry.Metadata is not null,
                entry.Metadata,
                observer);
        }
        catch
        {
            if (originalAttributes is not null)
            {
                TrySetAttributes(entry.Path, originalAttributes.Value);
            }

            throw;
        }

        ApplyRestoreTimestamps(entry, output);
    }

    private void RestoreSymbolicLink(RecoveryEntry entry, RestoreScratchJournal journal)
    {
        if (entry.LinkTarget is null)
        {
            throw new RecoveryException("恢复点缺少符号链接目标。");
        }

        EntryKind currentKind = ClassifyPath(entry.Path);
        if (currentKind == EntryKind.Directory)
        {
            throw new RecoveryException("目标现在是一个目录，拒绝覆盖。");
        }

        string parent = Path.GetDirectoryName(entry.Path) ?? throw new RecoveryException("符号链接没有父目录。");
        Directory.CreateDirectory(parent);
        string temporary = Path.Combine(
            parent,
            "." + Path.GetFileName(entry.Path) + "." + NewId() + ".recover-link");
        if (ClassifyPath(temporary) != EntryKind.None)
        {
            throw new RecoveryException("用于恢复符号链接的临时路径已被占用。");
        }

        journal.ReserveSymbolicLink(temporary, entry.LinkTarget, entry.LinkIsDirectory);
        try
        {
            if (entry.LinkIsDirectory)
            {
                Directory.CreateSymbolicLink(temporary, entry.LinkTarget);
            }
            else
            {
                File.CreateSymbolicLink(temporary, entry.LinkTarget);
            }

            journal.ConfirmSymbolicLink(temporary);

            try
            {
                File.Move(temporary, entry.Path, overwrite: true);
            }
            catch (Exception ex) when (OperatingSystem.IsWindows()
                && entry.LinkIsDirectory
                && currentKind == EntryKind.Symlink
                && ex is IOException or UnauthorizedAccessException)
            {
                if (Directory.Exists(entry.Path) && !File.Exists(entry.Path))
                {
                    Directory.Delete(entry.Path);
                }
                else
                {
                    File.Delete(entry.Path);
                }

                Directory.Move(temporary, entry.Path);
            }

            journal.TryRemoveWithoutThrowing(temporary);
        }
        finally
        {
            try
            {
                if (ClassifyPath(temporary) == EntryKind.Symlink)
                {
                    if (entry.LinkIsDirectory)
                    {
                        Directory.Delete(temporary);
                    }
                    else
                    {
                        File.Delete(temporary);
                    }
                    journal.TryRemoveWithoutThrowing(temporary);
                }
            }
            catch (Exception)
            {
            }
        }
    }

    private void ApplyRestoreTimestamps(RecoveryEntry entry, IUserOutput output)
    {
        FileMetadataSnapshot? metadata = entry.Metadata;
        if (metadata is null)
        {
            return;
        }

        FileAttributes? originalAttributes = null;
        bool clearedReadOnly = false;
        if (OperatingSystem.IsWindows() && File.Exists(entry.Path))
        {
            try
            {
                originalAttributes = File.GetAttributes(entry.Path);
                if ((originalAttributes.Value & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(entry.Path, originalAttributes.Value & ~FileAttributes.ReadOnly);
                    clearedReadOnly = true;
                }
            }
            catch (Exception ex) when (IsExpectedRestoreError(ex))
            {
                output.Info($"[WARN] 无法临时调整时间戳写入权限：{entry.Path}");
            }
        }

        bool failed = false;
        try
        {
            if (metadata.LastWriteTimeUtc is { } lastWrite)
            {
                File.SetLastWriteTimeUtc(entry.Path, lastWrite);
            }

            if (metadata.LastAccessTimeUtc is { } lastAccess)
            {
                File.SetLastAccessTimeUtc(entry.Path, lastAccess);
            }
        }
        catch (Exception ex) when (IsExpectedRestoreError(ex))
        {
            failed = true;
        }
        finally
        {
            if (clearedReadOnly && originalAttributes is not null)
            {
                TrySetAttributes(entry.Path, originalAttributes.Value);
            }
        }

        if (failed)
        {
            output.Info($"[WARN] 元数据中的时间戳未能还原：{entry.Path}");
        }
    }

    private static void TrySetAttributes(string path, FileAttributes attributes)
    {
        try
        {
            File.SetAttributes(path, attributes);
        }
        catch (Exception)
        {
        }
    }

    private static bool DeleteCreatedFile(string path)
    {
        EntryKind kind = ClassifyPath(path);
        if (kind == EntryKind.Directory)
        {
            throw new RecoveryException("目标现在是一个目录，拒绝递归删除。");
        }

        if (kind == EntryKind.None)
        {
            return false;
        }

        if (OperatingSystem.IsWindows() && kind == EntryKind.File)
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }

        if (kind == EntryKind.Symlink && Directory.Exists(path))
        {
            Directory.Delete(path);
        }
        else
        {
            File.Delete(path);
        }

        return true;
    }

    private bool DeleteOwnedScratch(
        string path,
        RecoveryManifest manifest,
        RestoreScratchJournal journal)
    {
        RecoveryScratchEntry? scratch = manifest.ScratchEntries
            .Concat(journal.Entries)
            .LastOrDefault(item => string.Equals(item.Path, path, StringComparison.Ordinal));
        if (scratch is null || !ScratchStillOwned(scratch))
        {
            return false;
        }

        EntryKind scratchKind = ClassifyPath(path);
        if (scratch.IsSymbolicLink)
        {
            if (scratchKind != EntryKind.Symlink)
            {
                return false;
            }

            if (Directory.Exists(path) && !File.Exists(path))
            {
                Directory.Delete(path);
            }
            else
            {
                File.Delete(path);
            }

            journal.Remove(path);
            return true;
        }

        if (scratchKind != EntryKind.File)
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }

        File.Delete(path);
        journal.Remove(path);
        return true;
    }

    private static bool RemoveCreatedDirectory(string path, IUserOutput output)
    {
        if (!Directory.Exists(path))
        {
            return false;
        }

        if (ClassifyPath(path) == EntryKind.Symlink)
        {
            output.Info($"[WARN] 原新建目录位置现在是符号链接，未移除：{path}");
            return false;
        }

        if (Directory.EnumerateFileSystemEntries(path).Any())
        {
            output.Info($"[SKIP] 本次运行新建的目录仍非空，未移除：{path}");
            return false;
        }

        Directory.Delete(path, recursive: false);
        return true;
    }

    private static void EnsureNoBlockingEntry(string path)
    {
        EntryKind kind = ClassifyPath(path);
        if (kind == EntryKind.File)
        {
            throw new RecoveryException("父路径位置被普通文件挡住。");
        }
    }

    private static bool IsExpectedRestoreError(Exception exception)
        => exception is RecoveryException
            or IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException
            or NotSupportedException
            or ArgumentException;

    private List<RecoveryRecreatedDirectory> LoadRecreatedDirectories()
    {
        if (!File.Exists(_restoreAncestorsPath))
        {
            return [];
        }

        try
        {
            List<RecoveryRecreatedDirectory> entries =
                JsonSerializer.Deserialize<List<RecoveryRecreatedDirectory>>(
                    File.ReadAllText(_restoreAncestorsPath),
                    JsonOptions)
                ?? [];
            return entries.Any(entry => !IsNormalizedAbsolutePath(entry.Path)) ? [] : entries;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // 无法证明是恢复时重建的目录时退回原有身份校验，宁可拒绝也不误写。
            return [];
        }
    }

    private void SaveRecreatedDirectories(List<RecoveryRecreatedDirectory> entries)
    {
        string temporary = Path.Combine(
            _root,
            ".restore-ancestors." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, entries, JsonOptions);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temporary, _restoreAncestorsPath, overwrite: true);
                FlushDirectoryBestEffort(_root);
            }
            finally
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new RecoveryException($"无法保存恢复重建目录的校验记录：{ex.Message}", ex);
        }
    }

    private List<RecoveryScratchEntry> LoadRestoreScratchEntries()
    {
        if (!File.Exists(_restoreScratchPath))
        {
            return [];
        }

        try
        {
            List<RecoveryScratchEntry> entries =
                JsonSerializer.Deserialize<List<RecoveryScratchEntry>>(
                    File.ReadAllText(_restoreScratchPath),
                    JsonOptions)
                ?? [];
            return entries.Any(entry => !IsNormalizedAbsolutePath(entry.Path))
                ? throw new RecoveryException("恢复清理记录包含非规范化的绝对路径。")
                : entries;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new RecoveryException($"无法读取恢复清理记录：{ex.Message}", ex);
        }
    }

    private void SaveRestoreScratchEntries(List<RecoveryScratchEntry> entries)
    {
        try
        {
            if (entries.Count == 0)
            {
                if (File.Exists(_restoreScratchPath))
                {
                    File.Delete(_restoreScratchPath);
                }

                return;
            }

            string temporary = Path.Combine(
                _root,
                ".restore-scratch." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, entries, JsonOptions);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temporary, _restoreScratchPath, overwrite: true);
                FlushDirectoryBestEffort(_root);
            }
            finally
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new RecoveryException($"无法保存恢复清理记录：{ex.Message}", ex);
        }
    }

    private sealed class RestoreScratchJournal(RecoveryService service)
    {
        private List<RecoveryScratchEntry>? _entries;

        public List<RecoveryScratchEntry> Entries => _entries ??= service.LoadRestoreScratchEntries();

        public void Save() => service.SaveRestoreScratchEntries(Entries);

        public void Remove(string path)
        {
            _entries = Entries;
            _entries.RemoveAll(item => string.Equals(item.Path, path, StringComparison.Ordinal));
            Save();
        }

        public void ReserveSymbolicLink(string path, string target, bool isDirectory)
        {
            var entry = new RecoveryScratchEntry
            {
                Path = path,
                IsSymbolicLink = true,
                LinkTarget = target,
                LinkIsDirectory = isDirectory,
            };
            Entries.Add(entry);
            try
            {
                Save();
            }
            catch (RecoveryException)
            {
                Entries.Remove(entry);
                throw;
            }
        }

        public void ConfirmSymbolicLink(string path)
        {
            RecoveryScratchEntry? entry = Entries.LastOrDefault(
                candidate => string.Equals(candidate.Path, path, StringComparison.Ordinal));
            if (entry is null)
            {
                throw new RecoveryException("缺少恢复符号链接的临时项登记。");
            }

            entry.Created = true;
            Save();
        }

        public void TryRemoveWithoutThrowing(string path)
        {
            try
            {
                Remove(path);
            }
            catch (RecoveryException)
            {
                // 路径已不存在；残留登记不会命中下一次身份或目标校验。
            }
        }
    }

    private sealed class RestoreScratchObserver(RestoreScratchJournal journal) : IAtomicWriteObserver
    {
        public void BeforeCreateTemporaryFile(string path)
        {
            var entry = new RecoveryScratchEntry { Path = path };
            journal.Entries.Add(entry);
            try
            {
                journal.Save();
            }
            catch (RecoveryException)
            {
                journal.Entries.Remove(entry);
                throw;
            }
        }

        public void TemporaryFileCreated(string path)
        {
            RecoveryScratchEntry? entry = journal.Entries.LastOrDefault(
                candidate => string.Equals(candidate.Path, path, StringComparison.Ordinal));
            if (entry is null)
            {
                return;
            }

            entry.Created = true;
            if (PlatformFileIdentity.TryGet(path, out FileIdentity identity))
            {
                entry.Identity = identity;
            }

            journal.Save();
        }

        public void TemporaryFileRemoved(string path)
        {
            journal.TryRemoveWithoutThrowing(path);
        }
    }
}
