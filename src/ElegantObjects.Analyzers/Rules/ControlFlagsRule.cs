using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class ControlFlagsRule() : SmellRule("EO0045", "control-flags", "Review mutable loop-control flags",
    "A boolean flag assigned only to steer a loop can obscure a direct exit condition.",
    "Consider break or an early return where they express the intent; preserve any use of the flag after the loop.",
    "remove-control-flag", "bool done = false; while (!done) { if (Ready()) done = true; }",
    "while (true) { if (Ready()) break; }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var condition = c.Node switch
        {
            WhileStatementSyntax loop => loop.Condition,
            DoStatementSyntax loop => loop.Condition,
            ForStatementSyntax loop => loop.Condition,
            _ => null,
        };
        if (condition == null)
            return;
        var flags = condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Select(name => c.SemanticModel.GetSymbolInfo(name, c.CancellationToken).Symbol)
            .OfType<ILocalSymbol>().Where(local => local.Type.SpecialType == SpecialType.System_Boolean)
            .Distinct<ILocalSymbol>(SymbolEqualityComparer.Default);
        foreach (var flag in flags)
        {
            var writes = SmellFacts.Nodes(c.Node).OfType<AssignmentExpressionSyntax>()
                .Where(assignment => assignment.Right is LiteralExpressionSyntax
                    && SymbolEqualityComparer.Default.Equals(c.SemanticModel.GetSymbolInfo(assignment.Left, c.CancellationToken).Symbol, flag))
                .ToArray();
            if (writes.Length != 0)
                c.ReportDiagnostic(Definition.Preference(c.Options, condition.GetLocation(),
                    $"Loop condition reads boolean local '{flag.Name}', which is assigned a literal inside the loop.",
                    "heuristic", writes.Select(write => write.GetLocation())));
        }
    }, SyntaxKind.WhileStatement, SyntaxKind.DoStatement, SyntaxKind.ForStatement);
}
