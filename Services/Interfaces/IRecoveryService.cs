using RanaTextTool.Models;

namespace RanaTextTool.Services.Interfaces;

public interface IRunBackupSession : IDisposable, IAtomicWriteObserver
{
    void EnsureInPlaceSnapshot(string path, byte[] originalBytes, FileMetadataSnapshot? originalMetadata);

    void RecordMutation(string path);

    void CompleteMutation(string path);
}

public interface IRecoveryService
{
    /// <summary>为可能写文件的运行建立候选备份并取得锁；不会写文件的运行返回 null。</summary>
    IRunBackupSession? BeginBackup(TextJobRequest request, JobPlan plan);

    RecoveryStatusResult GetStatus();

    RecoveryRestoreResult Restore(bool dryRun, IUserOutput output, CancellationToken cancellationToken);
}
