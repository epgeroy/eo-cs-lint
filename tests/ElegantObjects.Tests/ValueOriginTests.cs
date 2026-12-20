using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class ValueOriginTests
{
    private const string Source = """
        record Order(int Price, int Quantity, int Discount, int Other);
        class Consumer {
            void Ship(int a, int b, int c) {}
            int Use(Order o) {
                SETUP
                Ship(a, b, c);
                return a * b - c;
            }
        }
        """;

    [Theory]
    [InlineData("var (a,b,c,_) = o;", true)]
    [InlineData("var copy = o; var a = (int)copy.Price; var b = o.Quantity; var c = o.Discount; a = 0;", false)]
    [InlineData("var copy = o; int a; a = copy.Price; var b = o.Quantity; var c = o.Discount;", true)]
    [InlineData("var (a,b,c,_) = o; if (a < 0) c = 0;", false)]
    [InlineData("var (a,b,_,_) = o; var c = a;", false)]
    public async Task Tracks_distinct_member_origins_only_when_unambiguous(string setup, bool expected)
    {
        var source = Source.Replace("SETUP", setup);
        var diagnostics = await AnalyzerTest.Run(source);
        foreach (var id in new[] { "EO0018", "EO0050" })
        {
            var matches = diagnostics.Where(d => d.Id == id).ToArray();
            if (expected)
                Assert.Single(matches);
            else
                Assert.Empty(matches);
        }
    }

    [Fact]
    public async Task Groups_the_same_decision_across_different_access_styles()
    {
        var diagnostics = await AnalyzerTest.Run("""
            record Result(int Count, string Name);
            class Consumers {
                bool A(Result r) => r.Count > 42;
                bool B(Result r) { var count = r.Count; return count > 42; }
                bool C(Result r) { var (n, _) = r; return n > 42; }
            }
            """);
        Assert.Equal(2, Assert.Single(diagnostics, d => d.Id == "EO0053").AdditionalLocations.Count);
    }

    [Fact]
    public async Task Does_not_infer_custom_deconstruction_or_flag_forwarding_as_behavior()
    {
        var source = Source.Replace("SETUP", "var (a,b,c,_) = o;");
        Assert.DoesNotContain(await AnalyzerTest.Run(source.Replace("return a * b - c;", "return 0;")),
            d => d.Id == "EO0018");
        var custom = source.Replace("Other);", "Other) { public void Deconstruct(out int a, out int b, out int c, out int d) => a=b=c=d=1; }");
        Assert.DoesNotContain(await AnalyzerTest.Run(custom), d => d.Id == "EO0050");
    }
}
