using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ElegantObjects.Analyzers;
using Microsoft.CodeAnalysis;

namespace ElegantObjects.Cli;

public sealed record Position(int Line, int Column);
public sealed record SourceLocation(string Path, Position Start, Position End, int Offset, int Length);
public sealed record Example(string Before, string After);
public sealed record Finding(string Project, string Id, string Rule, string Severity, string Message,
    SourceLocation? Location, string Evidence, string Rationale, string SuggestedAction,
    string HelpUri, string Confidence, string FixKind, Example? Example,
    string AnalysisKind, IReadOnlyList<SourceLocation> RelatedLocations, string Category)
{
    public string? Framework { get; init; }
    public string? Symbol { get; init; }
    public string? ContainingType { get; init; }
    public string? Fingerprint { get; init; }
    public string? Visibility { get; init; }
    public string? ContractRisk { get; init; }
    public ContractEvidence? Compatibility { get; init; }
    public string? State { get; init; }
    public bool LocationChanged { get; init; }
}
public sealed record ContractEvidence(string Transformation, string SourceBreaking, string BinaryBreaking,
    string Coverage, string[] KnownTypeConsumers, string[] KnownDerivedTypes);
public sealed record ToolError(string Code, string Message, string? Project = null, SourceLocation? Location = null);
public sealed record Summary(int Findings, int Errors, int Warnings)
{
    public int Info { get; init; }
}
public sealed record ProjectCoverage(string Project, string Framework, int CompiledFiles, int MatchedFiles)
{
    public bool Reused { get; init; }
}
public sealed record Coverage(string[] Workspace, string[] Scope, ProjectCoverage[] Targets, string[] Files)
{
    public int Projects => Targets.Select(target => target.Project).Distinct().Count();
    public int CompiledFiles => Targets.Sum(target => target.CompiledFiles);
}
public sealed record LintReport(string SchemaVersion, string Status, int ExitCode, Summary Summary,
    IReadOnlyList<Finding> Diagnostics, IReadOnlyList<ToolError> Errors)
{
    public bool Complete => ExitCode != 2;
    public Coverage? Coverage { get; init; }
    public Comparison? Comparison { get; init; }
    public string? Session { get; init; }
    public int? Pass { get; init; }
    public string? ApiCompatibility { get; init; }
    public DateTimeOffset? RecordedAt { get; init; }
}

public static class Feedback
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static SourceLocation? Source(Location location)
    {
        if (!location.IsInSource)
            return null;
        var span = location.GetLineSpan();
        return new SourceLocation(span.Path.Replace('\\', '/'),
            new Position(span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1),
            new Position(span.EndLinePosition.Line + 1, span.EndLinePosition.Character + 1),
            location.SourceSpan.Start, location.SourceSpan.Length);
    }

    public static Finding FromDiagnostic(string project, Diagnostic diagnostic)
    {
        string Property(string key) => diagnostic.Properties.TryGetValue(key, out var value) ? value ?? "" : "";
        return new Finding(project, diagnostic.Id, Property("ruleName"),
            diagnostic.Severity.ToString().ToLowerInvariant(), diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            Source(diagnostic.Location), Property("evidence"), Property("rationale"), Property("suggestedAction"),
            diagnostic.Descriptor.HelpLinkUri, Property("confidence"), Property("fixKind"),
            new Example(Property("exampleBefore"), Property("exampleAfter")), Property("analysisKind"),
            diagnostic.AdditionalLocations.Select(Source).OfType<SourceLocation>().ToArray(), Property("category"));
    }

    public static LintReport Report(IEnumerable<Finding> findings, IEnumerable<ToolError> errors)
    {
        var ordered = findings.OrderBy(finding => finding.Project, StringComparer.Ordinal)
            .ThenBy(finding => finding.Framework, StringComparer.Ordinal)
            .ThenBy(finding => finding.Location?.Path, StringComparer.Ordinal)
            .ThenBy(finding => finding.Location?.Offset)
            .ThenBy(finding => finding.Id, StringComparer.Ordinal)
            .ThenBy(finding => finding.Evidence, StringComparer.Ordinal).ToArray();
        var failures = errors.OrderBy(error => error.Project, StringComparer.Ordinal)
            .ThenBy(error => error.Location?.Path, StringComparer.Ordinal)
            .ThenBy(error => error.Location?.Offset)
            .ThenBy(error => error.Code, StringComparer.Ordinal)
            .ThenBy(error => error.Message, StringComparer.Ordinal).ToArray();
        var exitCode = failures.Length != 0 ? 2 : ordered.Any(finding => finding.Severity is "warning" or "error") ? 1 : 0;
        return new LintReport("1.1", exitCode == 2 ? "failed" : exitCode == 1 ? "findings" : "clean", exitCode,
            new Summary(ordered.Length, failures.Length + ordered.Count(finding => finding.Severity == "error"),
                ordered.Count(finding => finding.Severity == "warning"))
                { Info = ordered.Count(finding => finding.Severity == "info") }, ordered, failures);
    }

    public static object Catalog() => new
    {
        schemaVersion = "1.1",
        rules = RuleCatalog.Rules.Select(rule => rule.Definition).Concat(HistoryRuleCatalog.Definitions)
            .OrderBy(definition => definition.Descriptor.Id, StringComparer.Ordinal).Select(definition => new
        {
            id = definition.Descriptor.Id,
            name = definition.Name,
            category = definition.Category,
            title = definition.Descriptor.Title.ToString(),
            defaultSeverity = definition.Descriptor.DefaultSeverity.ToString().ToLowerInvariant(),
            enabledByDefault = definition.Descriptor.IsEnabledByDefault,
            rationale = definition.Rationale,
            suggestedAction = definition.Action,
            helpUri = definition.Descriptor.HelpLinkUri,
            analysisKind = definition.AnalysisKind,
            fixKind = "manual",
            example = new Example(definition.Before, definition.After),
        }),
    };
}
