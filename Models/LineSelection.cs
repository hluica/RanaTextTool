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
        if (!hasIncludes && !hasExcludes)
        {
            return null;
        }

        return new LineSelection(
            includes ?? Array.Empty<LineRange>(),
            excludes ?? Array.Empty<LineRange>());
    }

    /// <summary>返回合并、裁剪后的 1 起算闭区间集合，排除优先于包含。</summary>
    public IReadOnlyList<(int Low, int High)> Resolve(int lineCount)
    {
        if (lineCount <= 0)
        {
            return Array.Empty<(int Low, int High)>();
        }

        var baseIntervals = new List<(int Low, int High)>();
        if (Includes.Count > 0)
        {
            foreach (LineRange range in Includes)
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
        foreach (LineRange range in Excludes)
        {
            if (range.Resolve(lineCount) is { } resolved)
            {
                holes.Add(resolved);
            }
        }

        List<(int Low, int High)> mergedBase = Merge(baseIntervals);
        if (holes.Count == 0)
        {
            return mergedBase;
        }

        return Subtract(mergedBase, Merge(holes));
    }

    private static List<(int Low, int High)> Merge(IEnumerable<(int Low, int High)> intervals)
    {
        var sorted = intervals.OrderBy(i => i.Low).ThenBy(i => i.High).ToList();
        var merged = new List<(int Low, int High)>();

        foreach ((int low, int high) in sorted)
        {
            if (merged.Count > 0 && (long)low <= (long)merged[^1].High + 1L)
            {
                var last = merged[^1];
                merged[^1] = (last.Low, Math.Max(last.High, high));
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
