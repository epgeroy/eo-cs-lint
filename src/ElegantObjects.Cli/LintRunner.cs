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
    public static async Task<LintReport> RunAsync(string path, string? framework, CancellationToken cancellationToken)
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
        var errors = new ConcurrentBag<ToolError>();
        using var workspaceFailures = workspace.RegisterWorkspaceFailedHandler(args =>
        {
            // Even a warning can mean missing references and incomplete semantic analysis.
            errors.Add(new ToolError("workspace-load", args.Diagnostic.Message));
        });
        IEnumerable<Project> projects;
        if (extension == ".csproj")
            projects = [await workspace.OpenProjectAsync(path, cancellationToken: cancellationToken)];
        else
            projects = (await workspace.OpenSolutionAsync(path, cancellationToken: cancellationToken)).Projects;

        var findings = new List<Finding>();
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
        }
        if (analyzed == 0)
            errors.Add(new ToolError("no-csharp-projects", "The input contains no C# projects."));
        return Feedback.Report(findings, errors);
    }
}
