namespace RanaTextTool.Services.Interfaces;

public interface IUnifiedDiffService
{
    string Format(string label, string before, string after);
}
