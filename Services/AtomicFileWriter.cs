using RanaTextTool.Services.Interfaces;

namespace RanaTextTool.Services;

/// <summary>目标同目录临时文件 → 写满并落盘 → 替换；失败时清理临时文件。</summary>
public sealed class AtomicFileWriter(FileMetadataPreserver metadataPreserver) : IAtomicFileWriter
{
    private readonly FileMetadataPreserver _metadataPreserver = metadataPreserver;

    public void WriteAllBytes(
        string destinationPath,
        byte[] data,
        string? modeSourcePath,
        bool preserveMetadata,
        FileMetadataSnapshot? sourceMetadata = null,
        IAtomicWriteObserver? observer = null)
    {
        string? directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string fileName = Path.GetFileName(destinationPath);
        string temporaryPath = Path.Combine(
            directory ?? Directory.GetCurrentDirectory(),
            "." + fileName + "." + Guid.NewGuid().ToString("N") + ".tmp");

        FileMetadataSnapshot? snapshot = preserveMetadata && modeSourcePath is not null
            ? sourceMetadata ?? _metadataPreserver.Capture(modeSourcePath)
            : null;

        observer?.BeforeCreateTemporaryFile(temporaryPath);
        bool createdTemporaryFile = false;
        try
        {
            using (FileStream stream = new(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 65536,
                       FileOptions.None))
            {
                createdTemporaryFile = true;
                observer?.TemporaryFileCreated(temporaryPath);
                stream.Write(data, 0, data.Length);
                stream.Flush(flushToDisk: true);
            }

            if (preserveMetadata && snapshot is not null)
            {
                _metadataPreserver.ApplyBeforeReplace(snapshot, temporaryPath);
            }
            else if (modeSourcePath is not null)
            {
                _metadataPreserver.ApplySourceModeOnly(modeSourcePath, temporaryPath);
            }

            File.Move(temporaryPath, destinationPath, overwrite: true);
            observer?.TemporaryFileRemoved(temporaryPath);
            if (preserveMetadata && snapshot is not null)
            {
                _metadataPreserver.ApplyAfterReplace(snapshot, destinationPath);
            }
        }
        catch
        {
            if (createdTemporaryFile)
            {
                try
                {
                    File.Delete(temporaryPath);
                    observer?.TemporaryFileRemoved(temporaryPath);
                }
                catch (Exception)
                {
                    // 删除失败时保留清理登记，供 fuck 按文件身份重试。
                }
            }
            else
            {
                observer?.TemporaryFileRemoved(temporaryPath);
            }

            throw;
        }
    }
}
