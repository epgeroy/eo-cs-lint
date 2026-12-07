using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class PrivateFieldsRequiredRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0013", "private-fields-required", "Keep instance state private",
        "Exposed state couples clients to an object's representation.",
        "Make state private and provide domain behavior; a public property with a private setter still exposes representation.",
        "https://refactoring.guru/smells/data-class",
        "public decimal Balance { get; private set; }", "private readonly decimal balance;");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var symbol = c.Symbol;
        if (!symbol.IsStatic && !symbol.IsImplicitlyDeclared && RuleHelpers.IsClass(symbol.ContainingType)
            && !RuleHelpers.IsContract(symbol) && symbol.DeclaredAccessibility != Accessibility.Private)
            c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(symbol), $"Instance state '{symbol.Name}' is {symbol.DeclaredAccessibility.ToString().ToLowerInvariant()}."));
    }, SymbolKind.Field, SymbolKind.Property);
}
