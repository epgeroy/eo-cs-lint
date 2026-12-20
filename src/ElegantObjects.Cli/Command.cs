using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ElegantObjects.Cli;

internal sealed class Command
{
    internal string Name { get; private init; } = "lint";
    internal string Format { get; private set; } = "json";
    internal string? Session { get; private set; }
    internal string ReportDirectory { get; private set; } = Path.Combine("TestResults", "eo-lint");
    internal bool Restore { get; private set; }
    internal bool Incremental { get; private set; }
    internal bool PreserveApi { get; private set; }
    internal bool SaveBaseline { get; private set; }
    internal bool Introduced { get; private set; }
    internal string? Rule { get; private set; }
    internal string? Symbol { get; private set; }
    internal AnalysisRequest? Request { get; private set; }
    internal bool Stored => Name is "show" or "summary" or "progress" or "compare" || Name == "plan" && Request == null;

    internal static Command Parse(string[] args)
    {
        var index = 0;
        var name = args.FirstOrDefault() is "plan" or "show" or "summary" or "verify" or "doctor" or "progress" or "compare"
            ? args[index++] : "lint";
        var command = new Command { Name = name };
        var directory = Directory.GetCurrentDirectory();
        var paths = new List<string>();
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>();
        string? framework = null, workspace = null, git = null;
        var history = 0;
        while (index < args.Length)
        {
            var option = args[index++];
            if (!option.StartsWith("--", StringComparison.Ordinal))
            {
                paths.Add(Path.GetFullPath(option));
                continue;
            }
            string Value()
            {
                if (index == args.Length || string.IsNullOrWhiteSpace(args[index]) || args[index].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"Missing value: {option}");
                return args[index++];
            }
            if (option != "--property" && !seen.Add(option))
                throw new ArgumentException($"Repeated option: {option}");
            switch (option)
            {
                case "--format":
                    command.Format = Value();
                    if (command.Format is not ("text" or "json" or "agent" or "summary" or "sarif"))
                        throw new ArgumentException($"Unknown format: {command.Format}");
                    break;
                case "--workspace": workspace = Path.GetFullPath(Value()); break;
                case "--framework": framework = Value(); break;
                case "--property":
                    var pair = Value().Split('=', 2);
                    if (pair.Length != 2 || !Regex.IsMatch(pair[0], @"^[A-Za-z_]\w*$") ||
                        pair[0].Equals("TargetFramework", StringComparison.OrdinalIgnoreCase) || !properties.TryAdd(pair[0], pair[1]))
                        throw new ArgumentException("Use unique --property Name=Value options and --framework for TargetFramework.");
                    break;
                case "--history-commits":
                    if (!int.TryParse(Value(), out history) || history is < 1 or > 1000)
                        throw new ArgumentException("History window must be between 1 and 1000 commits.");
                    break;
                case "--symbol": command.Symbol = Value(); break;
                case "--rule": command.Rule = Value(); break;
                case "--introduced": command.Introduced = true; break;
                case "--restore": command.Restore = true; break;
                case "--incremental": command.Incremental = true; break;
                case "--preserve-public-api": command.PreserveApi = true; break;
                case "--changed" or "--staged" or "--since":
                    if (git != null)
                        throw new ArgumentException("Specify only one Git scope.");
                    git = option == "--since" ? Value() : option[2..];
                    break;
                case "--session" or "--save-baseline" or "--compare" or "--baseline":
                    if (command.Session != null)
                        throw new ArgumentException("Specify one session name.");
                    command.Session = Value();
                    if (!Regex.IsMatch(command.Session, @"\A[A-Za-z0-9_-][A-Za-z0-9_.-]*\z"))
                        throw new ArgumentException("Invalid session name.");
                    command.SaveBaseline = option == "--save-baseline";
                    break;
                case "--report-dir": command.ReportDirectory = Path.GetFullPath(Value()); break;
                default: throw new ArgumentException($"Unknown option: {option}");
            }
        }
        if (git != null && paths.Count > 0)
            throw new ArgumentException("Use --workspace to constrain a Git scope.");
        if (paths.Count != 0 || workspace != null || git != null || name != "show" && command.Symbol != null)
            command.Request = new AnalysisRequest(paths.Distinct(ScopeResolver.Paths).Order(ScopeResolver.Paths).ToArray(),
                workspace, framework, history, properties, command.Symbol, git, directory);
        else if (history != 0 || properties.Count != 0 || framework != null)
            throw new ArgumentException("Analysis options require a scope. Verification reuses the original options.");
        if (command.Stored && (command.Request != null || command.Restore || command.Incremental || command.PreserveApi || command.SaveBaseline))
            throw new ArgumentException("Stored report commands accept only a session and output options.");
        if ((command.Rule != null || command.Introduced) && name != "show")
            throw new ArgumentException("--rule and --introduced require show.");
        if (command.Session == null && (command.Stored || name == "verify" || command.Incremental || command.PreserveApi || seen.Contains("--report-dir")))
            throw new ArgumentException("Specify --session <name>.");
        if (command.Request == null && name is "lint" && command.Session == null)
            throw new ArgumentException("Specify a scope, workspace, symbol or Git selection.");
        if (name == "doctor" && command.Session != null)
            throw new ArgumentException("doctor does not use a session.");
        if (seen.Contains("--compare") || seen.Contains("--baseline") || name == "verify" || command.PreserveApi)
            command.RequiresBaseline = true;
        return command;
    }

    internal bool RequiresBaseline { get; private set; }
}
