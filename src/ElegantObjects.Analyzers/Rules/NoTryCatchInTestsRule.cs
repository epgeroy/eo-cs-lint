using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class NoTryCatchInTestsRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0010", "no-try-catch-in-tests", "Use exception assertions in tests",
        "A catch block can allow a test to pass without observing the expected failure.",
        "Use the framework's Throws/ThrowsAsync assertion, and await asynchronous assertions; retain try/finally for cleanup.",
        "https://refactoring.guru/introduce-assertion",
        "try { action(); } catch (InvalidOperationException) { }",
        "Assert.Throws<InvalidOperationException>(() => action());");

    public void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var method = (MethodDeclarationSyntax)c.Node;
        var symbol = c.SemanticModel.GetDeclaredSymbol(method, c.CancellationToken);
        if (symbol == null || !RuleHelpers.IsTest(symbol))
            return;
        foreach (var statement in RuleHelpers.ExecutedNodes(method).OfType<TryStatementSyntax>().Where(node => node.Catches.Count != 0))
            c.ReportDiagnostic(Definition.Report(statement.TryKeyword.GetLocation(), $"Test '{symbol.Name}' catches exceptions directly."));
    }, SyntaxKind.MethodDeclaration);
}
