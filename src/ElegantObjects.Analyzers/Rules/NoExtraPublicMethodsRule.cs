using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class NoExtraPublicMethodsRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0007", "no-extra-public-methods", "Keep public APIs small",
        "A broad public API often hides multiple responsibilities.",
        "Extract a cohesive collaborator with its own behavior; configure eo_max_public_methods when appropriate.",
        "https://refactoring.guru/extract-class",
        "class Account { /* persistence, reporting, billing methods */ }",
        "sealed class Account { /* account behavior; delegate reporting to Statement */ }");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (!RuleHelpers.IsClass(type))
            return;
        var count = type.GetMembers().OfType<IMethodSymbol>().Count(method =>
            !method.IsImplicitlyDeclared && method.MethodKind == MethodKind.Ordinary
            && method.DeclaredAccessibility == Accessibility.Public);
        var location = RuleHelpers.Location(type);
        var limit = RuleHelpers.Limit(c.Options, location.SourceTree!, "eo_max_public_methods", 5);
        if (count > limit)
            c.ReportDiagnostic(Definition.Report(location, $"Class '{type.Name}' declares {count} public methods; the limit is {limit}."));
    }, SymbolKind.NamedType);
}
