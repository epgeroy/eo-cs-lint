# C# rule semantics

The Kotlin project is the behavioral starting point, not a textual translation.
All EO findings are design guidance, rather than compiler correctness errors.
Rules may overlap intentionally: an explicit mutable public property can violate
getters, immutability, and private-state rules.

## Types and state

- Class-wide rules cover classes and record classes, not interfaces, structs, enums,
  or compiler-generated top-level `Program`. Static classes are exempt from state,
  sealing, and constructor rules, but their static methods still trigger EO0009.
- EO0004/EO0006 count declared instance fields and properties across partial types.
  Auto-property backing fields are not double-counted. Computed properties count as
  properties, matching the source rules. Inherited members are not counted.
- Class primary-constructor parameters used in an instance method or property body
  count as state. Merely accepting or forwarding a parameter does not. Parameters
  used only to initialize a declared field/property do not add a second state slot.
  This is a syntax/semantic approximation of capture, not compiler layout analysis.
- EO0012 checks declared fields/properties, not compiler-synthesized captured
  primary-constructor fields. `readonly` is shallow: mutations to referenced
  collections are outside this rule's scope. `init` is accepted.
- EO0005 requires C# `sealed`; unlike Kotlin, C# classes are inheritable by default.
  Abstract classes trigger the rule. Review inheritance and framework requirements
  before applying the suggested redesign.
- EO0007 counts declared ordinary public methods, including static methods and
  overrides, but not constructors, operators, accessors, or synthesized record APIs.
- EO0015 accepts one conventional constructor, one primary constructor, or an
  implicit parameterless constructor. Additional explicit instance constructors
  trigger it. Static constructors and synthesized record copy constructors do not.

## Members and expressions

- EO0001 matches `Get` followed by an uppercase character with zero parameters.
  Method overrides and explicit interface implementations are exempt.
  Explicit getter bodies and expression-bodied properties trigger it; automatic
  getters do not. Explicit accessors are checked even on overrides.
- EO0002 requires a public constant in an entirely public containing-type chain;
  an internal/private containing type prevents effective public exposure.
- EO0003 matches `Set` followed by an uppercase character and explicit `set`
  accessor bodies. Overrides/explicit interface method implementations are exempt.
  Auto-setters are handled by EO0012; `init` does not trigger EO0003.
- EO0008 checks the outer method/local-function return type (`T?` or `Nullable<T>`),
  not properties, nullable generic arguments (`Task<T?>`, `List<T?>`), inferred
  lambda returns, or nullable flow analysis.
- EO0009 includes explicit `Main`, extension methods, and static interface methods.
  Framework-required cases should use scoped configuration or justified suppression.
  Local functions, operators, accessors, and synthesized methods are excluded.
- EO0011 checks `is` type tests, declaration/type patterns (including switch
  patterns), typed recursive patterns, `as`, explicit reference downcasts, and
  unboxing. Null/constant/property-only patterns, numeric conversions, upcasts,
  `typeof`, and reflection APIs are outside its scope.
- EO0013 includes public properties even with private setters; overridden properties
  and explicit interface properties are exempt. Static state is excluded.
- EO0014 checks ordinary class methods, including implicit-private methods;
  overrides and explicit interface implementations are exempt. Its recommendation
  is to extract a responsibility, not make private implementation details public.
- Implicit interface implementations retain their ordinary checks; they may need
  a justified exception in a strict EO profile.

## Tests and reasons

Framework attributes are resolved semantically (aliases and derived attributes
work). Recognized test attributes:

- xUnit: `Fact`, `Theory`
- NUnit: `Test`, `TestCase`, `TestCaseSource`, `Theory`
- MSTest: `TestMethod`, `DataTestMethod`

EO0010 checks `try` with `catch` inside these methods, excluding nested local
functions/lambdas; `try/finally` is allowed.

EO0017 recognizes calls on xUnit/NUnit/MSTest assertion classes, Shouldly `Should*`
methods, and FluentAssertions namespace calls other than `Should`/`Because`.
It deliberately does not infer assertions inside helpers, local functions, or
lambdas. Invoking `Assert.Throws(...)` itself is an assertion. This is a direct-call
heuristic: it does not prove reachability, execution, or that async assertions are
awaited. Use justified suppression for framework extensions/custom assertion helpers.

EO0016 requires non-blank compile-time strings for:

- `SuppressMessage` / `UnconditionalSuppressMessage`: `Justification`
- xUnit `Fact` / `Theory`: `Skip`, when provided
- NUnit `Ignore`: constructor reason; `Test` / `TestCase` / `TestCaseSource`: `Ignore`
- MSTest `Ignore`: constructor reason

Conditional skip semantics and additional test frameworks can be added as rules evolve.

## EO0018: Feature Envy

Disabled by default. Enable via `dotnet_diagnostic.EO0018.severity = warning`.

For each ordinary method body:

1. Use Roslyn operations to collect distinct field/property reads, excluding static
   accesses, simple assignment targets, `nameof`, nested local functions/lambdas,
   and recognized test methods.
