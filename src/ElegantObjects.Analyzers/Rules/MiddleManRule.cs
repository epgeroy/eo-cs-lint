using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class MiddleManRule() : SmellRule("EO0041", "middle-man", "Review forwarding-only abstractions",
    "A class dominated by unchanged delegation may add little independent behavior.",
    "Consider Remove Middle Man when clients can use the collaborator directly; retain useful adapters, proxies, and boundary abstractions.",
    "smells/middle-man", "void Save(Item item) => store.Save(item);", "// Let the client depend on the appropriate store interface.")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        var methods = SmellFacts.Methods(type).Where(method => !method.IsStatic && method.DeclaredAccessibility == Accessibility.Public).ToArray();
        if (!RuleHelpers.IsClass(type) || methods.Length < 3)
            return;
        var targets = methods.Select(method =>
        {
            var syntax = method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(c.CancellationToken) as MethodDeclarationSyntax;
            var call = syntax == null ? null : SmellFacts.ForwardedCall(syntax);
            if (call == null || c.Compilation.GetSemanticModel(call.SyntaxTree).GetOperation(call, c.CancellationToken) is not IInvocationOperation invocation
                || invocation.Arguments.Length != method.Parameters.Length)
                return null;
            for (var i = 0; i < invocation.Arguments.Length; i++)
                if (SmellFacts.Value(invocation.Arguments[i].Value) is not IParameterReferenceOperation parameter
                    || !SymbolEqualityComparer.Default.Equals(parameter.Parameter, method.Parameters[i]))
                    return null;
            return SmellFacts.Receiver(invocation.Instance);
        }).Where(symbol => symbol is IFieldSymbol or IPropertySymbol).ToArray();
        var largest = targets.GroupBy(symbol => symbol!, SymbolEqualityComparer.Default).OrderByDescending(group => group.Count()).FirstOrDefault();
        if (largest != null && largest.Count() * 100 >= methods.Length * 80)
            c.ReportDiagnostic(Definition.Preference(c.Options, RuleHelpers.Location(type),
                $"{largest.Count()} of {methods.Length} public instance methods forward their parameters unchanged to '{largest.Key!.Name}'.", "heuristic"));
    }, SymbolKind.NamedType);
}
