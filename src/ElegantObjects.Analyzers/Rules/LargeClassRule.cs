using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class LargeClassRule() : SmellRule("EO0021", "large-class", "Review large class responsibilities",
    "A large collection of state and behavior can hide multiple responsibilities.",
    "Group cohesive state and behavior into collaborators using Extract Class; review clients before splitting the API.",
    "smells/large-class", "class Account { /* billing, storage, reporting */ }",
    "sealed class Account { /* delegate storage and reporting */ }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (!RuleHelpers.IsClass(type))
            return;
        var count = RuleHelpers.State(type).Count() + SmellFacts.Methods(type).Count();
        var location = RuleHelpers.Location(type);
        var maximum = RuleHelpers.Limit(c.Options, location.SourceTree!, "eo_max_class_members", 20);
        if (count > maximum)
            c.ReportDiagnostic(Definition.Report(location,
                $"Class '{type.Name}' declares {count} state members and ordinary methods; the limit is {maximum}.", "heuristic"));
    }, SymbolKind.NamedType);
}
