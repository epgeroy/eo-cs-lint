using System.Collections.Immutable;

namespace ElegantObjects.Analyzers;

/// <summary>CLI-only rules. Their evidence requires Git history, not a compiler callback.</summary>
public static class HistoryRuleCatalog
{
    public static RuleDefinition DivergentChange { get; } = new("EO0029", "divergent-change", "Review independent change neighborhoods",
        "A file repeatedly changing with separate, non-overlapping collaborator groups can be carrying multiple responsibilities.",
        "Review the cited commits and collaborator groups; consider Extract Class when they represent distinct reasons to change. File-level co-change does not prove design intent.",
        "https://refactoring.guru/smells/divergent-change",
        "class Account { /* reporting and payment changes occur independently */ }",
        "sealed class Account { /* collaborate with Statement and Payment */ }",
        enabledByDefault: false, analysisKind: "history");

    public static RuleDefinition ShotgunSurgery { get; } = new("EO0031", "shotgun-surgery", "Review repeated broad small edits",
        "Repeated small edits spread across a stable set of files can indicate scattered responsibility.",
        "Review the cited commits for one conceptual change; consider Move Method or Move Field to centralize it. Exclude coordinated migrations and mechanical edits from design conclusions.",
        "https://refactoring.guru/smells/shotgun-surgery",
        "// One validation policy edited in several classes repeatedly.",
        "// Encapsulate that validation policy behind one domain operation.",
        enabledByDefault: false, analysisKind: "history");

    public static ImmutableArray<RuleDefinition> Definitions { get; } =
        ImmutableArray.Create(DivergentChange, ShotgunSurgery);
}
