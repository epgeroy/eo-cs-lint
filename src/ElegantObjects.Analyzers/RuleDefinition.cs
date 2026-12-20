using System.Collections.Immutable;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers;

/// <summary>Stable, machine-readable guidance shared by IDE diagnostics and the CLI.</summary>
public sealed class RuleDefinition
{
    public RuleDefinition(string id, string name, string title, string rationale, string action,
        string helpUri, string before, string after, bool enabledByDefault = true, string analysisKind = "source",
        string category = "structural")
    {
        Name = name;
        Rationale = rationale;
        Action = action;
        Before = before;
        After = after;
        AnalysisKind = analysisKind;
        Category = category;
        Descriptor = new DiagnosticDescriptor(id, title, "{0} {1} Reference: {2}",
            "ElegantObjects", DiagnosticSeverity.Warning, enabledByDefault, rationale, helpUri);
    }

    public DiagnosticDescriptor Descriptor { get; }
    public string Name { get; }
    public string Rationale { get; }
    public string Action { get; }
    public string Before { get; }
    public string After { get; }
    public string AnalysisKind { get; }
    public string Category { get; }

    internal Diagnostic Preference(AnalyzerOptions options, Location location, string evidence,
        string confidence = "high", IEnumerable<Location>? relatedLocations = null) =>
        Report(location, evidence, confidence, relatedLocations,
            informational: new AnalysisProfile(options, location.SourceTree!).Pragmatic);

    public Diagnostic Report(Location location, string evidence, string confidence = "high",
        IEnumerable<Location>? relatedLocations = null, bool informational = false, string? action = null,
        string? category = null, string? identity = null)
    {
        action ??= Action;
        var properties = ImmutableDictionary<string, string?>.Empty
            .Add("ruleName", Name)
            .Add("category", category ?? Category)
            .Add("evidence", evidence)
            .Add("rationale", Rationale)
            .Add("suggestedAction", action)
            .Add("helpUri", Descriptor.HelpLinkUri)
            .Add("exampleBefore", Before)
            .Add("exampleAfter", After)
            .Add("confidence", confidence)
            .Add("analysisKind", AnalysisKind)
            .Add("fixKind", "manual");
        if (identity != null)
            properties = properties.Add("identity", identity);
        return Diagnostic.Create(Descriptor, location, informational ? DiagnosticSeverity.Info : Descriptor.DefaultSeverity,
            relatedLocations, properties, evidence, action, Descriptor.HelpLinkUri);
    }
}
