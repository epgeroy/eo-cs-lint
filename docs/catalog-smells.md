# Catalog smell coverage

The [Refactoring.Guru catalog](https://refactoring.guru/refactoring/catalog) lists
**23 named code smells**. This implementation provides an initial detector for each,
plus the refactoring-derived candidates discussed below. Detection is intentionally
bounded: a match is evidence for a design review, not proof of inappropriate design.

All 21 source-based catalog smells and the additional source detectors run by
default. Divergent Change and Shotgun Surgery require [Git history](#git-history-detectors).
Thresholds use positive integers; invalid/zero/negative values fall back to defaults.
Existing EO0001–EO0019 behavior is documented in [rules.md](rules.md).

## Profile severities

Strict reports all source matches as warnings. Pragmatic keeps the following
review candidates visible as information, which does not fail the CLI:

| Area | Informational in pragmatic |
|---|---|
| Bloaters | EO0022 Primitive Obsession |
| Object-orientation abusers | EO0025 Alternative Classes, EO0028 Temporary Field |
| Change preventers | EO0030 Parallel Inheritance Hierarchies |
| Dispensables | EO0032 Commented-out Code, EO0036 Lazy Class, EO0037 Speculative Generality |
| Couplers | EO0039 Incomplete Library Class, EO0041 Middle Man |
| Refactoring candidates | EO0045 Control Flags, EO0047 Multi-purpose Variables, EO0048 Magic Numbers, EO0050 Preserve Whole Object |

All other **source detectors listed below** warn in both profiles when they
match, including EO0018 Feature Envy and EO0034 Data Class. Pragmatic mode
still exempts immutable data contracts. For grouped findings the primary
location determines the profile. Confidence describes the evidence independently
of severity.

Explicit Roslyn settings override these levels. For example, use
`dotnet_diagnostic.EO0048.severity = warning` to escalate magic numbers, or
`dotnet_diagnostic.EO0048.severity = none` to disable that rule. The optional
[`config/catalog-review.editorconfig`](../config/catalog-review.editorconfig)
sets all listed diagnostics to warnings.

## Source detectors

| ID | Candidate | Initial detection contract |
|---|---|---|
| EO0020 | Long Method | More than `eo_max_statements` (30) non-block statements in a method, constructor, local function, or get/set accessor. Nested local functions/lambda bodies are excluded from the enclosing count. Expression complexity remains EO0019's responsibility. |
| EO0021 | Large Class | More than `eo_max_class_members` (20) declared instance fields/properties plus ordinary methods, across partial declarations. Inherited/synthesized members are excluded. |
| EO0022 | Primitive Obsession | A non-record class has at least `eo_primitive_min_members` (3) same-typed primitive/enum state members and at least two methods compare members of that group. Does not infer domain meaning from names alone. |
| EO0023 | Long Parameter List | More than `eo_max_parameters` (4) parameters on an ordinary method or constructor. Overrides and explicit/implicit interface implementations are exempt; interface declarations themselves are checked. Counts optional/params/extension receiver parameters as declared parameters. |
| EO0024 | Data Clumps | The same ordered adjacent group of `eo_data_clump_size` (3) parameter names, types, and ref kinds occurs in at least `eo_data_clump_occurrences` (3) method/constructor declarations. Contract implementations are excluded. One finding per exact group, with related declarations. |
| EO0025 | Alternative Classes with Different Interfaces | Two classes without implemented interfaces expose at least two public methods with matching return/parameter types and token-identical bodies but different method-name sets. This is a structural candidate, not semantic equivalence. |
| EO0026 | Refused Bequest | An override has an empty body or unconditionally throws `NotSupportedException` / `NotImplementedException`. The base declaration is attached when in the same compilation. Optional hooks can be deliberate. |
| EO0027 | Switch Statements | Two or more switches repeat the same string/enum selector and at least three labels. Field/property selectors use symbol display identities; parameters use type and name. Statement and expression switches are compared within their own syntax form. |
| EO0028 | Temporary Field | A private mutable nullable field has reads and assignments, with all references in one ordinary method. Suggests reviewing operation-local state, but cannot prove absence of intentional cross-call persistence. |
| EO0030 | Parallel Inheritance Hierarchies | Two source base classes each have at least three direct subclasses with identical prefix sets and base-name suffixes, e.g. `PdfDocument` / `PdfRenderer`. A naming-based structural heuristic, not proof they must evolve together. |
| EO0032 | Comments | Detects a single line/block comment whose contents parse as executable C# statements. XML docs and TODO-prefixed comments are excluded. Purposeful examples can be suppressed. General comment quality requires contextual judgment. |
| EO0033 | Duplicate Code | Token-identical method bodies, ignoring trivia, containing at least `eo_duplicate_min_statements` (5) statements. One finding per group, including other method locations. Does not normalize renamed identifiers or claim identical symbol bindings. |
| EO0034 | Data Class | A data container exposes at least two public stored members without ordinary instance behavior. Includes mutable records. Exempts value objects and, in pragmatic mode, immutable contracts and required framework members. |
| EO0035 | Dead Code | An unattributed private ordinary method has no resolved name/method-group references in analyzed source. Excludes entry points, partial methods, overrides, and interface contracts. `nameof` references count. Reflection/dynamic/generated callers require review. Complements or overlaps IDE0051; does not duplicate compiler unreachable-code checks. |
| EO0036 | Lazy Class | A concrete, non-record class with no state, explicit constructor, attributes, interfaces, or non-object base has zero or one empty/literal-returning ordinary method. Stateful value objects are excluded. Marker classes can be deliberate. |
| EO0037 | Speculative Generality | An internal/private interface or abstract non-static class has no derived/implementing type in analyzed source. External friend assemblies, generated implementations, proxies, and future intentions are outside this analysis. |
| EO0018 | Feature Envy | Existing receiver-aware data-read heuristic; see [rules.md](rules.md#eo0018-feature-envy). |
| EO0038 | Inappropriate Intimacy | A source type accesses at least three distinct non-public members declared by another source type. Includes internal/protected/nested-private access; review legitimate friend/nested types. |
| EO0039 | Incomplete Library Class | At least three extension methods across at least two source classes adapt the same metadata-defined receiver type. A signal of scattered adaptations; cannot determine whether a library truly lacks an operation. |
| EO0040 | Message Chains | At least `eo_message_chain_length` (3) successive type-changing instance field/property/method accesses. Same-type fluent steps, extension-method boundaries (including LINQ), static accesses, and indexer boundaries stop traversal. |
| EO0041 | Middle Man | At least three public instance methods, of which at least 80% directly forward unchanged positional parameters to the same field/property collaborator. Additional calculations and changed arguments are excluded. Intentional adapters/proxies remain valid exceptions. |

## Additional refactoring-derived detectors

| ID | Candidate | Initial detection contract |
|---|---|---|
| EO0019 | Complex unnamed boolean chains | Existing named-predicate rule; see [rules.md](rules.md#eo0019-name-complex-conditions). |
| EO0042 | Deep nesting | More than `eo_max_nesting` (3) levels of if/loop/switch/catch/ternary nesting within a method, constructor, or local function. Else-if ladders do not add levels. One finding at the deepest point. |
| EO0043 | Repeated equivalent conditions | Token-identical pure leaf conditions in a connected logical chain or an if/else-if ladder. Purity accepts literals, locals, parameters, readonly fields, and built-in unary/binary conversions; calls and property getters are excluded. No interprocedural equivalence inference. |
| EO0044 | Duplicate conditional branches | Token-identical if/else, ternary, switch-statement or switch-expression bodies. Switch sections containing only `break` are excluded. Conditions can have effects and branch names can bind differently; feedback requires preserving both. |
| EO0045 | Control flags | A loop condition reads a boolean local that is assigned a literal inside the loop. Does not assume the flag has no use after the loop. |
| EO0046 | Reassigned parameters | Direct simple/compound assignment or increment/decrement to a by-value parameter. Ref/out parameters, object-member mutation, and deconstruction are outside this detector. A direct match has `confidence: "high"`. |
| EO0047 | Variables serving multiple purposes | An object/dynamic local is initialized/assigned values of at least two distinct non-null static types. Suggests separate meanings but permits intentional heterogeneous processing through suppression. Does not infer changing meanings for same-typed locals. |
| EO0048 | Magic numbers | Numeric literals other than 0, 1, -1 embedded in executable expressions. Direct named initializers, parameter defaults, attributes, and enum members are excluded. Numeric values inside initializer calculations are still checked. |
| EO0049 | Queries that mutate state | Non-void methods with Get/Find/Is/Has/Contains/Calculate/Count-shaped names directly assign/increment instance or own static state. Nested local functions/lambdas are excluded. Collection mutations and indirect effects are not inferred; deliberate caching may be justified. |
| EO0050 | Preserve Whole Object | A call to a source-defined method passes at least `eo_whole_object_min_members` (3) distinct fields/properties from the same identifiable local/parameter/this-member receiver. Follows simple locals and synthesized record deconstruction as in EO0018. No constructor-call analysis or recommendations to change external library contracts. |
| EO0053 | Repeated Domain Decision | Enabled by default. Repeated comparisons of the same foreign member in distinct consumer methods; see [decision matching](rules.md#eo0053-repeated-domain-decisions). |

## Git-history detectors

Run `eo-lint App.csproj --history-commits 100` to opt into both history checks.
The window accepts 1–1000 non-merge commits reachable from `HEAD`. Git is queried
read-only; the tool does not checkout, fetch, stage, or modify files.

Only modified C# paths present in the loaded project's ordinary documents are
considered. Added/deleted/renamed paths are not followed; generated documents are
excluded by filename/header. Source-generator output is not a history input.
For a solution, the scope includes its loaded C# projects; shared file paths are
deduplicated and attributed to the first project in ordinal order.

The pass excludes commits touching more than 30 C# files, binary diffs, and candidate
transactions where any analyzed file changed by more than 20 added+deleted lines.
These conservative bounds limit migration noise, but cannot eliminate mechanical
changes or reveal whether edits share business intent.

| ID | Candidate | Evidence |
|---|---|---|
| EO0029 | Divergent Change | One file participates in at least two disconnected co-change peer groups, each supported by at least three distinct commits. Peer groups are connected components of co-occurring files after removing the central file. Transactions include 2–10 analyzed files. Findings name the file, groups, commits, and related current-file locations. |
| EO0031 | Shotgun Surgery | The exact same set of at least five analyzed C# files receives small edits in at least three distinct commits. Findings include full commit IDs and related current-file locations. |

History findings use `analysisKind: "history"` and `confidence: "heuristic"`.
Explicit rule severities, category/global severities, and compiler diagnostic options
are read from project configuration. Without overrides the explicit CLI opt-in runs
them as warnings. The source anchor's configuration controls a finding; for Divergent
Change it must be the central file. Source-level `#pragma` and suppression attributes
do not apply to this external file-history pass; use `.editorconfig`.

History locations are current physical file positions (line 1), not historical
method spans. A missing Git executable, absent repository/HEAD, or failed history
read produces `history-analysis` in the report's errors and exit code 2.
Shallow repositories yield only their available history; absence of a match is not
evidence that the complete project history is free of change-coupling smells.

## Interpretation and extension

Every new source rule is a stateless `SmellRule` / `IElegantObjectsRule` implementation,
registered in `RuleCatalog`. Compilation-wide rules build isolated per-compilation
indexes only when configured as active. Catalog metadata for the two CLI-only rules
lives in `HistoryRuleCatalog`; `eo-lint rules` exposes both kinds.

Generated code is excluded by the Roslyn host. Measurements are per compilation:
cross-project clones, references, and parameter groups are not aggregated.
Per-type limits on partial classes use the first declaration's configuration.
Grouped findings are emitted at a deterministic source anchor, with additional
locations; severity/suppression at that anchor controls the whole finding.

Refactorings are manual suggestions with original C# sketches. The detector names
the evidence it actually observed and links to the corresponding catalog entry.
That distinction is especially important for inferred smells such as Primitive
Obsession, Speculative Generality, or Incomplete Library Class.
