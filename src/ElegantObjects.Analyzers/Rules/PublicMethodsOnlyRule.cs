using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class PublicMethodsOnlyRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0014", "public-methods-only", "Extract hidden behavior into collaborators",
        "A helper with its own dependencies can couple unrelated responsibilities in one class.",
        "Extract a collaborator only for a distinct responsibility. Keep cohesive implementation details private.",
        "https://refactoring.guru/extract-class",
        "private decimal CalculateTax(decimal amount) => amount * rate;",
        "sealed class Tax(decimal rate) { public decimal On(decimal amount) => amount * rate; }", category: "philosophical");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var method = (IMethodSymbol)c.Symbol;
        if (method.MethodKind == MethodKind.Ordinary && !method.IsImplicitlyDeclared
            && RuleHelpers.IsClass(method.ContainingType) && !RuleHelpers.IsContract(method)
            && method.DeclaredAccessibility != Accessibility.Public)
            c.ReportDiagnostic(Definition.Preference(c.Options, RuleHelpers.Location(method), $"Method '{method.Name}' is not public."));
    }, SymbolKind.Method);
}
