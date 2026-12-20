# Architecture

```text
IElegantObjectsRule + RuleDefinition
                 |
             RuleCatalog
                 |
       ElegantObjectsAnalyzer (Roslyn DiagnosticAnalyzer)
            /                         \
 IDE / compiler / NuGet       CLI: MSBuildWorkspace
                                      |
                       Scope resolution and compilation
                                      |
                       Semantic identity / API evidence
                                      |
                    Session comparison / plans / export
```

- **Analyzers** (`netstandard2.0`, Roslyn 5.0) contain all detection and guidance.
  They have no filesystem/network dependencies, register concurrent callbacks, and
  skip generated code centrally. Rule instances are immutable and shared safely.
- **CLI** (`net10.0`) locates the installed SDK with `Microsoft.Build.Locator` before
  loading MSBuild. It uses `Microsoft.CodeAnalysis.Workspaces.MSBuild`, rather than
  manually parsing files without references. It reports compiler/workspace failures
  separately from EO design findings.
- **Feedback** is projected from Roslyn `Diagnostic.Properties`, not rebuilt by
  a second set of CLI rules. Standard hosts also receive an actionable message and
  `HelpLinkUri`. The `rules` command exposes the same catalog without compiling a project.
- **Scoped analysis** uses `ScopeResolver` to discover workspaces and select
  projects. `LintRunner` retains whole-compilation evidence until reporting.
  `Session` stores snapshots; `Comparisons` matches occurrences across passes.
  `Output` projects full reports to grouped, text and SARIF views. See
  [scoped analysis](scoped-analysis.md).
- **Profiles** read file-scoped analyzer options in `AnalysisProfile`. `StatePolicy`
  shares symbol-based contract, behavior and mutability evidence. The diagnostic's
  `category` property describes the design concern; the Roslyn descriptor category
  remains `ElegantObjects` for existing severity configurations.
- **Catalog smells** add per-method/type and per-compilation analyses.
  Cross-file matches carry `Diagnostic.AdditionalLocations`, projected into JSON
  `relatedLocations`. See [detection boundaries](catalog-smells.md).
- **History analysis** is an optional, bounded, read-only Git pass in the CLI.
  `HistoryRuleCatalog` supplies shared metadata without advertising CLI-only rules
  as compiler diagnostics. It uses file-level change evidence and existing report
  serialization, with `analysisKind: "history"`.
- **Tests** compile snippets with Roslyn and verify diagnostics, scope boundaries,
  metadata, and false positives. Integration tests invoke the CLI against a restored
  real project/solution to check `.editorconfig`, suppression, and JSON failure behavior.

## Extension policy

Keep rule IDs stable; do not recycle them. Rule names use the Kotlin kebab-case names
where applicable. Prefer conservative semantic detection for new smells and mark
uncertain results as heuristic. Keep original examples short and label their scope
in the rule docs. References should match the proposed refactoring; the relationship
to Refactoring.Guru is explanatory, not a claim that it endorses the strict EO profile.

Each recommendation should identify the cost in the observed code and explain
how a change improves encapsulation, reduces coupling or consolidates behavior.
Test both a superficial rewrite and a meaningful improvement. For example, a
getter renamed to a noun still returns the same state; a domain decision does not.

The initial extension point is source-level registration in `RuleCatalog`.
Third-party binary plugin loading and automatic code fixes are not part of this release.
Refactorings involving ownership/API changes are emitted as manual suggestions.

Roslyn analyzer authoring rules RS1025/RS1026 are disabled only for delegated rule
files because the actual analyzer configures concurrency/generated-code behavior
once. Release-tracking rule RS2008 is disabled for this initial unpublished package.
Compiler warnings remain errors for the implementation.
