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
            {
                var rules = document.RootElement.GetProperty("rules").EnumerateArray().ToArray();
                Assert.Equal(53, rules.Length);
                Assert.Equal(51, rules.Count(rule => rule.GetProperty("enabledByDefault").GetBoolean()));
                Assert.All(rules, rule => Assert.Equal(rule.GetProperty("analysisKind").GetString() == "source",
                    rule.GetProperty("enabledByDefault").GetBoolean()));
            }

            var configurationPath = Path.Combine(directory, ".editorconfig");
            await File.WriteAllTextAsync(configurationPath, """
                root = true
                [*.cs]
                eo_profile = pragmatic
                [Strict.cs]
                eo_profile = strict
                dotnet_diagnostic.EO0048.severity = none
                [Override.cs]
                dotnet_diagnostic.EO0005.severity = warning
                dotnet_diagnostic.EO0048.severity = error
                """);
            await File.WriteAllTextAsync(source, "public record Reply(string Text) { public bool Long() => Text.Length > 20; }");
            var review = await CliAsync(directory, project);
            Assert.True(review.ExitCode == 0, review.Output + review.Error);
            using (var document = JsonDocument.Parse(review.Output))
            {
                var findings = document.RootElement.GetProperty("diagnostics").EnumerateArray().ToArray();
                Assert.Equal(2, findings.Length);
                Assert.All(findings, d => Assert.Equal("info", d.GetProperty("severity").GetString()));
                var finding = Assert.Single(findings, d => d.GetProperty("id").GetString() == "EO0005");
                Assert.Equal("philosophical", finding.GetProperty("category").GetString());
                Assert.Single(findings, d => d.GetProperty("id").GetString() == "EO0048");
            }
            var strict = Path.Combine(directory, "Strict.cs");
            var overridden = Path.Combine(directory, "Override.cs");
            await File.WriteAllTextAsync(strict, "public sealed record Strict(string Text) { public bool Long() => Text.Length > 20; }");
            await File.WriteAllTextAsync(overridden, "public record Override(string Text) { public bool Long() => Text.Length > 20; }");
            var mixed = await CliAsync(directory, project);
            Assert.True(mixed.ExitCode == 1, mixed.Output + mixed.Error);
            using (var document = JsonDocument.Parse(mixed.Output))
            {
                var findings = document.RootElement.GetProperty("diagnostics").EnumerateArray().ToArray();
                Assert.Equal(5, findings.Length);
                Assert.Single(findings, d => d.GetProperty("id").GetString() == "EO0013");
                Assert.Single(findings, d => d.GetProperty("id").GetString() == "EO0005"
                    && d.GetProperty("severity").GetString() == "warning");
                Assert.Single(findings, d => d.GetProperty("id").GetString() == "EO0048"
                    && d.GetProperty("severity").GetString() == "error");
            }
            File.Delete(strict);
            File.Delete(overridden);
            const string conditionsConfig = """
                root = true
                [*.cs]
                dotnet_analyzer_diagnostic.category-ElegantObjects.severity = none
                dotnet_diagnostic.EO0019.severity = warning
                """;
            await File.WriteAllTextAsync(source,
                "class C { public bool Valid(bool allowed, int length, int age) => allowed && length > 1 || age > 10; }");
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

    [Fact]
    public async Task Session_tracks_moves_outside_regressions_api_and_incomplete_passes()
    {
        var directory = Directory.CreateTempSubdirectory("eo-session-");
        try
        {
            var root = directory.FullName;
            var source = directory.CreateSubdirectory("src").FullName;
            await File.WriteAllTextAsync(Path.Combine(root, "Sample.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
                </Project>
                """);
            var first = Path.Combine(source, "First.cs");
            var outside = Path.Combine(root, "Outside.cs");
            const string record = "public sealed record Second(string Name);";
            await File.WriteAllTextAsync(first, "public sealed record First(int Count);\n" + record);
            await File.WriteAllTextAsync(outside, "internal sealed record Outside(First Value);");
            async Task<JsonElement> Run(int exit, params string[] args)
            {
                var result = await CliAsync(root, args);
                Assert.True(result.ExitCode == exit, result.Output + result.Error);
                using var document = JsonDocument.Parse(result.Output);
                return document.RootElement.Clone();
            }
            var baseline = await Run(1, "src", "--restore", "--session", "sample", "--format", "agent");
            Assert.True(baseline.GetProperty("complete").GetBoolean());
            Assert.Equal(2, baseline.GetProperty("coverage").GetProperty("compiledFiles").GetInt32());
            Assert.Equal(1, baseline.GetProperty("coverage").GetProperty("files").GetInt32());
            Assert.Equal(3, baseline.GetProperty("summary").GetProperty("warnings").GetInt32());
            Assert.Equal(2, baseline.GetProperty("groups").GetArrayLength());
            var check = await Run(1, "verify", "--session", "sample", "--incremental", "--preserve-public-api");
            Assert.True(check.GetProperty("coverage").GetProperty("targets")[0].GetProperty("reused").GetBoolean());
            Assert.Equal("no-breaking-change-detected", check.GetProperty("apiCompatibility").GetString());
            var count = check.GetProperty("diagnostics").EnumerateArray().Single(f => f.GetProperty("symbol").GetString() == "First.Count");
            Assert.Equal("Outside", Assert.Single(count.GetProperty("compatibility").GetProperty("knownTypeConsumers").EnumerateArray()).GetString());
            await File.WriteAllTextAsync(first, "public sealed record First(int Count);");
            await File.WriteAllTextAsync(Path.Combine(source, "Second.cs"), record);
            await File.WriteAllTextAsync(outside, "internal sealed record Outside(First Value, int Extra);");
            var moved = await Run(1, "verify", "--session", "sample", "--incremental");
            Assert.False(moved.GetProperty("coverage").GetProperty("targets")[0].GetProperty("reused").GetBoolean());
            var comparison = moved.GetProperty("comparison");
            Assert.Equal(1, comparison.GetProperty("resolved").GetInt32());
            Assert.Equal(1, comparison.GetProperty("moved").GetInt32());
            Assert.Equal(0, comparison.GetProperty("introduced").GetInt32());
            Assert.Equal(1, comparison.GetProperty("outOfScopeRegressions").GetInt32());
            var plan = await Run(1, "plan", "--session", "sample");
            Assert.Equal(2, plan.GetProperty("units").GetArrayLength());
            Assert.Empty((await Run(1, "show", "--session", "sample", "--introduced")).GetProperty("diagnostics").EnumerateArray());
            await File.WriteAllTextAsync(first, "public sealed record First(string Text);");
            var broken = await Run(2, "verify", "--session", "sample", "--preserve-public-api");
            Assert.Equal("breaking-change-detected", broken.GetProperty("apiCompatibility").GetString());
            await File.WriteAllTextAsync(first, "public sealed class First(int count) { public int Count() => count; }");
            var rewrite = await Run(1, "verify", "--session", "sample");
            Assert.Single(rewrite.GetProperty("comparison").GetProperty("potentiallyDisplaced").EnumerateArray());
            await File.WriteAllTextAsync(outside, "class Broken : Unknown {}");
            var incomplete = await Run(2, "verify", "--session", "sample");
            Assert.False(incomplete.GetProperty("complete").GetBoolean());
            Assert.Equal(JsonValueKind.Null, incomplete.GetProperty("comparison").ValueKind);
            var progress = await Run(2, "progress", "--session", "sample");
            Assert.Equal("incomplete", progress.GetProperty("progress").GetString());
            await File.WriteAllTextAsync(outside, "internal sealed record Outside(int Value);");
            await File.WriteAllTextAsync(Path.Combine(root, ".editorconfig"), "root = true\n[*.cs]\neo_profile = pragmatic");
            var changed = await Run(2, "verify", "--session", "sample");
            Assert.Equal("incompatible-baseline", changed.GetProperty("errors")[0].GetProperty("code").GetString());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task Scopes_use_compile_membership_and_include_related_sites_without_duplicates()
    {
        var directory = Directory.CreateTempSubdirectory("eo-scope-");
        try
        {
            var root = directory.FullName;
            var library = directory.CreateSubdirectory("Library");
            await File.WriteAllTextAsync(Path.Combine(library.FullName, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
                  <ItemGroup Condition="'$(Shared)' == 'yes'">
                    <Compile Include="../Linked.cs" Link="Linked.cs" />
                  </ItemGroup>
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(root, "Linked.cs"), """
                namespace Library;
                public sealed record A(int Value);
                public sealed record B(string Name);
                """);
            var result = await CliAsync(root, "Linked.cs:2-2", "--workspace", "Library/App.csproj", "--property", "Shared=yes",
                "--restore", "--framework", "net10.0", "--format", "agent");
            Assert.True(result.ExitCode == 1, result.Output + result.Error);
            using var ranged = JsonDocument.Parse(result.Output);
            Assert.Equal(2, ranged.RootElement.GetProperty("summary").GetProperty("warnings").GetInt32());
            var symbol = await CliAsync(root, "--symbol", "Library.B.Name", "--workspace", "Library/App.csproj",
                "--property", "Shared=yes", "--format", "sarif");
            Assert.True(symbol.ExitCode == 1, symbol.Output + symbol.Error);
            using var sarif = JsonDocument.Parse(symbol.Output);
            Assert.Equal("EO0013", Assert.Single(sarif.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray())
                .GetProperty("ruleId").GetString());
            var excluded = await CliAsync(root, "Linked.cs", "--workspace", "Library/App.csproj");
            Assert.Equal(2, excluded.ExitCode);
            using var failure = JsonDocument.Parse(excluded.Output);
            Assert.Contains(failure.RootElement.GetProperty("errors").EnumerateArray(),
                error => error.GetProperty("code").GetString() == "uncompiled-scope");
        }
        finally
        {
            directory.Delete(true);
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
