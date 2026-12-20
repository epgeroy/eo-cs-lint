using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class DesignProfileTests
{
    private static Dictionary<string, string> Pragmatic => new() { ["eo_profile"] = "pragmatic" };

    [Theory]
    [InlineData("public sealed record Result(string Text);")]
    [InlineData("public record TranscriptionResult(string Text, int TokenCount);")]
    [InlineData("public sealed class Packet { public int A { get; } public string B { get; init; } = \"\"; }")]
    [InlineData("public record Money(decimal Amount) { public bool Covers(decimal price) => Amount >= price; }")]
    [InlineData("public sealed class Money(decimal amount) { public decimal Amount { get; } = amount; public Money Add(Money other) => new(Amount + other.Amount); }")]
    [InlineData("public readonly record struct Money(decimal Amount);")]
    [InlineData("public record Values(System.Collections.Immutable.ImmutableArray<int> Items);")]
    public async Task Pragmatic_accepts_immutable_representations(string source)
    {
        var diagnostics = await AnalyzerTest.Run(source, Pragmatic);
        Assert.DoesNotContain(diagnostics, d => d.Id is "EO0013" or "EO0012" or "EO0034" or "EO0001");
    }

    [Fact]
    public async Task State_and_getters_are_distinguished_from_computations_in_both_profiles()
    {
        const string source = """
            public sealed class Result(string text) {
                private readonly int size = text.Length;
                public string GetText() => text;
                public string Text() { return text; }
                public int Size => this.size;
                public int Count { get { return Size; } }
                public bool IsEmpty() => string.IsNullOrWhiteSpace(text);
                public bool CanAfford(decimal price) => size >= price;
                public int GetTotal() => size * 2;
                public int Total => size * 2;
                public int GetChecked() { System.Console.WriteLine(text); return size; }
            }
            """;
        foreach (var options in new[] { null, Pragmatic })
        {
            var diagnostics = await AnalyzerTest.Run(source, options: options);
            var getters = diagnostics.Where(d => d.Id == "EO0001").ToArray();
            Assert.Equal(4, getters.Length);
            Assert.All(getters, d =>
            {
                Assert.Equal(DiagnosticSeverity.Warning, d.Severity);
                Assert.Contains("Do not replace a property", d.Properties["suggestedAction"]);
            });
            Assert.DoesNotContain(diagnostics, d => d.Id == "EO0013" && d.GetMessage().Contains("Total"));
        }
    }

    [Theory]
    [InlineData("public class BankAccount { public decimal Balance { get; set; } }")]
    [InlineData("public record CustomerDto { public string Name { get; set; } = \"\"; }")]
    [InlineData("public record struct Point(int X);")]
    public async Task Public_mutation_always_warns(string source)
    {
        foreach (var options in new[] { null, Pragmatic })
        {
            var diagnostics = await AnalyzerTest.Run(source, options: options);
            foreach (var id in new[] { "EO0012", "EO0013" })
                Assert.Equal(DiagnosticSeverity.Warning, Assert.Single(diagnostics.Where(d => d.Id == id)).Severity);
        }
    }

    [Fact]
    public async Task Mutable_records_and_collections_do_not_get_blanket_exemptions()
    {
        var diagnostics = await AnalyzerTest.Run("""
            public record Result(int Count) {
                public System.Collections.Generic.List<int> Items { get; } = new();
                public int[] Data { get; init; } = [];
            }
            """, Pragmatic);
        Assert.Equal(DiagnosticSeverity.Warning, Assert.Single(diagnostics, d => d.Id == "EO0034").Severity);
        var exposed = diagnostics.Where(d => d.Id == "EO0013").ToArray();
        Assert.Equal(2, exposed.Length);
        Assert.All(exposed, d => Assert.Contains("collection", d.GetMessage()));
    }

    [Fact]
    public async Task Distinguishes_collection_snapshots_from_shared_storage()
    {
        var diagnostics = await AnalyzerTest.Run("""
            using System.Collections.Generic;
            sealed class Items {
                private readonly List<string> values = new();
                public List<string> Shared => values;
                public string[] Snapshot => values.ToArray();
                public IReadOnlyList<string> View { get; } = new List<string>();
            }
            """, options: Pragmatic);
        Assert.Contains("Shared", Assert.Single(diagnostics.Where(d => d.Id == "EO0013")).GetMessage());
    }

    [Fact]
    public async Task Only_the_value_accessor_used_by_the_registered_converter_is_exempt()
    {
        const string source = """
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            [JsonConverter(typeof(Codec))]
            public readonly record struct Status(int Code) {
                public int Number() => Code;
                public int Unrelated() => Code;
            }
            public class Codec : JsonConverter<Status> {
                public override Status Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => new(r.GetInt32());
                public override void Write(Utf8JsonWriter w, Status s, JsonSerializerOptions o) =>
                    w.WriteNumberValue(s.Number());
            }
            """;
        var diagnostics = await AnalyzerTest.Run(source, options: Pragmatic);
        Assert.Contains("Unrelated", Assert.Single(diagnostics.Where(d => d.Id == "EO0001")).GetMessage());
        Assert.Equal(2, (await AnalyzerTest.Run(source)).Count(d => d.Id == "EO0001"));
    }

    [Fact]
    public async Task Pragmatic_respects_individual_framework_members_and_checks_service_state()
    {
        var diagnostics = await AnalyzerTest.Run("""
            interface IContract { int Code { get; set; } }
            class Service : IContract {
                [System.Runtime.Serialization.DataMember] public int Id { get; set; }
                public int Code { get; set; }
                public int Attempts { get; }
                public void Run() {}
            }
            """, options: Pragmatic);
        Assert.DoesNotContain(diagnostics, d => d.Id == "EO0012");
        Assert.Contains("Attempts", Assert.Single(diagnostics.Where(d => d.Id == "EO0013")).GetMessage());
    }

    [Fact]
    public async Task Strict_is_default_and_options_override_profiles()
    {
        const string source = """
            public enum Status { Ready }
            public record Result(string Text) {
                public const int Limit = 5;
                public string Value() => Text;
                public static Result Empty() => new("");
                public static int Twice(int x) => x * 2;
            }
            """;
        var strict = await AnalyzerTest.Run(source);
        Assert.Equal(2, strict.Count(d => d.Id == "EO0002"));
        Assert.Single(strict.Where(d => d.Id == "EO0013"));
        Assert.All(strict, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        var pragmatic = await AnalyzerTest.Run(source, options: Pragmatic);
        Assert.Single(pragmatic.Where(d => d.Id == "EO0002"));
        Assert.Single(pragmatic.Where(d => d.Id == "EO0001"));
        Assert.DoesNotContain(pragmatic, d => d.Id == "EO0013");
        Assert.Equal(DiagnosticSeverity.Info, Assert.Single(pragmatic.Where(d => d.Id == "EO0005")).Severity);
        Assert.Single(pragmatic.Where(d => d.Id == "EO0009" && d.Severity == DiagnosticSeverity.Info));
        Assert.Single(pragmatic.Where(d => d.Id == "EO0009" && d.Severity == DiagnosticSeverity.Warning));
        var configured = await AnalyzerTest.Run(source, options: new()
        {
            ["eo_profile"] = "pragmatic",
            ["eo_allow_immutable_data_contracts"] = "false",
            ["eo_allow_enum_constants"] = "false",
            ["eo_allow_named_factories"] = "false",
            ["eo_detect_trivial_getters"] = "false",
        });
        Assert.DoesNotContain(configured, d => d.Id == "EO0001");
        Assert.Single(configured.Where(d => d.Id == "EO0013"));
        Assert.Equal(2, configured.Count(d => d.Id == "EO0002"));
        Assert.All(configured.Where(d => d.Id == "EO0009"), d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
    }

    [Fact]
    public async Task Excessive_parameters_warn_by_default_in_both_profiles()
    {
        const string code = "class Service(int a,int b,int c,int d,int e,int f,int g,int h,int i,int j);";
        foreach (var options in new[] { null, Pragmatic })
        {
            var diagnostics = await AnalyzerTest.Run(code, options: options);
            Assert.Equal(DiagnosticSeverity.Warning, Assert.Single(diagnostics.Where(d => d.Id == "EO0023")).Severity);
        }
    }
}
