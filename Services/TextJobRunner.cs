using System.Text;

using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;
using RanaTextTool.Utils;

namespace RanaTextTool.Services;

/// <summary>按计划顺序执行逐个文件任务；单个文件的预期失败记录后继续。</summary>
public sealed class TextJobRunner(
    ITextCodecService codecService,
    ITextTransformer textTransformer,
    IUnifiedDiffService diffService,
    IAtomicFileWriter atomicFileWriter,
    IUserOutput output,
    IFilePermissionService? permissionService = null,
    FileMetadataPreserver? metadataPreserver = null,
    IRecoveryService? recoveryService = null) : ITextJobRunner
{
    private readonly ITextCodecService _codecService = codecService;
    private readonly ITextTransformer _textTransformer = textTransformer;
    private readonly IUnifiedDiffService _diffService = diffService;
    private readonly IAtomicFileWriter _atomicFileWriter = atomicFileWriter;
    private readonly IUserOutput _output = output;
    private readonly IFilePermissionService _permissionService = permissionService ?? new FilePermissionService();
    private readonly FileMetadataPreserver _metadataPreserver = metadataPreserver ?? new FileMetadataPreserver();
    private readonly IRecoveryService? _recoveryService = recoveryService;

    public RunSummary Run(TextJobRequest request, JobPlan plan, CancellationToken cancellationToken)
    {
        var summary = new RunSummary();
        var diffReport = new StringBuilder();

        IRunBackupSession? backupSession = null;
        if (_recoveryService is not null)
        {
            try
            {
                backupSession = _recoveryService.BeginBackup(request, plan);
            }
            catch (RecoveryException ex)
            {
                summary.Record(JobOutcome.Failed);
                _output.Error($"[ERR] 无法准备备份：{ex.Message}");
                PrintSummary(request, plan, summary, reportSaved: false);
                return summary;
            }
        }

        try
        {
            bool abortRun = false;
            foreach (TextJob job in plan.Jobs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string srcLabel = PathDisplay.Display(job.SourcePath);

                try
                {
                    ProcessJob(
                        request, job, srcLabel, summary, diffReport, backupSession, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (RecoveryException ex)
                {
                    RecordFailure(summary, srcLabel, ex);
                    abortRun = true;
                    break;
                }
                catch (TextProcessingException ex)
                {
                    RecordFailure(summary, srcLabel, ex);
                }
                catch (Exception ex) when (IsExpectedFileError(ex))
                {
                    RecordFailure(summary, srcLabel, ex);
                }
            }

            bool reportSaved = false;
            if (!abortRun && request.Diff)
            {
                string report = diffReport.ToString();

                if (plan.DiffReportPath is not null)
                {
                    string reportLabel = PathDisplay.Display(plan.DiffReportPath);
                    try
                    {
                        byte[] reportBytes = Encoding.UTF8.GetBytes(report);
                        backupSession?.RecordMutation(plan.DiffReportPath);
                        _atomicFileWriter.WriteAllBytes(
                            plan.DiffReportPath,
                            reportBytes,
                            null,
                            preserveMetadata: false,
                            observer: backupSession);
                        backupSession?.CompleteMutation(plan.DiffReportPath);
                        reportSaved = true;
                        if (!request.Quiet)
                        {
                            _output.Info($"[OK] diff 报告已保存：{reportLabel}");
                        }
                    }
                    catch (RecoveryException ex)
                    {
                        summary.Record(JobOutcome.Failed);
                        _output.Error($"[ERR] 无法准备 diff 报告的备份（{reportLabel}）：{ex.Message}");
                    }
                    catch (Exception ex) when (IsExpectedFileError(ex))
                    {
                        summary.Record(JobOutcome.Failed);
                        _output.Error($"[ERR] 无法写入 diff 报告（{reportLabel}）：{ex.Message}");
                    }
                }
                else
                {
                    try
                    {
                        _output.WriteDiff(report);
                    }
                    catch (Exception ex) when (IsExpectedFileError(ex))
                    {
                        summary.Record(JobOutcome.Failed);
                        _output.Error($"[ERR] 无法写入 diff 报告（标准输出）：{ex.Message}");
                    }
                }
            }

            PrintSummary(request, plan, summary, reportSaved);
            return summary;
        }
        finally
        {
            backupSession?.Dispose();
        }
    }

    private void ProcessJob(
        TextJobRequest request,
        TextJob job,
        string srcLabel,
        RunSummary summary,
        StringBuilder diffReport,
        IRunBackupSession? backupSession,
        CancellationToken cancellationToken)
    {
        if (!TryPrepareSourceAccess(
                request, job, srcLabel, summary, out IFilePermissionGrant? permissionGrant, out FileMetadataSnapshot? originalMetadata))
        {
            return;
        }

        // 方法结束时释放；另存模式读完源文件后立即释放，确保沿用原始权限位。
        using IFilePermissionGrant? accessGrant = permissionGrant;

        byte[] data = File.ReadAllBytes(job.SourcePath);
        if (!job.InPlace)
        {
            accessGrant?.Dispose();
        }
        else if (backupSession is not null)
        {
            backupSession.EnsureInPlaceSnapshot(
                job.SourcePath,
                data,
                originalMetadata ?? _metadataPreserver.Capture(job.SourcePath));
        }

        if (request.DecodeEncodingName is null && _codecService.LooksBinary(data))
        {
            summary.Record(JobOutcome.Skipped);
            if (!request.Quiet)
            {
                _output.Info($"[SKIP] {srcLabel}（疑似二进制文件）");
            }

            return;
        }

        DecodedDocument document = _codecService.Decode(data, request.DecodeEncodingName);
        string normalized = _textTransformer.Transform(document.Text, request.Transform, request.Selection);
        bool changed = !string.Equals(normalized, document.Text, StringComparison.Ordinal);

        if (request.Diff)
        {
            if (!changed)
            {
                RecordUnchanged(summary, request, srcLabel, "内容无需改动");
                return;
            }

            string diff = _diffService.Format(srcLabel, document.Text, normalized);
            if (diff.Length == 0)
            {
                RecordUnchanged(summary, request, srcLabel, "内容无需改动");
                return;
            }

            diffReport.Append(diff);
            summary.Record(JobOutcome.Updated);
            if (!request.Quiet)
            {
                _output.Info($"[DIFF] {srcLabel}（将修改）");
            }

            return;
        }

        if (job.InPlace && !changed)
        {
            RecordUnchanged(summary, request, srcLabel, "内容无需改动");
            return;
        }

        string dstLabel = PathDisplay.Display(job.DestinationPath);

        if (!job.InPlace)
        {
            if (Directory.Exists(job.DestinationPath))
            {
                throw new TextProcessingException($"输出路径是一个目录：{dstLabel}");
            }

            if (File.Exists(job.DestinationPath) && !request.Force)
            {
                summary.Record(JobOutcome.Skipped);
                if (!request.Quiet)
                {
                    _output.Info($"[SKIP] {srcLabel} -> {dstLabel}（目标已存在，使用 --force 覆盖）");
                }

                return;
            }
        }

        if (request.DryRun)
        {
            cancellationToken.ThrowIfCancellationRequested();
            summary.Record(JobOutcome.Updated);

            if (!request.Quiet)
            {
                if (job.InPlace)
                {
                    _output.Info($"[DRY] {srcLabel}（将原地更新）");
                }
                else
                {
                    _output.Info($"[DRY] {srcLabel} -> {dstLabel}");
                }
            }

            return;
        }

        byte[] outputBytes = _codecService.Encode(document, normalized, request.EncodeEncodingName);
        cancellationToken.ThrowIfCancellationRequested();
        backupSession?.RecordMutation(job.DestinationPath);
        _atomicFileWriter.WriteAllBytes(
            job.DestinationPath, outputBytes, job.SourcePath, job.InPlace, originalMetadata, backupSession);
        backupSession?.CompleteMutation(job.DestinationPath);
        summary.Record(JobOutcome.Updated);

        if (!request.Quiet)
        {
            if (job.InPlace)
            {
                _output.Info($"[OK] {srcLabel}（已原地更新）");
            }
            else
            {
                _output.Info($"[OK] {srcLabel} -> {dstLabel}");
            }
        }
    }

    private bool TryPrepareSourceAccess(
        TextJobRequest request,
        TextJob job,
        string srcLabel,
        RunSummary summary,
        out IFilePermissionGrant? grant,
        out FileMetadataSnapshot? originalMetadata)
    {
        grant = null;
        originalMetadata = null;

        FilePermissionStatus permissions = _permissionService.Check(job.SourcePath, job.InPlace);
        bool missingRead = !permissions.CanRead;
        bool missingWrite = job.InPlace && !permissions.CanWrite;
        if (!missingRead && !missingWrite)
        {
            return true;
        }

        if (!request.Force)
        {
            RecordPermissionSkip(summary, request, srcLabel, missingRead);
            return false;
        }

        if (job.InPlace)
        {
            // 授权会改变源文件模式／ACL，必须在此之前捕获真正的原始元数据，
            // 替换完成后再按这份快照恢复。
            originalMetadata = _metadataPreserver.Capture(job.SourcePath);
            if (originalMetadata is null)
            {
                throw new TextProcessingException("无法在临时授权前捕获源文件元数据，已取消本次临时授权。");
            }
        }

        try
        {
            grant = _permissionService.Grant(job.SourcePath, missingRead, missingWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or InvalidOperationException or System.Security.SecurityException)
        {
            throw new TextProcessingException($"无法按 --force 临时调整权限：{ex.Message}", ex);
        }

        return true;
    }

    private void RecordPermissionSkip(
        RunSummary summary,
        TextJobRequest request,
        string srcLabel,
        bool missingRead)
    {
        summary.Record(JobOutcome.Skipped);
        if (request.Quiet)
        {
            return;
        }

        string detail = missingRead
            ? "当前用户无读取权限，已跳过；请放行读取权限后重试，或加 --force 临时授权"
            : "当前用户无写入权限，无法原地替换，已跳过；请改用另存模式写入新文件，或加 --force 临时授权";
        _output.Info($"[SKIP] {srcLabel}（{detail}）");
    }

    private void RecordUnchanged(RunSummary summary, TextJobRequest request, string srcLabel, string detail)
    {
        summary.Record(JobOutcome.Unchanged);
        if (!request.Quiet)
        {
            _output.Info($"[SAME] {srcLabel}（{detail}）");
        }
    }

    private void RecordFailure(RunSummary summary, string srcLabel, Exception exception)
    {
        summary.Record(JobOutcome.Failed);
        _output.Error($"[ERR] {srcLabel}：{exception.Message}");
    }

    private static bool IsExpectedFileError(Exception exception)
    {
        return exception is TextProcessingException
            or IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException;
    }

    private void PrintSummary(
        TextJobRequest request,
        JobPlan plan,
        RunSummary summary,
        bool reportSaved)
    {
        string message = $"完成：更新 {summary.Updated} 个，无变化 {summary.Unchanged} 个，"
            + $"跳过 {summary.Skipped} 个，失败 {summary.Failed} 个";

        if (request.Diff && reportSaved && plan.DiffReportPath is not null)
        {
            message += $"；diff 报告：{PathDisplay.Display(plan.DiffReportPath)}";
        }

        message += "。";

        if (request.Diff)
        {
            message += "[diff 预览，未修改文本文件]";
        }
        else if (request.DryRun)
        {
            message += "[预览模式，未写入文件]";
        }

        string tag = summary.HasFailures ? "[ERROR]" : "[SUCCESS]";
        _output.Summary($"{tag} {message}");
    }
}
