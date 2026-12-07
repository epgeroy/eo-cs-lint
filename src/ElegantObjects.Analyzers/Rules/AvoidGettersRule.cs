using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class AvoidGettersRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0001", "avoid-getters", "Prefer behavior to getters",
        "Getter-oriented APIs expose representation and move behavior away from its data.",
        "Replace data retrieval with an operation expressing the caller's intent; move dependent behavior into the object.",
        "https://refactoring.guru/smells/data-class",
        "decimal GetBalance() => balance;", "bool CanAfford(decimal price) => balance >= price;");

    public void Initialize(AnalysisContext context)
    {
        context.RegisterSymbolAction(c =>
        {
            var method = (IMethodSymbol)c.Symbol;
            if (method.MethodKind == MethodKind.Ordinary && !RuleHelpers.IsContract(method)
                && method.Parameters.Length == 0 && RuleHelpers.HasPrefix(method.Name, "Get"))
                c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(method), $"Method '{method.Name}' is a zero-argument getter."));
        }, SymbolKind.Method);
        context.RegisterSyntaxNodeAction(c =>
        {
            var accessor = (AccessorDeclarationSyntax)c.Node;
            if (accessor.Body != null || accessor.ExpressionBody != null)
                c.ReportDiagnostic(Definition.Report(accessor.Keyword.GetLocation(), "Property has an explicit getter implementation."));
        }, SyntaxKind.GetAccessorDeclaration);
        context.RegisterSyntaxNodeAction(c =>
        {
            var property = (PropertyDeclarationSyntax)c.Node;
            if (property.ExpressionBody != null)
                c.ReportDiagnostic(Definition.Report(property.Identifier.GetLocation(), $"Property '{property.Identifier.ValueText}' is an expression-bodied getter."));
        }, SyntaxKind.PropertyDeclaration);
    }
}
