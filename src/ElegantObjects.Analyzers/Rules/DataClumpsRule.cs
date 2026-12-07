using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class DataClumpsRule() : SmellRule("EO0024", "data-clumps", "Name recurring parameter groups",
    "Repeated adjacent groups of named, typed parameters can represent a missing value object.",
    "Review the recurring group and introduce a parameter object with its own invariants when the values belong together.",
    "smells/data-clumps", "void A(string street, string city, string zip); void B(string street, string city, string zip);",
    "void A(Address address); void B(Address address);")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var groups = new ConcurrentBag<(string Key, IMethodSymbol Method, int Minimum)>();
        start.RegisterSymbolAction(c =>
        {
            var method = (IMethodSymbol)c.Symbol;
            if (method.IsImplicitlyDeclared || method.MethodKind is not (MethodKind.Ordinary or MethodKind.Constructor)
                || SmellFacts.Contract(method))
                return;
            var tree = RuleHelpers.Location(method).SourceTree!;
            var size = RuleHelpers.Limit(c.Options, tree, "eo_data_clump_size", 3);
            var minimum = RuleHelpers.Limit(c.Options, tree, "eo_data_clump_occurrences", 3);
            for (var offset = 0; offset + size <= method.Parameters.Length; offset++)
            {
                var key = string.Join(", ", method.Parameters.Skip(offset).Take(size)
                    .Select(parameter => $"{parameter.RefKind} {parameter.Type.ToDisplayString()} {parameter.Name}"));
                groups.Add((key, method, minimum));
            }
        }, SymbolKind.Method);
        start.RegisterCompilationEndAction(c =>
        {
            foreach (var group in groups.GroupBy(item => item.Key).OrderBy(group => group.Key, System.StringComparer.Ordinal))
            {
                var items = SmellFacts.Ordered(group, item => RuleHelpers.Location(item.Method)).ToArray();
                if (items.Length < items[0].Minimum)
                    continue;
                c.ReportDiagnostic(Definition.Report(RuleHelpers.Location(items[0].Method),
                    $"Parameter group ({group.Key}) occurs in {items.Length} declarations; the threshold is {items[0].Minimum}.",
                    "heuristic", items.Skip(1).Select(item => RuleHelpers.Location(item.Method))));
            }
        });
    });
}
