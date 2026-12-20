using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ElegantObjects.Analyzers;

internal readonly struct AnalysisProfile(AnalyzerOptions options, SyntaxTree tree)
{
    private readonly AnalyzerConfigOptions configuration = options.AnalyzerConfigOptionsProvider.GetOptions(tree);

    internal bool Pragmatic => configuration.TryGetValue("eo_profile", out var name)
        && string.Equals(name, "pragmatic", StringComparison.OrdinalIgnoreCase);
    internal bool AllowImmutableContracts => Flag("eo_allow_immutable_data_contracts", Pragmatic);
    internal bool AllowEnums => Flag("eo_allow_enum_constants", Pragmatic);
    internal bool AllowFactories => Flag("eo_allow_named_factories", Pragmatic);
    internal bool DetectGetters => Flag("eo_detect_trivial_getters", true);
    internal bool DetectDecisions => Flag("eo_detect_repeated_domain_decisions", true);

    private bool Flag(string key, bool fallback) =>
        configuration.TryGetValue(key, out var raw) && bool.TryParse(raw, out var value) ? value : fallback;
}
