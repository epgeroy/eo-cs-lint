using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ElegantObjects.Cli;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class CliIntegrationTests
{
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
                Assert.Equal(18, document.RootElement.GetProperty("rules").GetArrayLength());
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
