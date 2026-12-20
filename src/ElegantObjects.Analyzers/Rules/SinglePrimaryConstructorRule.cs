using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class SinglePrimaryConstructorRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0015", "single-primary-constructor", "Use one initialization path",
        "Multiple constructors can spread initialization rules across several paths.",
        "Consolidate initialization in one instance constructor (a C# primary constructor or a conventional constructor).",
        "https://www.elegantobjects.org/",
        "Price() : this(0) { } Price(decimal value) { this.value = value; }",
        "Price(decimal value) { this.value = value; }", category: "philosophical");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(c =>
    {
        var type = (INamedTypeSymbol)c.Symbol;
        if (!RuleHelpers.IsClass(type) || type.IsStatic)
            return;
        var count = type.InstanceConstructors.Count(ctor => !ctor.IsImplicitlyDeclared);
        if (count > 1)
            c.ReportDiagnostic(Definition.Preference(c.Options, RuleHelpers.Location(type), $"Class '{type.Name}' declares {count} instance constructors; the limit is 1."));
    }, SymbolKind.NamedType);
}
