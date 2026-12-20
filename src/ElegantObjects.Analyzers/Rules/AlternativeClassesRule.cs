using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class AlternativeClassesRule() : SmellRule("EO0025", "alternative-classes", "Review equivalent-looking APIs with different names",
    "Classes with matching method bodies and signatures but different operation names may represent the same abstraction.",
    "Compare semantics and client usage; align names or extract an interface only when the operations mean the same thing.",
    "smells/alternative-classes-with-different-interfaces",
    "class A { public int Read() => 1; } class B { public int Fetch() => 1; }",
    "interface ISource { int Read(); }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var candidates = new ConcurrentBag<(INamedTypeSymbol Type, string Shape, string Names)>();
        start.RegisterSymbolAction(c =>
        {
            var type = (INamedTypeSymbol)c.Symbol;
            if (!RuleHelpers.IsClass(type) || type.AllInterfaces.Length != 0)
                return;
            var methods = SmellFacts.Methods(type).Where(method => method.DeclaredAccessibility == Accessibility.Public).ToArray();
            if (methods.Length < 2)
                return;
            var shapes = methods.Select(method =>
            {
                var syntax = method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(c.CancellationToken) as MethodDeclarationSyntax;
                var body = (SyntaxNode?)syntax?.Body ?? syntax?.ExpressionBody?.Expression;
                return body == null ? null : method.ReturnType.ToDisplayString() + "("
                    + string.Join(",", method.Parameters.Select(parameter => parameter.Type.ToDisplayString())) + ")" + SmellFacts.Key(body);
            }).ToArray();
            if (shapes.Any(shape => shape == null))
                return;
            candidates.Add((type, string.Join("\n", shapes.OrderBy(shape => shape, System.StringComparer.Ordinal)),
                string.Join(", ", methods.Select(method => method.Name).OrderBy(name => name, System.StringComparer.Ordinal))));
        }, SymbolKind.NamedType);
        start.RegisterCompilationEndAction(c =>
        {
            foreach (var group in candidates.GroupBy(candidate => candidate.Shape))
            {
                var items = SmellFacts.Ordered(group, item => RuleHelpers.Location(item.Type)).ToArray();
                if (items.Select(item => item.Names).Distinct().Count() < 2)
                    continue;
                c.ReportDiagnostic(Definition.Preference(c.Options, RuleHelpers.Location(items[0].Type),
                    $"Classes {string.Join("; ", items.Select(item => item.Type.Name + " [" + item.Names + "]"))} have token-identical public method bodies and matching type signatures, but different API names.",
                    "heuristic", items.Skip(1).Select(item => RuleHelpers.Location(item.Type))));
            }
        });
    });
}
