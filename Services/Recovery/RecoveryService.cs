using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;
using RanaTextTool.Utils;

namespace RanaTextTool.Services;

/// <summary>当前用户备份目录中的单恢复点存储、备份会话以及恢复执行入口。</summary>
public sealed partial class RecoveryService : IRecoveryService
{
    private const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly Lazy<string> _rootValue;
    private readonly InvocationContext _invocation;
    private readonly FileMetadataPreserver _metadataPreserver = new();

    private string _root => _rootValue.Value;
    private string _manifestPath => Path.Combine(_root, "recovery.json");
    private string _lockPath => Path.Combine(_root, "recovery.lock");
    private string _runsDirectory => Path.Combine(_root, "runs");
    private string _restoreScratchPath => Path.Combine(_root, "restore-scratch.json");
    private string _restoreAncestorsPath => Path.Combine(_root, "restore-ancestors.json");

    [ActivatorUtilitiesConstructor]
    public RecoveryService(InvocationContext invocation)
    {
        _rootValue = new Lazy<string>(RecoveryRootResolver.Resolve);
        _invocation = invocation;
    }

    public RecoveryService(string root, InvocationContext invocation)
    {
        _rootValue = new Lazy<string>(() => Path.GetFullPath(root));
        _invocation = invocation;
    }

    public IRunBackupSession? BeginBackup(TextJobRequest request, JobPlan plan)
    {
        if (!CouldWriteFiles(request, plan))
        {
            return null;
        }

        EnsureRoot();
        RecoveryLock heldLock = AcquireExclusiveLock();
        RunBackupSession? session = null;
        try
        {
            RecoveryManifest? current = null;
            bool hasManifestFile = File.Exists(_manifestPath);
            if (hasManifestFile)
            {
                try
                {
                    current = ReadManifest();
                }
                catch (Exception)
                {
                    // 损坏的旧点不用于清理，也不阻止新运行尝试建立可用的恢复点。
                }
            }

            if (!hasManifestFile || current is not null)
            {
                CleanupOrphanRuns(current?.RunId);
            }

            session = new RunBackupSession(this, heldLock, request, plan);
            session.Prepare();
            return session;
        }
        catch (RecoveryException)
        {
            session?.Dispose();
            if (session is null)
            {
                heldLock.Dispose();
            }

            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            session?.Dispose();
            if (session is null)
            {
                heldLock.Dispose();
            }

            throw new RecoveryException($"无法准备恢复点：{ex.Message}", ex);
        }
    }

