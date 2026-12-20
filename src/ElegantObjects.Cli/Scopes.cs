using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace ElegantObjects.Cli;

internal sealed record AnalysisRequest(string[] Inputs, string? Workspace, string? Framework,
    int HistoryCommits, Dictionary<string, string> Properties, string? Symbol, string? Git, string Directory);

internal sealed class InputException(string code, string message) : ArgumentException(message)
{
    internal string Code => code;
}

internal sealed record SourceScope(string Path, bool Directory, int First = 1, int Last = int.MaxValue)
{
    internal bool Includes(string file) => Directory
        ? file.StartsWith(System.IO.Path.EndsInDirectorySeparator(Path) ? Path : Path + System.IO.Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
        : ScopeResolver.Paths.Equals(Path, file);

    internal bool Intersects(SourceLocation location) => Includes(location.Path.Replace('/', System.IO.Path.DirectorySeparatorChar))
        && location.Start.Line <= Last && (location.End.Line > First ||
            location.End.Line == First && (location.End.Column > 1 || location.Length == 0));

    internal string Display => Last == int.MaxValue ? Path : $"{Path}:{First}-{Last}";
}

internal sealed class ScopeResolver
{
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly List<SourceScope> sources = [];
    private readonly HashSet<SourceScope> matched = [];
    private readonly HashSet<string> files = new(Paths);
    private readonly List<(string Project, string Path, TextSpan Span)> declarations = [];
    private readonly HashSet<string> symbols = new(StringComparer.Ordinal);
    private string? symbol;
    internal string[] Workspaces { get; private set; } = [];
    internal bool IsSolution => Workspaces.Length == 1 && !IsProject(Workspaces[0]);
    internal bool Filtered => sources.Count != 0 || symbol != null;
    internal string[] Files => files.Order(Paths).ToArray();
    internal string[] Scope => sources.Select(s => s.Display).Append(symbol).OfType<string>().Order(Paths).ToArray();

    internal static async Task<ScopeResolver> Resolve(AnalysisRequest request, CancellationToken token)
    {
        var result = new ScopeResolver { symbol = request.Symbol };
        var inputs = request.Inputs.ToList();
        if (request.Git != null)
            inputs.AddRange(await ChangedFiles(request.Directory, request.Git, token));
        var workspaces = new HashSet<string>(Paths);
        if (request.Workspace != null)
            workspaces.Add(Workspace(request.Workspace));
        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
            {
                result.sources.Add(new SourceScope(Path.TrimEndingDirectorySeparator(input), true));
                continue;
            }
            var range = Regex.Match(input, @"^(.+\.cs):(\d+)-(\d+)$", RegexOptions.IgnoreCase);
            var file = range.Success ? range.Groups[1].Value : input;
            if (!File.Exists(file))
                throw new InputException("input-not-found", $"Input does not exist: {file}");
            if (range.Success)
            {
                if (!int.TryParse(range.Groups[2].Value, out var first) || !int.TryParse(range.Groups[3].Value, out var last)
                    || first < 1 || last < first)
                    throw new InputException("invalid-range", $"Invalid line range: {input}");
                result.sources.Add(new SourceScope(file, false, first, last));
            }
            else if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                result.sources.Add(new SourceScope(file, false));
            else
                workspaces.Add(Workspace(file));
        }
        if (workspaces.Count == 0)
        {
            foreach (var directory in result.sources.Select(source => source.Directory ? source.Path : Path.GetDirectoryName(source.Path)!)
                .DefaultIfEmpty(request.Directory).Distinct(Paths))
                workspaces.UnionWith(Discover(directory, token));
        }
        if (workspaces.Count == 0)
            throw new InputException("workspace-not-found", "No C# workspace found. Specify --workspace <project or solution>.");
        if (workspaces.Count > 1 && workspaces.Any(path => !IsProject(path)))
            throw new InputException("ambiguous-workspace", "Multiple workspaces found. Specify --workspace <project or solution>.");
        result.Workspaces = workspaces.Order(Paths).ToArray();
        return result;
    }

