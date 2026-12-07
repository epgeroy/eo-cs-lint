using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class LongMethodRule() : SmellRule("EO0020", "long-method", "Keep executable bodies small",
    "Large bodies make responsibilities harder to identify.",
    "Extract cohesive operations or a method object; preserve control flow and captured state.",
    "smells/long-method", "void Run() { /* many processing steps */ }",
    "void Run() { Validate(); Process(); Deliver(); }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var count = SmellFacts.Nodes(c.Node).OfType<StatementSyntax>()
            .Count(node => node is not BlockSyntax and not LocalFunctionStatementSyntax);
        var maximum = RuleHelpers.Limit(c.Options, c.Node.SyntaxTree, "eo_max_statements", 30);
        if (count > maximum)
            c.ReportDiagnostic(Definition.Report(c.Node.GetLocation(),
                $"Executable body contains {count} statements; the limit is {maximum}.", "heuristic"));
    }, SyntaxKind.MethodDeclaration, SyntaxKind.ConstructorDeclaration, SyntaxKind.LocalFunctionStatement,
        SyntaxKind.GetAccessorDeclaration, SyntaxKind.SetAccessorDeclaration);
}
