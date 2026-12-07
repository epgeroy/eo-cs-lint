using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace ElegantObjects.Analyzers;

/// <summary>Stable, machine-readable guidance shared by IDE diagnostics and the CLI.</summary>
public sealed class RuleDefinition
{
    public RuleDefinition(string id, string name, string title, string rationale, string action,
        string helpUri, string before, string after, bool enabledByDefault = true)
    {
        Name = name;
        Rationale = rationale;
        Action = action;
        Before = before;
        After = after;
        Descriptor = new DiagnosticDescriptor(id, title, "{0} {1} Reference: {2}",
            "ElegantObjects", DiagnosticSeverity.Warning, enabledByDefault, rationale, helpUri);
    }

    public DiagnosticDescriptor Descriptor { get; }
    public string Name { get; }
    public string Rationale { get; }
    public string Action { get; }
    public string Before { get; }
    public string After { get; }

    public Diagnostic Report(Location location, string evidence, string confidence = "high")
    {
        var properties = ImmutableDictionary<string, string?>.Empty
            .Add("ruleName", Name)
            .Add("evidence", evidence)
            .Add("rationale", Rationale)
            .Add("suggestedAction", Action)
            .Add("helpUri", Descriptor.HelpLinkUri)
            .Add("exampleBefore", Before)
            .Add("exampleAfter", After)
            .Add("confidence", confidence)
            .Add("fixKind", "manual");
        return Diagnostic.Create(Descriptor, location, properties, evidence, Action, Descriptor.HelpLinkUri);
    }
}
