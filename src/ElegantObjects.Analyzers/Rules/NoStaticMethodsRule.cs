using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class NoStaticMethodsRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0009", "no-static-methods", "Prefer object behavior to static methods",
        "Static procedures bypass object collaboration and are difficult to substitute.",
        "Move the operation into an object with constructor-injected dependencies; review required entry points and framework contracts separately.",
        "https://refactoring.guru/replace-method-with-method-object",
        "static decimal Total(Order order) => order.Price;", "decimal Total() => order.Price;");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var method = (IMethodSymbol)c.Symbol;
        if (method.MethodKind == MethodKind.Ordinary && method.IsStatic && !method.IsImplicitlyDeclared)
            c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(method), $"Method '{method.Name}' is static."));
    }, SymbolKind.Method);
}
