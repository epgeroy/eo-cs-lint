# Scoped analysis and sessions

## Select a scope

Use a `.csproj`, `.sln` or `.slnx` as before, or specify directories and physical
`.cs` paths. File ranges are one-based and inclusive, e.g. `src/Shop.cs:10-25`.
Multiple paths form a union. Use `--workspace` to specify an owning project or
solution independently of the paths, especially for linked source:

```sh
eo-lint shared/Money.cs --workspace Store.slnx --format agent
eo-lint src/Stock/ src/Sales/ --workspace Store.slnx
eo-lint --workspace Store.slnx --symbol 'Store.Cart.Add(Store.Item)'
```

Without an explicit workspace the CLI searches upwards for a solution, stopping
at the repository root. Multiple solutions require a choice. Without a solution
it searches for projects under the Git root, nearest project directory or input
directory, skipping build outputs and symlinked subdirectories. Membership is
based on the documents loaded by MSBuild, not directory ancestry. Projects
omitted from the chosen solution are outside this analysis. For a project
workspace, referenced projects supply semantics but are not reporting targets.

The CLI runs EO rules on complete owning compilations. A primary **or related**
location in scope selects the finding once. Its original anchor may be outside
the scope. Symbol scopes use fully qualified C# display names, signatures or
documentation IDs. Overloads require disambiguation. Compiler, workspace and
analyzer errors are never hidden by a reporting filter. An empty or uncompiled
explicit source request fails with exit 2. Directories report compiled sources;
they do not assert that every file on disk belongs to a project.

`coverage.targets` lists analyzed project/target pairs and compiled and matched
non-generated file counts. `coverage.files` in full JSON lists unique physical
paths. The same linked file can have separate diagnostics in multiple targets.
Specify `--framework` for an individual declared target and repeat `--property
Name=Value` for additional MSBuild properties. `--restore` explicitly runs
`dotnet restore` on the workspace before loading it. `doctor` reports SDK/tool
availability; `doctor <scope>` also performs real workspace and compilation
checks, returning the same exit codes as lint. Restore an unavailable local
tool with `dotnet tool restore` before invoking it.

## Git scopes

Run from inside the repository. `--changed` selects working-tree C# files
different from HEAD, including staged and untracked sources; `--since REV`
uses that commit instead. `--staged` selects files changed in the index and
rejects selected files with unstaged edits. All three analyze the **working
tree**, including its dependencies and configuration. They select whole files,
not just changed lines or a separate index checkout. Deleted files are omitted.
An empty selection fails explicitly. Use a directory session for iterative
edits that change the set of selected Git paths.

## Establish and verify a baseline

```sh
eo-lint src/Sales/ --session sales --format agent
eo-lint plan --session sales
eo-lint explain EO0013
eo-lint show --session sales --rule EO0013 --symbol Order
eo-lint verify --session sales --format agent --incremental
eo-lint verify --session sales --preserve-public-api
eo-lint show --session sales --introduced
eo-lint progress --session sales
eo-lint summary --session sales --format summary
```

Start a session with a complete run (exit 0 or 1). `--save-baseline sales`
requires a new name; `--compare sales` runs a new comparison against an existing
baseline. `verify` reuses the initial scope and options. `--restore`,
`--incremental` and `--preserve-public-api` apply only to the invocation
requesting them. The report root defaults to `TestResults/eo-lint`; pass the
same `--report-dir` to each command to change it. The session directory contains:

- `session.json`: absolute inputs and analysis settings, including supplied
  MSBuild property values.
- `baseline.json` and `passes/001.json`, etc.: immutable snapshots containing
  `report`, out-of-scope findings from the analyzed targets, tool and analyzer
  builds, configuration and compilation input fingerprints, time and Git revision
  when available. Reports are written via temporary files and atomic rename.
- `api/`: metadata-only baseline assemblies. Failed initial attempts are saved
  under `failed/` and never establish a baseline.

`show`, `summary`, `progress`, `compare` and `plan --session NAME` read the latest
recorded result; `recordedAt` identifies its age. They do not verify the current
working tree. `show` filters the diagnostic list, retaining the original summary
and exit status. `plan <scope>` runs fresh analysis. JSON is the default;
`--format text` includes guidance, `summary` prints counts, `agent` groups
locations by rule, category, confidence and severity, and `sarif` exports
SARIF 2.1.0 analysis results. Agent location `target` indexes `coverage.targets`
(`-1` for history); file paths are relative to the invocation directory.

## Interpret a comparison

The baseline and current analysis must both be complete, with compatible
scope, workspace, analyzer, CLI, target and configuration fingerprints.
Use a new session after changing these. Source edits and moves within a
directory do not by themselves invalidate it. `--incremental` still loads
MSBuild and checks compiler diagnostics. It reuses only EO source diagnostics
for matching project/target input stamps, including generated sources,
configuration, referenced assembly hashes and transitive project inputs.
History analysis always reruns. A failed pass cannot become a reuse source.

Matching uses versioned rule/project/target/symbol fingerprints and normalized
syntax for individual sites. Repeated domain decisions supply a semantic key.
Matches consume occurrences individually. `moved` and `changed` are attributes
of remaining findings; `ambiguous` flags uncertain duplicate matches. A rename
or signature change can still appear as removal plus introduction.
`enteredScope` and `leftScope` distinguish crossing the reporting boundary from
fixes. `outOfScopeRegressions` counts new warnings/errors in the rest of the
analyzed compilations only. `potentiallyDisplaced` flags possible exchanges
between exposed state and same-named trivial accessors for review.

Baseline deltas and previous-complete-pass deltas are separate. Progress
(`clean`, `improving`, `regressed`, `stalled`, `oscillating`, `review-required`
or `incomplete`) is advisory. Only a fresh complete run with no warnings or
errors in the requested scope is clean. Informational observations can remain.

## Refactoring and public contracts

Plans group findings by method, type or layout operation. Review candidate units
against behavior and existing callers. Consumer evidence is limited to explicit
type references and direct inheritance in the current compilation. No matches
does not establish that an API is unused. A suggested file move assumes the same
declaration, namespace and compilation settings.

`verify --preserve-public-api` compares current metadata with the session
baseline using the .NET SDK's `ValidateAssembliesTask`, including parameter
names. Detected breaks and unavailable verification return exit 2. A successful
check means no break was detected by those checks, not a guarantee about
serialization, reflection, behavior or every source consumer. Run focused
behavioral tests separately. Report decisions requiring contract changes or
wider scope instead of suppressing findings or disguising dependencies.
