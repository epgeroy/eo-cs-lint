using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class RefusedBequestRule() : SmellRule("EO0026", "refused-bequest", "Review rejected inherited behavior",
    "An override that always rejects an operation or does nothing may violate the base contract.",
    "Review the inherited contract; consider a narrower interface or Replace Inheritance with Delegation. Keep intentional optional hooks when justified.",
    "smells/refused-bequest", "public override void Save() => throw new NotSupportedException();",
    "sealed class ReadOnlyStore : IReadOnlyStore { /* supported operations */ }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var method = (MethodDeclarationSyntax)c.Node;
        if (c.SemanticModel.GetDeclaredSymbol(method, c.CancellationToken) is not { IsOverride: true } symbol)
            return;
        var empty = method.Body?.Statements.Count == 0;
        var thrown = method.ExpressionBody?.Expression is ThrowExpressionSyntax expression ? expression.Expression
            : method.Body?.Statements.SingleOrDefaultSafe() is ThrowStatementSyntax statement ? statement.Expression : null;
        var exception = thrown == null ? null : c.SemanticModel.GetTypeInfo(thrown, c.CancellationToken).Type?.ToDisplayString();
        if (empty || exception is "System.NotSupportedException" or "System.NotImplementedException")
            c.ReportDiagnostic(Definition.Report(method.Identifier.GetLocation(),
                $"Override '{symbol.Name}' {(empty ? "has an empty body" : "unconditionally throws " + exception)}.", "heuristic",
                symbol.OverriddenMethod!.Locations.Where(location => location.IsInSource)));
    }, SyntaxKind.MethodDeclaration);
}

internal static class StatementListExtensions
{
    internal static StatementSyntax? SingleOrDefaultSafe(this Microsoft.CodeAnalysis.SyntaxList<StatementSyntax> statements) =>
        statements.Count == 1 ? statements[0] : null;
}
