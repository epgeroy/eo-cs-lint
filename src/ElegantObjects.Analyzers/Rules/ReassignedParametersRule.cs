using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class ReassignedParametersRule() : SmellRule("EO0046", "reassigned-parameters", "Keep input parameter meaning stable",
    "Overwriting a by-value input parameter makes its meaning change during the operation.",
    "Introduce a descriptive local for the transformed value or extract the transformation; retain ref/out parameters when mutation is the contract.",
    "remove-assignments-to-parameters", "amount = amount - discount; return amount;", "var discountedAmount = amount - discount; return discountedAmount;")
{
    public override void Initialize(AnalysisContext context) => context.RegisterOperationAction(c =>
    {
        var target = c.Operation switch
        {
            IAssignmentOperation assignment => assignment.Target,
            IIncrementOrDecrementOperation increment => increment.Target,
            _ => null,
        };
        if (target is IParameterReferenceOperation { Parameter.RefKind: RefKind.None } parameter)
            c.ReportDiagnostic(Definition.Report(target.Syntax.GetLocation(),
                $"By-value parameter '{parameter.Parameter.Name}' is reassigned.", "high"));
    }, OperationKind.SimpleAssignment, OperationKind.CompoundAssignment, OperationKind.Increment, OperationKind.Decrement);
}
