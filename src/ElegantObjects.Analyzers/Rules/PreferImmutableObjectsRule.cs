using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class PreferImmutableObjectsRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0012", "prefer-immutable-objects", "Prefer immutable object state",
        "Mutable state increases the number of object states and complicates reasoning.",
        "Make fields readonly and initialize them in constructors; use get-only or init-only properties and return new objects for changes.",
        "https://refactoring.guru/remove-setting-method",
        "private int amount; public string Name { get; set; }",
        "private readonly int amount; public string Name { get; init; }");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var symbol = c.Symbol;
        if (symbol.IsImplicitlyDeclared || symbol.IsStatic || !StatePolicy.AppliesTo(symbol.ContainingType)
            || !StatePolicy.Writable(symbol))
            return;
        var location = RuleHelpers.Location(symbol);
        if (new AnalysisProfile(c.Options, location.SourceTree!).Pragmatic && StatePolicy.RequiredRepresentation(symbol))
            return;
        c.ReportDiagnostic(Definition.Report(location, $"State member '{symbol.Name}' can be changed after construction."));
    }, SymbolKind.Field, SymbolKind.Property);
}
