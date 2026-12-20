using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class LazyClassRule() : SmellRule("EO0036", "lazy-class", "Review classes with little responsibility",
    "An empty or nearly empty class can add navigation without a distinct responsibility.",
    "Consider Inline Class into its client. Retain intentional markers, framework hooks, and meaningful domain boundaries.",
    "smells/lazy-class", "class Formatter { public string Format() => \"fixed\"; }",
    "// Keep the simple operation with its cohesive owner.")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (!RuleHelpers.IsClass(type) || type.IsRecord || type.IsStatic || type.IsAbstract
            || type.AllInterfaces.Length != 0 || type.GetAttributes().Length != 0
            || type.BaseType?.SpecialType != SpecialType.System_Object || RuleHelpers.State(type).Any())
            return;
        var methods = SmellFacts.Methods(type).ToArray();
        if (methods.Length > 1 || type.InstanceConstructors.Any(ctor => !ctor.IsImplicitlyDeclared))
            return;
        if (methods.Length == 1 && !methods[0].DeclaringSyntaxReferences.All(reference =>
            reference.GetSyntax(c.CancellationToken) is MethodDeclarationSyntax method
            && (method.ExpressionBody?.Expression is LiteralExpressionSyntax || method.Body?.Statements.Count == 0)))
            return;
        c.ReportDiagnostic(Definition.Preference(c.Options, RuleHelpers.Location(type),
            $"Class '{type.Name}' has no instance state and {methods.Length} empty or literal-returning methods.", "heuristic"));
    }, SymbolKind.NamedType);
}
