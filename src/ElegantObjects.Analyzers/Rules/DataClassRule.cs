using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class DataClassRule() : SmellRule("EO0034", "data-class", "Review behavior-free exposed data",
    "A class exposing data without operations may leave its behavior in clients.",
    "Look for client logic to move into this object. Keep intentional DTOs and serialization contracts where data-only representation is required.",
    "smells/data-class", "class Order { public decimal Price; public int Quantity; }",
    "sealed class Order { private readonly decimal price; private readonly int quantity; public decimal Total() => price * quantity; }",
    category: "behavioral")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (!StatePolicy.AppliesTo(type) || type.IsStatic)
            return;
        var location = RuleHelpers.Location(type);
        var profile = new AnalysisProfile(c.Options, location.SourceTree!);
        var role = StatePolicy.Classify(type);
        if (role is not (ObjectRole.MutableContainer or ObjectRole.ImmutableContract)
            || role == ObjectRole.ImmutableContract && profile.AllowImmutableContracts)
            return;
        var exposed = RuleHelpers.State(type).Where(member => member.DeclaredAccessibility == Accessibility.Public
            && StatePolicy.Stored(member) && (!profile.Pragmatic || !StatePolicy.RequiredRepresentation(member))).ToArray();
        if (exposed.Length >= 2)
            c.ReportDiagnostic(Definition.Report(location,
                $"Type '{type.Name}' exposes {exposed.Length} public state members and declares no instance methods.",
                "heuristic", exposed.Select(RuleHelpers.Location)));
    }, SymbolKind.NamedType);
}
