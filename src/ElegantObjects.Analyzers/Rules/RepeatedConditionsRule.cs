using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class RepeatedConditionsRule() : SmellRule("EO0043", "repeated-conditions", "Review repeated pure conditions",
    "Repeating the same pure condition inside one decision can obscure its structure.",
    "Consider Consolidate Conditional Expression; preserve boolean grouping and verify whether values can change between evaluations.",
    "consolidate-conditional-expression", "if (a > 0) Run(); else if (a > 0) Retry();",
    "if (a > 0) Run();")
{
    public override void Initialize(AnalysisContext context)
    {
        context.RegisterSyntaxNodeAction(c =>
        {
            var statement = (IfStatementSyntax)c.Node;
            if (statement.Parent is ElseClauseSyntax)
                return;
            var conditions = new List<ExpressionSyntax>();
            for (var current = statement; current != null; current = current.Else?.Statement as IfStatementSyntax)
                conditions.Add(current.Condition);
            Report(c, conditions);
        }, SyntaxKind.IfStatement);
        context.RegisterSyntaxNodeAction(c =>
        {
            SyntaxNode current = c.Node;
            while (current.Parent is ParenthesizedExpressionSyntax)
                current = current.Parent;
            if (current.Parent is BinaryExpressionSyntax parent && Logical(parent))
                return;
            var leaves = new List<ExpressionSyntax>();
            Collect((ExpressionSyntax)c.Node, leaves);
            Report(c, leaves);
        }, SyntaxKind.LogicalAndExpression, SyntaxKind.LogicalOrExpression);
    }

    private void Report(SyntaxNodeAnalysisContext c, IEnumerable<ExpressionSyntax> conditions)
    {
        foreach (var group in conditions.Where(condition => SmellFacts.Pure(c.SemanticModel.GetOperation(condition, c.CancellationToken)))
            .GroupBy(condition => SmellFacts.Key(condition)).Where(group => group.Count() > 1))
        {
            var items = group.ToArray();
            c.ReportDiagnostic(Definition.Report(items[0].GetLocation(),
                $"Pure condition '{items[0]}' is repeated {items.Length} times in one decision.",
                "heuristic", items.Skip(1).Select(item => item.GetLocation())));
        }
    }

    private static bool Logical(BinaryExpressionSyntax binary) =>
        binary.IsKind(SyntaxKind.LogicalAndExpression) || binary.IsKind(SyntaxKind.LogicalOrExpression);

    private static void Collect(ExpressionSyntax expression, List<ExpressionSyntax> leaves)
    {
        var pending = new Stack<ExpressionSyntax>();
        pending.Push(expression);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (current is ParenthesizedExpressionSyntax parentheses)
                pending.Push(parentheses.Expression);
            else if (current is BinaryExpressionSyntax binary && Logical(binary))
            {
                pending.Push(binary.Right);
                pending.Push(binary.Left);
            }
            else
                leaves.Add(current);
        }
    }
}
