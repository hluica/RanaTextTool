using RanaTextTool.Models;

namespace RanaTextTool.Services.Interfaces;

public interface ITextJobRunner
{
    RunSummary Run(TextJobRequest request, JobPlan plan, CancellationToken cancellationToken);
}
