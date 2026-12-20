using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers.Rules;

public sealed class OneTypePerFileRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0051", "one-type-per-file", "Declare one top-level type per file",
        "Keeping each top-level type in its own file makes its declaration easy to find.",
        "Move the additional type to its own file, retaining its namespace and imports. Merge repeated partial declarations of the same type.",
        "https://learn.microsoft.com/en-us/visualstudio/ide/reference/move-type-to-matching-file",
        "// Invoice.cs\nclass Invoice { } record Line(decimal Amount);",
        "// Invoice.cs\nclass Invoice { }\n// Line.cs\nrecord Line(decimal Amount);", category: "philosophical");

    public void Initialize(AnalysisContext context) => context.RegisterSyntaxNodeAction(c =>
    {
        var types = RuleHelpers.TopLevelTypes((CompilationUnitSyntax)c.Node).ToArray();
        foreach (var extra in types.Skip(1))
        {
            var first = types[0].Identifier;
            c.ReportDiagnostic(Definition.Preference(c.Options, extra.Identifier.GetLocation(),
                $"This file contains {types.Length} top-level type declarations; '{extra.Identifier.ValueText}' follows '{first.ValueText}'.",
                relatedLocations: new[] { first.GetLocation() }));
        }
    }, SyntaxKind.CompilationUnit);
}