    private static bool IsProject(string path) => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);

    private static string Workspace(string path)
    {
        if (!File.Exists(path))
            throw new InputException("input-not-found", $"Workspace does not exist: {path}");
        if (Path.GetExtension(path).ToLowerInvariant() is not (".sln" or ".slnx" or ".csproj"))
            throw new InputException("unsupported-input", $"Unsupported input: {path}");
        return path;
    }

    private static IEnumerable<string> Discover(string directory, CancellationToken token)
    {
        string? projectRoot = null;
        for (var parent = new DirectoryInfo(directory); parent != null; parent = parent.Parent)
        {
            token.ThrowIfCancellationRequested();
            var solutions = parent.EnumerateFiles().Where(file => file.Extension.ToLowerInvariant() is ".sln" or ".slnx")
                .Select(file => file.FullName).ToArray();
            if (solutions.Length > 0)
                return solutions;
            if (parent.EnumerateFiles("*.csproj").Any())
                projectRoot ??= parent.FullName;
            if (Directory.Exists(Path.Combine(parent.FullName, ".git")) || File.Exists(Path.Combine(parent.FullName, ".git")))
                return Projects(parent.FullName, token);
        }
        return Projects(projectRoot ?? directory, token);
    }

    private static IEnumerable<string> Projects(string directory, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var path in Directory.EnumerateFiles(directory, "*.csproj"))
            yield return path;
        foreach (var folder in Directory.EnumerateDirectories(directory))
        {
            if (Path.GetFileName(folder) is "bin" or "obj" or ".git" or ".vs" or "node_modules" or "TestResults"
                || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                continue;
            foreach (var path in Projects(folder, token))
                yield return path;
        }
    }

    private static async Task<string[]> ChangedFiles(string directory, string mode, CancellationToken token)
    {
        var root = (await HistoryAnalyzer.Git(directory, token, "rev-parse", "--show-toplevel")).TrimEnd('\r', '\n');
        async Task<string[]> Git(params string[] arguments) =>
            (await HistoryAnalyzer.Git(root, token, arguments)).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var staged = mode == "staged";
        var revision = staged ? "--cached" : mode == "changed" ? "HEAD" :
            (await HistoryAnalyzer.Git(root, token, "rev-parse", "--verify", "--end-of-options", mode + "^{commit}")).Trim();
        var names = await Git("diff", "--name-only", "-z", "--diff-filter=ACMRT", revision, "--", "*.cs");
        if (staged && names.Intersect(await Git("diff", "--name-only", "-z", "--"), Paths).Any())
            throw new InputException("partial-staging", "Staged C# files also have unstaged changes. Analyze a consistent working copy.");
        if (!staged)
        {
            var untracked = await Git("ls-files", "--others", "--exclude-standard", "-z", "--", "*.cs");
            names = names.Concat(untracked.Where(name => !name.Split('/').Any(part => part is "bin" or "obj"))).ToArray();
        }
        if (names.Length == 0)
            throw new InputException("empty-scope", "No changed C# files to analyze.");
        return names.Select(name => Path.GetFullPath(name, root)).ToArray();
    }

    internal bool Candidate(Project project) => sources.Count == 0 || project.Documents.Any(document =>
        document.FilePath != null && sources.Any(scope => scope.Includes(document.FilePath)));

    internal (int Compiled, int Matched) Register(string project, Compilation compilation, CancellationToken token)
    {
        if (symbol != null)
        {
            foreach (var candidate in compilation.GetSymbolsWithName(name => symbol.Contains(name, StringComparison.Ordinal),
                SymbolFilter.TypeAndMember, token))
            {
                var display = candidate.ToDisplayString();
                if (display != symbol && display.Split('(')[0] != symbol && candidate.GetDocumentationCommentId() != symbol)
                    continue;
                foreach (var reference in candidate.DeclaringSyntaxReferences)
                {
                    var path = reference.SyntaxTree.FilePath;
                    if (sources.Count != 0 && !sources.Any(scope => scope.Includes(path)))
                        continue;
                    declarations.Add((project, path, reference.Span));
                    symbols.Add(display);
                }
            }
        }
        var compiled = 0;
        var count = 0;
        foreach (var tree in compilation.SyntaxTrees)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(tree.FilePath) || LintRunner.Generated(tree, token)
                || compilation.Options.SyntaxTreeOptionsProvider?.IsGenerated(tree, token) == GeneratedKind.MarkedGenerated)
                continue;
            compiled++;
            if (symbol != null && !declarations.Any(entry => entry.Project == project && Paths.Equals(entry.Path, tree.FilePath)))
                continue;
            var included = sources.Count == 0;
            foreach (var scope in sources.Where(scope => scope.Includes(tree.FilePath)))
            {
                if (scope.Last != int.MaxValue && scope.Last > tree.GetText(token).Lines.Count)
                    throw new InputException("invalid-range", $"Range exceeds the source file: {scope.Display}");
                matched.Add(scope);
                included = true;
            }
            if (included)
            {
                count++;
                files.Add(tree.FilePath);
            }
        }
        return (compiled, count);
    }

    internal bool Includes(Finding finding)
    {
        if (!Filtered)
            return true;
        return finding.RelatedLocations.Prepend(finding.Location).OfType<SourceLocation>().Any(location =>
            (sources.Count == 0 || sources.Any(scope => scope.Intersects(location))) &&
            (symbol == null || declarations.Any(declaration => Paths.Equals(declaration.Project, finding.Project)
                && Paths.Equals(declaration.Path, location.Path.Replace('/', Path.DirectorySeparatorChar))
                && declaration.Span.IntersectsWith(new TextSpan(location.Offset, location.Length)))));
    }

    internal IEnumerable<ToolError> Errors()
    {
        if (symbol != null && (symbols.Count != 1 || files.Count == 0))
            yield return new ToolError("symbol-resolution", $"Expected one symbol for '{symbol}', found {symbols.Count}. Use its full signature.");
        foreach (var source in sources.Where(scope => !matched.Contains(scope)))
            yield return new ToolError("uncompiled-scope", $"No matching non-generated compiled C# source: {source.Display}");
    }
}
