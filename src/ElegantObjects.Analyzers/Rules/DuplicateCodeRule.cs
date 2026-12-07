using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class DuplicateCodeRule() : SmellRule("EO0033", "duplicate-code", "Review duplicated executable bodies",
    "Repeated implementations can require synchronized fixes.",
    "Compare symbol meanings and responsibilities at the related locations; extract shared behavior only when the duplication represents the same concept.",
    "smells/duplicate-code", "void A() { /* repeated steps */ } void B() { /* same steps */ }",
    "void A() => shared.Execute(); void B() => shared.Execute();")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var bodies = new ConcurrentBag<(string Key, Location Location, int Statements)>();
        start.RegisterSyntaxNodeAction(c =>
        {
            var method = (MethodDeclarationSyntax)c.Node;
            if (method.Body == null)
                return;
            var count = SmellFacts.Nodes(method.Body).OfType<StatementSyntax>().Count(statement => statement is not BlockSyntax);
            var minimum = RuleHelpers.Limit(c.Options, method.SyntaxTree, "eo_duplicate_min_statements", 5);
            if (count >= minimum)
                bodies.Add((SmellFacts.Key(method.Body), method.Identifier.GetLocation(), count));
        }, SyntaxKind.MethodDeclaration);
        start.RegisterCompilationEndAction(c =>
        {
            foreach (var group in bodies.GroupBy(body => body.Key).Where(group => group.Count() > 1))
            {
                var items = SmellFacts.Ordered(group, item => item.Location).ToArray();
                c.ReportDiagnostic(Definition.Report(items[0].Location,
                    $"{items.Length} method bodies repeat the same {items[0].Statements}-statement token sequence (ignoring trivia). Symbol meanings may differ.",
                    "heuristic", items.Skip(1).Select(item => item.Location)));
            }
        });
    });
}
