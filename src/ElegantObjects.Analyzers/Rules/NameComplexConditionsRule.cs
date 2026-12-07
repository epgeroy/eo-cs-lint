using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class NameComplexConditionsRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0019", "name-complex-conditions", "Express complex conditions through named predicates",
        "Long boolean chains mixing comparisons and pattern checks expose implementation details instead of the decision's intent.",
        "Extract inline checks into intention-revealing boolean values or predicate calls, preferably on the responsible object. Preserve grouping, evaluation order, short-circuiting, and out/pattern variable scope; do not eagerly evaluate guarded checks.",
        "https://refactoring.guru/decompose-conditional",
        "if (user.IsAuthenticated && discount.Length > 1 || user.SignUpDate > tenMonthsAgo) { ApplyOffer(); }",
        "if (user.IsAuthenticated && CanHaveDiscount(discount) || IsPremiumTier(user)) { ApplyOffer(); }");

    public void Initialize(AnalysisContext context) => context.RegisterOperationAction(c =>
    {
        if (!IsLogicalChain(c.Operation))
            return;

        // Parentheses and negation do not split a chain. Report its outermost
        // binary operation once, rather than reporting every nested && / ||.
        var parent = c.Operation.Parent;
        while (parent != null && IsTransparent(parent))
            parent = parent.Parent;
        if (parent != null && IsLogicalChain(parent))
            return;

        var minimum = RuleHelpers.Limit(c.Options, c.Operation.Syntax.SyntaxTree,
            "eo_named_predicates_min_conditions", 3);
        var pending = new Stack<IOperation>();
        var inline = new List<IOperation>();
        var count = 0;
        pending.Push(c.Operation);
        while (pending.Count != 0)
        {
            c.CancellationToken.ThrowIfCancellationRequested();
            var current = Unwrap(pending.Pop());
            if (IsLogicalChain(current))
            {
                var binary = (IBinaryOperation)current;
                pending.Push(binary.RightOperand);
                pending.Push(binary.LeftOperand);
            }
            else
            {
                count++;
                if (!IsNamedPredicate(current))
                    inline.Add(current);
            }
        }
        if (count < minimum || inline.Count == 0)
            return;

        var examples = string.Join("; ", inline.Take(3).Select(operation => $"'{operation.Syntax}'"));
        var remainder = inline.Count > 3 ? $"; and {inline.Count - 3} more" : "";
        c.ReportDiagnostic(Definition.Report(c.Operation.Syntax.GetLocation(),
            $"Boolean chain has {count} predicates (threshold: {minimum}); inline implementation checks ({inline.Count}): {examples}{remainder}."));
    }, OperationKind.Binary);

    private static bool IsLogicalChain(IOperation operation) =>
        operation is IBinaryOperation
        {
            OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr,
            OperatorMethod: null,
            Type.SpecialType: SpecialType.System_Boolean,
        };

    private static bool IsTransparent(IOperation operation) =>
        operation is IParenthesizedOperation
            or IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null, Type.SpecialType: SpecialType.System_Boolean };

    private static IOperation Unwrap(IOperation operation)
    {
        while (IsTransparent(operation))
            operation = operation is IParenthesizedOperation parentheses ? parentheses.Operand : ((IUnaryOperation)operation).Operand;
        return operation;
    }

    private static bool IsNamedPredicate(IOperation operation)
    {
        if (operation.Type?.SpecialType != SpecialType.System_Boolean)
            return false;
        // Awaiting a named predicate preserves its intent; its operand returns a
        // task rather than bool, so inspect the invocation after checking the await.
        if (operation is IAwaitOperation awaited)
            operation = Unwrap(awaited.Operation);
        return operation switch
        {
            ILocalReferenceOperation or IParameterReferenceOperation or IFieldReferenceOperation => true,
            IPropertyReferenceOperation property => !property.Property.IsIndexer,
            IInvocationOperation { Syntax: InvocationExpressionSyntax invocation } =>
                invocation.Expression is SimpleNameSyntax or MemberAccessExpressionSyntax or MemberBindingExpressionSyntax,
            _ => false,
        };
    }
}
