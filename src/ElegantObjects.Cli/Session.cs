using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ElegantObjects.Cli;

internal sealed class Session(Command command)
{
    private readonly string directory = Path.Combine(command.ReportDirectory, command.Session!);

    internal async Task<LintReport> Run(CancellationToken token)
    {
        var baselinePath = Path.Combine(directory, "baseline.json");
        var manifest = Path.Combine(directory, "session.json");
        if ((command.RequiresBaseline || command.Stored) && !File.Exists(baselinePath))
            throw new InputException("baseline-not-found", $"No complete baseline in {directory}.");
        var passes = Directory.CreateDirectory(Path.Combine(directory, "passes"));
        using var exclusive = File.Open(Path.Combine(directory, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var baseline = File.Exists(baselinePath) ? Read<Snapshot>(baselinePath) : null;
        if (baseline != null && command.SaveBaseline)
            throw new InputException("baseline-exists", "Baseline already exists. Choose a new session.");
        var files = passes.GetFiles("*.json").OrderBy(file => int.Parse(Path.GetFileNameWithoutExtension(file.Name),
            System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        if (command.Stored)
            return files.Length == 0 ? baseline!.Report : Read<Snapshot>(files[^1].FullName).Report;
        var request = baseline == null ? command.Request : Read<AnalysisRequest>(manifest);
        if (request == null)
            throw new ArgumentException("An initial scope is required.");
        if (baseline != null && command.Request != null &&
            JsonSerializer.Serialize(request) != JsonSerializer.Serialize(command.Request))
            throw new InputException("incompatible-baseline", "Session scope or analysis options changed. Start a new session.");

        var historical = new HashSet<string>();
        var previous = baseline;
        if (baseline != null)
        {
            historical.UnionWith(baseline.Report.Diagnostics.Select(f => f.Fingerprint!));
            foreach (var file in files)
            {
                var snapshot = Read<Snapshot>(file.FullName);
                if (!snapshot.Report.Complete)
                    continue;
                historical.UnionWith(snapshot.Report.Diagnostics.Select(f => f.Fingerprint!));
                previous = snapshot;
            }
        }
        using var api = baseline == null || command.PreserveApi ? new ApiCheck(directory, baseline == null) : null;
        Snapshot current;
        try
        {
            current = await LintRunner.Analyze(request, command.Restore, command.Incremental ? previous : null, api, token,
                recordSnapshot: true);
            if (baseline != null && current.Report.Complete)
                current = Comparisons.Compare(baseline, current, previous!, historical);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var error = new ToolError(exception is InputException input ? input.Code : "tool-failure", exception.Message);
            current = new Snapshot(Feedback.Report([], [error]), [], [], Snapshot.Analyzer, Snapshot.Cli, null, DateTimeOffset.UtcNow, 0);
        }
        var initial = baseline == null && current.Report.Complete;
        var number = baseline == null ? 0 : files.Length == 0 ? 1 :
            int.Parse(Path.GetFileNameWithoutExtension(files[^1].Name), System.Globalization.CultureInfo.InvariantCulture) + 1;
        var report = current.Report with
        {
            Session = command.Session,
            Pass = number,
            RecordedAt = current.Started,
            ApiCompatibility = !command.PreserveApi ? null : current.Report.Complete ? "no-breaking-change-detected"
                : current.Report.Errors.Any(e => e.Code == "api-breaking-change") ? "breaking-change-detected" : "unknown",
        };
        current = current with { Report = report };
        if (initial)
        {
            api!.Save();
            Write(manifest, request);
            Write(baselinePath, current);
        }
        else if (baseline == null)
        {
            var failures = Directory.CreateDirectory(Path.Combine(directory, "failed"));
            Write(Path.Combine(failures.FullName, $"{current.Started:yyyyMMdd-HHmmss-fffffff}.json"), current);
        }
        else
            Write(Path.Combine(passes.FullName, $"{number:D3}.json"), current);
        return report;
    }

    private static T Read<T>(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream, Feedback.JsonOptions) ?? throw new InvalidDataException(path);
    }

    private static void Write<T>(string path, T data)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temp))
                JsonSerializer.Serialize(stream, data, Feedback.JsonOptions);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
