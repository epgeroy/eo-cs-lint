using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ElegantObjects.Analyzers;
using Microsoft.CodeAnalysis;

namespace ElegantObjects.Cli;

public sealed record HistorySource(string Project, Location Location, IReadOnlyDictionary<string, string> Severities);
public sealed record HistoryEdit(string Path, int Added, int Deleted);
public sealed record HistoryCommit(string Id, IReadOnlyList<HistoryEdit> Edits);

/// <summary>Bounded, read-only Git analysis. Findings describe co-change evidence, not inferred intent.</summary>
public static class HistoryAnalyzer
{
    public static async Task<IReadOnlyList<Finding>> RunAsync(string directory, IReadOnlyList<HistorySource> sources,
        int maximumCommits, CancellationToken cancellationToken)
    {
        if (maximumCommits is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(maximumCommits), "History window must be between 1 and 1000 commits.");
        var root = (await Git(directory, cancellationToken, "rev-parse", "--show-toplevel")).TrimEnd('\r', '\n');
        var hashes = (await Git(root, cancellationToken, "log", "--no-merges",
            "--max-count=" + maximumCommits.ToString(CultureInfo.InvariantCulture), "--format=%H", "HEAD", "--"))
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var commits = new List<HistoryCommit>();
        foreach (var hash in hashes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var output = await Git(root, cancellationToken, "diff-tree", "--root", "--no-commit-id", "-r",
                "--numstat", "-z", "--no-renames", "--diff-filter=M", hash, "--");
            commits.Add(new HistoryCommit(hash, ParseNumstat(root, output)));
        }
        return Analyze(commits, sources, cancellationToken);
    }

    public static IReadOnlyList<HistoryEdit> ParseNumstat(string root, string output)
    {
        var edits = new List<HistoryEdit>();
        foreach (var record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var first = record.IndexOf('\t');
            var second = first < 0 ? -1 : record.IndexOf('\t', first + 1);
            if (second < 0 || !int.TryParse(record.AsSpan(0, first), out var added)
                || !int.TryParse(record.AsSpan(first + 1, second - first - 1), out var deleted))
                continue; // Binary changes have '-' line counts.
            var path = record[(second + 1)..];
            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                edits.Add(new HistoryEdit(Path.GetFullPath(Path.Combine(root, path)), added, deleted));
        }
        return edits;
    }

    public static IReadOnlyList<Finding> Analyze(IReadOnlyList<HistoryCommit> history,
        IReadOnlyList<HistorySource> sources, CancellationToken cancellationToken = default)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = sources.GroupBy(source => Path.GetFullPath(source.Location.SourceTree!.FilePath), comparer)
            .ToDictionary(group => group.Key, group => group.OrderBy(source => source.Project, StringComparer.Ordinal).First(), comparer);
        var commits = history.Where(commit => commit.Edits.Count <= 30)
            .Select(commit => new HistoryCommit(commit.Id, commit.Edits.Where(edit => files.ContainsKey(edit.Path)).ToArray()))
            .Where(commit => commit.Edits.Count >= 2 && commit.Edits.All(edit => edit.Added + edit.Deleted is > 0 and <= 20))
            .ToArray();
        var findings = new List<Finding>();

        // A repeated exact set avoids implying that unrelated large commits represent one change.
        foreach (var group in commits.Where(commit => commit.Edits.Count >= 5)
            .GroupBy(commit => string.Join("\0", commit.Edits.Select(edit => edit.Path).OrderBy(path => path, comparer)))
            .Where(group => group.Select(commit => commit.Id).Distinct().Count() >= 3))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var paths = group.First().Edits.Select(edit => edit.Path).OrderBy(path => path, comparer).ToArray();
            Add(HistoryRuleCatalog.ShotgunSurgery, paths,
                $"{group.Count()} commits modify the same {paths.Length} analyzed C# files with at most 20 changed lines per file. Commits: {Hashes(group)}. Files: {string.Join(", ", paths.Select(Path.GetFileName))}.",
                files, findings);
        }

        foreach (var pivot in files.Keys.OrderBy(path => path, comparer))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var touching = commits.Where(commit => commit.Edits.Count <= 10 && commit.Edits.Any(edit => comparer.Equals(edit.Path, pivot))).ToArray();
            if (touching.Length < 6)
                continue;
            var graph = new Dictionary<string, HashSet<string>>(comparer);
            foreach (var commit in touching)
            {
                var peers = commit.Edits.Select(edit => edit.Path).Where(path => !comparer.Equals(path, pivot)).ToArray();
                foreach (var peer in peers)
                {
                    if (!graph.TryGetValue(peer, out var neighbors))
                        graph[peer] = neighbors = new HashSet<string>(comparer);
                    neighbors.UnionWith(peers);
                }
            }
            var remaining = new HashSet<string>(graph.Keys, comparer);
            var independent = new List<(HashSet<string> Files, HistoryCommit[] Commits)>();
            while (remaining.Count != 0)
            {
                var component = new HashSet<string>(comparer);
                var pending = new Stack<string>();
                pending.Push(remaining.OrderBy(path => path, comparer).First());
                while (pending.Count != 0)
                {
                    var peer = pending.Pop();
                    if (!component.Add(peer))
                        continue;
                    remaining.Remove(peer);
                    foreach (var neighbor in graph[peer])
                        pending.Push(neighbor);
                }
                var evidence = touching.Where(commit => commit.Edits.Any(edit => component.Contains(edit.Path))).ToArray();
                if (evidence.Select(commit => commit.Id).Distinct().Count() >= 3)
                    independent.Add((component, evidence));
            }
            if (independent.Count < 2)
                continue;
            var groups = string.Join("; ", independent.Select(group =>
                $"[{string.Join(", ", group.Files.OrderBy(path => path, comparer).Select(Path.GetFileName))}] in commits {Hashes(group.Commits)}"));
            Add(HistoryRuleCatalog.DivergentChange, new[] { pivot }.Concat(independent.SelectMany(group => group.Files)).ToArray(),
                $"File '{Path.GetFileName(pivot)}' repeatedly co-changes with {independent.Count} disconnected peer groups, each supported by at least 3 commits: {groups}.",
                files, findings, requireFirst: true);
        }
        return findings;
    }

    private static string Hashes(IEnumerable<HistoryCommit> commits) =>
        string.Join(", ", commits.Select(commit => commit.Id).Distinct().OrderBy(id => id, StringComparer.Ordinal));

    private static void Add(RuleDefinition definition, string[] paths, string evidence,
        Dictionary<string, HistorySource> sources, List<Finding> findings, bool requireFirst = false)
    {
        string Severity(HistorySource source) => source.Severities.TryGetValue(definition.Descriptor.Id, out var severity) ? severity : "warning";
        var candidates = requireFirst ? paths.Take(1) : paths;
        var anchor = candidates.Select(path => sources[path]).FirstOrDefault(source => Severity(source) is not ("none" or "silent"));
        if (anchor == null)
            return;
        var diagnostic = definition.Report(anchor.Location, evidence, "heuristic",
            paths.Select(path => sources[path].Location).Where(location => location != anchor.Location));
        var severity = Severity(anchor) switch { "suggestion" => "info", "error" => "error", _ => "warning" };
        findings.Add(Feedback.FromDiagnostic(anchor.Project, diagnostic) with { Severity = severity });
    }

    internal static async Task<string> Git(string directory, CancellationToken cancellationToken, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Git.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw;
        }
        var text = await output;
        var failure = await error;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Git history analysis failed: {failure.Trim()}");
        return text;
    }
}
