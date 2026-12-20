using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace ElegantObjects.Analyzers.Rules;

public sealed class AvoidUnnecessaryPartialTypesRule : IElegantObjectsRule
{
    public RuleDefinition Definition { get; } = new("EO0052", "avoid-unnecessary-partial-types", "Keep handwritten classes and records together",
        "Splitting a small type across files makes its behavior harder to follow. File boundaries do not separate responsibilities.",
        "Consolidate the declarations and remove partial unless a partial member requires it. For independent responsibilities, extract a collaborator instead.",
        "https://learn.microsoft.com/en-us/dotnet/csharp/programming-guide/classes-and-structs/partial-classes-and-methods",
        "// Account.cs\npartial class Account { }\n// Account.Id.cs\npartial class Account { private readonly int id; }",
        "// Account.cs\nclass Account { private readonly int id; }", category: "philosophical");

    public void Initialize(AnalysisContext context) => context.RegisterSymbolAction(Analyze, SymbolKind.NamedType);

    private void Analyze(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.IsImplicitlyDeclared || !(type.TypeKind == TypeKind.Class || type.IsRecord))
            return;

        var parts = type.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax(context.CancellationToken))
            .OfType<TypeDeclarationSyntax>()
            .Where(part => part.Modifiers.Any(SyntaxKind.PartialKeyword))
            .OrderBy(part => part.SyntaxTree.FilePath, StringComparer.Ordinal)
            .ThenBy(part => part.SpanStart).ToArray();
        if (parts.Length == 0 || parts.Any(part => IsGenerated(part.SyntaxTree, context)))
            return;
        // C# requires the containing type to be partial even when a partial member
        // is declared entirely in a single file (including optional partial methods).
        if (parts.Length == 1 && parts[0].Members.Any(member =>
            member is not BaseTypeDeclarationSyntax && member.Modifiers.Any(SyntaxKind.PartialKeyword)))
            return;

        var anchor = parts[0];
        var threshold = RuleHelpers.Limit(context.Options, anchor.SyntaxTree, "eo_partial_min_code_lines", 300);
        var trees = parts.Select(part => part.SyntaxTree).Distinct().ToArray();
        var fileCount = trees.Where(tree => tree.FilePath.Length > 0)
            .Select(tree => tree.FilePath).Distinct(StringComparer.Ordinal).Count()
            + trees.Count(tree => tree.FilePath.Length == 0);
        var crowded = trees.Select(tree => (CompilationUnitSyntax)tree.GetRoot(context.CancellationToken))
            .Where(file => RuleHelpers.TopLevelTypes(file).Skip(1).Any()).ToArray();
        var lines = CountCodeLines(parts, context.CancellationToken);
        if (fileCount > 1 && fileCount == parts.Length && crowded.Length == 0 && lines > threshold)
            return;

        var reasons = new List<string>();
        if (fileCount == 1)
            reasons.Add("it does not span multiple files");
        if (parts.Length > fileCount)
            reasons.Add("multiple partial declarations occupy the same file");
        if (crowded.Length != 0)
            reasons.Add($"the one-top-level-type rule is not met in {string.Join(", ", crowded.Select(file => file.SyntaxTree.FilePath))}");
        if (lines <= threshold)
            reasons.Add($"the combined size must exceed {threshold} code lines");
        context.ReportDiagnostic(Definition.Preference(context.Options, anchor.Identifier.GetLocation(),
            $"Partial type '{type.ToDisplayString()}' has {lines} code lines (handwritten files: {fileCount}; declarations: {parts.Length}); {string.Join("; ", reasons)}.",
            relatedLocations: parts.Skip(1).Select(part => part.Identifier.GetLocation())));
    }

    private static bool IsGenerated(SyntaxTree tree, SymbolAnalysisContext context)
    {
        var kind = context.Compilation.Options.SyntaxTreeOptionsProvider?.IsGenerated(tree, context.CancellationToken);
        if (kind is GeneratedKind.MarkedGenerated or GeneratedKind.NotGenerated)
            return kind == GeneratedKind.MarkedGenerated;
        return SmellFacts.Generated(tree, context.CancellationToken)
            || tree.FilePath.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)
            || tree.FilePath.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase);
    }

    // Count physical lines containing declaration tokens, once per file. Trivia
    // (including comments, directives and disabled code) never contributes.
    private static int CountCodeLines(TypeDeclarationSyntax[] parts, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var file in parts.GroupBy(part => part.SyntaxTree))
        {
            var text = file.Key.GetText(cancellationToken);
            var lines = new HashSet<int>();
            foreach (var token in file.SelectMany(part => part.DescendantTokens()))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (token.Span.IsEmpty)
                    continue;
                var start = text.Lines.IndexOf(token.SpanStart);
                var end = text.Lines.IndexOf(token.Span.End - 1);
                for (var index = start; index <= end; index++)
                {
                    if (lines.Contains(index))
                        continue;
                    var segment = text.Lines[index].Span.Intersection(token.Span);
                    if (segment.HasValue && HasContent(text, segment.Value))
                        lines.Add(index);
                }
            }
            count += lines.Count;
        }
        return count;
    }

    private static bool HasContent(SourceText text, TextSpan span)
    {
        for (var i = span.Start; i < span.End; i++)
            if (!char.IsWhiteSpace(text[i]))
                return true;
        return false;
    }
}
