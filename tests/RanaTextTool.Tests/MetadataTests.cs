using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

using RanaTextTool.Models;
using RanaTextTool.Services;

namespace RanaTextTool.Tests;

public class MetadataTests
{
    [Fact]
    public void Capture_NonWindows_DoesNotReadWindowsAcl()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "x\n");

        FileMetadataSnapshot? snapshot = new FileMetadataPreserver().Capture(input);

        Assert.NotNull(snapshot);
        Assert.Null(snapshot.WindowsAcl);
    }

    [Fact]
    public void ApplyAfterReplace_MalformedWindowsAcl_DoesNotThrowOrChangeContent()
    {
        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        var snapshot = new FileMetadataSnapshot(input, null, null, null, null, null, [0x01, 0x02, 0x03]);

        new FileMetadataPreserver().ApplyAfterReplace(snapshot, input);

        Assert.Equal("  x  \n", File.ReadAllText(input));
    }

    [Fact]
    public void InPlace_OnWindows_PreservesDacl()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.WriteFile("a.txt", "  x  \n");
        var fileInfo = new FileInfo(input);
        FileSecurity security = fileInfo.GetAccessControl(AccessControlSections.Access);
        SecurityIdentifier? user = WindowsIdentity.GetCurrent().User;
        Assert.NotNull(user);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.ReadData, AccessControlType.Allow));
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
        fileInfo.SetAccessControl(security);

        (bool protectedBefore, string[] rulesBefore) = DescribeDacl(input);
        Assert.True(protectedBefore);
        // 当前用户对临时目录内新建文件通常已继承完全控制，ReadData 允许 ACE 会与其合并，
        // 因此只断言 DACL 非空；保护标记与完整规则列表在替换前后必须逐项一致。
        Assert.NotEmpty(rulesBefore);

        var output = new RecordingOutput();
        TextJobRequest request = new()
        {
            Inputs = [input],
            Transform = new TextTransformPlan(NormalizationModules.All),
            Extensions = ExtensionFilter.Defaults,
            InPlace = true,
        };
        JobPlan plan = new JobPlanner(new DirectoryScanner()).Build(request);
        var runner = new TextJobRunner(
            new TextCodecService(),
            new TextTransformer(new TextNormalizer(), new OpenCcScriptConverter()),
            new UnifiedDiffService(),
            new AtomicFileWriter(new FileMetadataPreserver()),
            output);

        RunSummary summary = runner.Run(request, plan, CancellationToken.None);

        Assert.Equal(1, summary.Updated);
        Assert.Empty(output.Errors);
        Assert.Equal("x\n", File.ReadAllText(input));
        (bool protectedAfter, string[] rulesAfter) = DescribeDacl(input);
        Assert.Equal(protectedBefore, protectedAfter);
        Assert.Equal(rulesBefore, rulesAfter);
    }

    [SupportedOSPlatform("windows")]
    private static (bool Protected, string[] Rules) DescribeDacl(string path)
    {
        FileSecurity security = new FileInfo(path).GetAccessControl(AccessControlSections.Access);
        AuthorizationRuleCollection rules = security.GetAccessRules(
            includeExplicit: true,
            includeInherited: true,
            targetType: typeof(SecurityIdentifier));
        string[] descriptions = new string[rules.Count];
        for (int index = 0; index < rules.Count; index++)
        {
            var rule = (FileSystemAccessRule)rules[index]!;
            descriptions[index] = string.Join(
                '|',
                rule.IdentityReference.Value,
                rule.FileSystemRights,
                rule.AccessControlType,
                rule.IsInherited,
                rule.InheritanceFlags,
                rule.PropagationFlags);
        }

        Array.Sort(descriptions, StringComparer.Ordinal);
        return (security.AreAccessRulesProtected, descriptions);
    }
}
