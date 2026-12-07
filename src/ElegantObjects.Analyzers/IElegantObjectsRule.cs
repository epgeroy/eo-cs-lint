using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers;

/// <summary>Rules must be stateless: Roslyn can execute callbacks concurrently.</summary>
public interface IElegantObjectsRule
{
    RuleDefinition Definition { get; }
    void Initialize(AnalysisContext context);
}
