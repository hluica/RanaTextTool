namespace RanaTextTool.Models;

/// <summary>参数、路径或选项冲突；在开始处理文件前返回退出码 2。</summary>
public sealed class UsageException(string message) : Exception(message);

/// <summary>单个文件可预期的处理错误；计入失败并继续其他文件。</summary>
public sealed class TextProcessingException : Exception
{
    public TextProcessingException(string message) : base(message)
    {
    }

    public TextProcessingException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
