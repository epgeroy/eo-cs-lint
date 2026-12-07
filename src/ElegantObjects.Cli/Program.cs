using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Build.Locator;

namespace ElegantObjects.Cli;

internal static class Program
{
    private const string Usage = """
        eo-lint <project.csproj|solution.sln|solution.slnx> [--format json|text] [--framework net10.0] [--history-commits 100]
        eo-lint rules

        JSON is the default output. Run dotnet restore on the target before linting.
        Exit codes: 0 = no warning/error findings, 1 = findings, 2 = input/load/compiler/tool failure.
        """;

    public static async Task<int> Main(string[] args)
    {
        var text = false;
        try
        {
            if (args.Length == 1 && args[0] is "--help" or "-h")
            {
                Console.WriteLine(Usage);
                return 0;
            }
            if (args.Length == 1 && args[0] == "rules")
            {
                Console.WriteLine(JsonSerializer.Serialize(Feedback.Catalog(), Feedback.JsonOptions));
                return 0;
            }
            if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException(Usage);
            string? framework = null;
            var historyCommits = 0;
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            for (var index = 1; index < args.Length; index += 2)
            {
                if (index + 1 >= args.Length || !seen.Add(args[index]))
                    throw new ArgumentException($"Missing value or repeated option: {args[index]}");
                switch (args[index])
                {
                    case "--format" when args[index + 1] is "json" or "text":
                        text = args[index + 1] == "text";
                        break;
                    case "--framework" when !string.IsNullOrWhiteSpace(args[index + 1]):
                        framework = args[index + 1];
                        break;
                    case "--history-commits" when int.TryParse(args[index + 1], out var count) && count is >= 1 and <= 1000:
                        historyCommits = count;
                        break;
                    default:
                        throw new ArgumentException($"Invalid option or value: {args[index]} {args[index + 1]}");
                }
            }
            using var cancellation = new CancellationTokenSource();
            Console.CancelKeyPress += (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };
            // Keep MSBuild-dependent types in LintRunner so the locator registers before
            // the JIT loads any Microsoft.Build assemblies.
            MSBuildLocator.RegisterDefaults();
            var report = await LintRunner.RunAsync(args[0], framework, cancellation.Token, historyCommits);
            Write(report, text);
            return report.ExitCode;
        }
        catch (Exception exception)
        {
            var code = exception is OperationCanceledException ? "cancelled"
                : exception is ArgumentException ? "invalid-arguments" : "tool-failure";
            var report = Feedback.Report([], [new ToolError(code, exception.Message)]);
            Write(report, text);
            return report.ExitCode;
        }
    }

    private static void Write(LintReport report, bool text)
    {
        if (!text)
        {
            Console.WriteLine(JsonSerializer.Serialize(report, Feedback.JsonOptions));
            return;
        }
        foreach (var finding in report.Diagnostics)
        {
            var location = finding.Location;
            Console.WriteLine($"{location?.Path}({location?.Start.Line},{location?.Start.Column}): {finding.Severity} {finding.Id}: {finding.Message}");
            Console.WriteLine($"  Why: {finding.Rationale}");
            Console.WriteLine($"  Confidence: {finding.Confidence}; fix: {finding.FixKind}");
            foreach (var related in finding.RelatedLocations)
                Console.WriteLine($"  Related: {related.Path}({related.Start.Line},{related.Start.Column})");
            if (finding.Example is { } example)
            {
                Console.WriteLine($"  Before: {example.Before}");
                Console.WriteLine($"  After: {example.After}");
            }
        }
        foreach (var error in report.Errors)
            Console.WriteLine($"error {error.Code}: {error.Message}");
        Console.WriteLine($"{report.Status}: {report.Summary.Findings} findings, {report.Errors.Count} tool/compiler errors");
    }
}
