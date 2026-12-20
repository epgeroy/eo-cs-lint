# Agent feedback contract v1.1

Invoke the installed `eo-lint` tool or built DLL. JSON is the default. Parse stdout
as one object and inspect `status`/`exitCode` before interpreting the findings.
`eo-lint rules` is a separate catalog response with `schemaVersion` and `rules`.

An analysis response contains:

- `schemaVersion`: `"1.1"`
- `status`: `"clean"`, `"findings"`, or `"failed"`
- `exitCode`: `0`, `1`, or `2` (also returned by the process)
- `summary`: finding, error, and warning counts
- `diagnostics`: EO findings, deterministically sorted
- `errors`: invocation/workspace/compiler/analyzer failures
- `complete`, `coverage`: completion and the workspace, reporting scope, files
  and project/framework targets evaluated. Coverage may be null on failure.
- `session`, `pass`, `recordedAt`, `comparison`, `apiCompatibility`: optional
  [iterative analysis](scoped-analysis.md) metadata. Pass zero is the baseline.

Each finding includes:

| Field | Meaning |
|---|---|
| `project` | Project file path, useful for shared files and multiple targets |
| `framework`, `symbol`, `containingType` | Target and Roslyn semantic context when available |
| `fingerprint`, `state`, `locationChanged` | Versioned occurrence identity and comparison evidence |
| `visibility`, `contractRisk`, `compatibility` | Accessibility, manual review hints and limited consumer evidence |
| `id`, `rule` | Stable Roslyn ID and kebab-case name |
| `category` | `structural` (observable structure), `behavioral` (responsibility or decision), or `philosophical` (design preference) |
| `severity` | `info`, `warning`, or `error`; hidden/suppressed results are omitted |
| `message` | Human-readable evidence + suggested action + reference |
| `location` | Physical path, 1-based start/end line and column, UTF-16 offset/length |
| `evidence` | What the analyzer actually observed, including relevant counts/names |
| `rationale` | Why the design rule exists |
| `suggestedAction` | Concrete next refactoring step and important tradeoffs |
| `helpUri` | Refactoring.Guru or Elegant Objects reference |
| `confidence` | `high` for a direct match, `heuristic` for review candidates such as Feature Envy or repeated domain decisions |
| `fixKind` | `manual` (no automatic edit is supplied) |
| `example` | Original illustrative C# `before` and `after` snippets |
| `analysisKind` | `source` for Roslyn checks, `history` for optional Git analysis |
| `relatedLocations` | Other physical source spans supporting a finding, such as duplicate bodies or recurring parameter groups |

End positions are exclusive. Paths use `/` separators. Offsets are Roslyn UTF-16
text offsets, **not bytes**. `location` can be null for non-source diagnostics.
Source spans address physical files rather than `#line`-mapped names.

`high` describes confidence in the syntactic/semantic rule match, not certainty
that its design recommendation suits the application. Examples are local sketches,
not complete programs or guaranteed substitutions. Apply the intent to the actual
domain and verify behavior.

For agent loops:

1. If exit code is 2, resolve `errors` and rerun before trusting completeness.
2. Group findings by source location and ownership; one refactoring can address
   overlapping rules.
3. Use `evidence` to locate the responsibility and `suggestedAction` to plan changes.
4. Read relevant tests/contracts, then apply the smallest behavior-preserving change.
5. Build, test, and rerun. Use justified suppressions for deliberate exceptions.

Roslyn diagnostic properties preserve the same guidance as string-valued fields:
`ruleName`, `category`, `evidence`, `rationale`, `suggestedAction`, `helpUri`, `exampleBefore`,
`exampleAfter`, `confidence`, `analysisKind`, and `fixKind`. Related spans use
Roslyn `Diagnostic.AdditionalLocations`. This allows other Roslyn hosts to expose
agent-friendly feedback without using this CLI.

## Error example

```json
{
  "schemaVersion": "1.1",
  "status": "failed",
  "exitCode": 2,
  "summary": { "findings": 0, "errors": 1, "warnings": 0 },
  "diagnostics": [],
  "errors": [{
    "code": "input-not-found",
    "message": "Input does not exist: /work/Missing.csproj",
    "project": null,
    "location": null
  }]
}
```
