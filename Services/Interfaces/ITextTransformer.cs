using RanaTextTool.Models;

namespace RanaTextTool.Services.Interfaces;

public interface ITextTransformer
{
    string Transform(string text, TextTransformPlan plan, LineSelection? selection);
}
