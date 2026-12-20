using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ElegantObjects.Cli;

internal static class Output
{
    private static readonly JsonSerializerOptions Compact = new(Feedback.JsonOptions) { WriteIndented = false };

    internal static void Write(LintReport report, Command? command)
    {
        var name = command?.Name;
        var format = command?.Format ?? "json";
        if (name == "show" && command != null)
            report = report with
            {
                Diagnostics = report.Diagnostics.Where(f =>
                    (command.Rule == null || f.Id == command.Rule) &&
                    (command.Symbol == null || f.Symbol?.Contains(command.Symbol, StringComparison.Ordinal) == true) &&
                    (!command.Introduced || f.State == "introduced")).ToArray(),
            };
        if (format is "text" or "summary")
        {
            Text(report, name, format == "summary");
            return;
        }
        object result = format == "sarif" ? Sarif(report) :
            name == "plan" ? new
            {
                report.SchemaVersion, report.Status, report.ExitCode, report.Complete, report.Summary, report.Errors,
                report.Session, report.Pass, report.RecordedAt, units = Units(report),
            } :
            name == "doctor" ? new
            {
                report.SchemaVersion, report.Status, report.ExitCode, report.Complete, report.Summary, report.Errors,
                report.Coverage, ready = report.Complete, cli = Snapshot.Cli, analyzer = Snapshot.Analyzer,
            } :
            name is "progress" or "summary" or "compare" ? new
            {
                report.SchemaVersion, report.Status, report.ExitCode, report.Complete, report.Summary, report.Errors,
                report.Session, report.Pass, report.RecordedAt, report.Comparison, report.ApiCompatibility,
                progress = report.Complete ? report.Comparison?.Progress ?? "baseline" : "incomplete",
                rules = report.Diagnostics.GroupBy(f => f.Id).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count()),
            } :
            format == "agent" ? Agent(report) : report;
        Console.WriteLine(JsonSerializer.Serialize(result, format == "agent" ? Compact : Feedback.JsonOptions));
    }

    private static object Agent(LintReport report)
    {
        var coverage = report.Coverage;
        var delta = report.Comparison;
        return new
        {
            report.SchemaVersion, report.Status, report.ExitCode, report.Complete, report.Summary, report.Errors,
            report.Session, report.Pass, report.RecordedAt, report.ApiCompatibility,
            coverage = coverage == null ? null : new
            {
                coverage.Projects, files = coverage.Files.Length, coverage.CompiledFiles, coverage.Targets,
            },
            comparison = delta == null ? null : new
            {
                delta.Baseline, delta.WarningDelta, delta.ErrorDelta, delta.PassWarningDelta, delta.PassErrorDelta,
                delta.Resolved, delta.Introduced, delta.Remaining,
                delta.Changed, delta.Moved, delta.EnteredScope, delta.LeftScope, delta.OutOfScopeRegressions,
                delta.Progress, delta.Reappeared, delta.Ambiguous, delta.PotentiallyDisplaced, delta.Rules,
            },
            groups = report.Diagnostics.GroupBy(f => new { f.Id, f.Rule, f.Category, f.Confidence, f.Severity })
                .OrderBy(g => g.Key.Id, StringComparer.Ordinal).Select(g => new
                {
                    rule = g.Key.Id, name = g.Key.Rule, count = g.Count(), g.Key.Category, g.Key.Confidence, g.Key.Severity,
                    locations = g.Select(f => new
                    {
                        file = Relative(f.Location?.Path), line = f.Location?.Start.Line, column = f.Location?.Start.Column,
                        f.Symbol, f.ContractRisk, f.State,
                        target = coverage == null ? -1 : Array.FindIndex(coverage.Targets, t => t.Project == f.Project && t.Framework == f.Framework),
                    }),
                }),
        };
    }

    private static string? Relative(string? path) =>
        path == null ? null : Path.GetRelativePath(Environment.CurrentDirectory, path).Replace('\\', '/');

    private static string Unit(Finding f) => f.Id == "EO0051" ? "Separate top-level declarations" :
        f.Symbol?.Contains('(') == true ? f.Symbol : f.ContainingType ?? f.Symbol ?? f.Location?.Path ?? f.Id;

    private static object Units(LintReport report) =>
        report.Diagnostics.GroupBy(f => new { f.Project, f.Framework, Name = Unit(f) })
        .OrderByDescending(group => group.Count()).ThenBy(group => group.Key.Name, StringComparer.Ordinal)
        .Select(group => new
        {
            group.Key.Name, group.Key.Project, group.Key.Framework, findings = group.Count(),
            contractRisk = group.Any(f => f.ContractRisk == "potential") ? "potential"
                : group.All(f => f.ContractRisk == "low") ? "low" : "review",
            knownTypeConsumers = group.SelectMany(f => f.Compatibility?.KnownTypeConsumers ?? []).Distinct().Order(StringComparer.Ordinal),
            knownDerivedTypes = group.SelectMany(f => f.Compatibility?.KnownDerivedTypes ?? []).Distinct().Order(StringComparer.Ordinal),
            consumerCoverage = "current-compilation",
            rules = group.GroupBy(f => f.Id).Select(rule => new
            {
                rule = rule.Key, count = rule.Count(), action = rule.First().SuggestedAction,
            }),
            locations = group.Select(f => new { f.Id, f.Symbol, file = Relative(f.Location?.Path), line = f.Location?.Start.Line }),
        });

    private static void Text(LintReport report, string? name, bool summary)
    {
        if (report.Coverage is { } coverage)
            Console.WriteLine($"Projects: {coverage.Projects}, scoped files: {coverage.Files.Length}, compiled files: {coverage.CompiledFiles}");
        if (report.Session != null)
            Console.WriteLine($"Session: {report.Session}, pass: {report.Pass}, recorded: {report.RecordedAt:O}");
        if (report.ApiCompatibility != null)
            Console.WriteLine($"API compatibility: {report.ApiCompatibility}");
        if (name == "plan")
            foreach (var group in report.Diagnostics.GroupBy(Unit))
                Console.WriteLine($"{group.Key}: {group.Count()} findings ({string.Join(", ", group.Select(f => f.Id).Distinct())})");
        else if (!summary && name is not ("summary" or "compare" or "progress" or "doctor"))
            foreach (var finding in report.Diagnostics)
            {
                var location = finding.Location;
                Console.WriteLine($"{location?.Path}({location?.Start.Line},{location?.Start.Column}): {finding.Severity} {finding.Id}: {finding.Message}");
                Console.WriteLine($"  Why: {finding.Rationale}");
                Console.WriteLine($"  Confidence: {finding.Confidence}; fix: {finding.FixKind}");
                foreach (var related in finding.RelatedLocations)
                    Console.WriteLine($"  Related: {related.Path}({related.Start.Line},{related.Start.Column})");
                if (finding.Example is { } example)
                    Console.WriteLine($"  Before: {example.Before}\n  After: {example.After}");
            }
        foreach (var error in report.Errors)
            Console.WriteLine($"error {error.Code}: {error.Message}");
        if (report.Comparison is { } delta)
        {
            Console.WriteLine($"Progress: {delta.Progress}; resolved {delta.Resolved}, introduced {delta.Introduced}, remaining {delta.Remaining}, out-of-scope regressions {delta.OutOfScopeRegressions}");
            foreach (var rule in delta.Rules)
                Console.WriteLine($"{rule.Rule}: {rule.Before} -> {rule.After} (-{rule.Resolved}, +{rule.Introduced})");
        }
        else
            foreach (var rule in report.Diagnostics.GroupBy(f => f.Id).OrderBy(g => g.Key))
                Console.WriteLine($"{rule.Key}: {rule.Count()}");
        Console.WriteLine($"Analysis: {(report.Complete ? "complete" : "incomplete")}; {report.Status}: {report.Summary.Warnings} warnings, {report.Summary.Errors} errors, {report.Summary.Info} info");
    }

    private static object Sarif(LintReport report) => new
    {
        version = "2.1.0",
        runs = new[]
        {
            new
            {
                tool = new { driver = new { name = "eo-lint", version = Snapshot.Cli } },
                invocations = new[] { new { executionSuccessful = report.Complete, exitCode = report.ExitCode,
                    toolExecutionNotifications = report.Errors.Select(error => new { level = "error", message = new { text = error.Message } }) } },
                results = report.Diagnostics.Select(f => new
                {
                    ruleId = f.Id, level = f.Severity == "info" ? "note" : f.Severity, message = new { text = f.Message },
                    partialFingerprints = new Dictionary<string, string?> { ["eo/v1"] = f.Fingerprint },
                    locations = new[] { f.Location }.OfType<SourceLocation>().Select(location => new
                    {
                        physicalLocation = new
                        {
                            artifactLocation = new { uri = new Uri(location.Path).AbsoluteUri },
                            region = new { startLine = location.Start.Line, startColumn = location.Start.Column,
                                endLine = location.End.Line, endColumn = location.End.Column },
                        },
                    }),
                }),
            },
        },
    };
}
