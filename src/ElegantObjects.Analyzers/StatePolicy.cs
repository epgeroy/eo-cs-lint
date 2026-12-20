using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers;

internal enum ObjectRole { ImmutableContract, MutableContainer, ValueObject, BehavioralObject, Service }

internal static class StatePolicy
{
    internal static bool AppliesTo(INamedTypeSymbol type) =>
        RuleHelpers.IsClass(type) || type is { TypeKind: TypeKind.Struct, IsImplicitlyDeclared: false, IsTupleType: false };

    internal static ObjectRole Classify(INamedTypeSymbol type)
    {
        var members = RuleHelpers.State(type).ToArray();
        var operations = type.GetMembers().OfType<IMethodSymbol>().Where(m =>
            !m.IsStatic && !m.IsImplicitlyDeclared && m.MethodKind == MethodKind.Ordinary).ToArray();
        var behavior = operations.Length != 0;
        var mutable = members.Any(member => Writable(member) || Stored(member) && MutableCollection(member));
        if (behavior && members.Any(m => m.DeclaredAccessibility == Accessibility.Private
            && MemberType(m).TypeKind == TypeKind.Interface))
            return ObjectRole.Service;
        bool Self(ITypeSymbol other) => SymbolEqualityComparer.Default.Equals(type, other);
        if (!mutable && (type.IsRecord || type.IsReadOnly
            || operations.Any(m => Self(m.ReturnType) && m.Parameters.Any(p => Self(p.Type)))
            || type.AllInterfaces.Any(i => i.OriginalDefinition.ToDisplayString() == "System.IEquatable<T>"
                && Self(i.TypeArguments[0]))))
            return ObjectRole.ValueObject;
        if (behavior)
            return ObjectRole.BehavioralObject;
        return mutable ? ObjectRole.MutableContainer : ObjectRole.ImmutableContract;
    }

    internal static bool Writable(ISymbol member) => member switch
    {
        IFieldSymbol field => !field.IsReadOnly && !field.IsConst,
        IPropertySymbol property => property.SetMethod is { IsInitOnly: false } || property.ReturnsByRef,
        _ => false,
    };

    // An expression-bodied query has no property storage. EO0001 separately
    // checks whether its implementation merely hands back another state slot.
    internal static bool Stored(ISymbol member) => member is IFieldSymbol
        || member is IPropertySymbol { SetMethod: not null } or IPropertySymbol { ReturnsByRef: true }
        || member.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() switch
        {
            ParameterSyntax => true,
            PropertyDeclarationSyntax { AccessorList.Accessors: var accessors } =>
                accessors.Any(a => a.Body == null && a.ExpressionBody == null),
            _ => false,
        });

    private static ITypeSymbol MemberType(ISymbol member) =>
        member is IFieldSymbol field ? field.Type : ((IPropertySymbol)member).Type;

    internal static bool ReturnsCollectionState(ISymbol member, Compilation compilation, CancellationToken token)
    {
        foreach (var reference in member.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(token) is not PropertyDeclarationSyntax property)
                continue;
            var getter = property.AccessorList?.Accessors.FirstOrDefault();
            var expression = property.ExpressionBody?.Expression ?? getter?.ExpressionBody?.Expression
                ?? (getter?.Body?.Statements.Count == 1 ? (getter.Body.Statements[0] as ReturnStatementSyntax)?.Expression : null);
            if (expression == null)
                continue;
            var value = compilation.GetSemanticModel(reference.SyntaxTree).GetOperation(expression, token);
            if (value is IFieldReferenceOperation or IPropertyReferenceOperation or IParameterReferenceOperation)
                return true;
        }
        return false;
    }

    internal static bool MutableCollection(ISymbol member)
    {
        var type = MemberType(member);
        if (type is IArrayTypeSymbol)
            return true;
        if (type is not INamedTypeSymbol named
            || named.ContainingNamespace?.ToDisplayString() is "System.Collections.Immutable" or "System.Collections.Frozen"
            || named.OriginalDefinition.ToDisplayString() is "System.Collections.ObjectModel.ReadOnlyCollection<T>"
                or "System.Collections.ObjectModel.ReadOnlyDictionary<TKey, TValue>")
            return false;
        return named.OriginalDefinition.ToDisplayString() is "System.Collections.Generic.Queue<T>"
            or "System.Collections.Generic.Stack<T>" || MutableInterface(named) || named.AllInterfaces.Any(MutableInterface);
    }

    private static bool MutableInterface(INamedTypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_ICollection_T
        || type.OriginalDefinition.ToDisplayString() is "System.Collections.IList" or "System.Collections.IDictionary";

    internal static bool RequiredRepresentation(ISymbol member)
    {
        if (RuleHelpers.IsContract(member) || member.GetAttributes().Any(attribute =>
            RuleHelpers.IsAttribute(attribute.AttributeClass, "System.Runtime.Serialization.DataMemberAttribute",
                "System.Text.Json.Serialization.JsonIncludeAttribute", "System.Text.Json.Serialization.JsonPropertyNameAttribute",
                "Newtonsoft.Json.JsonPropertyAttribute", "System.Xml.Serialization.XmlElementAttribute",
                "System.Xml.Serialization.XmlAttributeAttribute")))
            return true;
        var owner = member.ContainingType;
        return owner.AllInterfaces.Any(i => i.GetMembers(member.Name).Any(contract =>
            SymbolEqualityComparer.Default.Equals(owner.FindImplementationForInterfaceMember(contract), member)
            && (!Writable(member) || Writable(contract))));
    }

    // A converter attribute alone is not a reason to exempt every accessor.
    // Require the registered writer to use this particular representation.
    internal static bool UsedByJsonWriter(ISymbol member, Compilation compilation, CancellationToken token)
    {
        foreach (var attribute in member.ContainingType.GetAttributes())
        {
            if (!RuleHelpers.IsAttribute(attribute.AttributeClass, "System.Text.Json.Serialization.JsonConverterAttribute")
                || attribute.ConstructorArguments.Length != 1
                || attribute.ConstructorArguments[0].Value is not INamedTypeSymbol converter)
                continue;
            foreach (var writer in converter.GetMembers("Write").OfType<IMethodSymbol>().Where(m => m.IsOverride))
            foreach (var reference in writer.DeclaringSyntaxReferences)
            {
                if (!compilation.ContainsSyntaxTree(reference.SyntaxTree))
                    continue;
                var model = compilation.GetSemanticModel(reference.SyntaxTree);
                foreach (var name in reference.GetSyntax(token).DescendantNodes().OfType<SimpleNameSyntax>())
                    if (name.Identifier.ValueText == member.Name && SymbolEqualityComparer.Default.Equals(
                        model.GetSymbolInfo(name, token).Symbol, member))
                        return true;
            }
        }
        return false;
    }
}
