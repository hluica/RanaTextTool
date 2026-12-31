using RanaTextTool.Models;

namespace RanaTextTool.Services.Interfaces;

public interface ITextNormalizer
{
    string NormalizeLine(string content, NormalizationModules modules);
}
