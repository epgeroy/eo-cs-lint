using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class IncompleteLibraryClassRule() : SmellRule("EO0039", "incomplete-library-class", "Review scattered library adaptations",
    "Several source extension methods for one external type can indicate a missing cohesive library-facing abstraction.",
    "Consider Introduce Local Extension or a domain adapter when these operations share a responsibility; retain cohesive extension APIs when appropriate.",
    "smells/incomplete-library-class", "static void A(this External x) {} /* several scattered extensions */",
    "sealed class DomainAdapter(External value) { /* cohesive operations */ }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var methods = new ConcurrentBag<IMethodSymbol>();
        start.RegisterSymbolAction(c =>
        {
            var method = (IMethodSymbol)c.Symbol;
            if (method.IsExtensionMethod && method.Parameters.Length > 0
                && method.Parameters[0].Type is INamedTypeSymbol receiver
                && !receiver.Locations.Any(location => location.IsInSource))
                methods.Add(method);
        }, SymbolKind.Method);
        start.RegisterCompilationEndAction(c =>
        {
            foreach (var group in methods.GroupBy(method => method.Parameters[0].Type, SymbolEqualityComparer.Default)
                .Where(group => group.Count() >= 3 && group.Select(method => method.ContainingType).Distinct(SymbolEqualityComparer.Default).Count() >= 2))
            {
                var items = SmellFacts.Ordered(group, RuleHelpers.Location).ToArray();
                c.ReportDiagnostic(Definition.Preference(c.Options, RuleHelpers.Location(items[0]),
                    $"{items.Length} extension methods across multiple classes adapt metadata type '{group.Key!.ToDisplayString()}'.",
                    "heuristic", items.Skip(1).Select(RuleHelpers.Location)));
            }
        });
    });
}
