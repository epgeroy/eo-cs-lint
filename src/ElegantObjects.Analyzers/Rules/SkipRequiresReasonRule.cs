using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class SkipRequiresReasonRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0016", "skip-requires-reason", "Explain suppressions and skipped tests",
        "Unexplained exceptions hide design tradeoffs and make skipped coverage hard to revisit.",
        "Provide a non-blank Justification for suppression attributes or a non-blank reason for skipped tests.",
        "https://www.elegantobjects.org/",
        "[Fact(Skip = \"\")]", "[Fact(Skip = \"Requires the staging payment service; tracked in PAY-42\")]");

    public void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var attribute = (AttributeSyntax)c.Node;
        var constructor = c.SemanticModel.GetSymbolInfo(attribute, c.CancellationToken).Symbol as IMethodSymbol;
        var type = constructor?.ContainingType;
        if (type == null)
            return;
        ExpressionSyntax? reason = null;
        if (RuleHelpers.IsAttribute(type, "System.Diagnostics.CodeAnalysis.SuppressMessageAttribute",
            "System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute"))
            reason = attribute.ArgumentList?.Arguments.FirstOrDefault(a => a.NameEquals?.Name.Identifier.ValueText == "Justification")?.Expression;
        else if (RuleHelpers.IsAttribute(type, "NUnit.Framework.IgnoreAttribute",
            "Microsoft.VisualStudio.TestTools.UnitTesting.IgnoreAttribute"))
            reason = attribute.ArgumentList?.Arguments.FirstOrDefault(a => a.NameEquals == null)?.Expression;
        else if (RuleHelpers.IsAttribute(type, "Xunit.FactAttribute", "Xunit.TheoryAttribute",
            "NUnit.Framework.TestAttribute", "NUnit.Framework.TestCaseAttribute",
            "NUnit.Framework.TestCaseSourceAttribute"))
        {
            var argument = attribute.ArgumentList?.Arguments.FirstOrDefault(a =>
                a.NameEquals?.Name.Identifier.ValueText is "Skip" or "Ignore");
            if (argument == null)
                return;
            reason = argument.Expression;
        }
        else
            return;
        var value = reason == null ? default : c.SemanticModel.GetConstantValue(reason, c.CancellationToken);
        if (!value.HasValue || value.Value is not string text || string.IsNullOrWhiteSpace(text))
            c.ReportDiagnostic(Definition.Report(attribute.GetLocation(), $"Attribute '{type.Name}' does not provide a non-blank reason."));
    }, SyntaxKind.Attribute);
}
