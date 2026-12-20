using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class PrimitiveObsessionRule() : SmellRule("EO0022", "primitive-obsession", "Review repeated primitive representations",
    "Several same-typed primitive members validated in multiple operations can represent a missing domain concept.",
    "Consider a value object that owns the repeated validation. Keep unrelated primitive values separate.",
    "smells/primitive-obsession", "string street, city, postalCode; /* repeated validation */",
    "Address address; /* Address owns validation */")
{
    public override void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (!RuleHelpers.IsClass(type) || type.IsRecord)
            return;
        var location = RuleHelpers.Location(type);
        var minimum = RuleHelpers.Limit(c.Options, location.SourceTree!, "eo_primitive_min_members", 3);
        var members = RuleHelpers.State(type).Select(member => new
        {
            Symbol = member,
            Type = member is IFieldSymbol field ? field.Type : ((IPropertySymbol)member).Type,
        }).Where(member => SmellFacts.Primitive(member.Type));
        foreach (var group in members.GroupBy(member => member.Type, SymbolEqualityComparer.Default).Where(group => group.Count() >= minimum))
        {
            var symbols = group.Select(member => member.Symbol).ToArray();
            var validators = SmellFacts.Methods(type).Count(method => method.DeclaringSyntaxReferences.Any(reference =>
            {
                var syntax = reference.GetSyntax(c.CancellationToken);
                var model = c.Compilation.GetSemanticModel(syntax.SyntaxTree);
                return SmellFacts.Nodes(syntax).OfType<BinaryExpressionSyntax>()
                    .Where(binary => binary.OperatorToken.Text is "==" or "!=" or "<" or ">" or "<=" or ">=")
                    .SelectMany(binary => binary.DescendantNodes().OfType<IdentifierNameSyntax>())
                    .Any(name => symbols.Contains(model.GetSymbolInfo(name, c.CancellationToken).Symbol, SymbolEqualityComparer.Default));
            }));
            if (validators >= 2)
                c.ReportDiagnostic(Definition.Preference(c.Options, location,
                    $"'{type.Name}' has {symbols.Length} '{group.Key!.ToDisplayString()}' state members ({string.Join(", ", symbols.Select(s => s.Name))}) referenced in comparisons by {validators} methods.",
                    "heuristic", symbols.Select(RuleHelpers.Location)));
        }
    }, SymbolKind.NamedType);
}
