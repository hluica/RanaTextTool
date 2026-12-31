namespace RanaTextTool.Models;

public enum JobOutcome
{
    Updated,
    Unchanged,
    Skipped,
    Failed,
}

/// <summary>逐文件统计；汇总行与退出码都由它推导。</summary>
public sealed class RunSummary
{
    public int Updated { get; private set; }
    public int Unchanged { get; private set; }
    public int Skipped { get; private set; }
    public int Failed { get; private set; }

    public bool HasFailures => Failed > 0;

    public void Record(JobOutcome outcome)
    {
        switch (outcome)
        {
            case JobOutcome.Updated:
                Updated++;
                break;
            case JobOutcome.Unchanged:
                Unchanged++;
                break;
            case JobOutcome.Skipped:
                Skipped++;
                break;
            case JobOutcome.Failed:
                Failed++;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null);
        }
    }
}
