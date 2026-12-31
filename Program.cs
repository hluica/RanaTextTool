using System.Reflection;
using System.Text;

using Microsoft.Extensions.DependencyInjection;

using RanaTextTool.Commands;
using RanaTextTool.Infrastructure;
using RanaTextTool.Models;
using RanaTextTool.Services;
using RanaTextTool.Services.Interfaces;

using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaTextTool;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        string[] originalArgs = args;
        args = NormalizeDashValueArguments(args);

        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
        {
            // 某些重定向环境不允许修改控制台编码；不影响业务写入。
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;

        try
        {
            IUserOutput output = new ConsoleReporter();
            if (!AreFuckArgumentsValid(originalArgs))
            {
                output.Error("[ERR] fuck 只接受 --status、--dry-run 和 --help，不接受值、短选项或位置参数。");
                return 2;
            }

            var services = new ServiceCollection()
                .AddSingleton<DirectoryScanner>()
                .AddSingleton<IJobPlanner, JobPlanner>()
                .AddSingleton<ITextNormalizer, TextNormalizer>()
                .AddSingleton<IScriptConverter, OpenCcScriptConverter>()
                .AddSingleton<ITextTransformer, TextTransformer>()
                .AddSingleton<ITextCodecService, TextCodecService>()
                .AddSingleton<IUnifiedDiffService, UnifiedDiffService>()
                .AddSingleton<FileMetadataPreserver>()
                .AddSingleton<IFilePermissionService, FilePermissionService>()
                .AddSingleton<IAtomicFileWriter, AtomicFileWriter>()
                .AddSingleton<IUserOutput>(output)
                .AddSingleton(new InvocationContext(originalArgs))
                .AddSingleton<IRecoveryService, RecoveryService>()
                .AddSingleton<ITextJobRunner, TextJobRunner>();

            var registrar = new TypeRegistrar(services);
            var app = new CommandApp(registrar);

            app.Configure(config =>
            {
                // 帮助与异常输出由 Spectre.Console.Cli 渲染；显式注入控制台以避免 CI 环境
                // 的 enricher 在重定向输出时强制打开 ANSI，同时保留交互终端的颜色。
                bool useStdoutColor = ConsoleOutputCapabilities.DetectForStdout();
                config.Settings.Console = AnsiConsole.Create(new AnsiConsoleSettings
                {
                    Ansi = useStdoutColor ? AnsiSupport.Yes : AnsiSupport.No,
                    ColorSystem = useStdoutColor ? ColorSystemSupport.Standard : ColorSystemSupport.NoColors,
                    Out = new AnsiConsoleOutput(Console.Out),
                    Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
                });

                _ = config.UseStrictParsing();
                _ = config.SetApplicationName("RanaTextTool")
                    .SetApplicationVersion(GetAppVersion());

                _ = config.AddCommand<NormalizeCommand>("normalize")
                    .WithDescription("批量规范化文本文件：空白与不可视字符清理、全角字母数字转半角、全角符号、省略号与连续百分号替换。");

                _ = config.AddCommand<ConvertCommand>("convert")
                    .WithDescription("本地简繁转换：用 --s2t、--t2s 或 --to simplified|traditional 指定方向，并复用全部文件作业选项。");

                _ = config.AddCommand<FuckCommand>("fuck")
                    .WithDescription("从当前用户的备份位置恢复被 normalize/convert 影响的文件；仅支持 --status、--dry-run 与 --help。");

                _ = config.SetExceptionHandler((exception, _) =>
                {
                    if (exception is OperationCanceledException)
                    {
                        return 130;
                    }

                    if (exception is UsageException usage)
                    {
                        output.Error($"[ERR] {usage.Message}");
                        return 2;
                    }

                    if (exception is CommandParseException or CommandRuntimeException)
                    {
                        output.Error($"[ERR] {exception.Message}");
                        return 2;
                    }

                    output.Error($"[ERR] 未预期错误：{exception.Message}");
                    return 1;
                });
            });

            int result;
            try
            {
                result = await app.RunAsync(args, cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                result = 130;
            }

            if (result < 0)
            {
                // Spectre 的解析／校验失败通常返回 -1；按设计统一为用法错误 2。
                return 2;
            }

            if (result == 130)
            {
                output.Info("已中断。");
            }

            return result;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    /// <summary>
    /// Spectre 会把孤立的 "-" 当作选项而拒绝；--diff-output - 是文档约定的 stdout 标记，
    /// 因此在交给解析器前改写成等价的 "--diff-output=-"。
    /// </summary>
    private static string[] NormalizeDashValueArguments(string[] args)
    {
        var result = new List<string>(args.Length);

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--diff-output" or "--diff-out"
                && i + 1 < args.Length
                && args[i + 1] == "-")
            {
                result.Add(args[i] + "=-");
                i++;
                continue;
            }

            result.Add(args[i]);
        }

        return result.ToArray();
    }

    private static bool AreFuckArgumentsValid(string[] args)
    {
        if (args.Length == 0 || args[0] != "fuck")
        {
            return true;
        }

        for (int index = 1; index < args.Length; index++)
        {
            if (args[index] is not ("--status" or "--dry-run" or "--help"))
            {
                return false;
            }
        }

        return true;
    }

    private static string GetAppVersion()
    {
        string? version = Assembly
            .GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        return !string.IsNullOrWhiteSpace(version) ? version : "unknown";
    }
}
