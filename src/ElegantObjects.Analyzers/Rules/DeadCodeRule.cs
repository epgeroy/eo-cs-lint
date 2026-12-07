using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class DeadCodeRule() : SmellRule("EO0035", "dead-code", "Review unreferenced private methods",
    "A private method with no resolved references may be obsolete.",
    "Review reflection, dynamic invocation, generated callers, and framework conventions before removing it. Existing IDE0051 diagnostics may already cover this case.",
    "smells/dead-code", "private void Obsolete() { }", "// Remove the verified-unused operation.")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var methods = new ConcurrentBag<IMethodSymbol>();
        var used = new ConcurrentDictionary<ISymbol, byte>(SymbolEqualityComparer.Default);
        start.RegisterSymbolAction(c =>
        {
            var method = (IMethodSymbol)c.Symbol;
            if (method.MethodKind == MethodKind.Ordinary && !method.IsImplicitlyDeclared
                && method.DeclaredAccessibility == Accessibility.Private && !SmellFacts.Contract(method)
                && method.GetAttributes().Length == 0 && method.PartialDefinitionPart == null && method.PartialImplementationPart == null
                && !SymbolEqualityComparer.Default.Equals(c.Compilation.GetEntryPoint(c.CancellationToken), method))
                methods.Add(method);
        }, SymbolKind.Method);
        start.RegisterSyntaxNodeAction(c =>
        {
            var info = c.SemanticModel.GetSymbolInfo(c.Node, c.CancellationToken);
            if (info.Symbol is IMethodSymbol symbol)
                used.TryAdd(symbol.OriginalDefinition, 0);
            // nameof can refer to a method group without selecting an overload.
            foreach (var candidate in info.CandidateSymbols.OfType<IMethodSymbol>())
                used.TryAdd(candidate.OriginalDefinition, 0);
        }, SyntaxKind.IdentifierName, SyntaxKind.GenericName);
        start.RegisterCompilationEndAction(c =>
        {
            foreach (var method in methods.Where(method => !used.ContainsKey(method.OriginalDefinition)))
                c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(method),
                    $"Private method '{method.Name}' has no resolved name references in the analyzed source.", "heuristic"));
        });
    });
}
