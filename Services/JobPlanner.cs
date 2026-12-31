using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;
using RanaTextTool.Utils;

namespace RanaTextTool.Services;

/// <summary>解析输入、扫描目录、映射输出路径并完成所有任务级冲突保护。</summary>
public sealed class JobPlanner(DirectoryScanner scanner) : IJobPlanner
{
    private readonly DirectoryScanner _scanner = scanner;

    public JobPlan Build(TextJobRequest request)
    {
        if (request.Inputs.Count == 0)
        {
            throw new UsageException("至少需要一个输入文件或目录。");
        }

        var resolvedInputs = new List<string>(request.Inputs.Count);
        foreach (string raw in request.Inputs)
        {
            resolvedInputs.Add(PathResolver.ResolveInput(raw));
        }

        if (request.OutputPath is not null)
        {
            if (resolvedInputs.Count > 1)
            {
                throw new UsageException("--output 仅用于单个文件输入；批量处理请使用 --outdir。");
            }

            if (Directory.Exists(resolvedInputs[0]))
            {
                throw new UsageException("--output 不能用于目录输入；请使用 --outdir。");
            }
        }

        string? outputPath = request.OutputPath is null ? null : PathResolver.ResolveFullPath(request.OutputPath);
        if (outputPath is not null)
        {
            if (Directory.Exists(outputPath))
            {
                throw new UsageException($"--output 指向一个目录：{request.OutputPath}");
            }
        }

        string? outputDirectory = request.OutputDirectory is null ? null : PathResolver.ResolveFullPath(request.OutputDirectory);
        if (outputDirectory is not null && File.Exists(outputDirectory))
        {
            throw new UsageException($"--outdir 不是目录：{request.OutputDirectory}");
        }

        var entries = new List<Entry>();
        var roots = new List<string>();
        var seen = new HashSet<string>(PathComparer.Comparer);

        void Add(string path, string? root)
        {
            if (seen.Add(path))
            {
                entries.Add(new Entry(path, root));
            }
        }

        foreach (string path in resolvedInputs)
        {
            if (Directory.Exists(path))
            {
                roots.Add(path);
                foreach (string file in _scanner.Scan(path, request.Recursive, request.Extensions))
                {
                    Add(file, path);
                }
            }
            else if (File.Exists(path))
            {
                Add(path, null);
            }
        }

        if (entries.Count == 0)
        {
            throw new UsageException("没有找到可处理的文件（请检查目录、--recursive 与 --ext）。");
        }

        bool multipleRoots = roots.Count > 1;
        string defaultOutputSuffix = request.Kind switch
        {
            TextJobKind.Normalize => ".normalized",
            TextJobKind.Convert => ".converted",
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Kind, "未知的文本作业类型。"),
        };
        var sourceKeys = new HashSet<string>(PathComparer.Comparer);
        foreach (Entry entry in entries)
        {
            sourceKeys.Add(entry.Path);
        }

        var destinationKeys = new HashSet<string>(PathComparer.Comparer);
        var jobs = new List<TextJob>(entries.Count);

        foreach (Entry entry in entries)
        {
            string destination = request.InPlace
                ? entry.Path
                : outputPath
                    ?? (outputDirectory is not null
                        ? MapToOutDirectory(entry, outputDirectory, multipleRoots)
                        : PathNaming.GetDefaultOutputPath(entry.Path, defaultOutputSuffix));

            string fullDestination = Path.GetFullPath(destination);
            if (!destinationKeys.Add(fullDestination))
            {
                throw new UsageException(
                    $"多个输入的目标路径相同：{PathDisplay.Display(fullDestination)}；请改用 --outdir 或分批处理");
            }

            if (!request.InPlace)
            {
                if (PathComparer.Comparer.Equals(fullDestination, entry.Path))
                {
                    throw new UsageException(
                        $"输出路径与输入路径相同：{PathDisplay.Display(fullDestination)}；如确需原地处理请使用 --in-place");
                }

                if (sourceKeys.Contains(fullDestination))
                {
                    throw new UsageException(
                        $"目标文件 {PathDisplay.Display(fullDestination)} 是本次的另一个输入文件，拒绝覆盖");
                }

                if (Directory.Exists(fullDestination))
                {
                    throw new UsageException($"输出路径是一个目录：{PathDisplay.Display(fullDestination)}");
                }

                if (File.Exists(fullDestination) && PathIdentity.AreSameFile(entry.Path, fullDestination))
                {
                    throw new UsageException(
                        $"目标文件与输入文件是同一个文件（可能是硬链接）：{PathDisplay.Display(fullDestination)}");
                }
            }

            jobs.Add(new TextJob(entry.Path, fullDestination, request.InPlace));
        }

        string? diffReportPath = null;
        if (request.Diff && request.DiffOutput is not null && request.DiffOutput != "-")
        {
            diffReportPath = PathResolver.ResolveFullPath(request.DiffOutput);

            if (Directory.Exists(diffReportPath))
            {
                throw new UsageException($"--diff-output 指向一个目录：{request.DiffOutput}");
            }

            foreach (TextJob job in jobs)
            {
                if (PathComparer.Comparer.Equals(diffReportPath, job.SourcePath))
                {
                    throw new UsageException(
                        $"diff 输出文件不能与输入文件相同：{PathDisplay.Display(diffReportPath)}");
                }

                if (File.Exists(diffReportPath) && PathIdentity.AreSameFile(diffReportPath, job.SourcePath))
                {
                    throw new UsageException(
                        "diff 输出文件与输入文件是同一个文件（可能是硬链接）："
                        + PathDisplay.Display(diffReportPath));
                }
            }

            if (File.Exists(diffReportPath) && !request.Force)
            {
                throw new UsageException(
                    $"diff 输出文件已存在：{PathDisplay.Display(diffReportPath)}；如确需覆盖请加 --force");
            }
        }

        return new JobPlan(jobs, diffReportPath);
    }

    private static string MapToOutDirectory(Entry entry, string outputDirectory, bool multipleRoots)
    {
        if (entry.Root is null)
        {
            return Path.Combine(outputDirectory, Path.GetFileName(entry.Path));
        }

        string prefix = multipleRoots
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(entry.Root))
            : string.Empty;

        string relative = Path.GetRelativePath(entry.Root, entry.Path);
        return string.IsNullOrEmpty(prefix)
            ? Path.Combine(outputDirectory, relative)
            : Path.Combine(outputDirectory, prefix, relative);
    }

    private sealed record Entry(string Path, string? Root);
}
