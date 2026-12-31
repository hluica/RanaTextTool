using System.Globalization;
using System.Text;

using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;
using RanaTextTool.Settings;

using Spectre.Console.Cli;

namespace RanaTextTool.Commands;

public sealed class FuckCommand(
    IRecoveryService recovery,
    IUserOutput output) : AsyncCommand<FuckSettings>
{
    private readonly IRecoveryService _recovery = recovery;
    private readonly IUserOutput _output = output;

    public override Task<int> ExecuteAsync(
        CommandContext context,
        FuckSettings settings,
        CancellationToken cancellationToken)
    {
        if (settings.Status)
        {
            return Task.FromResult(ShowStatus());
        }

        RecoveryRestoreResult result = _recovery.Restore(settings.DryRun, _output, cancellationToken);
        string tag = result.HasFailures ? "[ERROR]" : "[SUCCESS]";
        string counts = $"恢复 {result.Restored} 个文件，删除 {result.Deleted} 个，创建目录 {result.CreatedDirectories} 个，"
            + $"移除目录 {result.RemovedDirectories} 个，清理临时文件 {result.CleanedTemporaryFiles} 个，失败 {result.Failed} 个";
        if (settings.DryRun)
        {
            _output.Summary($"{tag} 恢复预览：{counts}。[预览模式，未恢复文件]");
        }
        else
        {
            _output.Summary($"{tag} 恢复完成：{counts}。");
        }

        return Task.FromResult(result.HasFailures ? 1 : 0);
    }

    private int ShowStatus()
    {
        RecoveryStatusResult status = _recovery.GetStatus();
        if (status.BackupPath is null)
        {
            _output.Error($"[ERR] {status.Error ?? "无法确定备份路径。"}");
            return 1;
        }

        _output.Info($"[INFO] 备份路径：{status.BackupPath}");
        if (status.Error is not null)
        {
            _output.Error($"[ERR] 恢复点不可用：{status.Error}");
            return 1;
        }

        if (!status.HasBackup)
        {
            _output.Info("[INFO] 尚无备份。");
            return 0;
        }

        if (!status.IsUsable || status.Manifest is null)
        {
            _output.Error($"[ERR] 恢复点不可用：{status.Error ?? "未知原因"}");
            return 1;
        }

        RecoveryManifest manifest = status.Manifest;
        DateTimeOffset committed = manifest.CommittedAt;
        string withOffset = committed.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
        string utc = committed.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        _output.Info($"[INFO] 备份时间：{withOffset}（{utc}）");
        _output.Info($"[INFO] 命令：{manifest.Invocation.Command}");
        _output.Info($"[INFO] 工作目录：{manifest.Invocation.WorkingDirectory}");
        _output.Info($"[INFO] 参数：{FormatArguments(manifest.Invocation.Arguments)}");
        return 0;
    }

    private static string FormatArguments(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0)
        {
            return "（无）";
        }

        var builder = new StringBuilder();
        for (int index = 0; index < arguments.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(' ');
            }

            builder.Append(QuoteArgument(arguments[index]));
        }

        return builder.ToString();
    }

    private static string QuoteArgument(string argument)
    {
        if (argument.Length == 0)
        {
            return "\"\"";
        }

        if (!argument.Any(char.IsWhiteSpace) && !argument.Contains('"', StringComparison.Ordinal))
        {
            return argument;
        }

        return "\"" + argument.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
