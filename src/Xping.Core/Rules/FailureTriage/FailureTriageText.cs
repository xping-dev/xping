// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics;
using Xping.Core.Statistics.Baselines;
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
    /// <param name="history">What history cites.</param>
    /// <param name="linked">The change link; null when unknown.</param>
    /// <param name="branch">The default branch; null without history.</param>
    /// <param name="signature">The failure attempt's signature; null when it has none.</param>
    /// <param name="confidence">The finding's <c>historyConfidence</c>; null when nothing is cited.</param>
    /// <returns>The message.</returns>
    public static string Message(
        Triage triage,
        Reruns? reruns,
        TriageHistory history,
        bool? linked,
        string? branch,
        FailureSignature? signature,
        HistoryConfidence? confidence)
    {
        string message = Body(triage, reruns, history, linked, branch, signature);
        if (!TriageVerdicts.UsesHistory(triage.Reason))
            return message;

        // §10.3: the suffix goes before the final period.
        List<string> notes = [];
        if (confidence?.Level == HistoryConfidenceLevel.Low)
            notes.Add("low confidence");
        if (!history.OwnEnvironment)
            notes.Add("history from another environment");
        return notes.Count == 0 ? message : message[..^1] + " (" + string.Join("; ", notes) + ").";
    }

    /// <summary>
    /// The <c>signatureHistory</c> text: "4 of the 6 failures in the last 100 runs on `main` failed
    /// the same way." or "None of the 6 failures in the last 100 runs on `main` failed this way."
    /// </summary>
    /// <param name="matches">The matches.</param>
    /// <param name="window">The window length.</param>
    /// <param name="branch">The default branch.</param>
    /// <returns>The text.</returns>
    public static string SignatureItem(SignatureMatches matches, long window, string branch)
    {
        string over = $"the {Number(matches.FailuresWithSignature)} failures in the last {Number(window)} runs on {Branch(branch)}";
        return matches.Matches == 0
            ? $"None of {over} failed this way."
            : $"{Number(matches.Matches)} of {over} failed the same way.";
    }

    private static string Body(Triage triage, Reruns? reruns, TriageHistory history, bool? linked, string? branch, FailureSignature? signature)
    {
        BaselineStats? stats = history.Stats;
        switch (triage.Reason)
        {
            case TriageReason.Indistinct:
                return "Not enough evidence: this run has results under this name that can't be told apart.";
            case TriageReason.NewlyFlaky:
                return $"Failed, but passed on {Retry(triage.Source)}; it never failed in {Number(stats!.Lifetime.Runs)} runs on {Branch(branch)}: this change may have made it flaky.";
            case TriageReason.PassedOnRerun:
                return $"Failed, but passed on {Retry(triage.Source)}: flaky, re-run.";
            case TriageReason.PassedAloneFlakyOnMain:
                return $"Passed when re-run alone and flaky on {Branch(branch)} ({Rate(stats!)}): re-run.";
            case TriageReason.PassedAlone:
                return "Passed when re-run alone: flaky, or depends on test order or shared state.";
            case TriageReason.MainBroken:
                string brokenSameWay = history.TrailingFailuresMatch(signature) ? ", the same way" : string.Empty;
                return $"Already failing on {Branch(branch)}: its last {Number(stats!.TrailingFinalFailures)} runs there failed{brokenSameWay}.";
            case TriageReason.FailedEveryRerun:
                int runs = 1 + reruns!.Attempts;
                string all = runs == 2 ? "both runs" : "all " + Number(runs) + " runs";
                string sameWay = reruns.AllSameFailure ? ", the same way" : string.Empty;
                return $"Failed {all} on this commit{sameWay}: investigate.";
            case TriageReason.FlakyButLinked:
                string isNew = history.NewOnMain ? " and the failure is new" : string.Empty;
                return $"Flaky on {Branch(branch)} ({Rate(stats!)}), but this change touches it{isNew}: investigate.";
            case TriageReason.FlakyOnMain:
                string same = history.SeenOnMain ? ", same failure as there" : string.Empty;
                string notLinked = linked == false ? ", not linked to this change" : string.Empty;
                return $"Flaky on {Branch(branch)} ({Rate(stats!)}){same}{notLinked}: re-run.";
            case TriageReason.NeverFailsOnMain:
                string touches = linked == true ? ", and this change touches it" : string.Empty;
                return $"Never failed in {Number(stats!.Lifetime.Runs)} runs on {Branch(branch)}{touches}: investigate.";
            case TriageReason.FailsOnMain:
                string phrase = BaselineEvidence.FailurePhrase(stats!, branch!);
                return stats!.Lifetime.FlakyRuns == 0
                    ? $"{phrase}, none passed on retry: investigate."
                    : $"{phrase}, too rare or too long ago to call flaky: investigate.";
            default:
                bool notCaptured = reruns?.NotCaptured == true;
                string rerun = notCaptured ? Capture + " didn't re-run it" : "no re-run on this commit";
                string advice = notCaptured ? string.Empty : "; run the tests through " + Capture;
                return $"Not enough evidence: {rerun}, and {HistoryPart(history.Gap, branch)}{advice}.";
        }
    }

    // The history part of a noEvidence message (§10.3).
    private static string HistoryPart(HistoryGap gap, string? branch) => gap switch
    {
        HistoryGap.NoBaselines => "no history",
        HistoryGap.Shared => "no history for this name",
        HistoryGap.Disagree => $"history on {Branch(branch)} disagrees across environments",
        HistoryGap.TooLittle => $"too little history on {Branch(branch)}",
        _ => "no history on " + Branch(branch),
    };

    private static string Rate(BaselineStats stats) => RateText.Percent(stats.Lifetime.FirstAttemptFailureRate?.Rate ?? 0);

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

    private static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);
}
