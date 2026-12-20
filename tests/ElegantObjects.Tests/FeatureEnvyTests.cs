using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class FeatureEnvyTests
{
    private const string Order = "class Order { public int Price, Quantity, Discount; } ";

    [Theory]
    [InlineData("strict")]
    [InlineData("pragmatic")]
    public async Task Warns_in_both_profiles(string profile)
    {
        var diagnostics = await AnalyzerTest.Run(Order + "class C { public int Total(Order o) => o.Price * o.Quantity - o.Discount; }",
            options: new() { ["eo_profile"] = profile });
        Assert.Equal(DiagnosticSeverity.Warning, Assert.Single(diagnostics, d => d.Id == "EO0018").Severity);
    }

    [Theory]
    [InlineData("public int Total(Order a, Order b) => a.Price + a.Quantity + b.Discount;")]
    [InlineData("public int Total(Order a) => a.Price + a.Price + a.Price;")]
    [InlineData("public void Total(Order a) { a.Price = 1; a.Quantity = 2; a.Discount = 3; }")]
    [InlineData("public Order Copy(Order a) => new() { Price = a.Price, Quantity = a.Quantity, Discount = a.Discount };")]
    [InlineData("public object Map(Order a) => new { a.Price, a.Quantity, a.Discount };")]
    [InlineData("public object Map(Order a) => (a.Price, a.Quantity, a.Discount);")]
    [InlineData("public object Map(Order a) => new System.Tuple<int,int,int>(a.Price, a.Quantity, a.Discount);")]
    [InlineData("public void Send(Order a) => Write(a.Price, a.Quantity, a.Discount); void Write(int a,int b,int c) {}")]
    [InlineData("public void Total(Order a) { int Later() => a.Price * a.Quantity - a.Discount; }")]
    [InlineData("public System.Func<int> Total(Order a) => () => a.Price * a.Quantity - a.Discount;")]
    [InlineData("int x,y,z; public int Total(Order a) => a.Price * a.Quantity - a.Discount + x + y + z;")]
    public async Task Avoids_common_false_positives(string member)
    {
        var diagnostics = await AnalyzerTest.Run(Order + $"class C {{ {member} }}");
        Assert.DoesNotContain(diagnostics, d => d.Id == "EO0018");
    }

    [Fact]
    public async Task Reports_receiver_member_names_and_counts()
    {
        var diagnostics = await AnalyzerTest.Run(Order + """
            class C {
                readonly Order order = new();
                public int Total() => order.Price * order.Quantity - order.Discount;
            }
            """);
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == "EO0018"));
        Assert.Equal("heuristic", diagnostic.Properties["confidence"]);
        Assert.Contains("'order' (Discount, Price, Quantity) and 1", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Threshold_is_configurable()
    {
        var diagnostics = await AnalyzerTest.Run(Order + "class C { public int Total(Order o) => o.Price + o.Quantity; }",
            options: new() { ["eo_feature_envy_min_members"] = "2" });
        Assert.Single(diagnostics.Where(d => d.Id == "EO0018"));
    }

    [Fact]
    public async Task Reports_decisions_even_when_the_result_is_mapped()
    {
        var diagnostics = await AnalyzerTest.Run(Order + """
            class C {
                public object Map(Order a) => new { Eligible = a.Price > 0 && a.Quantity > a.Discount };
            }
            """);
        Assert.Single(diagnostics.Where(d => d.Id == "EO0018"));
    }
}
