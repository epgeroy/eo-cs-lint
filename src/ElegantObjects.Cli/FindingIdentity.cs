using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ElegantObjects.Cli;

internal static class FindingIdentity
{
    internal static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    internal static Finding Describe(Finding finding, Compilation compilation, Diagnostic diagnostic, string framework,
        CancellationToken token)
    {
        var location = diagnostic.Location;
        if (location.SourceTree is not { } tree)
            return Identify(finding, framework, finding.Evidence);
        var model = compilation.GetSemanticModel(tree);
        var node = tree.GetRoot(token).FindNode(location.SourceSpan, getInnermostNodeForTie: true);
        var declaration = node.AncestorsAndSelf().FirstOrDefault(n => n is MemberDeclarationSyntax or ParameterSyntax
            or VariableDeclaratorSyntax or LocalFunctionStatementSyntax);
        var symbol = declaration == null ? null : model.GetDeclaredSymbol(declaration, token);
        if (symbol is ILocalSymbol)
            symbol = symbol.ContainingSymbol;
        if (symbol is IParameterSymbol parameter && declaration?.Parent?.Parent is RecordDeclarationSyntax)
            symbol = parameter.ContainingType.GetMembers(parameter.Name).OfType<IPropertySymbol>().FirstOrDefault() ?? symbol;
        symbol ??= model.GetEnclosingSymbol(location.SourceSpan.Start, token);
        var owner = symbol as INamedTypeSymbol ?? symbol?.ContainingType;
        var publicApi = Exposed(symbol);
        var anchor = symbol?.GetDocumentationCommentId() ?? symbol?.ToDisplayString() ?? finding.Location?.Path;
        // Declaration rules survive edits to a body and moves between files. For repeated sites
        // within one member distinguish expressions without incorporating trivia or offsets.
        var occurrence = node == declaration || node is MemberDeclarationSyntax or ParameterSyntax
            ? "" : string.Join("|", node.DescendantTokens().Select(t => $"{t.RawKind}:{t.Text}"));
        var key = diagnostic.Properties.TryGetValue("identity", out var identity) && identity != null
            ? identity : anchor + "\0" + occurrence;
        return Identify(finding with
        {
            Symbol = symbol?.ToDisplayString(),
            ContainingType = owner?.ToDisplayString(),
            Visibility = symbol?.DeclaredAccessibility.ToString().ToLowerInvariant(),
            ContractRisk = symbol == null ? "unknown" : finding.Id is "EO0051" or "EO0019" or "EO0018" or "EO0053" ? "low"
                : publicApi ? "potential" : "internal",
        }, framework, key);
    }

    private static bool Exposed(ISymbol? symbol)
    {
        if (symbol is IParameterSymbol)
            symbol = symbol.ContainingSymbol;
        for (; symbol != null; symbol = symbol.ContainingType)
            if (symbol.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
                return false;
        return true;
    }

    internal static Finding Identify(Finding finding, string framework, string key) => finding with
    {
        Framework = framework,
        Fingerprint = finding.Id + ":v1:" + Hash(string.Join('\0', finding.Project, framework, key)),
    };
}
