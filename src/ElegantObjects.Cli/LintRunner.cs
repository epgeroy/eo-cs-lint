using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ElegantObjects.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.MSBuild;

namespace ElegantObjects.Cli;

public static class LintRunner
{
    public static async Task<LintReport> RunAsync(string path, string? framework, CancellationToken cancellationToken, int historyCommits = 0)
    {
        var request = new AnalysisRequest([Path.GetFullPath(path)], null, framework, historyCommits, [], null, null, Directory.GetCurrentDirectory());
        try
        {
            return (await Analyze(request, false, null, null, cancellationToken)).Report;
        }
        catch (InputException exception)
        {
            return Feedback.Report([], [new ToolError(exception.Code, exception.Message)]);
        }
    }

    internal static async Task<Snapshot> Analyze(AnalysisRequest request, bool restore, Snapshot? previous,
        ApiCheck? api, CancellationToken cancellationToken, bool recordSnapshot = false)
    {
        var started = DateTimeOffset.UtcNow;
        var clock = Stopwatch.StartNew();
        var scope = await ScopeResolver.Resolve(request, cancellationToken);
        var path = scope.Workspaces[0];
        var historyCommits = request.HistoryCommits;
        var properties = new Dictionary<string, string>(request.Properties, StringComparer.OrdinalIgnoreCase);
        if (request.Framework != null)
            properties["TargetFramework"] = request.Framework;
        if (restore)
            foreach (var file in scope.Workspaces)
                await DotNet.Run(request.Directory, cancellationToken, ["restore", file,
                    .. request.Properties.Select(pair => $"-p:{pair.Key}={pair.Value}")]);
        using var workspace = MSBuildWorkspace.Create(properties);
        workspace.SkipUnrecognizedProjects = true;
        var errors = new ConcurrentBag<ToolError>();
        if (scope.IsSolution)
            await workspace.OpenSolutionAsync(path, cancellationToken: cancellationToken);
        else
            foreach (var file in scope.Workspaces)
                if (!workspace.CurrentSolution.Projects.Any(p => ScopeResolver.Paths.Equals(file, p.FilePath)))
                    await workspace.OpenProjectAsync(file, cancellationToken: cancellationToken);

        var findings = new List<Finding>();
        var historySources = new List<HistorySource>();
        var targets = new List<ProjectCoverage>();
        var inputs = new InputStamps();
        var stamps = new List<TargetStamp>();
        var projects = workspace.CurrentSolution.Projects.Where(project => project.Language == LanguageNames.CSharp &&
            (scope.IsSolution || scope.Workspaces.Contains(project.FilePath!, ScopeResolver.Paths)) && scope.Candidate(project));
        foreach (var project in projects.OrderBy(project => project.FilePath, StringComparer.Ordinal)
            .ThenBy(project => project.Name, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var projectPath = project.FilePath ?? project.Name;
            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation == null)
            {
                errors.Add(new ToolError("compilation-unavailable", "Roslyn could not create a compilation.", projectPath));
                continue;
            }
            var counts = scope.Register(projectPath, compilation, cancellationToken);
            if (scope.Filtered && counts.Matched == 0)
                continue;
            var framework = InputStamps.Framework(project);
            if (request.Framework != null && (!string.Equals(framework, request.Framework, StringComparison.OrdinalIgnoreCase)
                || !await DeclaresFramework(request, projectPath, cancellationToken)))
            {
                errors.Add(new ToolError("framework-mismatch", $"Cannot load declared target {request.Framework}.", projectPath));
                continue;
            }
            var stamp = recordSnapshot ? await inputs.Create(project, compilation, cancellationToken) : null;
            if (stamp != null)
                stamps.Add(stamp);
            var reuse = stamp != null && previous is { Report.Complete: true } && previous.AnalyzerVersion == Snapshot.Analyzer &&
                previous.CliVersion == Snapshot.Cli && previous.Stamps.Contains(stamp);
            targets.Add(new ProjectCoverage(projectPath, framework, counts.Compiled, counts.Matched) { Reused = reuse });
            foreach (var diagnostic in compilation.GetDiagnostics(cancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error))
                errors.Add(new ToolError(diagnostic.Id, diagnostic.GetMessage(), projectPath, Feedback.Source(diagnostic.Location)));

            if (api != null && errors.IsEmpty)
            {
                try
                {
                    await api.Add(compilation, stamp!, cancellationToken);
                }
                catch (InputException exception)
                {
                    errors.Add(new ToolError(exception.Code, exception.Message, projectPath));
                }
            }
            if (reuse)
                findings.AddRange(previous!.Report.Diagnostics.Concat(previous.Outside)
                    .Where(f => f.AnalysisKind == "source" && f.Project == projectPath && f.Framework == framework)
                    .Select(f => f with { State = null, LocationChanged = false }));
            else
            {
                var local = new List<Finding>();
                var options = new CompilationWithAnalyzersOptions(project.AnalyzerOptions,
                    onAnalyzerException: (exception, _, diagnostic) =>
                        errors.Add(new ToolError(diagnostic.Id, exception.Message, projectPath)),
                    concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false);
                var diagnostics = await compilation.WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(new ElegantObjectsAnalyzer()), options)
                    .GetAnalyzerDiagnosticsAsync(cancellationToken);
                foreach (var diagnostic in diagnostics)
                {
                    if (diagnostic.Id == "AD0001")
                        errors.Add(new ToolError(diagnostic.Id, diagnostic.GetMessage(), projectPath));
                    else if (!diagnostic.IsSuppressed && diagnostic.Severity != DiagnosticSeverity.Hidden)
                        local.Add(FindingIdentity.Describe(Feedback.FromDiagnostic(projectPath, diagnostic),
                            compilation, diagnostic, framework, cancellationToken));
                }
                var contracts = new ContractEvidenceIndex(compilation, local, cancellationToken);
                findings.AddRange(local.Select(contracts.Enrich));
            }
            if (historyCommits > 0)
                foreach (var document in project.Documents)
                {
                    var tree = await document.GetSyntaxTreeAsync(cancellationToken);
                    if (tree == null || document.FilePath == null || Generated(tree, cancellationToken))
                        continue;
                    var severities = new Dictionary<string, string>();
                    var configuration = project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GetOptions(tree);
                    foreach (var definition in HistoryRuleCatalog.Definitions)
                    {
                        var id = definition.Descriptor.Id;
                        var provider = compilation.Options.SyntaxTreeOptionsProvider;
                        if (provider != null
                            && (provider.TryGetDiagnosticValue(tree, id, cancellationToken, out var effective)
                                || provider.TryGetGlobalDiagnosticValue(id, cancellationToken, out effective))
                            && effective != ReportDiagnostic.Default)
                            severities[id] = Severity(effective);
                        else if (configuration.TryGetValue("dotnet_diagnostic." + id + ".severity", out var severity)
                            || configuration.TryGetValue("dotnet_analyzer_diagnostic.category-ElegantObjects.severity", out severity)
                            || configuration.TryGetValue("dotnet_analyzer_diagnostic.severity", out severity))
                            severities[id] = severity;
                        else if (compilation.Options.SpecificDiagnosticOptions.TryGetValue(id, out var configured))
                            severities[id] = Severity(configured);
                    }
                    historySources.Add(new HistorySource(projectPath, Location.Create(tree, new Microsoft.CodeAnalysis.Text.TextSpan(0, 0)), severities));
                }
        }
        var workspaceDiagnostics = workspace.Diagnostics;
        var skippedProjects = scope.IsSolution && (targets.Count == 0 || !workspaceDiagnostics.IsEmpty)
            ? await SolutionProjectSkips.ReadAsync(path, cancellationToken) : null;
        // Roslyn reports skipped solution entries as failures, even for build-only
        // ProjectReferences. Other diagnostics can indicate incomplete C# semantics.
        foreach (var diagnostic in workspaceDiagnostics)
            if (skippedProjects?.IsExpected(diagnostic) != true)
                errors.Add(new ToolError("workspace-load", diagnostic.Message));
        foreach (var error in scope.Errors())
            errors.Add(error);
        if (targets.Count == 0 && errors.IsEmpty && (api != null || skippedProjects?.OnlyNonCSharpProjects != true))
            errors.Add(new ToolError("no-csharp-projects", "The input contains no C# projects."));
        if (historyCommits > 0 && targets.Count > 0)
        {
            try
            {
                var history = await HistoryAnalyzer.RunAsync(Path.GetDirectoryName(path)!, historySources, historyCommits, cancellationToken);
                findings.AddRange(history.Select(finding => FindingIdentity.Identify(finding, "history",
                    string.Join('\0', finding.RelatedLocations.Prepend(finding.Location!).Select(l => l.Path)))));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                errors.Add(new ToolError("history-analysis", exception.Message));
            }
        }
        var report = Feedback.Report(findings.Where(scope.Includes), errors) with
        {
            Coverage = new Coverage(scope.Workspaces, scope.Scope, targets.ToArray(), scope.Files),
        };
        string? revision = null;
        try
        {
            if (stamps.Count != 0)
                revision = (await HistoryAnalyzer.Git(Path.GetDirectoryName(path)!, cancellationToken, "rev-parse", "HEAD")).Trim();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Git metadata is optional for source-only analyses.
        }
        return new Snapshot(report, Feedback.Report(findings.Where(f => !scope.Includes(f)), []).Diagnostics.ToArray(),
            stamps.ToArray(), Snapshot.Analyzer, Snapshot.Cli, revision, started, clock.ElapsedMilliseconds);
    }

    private static async Task<bool> DeclaresFramework(AnalysisRequest request, string project, CancellationToken token)
    {
        // TargetFramework is a global MSBuild property, so the forced value alone cannot
        // establish whether this target actually exists in the unforced project.
        var properties = await DotNet.Run(request.Directory, token, ["msbuild", project, "-nologo",
            "-getProperty:TargetFramework,TargetFrameworks", .. request.Properties.Select(p => $"-p:{p.Key}={p.Value}")]);
        using var document = JsonDocument.Parse(properties);
        return document.RootElement.GetProperty("Properties").EnumerateObject()
            .SelectMany(property => property.Value.GetString()!.Split(';', StringSplitOptions.TrimEntries))
            .Contains(request.Framework, StringComparer.OrdinalIgnoreCase);
    }

    internal static bool Generated(SyntaxTree tree, CancellationToken token)
    {
        var header = tree.GetRoot(token).GetLeadingTrivia().ToFullString();
        return tree.FilePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || tree.FilePath.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)
            || tree.FilePath.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)
            || header.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase)
            || header.Contains("<autogenerated", StringComparison.OrdinalIgnoreCase);
    }

    private static string Severity(ReportDiagnostic severity) => severity switch
    {
        ReportDiagnostic.Suppress => "none", ReportDiagnostic.Hidden => "silent",
        ReportDiagnostic.Info => "suggestion", ReportDiagnostic.Error => "error", _ => "warning",
    };
}
