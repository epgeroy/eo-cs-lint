using System.IO;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class PreserveWholeObjectTests
{
    private const string Declaration = """
        public static class Delivery { public static void Ship(string street, string city, string zip) {} }
        """;
    private const string Caller = """
        class Address { public string Street = "", City = "", Zip = ""; }
        class Order { void Send(Address address) => Delivery.Ship(address.Street, address.City, address.Zip); }
        """;

    [Fact]
    public async Task Project_reference_reports_the_local_call_without_the_foreign_declaration()
    {
        var diagnostics = await AnalyzerTest.Run(Caller, enable: "EO0050", path: "Order.cs",
            reference: Library().ToMetadataReference());

        var diagnostic = Assert.Single(diagnostics, d => d.Id == "EO0050");
        Assert.Equal("Order.cs", diagnostic.Location.SourceTree!.FilePath);
        Assert.Equal("Delivery.Ship(address.Street, address.City, address.Zip)",
            diagnostic.Location.SourceTree.GetText().ToString(diagnostic.Location.SourceSpan));
        Assert.Empty(diagnostic.AdditionalLocations);
    }

    [Fact]
    public async Task Same_project_keeps_the_declaration_in_another_file()
    {
        var diagnostics = await AnalyzerTest.Run(Caller, enable: "EO0050", secondFile: Declaration);

        var diagnostic = Assert.Single(diagnostics, d => d.Id == "EO0050");
        var declaration = Assert.Single(diagnostic.AdditionalLocations);
        Assert.Equal("Other.cs", declaration.SourceTree!.FilePath);
        Assert.Equal("Ship", declaration.SourceTree.GetText().ToString(declaration.SourceSpan));
    }

    [Fact]
    public async Task Metadata_only_method_is_not_a_source_candidate()
    {
        using var image = new MemoryStream();
        Assert.True(Library().Emit(image).Success);
        var diagnostics = await AnalyzerTest.Run(Caller, enable: "EO0050",
            reference: MetadataReference.CreateFromImage(image.ToArray()));

        Assert.DoesNotContain(diagnostics, d => d.Id == "EO0050");
    }

    private static CSharpCompilation Library() => CSharpCompilation.Create("Shipping",
        [CSharpSyntaxTree.ParseText(Declaration, path: "Delivery.cs")],
        [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
}
