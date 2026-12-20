using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class ParallelInheritanceRule() : SmellRule("EO0030", "parallel-inheritance-hierarchies", "Review parallel class families",
    "Two inheritance trees with corresponding name prefixes can indicate synchronized extension requirements.",
    "Review whether adding one subclass requires adding its counterpart; consider composition to remove that dependency.",
    "smells/parallel-inheritance-hierarchies",
    "class PdfDocument : Document {} class PdfRenderer : Renderer {}",
    "sealed class Document(IRenderer renderer) { /* delegate rendering */ }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var types = new ConcurrentBag<INamedTypeSymbol>();
        start.RegisterSymbolAction(c =>
        {
            var type = (INamedTypeSymbol)c.Symbol;
            if (type.BaseType?.Locations.Any(location => location.IsInSource) == true
                && type.Name.EndsWith(type.BaseType.Name, System.StringComparison.Ordinal)
                && type.Name.Length > type.BaseType.Name.Length)
                types.Add(type);
        }, SymbolKind.NamedType);
        start.RegisterCompilationEndAction(c =>
        {
            var families = types.GroupBy(type => type.BaseType!, SymbolEqualityComparer.Default)
                .Where(group => group.Count() >= 3).Select(group => new
                {
                    Base = (INamedTypeSymbol)group.Key!,
                    Types = group.ToArray(),
                    Prefixes = string.Join("|", group.Select(type => type.Name.Substring(0, type.Name.Length - type.BaseType!.Name.Length))
                        .OrderBy(name => name, System.StringComparer.Ordinal)),
                });
            foreach (var group in families.GroupBy(family => family.Prefixes).Where(group => group.Count() > 1))
            {
                var items = SmellFacts.Ordered(group, item => RuleHelpers.Location(item.Base)).ToArray();
                var bases = items.Select(item => RuleHelpers.Location(item.Base));
                var subclasses = SmellFacts.Ordered(items.SelectMany(item => item.Types), RuleHelpers.Location);
                var sites = SmellFacts.LocalLocations(c.Compilation, bases.Concat(subclasses.Select(RuleHelpers.Location))).ToArray();
                c.ReportDiagnostic(Definition.Preference(c.Options, sites[0],
                    $"Hierarchies {string.Join(", ", items.Select(item => item.Base.Name))} have corresponding subclass prefixes: {group.Key.Replace("|", ", ")}.",
                    "heuristic", sites.Skip(1)));
            }
        });
    });
}
