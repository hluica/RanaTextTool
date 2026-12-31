using RanaTextTool.Models;

namespace RanaTextTool.Services.Interfaces;

public interface IJobPlanner
{
    JobPlan Build(TextJobRequest request);
}
