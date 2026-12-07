using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class TestMustAssertRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0017", "test-must-assert", "Tests should verify an outcome",
        "A test with no assertion can execute code without verifying its behavior.",
        "Assert an observable result with the test framework; if a helper verifies the result, document that with a justified suppression.",
        "https://refactoring.guru/introduce-assertion",
        "[Fact] public void Adds() { calculator.Add(2, 3); }",
        "[Fact] public void Adds() { Assert.Equal(5, calculator.Add(2, 3)); }");

    public void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var method = (MethodDeclarationSyntax)c.Node;
        var symbol = c.SemanticModel.GetDeclaredSymbol(method, c.CancellationToken);
        if (symbol == null || !RuleHelpers.IsTest(symbol))
            return;
        var assertions = RuleHelpers.ExecutedNodes(method).OfType<InvocationExpressionSyntax>().Any(invocation =>
        {
            var called = c.SemanticModel.GetSymbolInfo(invocation, c.CancellationToken).Symbol as IMethodSymbol;
            if (called == null)
                return false;
            var type = called.ContainingType.ToDisplayString();
            var ns = called.ContainingNamespace.ToDisplayString();
            return type is "Xunit.Assert" or "NUnit.Framework.Assert" or "NUnit.Framework.Legacy.ClassicAssert"
                or "Microsoft.VisualStudio.TestTools.UnitTesting.Assert"
                or "Microsoft.VisualStudio.TestTools.UnitTesting.CollectionAssert"
                or "Microsoft.VisualStudio.TestTools.UnitTesting.StringAssert"
                || (ns == "FluentAssertions" || ns.StartsWith("FluentAssertions.", System.StringComparison.Ordinal))
                    && called.Name is not "Should" and not "Because"
                || (ns == "Shouldly" || ns.StartsWith("Shouldly.", System.StringComparison.Ordinal))
                    && called.Name.StartsWith("Should", System.StringComparison.Ordinal);
        });
        if (!assertions)
            c.ReportDiagnostic(Definition.Report(method.Identifier.GetLocation(), $"Test '{symbol.Name}' contains no recognized direct assertion."));
    }, SyntaxKind.MethodDeclaration);
}
