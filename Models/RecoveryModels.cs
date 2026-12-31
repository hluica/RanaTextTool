using RanaTextTool.Services;
using RanaTextTool.Utils;

namespace RanaTextTool.Models;

/// <summary>运行开始时的原始参数；只用于状态展示，不执行或重放。</summary>
public sealed record InvocationContext(IReadOnlyList<string> Arguments);

public sealed record RecoveryInvocation(string Command, string WorkingDirectory, string[] Arguments);

public sealed class RecoveryEntry
{
    public string Id { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Kind { get; set; } = "file";
    public bool Existed { get; set; }
    public string? PayloadPath { get; set; }
    public long Length { get; set; }
    public string? Sha256 { get; set; }
    public string? LinkTarget { get; set; }
    public bool LinkIsDirectory { get; set; }
    public FileMetadataSnapshot? Metadata { get; set; }
    public bool Affected { get; set; }
    public bool Completed { get; set; }
    public List<string> CreatedDirectories { get; set; } = [];
    public List<RecoveryAncestorIdentity> Ancestors { get; set; } = [];
}

public sealed class RecoveryAncestorIdentity
{
    public string Path { get; set; } = string.Empty;
    public FileIdentity Identity { get; set; }
}

public sealed class RecoveryRecreatedDirectory
{
    public string RunId { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public FileIdentity Identity { get; set; }
}

public sealed class RecoveryScratchEntry
{
    public string Path { get; set; } = string.Empty;
    public string? RunId { get; set; }
    public bool Created { get; set; }
    public FileIdentity? Identity { get; set; }
    public bool IsSymbolicLink { get; set; }
    public string? LinkTarget { get; set; }
    public bool LinkIsDirectory { get; set; }
}

public sealed class RecoveryManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string RunId { get; set; } = string.Empty;
    public DateTimeOffset CommittedAt { get; set; }
    public RecoveryInvocation Invocation { get; set; } = new("unknown", string.Empty, []);
    public List<RecoveryEntry> Entries { get; set; } = [];
    public List<RecoveryScratchEntry> ScratchEntries { get; set; } = [];
}

public enum RestoreActionKind
{
    RestoreFile,
    RestoreSymlink,
    DeleteFile,
    CreateDirectory,
    RemoveDirectory,
    RemoveTemporaryFile,
}

public sealed record RestoreAction(RestoreActionKind Kind, string Path, string? EntryId = null);

public sealed class RestorePlan
{
    public RecoveryManifest Manifest { get; init; } = new();
    public List<RestoreAction> Actions { get; init; } = [];
}

public sealed class RecoveryRestoreResult
{
    public int Restored { get; set; }
    public int Deleted { get; set; }
    public int CreatedDirectories { get; set; }
    public int RemovedDirectories { get; set; }
    public int CleanedTemporaryFiles { get; set; }
    public int Failed { get; set; }
    public bool HasFailures => Failed > 0;
}

public sealed record RecoveryStatusResult(
    bool HasBackup,
    bool IsUsable,
    string? Error,
    RecoveryManifest? Manifest,
    string? BackupPath = null);

/// <summary>恢复点不可建立或无法安全记录时终止本次写入。</summary>
public sealed class RecoveryException(string message, Exception? innerException = null)
    : Exception(message, innerException);
