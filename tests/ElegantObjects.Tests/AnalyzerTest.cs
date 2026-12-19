using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ElegantObjects.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace ElegantObjects.Tests;

internal static class AnalyzerTest
{
    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)).ToImmutableArray<MetadataReference>();

    internal const string TestFramework = """
        namespace DemoTestFramework
        {
            public sealed class CustomFactAttribute : Xunit.FactAttribute { }
        }
        """;

    internal static async Task<ImmutableArray<Diagnostic>> Run(string code, string? enable = null,
        Dictionary<string, string>? options = null, string path = "Example.cs", string? secondFile = null,
        MetadataReference? reference = null)
    {
        var trees = new List<SyntaxTree>
        {
            CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.CSharp14), path),
        };
        if (secondFile != null)
            trees.Add(CSharpSyntaxTree.ParseText(secondFile, path: "Other.cs"));
        var compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable);
        if (enable != null)
            compilationOptions = compilationOptions.WithSpecificDiagnosticOptions(
                new Dictionary<string, ReportDiagnostic> { [enable] = ReportDiagnostic.Warn });
        var compilation = CSharpCompilation.Create("Example", trees, References, compilationOptions);
        if (reference != null)
            compilation = compilation.AddReferences(reference);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var analyzerOptions = new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty, new OptionsProvider(options ?? []));
        var diagnostics = await compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new ElegantObjectsAnalyzer()), analyzerOptions).GetAnalyzerDiagnosticsAsync();
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "AD0001");
        return diagnostics;
    }

    private sealed class OptionsProvider(Dictionary<string, string> values) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options([]);
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Options(values);
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Options(values);
    }

    private sealed class Options(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }
}