    public RecoveryStatusResult GetStatus()
    {
        string backupPath;
        try
        {
            backupPath = _root;
        }
        catch (RecoveryException ex)
        {
            return new RecoveryStatusResult(false, false, ex.Message, null);
        }

        RecoveryLock? readLock = null;
        try
        {
            ValidateExistingRootForRead();
            if (!File.Exists(_manifestPath))
            {
                return new RecoveryStatusResult(false, false, null, null, backupPath);
            }

            readLock = AcquireSharedLock();
            return GetStatusWhileLocked(backupPath);
        }
        catch (RecoveryException ex)
        {
            return new RecoveryStatusResult(true, false, ex.Message, null, backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return new RecoveryStatusResult(true, false, ex.Message, null, backupPath);
        }
        finally
        {
            readLock?.Dispose();
        }
    }

    private RecoveryStatusResult GetStatusWhileLocked(string backupPath)
    {
        try
        {
            RecoveryManifest manifest = ReadManifest();
            string? error = ValidateManifest(manifest, verifyPayloads: true);
            return error is null
                ? new RecoveryStatusResult(true, true, null, manifest, backupPath)
                : new RecoveryStatusResult(true, false, error, manifest, backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return new RecoveryStatusResult(true, false, ex.Message, null, backupPath);
        }
    }

    private static bool CouldWriteFiles(TextJobRequest request, JobPlan plan)
    {
        if (request.Diff)
        {
            return plan.DiffReportPath is not null;
        }

        if (request.DryRun)
        {
            return false;
        }

        return plan.Jobs.Count > 0;
    }

    private void EnsureRoot()
    {
        bool created = false;
        try
        {
            EntryKind kind = ValidateRootEntry();
            if (kind == EntryKind.None)
            {
                Directory.CreateDirectory(_root);
                created = true;
            }

            ValidateRootPermissions(created);
            Directory.CreateDirectory(_runsDirectory);
        }
        catch (RecoveryException)
        {
            if (created)
            {
                TryDeleteDirectory(_root);
            }

            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            if (created)
            {
                TryDeleteDirectory(_root);
            }

            throw new RecoveryException($"无法使用备份位置：{ex.Message}", ex);
        }
    }

    private EntryKind ValidateRootEntry()
    {
        EntryKind kind = ClassifyPath(_root);
        if (kind == EntryKind.Symlink)
        {
            throw new RecoveryException("备份根目录不能是符号链接，拒绝使用。");
        }

        if (kind == EntryKind.File)
        {
            throw new RecoveryException("备份根路径被普通文件占用，拒绝使用。");
        }

        return kind;
    }

    private void ValidateExistingRootForRead()
    {
        try
        {
            if (ValidateRootEntry() != EntryKind.None)
            {
                ValidateRootPermissions(created: false);
            }
        }
        catch (RecoveryException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or NotSupportedException or System.Security.SecurityException)
        {
            throw new RecoveryException($"无法读取备份位置：{ex.Message}", ex);
        }
    }

    private void ValidateRootPermissions(bool created)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        UnixFileMode privateMode =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        if (created)
        {
            File.SetUnixFileMode(_root, privateMode);
        }

        UnixFileMode current = File.GetUnixFileMode(_root);
        UnixFileMode shared = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        if ((current & shared) != 0 || current != privateMode)
        {
            throw new RecoveryException("备份根目录权限过宽或不是私有目录，拒绝使用。");
        }

        uint? owner = TryGetUnixOwner(_root);
        if (owner is not null && owner.Value != GetEffectiveUserId())
        {
            throw new RecoveryException("备份根目录不属于当前用户，拒绝使用。");
        }
    }

    private RecoveryLock AcquireExclusiveLock()
    {
        try
        {
            var stream = new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new RecoveryLock(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new RecoveryException("另一个 RanaTextTool 正在修改文件或恢复备份，未修改任何文件。", ex);
        }
    }

    private RecoveryLock AcquireSharedLock()
    {
        try
        {
            var stream = new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
            return new RecoveryLock(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new RecoveryException("另一个 RanaTextTool 正在修改文件或恢复备份，无法读取一致的恢复点。", ex);
        }
    }

    private void CleanupOrphanRuns(string? keepRunId)
    {
        if (!Directory.Exists(_runsDirectory))
        {
            return;
        }

        foreach (string directory in Directory.EnumerateDirectories(_runsDirectory))
        {
            string name = Path.GetFileName(directory);
            if (!string.Equals(name, keepRunId, StringComparison.Ordinal))
            {
                TryDeleteDirectory(directory);
            }
        }
    }

    private void CleanupRunsExcept(string keepRunId)
        => CleanupOrphanRuns(keepRunId);

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // 旧备份清理由后续成功运行再尽力收尾。
        }
    }

    private RecoveryManifest ReadManifest()
    {
        string json = File.ReadAllText(_manifestPath);
        return JsonSerializer.Deserialize<RecoveryManifest>(json, JsonOptions)
            ?? throw new JsonException("恢复点清单为空。");
    }

    private void WriteManifest(RecoveryManifest manifest)
    {
        string temporary = Path.Combine(_root, ".recovery." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, manifest, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, _manifestPath, overwrite: true);
            FlushDirectoryBestEffort(_root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception)
            {
            }

            throw new RecoveryException($"无法保存恢复点：{ex.Message}", ex);
        }
    }

