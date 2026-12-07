using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class DuplicateBranchesRule() : SmellRule("EO0044", "duplicate-conditional-branches", "Consolidate identical conditional branches",
    "Identical branch bodies can hide shared behavior and duplicate maintenance.",
    "Consider consolidating branches or moving common behavior outside the conditional; preserve condition side effects and pattern-variable bindings.",
    "consolidate-duplicate-conditional-fragments", "if (enabled) Save(); else Save();", "Save(); // Only if evaluating enabled has no required effects.")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var branches = new List<SyntaxNode>();
        if (c.Node is IfStatementSyntax statement)
        {
            if (statement.Parent is ElseClauseSyntax)
                return;
            for (var current = statement; current != null; current = current.Else?.Statement as IfStatementSyntax)
            {
                branches.Add(current.Statement);
                if (current.Else?.Statement is { } last && last is not IfStatementSyntax)
                    branches.Add(last);
            }
        }
        else if (c.Node is ConditionalExpressionSyntax conditional)
        {
            branches.Add(conditional.WhenTrue);
            branches.Add(conditional.WhenFalse);
        }
        else if (c.Node is SwitchExpressionSyntax expression)
            branches.AddRange(expression.Arms.Select(arm => arm.Expression));
        else if (c.Node is SwitchStatementSyntax @switch)
            branches.AddRange(@switch.Sections.Where(section =>
                section.Statements.Any(item => item is not BreakStatementSyntax)).Select(section =>
                    (SyntaxNode)SyntaxFactory.Block(section.Statements)));
        foreach (var group in branches.GroupBy(branch => SmellFacts.Key(branch)).Where(group => group.Count() > 1))
        {
            var items = group.ToArray();
            // Synthesized switch blocks have no source tree; locate their original sections.
            var locations = c.Node is SwitchStatementSyntax sourceSwitch
                ? sourceSwitch.Sections.Where(section => SmellFacts.Key(SyntaxFactory.Block(section.Statements)) == group.Key)
                    .Select(section => section.GetLocation()).ToArray()
                : items.Select(item => item.GetLocation()).ToArray();
            c.ReportDiagnostic(Definition.Report(locations[0],
                $"{items.Length} branches contain token-identical bodies. Names may bind differently in each branch.",
                "heuristic", locations.Skip(1)));
        }
    }, SyntaxKind.IfStatement, SyntaxKind.ConditionalExpression, SyntaxKind.SwitchStatement, SyntaxKind.SwitchExpression);
}
