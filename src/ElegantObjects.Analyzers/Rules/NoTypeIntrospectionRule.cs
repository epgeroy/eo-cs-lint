using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class NoTypeIntrospectionRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0011", "no-type-introspection", "Prefer polymorphism to runtime type branching",
        "Type checks and downcasts make callers depend on concrete implementations.",
        "Introduce behavior on an interface and dispatch through the object rather than inspecting its runtime type.",
        "https://refactoring.guru/replace-conditional-with-polymorphism",
        "if (shape is Circle circle) return circle.Radius * circle.Radius * Math.PI;",
        "return shape.Area();", category: "philosophical");

    public void Initialize(AnalysisContext context)
    {
        context.RegisterSyntaxNodeAction(c =>
        {
            if (c.Node is RecursivePatternSyntax { Type: null })
                return;
            c.ReportDiagnostic(Definition.Preference(c.Options, c.Node.GetLocation(), $"Expression '{c.Node}' inspects or casts a runtime type."));
        },
            SyntaxKind.IsExpression, SyntaxKind.AsExpression, SyntaxKind.DeclarationPattern, SyntaxKind.TypePattern,
            SyntaxKind.RecursivePattern);
        context.RegisterSyntaxNodeAction(c =>
        {
            var cast = (CastExpressionSyntax)c.Node;
            var targetType = c.SemanticModel.GetTypeInfo(cast.Type, c.CancellationToken).Type;
            if (targetType == null || targetType.TypeKind == TypeKind.Error)
                return;
            var conversion = c.SemanticModel.ClassifyConversion(cast.Expression, targetType);
            if (conversion.IsExplicit && (conversion.IsReference || conversion.IsUnboxing))
                c.ReportDiagnostic(Definition.Preference(c.Options, cast.GetLocation(), $"Cast '{cast}' depends on a runtime type."));
        }, SyntaxKind.CastExpression);
    }
}
