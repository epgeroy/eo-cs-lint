using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class PrivateFieldsRequiredRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0013", "private-fields-required", "Keep instance state private",
        "Exposed state couples clients to the representation and can let them bypass invariants.",
        "Keep changes behind operations that enforce invariants. Expose immutable snapshots for data contracts; do not wrap the same state in a getter method.",
        "https://refactoring.guru/smells/data-class",
        "public decimal Balance { get; set; }", "private readonly decimal balance; public bool CanAfford(decimal cost) => balance >= cost;");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (!StatePolicy.AppliesTo(type) || type.IsStatic)
            return;
        ObjectRole? role = null;
        foreach (var member in RuleHelpers.State(type))
        {
            if (member.DeclaredAccessibility == Accessibility.Private || RuleHelpers.IsContract(member))
                continue;
            var location = RuleHelpers.Location(member);
            var profile = new AnalysisProfile(c.Options, location.SourceTree!);
            if (profile.Pragmatic && StatePolicy.RequiredRepresentation(member))
                continue;
            var collection = StatePolicy.MutableCollection(member);
            if (!StatePolicy.Stored(member)
                && !(collection && StatePolicy.ReturnsCollectionState(member, c.Compilation, c.CancellationToken)))
                continue;
            if (profile.AllowImmutableContracts && !collection && !StatePolicy.Writable(member)
                && (role ??= StatePolicy.Classify(type)) is not (ObjectRole.BehavioralObject or ObjectRole.Service))
                continue;
            var cost = collection ? "exposes a mutable collection; callers can change its contents"
                : StatePolicy.Writable(member) && member is not IPropertySymbol { SetMethod.DeclaredAccessibility: Accessibility.Private }
                    ? "can be modified directly by callers"
                    : "exposes the object's representation to callers";
            c.ReportDiagnostic(Definition.Report(location, $"Instance state '{type.Name}.{member.Name}' {cost}."));
        }
    }, SymbolKind.NamedType);
}
