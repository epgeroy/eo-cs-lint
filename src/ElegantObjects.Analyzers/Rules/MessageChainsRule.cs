using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class MessageChainsRule() : SmellRule("EO0040", "message-chains", "Hide deep object navigation",
    "Navigating through several changing collaborator types couples the caller to their structure.",
    "Consider Hide Delegate by asking an appropriate collaborator for the domain operation; preserve deliberate query and fluent APIs.",
    "smells/message-chains", "order.Customer.Address.City", "order.DeliveryCity()")
{
    public override void Initialize(AnalysisContext context) => context.RegisterOperationAction(c =>
    {
        var operation = c.Operation;
        if (Next(operation) == null || Next(operation.Parent) == operation)
            return;
        var depth = 0;
        for (var current = operation; Next(current) is { } next; current = next)
        {
            if (SymbolEqualityComparer.Default.Equals(current.Type, next.Type))
                break; // Same-type fluent calls are not object navigation.
            depth++;
        }
        var minimum = RuleHelpers.Limit(c.Options, operation.Syntax.SyntaxTree, "eo_message_chain_length", 3);
        if (depth >= minimum)
            c.ReportDiagnostic(Definition.Report(operation.Syntax.GetLocation(),
                $"Expression traverses {depth} type-changing instance members; the threshold is {minimum}.", "heuristic"));
    }, OperationKind.PropertyReference, OperationKind.FieldReference, OperationKind.Invocation);

    private static IOperation? Next(IOperation? operation) => operation switch
    {
        IPropertyReferenceOperation { Property.IsIndexer: false } property => property.Instance,
        IFieldReferenceOperation field => field.Instance,
        IInvocationOperation { TargetMethod.IsExtensionMethod: false, TargetMethod.ReducedFrom: null } call => call.Instance,
        _ => null,
    };
}
