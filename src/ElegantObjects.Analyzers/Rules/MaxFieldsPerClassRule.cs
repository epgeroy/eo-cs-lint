using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class MaxFieldsPerClassRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0006", "max-fields-per-class", "Keep object state small",
        "Many state members suggest multiple responsibilities.",
        "Group related state and its behavior into a cohesive collaborator; configure eo_max_fields if the domain requires a different limit.",
        "https://refactoring.guru/extract-class",
        "class Person { string street, city, zip, name, email; }",
        "sealed class Person { private readonly Address address; private readonly Contact contact; }");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (!RuleHelpers.IsClass(type) || type.IsStatic)
            return;
        var location = RuleHelpers.Location(type);
        var limit = RuleHelpers.Limit(c.Options, location.SourceTree!, "eo_max_fields", 4);
        var count = RuleHelpers.StateCount(type, c.Compilation, c.CancellationToken);
        if (count > limit)
            c.ReportDiagnostic(Definition.Report(location, $"Class '{type.Name}' has {count} state members; the limit is {limit}."));
    }, SymbolKind.NamedType);
}
