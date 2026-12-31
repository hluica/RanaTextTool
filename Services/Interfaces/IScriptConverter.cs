using RanaTextTool.Models;

namespace RanaTextTool.Services.Interfaces;

public interface IScriptConverter
{
    string ConvertLine(string content, ScriptDirection direction);
}
