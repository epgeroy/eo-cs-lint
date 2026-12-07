using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class QuerySideEffectsRule() : SmellRule("EO0049", "query-side-effects", "Separate queries from state changes",
    "A query-shaped operation that writes object state can surprise callers.",
    "Consider Separate Query from Modifier; review deliberate caching and atomic read-modify operations before splitting them.",
    "separate-query-from-modifier", "int GetCount() { count++; return count; }", "int Count() => count; void Increment() { count++; }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var method = (MethodDeclarationSyntax)c.Node;
        var symbol = c.SemanticModel.GetDeclaredSymbol(method, c.CancellationToken);
        if (symbol == null || symbol.ReturnsVoid || !new[] { "Get", "Find", "Is", "Has", "Contains", "Calculate", "Count" }
            .Any(prefix => symbol.Name == prefix || RuleHelpers.HasPrefix(symbol.Name, prefix)))
            return;
        var writes = SmellFacts.Nodes(method).Where(node => node is AssignmentExpressionSyntax or PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax)
            .Select(node => c.SemanticModel.GetOperation(node, c.CancellationToken))
            .Select(operation => operation switch
            {
                IAssignmentOperation assignment => assignment.Target,
                IIncrementOrDecrementOperation increment => increment.Target,
                _ => null,
            }).OfType<IMemberReferenceOperation>()
            .Where(reference => reference.Instance is IInstanceReferenceOperation
                || reference.Member.IsStatic && SymbolEqualityComparer.Default.Equals(reference.Member.ContainingType, symbol.ContainingType))
            .ToArray();
        if (writes.Length != 0)
            c.ReportDiagnostic(Definition.Report(method.Identifier.GetLocation(),
                $"Query-shaped method '{symbol.Name}' writes object state: {string.Join(", ", writes.Select(write => write.Member.Name).Distinct())}.",
                "heuristic", writes.Select(write => write.Syntax.GetLocation())));
    }, SyntaxKind.MethodDeclaration);
}
