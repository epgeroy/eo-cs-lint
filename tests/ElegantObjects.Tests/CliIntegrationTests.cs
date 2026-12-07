using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ElegantObjects.Cli;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class CliIntegrationTests
{
    [Theory]
    [InlineData(".sln")]
    [InlineData(".slnx")]
    public async Task Solution_skips_non_csharp_entries_but_still_analyzes_csharp_web_apps(string extension)
    {
        var directory = Path.Combine(Path.GetTempPath(), "opencode", "eo-lint-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var api = Directory.CreateDirectory(Path.Combine(directory, "API")).FullName;
            var client = Directory.CreateDirectory(Path.Combine(directory, "Client")).FullName;
            await File.WriteAllTextAsync(Path.Combine(client, "Client.esproj"), "<Project />");
            var project = Path.Combine(api, "API.csproj");
            await File.WriteAllTextAsync(project, """
                <Project Sdk="Microsoft.NET.Sdk.Web">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <OutputType>Library</OutputType>
                  </PropertyGroup>
                  <ItemGroup Condition="'$(SolutionDir)' != ''">
                    <Compile Include="$(SolutionDir)Shared.cs" />
                    <ProjectReference Include="../Client/Client.esproj" ReferenceOutputAssembly="false" />
                  </ItemGroup>
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(directory, "Shared.cs"), "public record Reply;");
            await File.WriteAllTextAsync(Path.Combine(directory, ".editorconfig"), """
                root = true
                [*.cs]
                dotnet_analyzer_diagnostic.category-ElegantObjects.severity = none
                dotnet_diagnostic.EO0005.severity = warning
                """);
            var source = Path.Combine(api, "Api.cs");
            await File.WriteAllTextAsync(source, "public sealed class Api { public Reply Get() => new(); }");
            var restore = await ProcessAsync(directory, "restore", project);
            Assert.True(restore.ExitCode == 0, restore.Output + restore.Error);
            var solution = Path.Combine(directory, "App" + extension);
            const string header = "Microsoft Visual Studio Solution File, Format Version 12.00\n";
            const string frontendEntry = """
                Project("{54A90642-561A-4BB1-A94E-469ADEE60C69}") = "Client", "Client\Client.esproj", "{8E111E54-F09D-49F6-802E-86433135481F}"
                EndProject
                """;
            const string apiEntry = """
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "API", "API\API.csproj", "{02B900CA-AF10-46A3-BD74-53C53522062A}"
                EndProject
                """;
            await File.WriteAllTextAsync(solution, extension == ".sln"
                ? header + frontendEntry + "\n" + apiEntry + "\nGlobal\nEndGlobal\n"
                : "<Solution><Project Path=\"Client/Client.esproj\"/><Project Path=\"API/API.csproj\"/></Solution>");

            var lint = await CliAsync(directory, solution);
            Assert.True(lint.ExitCode == 1, lint.Output + lint.Error);
            using (var document = JsonDocument.Parse(lint.Output))
            {
                Assert.Empty(document.RootElement.GetProperty("errors").EnumerateArray());
                var finding = Assert.Single(document.RootElement.GetProperty("diagnostics").EnumerateArray());
                Assert.Equal("EO0005", finding.GetProperty("id").GetString());
                Assert.Equal(project, finding.GetProperty("project").GetString());
            }

            await File.WriteAllTextAsync(source, "public class Broken { public MissingType Value; }");
            var broken = await CliAsync(directory, solution);
            Assert.Equal(2, broken.ExitCode);
            using (var document = JsonDocument.Parse(broken.Output))
                Assert.Contains(document.RootElement.GetProperty("errors").EnumerateArray(),
                    error => error.GetProperty("code").GetString() == "CS0246");

            File.Delete(project);
            var missing = await CliAsync(directory, solution);
            Assert.Equal(2, missing.ExitCode);
            using (var document = JsonDocument.Parse(missing.Output))
                Assert.Contains(document.RootElement.GetProperty("errors").EnumerateArray(),
                    error => error.GetProperty("code").GetString() == "workspace-load"
                        && error.GetProperty("message").GetString()!.Contains("API.csproj", StringComparison.Ordinal));

            await File.WriteAllTextAsync(solution, extension == ".sln"
                ? header + frontendEntry + "\nGlobal\nEndGlobal\n"
                : "<Solution><Project Path=\"Client/Client.esproj\"/></Solution>");
            var skipped = await CliAsync(directory, solution);
            Assert.True(skipped.ExitCode == 0, skipped.Output + skipped.Error);
            using (var document = JsonDocument.Parse(skipped.Output))
            {
                Assert.Empty(document.RootElement.GetProperty("diagnostics").EnumerateArray());
                Assert.Empty(document.RootElement.GetProperty("errors").EnumerateArray());
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Loads_real_projects_honors_editorconfig_and_reports_failures_as_json()
    {
        var directory = Path.Combine(Path.GetTempPath(), "opencode", "eo-lint-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var project = Path.Combine(directory, "Example.csproj");
            await File.WriteAllTextAsync(project, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(directory, ".editorconfig"), """
                root = true
                [*.cs]
                dotnet_analyzer_diagnostic.category-ElegantObjects.severity = none
                dotnet_diagnostic.EO0018.severity = warning
                eo_feature_envy_min_members = 2
                """);
            var source = Path.Combine(directory, "Example.cs");
            const string code = """
                class Order { public int Price, Quantity; }
                class Invoice { public int Total(Order order) => order.Price * order.Quantity; }
                """;
            await File.WriteAllTextAsync(source, code);
            var restore = await ProcessAsync(directory, "restore", project, "--nologo");
            Assert.True(restore.ExitCode == 0, restore.Output + restore.Error);

            var result = await CliAsync(directory, project);
            Assert.Equal(1, result.ExitCode);
            using (var document = JsonDocument.Parse(result.Output))
            {
                var root = document.RootElement;
                Assert.Equal("findings", root.GetProperty("status").GetString());
                var diagnostic = Assert.Single(root.GetProperty("diagnostics").EnumerateArray());
                Assert.Equal("EO0018", diagnostic.GetProperty("id").GetString());
                Assert.Equal("heuristic", diagnostic.GetProperty("confidence").GetString());
                Assert.Equal("feature-envy", diagnostic.GetProperty("rule").GetString());
            }
            var solution = Path.Combine(directory, "Example.slnx");
            await File.WriteAllTextAsync(solution, "<Solution><Project Path=\"Example.csproj\" /></Solution>");
            Assert.Equal(1, (await CliAsync(directory, solution)).ExitCode);

            await File.WriteAllTextAsync(source, "#pragma warning disable EO0018\n" + code);
            var clean = await CliAsync(directory, project);
            Assert.Equal(0, clean.ExitCode);
            using (var document = JsonDocument.Parse(clean.Output))
                Assert.Equal("clean", document.RootElement.GetProperty("status").GetString());

            await File.WriteAllTextAsync(source, code + "\nclass Broken { MissingType field; }");
            var broken = await CliAsync(directory, project);
            Assert.Equal(2, broken.ExitCode);
            using (var document = JsonDocument.Parse(broken.Output))
            {
                Assert.Equal("failed", document.RootElement.GetProperty("status").GetString());
                Assert.Contains(document.RootElement.GetProperty("errors").EnumerateArray(),
                    error => error.GetProperty("code").GetString() == "CS0246");
            }

            var missing = await CliAsync(directory, Path.Combine(directory, "Missing.csproj"));
            Assert.Equal(2, missing.ExitCode);
            using (var document = JsonDocument.Parse(missing.Output))
                Assert.Equal("input-not-found", document.RootElement.GetProperty("errors")[0].GetProperty("code").GetString());

            var invalid = await CliAsync(directory, project, "--format", "invalid");
            Assert.Equal(2, invalid.ExitCode);
            using (var document = JsonDocument.Parse(invalid.Output))
                Assert.Equal("invalid-arguments", document.RootElement.GetProperty("errors")[0].GetProperty("code").GetString());

            var catalog = await CliAsync(directory, "rules");
            Assert.Equal(0, catalog.ExitCode);
            using (var document = JsonDocument.Parse(catalog.Output))
                Assert.Equal(52, document.RootElement.GetProperty("rules").GetArrayLength());

            const string conditionsConfig = """
                root = true
                [*.cs]
                dotnet_analyzer_diagnostic.category-ElegantObjects.severity = none
                dotnet_diagnostic.EO0019.severity = warning
                """;
            await File.WriteAllTextAsync(source,
                "class C { public bool Valid(bool allowed, int length, int age) => allowed && length > 1 || age > 10; }");
            var configurationPath = Path.Combine(directory, ".editorconfig");
            await File.WriteAllTextAsync(configurationPath, conditionsConfig + "\neo_named_predicates_min_conditions = 4\n");
            Assert.Equal(0, (await CliAsync(directory, project)).ExitCode);
            await File.WriteAllTextAsync(configurationPath, conditionsConfig + "\neo_named_predicates_min_conditions = 3\n");
            var conditions = await CliAsync(directory, project);
            Assert.Equal(1, conditions.ExitCode);
            using (var document = JsonDocument.Parse(conditions.Output))
            {
                var diagnostic = Assert.Single(document.RootElement.GetProperty("diagnostics").EnumerateArray());
                Assert.Equal("EO0019", diagnostic.GetProperty("id").GetString());
                Assert.Equal("name-complex-conditions", diagnostic.GetProperty("rule").GetString());
                Assert.Equal("https://refactoring.guru/decompose-conditional", diagnostic.GetProperty("helpUri").GetString());
                Assert.Contains("short-circuiting", diagnostic.GetProperty("suggestedAction").GetString()!, StringComparison.Ordinal);
            }

            await File.WriteAllTextAsync(configurationPath, """
                root = true
                [*.cs]
                dotnet_analyzer_diagnostic.category-ElegantObjects.severity = none
                dotnet_diagnostic.EO0024.severity = warning
                eo_data_clump_occurrences = 2
                """);
            await File.WriteAllTextAsync(source, """
                class A { public void Run(string street,string city,string zip) {} }
                class B { public void Run(string street,string city,string zip) {} }
                """);
            var clumps = await CliAsync(directory, project);
            Assert.Equal(1, clumps.ExitCode);
            using (var document = JsonDocument.Parse(clumps.Output))
            {
                var diagnostic = Assert.Single(document.RootElement.GetProperty("diagnostics").EnumerateArray());
                Assert.Equal("EO0024", diagnostic.GetProperty("id").GetString());
                Assert.Equal("source", diagnostic.GetProperty("analysisKind").GetString());
                Assert.Single(diagnostic.GetProperty("relatedLocations").EnumerateArray());
            }
            var missingHistory = await CliAsync(directory, project, "--history-commits", "100");
            Assert.Equal(2, missingHistory.ExitCode);
            using (var document = JsonDocument.Parse(missingHistory.Output))
                Assert.Contains(document.RootElement.GetProperty("errors").EnumerateArray(),
                    error => error.GetProperty("code").GetString() == "history-analysis");
            Assert.Equal(2, (await CliAsync(directory, project, "--history-commits", "0")).ExitCode);

            await File.WriteAllTextAsync(configurationPath, """
                root = true
                [*.cs]
                dotnet_analyzer_diagnostic.category-ElegantObjects.severity = none
                dotnet_diagnostic.EO0051.severity = warning
                dotnet_diagnostic.EO0052.severity = warning
                eo_partial_min_code_lines = 1

                [ToolOutput.cs]
                generated_code = true
                """);
            await File.WriteAllTextAsync(source, "partial record Invoice; record Extra;");
            await File.WriteAllTextAsync(Path.Combine(directory, "Invoice.More.cs"), "partial record Invoice;");
            await File.WriteAllTextAsync(Path.Combine(directory, "View.cs"), "partial class View {}");
            await File.WriteAllTextAsync(Path.Combine(directory, "ToolOutput.cs"), "partial class View {} class Metadata {}");
            var layout = await CliAsync(directory, project);
            Assert.Equal(1, layout.ExitCode);
            using (var document = JsonDocument.Parse(layout.Output))
            {
                var diagnostics = document.RootElement.GetProperty("diagnostics").EnumerateArray().ToArray();
                Assert.Equal(2, diagnostics.Length);
                Assert.Contains(diagnostics, d => d.GetProperty("id").GetString() == "EO0051");
                var partial = Assert.Single(diagnostics, d => d.GetProperty("id").GetString() == "EO0052");
                var evidence = partial.GetProperty("evidence").GetString()!;
                Assert.Contains("one-top-level-type", evidence, StringComparison.Ordinal);
                Assert.DoesNotContain("exceed", evidence, StringComparison.Ordinal);
                Assert.Single(partial.GetProperty("relatedLocations").EnumerateArray());
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Task<ProcessResult> CliAsync(string directory, params string[] arguments) =>
        ProcessAsync(directory, [typeof(Feedback).Assembly.Location, .. arguments]);

    private static async Task<ProcessResult> ProcessAsync(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        return new ProcessResult(process.ExitCode, await output, await error);
    }

    private sealed record ProcessResult(int ExitCode, string Output, string Error);
}
