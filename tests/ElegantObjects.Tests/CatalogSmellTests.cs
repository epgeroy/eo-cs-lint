using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ElegantObjects.Analyzers;
using ElegantObjects.Cli;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class CatalogSmellTests
{
    public static IEnumerable<object[]> Cases()
    {
        yield return ["EO0020", "class C { void Run() {" + string.Concat(Enumerable.Repeat("System.Console.WriteLine(0);", 31)) + "} }",
            "class C { void Run() { System.Console.WriteLine(0); } }"];
        yield return ["EO0021", "class C { int " + string.Join(",", Enumerable.Range(0, 21).Select(i => "field" + i)) + "; }",
            "class C { int first, second; }"];
        yield return ["EO0022", """
            class C { string street = "", city = "", zip = "";
                public bool Valid() => street != "" && city != "" && zip != "";
                public bool Empty() => street == "" || city == "" || zip == "";
            }
            """, "class C { string street = \"\", city = \"\", zip = \"\"; public bool Valid() => street != \"\"; }"];
        yield return ["EO0023", "class C { public void Run(int a,int b,int c,int d,int e) {} }",
            "class C { public void Run(int a,int b,int c,int d) {} }"];
        yield return ["EO0024", """
            class A { public void A1(string street, string city, string zip) {} }
            class B { public void B1(string street, string city, string zip) {} }
            class C { public void C1(string street, string city, string zip) {} }
            """, """
            class A { public void A1(string street, string city, string zip) {} }
            class B { public void B1(string street, string city, string zip) {} }
            """];
        yield return ["EO0025", """
            class A { public int Read() => 1; public int Write() => 2; }
            class B { public int Fetch() => 1; public int Store() => 2; }
            """, """
            class A { public int Read() => 1; public int Write() => 2; }
            class B { public int Fetch() => 3; public int Store() => 4; }
            """];
        yield return ["EO0026", "class A { public virtual void Run() {} } class B : A { public override void Run() => throw new System.NotSupportedException(); }",
            "class A { public virtual void Run() {} } class B : A { public override void Run() { System.Console.WriteLine(1); } }"];
        yield return ["EO0027", """
            class C { string kind = "";
                int First() { switch(kind) { case "a": return 1; case "b": return 2; default: return 0; } }
                int Second() { switch(kind) { case "a": return 3; case "b": return 4; default: return 0; } }
            }
            """, """
            class C { string kind = "", other = "";
                int First() { switch(kind) { case "a": return 1; case "b": return 2; default: return 0; } }
                int Second() { switch(other) { case "a": return 3; case "b": return 4; default: return 0; } }
            }
            """];
        yield return ["EO0028", "class C { string? scratch; public void Run() { scratch = \"read\"; System.Console.WriteLine(scratch); } }",
            "class C { string? scratch; public void Write() { scratch = \"read\"; } public string? Read() => scratch; }"];
        yield return ["EO0030", """
            class Document {} class Renderer {}
            class PdfDocument : Document {} class XmlDocument : Document {} class HtmlDocument : Document {}
            class PdfRenderer : Renderer {} class XmlRenderer : Renderer {} class HtmlRenderer : Renderer {}
            """, """
            class Document {} class Renderer {}
            class PdfDocument : Document {} class XmlDocument : Document {}
            class PdfRenderer : Renderer {} class XmlRenderer : Renderer {}
            """];
        yield return ["EO0032", "class C {\n // System.Console.WriteLine(\"disabled\");\n }",
            "class C {\n // This operation intentionally uses the cached value.\n }"];
        const string repeated = "System.Console.WriteLine(1);System.Console.WriteLine(2);System.Console.WriteLine(3);System.Console.WriteLine(4);System.Console.WriteLine(5);";
        yield return ["EO0033", $"class C {{ void A() {{ {repeated} }} void B() {{ {repeated} }} }}",
            "class C { void A() { System.Console.WriteLine(1); } void B() { System.Console.WriteLine(1); } }"];
        yield return ["EO0034", "class C { public int Price; public int Quantity; }",
            "sealed record C(int Price, int Quantity);"];
        yield return ["EO0035", "class C { private void Unused() {} }",
            "class C { private void Used() {} public void Run() => Used(); }"];
        yield return ["EO0036", "sealed class Empty {}",
            "sealed class Value(int amount) { private readonly int amount = amount; public int Amount() => amount; }"];
        yield return ["EO0037", "internal interface IFuture { void Run(); }",
            "internal interface ICurrent { void Run(); } class C : ICurrent { public void Run() {} }"];
        yield return ["EO0038", "class Secret { internal int A,B,C; } class Reader { public int Read(Secret value) => value.A + value.B + value.C; }",
            "class Data { public int A,B,C; } class Reader { public int Read(Data value) => value.A + value.B + value.C; }"];
        yield return ["EO0039", """
            static class A { public static string HostName(this System.Uri uri) => uri.Host; public static string PathName(this System.Uri uri) => uri.AbsolutePath; }
            static class B { public static int PortNumber(this System.Uri uri) => uri.Port; }
            """, """
            static class A { public static string HostName(this System.Uri uri) => uri.Host; public static string PathName(this System.Uri uri) => uri.AbsolutePath; public static int PortNumber(this System.Uri uri) => uri.Port; }
            """];
        yield return ["EO0040", """
            class Order { public Customer Customer = new(); }
            class Customer { public Address Address = new(); }
            class Address { public string City = ""; }
            class C { public string City(Order order) => order.Customer.Address.City; }
            """, "class Builder { public Builder Step() => this; public Builder Build() => Step().Step().Step(); }"];
        yield return ["EO0041", """
            class Store { public int A(int x) => x; public int B(int x) => x; public int C(int x) => x; }
            class Proxy { readonly Store store = new(); public int A(int x) => store.A(x); public int B(int x) => store.B(x); public int C(int x) => store.C(x); }
            """, """
            class Store { public int A(int x) => x; public int B(int x) => x; public int C(int x) => x; }
            class Proxy { readonly Store store = new(); public int A(int x) => store.A(x + 1); public int B(int x) => store.B(x + 1); public int C(int x) => store.C(x + 1); }
            """];
        yield return ["EO0042", "class C { void Run(bool a,bool b,bool c,bool d) { if(a) { if(b) { if(c) { if(d) {} } } } } }",
            "class C { void Run(bool a,bool b,bool c,bool d) { if(a) {} else if(b) {} else if(c) {} else if(d) {} } }"];
        yield return ["EO0043", "class C { int Run(int a) { if(a > 0) return 1; else if(a > 0) return 2; return 0; } }",
            "class C { bool Next() => false; int Run() { if(Next()) return 1; else if(Next()) return 2; return 0; } }"];
        yield return ["EO0044", "class C { void Run(bool a) { if(a) System.Console.WriteLine(1); else System.Console.WriteLine(1); } }",
            "class C { void Run(bool a) { if(a) System.Console.WriteLine(1); else System.Console.WriteLine(2); } }"];
        yield return ["EO0045", "class C { void Run() { bool done = false; while(!done) { done = true; } } }",
            "class C { bool Run(bool done) => !done; }"];
        yield return ["EO0046", "class C { void Run(int amount) { amount++; } }",
            "class C { void Run(ref int amount) { amount++; } }"];
        yield return ["EO0047", "class C { void Run() { object value = 1; value = \"label\"; } }",
            "class C { void Run() { object value = 1; value = 2; } }"];
        yield return ["EO0048", "class C { bool Valid(int elapsed) => elapsed > 86400; }",
            "class C { bool Valid(int elapsed) { const int secondsPerDay = 86400; return elapsed > secondsPerDay; } }"];
        yield return ["EO0049", "class C { int count; public int GetCount() => count++; }",
            "class C { int count; public int Count() => count; }"];
        yield return ["EO0050", """
            class Address { public string Street = "", City = "", Zip = ""; }
            class C { void Ship(string street,string city,string zip) {} public void Run(Address address) => Ship(address.Street,address.City,address.Zip); }
            """, """
            class Address { public string Street = "", City = ""; }
            class C { void Ship(string street,string city) {} public void Run(Address address) => Ship(address.Street,address.City); }
            """];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Detects_each_catalog_candidate_with_actionable_feedback(string id, string positive, string negative)
    {
        var diagnostic = Assert.Single(await AnalyzerTest.Run(positive), d => d.Id == id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("source", diagnostic.Properties["analysisKind"]);
        Assert.False(string.IsNullOrWhiteSpace(diagnostic.Properties["evidence"]));
        Assert.False(string.IsNullOrWhiteSpace(diagnostic.Properties["suggestedAction"]));
        Assert.StartsWith("https://refactoring.guru/", diagnostic.Descriptor.HelpLinkUri, StringComparison.Ordinal);
        Assert.All(diagnostic.AdditionalLocations, location => Assert.True(location.IsInSource));
        Assert.DoesNotContain(await AnalyzerTest.Run(negative), d => d.Id == id);
    }

    public static IEnumerable<object[]> PragmaticCases() => Cases().Select(row => new[] { row[0], row[1] });

    [Theory]
    [MemberData(nameof(PragmaticCases))]
    public async Task Pragmatic_keeps_catalog_findings_and_grades_review_candidates(string id, string positive)
    {
        var diagnostics = await AnalyzerTest.Run(positive, options: new() { ["eo_profile"] = "pragmatic" });
        var diagnostic = Assert.Single(diagnostics, d => d.Id == id);
        var advisory = id is "EO0022" or "EO0025" or "EO0028" or "EO0030" or "EO0032" or "EO0036" or "EO0037"
            or "EO0039" or "EO0041" or "EO0045" or "EO0047" or "EO0048" or "EO0050";
        Assert.Equal(advisory ? DiagnosticSeverity.Info : DiagnosticSeverity.Warning, diagnostic.Severity);
        if (advisory)
            Assert.Equal("heuristic", diagnostic.Properties["confidence"]);
    }

    [Fact]
    public void Every_catalog_smell_has_positive_and_negative_cases()
    {
        var ids = Cases().Select(row => (string)row[0]).OrderBy(id => id).ToArray();
        var expected = RuleCatalog.Rules.OfType<ElegantObjects.Analyzers.Rules.SmellRule>()
            .Select(rule => rule.Definition.Descriptor.Id).OrderBy(id => id).ToArray();
        Assert.Equal(expected, ids);
    }

    [Fact]
    public async Task Cross_file_groups_include_related_locations_in_json_projection()
    {
        var diagnostics = await AnalyzerTest.Run("class A { void Send(string street,string city,string zip) {} }",
            secondFile: "class B { void Print(string street,string city,string zip) {} void Save(string street,string city,string zip) {} }");
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == "EO0024"));
        var finding = Feedback.FromDiagnostic("Example.csproj", diagnostic);
        Assert.Equal(2, finding.RelatedLocations.Count);
        Assert.All(finding.RelatedLocations, location => Assert.Equal("Other.cs", location.Path));
    }

    [Fact]
    public async Task Inheritance_checks_only_report_locations_in_the_current_compilation()
    {
        var library = CSharpCompilation.Create("BaseTypes", [CSharpSyntaxTree.ParseText("""
            public class Document { public virtual void Save() {} }
            public class Renderer {}
            """, path: "BaseTypes.cs")], [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var findings = await AnalyzerTest.Run("""
            class PdfDocument : Document { public override void Save() {} }
            class XmlDocument : Document {}
            class HtmlDocument : Document {}
            class PdfRenderer : Renderer {}
            class XmlRenderer : Renderer {}
            class HtmlRenderer : Renderer {}
            """, reference: library.ToMetadataReference());
        Assert.Empty(Assert.Single(findings, d => d.Id == "EO0026").AdditionalLocations);
        var families = Assert.Single(findings, d => d.Id == "EO0030");
        Assert.All(families.AdditionalLocations.Prepend(families.Location),
            location => Assert.Equal("Example.cs", location.SourceTree!.FilePath));
    }

    [Fact]
    public async Task Thresholds_are_configurable_for_local_and_compilation_rules()
    {
        Assert.DoesNotContain(await AnalyzerTest.Run("class C { void Run(int a,int b,int c,int d,int e) {} }",
            options: new() { ["eo_max_parameters"] = "5" }), d => d.Id == "EO0023");
        Assert.Single((await AnalyzerTest.Run("class C { void Run() { System.Console.WriteLine(0); System.Console.WriteLine(1); } }",
            options: new() { ["eo_max_statements"] = "1" })).Where(d => d.Id == "EO0020"));
        Assert.Single((await AnalyzerTest.Run("class C { void A() { System.Console.WriteLine(1); } void B() { System.Console.WriteLine(1); } }",
            options: new() { ["eo_duplicate_min_statements"] = "1" })).Where(d => d.Id == "EO0033"));
    }

    [Fact]
    public async Task Parameter_limits_do_not_duplicate_override_or_interface_contract_findings()
    {
        var diagnostics = await AnalyzerTest.Run("""
            interface I { void Run(int a,int b,int c,int d,int e); }
            class C : I { public void Run(int a,int b,int c,int d,int e) {} }
            """);
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == "EO0023"));
        Assert.Equal(1, diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1);
    }

    [Fact]
    public async Task Method_groups_and_nameof_are_dead_code_references()
    {
        var diagnostics = await AnalyzerTest.Run("""
            class C {
                private void Used() {}
                private void Named() {}
                public System.Action Action() => Used;
                public string Name() => nameof(Named);
            }
            """);
        Assert.DoesNotContain(diagnostics, d => d.Id == "EO0035");
    }

    [Fact]
    public async Task Generated_bodies_are_not_duplicate_candidates()
    {
        var diagnostics = await AnalyzerTest.Run("// <auto-generated/>\nclass A { void Run() { System.Console.WriteLine(1); } }",
            path: "A.g.cs",
            secondFile: "class B { void Run() { System.Console.WriteLine(1); } }",
            options: new() { ["eo_duplicate_min_statements"] = "1" });
        Assert.DoesNotContain(diagnostics, d => d.Id == "EO0033");
    }

    [Fact]
    public async Task Switch_and_ternary_duplicate_branches_keep_physical_related_spans()
    {
        var diagnostics = await AnalyzerTest.Run("""
            class C {
                int First(int n) { switch(n) { case 1: return 10; case 2: return 10; default: return 0; } }
                int Second(bool enabled) => enabled ? 1 : 1;
            }
            """);
        var findings = diagnostics.Where(d => d.Id == "EO0044").ToArray();
        Assert.Equal(2, findings.Length);
        Assert.All(findings, diagnostic => Assert.Single(diagnostic.AdditionalLocations));
        Assert.All(findings, diagnostic => Assert.True(diagnostic.Location.IsInSource));
    }

    [Fact]
    public async Task Query_rule_does_not_treat_a_deferred_lambda_as_an_immediate_write()
    {
        var diagnostics = await AnalyzerTest.Run("class C { int count; public System.Action GetIncrement() => () => count++; }");
        Assert.DoesNotContain(diagnostics, d => d.Id == "EO0049");
    }

    [Theory]
    [InlineData("bool Valid(decimal value) => value > 0.5m;")]
    [InlineData("bool Valid(int value) { var valid = value > 100; return valid; }")]
    public async Task Magic_numbers_inside_calculations_are_not_hidden_by_named_results(string member)
    {
        Assert.Single((await AnalyzerTest.Run($"class C {{ {member} }}")).Where(d => d.Id == "EO0048"));
    }
}
