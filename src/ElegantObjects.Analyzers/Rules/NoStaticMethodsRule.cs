using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class NoStaticMethodsRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0009", "no-static-methods", "Prefer object behavior to static methods",
        "Static operations can tie callers to concrete dependencies. A factory that centralizes construction can instead reduce that coupling.",
        "Move behavior to the data owner when it removes repeated knowledge, or inject dependencies that need substitution. Review entry points and factories separately.",
        "https://refactoring.guru/replace-method-with-method-object",
        "static decimal Total(Order order) => order.Quantity * order.Price;", "// On Order:\ndecimal Total() => quantity * price;");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var method = (IMethodSymbol)c.Symbol;
        if (method.MethodKind != MethodKind.Ordinary || !method.IsStatic || method.IsImplicitlyDeclared)
            return;
        var location = RuleHelpers.Location(method);
        if (new AnalysisProfile(c.Options, location.SourceTree!).AllowFactories
            && SymbolEqualityComparer.Default.Equals(method.ReturnType, method.ContainingType)
            && CreatesInstance(method, c))
            c.ReportDiagnostic(Definition.Report(location, $"Static factory '{method.Name}' constructs '{method.ContainingType.Name}'.",
                informational: true, category: "philosophical",
                action: "Keep the named factory if it centralizes validation or clarifies construction. Extract a collaborator only if creation couples callers to external dependencies."));
        else
            c.ReportDiagnostic(Definition.Report(location, $"Method '{method.Name}' is static."));
    }, SymbolKind.Method);

    private static bool CreatesInstance(IMethodSymbol method, SymbolAnalysisContext context)
    {
        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(context.CancellationToken) is not MethodDeclarationSyntax syntax)
                continue;
            var model = context.Compilation.GetSemanticModel(syntax.SyntaxTree);
            bool Constructs(ExpressionSyntax? expression) => expression != null
                && model.GetOperation(expression, context.CancellationToken) is { } operation
                && SmellFacts.Value(operation) is IObjectCreationOperation creation
                && SymbolEqualityComparer.Default.Equals(creation.Type, method.ReturnType);
            if (syntax.ExpressionBody != null)
                return Constructs(syntax.ExpressionBody.Expression);
            var returns = RuleHelpers.ExecutedNodes(syntax).OfType<ReturnStatementSyntax>().ToArray();
            return returns.Length > 0 && returns.All(statement => Constructs(statement.Expression));
        }
        return false;
    }
}
