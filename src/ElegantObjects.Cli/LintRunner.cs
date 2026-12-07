using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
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
        path = Path.GetFullPath(path);
        if (!File.Exists(path))
            return Feedback.Report([], [new ToolError("input-not-found", $"Input does not exist: {path}")]);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not ".csproj" and not ".sln" and not ".slnx")
            return Feedback.Report([], [new ToolError("unsupported-input", "Specify a .csproj, .sln, or .slnx file.")]);

        var properties = new Dictionary<string, string>();
        if (framework != null)
            properties["TargetFramework"] = framework;
        using var workspace = MSBuildWorkspace.Create(properties);
        workspace.SkipUnrecognizedProjects = true;
        var errors = new ConcurrentBag<ToolError>();
        IEnumerable<Project> projects;
        if (extension == ".csproj")
            projects = [await workspace.OpenProjectAsync(path, cancellationToken: cancellationToken)];
        else
            projects = (await workspace.OpenSolutionAsync(path, cancellationToken: cancellationToken)).Projects;

        var findings = new List<Finding>();
        var historySources = new List<HistorySource>();
        var analyzed = 0;
        foreach (var project in projects.Where(project => project.Language == LanguageNames.CSharp)
            .OrderBy(project => project.FilePath, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            analyzed++;
            var projectPath = project.FilePath ?? project.Name;
            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation == null)
            {
                errors.Add(new ToolError("compilation-unavailable", "Roslyn could not create a compilation.", projectPath));
                continue;
            }
            foreach (var diagnostic in compilation.GetDiagnostics(cancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error))
                errors.Add(new ToolError(diagnostic.Id, diagnostic.GetMessage(), projectPath, Feedback.Source(diagnostic.Location)));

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
                    findings.Add(Feedback.FromDiagnostic(projectPath, diagnostic));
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
        var skippedProjects = extension != ".csproj" && (analyzed == 0 || !workspaceDiagnostics.IsEmpty)
            ? await SolutionProjectSkips.ReadAsync(path, cancellationToken) : null;
        // Roslyn reports skipped solution entries as failures, even for build-only
        // ProjectReferences. Other diagnostics can indicate incomplete C# semantics.
        foreach (var diagnostic in workspaceDiagnostics)
            if (skippedProjects?.IsExpected(diagnostic) != true)
                errors.Add(new ToolError("workspace-load", diagnostic.Message));
        if (analyzed == 0 && skippedProjects?.OnlyNonCSharpProjects != true)
            errors.Add(new ToolError("no-csharp-projects", "The input contains no C# projects."));
        if (historyCommits > 0 && analyzed > 0)
        {
            try
            {
                findings.AddRange(await HistoryAnalyzer.RunAsync(Path.GetDirectoryName(path)!, historySources, historyCommits, cancellationToken));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                errors.Add(new ToolError("history-analysis", exception.Message));
            }
        }
        return Feedback.Report(findings, errors);
    }

    private static bool Generated(SyntaxTree tree, CancellationToken token) =>
        tree.FilePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
        || tree.FilePath.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)
        || tree.GetRoot(token).GetLeadingTrivia().ToFullString().Contains("<auto-generated", StringComparison.OrdinalIgnoreCase);

    private static string Severity(ReportDiagnostic severity) => severity switch
    {
        ReportDiagnostic.Suppress => "none", ReportDiagnostic.Hidden => "silent",
        ReportDiagnostic.Info => "suggestion", ReportDiagnostic.Error => "error", _ => "warning",
    };
}
