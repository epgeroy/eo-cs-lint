using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ElegantObjects.Analyzers;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class RuleTests
{
    public static IEnumerable<object[]> Violations()
    {
        yield return ["EO0001", "class C { public int GetAge() => 1; }"];
        yield return ["EO0002", "public class C { public const int Age = 1; }"];
        yield return ["EO0003", "class C { public void SetAge(int age) { } }"];
        yield return ["EO0004", "sealed class C { }"];
        yield return ["EO0005", "class C { }"];
        yield return ["EO0006", "class C { int a, b, c, d, e; }"];
        yield return ["EO0007", "class C { public void A() {} public void B() {} public void Cc() {} public void D() {} public void E() {} public void F() {} }"];
        yield return ["EO0008", "class C { public string? Find() => null; }"];
        yield return ["EO0009", "class C { public static void Run() { } }"];
        yield return ["EO0010", "class C { [Xunit.Fact] public void Test() { try { } catch (System.Exception) { } } }"];
        yield return ["EO0011", "class C { public bool Check(object value) => value is string; }"];
        yield return ["EO0012", "class C { private int age; }"];
        yield return ["EO0013", "class C { public readonly int age; }"];
        yield return ["EO0014", "class C { private void Run() { } }"];
        yield return ["EO0015", "class C { public C() {} public C(int value) {} }"];
        yield return ["EO0016", "class C { [Xunit.Fact(Skip = \" \")] public void Test() {} }"];
        yield return ["EO0017", "class C { [Xunit.Fact] public void Test() {} }"];
        yield return ["EO0018", "class Order { public int Price, Quantity, Discount; } class C { public int Total(Order order) => order.Price * order.Quantity - order.Discount; }"];
        yield return ["EO0019", "class C { public bool Valid(bool authenticated, int length, int age) => authenticated && length > 1 || age > 10; }"];
    }

    [Theory]
    [MemberData(nameof(Violations))]
    public async Task Reports_actionable_diagnostic_for_each_rule(string id, string code)
    {
        var diagnostics = await AnalyzerTest.Run(code, enable: id);
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == id));
        Assert.True(diagnostic.Location.IsInSource);
        foreach (var key in new[] { "ruleName", "evidence", "rationale", "suggestedAction", "helpUri", "exampleBefore", "exampleAfter", "confidence", "fixKind" })
            Assert.False(string.IsNullOrWhiteSpace(diagnostic.Properties[key]), key);
        Assert.Contains(diagnostic.Properties["suggestedAction"]!, diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(diagnostic.Descriptor.HelpLinkUri, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    public static IEnumerable<object[]> NonViolations()
    {
        yield return ["EO0001", "class C { public int GetAge(int year) => year; public int Age { get; } public int Getaway() => 1; }"];
        yield return ["EO0001", "class B { public virtual int GetAge() => 1; } class C : B { public override int GetAge() => 2; }", 1];
        yield return ["EO0002", "internal class C { public const int Age = 1; }"];
        yield return ["EO0003", "class C { public void Setup() {} public int Age { get; init; } }"];
        yield return ["EO0004", "sealed class C { private readonly int value; }"];
        yield return ["EO0005", "sealed class C { } interface I { } static class S { } struct V { }"];
        yield return ["EO0006", "class C { int a, b, c, d; }"];
        yield return ["EO0007", "class C { public int Age { get; } public C() {} public void A() {} }"];
        yield return ["EO0008", "class C { public System.Collections.Generic.List<string?> Items() => new(); }"];
        yield return ["EO0009", "class C { public void Run() { } }"];
        yield return ["EO0010", "class C { [Xunit.Fact] public void Test() { try {} finally {} } public void Run() { try {} catch {} } }"];
        yield return ["EO0011", "class C { public bool Check(object value) => value is not null && value is {}; public int Number(double n) => (int)n; }"];
        yield return ["EO0012", "class C { private readonly int value; public int Age { get; init; } public int Run() { var local = 2; return ++local; } }"];
        yield return ["EO0013", "class C { private int value; public static int Shared; }"];
        yield return ["EO0014", "interface I { void Run(); } class C : I { void I.Run() {} public void Stop() {} }"];
        yield return ["EO0015", "class C(int value) { private readonly int amount = value; } sealed record R(int Value);"];
        yield return ["EO0016", "class C { [Xunit.Fact(Skip = \"Needs database\")] public void Test() {} }"];
        yield return ["EO0017", "class C { [Xunit.Fact] public void Test() { Xunit.Assert.Equal(1, 1); } }"];
        yield return ["EO0018", "class Order { public int Price, Quantity; } class C { public int Total(Order order) => order.Price * order.Quantity; }"];
        yield return ["EO0019", "class C { public bool Valid(bool authenticated, bool canHaveDiscount, bool isPremiumTier) => authenticated && canHaveDiscount || isPremiumTier; }"];
    }

    // Expand the optional expected count so every MemberData row has a consistent shape.
    public static IEnumerable<object[]> NegativeCases() =>
        NonViolations().Select(row => new[] { row[0], row[1], row.Length == 3 ? row[2] : 0 });

    [Theory]
    [MemberData(nameof(NegativeCases))]
    public async Task Respects_rule_boundaries(string id, string code, int count)
    {
        var diagnostics = await AnalyzerTest.Run(code, enable: id);
        Assert.Equal(count, diagnostics.Count(diagnostic => diagnostic.Id == id));
    }

    [Fact]
    public async Task Aggregates_partial_class_members_once()
    {
        var diagnostics = await AnalyzerTest.Run("partial class C { int a, b, c; }",
            secondFile: "partial class C { int d, e; }");
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == "EO0006"));
        Assert.Contains("5 state members", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sealed class C(int x) { public int Value() => x; }", 0)]
    [InlineData("sealed class C(int x) { private readonly int value = x; }", 0)]
    [InlineData("sealed class C(int x) { }", 1)]
    public async Task Distinguishes_primary_parameters_from_state(string code, int count)
    {
        var diagnostics = await AnalyzerTest.Run(code);
        Assert.Equal(count, diagnostics.Count(d => d.Id == "EO0004"));
    }

    [Fact]
    public async Task Counts_auto_properties_without_counting_backing_fields()
    {
        var diagnostics = await AnalyzerTest.Run("class C { public int A {get;} public int B {get;} public int Cc {get;} public int D {get;} }");
        Assert.DoesNotContain(diagnostics, d => d.Id == "EO0006");
    }

    [Theory]
    [InlineData("8", 0)]
    [InlineData("2", 1)]
    [InlineData("invalid", 1)]
    [InlineData("0", 1)]
    public async Task Uses_threshold_configuration_with_safe_defaults(string limit, int count)
    {
        var diagnostics = await AnalyzerTest.Run("class C { int a,b,c,d,e; }",
            options: new() { ["eo_max_fields"] = limit });
        Assert.Equal(count, diagnostics.Count(d => d.Id == "EO0006"));
    }

    [Fact]
    public async Task Skips_generated_code()
    {
        Assert.Empty(await AnalyzerTest.Run("// <auto-generated/>\nclass C { public static int GetAge() => 1; }", path: "Generated.g.cs"));
    }

    [Fact]
    public async Task Honors_pragma_suppression()
    {
        var diagnostics = await AnalyzerTest.Run("#pragma warning disable EO0001\nclass C { public int GetAge() => 1; }");
        Assert.DoesNotContain(diagnostics, d => d.Id == "EO0001");
    }

    [Fact]
    public async Task Does_not_treat_uninvoked_local_assertions_as_test_assertions()
    {
        var diagnostics = await AnalyzerTest.Run("""
            class C {
                [Xunit.Fact] public void Test() {
                    void Check() { Xunit.Assert.True(true); }
                    System.Action later = () => Xunit.Assert.True(true);
                }
            }
            """);
        Assert.Single(diagnostics.Where(d => d.Id == "EO0017"));
    }

    [Fact]
    public async Task Recognizes_attribute_aliases_and_derived_test_attributes()
    {
        var diagnostics = await AnalyzerTest.Run("""
            using Check = DemoTestFramework.CustomFactAttribute;
            class C { [Check] public void Test() {} }
            """ + AnalyzerTest.TestFramework);
        Assert.Single(diagnostics.Where(d => d.Id == "EO0017"));
    }

    [Fact]
    public async Task Requires_suppression_justification_and_resolves_constant_reasons()
    {
        var diagnostics = await AnalyzerTest.Run("""
            class C {
                const string Reason = "Required framework adapter";
                [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "EO0009", Justification = Reason)]
                public void Valid() {}
                [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "EO0009")]
                public void Invalid() {}
            }
            """);
        Assert.Single(diagnostics.Where(d => d.Id == "EO0016"));
    }

    [Theory]
    [InlineData("public int Age => 1;", "EO0001")]
    [InlineData("public int Age { get { return 1; } }", "EO0001")]
    [InlineData("public int Age { set { } }", "EO0003")]
    [InlineData("public System.Nullable<int> Age() => null;", "EO0008")]
    [InlineData("public string Text(object o) => (string)o;", "EO0011")]
    [InlineData("public int Age {get;set;}", "EO0012")]
    public async Task Handles_csharp_specific_syntax(string member, string id)
    {
        var diagnostics = await AnalyzerTest.Run($"class C {{ {member} }}");
        Assert.Single(diagnostics.Where(d => d.Id == id));
    }

    [Fact]
    public void Catalog_has_unique_stable_identifiers()
    {
        var definitions = RuleCatalog.Rules.Select(rule => rule.Definition).Concat(HistoryRuleCatalog.Definitions).ToArray();
        Assert.Equal(50, RuleCatalog.Rules.Length);
        Assert.Equal(52, definitions.Select(definition => definition.Descriptor.Id).Distinct().Count());
        Assert.Equal(52, definitions.Select(definition => definition.Name).Distinct().Count());
    }
}
