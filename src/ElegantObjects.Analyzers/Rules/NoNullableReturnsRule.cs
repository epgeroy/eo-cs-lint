using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class NoNullableReturnsRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0008", "no-nullable-returns", "Model absence explicitly",
        "Nullable return values shift absence handling onto every caller.",
        "Return a domain-specific empty object or an explicit result/option type; preserve the distinction between absence and failure.",
        "https://refactoring.guru/introduce-null-object",
        "Customer? Find(string id);", "CustomerLookup Find(string id);", category: "philosophical");

    public void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var returnType = c.Node switch
        {
            MethodDeclarationSyntax method => method.ReturnType,
            LocalFunctionStatementSyntax local => local.ReturnType,
            _ => null,
        };
        if (returnType == null)
            return;
        var type = c.SemanticModel.GetTypeInfo(returnType, c.CancellationToken).Type;
        if (returnType is NullableTypeSyntax || type is INamedTypeSymbol
            { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
            c.ReportDiagnostic(Definition.Preference(c.Options, returnType.GetLocation(), $"Return type '{returnType}' permits null."));
    }, SyntaxKind.MethodDeclaration, SyntaxKind.LocalFunctionStatement);
}
