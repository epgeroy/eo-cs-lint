using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class MagicNumbersRule() : SmellRule("EO0048", "magic-numbers", "Name numeric domain constants",
    "Unexplained numbers in calculations and decisions hide their domain meaning.",
    "Use a meaningfully named local constant or encapsulated value object. Avoid creating public static literals that conflict with EO0002.",
    "replace-magic-number-with-symbolic-constant", "return elapsed > 86400;", "const int secondsPerDay = 86400; return elapsed > secondsPerDay;")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var literal = (LiteralExpressionSyntax)c.Node;
        if (literal.Ancestors().Any(node => node is AttributeSyntax or EnumMemberDeclarationSyntax or ParameterSyntax)
            || literal.Parent is EqualsValueClauseSyntax
            || literal.Parent is PrefixUnaryExpressionSyntax { Parent: EqualsValueClauseSyntax })
            return;
        var constant = c.SemanticModel.GetConstantValue(literal, c.CancellationToken);
        if (!constant.HasValue || constant.Value == null)
            return;
        try
        {
            var magnitude = Math.Abs(Convert.ToDecimal(constant.Value, System.Globalization.CultureInfo.InvariantCulture));
            if (magnitude is 0 or 1)
                return;
        }
        catch (OverflowException) { }
        c.ReportDiagnostic(Definition.Preference(c.Options, literal.GetLocation(),
            $"Numeric literal '{literal.Token.Text}' is embedded in executable logic rather than a named initializer.", "heuristic"));
    }, SyntaxKind.NumericLiteralExpression);
}
