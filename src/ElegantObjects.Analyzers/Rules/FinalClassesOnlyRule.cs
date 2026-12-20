using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class FinalClassesOnlyRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0005", "final-classes-only", "Seal concrete classes",
        "Implementation inheritance couples subclasses to a parent's implementation.",
        "Use an interface and composition for variation; mark the concrete class sealed after reviewing derived types.",
        "https://refactoring.guru/replace-inheritance-with-delegation",
        "class Price { }", "sealed class Price : IPrice { }", category: "philosophical");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (RuleHelpers.IsClass(type) && !type.IsStatic && !type.IsSealed)
            c.ReportDiagnostic(Definition.Preference(c.Options, RuleHelpers.Location(type), $"Class '{type.Name}' permits implementation inheritance."));
    }, SymbolKind.NamedType);
}
