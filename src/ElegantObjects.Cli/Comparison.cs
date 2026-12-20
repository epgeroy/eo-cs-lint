using System;
using System.Collections.Generic;
using System.Linq;

namespace ElegantObjects.Cli;

public sealed record RuleDelta(string Rule, int Before, int After, int Resolved, int Introduced);
public sealed record Displacement(string Before, string After, string? Symbol, string Reason);
public sealed record Comparison(Summary Baseline, Summary Previous, Summary Current, int Resolved, int Introduced,
    int Remaining, int Moved, int Changed, int OutOfScopeRegressions, int EnteredScope, int LeftScope,
    RuleDelta[] Rules, string Progress, string[] ResolvedFingerprints, int Reappeared,
    Displacement[] PotentiallyDisplaced, int Ambiguous)
{
    public int WarningDelta => Current.Warnings - Baseline.Warnings;
    public int ErrorDelta => Current.Errors - Baseline.Errors;
    public int PassWarningDelta => Current.Warnings - Previous.Warnings;
    public int PassErrorDelta => Current.Errors - Previous.Errors;
}

internal static class Comparisons
{
    private sealed record Entry(Finding Finding, bool Inside);

    private static IEnumerable<Entry> Entries(Snapshot snapshot) =>
        snapshot.Report.Diagnostics.Select(f => new Entry(f, true)).Concat(snapshot.Outside.Select(f => new Entry(f, false)));

    internal static Snapshot Compare(Snapshot baseline, Snapshot current, Snapshot previous, HashSet<string> historical)
    {
        if (!baseline.Report.Complete || !current.Report.Complete || !baseline.Compatible(current))
            throw new InputException("incompatible-baseline", "Incomplete report or different tool, configuration, scope, workspace or targets. Start a new session.");
        var unmatched = Entries(baseline).GroupBy(e => e.Finding.Fingerprint!)
            .ToDictionary(g => g.Key, g => g.ToList());
        var inside = new List<Finding>();
        int moved = 0, changed = 0, outside = 0, entered = 0, left = 0, ambiguous = 0;
        foreach (var entry in Entries(current))
        {
            var finding = entry.Finding;
            string state;
            var relocated = false;
            if (unmatched.TryGetValue(finding.Fingerprint!, out var candidates) && candidates.Count != 0)
            {
                var exact = candidates.FirstOrDefault(c => c.Finding.Location == finding.Location);
                var equivalent = candidates.Where(c => c.Finding.Evidence == finding.Evidence && c.Inside == entry.Inside).ToArray();
                var uncertain = exact == null && candidates.Count > 1 && equivalent.Length != 1;
                var match = exact ?? equivalent.FirstOrDefault() ?? candidates[0];
                candidates.Remove(match);
                relocated = match.Finding.Location != finding.Location;
                var different = match.Finding.Evidence != finding.Evidence || match.Finding.Severity != finding.Severity;
                state = different ? "changed" : relocated ? "moved" : "existing";
                if (uncertain && entry.Inside)
                {
                    state = "ambiguous";
                    ambiguous++;
                }
                if (entry.Inside && !match.Inside)
                {
                    state = "entered-scope";
                    entered++;
                }
                if (!entry.Inside && match.Inside)
                    left++;
                if (entry.Inside && relocated)
                    moved++;
                if (entry.Inside && different)
                    changed++;
            }
            else
            {
                state = "introduced";
                if (!entry.Inside && finding.Severity != "info")
                    outside++;
            }
            if (entry.Inside)
                inside.Add(finding with { State = state, LocationChanged = relocated });
        }
        var resolved = unmatched.Values.SelectMany(entries => entries).Where(e => e.Inside).Select(e => e.Finding).ToArray();
        var introduced = inside.Where(f => f.State == "introduced").ToArray();
        var before = baseline.Report.Diagnostics;
        var rules = before.Concat(inside).Select(f => f.Id).Distinct().Order(StringComparer.Ordinal)
            .Select(id => new RuleDelta(id, before.Count(f => f.Id == id), inside.Count(f => f.Id == id),
                resolved.Count(f => f.Id == id), introduced.Count(f => f.Id == id))).ToArray();
        var last = previous.Report.Diagnostics.GroupBy(f => f.Fingerprint!).ToDictionary(g => g.Key, g => g.Count());
        var added = inside.GroupBy(f => f.Fingerprint!).Where(g => g.Count() > last.GetValueOrDefault(g.Key)).ToArray();
        var reappeared = added.Count(g => !last.ContainsKey(g.Key) && historical.Contains(g.Key));
        var pending = inside.Where(f => f.Severity != "info").ToArray();
        var progress = outside > 0 ? "regressed" : pending.Length == 0 ? "clean"
            : reappeared > 0 ? "oscillating" : added.Any(g => g.Any(f => f.Severity != "info")) ? "regressed"
            : pending.Length < previous.Report.Diagnostics.Count(f => f.Severity != "info") ? "improving"
            : pending.All(f => f.ContractRisk == "potential") ? "review-required" : "stalled";
        var displaced = resolved.Where(f => f.Id is "EO0013" or "EO0001")
            .Join(introduced.Where(f => f.Id is "EO0013" or "EO0001"), Accessor, Accessor,
                (old, current) => (old, current)).Where(pair => pair.old.Id != pair.current.Id)
            .Select(pair => new Displacement(pair.old.Id, pair.current.Id, pair.current.Symbol,
                "State exposure may have moved between a property and a trivial accessor.")).Distinct().ToArray();
        var comparison = new Comparison(baseline.Report.Summary, previous.Report.Summary, current.Report.Summary, resolved.Length, introduced.Length,
            inside.Count - introduced.Length - entered, moved, changed, outside, entered, left, rules, progress,
            resolved.Select(f => f.Fingerprint!).ToArray(), reappeared, displaced, ambiguous);
        return current with { Report = current.Report with { Diagnostics = inside, Comparison = comparison } };
    }

    private static (string, string?, string?, string?) Accessor(Finding finding)
    {
        var name = finding.Symbol?.Split('.').Last().Replace("()", "");
        if (finding.Id == "EO0001" && name?.StartsWith("Get", StringComparison.Ordinal) == true)
            name = name[3..];
        return (finding.Project, finding.Framework, finding.ContainingType, name);
    }
}
