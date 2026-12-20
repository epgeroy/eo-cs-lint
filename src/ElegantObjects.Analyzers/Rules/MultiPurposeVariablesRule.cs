using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class MultiPurposeVariablesRule() : SmellRule("EO0047", "multi-purpose-variables", "Review locals assigned unrelated value types",
    "An object/dynamic local assigned different concrete types can be carrying unrelated responsibilities.",
    "Consider separate intention-revealing locals or an explicit domain union; retain intentional heterogeneous processing when justified.",
    "split-temporary-variable", "object value = 10; value = \"receipt\";", "int quantity = 10; string label = \"receipt\";")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var writes = new ConcurrentBag<(ILocalSymbol Local, ITypeSymbol Type, Location Location)>();
        start.RegisterOperationAction(c =>
        {
            ILocalSymbol? local;
            IOperation? value;
            if (c.Operation is IVariableDeclaratorOperation declaration)
            {
                local = declaration.Symbol;
                value = declaration.Initializer?.Value;
            }
            else if (c.Operation is ISimpleAssignmentOperation { Target: ILocalReferenceOperation reference } assignment)
            {
                local = reference.Local;
                value = assignment.Value;
            }
            else
                return;
            if (value == null || !(local.Type.SpecialType == SpecialType.System_Object || local.Type.TypeKind == TypeKind.Dynamic))
                return;
            value = SmellFacts.Value(value);
            if (value.Type is { } type && !(value.ConstantValue.HasValue && value.ConstantValue.Value == null))
                writes.Add((local, type, c.Operation.Syntax.GetLocation()));
        }, OperationKind.VariableDeclarator, OperationKind.SimpleAssignment);
        start.RegisterCompilationEndAction(c =>
        {
            foreach (var group in writes.GroupBy(write => write.Local, SymbolEqualityComparer.Default))
            {
                var types = group.Select(write => write.Type).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).ToArray();
                if (types.Length < 2)
                    continue;
                var items = SmellFacts.Ordered(group, item => item.Location).ToArray();
                c.ReportDiagnostic(Definition.Preference(c.Options, items[0].Location,
                    $"Local '{group.Key!.Name}' receives values of different static types: {string.Join(", ", types.Select(type => type.ToDisplayString()).OrderBy(name => name, System.StringComparer.Ordinal))}.",
                    "heuristic", items.Skip(1).Select(item => item.Location)));
            }
        });
    });
}
