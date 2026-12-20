using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class AvoidGettersRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0001", "avoid-getters", "Prefer behavior to getters",
        "Getter-oriented APIs expose representation and move behavior away from its data.",
        "Do not replace a property with a method that simply returns the same value. Consider moving dependent behavior into the object, or retaining an immutable data contract.",
        "https://refactoring.guru/smells/data-class",
        "decimal Balance() => balance;", "bool CanAfford(decimal price) => balance >= price;", category: "behavioral");

    public void Initialize(AnalysisContext context) => context.RegisterOperationBlockAction(c =>
    {
        if (c.OwningSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.PropertyGet,
                Parameters.Length: 0, IsImplicitlyDeclared: false } method
            || RuleHelpers.IsContract(method) || c.OperationBlocks.Length != 1
            || c.OperationBlocks[0] is not IBlockOperation { Operations.Length: 1 } block
            || block.Operations[0] is not IReturnOperation { ReturnedValue: { } value })
            return;
        var member = method.AssociatedSymbol ?? method;
        var location = RuleHelpers.Location(member);
        var profile = new AnalysisProfile(c.Options, location.SourceTree!);
        if (!profile.DetectGetters || profile.Pragmatic && StatePolicy.RequiredRepresentation(member))
            return;
        var state = SmellFacts.Value(value) switch
        {
            IFieldReferenceOperation { Instance: IInstanceReferenceOperation } field => $"field '{field.Field.Name}'",
            IPropertyReferenceOperation { Instance: IInstanceReferenceOperation, Property.IsIndexer: false } property =>
                $"property '{property.Property.Name}'",
            IParameterReferenceOperation { Parameter.ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } } parameter =>
                $"constructor parameter '{parameter.Parameter.Name}'",
            ILiteralOperation when !profile.Pragmatic && (member is IPropertySymbol || RuleHelpers.HasPrefix(method.Name, "Get")) =>
                "a literal",
            _ => null,
        };
        if (state != null && !(profile.Pragmatic && StatePolicy.UsedByJsonWriter(member, c.Compilation, c.CancellationToken)))
            c.ReportDiagnostic(Definition.Report(location, $"'{member.Name}' only returns {state} without applying any behavior."));
    });
}
