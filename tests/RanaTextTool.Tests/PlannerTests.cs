using System.Runtime.InteropServices;

using RanaTextTool.Models;
using RanaTextTool.Services;
using RanaTextTool.Utils;

namespace RanaTextTool.Tests;

public class PlannerTests
{
    private static readonly JobPlanner Planner = new(new DirectoryScanner());

    private static TextJobRequest Request(params string[] inputs)
        => new()
        {
            Inputs = inputs,
            Transform = new TextTransformPlan(NormalizationModules.All),
            Extensions = ExtensionFilter.Defaults,
        };

    [Fact]
    public void RecursiveScan_UsesNaturalSort_FilesBeforeSubdirectories()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("file10.txt", "x");
        temp.WriteFile("file2.txt", "x");
        temp.WriteFile("file1.txt", "x");
        temp.WriteFile("a.md", "x");
        temp.WriteFile("z.bin", "x");
        temp.WriteFile(".hidden.txt", "x");
        temp.WriteFile("sub10/x.txt", "x");
        temp.WriteFile("sub2/y.txt", "x");
        temp.WriteFile(".hiddenDir/h.txt", "x");
        temp.WriteFile(".git/g.txt", "x");
        temp.WriteFile("node_modules/n.txt", "x");

        JobPlan recursive = Planner.Build(Request(temp.Path) with { Recursive = true });
        JobPlan nonRecursive = Planner.Build(Request(temp.Path) with { Recursive = false });

        string[] relative = recursive.Jobs
            .Select(j => Path.GetRelativePath(temp.Path, j.SourcePath).Replace('\\', '/'))
            .ToArray();
        string[] rootOnly = nonRecursive.Jobs
            .Select(j => Path.GetRelativePath(temp.Path, j.SourcePath).Replace('\\', '/'))
            .ToArray();

