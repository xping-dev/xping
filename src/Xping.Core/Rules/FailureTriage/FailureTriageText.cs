// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Executions;

namespace Xping.Core.Rules.FailureTriage;

/// <summary>XP005's item texts and messages (Spec 032 §10.2, §10.3).</summary>
internal static class FailureTriageText
{
    private const string Capture = "`xping capture`";

    /// <summary>An enum value as JSON spells it: camelCase.</summary>
    /// <typeparam name="T">The enum.</typeparam>
    /// <param name="value">The value.</param>
    /// <returns>The name with a lowercase first letter.</returns>
    public static string Camel<T>(T value)
        where T : struct, Enum
    {
        string name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>The <c>testFailed</c> text: "Failed with `T` in setup." or "Timed out."</summary>
    /// <param name="outcome">The failure attempt's outcome.</param>
    /// <param name="exceptionType">The exception type; null when unknown.</param>
    /// <param name="site">The failure site; null when unknown.</param>
    /// <returns>The text.</returns>
    public static string TestFailed(TestOutcome outcome, string? exceptionType, FailureSite? site)
    {
        // A timeout names its site, never a type: the exception is the framework's, not the test's.
        string lead = outcome == TestOutcome.Timeout
            ? "Timed out"
            : exceptionType is null ? "Failed" : "Failed with " + FindingText.Name(exceptionType);
        return lead + Site(site) + ".";
    }

    /// <summary>The <c>rerunAttempts</c> text, for example "Retried 2 times by the test framework: 2 failed, the same way."</summary>
    /// <param name="reruns">One source's re-runs.</param>
    /// <returns>The text.</returns>
    public static string RerunItem(SourceReruns reruns)
    {
        int n = reruns.Attempts;

        // Counted as data.runAttempts is: a session without a run attempt has no number to cite.
        int runAttempts = reruns.RunAttempts.Count(r => r is not null);
        string lead = reruns.Source switch
        {
            TriageSource.Capture => $"Re-run alone by {Capture} {Times(n)}",
            TriageSource.CiRerun when runAttempts == 0 => $"Run {Times(n)} in another CI run attempt of this commit",
            TriageSource.CiRerun => string.Create(
                CultureInfo.InvariantCulture,
                $"Run {Times(n)} in {runAttempts} other CI run attempt{(runAttempts == 1 ? string.Empty : "s")} of this commit"),
            TriageSource.JobRerun => $"Run {MoreTimes(n)} in this job",
            TriageSource.FrameworkRetry => $"Retried {Times(n)} by the test framework",
            TriageSource.SdkRetry => $"Run {MoreTimes(n)} in this job (SDK)",
            _ => throw new ArgumentOutOfRangeException(nameof(reruns), reruns.Source, "Not a re-run source."),
        };

        string sameWay = reruns.Failed > 0 && reruns.SameFailure == reruns.Failed ? ", the same way" : string.Empty;
        string counts = (reruns.Passed, reruns.Failed) switch
        {
            (_, 0) => Number(reruns.Passed) + " passed",
            (0, _) => Number(reruns.Failed) + " failed" + sameWay,
            _ => Number(reruns.Passed) + " passed, " + Number(reruns.Failed) + " failed" + sameWay,
        };
        return lead + ": " + counts + ".";
    }

    /// <summary>The <c>changeLink</c> text.</summary>
    /// <param name="link">The link.</param>
    /// <returns>The text.</returns>
    public static string LinkItem(ChangeLink link) => link.Kind switch
    {
        LinkKind.TestChanged => $"This change {Verb(link.Change!.Kind)} the test.",
        LinkKind.ClassUnderTestChanged => $"{FindingText.Name(link.Change!.ClassUnderTest!.Type)} changed in this diff.",
        LinkKind.TestFileChanged => "The test's file changed in this diff.",
        _ => FindingText.Name(link.Paths[0])
            + (link.Paths.Count > 1 ? " and " + Number(link.Paths.Count - 1) + " more" : string.Empty)
            + " changed in this diff; it matches the test class's name.",
    };

    /// <summary>The <c>triageVerdict</c> text: "Verdict: re-run, from `xping capture`."</summary>
    /// <param name="triage">The verdict.</param>
    /// <param name="branch">The default branch, for the words that name it; null without history.</param>
    /// <returns>The text.</returns>
    public static string VerdictItem(Triage triage, string? branch)
    {
        string verdict = triage.Verdict switch
        {
            TriageVerdict.Rerun => "re-run",
            TriageVerdict.Investigate => "investigate",
            TriageVerdict.OrderDependent => "order-dependent",
            TriageVerdict.MainBroken => "broken on " + Branch(branch),
            _ => "not enough evidence",
        };
        string? source = triage.Source switch
        {
            TriageSource.Capture => "from " + Capture,
            TriageSource.CiRerun => "from another CI run attempt",
            TriageSource.JobRerun => "from another run in this job",
            TriageSource.FrameworkRetry => "from framework retries",
            TriageSource.SdkRetry => "from SDK retries",
            TriageSource.History => "from history on " + Branch(branch),
            _ => null,
        };
        return "Verdict: " + verdict + (source is null ? string.Empty : ", " + source) + ".";
    }

    /// <summary>The finding's message (§10.3), before <see cref="FindingText.Sentence"/>.</summary>
    /// <param name="triage">The verdict.</param>
    /// <param name="reruns">The re-runs; null for an indistinct group.</param>
    /// <param name="history">
    /// For <c>noEvidence</c>, why there is no history: "no history", "no history for this name",
    /// "no history on `main`".
    /// </param>
    /// <returns>The message.</returns>
    public static string Message(Triage triage, Reruns? reruns, string history)
    {
        switch (triage.Reason)
        {
            case TriageReason.Indistinct:
                return "Not enough evidence: this run has results under this name that can't be told apart.";
            case TriageReason.PassedOnRerun:
                return $"Failed, but passed on {Retry(triage.Source)}: flaky, re-run.";
            case TriageReason.PassedAlone:
                return "Passed when re-run alone: flaky, or depends on test order or shared state.";
            case TriageReason.FailedEveryRerun:
                int runs = 1 + reruns!.Attempts;
                string all = runs == 2 ? "both runs" : "all " + Number(runs) + " runs";
                string sameWay = reruns.AllSameFailure ? ", the same way" : string.Empty;
                return $"Failed {all} on this commit{sameWay}: investigate.";
            default:
                bool notCaptured = reruns?.NotCaptured == true;
                string rerun = notCaptured ? Capture + " didn't re-run it" : "no re-run on this commit";
                string advice = notCaptured ? string.Empty : "; run the tests through " + Capture;
                return $"Not enough evidence: {rerun}, and {history}{advice}.";
        }
    }

    /// <summary>The history part of a <c>noEvidence</c> message (§8 row 12) without history to read.</summary>
    /// <param name="branch">The default branch; null when there is no history.</param>
    /// <param name="shared">Whether the group is shared (§4.2).</param>
    /// <returns>The part.</returns>
    public static string NoHistory(string? branch, bool shared) =>
        branch is null ? "no history"
        : shared ? "no history for this name"
        : "no history on " + Branch(branch);

    private static string Branch(string? branch) => FindingText.Name(branch ?? string.Empty);

    private static string Retry(TriageSource source) => source switch
    {
        TriageSource.Capture => "a re-run by " + Capture,
        TriageSource.CiRerun => "another CI run attempt",
        TriageSource.JobRerun => "another run in this job",
        TriageSource.FrameworkRetry => "a framework retry",
        _ => "a retry",
    };

    private static string Site(FailureSite? site) => site switch
    {
        FailureSite.TestSetup => " in setup",
        FailureSite.TestTeardown => " in teardown",
        FailureSite.FixtureSetup => " in fixture setup",
        FailureSite.FixtureTeardown => " in fixture teardown",
        FailureSite.AssemblySetup => " in assembly setup",
        FailureSite.AssemblyTeardown => " in assembly teardown",
        _ => string.Empty,
    };

    private static string Verb(TestChangeKind kind) => kind switch
    {
        TestChangeKind.Added => "adds",
        TestChangeKind.Renamed => "renames",
        TestChangeKind.Moved => "moves",
        TestChangeKind.Split => "splits",
        TestChangeKind.Merged => "merges",
        _ => "modifies",
    };

    private static string Times(int n) => n == 1 ? "once" : Number(n) + " times";

    private static string MoreTimes(int n) => n == 1 ? "once more" : Number(n) + " more times";

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
