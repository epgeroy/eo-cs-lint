# eo-cs-lint

An extensible **Roslyn** Elegant Objects C# linter inspired by the 17 rules in
[`eo-kt-lint`](https://github.com/Skufler/eo-kt-lint).
Includes a NuGet analyzer for IDE/build feedback and a .NET CLI for agents and CI.

The catalog contains **52 rules: 50 Roslyn rules and 2 optional Git-history checks**.
See the [full smell inventory and detection boundaries](docs/catalog-smells.md).

Every EO diagnostic has a stable ID, precise source span, observed evidence, rationale,
suggested action, an illustrative before/after example, and a relevant reference.
The CLI defaults to deterministic, versioned JSON. Refactoring suggestions require
human/agent judgment; examples are original C# sketches, not automatic patches.

## Quick start

Requires **.NET SDK 10** (Roslyn 5.0). The analyzer targets `netstandard2.0`, so analyzed
applications can target older frameworks, provided their compiler host supports Roslyn 5.0.

```sh
dotnet restore ElegantObjects.slnx
dotnet build ElegantObjects.slnx --no-restore
dotnet test ElegantObjects.slnx --no-build

# Restore your target first. Analyze a project or solution.
dotnet restore /path/to/App.csproj
dotnet run --no-build --project src/ElegantObjects.Cli -- /path/to/App.csproj
dotnet run --no-build --project src/ElegantObjects.Cli -- /path/to/App.csproj --format text

# Discover all rules and their guidance as JSON.
dotnet run --no-build --project src/ElegantObjects.Cli -- rules
```

For machine pipelines, invoke the built DLL or installed tool directly, so `dotnet run`
build/restore messages cannot contaminate stdout:

```sh
dotnet src/ElegantObjects.Cli/bin/Debug/net10.0/ElegantObjects.Cli.dll /path/to/App.csproj > feedback.json
```

Exit codes: **0** = no warning/error findings, **1** = lint findings, **2** =
invalid input, workspace loading, compilation, cancellation, or analyzer failure.
Informational findings do not fail the run. Errors are structured too; an incomplete
analysis never reports success. Compiler errors can coexist with partial lint findings.

### Try Feature Envy

```sh
dotnet restore examples/FeatureEnvy/FeatureEnvy.csproj
dotnet run --no-build --project src/ElegantObjects.Cli -- examples/FeatureEnvy/FeatureEnvy.csproj
# Expected: exit 1, one EO0018 finding.
```

[`Invoice.Total`](examples/FeatureEnvy/Invoice.cs) accesses three members of `order`.
The feedback suggests moving the calculation into `Order`, with a link to
[Feature Envy](https://refactoring.guru/smells/feature-envy). The rule is opt-in because
Strategy, Visitor, and similar designs can intentionally separate data and behavior.

## IDE/build integration and local packaging

```sh
dotnet pack ElegantObjects.slnx -c Release -o artifacts/packages
dotnet tool install ElegantObjects.Cli --version 0.3.1 \
  --add-source ./artifacts/packages --tool-path ./artifacts/tools
./artifacts/tools/eo-lint /path/to/App.csproj
```

Install the locally built analyzer into a consumer project:

```sh
dotnet add /path/to/App.csproj package ElegantObjects.Analyzers \
  --version 0.3.1 --source "$PWD/artifacts/packages"
```

Use `PrivateAssets="all"` on its `PackageReference` to keep analyzer tooling from
flowing transitively to consumers. The package places the assembly under
`analyzers/dotnet/cs`; Roslyn provides compiler dependencies at runtime.
Packages are built locally; this repository does not assume they have been published.

Compiler-native SARIF is also available:

```sh
dotnet build /path/to/App.csproj -p:ErrorLog=eo.sarif,version=2.1
```

## Publishing to NuGet.org

The existing `.github/workflows/ci.yml` supports manual publishing through
[NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing).
Configure a policy on NuGet.org with:

- Repository owner: `epgeroy`
- Repository: `eo-cs-lint`
- Workflow file: `ci.yml` (filename only)
- Environment: leave empty
- Scope: push new packages and package versions, matching `ElegantObjects.*`

Then open [GitHub Actions → dotnet](https://github.com/epgeroy/eo-cs-lint/actions/workflows/ci.yml),
select **Run workflow** on `main`, and enter the NuGet.org username that owns the
policy. Use the account's profile name, not its email address.

The workflow restores, runs the tests, builds both packages, and uploads their
artifacts. The publishing job exchanges GitHub's OIDC token for a short-lived
NuGet key and pushes those exact packages. Push/PR events perform the normal build;
the publish job runs on manual dispatch. API-key secrets are not needed for this flow.

The version comes from `Directory.Build.props` (currently `0.3.1`). Increment it
before publishing changed package contents. Reruns skip versions already uploaded,
which also allows retrying after only one of the two packages was published.

After NuGet validation and indexing complete, consumers can install with:

```sh
dotnet add MyApp.csproj package ElegantObjects.Analyzers --version 0.3.1
dotnet tool install --global ElegantObjects.Cli --version 0.3.1
```

## Rule configuration

Use normal Roslyn `.editorconfig` severity settings (`none`, `silent`, `suggestion`,
`warning`, `error`). EO0001–EO0017, EO0019, EO0051 and EO0052 default to warning: this is a strict EO profile,
including opinions such as avoiding private methods and public properties.
Tune the profile to your project's contracts.

```ini
[*.cs]
dotnet_diagnostic.EO0005.severity = error
dotnet_diagnostic.EO0014.severity = none
dotnet_diagnostic.EO0018.severity = warning
eo_max_fields = 4
eo_max_public_methods = 5
eo_feature_envy_min_members = 3
eo_named_predicates_min_conditions = 3
eo_partial_min_code_lines = 300

[**/*Tests.cs]
dotnet_diagnostic.EO0004.severity = none
```

Limits accept positive integers; invalid values fall back to defaults.
For partial types, class-wide limits use the first declaration by ordinal file path
and source offset. Members are counted across all parts.

Standard `#pragma warning disable` and `[SuppressMessage(..., Justification = "...")]`
work in both hosts. EO0016 checks reasons on suppression/skip **attributes**; it does
not police pragma comments or `.editorconfig` exclusions.

The CLI uses `MSBuildWorkspace` and your project's references, language version,
conditional compilation, and analyzer configuration. `.csproj` analyzes that project
(references are loaded for semantics); `.sln`/`.slnx` analyzes C# projects and skips
non-C# solution entries, such as JavaScript `.esproj` web apps. ASP.NET Core web
apps using `.csproj` are analyzed normally. A solution containing only non-C#
projects returns a clean report with zero findings.
Generated code is excluded by Roslyn's generated-code handling.
For multi-targeting, use `--framework net10.0` (or another declared target) and run once
per target; without this option the MSBuild design-time default is used.

## Rules

See [C# semantics and boundaries](docs/rules.md) for the precise adaptations.
Run `eo-lint rules` for the full machine-readable rule catalog and examples.

| ID | Kotlin-inspired rule | C# behavior |
|---|---|---|
| EO0001 | avoid-getters | Zero-argument `GetX` methods and explicit/expression-bodied getters |
| EO0002 | avoid-public-static-literals | Effectively public `const` fields |
| EO0003 | avoid-setters | `SetX` methods and explicit setter bodies |
| EO0004 | class-must-have-state | Classes must declare instance state |
| EO0005 | final-classes-only | Classes must be `sealed` |
| EO0006 | max-fields-per-class | At most 4 state members |
| EO0007 | no-extra-public-methods | At most 5 declared public methods |
| EO0008 | no-nullable-returns | Top-level nullable method/local-function return types |
| EO0009 | no-static-methods | No explicitly declared ordinary static methods |
| EO0010 | no-try-catch-in-tests | Use exception assertions in test methods |
| EO0011 | no-type-introspection | Runtime type patterns, `as`, reference downcasts/unboxing |
| EO0012 | prefer-immutable-objects | `readonly` fields, get-only or `init` properties |
| EO0013 | private-fields-required | Instance fields/properties must be private |
| EO0014 | public-methods-only | Extract non-public methods into collaborators |
| EO0015 | single-primary-constructor | At most one explicit instance constructor |
| EO0016 | skip-requires-reason | Explain suppressed diagnostics and skipped tests |
| EO0017 | test-must-assert | Recognized direct assertions in test methods |
| EO0018 | feature-envy | Opt-in semantic, receiver-aware data-access heuristic |
| EO0019 | name-complex-conditions | Chains of 3+ predicates must express inline checks through named boolean values/calls |
| EO0051 | one-type-per-file | Declare one top-level class, record, struct, interface, or enum per file |
| EO0052 | avoid-unnecessary-partial-types | Split handwritten classes/records only above 300 combined code lines, in separate one-type files |

### Intention-revealing conditions

EO0019 flags implementation details mixed into `&&` / `||` chains with **3 or more
predicates** (two operators). For example:

```csharp
// Reported: inline comparisons hide the decision's intent.
if (user.IsAuthenticated && discount.Length > 1 || user.SignUpDate > tenMonthsAgo)
{
    ApplyOffer();
}

// Accepted: names communicate the business decision.
if (user.IsAuthenticated && CanHaveDiscount(discount) || IsPremiumTier(user))
{
    ApplyOffer();
}
```

Named boolean locals, fields, properties, parameters, and predicate calls are
accepted, including negation. Parentheses preserve grouping but do not reset the
predicate count. A long chain containing even one remaining inline check is
reported once. Naming the enclosing method alone does not hide its complex body.

Use meaningful domain names when extracting checks, and preserve short-circuit
evaluation. In particular, `TryGetValue` and null/pattern guards must still protect
dependent checks; eagerly computing every condition into a local can change behavior.
See [Decompose Conditional](https://refactoring.guru/decompose-conditional) and the
[precise rule boundaries](docs/rules.md#eo0019-name-complex-conditions).

## Catalog smell review

The broader design-smell rules EO0020–EO0050 are **opt-in**. Enable individual
rules in `.editorconfig`, or merge the supplied
[catalog review profile](config/catalog-review.editorconfig) into your configuration.
The profile enables every catalog candidate, including Feature Envy, alongside the
existing EO defaults.

```ini
[*.cs]
dotnet_diagnostic.EO0023.severity = warning
dotnet_diagnostic.EO0033.severity = suggestion
dotnet_diagnostic.EO0040.severity = warning
eo_max_parameters = 4
eo_duplicate_min_statements = 5
eo_message_chain_length = 3
```

Compilation-wide checks operate within each project, with related source locations
in their feedback. They report review candidates with concrete measurements and
`confidence: "heuristic"`; parameter reassignment is a direct match.

For Divergent Change (EO0029) and Shotgun Surgery (EO0031), opt into read-only Git
analysis over a bounded window of non-merge commits:

```sh
eo-lint MyApp.csproj --history-commits 100
```

This explicitly enables both history checks, subject to `.editorconfig` severity
overrides. Git must be installed and the input must be inside a repository with
commits. Missing history produces a structured failure rather than a clean result.
History findings include commit IDs, related files, and `analysisKind: "history"`.
They analyze file-level co-change signals, not the intent of a change.

## Agent feedback

See [the feedback contract](docs/agent-feedback.md) and
[JSON Schema](docs/feedback.schema.json). All analysis output, including failures, is
one JSON object on stdout by default. Findings are sorted by project, path, offset,
and rule ID. No network calls are needed to obtain guidance at lint time.

## Adding a rule

1. Add a stateless `IElegantObjectsRule` in `src/ElegantObjects.Analyzers/Rules/`.
2. Give its `RuleDefinition` a new stable ID, kebab-case name, explanation, suggested
   action, relevant reference, and original before/after sketches.
3. Register syntax, symbol, or operation callbacks in `Initialize`. Use semantic
   symbols for type/identity questions. Emit `Definition.Report(location, evidence)`.
4. Add it to `RuleCatalog.Rules`. Both the analyzer and CLI discover it there.
5. Add positive, negative, and language-edge-case tests under `tests/ElegantObjects.Tests`.
6. Document scope/configuration and run `dotnet test ElegantObjects.slnx`.

Generated-code exclusion and concurrent execution are configured centrally.
`RuleDefinition` guarantees the same feedback fields for future rules, so the CLI
needs no rule-specific changes. See [architecture](docs/architecture.md).
