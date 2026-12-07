using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class FeatureEnvyTests
{
    private const string Order = "class Order { public int Price, Quantity, Discount; } ";

    [Fact]
    public async Task Is_opt_in()
    {
        var diagnostics = await AnalyzerTest.Run(Order + "class C { public int Total(Order o) => o.Price * o.Quantity - o.Discount; }");
        Assert.DoesNotContain(diagnostics, d => d.Id == "EO0018");
    }

    [Theory]
    [InlineData("public int Total(Order a, Order b) => a.Price + a.Quantity + b.Discount;")]
    [InlineData("public int Total(Order a) => a.Price + a.Price + a.Price;")]
    [InlineData("public void Total(Order a) { a.Price = 1; a.Quantity = 2; a.Discount = 3; }")]
    [InlineData("public void Total(Order a) { int Later() => a.Price * a.Quantity - a.Discount; }")]
    [InlineData("public System.Func<int> Total(Order a) => () => a.Price * a.Quantity - a.Discount;")]
    [InlineData("int x,y,z; public int Total(Order a) => a.Price * a.Quantity - a.Discount + x + y + z;")]
    public async Task Avoids_common_false_positives(string member)
    {
        var diagnostics = await AnalyzerTest.Run(Order + $"class C {{ {member} }}", enable: "EO0018");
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
            """, enable: "EO0018");
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == "EO0018"));
        Assert.Equal("heuristic", diagnostic.Properties["confidence"]);
        Assert.Contains("'order' (Discount, Price, Quantity) and 1", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Threshold_is_configurable()
    {
        var diagnostics = await AnalyzerTest.Run(Order + "class C { public int Total(Order o) => o.Price + o.Quantity; }",
            enable: "EO0018", options: new() { ["eo_feature_envy_min_members"] = "2" });
        Assert.Single(diagnostics.Where(d => d.Id == "EO0018"));
    }
}
