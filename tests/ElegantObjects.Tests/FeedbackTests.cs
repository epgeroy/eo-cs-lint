using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ElegantObjects.Cli;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class FeedbackTests
{
    [Fact]
    public async Task Json_preserves_guidance_and_precise_one_based_location()
    {
        var diagnostic = (await AnalyzerTest.Run("sealed class C {\n    public int GetAge() => 1;\n}"))
            .Single(d => d.Id == "EO0001");
        var report = Feedback.Report([Feedback.FromDiagnostic("Example.csproj", diagnostic)], []);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(report, Feedback.JsonOptions));
        var root = json.RootElement;
        Assert.Equal("1.1", root.GetProperty("schemaVersion").GetString());
        Assert.Equal(1, root.GetProperty("exitCode").GetInt32());
        var finding = root.GetProperty("diagnostics")[0];
        Assert.Equal("avoid-getters", finding.GetProperty("rule").GetString());
        Assert.Equal("manual", finding.GetProperty("fixKind").GetString());
        Assert.Equal(2, finding.GetProperty("location").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(16, finding.GetProperty("location").GetProperty("start").GetProperty("column").GetInt32());
        Assert.False(string.IsNullOrEmpty(finding.GetProperty("example").GetProperty("after").GetString()));
    }

    [Fact]
    public void Tool_errors_take_precedence_over_lint_findings()
    {
        var report = Feedback.Report([], [new ToolError("workspace-load", "Missing reference")]);
        Assert.Equal(2, report.ExitCode);
        Assert.Equal("failed", report.Status);
        Assert.Equal(0, Feedback.Report([], []).ExitCode);
    }
}
