using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ElegantObjects.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ElegantObjects.Cli;

internal sealed record TargetStamp(string Project, string Framework, string Configuration, string Sources);

internal sealed record Snapshot(LintReport Report, Finding[] Outside, TargetStamp[] Stamps, string AnalyzerVersion,
    string CliVersion, string? Revision, DateTimeOffset Started, long DurationMs)
{
    internal static readonly string Analyzer = VersionOf(typeof(ElegantObjectsAnalyzer));
    internal static readonly string Cli = VersionOf(typeof(Snapshot));
    private static string VersionOf(Type type) => $"{type.Assembly.GetName().Version}+{type.Module.ModuleVersionId:N}";
    public string ConfigurationFingerprint => FindingIdentity.Hash(string.Join("\n", Stamps.Select(s => s.Configuration)));
    public string SourceFingerprint => FindingIdentity.Hash(string.Join("\n", Stamps.Select(s => s.Sources)));

    internal bool Compatible(Snapshot other) =>
        AnalyzerVersion == other.AnalyzerVersion && CliVersion == other.CliVersion &&
        ConfigurationFingerprint == other.ConfigurationFingerprint &&
        Report.Coverage is { } before && other.Report.Coverage is { } after &&
        before.Workspace.SequenceEqual(after.Workspace) && before.Scope.SequenceEqual(after.Scope);
}

/// <summary>Re-evaluate MSBuild on every invocation. Reuse EO diagnostics only for identical
/// inputs, including generated trees, references and transitive source projects.</summary>
internal sealed class InputStamps
{
    private readonly Dictionary<ProjectId, TargetStamp> stamps = [];
    private readonly Dictionary<string, string> assemblies = new(ScopeResolver.Paths);

    internal static string Framework(Project project) =>
        project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.TargetFramework", out var framework)
            ? framework : "unknown";

    internal async Task<TargetStamp> Create(Project project, Compilation compilation, CancellationToken token)
    {
        if (stamps.TryGetValue(project.Id, out var existing))
            return existing;
        var configuration = new List<string> { project.FilePath!, Framework(project), compilation.AssemblyName!,
            compilation.Options.GeneralDiagnosticOption.ToString(), compilation.Options.NullableContextOptions.ToString(),
            compilation.Options.WarningLevel.ToString(), compilation.Options.OutputKind.ToString() };
        if (project.ParseOptions is CSharpParseOptions parse)
        {
            configuration.Add(parse.LanguageVersion.ToString());
            configuration.AddRange(parse.PreprocessorSymbolNames.Order(StringComparer.Ordinal));
        }
        configuration.AddRange(compilation.Options.SpecificDiagnosticOptions.OrderBy(o => o.Key, StringComparer.Ordinal)
            .Select(o => o.Key + "=" + o.Value));
        foreach (var config in project.AnalyzerConfigDocuments.OrderBy(d => d.FilePath, StringComparer.Ordinal))
            configuration.Add(config.FilePath + ":" + Convert.ToHexString((await config.GetTextAsync(token)).GetChecksum().AsSpan()));
        var content = new List<string>();
        foreach (var tree in compilation.SyntaxTrees)
            content.Add(tree.FilePath + ":" + Convert.ToHexString(tree.GetText(token).GetChecksum().AsSpan()));
        foreach (var reference in project.MetadataReferences.OfType<PortableExecutableReference>())
        {
            if (reference.FilePath is not { } path)
            {
                content.Add(Guid.NewGuid().ToString());
                continue;
            }
            if (!assemblies.TryGetValue(path, out var hash))
            {
                await using var stream = File.OpenRead(path);
                hash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(stream, token));
                assemblies.Add(path, hash);
            }
            content.Add(path + ":" + hash + ":" + string.Join(",", reference.Properties.Aliases));
        }
        foreach (var reference in project.ProjectReferences)
        {
            if (project.Solution.GetProject(reference.ProjectId) is { } dependency &&
                await dependency.GetCompilationAsync(token) is { } referenced)
            {
                var stamp = await Create(dependency, referenced, token);
                content.Add(stamp.Configuration + stamp.Sources + string.Join(",", reference.Aliases));
            }
            else
                content.Add(Guid.NewGuid().ToString());
        }
        var result = new TargetStamp(project.FilePath!, Framework(project),
            FindingIdentity.Hash(string.Join('\0', configuration)), FindingIdentity.Hash(string.Join('\0', content)));
        stamps.Add(project.Id, result);
        return result;
    }
}
