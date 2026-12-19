using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class PreserveWholeObjectRule() : SmellRule("EO0050", "preserve-whole-object", "Review arguments unpacked from one object",
    "Passing several data members of one object can spread its representation across a method boundary.",
    "Consider Preserve Whole Object or moving the operation into the owner; avoid coupling a focused callee to an unnecessarily broad object.",
    "preserve-whole-object", "Ship(address.Street, address.City, address.Zip);", "Ship(address);")
{
    public override void Initialize(AnalysisContext context) => context.RegisterOperationAction(c =>
    {
        var invocation = (IInvocationOperation)c.Operation;
        // Project references can expose source methods, but only local trees are valid diagnostic locations.
        if (!invocation.TargetMethod.Locations.Any(location => location.IsInSource))
            return;
        var members = invocation.Arguments.Select(argument => SmellFacts.Value(argument.Value))
            .OfType<IMemberReferenceOperation>()
            .Where(reference => reference.Member is IFieldSymbol or IPropertySymbol)
            .Select(reference => new { Reference = reference, Receiver = SmellFacts.Receiver(reference.Instance) })
            .Where(item => item.Receiver != null);
        var minimum = RuleHelpers.Limit(c.Options, c.Operation.Syntax.SyntaxTree, "eo_whole_object_min_members", 3);
        foreach (var group in members.GroupBy(item => item.Receiver!, SymbolEqualityComparer.Default))
        {
            var count = group.Select(item => item.Reference.Member).Distinct(SymbolEqualityComparer.Default).Count();
            if (count >= minimum)
                c.ReportDiagnostic(Definition.Report(invocation.Syntax.GetLocation(),
                    $"Call to '{invocation.TargetMethod.Name}' passes {count} distinct members of '{group.Key!.Name}' separately.",
                    "heuristic", invocation.TargetMethod.Locations.Where(location =>
                        location.SourceTree is { } tree && c.Compilation.ContainsSyntaxTree(tree))));
        }
    }, OperationKind.Invocation);
}
