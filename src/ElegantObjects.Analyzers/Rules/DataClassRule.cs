using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class DataClassRule() : SmellRule("EO0034", "data-class", "Review behavior-free exposed data",
    "A class exposing data without operations may leave its behavior in clients.",
    "Look for client logic to move into this object. Keep intentional DTOs and serialization contracts where data-only representation is required.",
    "smells/data-class", "class Order { public decimal Price; public int Quantity; }",
    "sealed class Order { private readonly decimal price; private readonly int quantity; public decimal Total() => price * quantity; }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (!RuleHelpers.IsClass(type) || type.IsRecord || type.IsStatic)
            return;
        var exposed = RuleHelpers.State(type).Where(member => member.DeclaredAccessibility == Accessibility.Public).ToArray();
        if (exposed.Length >= 2 && !SmellFacts.Methods(type).Any(method => !method.IsStatic))
            c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(type),
                $"Class '{type.Name}' exposes {exposed.Length} public state members and declares no instance methods.",
                "heuristic", exposed.Select(RuleHelpers.Location)));
    }, SymbolKind.NamedType);
}
