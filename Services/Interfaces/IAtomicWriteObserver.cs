namespace RanaTextTool.Services.Interfaces;

/// <summary>由恢复点会话观察原子写入器创建的临时文件，支持中断后的归属校验清理。</summary>
public interface IAtomicWriteObserver
{
    void BeforeCreateTemporaryFile(string path);

    void TemporaryFileCreated(string path);

    void TemporaryFileRemoved(string path);
}
