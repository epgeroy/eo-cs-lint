using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

/// <summary>Follow single-write locals, including slots of a synthesized record Deconstruct.
/// Do not guess about control-flow joins, ref escapes or user-defined transformations.</summary>
internal sealed class ValueOrigins : OperationWalker
{
    private static readonly ConditionalWeakTable<IOperation, ValueOrigins> Bodies = new();
    private readonly Dictionary<ISymbol, (IOperation Value, ISymbol? Slot)> definitions = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol> invalid = new(SymbolEqualityComparer.Default);

    private ValueOrigins(IOperation root) => Visit(root);

    internal static (ISymbol Receiver, ISymbol Member)? Member(IOperation value)
    {
        var root = value;
        while (root.Parent != null)
            root = root.Parent;
        var origins = Bodies.GetValue(root, body => new ValueOrigins(body));
        var (source, slot) = origins.Resolve(value);
        if (slot == null)
        {
            if (source is not IMemberReferenceOperation { Instance: { } instance } reference
                || reference.Member is not (IFieldSymbol or IPropertySymbol))
                return null;
            slot = reference.Member;
            source = instance;
        }
        var (receiver, nested) = origins.Resolve(source);
        var symbol = (nested == null ? SmellFacts.Receiver(receiver) : null) ?? SmellFacts.Receiver(source);
        return symbol == null ? null : (symbol, slot);
    }

    private (IOperation Source, ISymbol? Slot) Resolve(IOperation value)
    {
        for (var depth = 0; depth < 32; depth++)
        {
            switch (value)
            {
                case IConversionOperation { OperatorMethod: null } conversion:
                    value = conversion.Operand;
                    break;
                case IParenthesizedOperation parentheses:
                    value = parentheses.Operand;
                    break;
                case ILocalReferenceOperation local when !invalid.Contains(local.Local)
                    && definitions.TryGetValue(local.Local, out var definition):
                    if (definition.Slot != null)
                        return definition;
                    value = definition.Value;
                    break;
                default:
                    return (value, null);
            }
        }
        return (value, null);
    }

    private void Define(ILocalSymbol local, IOperation value, ISymbol? slot = null)
    {
        if (local.RefKind != RefKind.None || definitions.ContainsKey(local))
            invalid.Add(local);
        else
            definitions.Add(local, (value, slot));
    }

    public override void VisitVariableDeclarator(IVariableDeclaratorOperation operation)
    {
        if (operation.Initializer is { } initializer)
            Define(operation.Symbol, initializer.Value);
        base.VisitVariableDeclarator(operation);
    }

    public override void VisitLocalReference(ILocalReferenceOperation operation)
    {
        if (operation.Parent is ISimpleAssignmentOperation assignment && assignment.Target == operation)
            Define(operation.Local, assignment.Value);
        else if (operation.Parent is IAssignmentOperation write && write.Target == operation
            || operation.Parent is IIncrementOrDecrementOperation
            || operation.Parent is IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }
            || operation.Syntax.Parent is RefExpressionSyntax)
            invalid.Add(operation.Local);
        base.VisitLocalReference(operation);
    }

    public override void VisitDeconstructionAssignment(IDeconstructionAssignmentOperation operation)
    {
        var method = operation.Syntax is AssignmentExpressionSyntax syntax
            ? operation.SemanticModel?.GetDeconstructionInfo(syntax).Method : null;
        var target = operation.Target is IDeclarationExpressionOperation declaration ? declaration.Expression : operation.Target;
        if (target is ITupleOperation tuple && method is { IsImplicitlyDeclared: true, ContainingType.IsRecord: true }
            && method.Parameters.Length == tuple.Elements.Length)
        {
            for (var i = 0; i < tuple.Elements.Length; i++)
            {
                var element = tuple.Elements[i];
                if (element is IDeclarationExpressionOperation item)
                    element = item.Expression;
                var property = method.ContainingType.GetMembers(method.Parameters[i].Name).OfType<IPropertySymbol>().FirstOrDefault();
                if (element is ILocalReferenceOperation local && property != null)
                    Define(local.Local, operation.Value, property);
                else
                    Invalidate(element);
            }
        }
        else
            Invalidate(target);
        base.VisitDeconstructionAssignment(operation);
    }

    private void Invalidate(IOperation target)
    {
        foreach (var local in target.DescendantsAndSelf().OfType<ILocalReferenceOperation>())
            invalid.Add(local.Local);
    }
}
