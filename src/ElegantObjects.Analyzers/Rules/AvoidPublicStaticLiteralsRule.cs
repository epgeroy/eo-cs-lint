using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class AvoidPublicStaticLiteralsRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0002", "avoid-public-static-literals", "Encapsulate public constants",
        "Public constants couple callers to representation and can be inlined across assembly boundaries.",
        "Encapsulate the value in an object that provides the relevant behavior.",
        "https://refactoring.guru/replace-data-value-with-object",
        "public const decimal Rate = 0.2m;", "public decimal TaxOn(decimal amount) => amount * rate;");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var field = (IFieldSymbol)c.Symbol;
        if (!field.IsConst || field.DeclaredAccessibility != Accessibility.Public)
            return;
        if (field.ContainingType.TypeKind == TypeKind.Enum
            && new AnalysisProfile(c.Options, RuleHelpers.Location(field).SourceTree!).AllowEnums)
            return;
        for (var type = field.ContainingType; type != null; type = type.ContainingType)
            if (type.DeclaredAccessibility != Accessibility.Public)
                return;
        c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(field), $"Constant '{field.Name}' is publicly exposed."));
    }, SymbolKind.Field);
}
