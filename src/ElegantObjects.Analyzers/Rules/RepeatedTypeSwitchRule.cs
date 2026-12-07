using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class RepeatedTypeSwitchRule() : SmellRule("EO0027", "repeated-type-switch", "Review repeated type-code dispatch",
    "Repeated switches over the same discriminant can spread behavior for a domain variation across clients.",
    "Consider polymorphism or a strategy object for repeated dispatch. Keep intentional exhaustive data mappings when clearer.",
    "smells/switch-statements", "switch (kind) { case \"a\": ...; case \"b\": ...; } /* repeated elsewhere */",
    "operation.Execute();")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var switches = new ConcurrentBag<(string Key, Location Location)>();
        start.RegisterSyntaxNodeAction(c =>
        {
            var expression = c.Node is SwitchStatementSyntax statement ? statement.Expression
                : ((SwitchExpressionSyntax)c.Node).GoverningExpression;
            var symbol = c.SemanticModel.GetSymbolInfo(expression, c.CancellationToken).Symbol;
            var type = c.SemanticModel.GetTypeInfo(expression, c.CancellationToken).Type;
            if (symbol == null || type == null || !(type.TypeKind == TypeKind.Enum || type.SpecialType == SpecialType.System_String))
                return;
            var labels = c.Node is SwitchStatementSyntax block
                ? block.Sections.SelectMany(section => section.Labels).Select(label => SmellFacts.Key(label)).ToArray()
                : ((SwitchExpressionSyntax)c.Node).Arms.Select(arm => SmellFacts.Key(arm.Pattern)).ToArray();
            if (labels.Length < 3)
                return;
            var owner = symbol is IParameterSymbol ? type.ToDisplayString() + ":" + symbol.Name : symbol.ToDisplayString();
            switches.Add((owner + "|" + string.Join("|", labels.OrderBy(label => label, System.StringComparer.Ordinal)), expression.GetLocation()));
        }, SyntaxKind.SwitchStatement, SyntaxKind.SwitchExpression);
        start.RegisterCompilationEndAction(c =>
        {
            foreach (var group in switches.GroupBy(item => item.Key).Where(group => group.Count() >= 2))
            {
                var items = SmellFacts.Ordered(group, item => item.Location).ToArray();
                c.ReportDiagnostic(Definition.Report(items[0].Location,
                    $"The same string/enum discriminant and label set appears in {items.Length} switches.",
                    "heuristic", items.Skip(1).Select(item => item.Location)));
            }
        });
    });
}