        Assert.Equal(new[]
        {
            "a.md", "file1.txt", "file2.txt", "file10.txt",
            "sub2/y.txt", "sub10/x.txt",
        }, relative);
        Assert.Equal(new[] { "a.md", "file1.txt", "file2.txt", "file10.txt" }, rootOnly);
    }

    [Fact]
    public void ExplicitFile_IsNotSubjectToExtensionWhitelist()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("notes.bin", "explicit");

        JobPlan plan = Planner.Build(Request(path));

        Assert.Single(plan.Jobs);
        Assert.Equal(path, plan.Jobs[0].SourcePath);
    }

    [Fact]
    public void DirectoryWithoutMatchingFiles_IsAUsageError()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("only.bin", "x");
        temp.WriteFile(".hidden.txt", "x");
        Directory.CreateDirectory(temp.FileName("empty"));

        Assert.Throws<UsageException>(() => Planner.Build(Request(temp.Path)));

        string[] emptyInput = [temp.FileName("empty")];
        Assert.Throws<UsageException>(() => Planner.Build(Request(emptyInput)));
    }

    [Fact]
    public void DefaultOutputName_FollowsPathlibStemAndSuffixSemantics()
    {
        using var temp = new TempDirectory();
        string[] names = ["note.txt", "archive.tar.gz", ".bashrc", "trail."];
        foreach (string name in names)
        {
            temp.WriteFile(name, "x");
        }

        var expected = new Dictionary<string, string>
        {
            ["note.txt"] = "note.normalized.txt",
            ["archive.tar.gz"] = "archive.tar.normalized.gz",
            [".bashrc"] = ".bashrc.normalized",
            // Windows 的 Path.GetFullPath 会去掉结尾的点，POSIX 保留。
            ["trail."] = OperatingSystem.IsWindows() ? "trail.normalized" : "trail.normalized.",
        };

        foreach (string name in names)
        {
            JobPlan plan = Planner.Build(Request(temp.FileName(name)));
            Assert.Equal(
                Path.Combine(temp.Path, expected[name]),
                plan.Jobs.Single().DestinationPath);
        }
    }

    [Fact]
    public void OutDir_OneRootPreservesRelativePaths_ExplicitFilesGoToRootName()
    {
        using var temp = new TempDirectory();
        string root = Path.Combine(temp.Path, "src");
        string extra = Path.Combine(temp.Path, "extra");
        temp.WriteFile("src/a.txt", "x");
        temp.WriteFile("src/sub/b.txt", "x");
        temp.WriteFile("extra/c.txt", "x");
        string outDir = Path.Combine(temp.Path, "cleaned");

        JobPlan plan = Planner.Build(Request(root, Path.Combine(extra, "c.txt")) with
        {
            Recursive = true,
            OutputDirectory = outDir,
        });

        Assert.Equal(new[]
        {
            Path.Combine(outDir, "a.txt"),
            Path.Combine(outDir, "sub", "b.txt"),
            Path.Combine(outDir, "c.txt"),
        }, plan.Jobs.Select(j => j.DestinationPath).ToArray());
    }

    [Fact]
    public void OutDir_MultipleRootsPrefixEachRootName()
    {
        using var temp = new TempDirectory();
        string root1 = Path.Combine(temp.Path, "root1");
        string root2 = Path.Combine(temp.Path, "root2");
        temp.WriteFile("root1/a.txt", "x");
        temp.WriteFile("root1/sub/b.txt", "x");
        temp.WriteFile("root2/a.txt", "x");
        string outDir = Path.Combine(temp.Path, "cleaned");

        JobPlan plan = Planner.Build(Request(root1, root2) with
        {
            Recursive = true,
            OutputDirectory = outDir,
        });

        Assert.Equal(new[]
        {
            Path.Combine(outDir, "root1", "a.txt"),
            Path.Combine(outDir, "root1", "sub", "b.txt"),
            Path.Combine(outDir, "root2", "a.txt"),
        }, plan.Jobs.Select(j => j.DestinationPath).ToArray());
    }

    [Fact]
    public void OutputProtections_RejectInputOverwrite_EvenWithForce()
    {
        using var temp = new TempDirectory();
        string path = temp.WriteFile("note.txt", "x");

        Assert.Throws<UsageException>(() => Planner.Build(Request(path) with { OutputPath = path }));
        Assert.Throws<UsageException>(() => Planner.Build(Request(path) with { OutputPath = path, Force = true }));
        Assert.Throws<UsageException>(() => Planner.Build(Request(path, path + ".copy") with { OutputPath = path + ".copy" }));
    }

    [Fact]
    public void OutputProtections_RejectDefaultOutputThatIsAnotherInput()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("note.txt", "x");
        string other = temp.WriteFile("note.normalized.txt", "x");

        Assert.Throws<UsageException>(() => Planner.Build(Request(input, other)));
    }

    [Fact]
    public void OutputProtections_RejectDuplicateOutDirDestinations_AndDirectoryDestinations()
    {
        using var temp = new TempDirectory();
        string root = Path.Combine(temp.Path, "one");
        string otherRoot = Path.Combine(temp.Path, "two");
        string first = temp.WriteFile("one/a.txt", "x");
        string second = temp.WriteFile("two/a.txt", "x");
        string outDir = Path.Combine(temp.Path, "out");

        Assert.Throws<UsageException>(() => Planner.Build(Request(first, second) with { OutputDirectory = outDir }));

        string input = temp.WriteFile("dir-conflict.txt", "x");
        Directory.CreateDirectory(Path.Combine(temp.Path, "dir-conflict.normalized.txt"));
        Assert.Throws<UsageException>(() => Planner.Build(Request(input)));
    }

    [Fact]
    public void ExistingRegularDestination_IsAllowedInPlan_AndHandledByRunner()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "x");
        string destination = temp.WriteFile("a.normalized.txt", "old");

        JobPlan plan = Planner.Build(Request(input));

        Assert.Equal(destination, plan.Jobs.Single().DestinationPath);
    }

    [Fact]
    public void DiffReport_Validation_FollowsInputAndForceProtections()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", " x ");
        string report = temp.FileName("changes.diff");

        JobPlan plan = Planner.Build(Request(input) with { Diff = true, DiffOutput = report });
        Assert.Equal(Path.GetFullPath(report), plan.DiffReportPath);

        File.WriteAllText(report, "old");
        Assert.Throws<UsageException>(() => Planner.Build(Request(input) with { Diff = true, DiffOutput = report }));
        JobPlan forced = Planner.Build(Request(input) with { Diff = true, DiffOutput = report, Force = true });
        Assert.Equal(Path.GetFullPath(report), forced.DiffReportPath);

        Assert.Throws<UsageException>(() => Planner.Build(Request(input) with
        {
            Diff = true,
            DiffOutput = input,
            Force = true,
        }));

        JobPlan stdoutPlan = Planner.Build(Request(input) with { Diff = true, DiffOutput = "-" });
        Assert.Null(stdoutPlan.DiffReportPath);
    }

    [Fact]
    public void DiffReport_CannotBeHardLinkOfInput()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", " x ");
        string report = temp.FileName("linked.diff");
        CreateHardLink(input, report);

        Assert.Throws<UsageException>(() => Planner.Build(Request(input) with
        {
            Diff = true,
            DiffOutput = report,
            Force = true,
        }));
    }

    [Fact]
    public void HardLinkedOutput_IsRejected_EvenWithForce()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", " x ");
        string linked = temp.FileName("linked.txt");
        CreateHardLink(input, linked);

        Assert.Throws<UsageException>(() => Planner.Build(Request(input) with
        {
            OutputPath = linked,
            Force = true,
        }));
    }

    [Fact]
    public void Symlinks_AreSkippedDuringDirectoryScan()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        temp.WriteFile("real.txt", "x");
        temp.WriteFile("realDir/nested.txt", "x");
        File.CreateSymbolicLink(temp.FileName("link.txt"), temp.FileName("real.txt"));
        Directory.CreateSymbolicLink(temp.FileName("linkDir"), temp.FileName("realDir"));

        JobPlan plan = Planner.Build(Request(temp.Path) with { Recursive = true });
        string[] relative = plan.Jobs
            .Select(j => Path.GetRelativePath(temp.Path, j.SourcePath).Replace('\\', '/'))
            .ToArray();

        Assert.Equal(new[] { "real.txt", "realDir/nested.txt" }, relative);
    }

    [Fact]
    public void OutputPath_DirectoryOrMultipleInputs_IsRejected()
    {
        using var temp = new TempDirectory();
        string first = temp.WriteFile("a.txt", "x");
        string second = temp.WriteFile("b.txt", "x");
        string directory = temp.FileName("existing-dir");
        Directory.CreateDirectory(directory);

        Assert.Throws<UsageException>(() => Planner.Build(Request(first) with { OutputPath = directory }));
        Assert.Throws<UsageException>(() => Planner.Build(Request(first, second) with { OutputPath = temp.FileName("out.txt") }));
        Assert.Throws<UsageException>(() => Planner.Build(Request(directory) with { OutputPath = temp.FileName("out.txt") }));
    }

    [Fact]
    public void ExplicitSymlinkInput_ResolvesToTargetPath()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string real = temp.WriteFile("real.txt", "  x  \n");
        string link = temp.FileName("link.txt");
        File.CreateSymbolicLink(link, real);

        JobPlan plan = Planner.Build(Request(link) with { InPlace = true });

        Assert.Equal(real, plan.Jobs.Single().SourcePath);
        Assert.Equal(real, plan.Jobs.Single().DestinationPath);
    }

    private static void CreateHardLink(string source, string destination)
    {
        if (OperatingSystem.IsWindows())
        {
            bool created = CreateHardLinkWindows(destination, source, IntPtr.Zero);
            Assert.True(created, "Failed to create hard link.");
            return;
        }

        int result = Link(source, destination);
        Assert.True(result == 0, "Failed to create hard link.");
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkWindows(
        string lpFileName,
        string lpExistingFileName,
        IntPtr lpSecurityAttributes);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int Link(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string oldPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath);
}
