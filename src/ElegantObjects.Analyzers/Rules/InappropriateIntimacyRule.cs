using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ElegantObjects.Analyzers.Rules;

public sealed class InappropriateIntimacyRule() : SmellRule("EO0038", "inappropriate-intimacy", "Review access to collaborator internals",
    "Depending on several non-public members of another source type can expose its implementation across a boundary.",
    "Move the collaborating behavior or provide a cohesive public operation; review intentional nested types and framework inheritance.",
    "smells/inappropriate-intimacy", "peer.internalA + peer.internalB + peer.internalC",
    "peer.CalculateResult()")
{
    public override void Initialize(AnalysisContext context) => context.RegisterCompilationStartAction(start =>
    {
        if (!SmellFacts.Active(start.Compilation, start.Options, Definition))
            return;
        var accesses = new ConcurrentBag<(INamedTypeSymbol Owner, ISymbol Member, Location Location)>();
        start.RegisterOperationAction(c =>
        {
            ISymbol? member = c.Operation switch
            {
                IMemberReferenceOperation reference => reference.Member,
                IInvocationOperation invocation => invocation.TargetMethod,
                _ => null,
            };
            var owner = c.ContainingSymbol.ContainingType;
            if (member?.ContainingType == null || owner == null || member.DeclaredAccessibility == Accessibility.Public
                || SymbolEqualityComparer.Default.Equals(owner, member.ContainingType)
                || !member.Locations.Any(location => location.IsInSource))
                return;
            accesses.Add((owner, member, c.Operation.Syntax.GetLocation()));
        }, OperationKind.FieldReference, OperationKind.PropertyReference, OperationKind.Invocation);
        start.RegisterCompilationEndAction(c =>
        {
            foreach (var owner in accesses.GroupBy(item => item.Owner, SymbolEqualityComparer.Default))
            foreach (var target in owner.GroupBy(item => item.Member.ContainingType, SymbolEqualityComparer.Default))
            {
                var members = target.Select(item => item.Member).Distinct(SymbolEqualityComparer.Default).ToArray();
                if (members.Length < 3)
                    continue;
                var sites = SmellFacts.Ordered(target, item => item.Location).Select(item => item.Location).ToArray();
                c.ReportDiagnostic(Definition.Report(sites[0],
                    $"'{owner.Key!.Name}' accesses {members.Length} non-public members of '{target.Key!.Name}': {string.Join(", ", members.Select(member => member.Name).OrderBy(name => name, System.StringComparer.Ordinal))}.",
                    "heuristic", sites.Skip(1)));
            }
        });
    });
}
