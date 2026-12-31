using RanaTextTool.Services;

namespace RanaTextTool.Services.Interfaces;

public interface IAtomicFileWriter
{
    /// <summary>
    /// 将完整字节写入目标同目录的临时文件并原子替换目标。
    /// modeSourcePath 用于沿用权限；preserveMetadata 仅原地替换时为 true。
    /// sourceMetadata 是调用方在临时授权前捕获的原始元数据；为 null 时由写入器现场捕获。
    /// </summary>
    void WriteAllBytes(
        string destinationPath,
        byte[] data,
        string? modeSourcePath,
        bool preserveMetadata,
        FileMetadataSnapshot? sourceMetadata = null,
        IAtomicWriteObserver? observer = null);
}
