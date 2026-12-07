// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Tests.Json;
using Xping.Reporters.Text;
using Xping.Session.Models.Runs;
using static Xping.Reporters.Tests.Text.TextFixtures;

namespace Xping.Reporters.Tests.Summary.LogSection;

/// <summary>The job-log section (Spec 036 §7.2, §7.3).</summary>
public sealed class LogSectionTests
{
    private const string Forged = "::endgroup:: ##[endgroup]";

    public static TheoryData<CiProvider> Providers() => [CiProvider.GitHub, CiProvider.GitLab, CiProvider.AzureDevOps];

    [Theory]
    [MemberData(nameof(Providers))]
    public void TheTitleHoldsNoResultValue(CiProvider provider)
    {
        CheckResult clean = Result([Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T"), [OnHead("tests/T.cs")])]);
        CheckResult forged = Result(
            [
                Finding(Forged, PolicyLevel.Block, FactsTest(Forged), [OnHead(Forged)], message: Forged, evidence: [Forged]) with { Title = Forged },
            ],
            inputs: new CheckInputs
            {
                PullRequest = new PullRequestInput(1, Forged, Forged),
                Base = new BaseInput("4f1c2a9e8b7d6c5b", Forged),
                Head = new HeadInput("9a8b7c6d5e4f3a2b", Forged),
            });

        string[] cleanLines = Lines(Write(clean, provider));
        string[] forgedLines = Lines(Write(forged, provider));

        // The markers are the same, and no other line is one.
        Assert.Equal(cleanLines[0], forgedLines[0]);
        Assert.Equal(cleanLines[^2], forgedLines[^2]);
        foreach (string line in forgedLines[1..^2])
        {
            Assert.False(line.TrimStart().StartsWith("::", StringComparison.Ordinal), line);
            Assert.DoesNotContain("##[", line, StringComparison.Ordinal);
            Assert.DoesNotContain("section_", line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void GitLabMarkersUseTheTime()
    {
        DateTimeOffset start = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset end = start.AddSeconds(3);

        string[] lines = Lines(Write(CheckResultSamples.All["problem1-timeout"], CiProvider.GitLab, new FixedTime(start, end)));

        string esc = ((char)0x1B).ToString();
        Assert.Equal(
            $"{esc}[0Ksection_start:{start.ToUnixTimeSeconds()}:xping_report[collapsed=true]\r{esc}[0KXping report: passed with warnings, 1 warning",
            lines[0]);
        Assert.Equal($"{esc}[0Ksection_end:{end.ToUnixTimeSeconds()}:xping_report\r{esc}[0K", lines[^2]);
        Assert.Equal(string.Empty, lines[^1]);
    }

    [Fact]
    public void BetweenTheMarkersIsTheTextReport()
    {
        CheckResult result = CheckResultSamples.All["problem2-hollowed"];

        string section = Write(result, CiProvider.GitHub);

        Assert.Equal(
            "::group::Xping report: blocked, 3 blocking, 1 warning, 1 suppressed (1 added in this change)\n" + Render(result) + "::endgroup::\n",
            section);
    }

    [Theory]
    [InlineData(ExitCodes.InputError, "Xping report: check failed, invalid input")]
    [InlineData(ExitCodes.InternalError, "Xping report: check failed, internal error")]
    public void AnErrorTitleNamesTheFailure(int exitCode, string title)
    {
        CheckResult error = Result([]) with { Outcome = CheckOutcome.Error, ExitCode = exitCode };

        Assert.Equal("##[group]" + title, Lines(Write(error, CiProvider.AzureDevOps))[0]);
    }

    [Fact]
    public void ACleanTitleSaysNoFindings() =>
        Assert.Equal("::group::Xping report: passed, no findings", Lines(Write(Result([]), CiProvider.GitHub))[0]);

    private static string Write(CheckResult result, CiProvider provider, TimeProvider? time = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        global::Xping.Reporters.Summary.LogSection.Write(result, provider, writer, ReportGlyphs.Unicode, time ?? new FixedTime(SummaryGoldenTests.LogTime));
        return writer.ToString();
    }
}
