using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;

namespace ElegantObjects.Tests;

public sealed class NameComplexConditionsTests
{
    private const string Id = "EO0019";

    private static Task<System.Collections.Immutable.ImmutableArray<Diagnostic>> Analyze(
        string expression, Dictionary<string, string>? options = null) =>
        AnalyzerTest.Run("""
            using System.Threading.Tasks;
            sealed class User {
                public bool IsAuthenticated { get; init; }
                public int SignUpDate { get; init; }
            }
            sealed class Offer {
                bool CanHaveDiscount(string discount) => discount.Length > 1;
                Task<bool> CanHaveDiscountAsync(string discount) => Task.FromResult(discount.Length > 1);
                bool IsPremiumTier(User user) => user.SignUpDate > 10;
                public bool Valid(User user, string discount, bool canHaveDiscount, bool isPremiumTier,
                    bool enabled, int tenMonthsAgo, object? value, bool[] flags) =>
            """ + expression + "; }", options: options);

    [Theory]
    [InlineData("user.IsAuthenticated && discount.Length > 1 || user.SignUpDate > tenMonthsAgo")]
    [InlineData("user.IsAuthenticated && (discount.Length > 1 || user.SignUpDate > tenMonthsAgo)")]
    [InlineData("(user.IsAuthenticated && discount.Length > 1) || user.SignUpDate > tenMonthsAgo")]
    [InlineData("user.IsAuthenticated && !(discount.Length > 1 || user.SignUpDate > tenMonthsAgo)")]
    [InlineData("user.IsAuthenticated && value is not null && canHaveDiscount")]
    [InlineData("user.IsAuthenticated && discount.Length is > 1 and < 10 && canHaveDiscount")]
    [InlineData("user.IsAuthenticated && canHaveDiscount == true && isPremiumTier")]
    [InlineData("user.IsAuthenticated && (canHaveDiscount ? enabled : isPremiumTier) && isPremiumTier")]
    [InlineData("user.IsAuthenticated && flags[0] && isPremiumTier")]
    [InlineData("user.IsAuthenticated && true && isPremiumTier")]
    public async Task Reports_inline_implementation_details_in_three_predicate_chains(string expression)
    {
        var diagnostics = await Analyze(expression);
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == Id));
        Assert.Contains("3 predicates (threshold: 3)", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Equal(expression, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [Theory]
    [InlineData("user.IsAuthenticated && canHaveDiscount || isPremiumTier")]
    [InlineData("!user.IsAuthenticated && (canHaveDiscount || !isPremiumTier)")]
    [InlineData("user.IsAuthenticated && CanHaveDiscount(discount) || IsPremiumTier(user)")]
    [InlineData("user.IsAuthenticated && CanHaveDiscount(discount) && IsPremiumTier(user) && enabled")]
    [InlineData("user.IsAuthenticated && !(canHaveDiscount || isPremiumTier)")]
    [InlineData("discount.Length > 1 || user.SignUpDate > tenMonthsAgo")]
    [InlineData("user.IsAuthenticated & (discount.Length > 1) | (user.SignUpDate > tenMonthsAgo)")]
    public async Task Allows_named_predicates_and_short_chains(string expression)
    {
        Assert.DoesNotContain(await Analyze(expression), d => d.Id == Id);
    }

    [Theory]
    [InlineData("2", 1)]
    [InlineData("3", 1)]
    [InlineData("4", 0)]
    [InlineData("invalid", 1)]
    [InlineData("0", 1)]
    [InlineData("-1", 1)]
    public async Task Threshold_is_configurable_with_a_default_of_three(string minimum, int count)
    {
        var diagnostics = await Analyze("user.IsAuthenticated && discount.Length > 1 || user.SignUpDate > tenMonthsAgo",
            new() { ["eo_named_predicates_min_conditions"] = minimum });
        Assert.Equal(count, diagnostics.Count(d => d.Id == Id));
    }

    [Fact]
    public async Task Names_do_not_excuse_remaining_inline_checks()
    {
        var diagnostics = await Analyze("user.IsAuthenticated && canHaveDiscount && isPremiumTier && discount.Length > 1");
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == Id));
        Assert.Contains("4 predicates", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("inline implementation checks (1): 'discount.Length > 1'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Counts_each_predicate_once_across_nested_groups()
    {
        var diagnostics = await Analyze("user.IsAuthenticated && (discount.Length > 1 || (user.SignUpDate > tenMonthsAgo && enabled))");
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == Id));
        Assert.Contains("4 predicates", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("inline implementation checks (2)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Checks_if_conditions_local_functions_and_lambdas_independently()
    {
        var diagnostics = await AnalyzerTest.Run("""
            class C {
                public void Run(bool allowed, int a, int b) {
                    if (allowed && a > 0 || b > 0) { }
                    bool Local() => allowed && a > 0 || b > 0;
                    System.Func<bool> lambda = () => allowed && a > 0 || b > 0;
                }
            }
            """);
        Assert.Equal(3, diagnostics.Count(d => d.Id == Id));
    }

    [Fact]
    public async Task Allows_named_async_predicate_calls()
    {
        var diagnostics = await AnalyzerTest.Run("""
            using System.Threading.Tasks;
            class C {
                Task<bool> IsEligible() => Task.FromResult(true);
                public async Task<bool> Valid(bool authenticated, bool premium) =>
                    authenticated && await IsEligible() || premium;
            }
            """);
        Assert.DoesNotContain(diagnostics, d => d.Id == Id);
    }

    [Fact]
    public async Task Does_not_apply_boolean_policy_to_user_defined_logical_operators()
    {
        var diagnostics = await AnalyzerTest.Run("""
            class Decision {
                public static Decision operator &(Decision a, Decision b) => a;
                public static Decision operator |(Decision a, Decision b) => b;
                public static bool operator true(Decision a) => true;
                public static bool operator false(Decision a) => false;
                public Decision Combine(Decision other) => this && new Decision() || other;
            }
            """);
        Assert.DoesNotContain(diagnostics, d => d.Id == Id);
    }

    [Fact]
    public async Task Respects_suppression_and_generated_code()
    {
        const string source = "class C { public bool Valid(bool a, int b, int c) => a && b > 0 || c > 0; }";
        Assert.DoesNotContain(await AnalyzerTest.Run("#pragma warning disable EO0019\n" + source), d => d.Id == Id);
        Assert.DoesNotContain(await AnalyzerTest.Run("// <auto-generated/>\n" + source, path: "Example.g.cs"), d => d.Id == Id);
    }

    [Fact]
    public async Task Reports_the_subject_validation_example_once_with_actionable_evidence()
    {
        var diagnostics = await AnalyzerTest.Run("""
            using System.Collections.Generic;
            sealed record AdminTeamState(Dictionary<string, Command> Commands);
            sealed record AdminTeamSubject(string Subject, string? RemovedBy, string? JoinOperationId,
                string? OwnershipOperationId, bool SuppressOwner);
            sealed record Binding(string Subject);
            sealed record Command(string Action, string Target, bool ClinicalAccessDenied, string Outcome, Binding? Binding);
            static class AdminClinicCreatorGrant { public const string Action = "grant"; }
            static class AdminClinicOwnership {
                public const string CreatorOwner = "creator";
                public const string MakeOwner = "make";
                public const string RelinquishOwner = "relinquish";
            }
            class Validation {
                bool ValidSubject(AdminTeamState state, string key, AdminTeamSubject subject) =>
                    key == subject.Subject && !string.IsNullOrWhiteSpace(key)
                    && (subject.RemovedBy is not { } removed
                        || (state.Commands.TryGetValue(removed, out var removal) && removal.Action == "remove"
                            && removal.Target == subject.Subject && removal.ClinicalAccessDenied))
                    && (subject.JoinOperationId is not { } join
                        || (state.Commands.TryGetValue(join, out var invitation)
                            && invitation.Action is "invite" or AdminClinicCreatorGrant.Action && invitation.Outcome == "completed"
                            && invitation.Binding is not null && invitation.Binding.Subject == subject.Subject
                            && (invitation.Action != AdminClinicCreatorGrant.Action || subject.SuppressOwner)))
                    && (subject.OwnershipOperationId is not { } owner
                        || (state.Commands.TryGetValue(owner, out var decision)
                            && decision.Target == subject.Subject
                            && decision.Action is AdminClinicOwnership.CreatorOwner or AdminClinicOwnership.MakeOwner or AdminClinicOwnership.RelinquishOwner));
            }
            """);
        var diagnostic = Assert.Single(diagnostics.Where(d => d.Id == Id));
        Assert.Contains("19 predicates", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("inline implementation checks (13)", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'key == subject.Subject'", diagnostic.Properties["evidence"]!, StringComparison.Ordinal);
        Assert.Contains("short-circuiting", diagnostic.Properties["suggestedAction"]!, StringComparison.Ordinal);
        Assert.Contains("out/pattern variable scope", diagnostic.Properties["suggestedAction"]!, StringComparison.Ordinal);
        Assert.Equal("https://refactoring.guru/decompose-conditional", diagnostic.Descriptor.HelpLinkUri);
    }
}
