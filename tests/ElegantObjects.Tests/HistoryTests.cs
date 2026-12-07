using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using ElegantObjects.Cli;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class HistoryTests
{
    private static HistorySource Source(string directory, string name, Dictionary<string, string>? severities = null) =>
        new("Example.csproj", Location.Create(CSharpSyntaxTree.ParseText("class C {}", path: Path.Combine(directory, name)),
            new TextSpan(0, 0)), severities ?? []);

    private static HistoryCommit Commit(string id, params HistorySource[] sources) =>
        new(id, sources.Select(source => new HistoryEdit(source.Location.SourceTree!.FilePath, 1, 1)).ToArray());

    [Fact]
    public void Repeated_small_changes_across_five_files_report_shotgun_surgery()
    {
        var directory = Path.GetFullPath(".");
        var sources = Enumerable.Range(0, 5).Select(i => Source(directory, $"Class{i}.cs")).ToArray();
        var commits = Enumerable.Range(0, 3).Select(i => Commit($"commit-{i}", sources)).ToArray();
        var finding = Assert.Single(HistoryAnalyzer.Analyze(commits, sources));
        Assert.Equal("EO0031", finding.Id);
        Assert.Equal("history", finding.AnalysisKind);
        Assert.Equal(4, finding.RelatedLocations.Count);
        Assert.Contains("commit-0", finding.Evidence, StringComparison.Ordinal);
        Assert.Empty(HistoryAnalyzer.Analyze(commits.Take(2).ToArray(), sources));
    }

    [Fact]
    public void Independent_repeated_peer_groups_report_divergent_change()
    {
        var directory = Path.GetFullPath(".");
        var pivot = Source(directory, "Account.cs");
        var billing = Source(directory, "Billing.cs");
        var reporting = Source(directory, "Reporting.cs");
        var commits = Enumerable.Range(0, 3).Select(i => Commit($"billing-{i}", pivot, billing))
            .Concat(Enumerable.Range(0, 3).Select(i => Commit($"reporting-{i}", pivot, reporting))).ToArray();
        var finding = Assert.Single(HistoryAnalyzer.Analyze(commits, [pivot, billing, reporting]));
        Assert.Equal("EO0029", finding.Id);
        Assert.Contains("2 disconnected peer groups", finding.Evidence, StringComparison.Ordinal);
        Assert.Equal(2, finding.RelatedLocations.Count);

        var connected = commits.Append(Commit("joined-responsibility", pivot, billing, reporting)).ToArray();
        Assert.Empty(HistoryAnalyzer.Analyze(connected, [pivot, billing, reporting]));
    }

    [Fact]
    public void Broad_migrations_large_edits_and_unanalyzed_files_are_excluded()
    {
        var directory = Path.GetFullPath(".");
        var sources = Enumerable.Range(0, 31).Select(i => Source(directory, $"File{i}.cs")).ToArray();
        var commits = Enumerable.Range(0, 3).Select(i => Commit($"commit-{i}", sources)).ToArray();
        Assert.Empty(HistoryAnalyzer.Analyze(commits, sources));
        Assert.Empty(HistoryAnalyzer.Analyze(commits, sources.Take(5).ToArray()));
        var large = Enumerable.Range(0, 3).Select(i => new HistoryCommit($"large-{i}",
            sources.Take(5).Select(source => new HistoryEdit(source.Location.SourceTree!.FilePath, 30, 0)).ToArray())).ToArray();
        Assert.Empty(HistoryAnalyzer.Analyze(large, sources));
    }

    [Fact]
    public void History_rules_respect_per_file_severity_and_suppression()
    {
        var directory = Path.GetFullPath(".");
        var sources = Enumerable.Range(0, 5).Select(i =>
            Source(directory, $"Class{i}.cs", new() { ["EO0031"] = "none" })).ToArray();
        var commits = Enumerable.Range(0, 3).Select(i => Commit($"commit-{i}", sources)).ToArray();
        Assert.Empty(HistoryAnalyzer.Analyze(commits, sources));
        sources[0] = sources[0] with { Severities = new Dictionary<string, string> { ["EO0031"] = "suggestion" } };
        Assert.Equal("info", Assert.Single(HistoryAnalyzer.Analyze(commits, sources)).Severity);
    }

    [Fact]
    public void Numstat_parsing_preserves_spaces_tabs_and_newlines_in_paths()
    {
        var root = Path.GetFullPath(".");
        var edits = HistoryAnalyzer.ParseNumstat(root, "1\t2\tpath with spaces.cs\0-\t-\tbinary.cs\0");
        Assert.Equal(Path.Combine(root, "path with spaces.cs"), Assert.Single(edits).Path);
        if (!OperatingSystem.IsWindows())
        {
            var unusual = Assert.Single(HistoryAnalyzer.ParseNumstat(root, "1\t1\twith\ttab\nnewline.cs\0"));
            Assert.Equal(Path.Combine(root, "with\ttab\nnewline.cs"), unusual.Path);
        }
    }

    [Fact]
    public async Task Reads_actual_git_history_without_modifying_the_repository()
    {
        var directory = Path.Combine(Path.GetTempPath(), "opencode", "eo-history-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await Git(directory, "init", "-b", "main");
            var sources = Enumerable.Range(0, 5).Select(i => Source(directory, $"Class {i}.cs")).ToArray();
            for (var revision = 0; revision < 4; revision++)
            {
                for (var index = 0; index < sources.Length; index++)
                    await File.WriteAllTextAsync(sources[index].Location.SourceTree!.FilePath, $"class C{index} {{ public int Value => {revision}; }}\n");
                await Git(directory, "add", ".");
                await Git(directory, "-c", "user.name=Test", "-c", "user.email=test@example.test",
                    "-c", "commit.gpgsign=false", "commit", "-m", $"test: revision {revision}");
            }
            var finding = Assert.Single(await HistoryAnalyzer.RunAsync(directory, sources, 100, CancellationToken.None));
            Assert.Equal("EO0031", finding.Id);
            Assert.Equal("", (await Git(directory, "status", "--porcelain")).Trim());
            Assert.Empty(await HistoryAnalyzer.RunAsync(directory, sources, 2, CancellationToken.None));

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
                dotnet_diagnostic.EO0031.severity = warning
                """);
            await Execute(directory, "dotnet", 0, "restore", project);
            var json = await Execute(directory, "dotnet", 1, typeof(Feedback).Assembly.Location,
                project, "--history-commits", "100");
            using var report = JsonDocument.Parse(json);
            var diagnostic = Assert.Single(report.RootElement.GetProperty("diagnostics").EnumerateArray());
            Assert.Equal("EO0031", diagnostic.GetProperty("id").GetString());
            Assert.Equal("history", diagnostic.GetProperty("analysisKind").GetString());
            Assert.Equal(4, diagnostic.GetProperty("relatedLocations").GetArrayLength());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Task<string> Git(string directory, params string[] arguments) => Execute(directory, "git", 0, arguments);

    private static async Task<string> Execute(string directory, string executable, int expectedExit, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == expectedExit, await error + await output);
        return await output;
    }
}
