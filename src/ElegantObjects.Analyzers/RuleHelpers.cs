using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers;

internal static class RuleHelpers
{
    internal static bool IsClass(INamedTypeSymbol type) =>
        type.TypeKind == TypeKind.Class && !type.IsImplicitlyDeclared;

    internal static Location Location(ISymbol symbol) =>
        symbol.Locations.Where(location => location.IsInSource)
            .OrderBy(location => location.SourceTree?.FilePath, StringComparer.Ordinal)
            .ThenBy(location => location.SourceSpan.Start).First();

    internal static bool IsContract(ISymbol symbol) => symbol switch
    {
        IMethodSymbol method => method.IsOverride || method.ExplicitInterfaceImplementations.Length != 0,
        IPropertySymbol property => property.IsOverride || property.ExplicitInterfaceImplementations.Length != 0,
        _ => false,
    };

    internal static bool HasPrefix(string name, string prefix) =>
        name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.Ordinal)
        && char.IsUpper(name[prefix.Length]);

    internal static int Limit(AnalyzerOptions options, SyntaxTree tree, string key, int fallback)
    {
        return options.AnalyzerConfigOptionsProvider.GetOptions(tree).TryGetValue(key, out var raw)
            && int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
                ? value : fallback;
    }

    internal static IEnumerable<ISymbol> State(INamedTypeSymbol type) =>
        type.GetMembers().Where(member => !member.IsStatic && !member.IsImplicitlyDeclared
            && (member is IFieldSymbol || member is IPropertySymbol));

    internal static IEnumerable<BaseTypeDeclarationSyntax> TopLevelTypes(CompilationUnitSyntax file) =>
        file.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .OfType<BaseTypeDeclarationSyntax>();

    // A C# primary parameter is not automatically a field. Count only parameters used
    // by instance members (including initializers), rather than constructor forwarding.
    internal static int StateCount(INamedTypeSymbol type, Compilation compilation,
        System.Threading.CancellationToken cancellationToken)
    {
        var count = State(type).Count();
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellationToken) is not ClassDeclarationSyntax { ParameterList: { } parameters } declaration)
                continue;
            var model = compilation.GetSemanticModel(declaration.SyntaxTree);
            foreach (var parameter in parameters.Parameters)
            {
                var symbol = model.GetDeclaredSymbol(parameter, cancellationToken);
                if (symbol == null)
                    continue;
                // Initializing a declared field/property does not create an extra state slot.
                var used = declaration.Members.OfType<MethodDeclarationSyntax>()
                    .Where(method => !method.Modifiers.Any(Microsoft.CodeAnalysis.CSharp.SyntaxKind.StaticKeyword))
                    .SelectMany(method => method.DescendantNodes().OfType<IdentifierNameSyntax>())
                    .Concat(declaration.Members.OfType<PropertyDeclarationSyntax>()
                        .Where(property => !property.Modifiers.Any(Microsoft.CodeAnalysis.CSharp.SyntaxKind.StaticKeyword))
                        .SelectMany(property => property.AccessorList?.DescendantNodes().OfType<IdentifierNameSyntax>()
                            ?? property.ExpressionBody?.DescendantNodes().OfType<IdentifierNameSyntax>()
                            ?? Enumerable.Empty<IdentifierNameSyntax>()))
                    .Any(identifier => SymbolEqualityComparer.Default.Equals(symbol,
                        model.GetSymbolInfo(identifier, cancellationToken).Symbol));
                if (used)
                    count++;
            }
        }
        return count;
    }

    internal static IEnumerable<SyntaxNode> ExecutedNodes(MethodDeclarationSyntax method) =>
        method.DescendantNodes(node => node is not LocalFunctionStatementSyntax
            && node is not AnonymousFunctionExpressionSyntax);

    internal static bool IsTest(IMethodSymbol method) => method.GetAttributes().Any(attribute =>
        IsAttribute(attribute.AttributeClass, "Xunit.FactAttribute", "Xunit.TheoryAttribute",
            "NUnit.Framework.TestAttribute", "NUnit.Framework.TestCaseAttribute",
            "NUnit.Framework.TestCaseSourceAttribute", "NUnit.Framework.TheoryAttribute",
            "Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute",
            "Microsoft.VisualStudio.TestTools.UnitTesting.DataTestMethodAttribute"));

    internal static bool IsAttribute(INamedTypeSymbol? type, params string[] names)
    {
        for (; type != null; type = type.BaseType)
            if (names.Contains(type.ToDisplayString(), StringComparer.Ordinal))
                return true;
        return false;
    }
}
