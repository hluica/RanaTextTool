using RanaTextTool.Models;
using RanaTextTool.Services;
using RanaTextTool.Services.Interfaces;
using RanaTextTool.Settings;

using Spectre.Console.Cli;

namespace RanaTextTool.Commands;

public sealed class NormalizeCommand(
    IJobPlanner jobPlanner,
    ITextJobRunner runner,
    ITextCodecService codecService,
    IUserOutput output) : AsyncCommand<NormalizeSettings>
{
    private readonly IJobPlanner _jobPlanner = jobPlanner;
    private readonly ITextJobRunner _runner = runner;
    private readonly ITextCodecService _codecService = codecService;
    private readonly IUserOutput _output = output;

    public override Task<int> ExecuteAsync(
        CommandContext context,
        NormalizeSettings settings,
        CancellationToken cancellationToken)
    {
        try
        {
            TextJobRequest request = OptionMapper.CreateRequest(settings);
            if (request.DecodeEncodingName is not null)
            {
                _codecService.ValidateEncodingName(request.DecodeEncodingName);
            }

            if (request.EncodeEncodingName is not null)
            {
                _codecService.ValidateEncodingName(request.EncodeEncodingName);
            }

            JobPlan plan = _jobPlanner.Build(request);
            cancellationToken.ThrowIfCancellationRequested();
            RunSummary summary = _runner.Run(request, plan, cancellationToken);
            return Task.FromResult(summary.HasFailures ? 1 : 0);
        }
        catch (UsageException ex)
        {
            _output.Error($"[ERR] {ex.Message}");
            return Task.FromResult(2);
        }
    }
}
