using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class SpeculativeGeneralityRule() : SmellRule("EO0037", "speculative-generality", "Review unimplemented internal abstractions",
    "Internal interfaces or abstract classes without source implementations may represent unused extension points.",
    "Review dynamic proxies, generated implementations, and friend assemblies; inline or remove the abstraction only when it has no current role.",
    "smells/speculative-generality", "internal interface IFutureStrategy { void Run(); }",
    "// Introduce the abstraction when concrete variation needs it.")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var types = new ConcurrentBag<INamedTypeSymbol>();
        start.RegisterSymbolAction(c => types.Add((INamedTypeSymbol)c.Symbol), SymbolKind.NamedType);
        start.RegisterCompilationEndAction(c =>
        {
            var all = types.ToArray();
            foreach (var type in all.Where(type => !type.IsImplicitlyDeclared
                && type.DeclaredAccessibility is Accessibility.Internal or Accessibility.Private
                && (type.TypeKind == TypeKind.Interface || type.IsAbstract && !type.IsStatic)))
            {
                if (all.Any(other => !SymbolEqualityComparer.Default.Equals(other, type)
                    && (other.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, type.OriginalDefinition))
                        || Bases(other).Any(b => SymbolEqualityComparer.Default.Equals(b.OriginalDefinition, type.OriginalDefinition)))))
                    continue;
                c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(type),
                    $"Internal abstraction '{type.Name}' has no derived or implementing type in the analyzed source.", "heuristic"));
            }
        });
    });

    private static System.Collections.Generic.IEnumerable<INamedTypeSymbol> Bases(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current != null; current = current.BaseType)
            yield return current;
    }
}
