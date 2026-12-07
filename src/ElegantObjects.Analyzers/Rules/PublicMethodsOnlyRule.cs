using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class PublicMethodsOnlyRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0014", "public-methods-only", "Extract hidden behavior into collaborators",
        "In the strict Elegant Objects profile, hidden methods suggest another object waiting to be extracted.",
        "Extract the hidden responsibility into a collaborator with a small public API; do not simply expose an implementation detail.",
        "https://refactoring.guru/extract-class",
        "private decimal CalculateTax(decimal amount) => amount * rate;",
        "sealed class Tax(decimal rate) { public decimal On(decimal amount) => amount * rate; }");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var method = (IMethodSymbol)c.Symbol;
        if (method.MethodKind == MethodKind.Ordinary && !method.IsImplicitlyDeclared
            && RuleHelpers.IsClass(method.ContainingType) && !RuleHelpers.IsContract(method)
            && method.DeclaredAccessibility != Accessibility.Public)
            c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(method), $"Method '{method.Name}' is not public."));
    }, SymbolKind.Method);
}
