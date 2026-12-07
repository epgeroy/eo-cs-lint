using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class DeepNestingRule() : SmellRule("EO0042", "deep-nesting", "Flatten deeply nested control flow",
    "Nested decisions and loops increase the context needed to understand an operation.",
    "Consider guard clauses or extracting a cohesive operation. Preserve loop control, exception handling, and resource lifetime.",
    "replace-nested-conditional-with-guard-clauses", "if (a) { if (b) { if (c) { Run(); } } }",
    "if (!a || !b || !c) return; Run();")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var candidates = SmellFacts.Nodes(c.Node).Where(IsNesting).ToArray();
        var deepest = candidates.Select(node => new
        {
            Node = node,
            Depth = node.AncestorsAndSelf().TakeWhile(ancestor => ancestor != c.Node).Count(IsNesting),
        }).OrderByDescending(item => item.Depth).FirstOrDefault();
        var maximum = RuleHelpers.Limit(c.Options, c.Node.SyntaxTree, "eo_max_nesting", 3);
        if (deepest != null && deepest.Depth > maximum)
            c.ReportDiagnostic(Definition.Report(deepest.Node.GetLocation(),
                $"Control-flow nesting reaches {deepest.Depth} levels; the limit is {maximum}.", "heuristic"));
    }, SyntaxKind.MethodDeclaration, SyntaxKind.ConstructorDeclaration, SyntaxKind.LocalFunctionStatement);

    private static bool IsNesting(SyntaxNode node) =>
        node is IfStatementSyntax { Parent: not ElseClauseSyntax } or ForStatementSyntax or ForEachStatementSyntax
            or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax or CatchClauseSyntax
            or ConditionalExpressionSyntax;
}
