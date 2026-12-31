namespace RanaTextTool.Services.Interfaces;

/// <summary>所有人类可读进度、错误和汇总都写到 stderr；只有 diff 正文走 stdout。</summary>
public interface IUserOutput
{
    void Info(string message);

    void Error(string message);

    void Summary(string message);

    void WriteDiff(string text);
}
