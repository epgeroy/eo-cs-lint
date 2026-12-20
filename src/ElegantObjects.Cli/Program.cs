using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Build.Locator;

namespace ElegantObjects.Cli;

internal static class Program
{
    private const string Usage = """
        eo-lint [plan] <directory|file.cs[:first-last]|project.csproj|solution.sln[x]>... [options]
        eo-lint [--symbol <qualified-name>|--changed|--staged|--since <revision>] [options]
        eo-lint verify --session <name> [--incremental] [--preserve-public-api]
        eo-lint plan|summary|progress|compare|show --session <name> [--rule ID] [--symbol NAME] [--introduced]
        eo-lint doctor [scope] | rules | explain <ID>

        --workspace <project or solution>  --framework <tfm>  --property Name=Value  --restore
        --history-commits <1..1000>  --format json|text|agent|summary|sarif
        --session <name> | --save-baseline <name> | --compare <name>  [--report-dir <directory>]

        JSON is the default. Restore dependencies before linting or request --restore.
        Exit codes: 0 = no warning/error findings, 1 = findings, 2 = input/load/compiler/tool failure.
        """;

    public static async Task<int> Main(string[] args)
    {
        Command? command = null;
        try
        {
            if (args is ["--help" or "-h"])
            {
                Console.WriteLine(Usage);
                return 0;
            }
            if (args is ["rules"])
            {
                Console.WriteLine(JsonSerializer.Serialize(Feedback.Catalog(), Feedback.JsonOptions));
                return 0;
            }
            if (args is ["explain", var id])
            {
                var catalog = JsonSerializer.SerializeToElement(Feedback.Catalog(), Feedback.JsonOptions);
                var rule = catalog.GetProperty("rules").EnumerateArray().FirstOrDefault(item =>
                    string.Equals(item.GetProperty("id").GetString(), id, StringComparison.OrdinalIgnoreCase));
                if (rule.ValueKind == JsonValueKind.Undefined)
                    throw new ArgumentException($"Unknown rule: {id}");
                Console.WriteLine(rule.GetRawText());
                return 0;
            }
            command = Command.Parse(args);
            using var cancellation = new CancellationTokenSource();
            Console.CancelKeyPress += (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };
            // Register before any workspace-dependent types are loaded by the JIT.
            if (!command.Stored)
                MSBuildLocator.RegisterDefaults();
            if (command.Name == "doctor" && command.Request == null)
            {
                var sdk = await DotNet.Run(Directory.GetCurrentDirectory(), cancellation.Token, "--version");
                Console.WriteLine(JsonSerializer.Serialize(new { sdk, cli = Snapshot.Cli, analyzer = Snapshot.Analyzer,
                    msbuild = MSBuildLocator.IsRegistered, project = "not-evaluated" }, Feedback.JsonOptions));
                return 0;
            }
            var report = command.Session == null
                ? (await LintRunner.Analyze(command.Request!, command.Restore, null, null, cancellation.Token)).Report
                : await new Session(command).Run(cancellation.Token);
            Output.Write(report, command);
            return report.ExitCode;
        }
        catch (Exception exception)
        {
            var code = exception switch
            {
                InputException input => input.Code, OperationCanceledException => "cancelled",
                ArgumentException => "invalid-arguments", _ => "tool-failure",
            };
            var report = Feedback.Report([], [new ToolError(code, exception.Message)]);
            Output.Write(report, command);
            return report.ExitCode;
        }
    }
}