2. Group collaborator reads by receiver symbol, so `first.Price` and `second.Quantity`
   are not combined simply because both receivers have the same type.
3. Accept identifiable parameters, locals, and direct fields/properties of `this`,
   where the accessed member's declaring type is source-defined and differs from
   the current type. Metadata-only library types are excluded.
4. Report the strongest candidate when it has at least `eo_feature_envy_min_members`
   distinct members (default 3) and more than the method's distinct reads on `this`.
5. Include receiver name, member names, counts, and `confidence: "heuristic"`.

Alias/data-flow tracking, indirect receivers, helper calls, and interprocedural
analysis are outside this initial implementation. Repeated reads of one member
count once. The suggestion is Move Method or Extract Method, following
[Refactoring.Guru](https://refactoring.guru/smells/feature-envy). Deliberate Strategy
or Visitor separation may be justified; this heuristic cannot decide design intent.

## EO0019: Name complex conditions

Enabled as a warning by default. `eo_named_predicates_min_conditions` is the minimum
number of predicates in a chain that requires named checks; the default is **3**,
so `a && b || c` reaches the threshold. Set it to `4` to apply the policy only to
chains with more than three predicates.

The rule uses Roslyn operations to examine built-in boolean `&&` and `||` chains
in any expression context, including `if`, loops, return expressions, initializers,
local functions, and lambdas:

- Flatten connected `&&` / `||` operations, looking through parentheses and boolean
  negation. Count leaf predicates, not operators. Mixed operators keep their original
  precedence and grouping; counting does not imply that they can be reassociated.
- At the threshold, every leaf must be a named boolean local, parameter, field,
  non-indexer property, or named predicate/delegate call. Negated predicates and
  awaited boolean predicates are accepted.
- Equality/relational comparisons, `is` patterns, literals, array/indexer reads,
  ternaries, and other inline expressions require extraction when used as leaves
  of a long chain. `x is A or B` is one inline predicate, not two.
- Report once per maximal connected chain. Evidence includes the total predicate
  count, configured threshold, inline-check count, and up to three offending
  snippets in source order.
- Separate method-call arguments, lambdas, and conditional branches are independent
  expressions; the rule does not inline callees or track aliases. A named method
  wrapping a complex chain can still be reported for its own body.
- Bitwise `&`, `|`, `^`, overloaded logical operators, dynamic operations, and
  standalone pattern combinators do not themselves form chains under this rule.
- Naming quality and business meaning cannot be proven statically. `a && b && c`
  is structurally accepted even if those names are poor; the feedback explicitly
  recommends intention-revealing names. Calls are accepted as named abstractions
  without judging their internals at the call site.

For a long `ValidSubject` predicate, split the decision into domain predicates such
as `HasMatchingSubject`, `HasValidRemoval`, `HasValidInvitation`, and
`HasValidOwnershipDecision`, decomposing those bodies if they still contain long
raw chains. Prefer behavior on the object that owns the data, or local predicates
where appropriate, rather than adding private helper methods that conflict with
the strict EO0014 profile.

Preserve evaluation order and laziness when extracting: `TryGetValue`/pattern-bound
variables must remain in scope and dependent dereferences must stay guarded.
Named calls can preserve short-circuit evaluation; moving all checks into eagerly
evaluated locals may not. No automatic fix is offered for this reason.

Reference: [Decompose Conditional](https://refactoring.guru/decompose-conditional).

## EO0051 / EO0052: One type per file and handwritten partial types

**EO0051** reports the identifier of each top-level declaration after the first in
a handwritten file. It counts classes, records (including record structs), structs,
interfaces and enums across all namespaces in that file. Nested types, delegates
and top-level statements do not use a slot. Multiple partial declarations of the
same type in one file still occupy multiple slots. File names are not enforced.

**EO0052** reports once per handwritten partial class or record (including nested
types and record structs). Ordinary records, non-record structs and interfaces are
not subject to this rule. To qualify for a split, **all** conditions must hold:

1. The type has declarations in at least two files, with one part per file.
2. Each file containing a part satisfies the EO0051 layout, even if EO0051 is disabled.
3. The declarations together **exceed** `eo_partial_min_code_lines` (default 300).
   Exactly 300 lines still warns. Invalid/nonpositive values use the default.

The count uses physical lines occupied by non-whitespace C# tokens inside the
declarations, including attributes, braces and nested members. Blank lines,
comment-only lines, directives, inactive code, and surrounding namespace/usings
do not inflate the count. The first part in ordinal file-path/source order supplies
the threshold and primary diagnostic; other parts appear in `relatedLocations`.
Class size and responsibility rules still apply independently.

A type with a recognized generated companion (e.g. a `.Designer.cs` file or a
source-generator file marked `// <auto-generated/>`) is exempt from EO0052.
A lone declaration that needs `partial` for a partial member is also exempt.
For framework-required partials without a visible generated companion, disable
only EO0052 for the affected files:

```ini
[*.cs]
eo_partial_min_code_lines = 300

[Views/**/*.cs]
dotnet_diagnostic.EO0052.severity = none
```
