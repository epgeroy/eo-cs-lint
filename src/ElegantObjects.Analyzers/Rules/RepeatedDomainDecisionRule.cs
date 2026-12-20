using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class RepeatedDomainDecisionRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0053", "repeated-domain-decision",
        "Review a decision repeated across consumers",
        "Duplicated decisions can diverge when business rules change.",
        "Check whether the comparisons express the same business rule. If so, consolidate the decision on the data owner or in a dedicated policy; keep each consumer's response local.",
        "https://refactoring.guru/smells/duplicate-code",
        "if (result.TokenCount > remainingTokens) Reject();",
        "if (quota.ExceededBy(result)) Reject();", category: "behavioral");

    public void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        var enabled = start.Compilation.SyntaxTrees.Where(tree =>
            new AnalysisProfile(start.Options, tree).DetectDecisions
            && SmellFacts.Active(start.Compilation, start.Options, Definition, tree)).ToImmutableHashSet();
        if (enabled.Count == 0)
            return;
        var decisions = new ConcurrentBag<(ISymbol Member, string Operator, string Threshold, string ThresholdType,
            IMethodSymbol Consumer, Location Location)>();
        start.RegisterOperationAction(c =>
        {
            var binary = (IBinaryOperation)c.Operation;
            var op = binary.OperatorKind;
            (string Normal, string Reverse) comparison = op switch
            {
                BinaryOperatorKind.GreaterThan => (">", "<"),
                BinaryOperatorKind.GreaterThanOrEqual => (">=", "<="),
                BinaryOperatorKind.LessThan => ("<", ">"),
                BinaryOperatorKind.LessThanOrEqual => ("<=", ">="),
                BinaryOperatorKind.Equals when binary.LeftOperand.Type?.TypeKind == TypeKind.Enum => ("==", "=="),
                BinaryOperatorKind.NotEquals when binary.LeftOperand.Type?.TypeKind == TypeKind.Enum => ("!=", "!="),
                _ => default,
            };
            if (comparison.Normal == null || binary.OperatorMethod != null
                || c.ContainingSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } method
                || !enabled.Contains(binary.Syntax.SyntaxTree))
                return;
            var left = SmellFacts.Value(binary.LeftOperand);
            var right = SmellFacts.Value(binary.RightOperand);
            var first = ForeignMember(left, method);
            var member = first ?? ForeignMember(right, method);
            var limit = first == null ? left : right;
            if (member == null || limit.Type == null || Threshold(limit) is not { } threshold
                || RuleHelpers.IsTest(method)
                || binary.Syntax.Ancestors().Any(parent => parent is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                return;
            decisions.Add((member, first == null ? comparison.Reverse : comparison.Normal, threshold,
                limit.Type.ToDisplayString(), method, binary.Syntax.GetLocation()));
        }, OperationKind.Binary);

        start.RegisterCompilationEndAction(c =>
        {
            foreach (var owner in decisions.GroupBy(d => d.Member, SymbolEqualityComparer.Default))
            foreach (var group in owner.GroupBy(d => (d.Operator, d.Threshold, d.ThresholdType)))
            {
                c.CancellationToken.ThrowIfCancellationRequested();
                var sites = SmellFacts.Ordered(group, d => d.Location)
                    .GroupBy(d => d.Consumer, SymbolEqualityComparer.Default).Select(g => g.First()).ToArray();
                var first = sites[0];
                var minimum = RuleHelpers.Limit(c.Options, first.Location.SourceTree!, "eo_repeated_decision_min_occurrences", 3);
                if (sites.Length < 2 || sites.Length < minimum)
                    continue;
                var diagnostic = Definition.Report(first.Location,
                    $"The comparison '{first.Member.ToDisplayString()} {first.Operator} {first.Threshold}' occurs in {sites.Length} distinct consumer methods.",
                    "heuristic", sites.Skip(1).Select(site => site.Location),
                    identity: string.Join("|", first.Member.GetDocumentationCommentId(), first.Operator, first.ThresholdType, first.Threshold));
                c.ReportDiagnostic(diagnostic);
            }
        });
    });

    private static ISymbol? ForeignMember(IOperation operand, IMethodSymbol method)
    {
        if (operand is not (IMemberReferenceOperation or ILocalReferenceOperation)
            || ValueOrigins.Member(operand) is not { } reference
            || reference.Member is IPropertySymbol { IsIndexer: true }
            || SymbolEqualityComparer.Default.Equals(reference.Member.ContainingType, method.ContainingType)
            || !reference.Member.ContainingType.Locations.Any(location => location.IsInSource))
            return null;
        return reference.Member;
    }

    private static string? Threshold(IOperation operand) => operand switch
    {
        IFieldReferenceOperation { Field.IsConst: true } constant => constant.Field.ToDisplayString(),
        { ConstantValue: { HasValue: true, Value: { } value } } => System.Convert.ToString(value, CultureInfo.InvariantCulture),
        ILocalReferenceOperation local => local.Local.Name,
        IParameterReferenceOperation parameter => parameter.Parameter.Name,
        IMemberReferenceOperation { Instance: IInstanceReferenceOperation } member => member.Member.ToDisplayString(),
        _ => null,
    };
}