    private RecoveryInvocation BuildInvocation()
    {
        string[] arguments = _invocation.Arguments.ToArray();
        int commandIndex = Array.FindIndex(
            arguments,
            value => value is "normalize" or "convert");
        string command = commandIndex >= 0 ? arguments[commandIndex] : "unknown";
        string[] commandArguments = commandIndex >= 0
            ? arguments[(commandIndex + 1)..]
            : arguments;
        string workingDirectory;
        try
        {
            workingDirectory = Directory.GetCurrentDirectory();
        }
        catch (Exception)
        {
            workingDirectory = string.Empty;
        }

        return new RecoveryInvocation(command, workingDirectory, commandArguments);
    }

    private string? ValidateManifest(RecoveryManifest manifest, bool verifyPayloads)
    {
        if (manifest.SchemaVersion != CurrentSchemaVersion)
        {
            return $"不支持的恢复点版本：{manifest.SchemaVersion}。";
        }

        if (manifest.CommittedAt == default)
        {
            return "恢复点缺少有效的备份时间。";
        }

        if (manifest.Invocation is null || manifest.Entries is null || manifest.ScratchEntries is null)
        {
            return "恢复点清单缺少必要字段。";
        }

        if (string.IsNullOrWhiteSpace(manifest.RunId)
            || manifest.RunId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || manifest.RunId is "." or "..")
        {
            return "恢复点缺少有效的运行标识。";
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (RecoveryEntry entry in manifest.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || !ids.Add(entry.Id))
            {
                return "恢复点包含缺失或重复的条目标识。";
            }

            if (!IsNormalizedAbsolutePath(entry.Path))
            {
                return $"恢复点包含非绝对路径：{entry.Path}";
            }

            if (entry.CreatedDirectories.Any(directory => !IsNormalizedAbsolutePath(directory))
                || entry.Ancestors.Any(ancestor => !IsNormalizedAbsolutePath(ancestor.Path)))
            {
                return $"恢复点包含非规范化的目录路径：{entry.Path}";
            }

            if (!entry.Affected)
            {
                continue;
            }

            if (!entry.Existed)
            {
                continue;
            }

            if (entry.Kind == "symlink")
            {
                if (entry.LinkTarget is null)
                {
                    return $"符号链接条目缺少原始目标：{entry.Path}";
                }

                continue;
            }

            if (entry.Kind != "file" || entry.PayloadPath is null)
            {
                return $"恢复点条目格式无效：{entry.Path}";
            }

            string? payload = ResolvePayloadPath(entry);
            if (payload is null)
            {
                return $"恢复点载荷路径无效：{entry.Path}";
            }

            if (!verifyPayloads)
            {
                continue;
            }

            try
            {
                byte[] data = File.ReadAllBytes(payload);
                if (data.LongLength != entry.Length
                    || !string.Equals(ComputeSha256(data), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return $"恢复点载荷校验失败：{entry.Path}";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"无法读取恢复点载荷（{entry.Path}）：{ex.Message}";
            }
        }

        foreach (RecoveryScratchEntry scratch in manifest.ScratchEntries)
        {
            if (!IsNormalizedAbsolutePath(scratch.Path))
            {
                return "恢复点包含非规范化的临时文件路径。";
            }
        }

        return null;
    }

    private static bool IsNormalizedAbsolutePath(string path)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            return false;
        }

        try
        {
            string normalized = Path.GetFullPath(path);
            return PathComparer.Comparer.Equals(
                Path.TrimEndingDirectorySeparator(normalized),
                Path.TrimEndingDirectorySeparator(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private string? ResolvePayloadPath(RecoveryEntry entry)
    {
        if (string.IsNullOrEmpty(entry.PayloadPath))
        {
            return null;
        }

        string full = Path.GetFullPath(Path.Combine(_root, entry.PayloadPath));
        string prefix = Path.TrimEndingDirectorySeparator(_root) + Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string runsPrefix = Path.TrimEndingDirectorySeparator(_runsDirectory) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, comparison) && full.StartsWith(runsPrefix, comparison) ? full : null;
    }

    private static string ComputeSha256(byte[] data)
        => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static void FlushDirectoryBestEffort(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        int descriptor = -1;
        try
        {
            descriptor = OpenDirectory(path, 0);
            if (descriptor >= 0)
            {
                _ = Fsync(descriptor);
            }
        }
        catch (Exception)
        {
            // 目录 fsync 是掉电一致性增强；平台不支持时仍保留文件和清单的 Flush(true)。
        }
        finally
        {
            if (descriptor >= 0)
            {
                _ = CloseDescriptor(descriptor);
            }
        }
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenDirectory(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags);

    [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
    private static extern int Fsync(int descriptor);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int CloseDescriptor(int descriptor);

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserId();

    [DllImport("libc", EntryPoint = "stat", SetLastError = true)]
    private static extern unsafe int StatPath(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        byte* buffer);

    private static unsafe uint? TryGetUnixOwner(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            byte* buffer = stackalloc byte[256];
            if (StatPath(path, buffer) != 0)
            {
                return null;
            }

            if (OperatingSystem.IsMacOS())
            {
                return *(uint*)(buffer + 16);
            }

            return RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? *(uint*)(buffer + 28)
                : *(uint*)(buffer + 24);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private sealed class RecoveryLock(FileStream stream) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            stream.Dispose();
        }
    }

    private sealed class RunBackupSession : IRunBackupSession
    {
        private readonly RecoveryService _service;
        private readonly RecoveryLock _lock;
        private readonly TextJobRequest _request;
        private readonly JobPlan _plan;
        private readonly string _runId = NewId();
        private readonly string _runDirectory;
        private readonly Dictionary<string, RecoveryEntry> _entries = new(PathComparer.Comparer);
        private readonly List<RecoveryScratchEntry> _scratch = [];
        private RecoveryManifest? _manifest;
        private bool _active;
        private bool _disposed;

        public RunBackupSession(
            RecoveryService service,
            RecoveryLock heldLock,
            TextJobRequest request,
            JobPlan plan)
        {
            _service = service;
            _lock = heldLock;
            _request = request;
            _plan = plan;
            _runDirectory = Path.Combine(service._runsDirectory, _runId);
            Directory.CreateDirectory(_runDirectory);
            Directory.CreateDirectory(Path.Combine(_runDirectory, "payload"));
        }

        public void Prepare()
        {
            if (_request.Diff)
            {
                if (_plan.DiffReportPath is not null)
                {
                    string reportPath = _plan.DiffReportPath;
                    EntryKind reportKind = ClassifyPath(reportPath);
                    if (reportKind == EntryKind.None)
                    {
                        AddAbsent(reportPath);
                    }
                    else if (reportKind != EntryKind.Directory)
                    {
                        TryPrepareExisting(reportPath);
                    }
                }

                return;
            }

            foreach (TextJob job in _plan.Jobs)
            {
                if (job.InPlace)
                {
                    TryPrepareExisting(job.SourcePath);
                    continue;
                }

                EntryKind kind = ClassifyPath(job.DestinationPath);
                if (kind == EntryKind.Directory)
                {
                    continue;
                }

                if (kind == EntryKind.None)
                {
                    AddAbsent(job.DestinationPath);
                }
                else if (_request.Force)
                {
                    TryPrepareExisting(job.DestinationPath);
                }
            }
        }

        public void EnsureInPlaceSnapshot(string path, byte[] originalBytes, FileMetadataSnapshot? originalMetadata)
        {
            if (_entries.ContainsKey(PathComparer.Key(path)))
            {
                return;
            }

            AddFileEntry(path, originalBytes, originalMetadata);
            if (_active)
            {
                Persist();
            }
        }

        public void RecordMutation(string path)
        {
            string key = PathComparer.Key(path);
            if (!_entries.TryGetValue(key, out RecoveryEntry? entry))
            {
                EntryKind kind = ClassifyPath(path);
                if (kind == EntryKind.None)
                {
                    AddAbsent(path);
                }
                else if (kind == EntryKind.Directory)
                {
                    throw new RecoveryException($"无法在改动前备份目录目标：{path}");
                }
                else if (!TryPrepareExisting(path))
                {
                    throw new RecoveryException($"无法在改动前读取待备份文件：{path}");
                }
            }

            entry = _entries[key];
            entry.Affected = true;
            CaptureAncestorIdentities(entry, path);
            AddMissingDirectories(entry, path);
            if (_active)
            {
                Persist();
                return;
            }

            DateTimeOffset now;
            try
            {
                now = DateTimeOffset.Now;
            }
            catch (Exception)
            {
                now = DateTimeOffset.UtcNow;
            }

            _manifest = new RecoveryManifest
            {
                SchemaVersion = CurrentSchemaVersion,
                RunId = _runId,
                CommittedAt = now,
                Invocation = _service.BuildInvocation(),
                Entries = _entries.Values.ToList(),
                ScratchEntries = _scratch.ToList(),
            };
            Persist();
            _active = true;
            _service.CleanupRunsExcept(_runId);
        }

        public void CompleteMutation(string path)
        {
            if (!_entries.TryGetValue(PathComparer.Key(path), out RecoveryEntry? entry))
            {
                return;
            }

            entry.Completed = true;
            foreach (string directory in entry.CreatedDirectories)
            {
                if (Directory.Exists(directory)
                    && !entry.Ancestors.Any(ancestor => PathComparer.Comparer.Equals(ancestor.Path, directory))
                    && PlatformFileIdentity.TryGet(directory, out FileIdentity identity))
                {
                    entry.Ancestors.Add(new RecoveryAncestorIdentity { Path = directory, Identity = identity });
                }
            }

            if (_active)
            {
                Persist();
            }
        }

        public void BeforeCreateTemporaryFile(string path)
        {
            if (!_active)
            {
                throw new RecoveryException("写入临时文件前尚未提交恢复点。");
            }

            _scratch.Add(new RecoveryScratchEntry { Path = path, RunId = _runId });
            try
            {
                Persist();
            }
            catch (Exception)
            {
                _scratch.RemoveAll(item => string.Equals(item.Path, path, StringComparison.Ordinal));
                throw;
            }
        }

        public void TemporaryFileCreated(string path)
        {
            RecoveryScratchEntry? item = _scratch.LastOrDefault(
                candidate => string.Equals(candidate.Path, path, StringComparison.Ordinal));
            if (item is null)
            {
                return;
            }

            item.Created = true;
            if (PlatformFileIdentity.TryGet(path, out FileIdentity identity))
            {
                item.Identity = identity;
            }

            Persist();
        }

        public void TemporaryFileRemoved(string path)
        {
            _scratch.RemoveAll(candidate => string.Equals(candidate.Path, path, StringComparison.Ordinal));
            if (_active)
            {
                try
                {
                    Persist();
                }
                catch (Exception)
                {
                    // 路径已不在：即使清除登记失败，恢复时也只会看到一个已经消失的临时项。
                }
            }
        }

        private bool TryPrepareExisting(string path)
        {
            return TryCreateExistingEntry(path);
        }

        private bool TryCreateExistingEntry(string path)
        {
            if (_entries.ContainsKey(PathComparer.Key(path)))
            {
                return true;
            }

            EntryKind kind = ClassifyPath(path, out string? linkTarget, out bool linkIsDirectory);
            if (kind == EntryKind.Symlink)
            {
                _entries[PathComparer.Key(path)] = new RecoveryEntry
                {
                    Id = NewId(),
                    Path = path,
                    Kind = "symlink",
                    Existed = true,
                    LinkTarget = linkTarget,
                    LinkIsDirectory = linkIsDirectory,
                };
                return true;
            }

            if (kind != EntryKind.File)
            {
                return false;
            }

            FileMetadataSnapshot? metadata = _service._metadataPreserver.Capture(path);
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return false;
            }

            try
            {
                AddFileEntry(path, bytes, metadata);
            }
            catch (RecoveryException)
            {
                throw;
            }

            return true;
        }

        private RecoveryEntry AddFileEntry(string path, byte[] bytes, FileMetadataSnapshot? metadata)
        {
            string id = NewId();
            string relative = Path.Combine("runs", _runId, "payload", id + ".bin");
            string payload = Path.Combine(_service._root, relative);
            try
            {
                string payloadDirectory = Path.GetDirectoryName(payload)!;
                Directory.CreateDirectory(payloadDirectory);
                using (var stream = new FileStream(
                           payload,
                           FileMode.CreateNew,
                           FileAccess.Write,
                           FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }

                FlushDirectoryBestEffort(payloadDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                throw new RecoveryException($"无法保存待恢复文件的前像：{path}（{ex.Message}）", ex);
            }

            var entry = new RecoveryEntry
            {
                Id = id,
                Path = path,
                Kind = "file",
                Existed = true,
                PayloadPath = relative,
                Length = bytes.LongLength,
                Sha256 = ComputeSha256(bytes),
                Metadata = metadata,
            };
            _entries[PathComparer.Key(path)] = entry;
            return entry;
        }

        private void AddAbsent(string path)
        {
            string key = PathComparer.Key(path);
            if (_entries.ContainsKey(key))
            {
                return;
            }

            _entries[key] = new RecoveryEntry
            {
                Id = NewId(),
                Path = path,
                Kind = "file",
                Existed = false,
            };
        }

        private static void AddMissingDirectories(RecoveryEntry entry, string path)
        {
            var existing = new HashSet<string>(entry.CreatedDirectories, PathComparer.Comparer);
            string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
            while (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                EntryKind kind = ClassifyPath(directory);
                if (kind != EntryKind.None)
                {
                    break;
                }

                if (existing.Add(directory))
                {
                    entry.CreatedDirectories.Add(directory);
                }

                directory = Path.GetDirectoryName(directory);
            }
        }

        private static void CaptureAncestorIdentities(RecoveryEntry entry, string path)
        {
            if (entry.Ancestors.Count > 0)
            {
                return;
            }

            var seen = new HashSet<string>(PathComparer.Comparer);
            string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
            bool complete = true;
            while (!string.IsNullOrEmpty(directory))
            {
                if (Directory.Exists(directory) && seen.Add(directory))
                {
                    if (PlatformFileIdentity.TryGet(directory, out FileIdentity identity))
                    {
                        entry.Ancestors.Add(new RecoveryAncestorIdentity { Path = directory, Identity = identity });
                    }
                    else
                    {
                        complete = false;
                    }
                }

                directory = Path.GetDirectoryName(directory);
            }

            if (!complete)
            {
                entry.Ancestors.Clear();
            }
        }

        private void Persist()
        {
            if (_manifest is null)
            {
                throw new RecoveryException("恢复点尚未提交。");
            }

            _manifest.Entries = _entries.Values.ToList();
            _manifest.ScratchEntries = _scratch.ToList();
            _service.WriteManifest(_manifest);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (!_active)
            {
                TryDeleteDirectory(_runDirectory);
            }

            _lock.Dispose();
        }
    }

    private enum EntryKind
    {
        None,
        Directory,
        File,
        Symlink,
    }

    private static EntryKind ClassifyPath(string path)
        => ClassifyPath(path, out _, out _);

    private static EntryKind ClassifyPath(string path, out string? linkTarget, out bool linkIsDirectory)
    {
        linkTarget = null;
        linkIsDirectory = false;
        try
        {
            linkTarget = new FileInfo(path).LinkTarget;
            if (linkTarget is not null)
            {
                linkIsDirectory = Directory.Exists(path);
                return EntryKind.Symlink;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }

        try
        {
            linkTarget = new DirectoryInfo(path).LinkTarget;
            if (linkTarget is not null)
            {
                linkIsDirectory = true;
                return EntryKind.Symlink;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }

        if (Directory.Exists(path))
        {
            linkTarget = null;
            linkIsDirectory = false;
            return EntryKind.Directory;
        }

        return File.Exists(path) ? EntryKind.File : EntryKind.None;
    }
}
