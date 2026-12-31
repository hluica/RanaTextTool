using System.Text;

using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;

namespace RanaTextTool.Tests;

internal static class TestData
{
    public static NormalizationModules Modules(params string[] groups)
        => NormalizationModules.FromOptionGroups(groups);

    public static LineRange Range(string text)
    {
        if (!LineRange.TryParse(text, out LineRange? range, out string? error))
        {
            throw new InvalidOperationException(error);
        }

        return range!;
    }

    public static string Repeat(string value, int count)
        => string.Concat(Enumerable.Repeat(value, count));
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ranatexttool-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string FileName(string relativePath)
        => System.IO.Path.Combine(Path, relativePath);

    public string WriteFile(string relativePath, string content)
        => WriteBytes(relativePath, Encoding.UTF8.GetBytes(content));

    public string WriteBytes(string relativePath, byte[] bytes)
    {
        string path = FileName(relativePath);
        string? directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }
}

internal sealed class RecordingOutput : IUserOutput
{
    public List<string> Infos { get; } = [];
    public List<string> Errors { get; } = [];
    public List<string> Summaries { get; } = [];
    public StringBuilder DiffBuffer { get; } = new();

    public string DiffText => DiffBuffer.ToString();

    public string LastSummary => Summaries[^1];

    public void Info(string message) => Infos.Add(message);

    public void Error(string message) => Errors.Add(message);

    public void Summary(string message) => Summaries.Add(message);

    public void WriteDiff(string text) => DiffBuffer.Append(text);
}
