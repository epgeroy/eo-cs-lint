using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

/// <summary>A deliberately opt-in, receiver-aware heuristic, not a proof of poor design.</summary>
public sealed class FeatureEnvyRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0018", "feature-envy", "Keep behavior close to its data",
        "A calculation or decision built around another object's data can force consumers to change when its representation changes.",
        "Consider Move Method to the named collaborator, or Extract Method for the envious fragment. Keep deliberate Strategy/Visitor separation when it serves the design.",
        "https://refactoring.guru/smells/feature-envy",
        "decimal Total(Order order) => order.UnitPrice * order.Quantity * (1 - order.Discount);",
        "// In Order:\npublic decimal Total() => unitPrice * quantity * (1 - discount);\n// Caller:\norder.Total();",
        enabledByDefault: false, category: "behavioral");

    public void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var method = (MethodDeclarationSyntax)c.Node;
        var symbol = c.SemanticModel.GetDeclaredSymbol(method, c.CancellationToken);
        if (symbol == null || RuleHelpers.IsTest(symbol))
            return;
        var body = (SyntaxNode?)method.Body ?? method.ExpressionBody?.Expression;
        if (body == null || c.SemanticModel.GetOperation(body, c.CancellationToken) is not { } operation)
            return;
        var reads = new DataReads(symbol.ContainingType);
        reads.Visit(operation);
        var minimum = RuleHelpers.Limit(c.Options, method.SyntaxTree, "eo_feature_envy_min_members", 3);
        var candidate = reads.Foreign
            .Where(pair => pair.Value.Count >= minimum && pair.Value.Count > reads.Own.Count)
            .OrderByDescending(pair => pair.Value.Count)
            .ThenBy(pair => pair.Key.Name, System.StringComparer.Ordinal)
            .FirstOrDefault();
        if (candidate.Key != null)
        {
            var names = string.Join(", ", candidate.Value.Select(member => member.Name).OrderBy(name => name, System.StringComparer.Ordinal));
            c.ReportDiagnostic(Definition.Report(method.Identifier.GetLocation(),
                $"Method '{symbol.Name}' uses {candidate.Value.Count} distinct data members in decisions or calculations from '{candidate.Key.Name}' ({names}) and {reads.Own.Count} from this object.",
                "heuristic"));
        }
    }, SyntaxKind.MethodDeclaration);

    private sealed class DataReads(INamedTypeSymbol owner) : OperationWalker
    {
        internal HashSet<ISymbol> Own { get; } = new(SymbolEqualityComparer.Default);
        internal Dictionary<ISymbol, HashSet<ISymbol>> Foreign { get; } = new(SymbolEqualityComparer.Default);

        public override void VisitLocalFunction(ILocalFunctionOperation operation) { }
        public override void VisitAnonymousFunction(IAnonymousFunctionOperation operation) { }
        public override void VisitNameOf(INameOfOperation operation) { }

        public override void VisitLocalReference(ILocalReferenceOperation operation)
        {
            if (!operation.IsDeclaration)
                ForeignRead(operation);
        }

        public override void VisitFieldReference(IFieldReferenceOperation operation)
        {
            Add(operation, operation.Field, operation.Instance);
            base.VisitFieldReference(operation);
        }

        public override void VisitPropertyReference(IPropertyReferenceOperation operation)
        {
            Add(operation, operation.Property, operation.Instance);
            base.VisitPropertyReference(operation);
        }

        private void Add(IOperation operation, ISymbol member, IOperation? instance)
        {
            if (instance == null || member.IsStatic
                || operation.Parent is ISimpleAssignmentOperation assignment && assignment.Target == operation)
                return;
            while (instance is IConversionOperation conversion)
                instance = conversion.Operand;
            if (instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance })
            {
                Own.Add(member);
                return;
            }
            ForeignRead(operation);
        }

        private void ForeignRead(IOperation operation)
        {
            if (!UsedInBehavior(operation) || ValueOrigins.Member(operation) is not { } origin)
                return;
            var (receiver, member) = origin;
            // Only identifiable receivers of source-defined types are candidates.
            // This avoids conflating two parameters of the same type or flagging string.Length.
            if (member.ContainingType == null || !member.ContainingType.Locations.Any(location => location.IsInSource)
                || SymbolEqualityComparer.Default.Equals(member.ContainingType, owner))
                return;
            if (!Foreign.TryGetValue(receiver, out var members))
                Foreign[receiver] = members = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            members.Add(member);
        }

        private static bool UsedInBehavior(IOperation operation)
        {
            while (operation.Parent is IConversionOperation or IParenthesizedOperation)
                operation = operation.Parent;
            return operation.Parent switch
            {
                IBinaryOperation binary => binary.Type?.SpecialType != SpecialType.System_String,
                IUnaryOperation or IIsPatternOperation or ISwitchOperation or ISwitchExpressionOperation => true,
                IConditionalOperation conditional => conditional.Condition == operation,
                IWhileLoopOperation loop => loop.Condition == operation,
                _ => false,
            };
        }
    }
}
