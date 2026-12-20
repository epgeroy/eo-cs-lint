using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class CommentedOutCodeRule() : SmellRule("EO0032", "commented-out-code", "Review executable code left in comments",
    "Commented-out implementations obscure the active behavior and can become stale.",
    "Remove obsolete commented-out code after checking intent and history; retain purposeful examples and explanations.",
    "smells/comments", "// SendInvoice(order);", "// Explain the business reason, rather than retaining disabled statements.")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSyntaxTreeAction(c =>
    {
        if (SmellFacts.Generated(c.Tree, c.CancellationToken))
            return;
        foreach (var trivia in c.Tree.GetRoot(c.CancellationToken).DescendantTrivia())
        {
            if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && !trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
                continue;
            var text = trivia.ToString();
            if (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) && (text.Length < 4 || !text.EndsWith("*/", System.StringComparison.Ordinal)))
                continue;
            text = text.StartsWith("//", System.StringComparison.Ordinal) ? text.Substring(2).Trim()
                : text.Substring(2, text.Length - 4).Trim();
            if (!text.Contains(";") || text.StartsWith("TODO", System.StringComparison.OrdinalIgnoreCase))
                continue;
            var parsed = SyntaxFactory.ParseStatement("{ " + text + " }");
            if (parsed.ContainsDiagnostics || !parsed.DescendantNodes().Any(node => node is ExpressionStatementSyntax or LocalDeclarationStatementSyntax))
                continue;
            c.ReportDiagnostic(Definition.Preference(c.Options, trivia.GetLocation(),
                "Comment text parses as a C# block containing executable statements.", "heuristic"));
        }
    });
}
