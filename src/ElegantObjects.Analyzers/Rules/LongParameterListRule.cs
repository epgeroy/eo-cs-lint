using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class LongParameterListRule() : SmellRule("EO0023", "long-parameter-list", "Keep parameter lists cohesive",
    "Long parameter lists can conceal recurring data groups and multiple responsibilities.",
    "Consider Introduce Parameter Object or Preserve Whole Object for a cohesive group; do not combine unrelated parameters merely to satisfy a count.",
    "smells/long-parameter-list", "void Ship(string street, string city, string zip, string country, string name) { }",
    "void Ship(Address destination, Recipient recipient) { }", enabledByDefault: true)
{
    public override void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var method = (IMethodSymbol)c.Symbol;
        if (method.IsImplicitlyDeclared || method.MethodKind is not (MethodKind.Ordinary or MethodKind.Constructor)
            || SmellFacts.Contract(method))
            return;
        var location = RuleHelpers.Location(method);
        var maximum = RuleHelpers.Limit(c.Options, location.SourceTree!, "eo_max_parameters", 4);
        if (method.Parameters.Length > maximum)
            c.ReportDiagnostic(Definition.Report(location,
                $"'{method.Name}' declares {method.Parameters.Length} parameters; the limit is {maximum}.", "heuristic"));
    }, SymbolKind.Method);
}
