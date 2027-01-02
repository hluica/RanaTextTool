namespace RanaTextTool.Models;

/// <summary>--include 与 --exclude 的区间集合；未指定 include 时从全部行开始。</summary>
public sealed record LineSelection(
    IReadOnlyList<LineRange> Includes,
    IReadOnlyList<LineRange> Excludes)
{
    public static LineSelection? CreateOrNull(
        IReadOnlyList<LineRange>? includes,
        IReadOnlyList<LineRange>? excludes)
    {
        bool hasIncludes = includes is { Count: > 0 };
        bool hasExcludes = excludes is { Count: > 0 };
        return !hasIncludes && !hasExcludes
            ? null
            : new LineSelection(
            includes ?? [],
            excludes ?? []);
    }

    /// <summary>返回合并、裁剪后的 1 起算闭区间集合，排除优先于包含。</summary>
    public IReadOnlyList<(int Low, int High)> Resolve(int lineCount)
    {
        if (lineCount <= 0)
        {
            return [];
        }

        var baseIntervals = new List<(int Low, int High)>();
        if (Includes.Count > 0)
        {
            foreach (var range in Includes)
            {
                if (range.Resolve(lineCount) is { } resolved)
                {
                    baseIntervals.Add(resolved);
                }
            }
        }
        else
        {
            baseIntervals.Add((1, lineCount));
        }

        var holes = new List<(int Low, int High)>();
        foreach (var range in Excludes)
        {
            if (range.Resolve(lineCount) is { } resolved)
            {
                holes.Add(resolved);
            }
        }

        var mergedBase = Merge(baseIntervals);
        return holes.Count == 0 ? mergedBase : Subtract(mergedBase, Merge(holes));
    }

    private static List<(int Low, int High)> Merge(IEnumerable<(int Low, int High)> intervals)
    {
        var sorted = intervals.OrderBy(i => i.Low).ThenBy(i => i.High).ToList();
        var merged = new List<(int Low, int High)>();

        foreach ((int low, int high) in sorted)
        {
            if (merged.Count > 0 && (long)low <= (long)merged[^1].High + 1L)
            {
                var (Low, High) = merged[^1];
                merged[^1] = (Low, Math.Max(High, high));
            }
            else
            {
                merged.Add((low, high));
            }
        }

        return merged;
    }

    private static List<(int Low, int High)> Subtract(
        IReadOnlyList<(int Low, int High)> baseIntervals,
        IReadOnlyList<(int Low, int High)> holes)
    {
        var result = new List<(int Low, int High)>();

        foreach ((int low, int high) in baseIntervals)
        {
            long cursor = low;
            foreach ((int holeLow, int holeHigh) in holes)
            {
                if (holeHigh < cursor)
                {
                    continue;
                }

                if (holeLow > high)
                {
                    break;
                }

                if (holeLow > cursor)
                {
                    result.Add(((int)cursor, Math.Min(high, holeLow - 1)));
                }

                cursor = Math.Max(cursor, (long)holeHigh + 1L);
                if (cursor > high)
                {
                    break;
                }
            }

            if (cursor <= high)
            {
                result.Add(((int)cursor, high));
            }
        }

        return result;
    }
}
