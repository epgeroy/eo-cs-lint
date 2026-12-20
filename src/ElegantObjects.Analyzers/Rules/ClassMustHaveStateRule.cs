using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class ClassMustHaveStateRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0004", "class-must-have-state", "Objects should encapsulate state",
        "Stateless classes often collect procedures rather than represent objects.",
        "Move procedures to the data owner when this reduces coupling. Keep a cohesive stateless operation rather than adding artificial state.",
        "https://refactoring.guru/inline-class",
        "sealed class Receipt { public decimal Total(Order order) => order.Quantity * order.Price; }",
        "sealed class Order(int quantity, decimal price) { public decimal Total() => quantity * price; }", category: "philosophical");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (RuleHelpers.IsClass(type) && !type.IsStatic && RuleHelpers.StateCount(type, c.Compilation, c.CancellationToken) == 0)
            c.ReportDiagnostic(Definition.Preference(c.Options, RuleHelpers.Location(type), $"Class '{type.Name}' declares no instance state."));
    }, SymbolKind.NamedType);
}
