using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class AvoidSettersRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0003", "avoid-setters", "Avoid setter-style APIs",
        "Setters let callers control an object's lifecycle and can break its invariants.",
        "Initialize state in the constructor; model changes as behavior returning a new value when appropriate.",
        "https://refactoring.guru/remove-setting-method",
        "void SetName(string value) { name = value; }", "Person Renamed(string value) => new Person(value);");

    public void Initialize(AnalysisContext context)
    {
        context.RegisterSymbolAction(c =>
        {
            var method = (IMethodSymbol)c.Symbol;
            if (method.MethodKind == MethodKind.Ordinary && !RuleHelpers.IsContract(method)
                && RuleHelpers.HasPrefix(method.Name, "Set"))
                c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(method), $"Method '{method.Name}' has a setter-style name."));
        }, SymbolKind.Method);
        context.RegisterSyntaxNodeAction(c =>
        {
            var accessor = (AccessorDeclarationSyntax)c.Node;
            if (accessor.Body != null || accessor.ExpressionBody != null)
                c.ReportDiagnostic(Definition.Report(accessor.Keyword.GetLocation(), "Property has an explicit setter implementation."));
        }, SyntaxKind.SetAccessorDeclaration);
    }
}
