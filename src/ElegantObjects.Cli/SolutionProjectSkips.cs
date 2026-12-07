using System;
using System.Collections.Generic;
using System.IO;
using System.Resources;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.VisualStudio.SolutionPersistence.Serializer;

namespace ElegantObjects.Cli;

internal sealed class SolutionProjectSkips
{
    private readonly HashSet<string> expectedMessages = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    internal bool OnlyNonCSharpProjects { get; private set; }

    internal bool IsExpected(WorkspaceDiagnostic diagnostic) =>
        diagnostic.Kind == WorkspaceDiagnosticKind.Failure && expectedMessages.Contains(diagnostic.Message);

    internal static async Task<SolutionProjectSkips> ReadAsync(string path, CancellationToken token)
    {
        var solution = await SolutionSerializers.GetSerializerByMoniker(path)!.OpenAsync(path, token);
        var skips = new SolutionProjectSkips { OnlyNonCSharpProjects = solution.SolutionProjects.Count != 0 };
        foreach (var project in solution.SolutionProjects)
        {
            if (string.Equals(project.Extension, ".csproj", StringComparison.OrdinalIgnoreCase))
            {
                skips.OnlyNonCSharpProjects = false;
                continue;
            }
            var file = project.FilePath.Replace('\\', Path.DirectorySeparatorChar);
            skips.Add("Invalid_project_file_path_colon_0", project.FilePath);
            // Some legacy website projects specify a URL rather than a project file.
            try
            {
                file = Path.GetFullPath(file, Path.GetDirectoryName(path)!);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }
            skips.Add("Project_file_not_found_colon_0", file);
            skips.Add("Cannot_open_project_0_because_the_file_extension_1_is_not_associated_with_a_language", file, Path.GetExtension(file));
            if (string.Equals(project.Extension, ".vbproj", StringComparison.OrdinalIgnoreCase))
                skips.Add("Cannot_open_project_0_because_the_language_1_is_not_supported", file, LanguageNames.VisualBasic);
        }
        return skips;
    }

    // MSBuildWorkspace provides neither an ID nor a project path for these particular
    // diagnostics. Match its localized templates exactly for known non-C# entries;
    // a genuine MSBuild/metadata error mentioning the very same path must survive.
    private static readonly ResourceManager Messages = new("Microsoft.CodeAnalysis.WorkspacesResources", typeof(Workspace).Assembly);

    private void Add(string key, params object[] arguments)
    {
        if (Messages.GetString(key) is { } template)
            expectedMessages.Add(string.Format(template, arguments));
    }
}
