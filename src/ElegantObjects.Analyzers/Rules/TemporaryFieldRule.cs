using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class TemporaryFieldRule() : SmellRule("EO0028", "temporary-field", "Review operation-local fields",
    "Mutable fields read and assigned by only one operation can unnecessarily extend temporary state lifetime.",
    "Consider a local variable or a method object. Verify cross-call persistence and escaping callbacks before moving state.",
    "smells/temporary-field", "string? scratch; void Run() { scratch = Read(); Use(scratch); }",
    "void Run() { var scratch = Read(); Use(scratch); }")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var field = (IFieldSymbol)c.Symbol;
        if (field.IsStatic || field.IsReadOnly || field.IsImplicitlyDeclared || field.DeclaredAccessibility != Accessibility.Private
            || field.NullableAnnotation != NullableAnnotation.Annotated)
            return;
        var uses = field.ContainingType.DeclaringSyntaxReferences.SelectMany(reference =>
        {
            var syntax = reference.GetSyntax(c.CancellationToken);
            var model = c.Compilation.GetSemanticModel(syntax.SyntaxTree);
            return syntax.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Where(name => SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name, c.CancellationToken).Symbol, field));
        }).ToArray();
        var methods = uses.Select(name => name.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()).Distinct().ToArray();
        var writes = uses.Count(name => name.Parent is AssignmentExpressionSyntax assignment && assignment.Left == name
            || name.Parent is MemberAccessExpressionSyntax access && access.Parent is AssignmentExpressionSyntax memberAssignment && memberAssignment.Left == access);
        if (methods.Length == 1 && methods[0] != null && writes > 0 && uses.Length > writes)
            c.ReportDiagnostic(Definition.Preference(c.Options, RuleHelpers.Location(field),
                $"Nullable field '{field.Name}' has {uses.Length} references, including {writes} assignments, all in '{methods[0]!.Identifier.ValueText}'.",
                "heuristic", new[] { methods[0]!.Identifier.GetLocation() }));
    }, SymbolKind.Field);
}
