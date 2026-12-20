using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ElegantObjects.Cli;

/// <summary>Index explicit references to candidate types, once per compilation. Absence
/// of references here says nothing about callers outside the analyzed project.</summary>
internal sealed class ContractEvidenceIndex
{
    private readonly Dictionary<string, HashSet<string>> consumers = [];
    private readonly Dictionary<string, HashSet<string>> derived = [];

    internal ContractEvidenceIndex(Compilation compilation, IEnumerable<Finding> findings, CancellationToken token)
    {
        var owners = findings.Where(f => f.ContractRisk is "potential" or "low").Select(f => f.ContainingType)
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (owners.Count == 0)
            return;
        var names = compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, token).OfType<INamedTypeSymbol>()
            .Where(type => owners.Contains(type.ToDisplayString())).Select(type => type.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot(token).DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (!names.Contains(node.Identifier.ValueText))
                    continue;
                var symbol = model.GetSymbolInfo(node, token).Symbol;
                var type = symbol as INamedTypeSymbol ?? (symbol as IMethodSymbol)?.ContainingType;
                if (type == null || !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly))
                    continue;
                var key = type.OriginalDefinition.ToDisplayString();
                if (!owners.Contains(key) || node.FirstAncestorOrSelf<TypeDeclarationSyntax>() is not { } declaration ||
                    model.GetDeclaredSymbol(declaration, token) is not { } user ||
                    SymbolEqualityComparer.Default.Equals(user, type.OriginalDefinition))
                    continue;
                Add(consumers, key, user.ToDisplayString());
                if (SymbolEqualityComparer.Default.Equals(user.BaseType?.OriginalDefinition, type.OriginalDefinition))
                    Add(derived, key, user.ToDisplayString());
            }
        }
    }

    private static void Add(Dictionary<string, HashSet<string>> index, string key, string value)
    {
        if (!index.TryGetValue(key, out var set))
            index[key] = set = new HashSet<string>(StringComparer.Ordinal);
        set.Add(value);
    }

    internal Finding Enrich(Finding finding)
    {
        if (finding.ContainingType is not { } owner || finding.ContractRisk is not ("potential" or "low"))
            return finding;
        var action = finding.Id switch
        {
            "EO0005" => "seal-type",
            "EO0051" => "move-type-to-file",
            "EO0013" => "hide-state",
            "EO0023" => "change-parameters",
            _ => "manual-review",
        };
        var risk = finding.Id == "EO0051" ? "unlikely" : action == "manual-review" ? "unknown" : "potential";
        return finding with
        {
            Compatibility = new ContractEvidence(action, risk, risk, "current-compilation",
                consumers.GetValueOrDefault(owner)?.Order(StringComparer.Ordinal).ToArray() ?? [],
                derived.GetValueOrDefault(owner)?.Order(StringComparer.Ordinal).ToArray() ?? []),
        };
    }
}
