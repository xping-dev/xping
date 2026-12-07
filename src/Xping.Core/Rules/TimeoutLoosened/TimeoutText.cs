// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Findings;
using Xping.Core.Rules.AssertionRemoved;
using Xping.Core.Statistics;
using Xping.Core.Statistics.Baselines;

namespace Xping.Core.Rules.TimeoutLoosened;

/// <summary>XP002's numbers and phrases (Spec 029 §9). Sentences without their final period.</summary>
internal static class TimeoutText
{
    private const double SecondsFrom = 10_000;
    private const double SecondsFloor = 1_000;

    /// <summary>
    /// Whether one text's durations read in seconds (§9.1): any of them is 10 000 ms or more and
    /// every one is at least 1 000 ms.
    /// </summary>
    public static bool InSeconds(IReadOnlyCollection<double> ms) =>
        ms.Any(m => m >= SecondsFrom) && ms.All(m => m >= SecondsFloor);

    /// <summary>A duration in the unit <see cref="InSeconds"/> chose for its text.</summary>
    public static string Duration(double ms, bool seconds) =>
        seconds
            ? Decimals.Round(ms / 1000, 1).ToString("0.#", CultureInfo.InvariantCulture) + " s"
            : BaselineText.Milliseconds(ms);

    /// <summary>A ratio to three significant digits (§9.1).</summary>
    public static string Ratio(double ratio) => AssertionRemovedText.Number(AssertionRemovedText.RoundRatio(ratio));

    /// <summary>
    /// Whether the message reads in seconds (§9.1): over the change part's durations and the cited
    /// p99, when there is one.
    /// </summary>
    public static bool MessageInSeconds(TimeoutSignal signal, double? p99)
    {
        List<double> ms = [];
        if (TimeoutPairing.Declared(signal.Old.Limit) is { } old)
            ms.Add(old);
        if (signal.Change == TimeoutChangeKind.Raised)
            ms.Add(TimeoutPairing.Declared(signal.New!.Limit)!.Value);
        if (p99 is { } p)
            ms.Add(p);
        return InSeconds(ms);
    }

    /// <summary>The message's change part (§9.3), in the unit <see cref="MessageInSeconds"/> chose.</summary>
    public static string Change(TimeoutSignal signal, bool seconds)
    {
        double? old = TimeoutPairing.Declared(signal.Old.Limit);
        if (signal.Change == TimeoutChangeKind.Raised)
        {
            string o = Duration(old!.Value, seconds);
            string n = Duration(TimeoutPairing.Declared(signal.New!.Limit)!.Value, seconds);
            return signal.Ratio is { } ratio
                ? $"Timeout raised {Ratio(ratio)}× ({o} → {n})"
                : $"Timeout raised from {o} to {n}";
        }

        if (signal.Change == TimeoutChangeKind.Unbounded)
            return $"Timeout of {Duration(old!.Value, seconds)} made unbounded";

        return old is { } ms
            ? $"Timeout of {Duration(ms, seconds)} removed"
            : $"Timeout {FindingText.Quote(signal.Old.Limit.Text)} removed";
    }

    /// <summary>
    /// The message's baseline part (§9.3): Spec 025 §8.3's phrase without the branch or the case
    /// suffix, "p99 236 ms over the last 100 of 412 runs".
    /// </summary>
    public static string Baseline(DurationStats durations, bool seconds) =>
        $"p99 {Duration(durations.P99Ms, seconds)} {BaselineText.DurationWindow(durations)}";

    /// <summary>The message's verdict part (§9.3), with its leading separator; empty without a verdict.</summary>
    public static string VerdictPart(TimeoutHistory history) => history.Verdict switch
    {
        TimeoutVerdictKind.Rerun => $"; runner {Factor(history.Cited.Factor!.Factor)}× slower: re-run, don't change the test",
        TimeoutVerdictKind.SuiteSlowdown => $"; suite-wide slowdown ({Factor(history.Cited.Factor!.Factor)}×): slow runner or shared code changed",
        TimeoutVerdictKind.LimitHeld => ", within the old limit",
        TimeoutVerdictKind.LimitTight => ", above the old limit",
        _ => string.Empty,
    };

    /// <summary>The <c>runnerSpeed</c> item's text (§9.2), with its period.</summary>
    public static string RunnerSpeed(SlowdownFactor factor)
    {
        string tests = BaselineText.Count(factor.Tests);
        return factor.Factor < 1
            ? $"This run's runner was {Factor(factor.Factor)}× as slow as usual (median of {tests} tests)."
            : $"This run's runner was {Factor(factor.Factor)}× slower than usual (median of {tests} tests).";
    }

    /// <summary>The <c>timeoutVerdict</c> item's text (§9.2), with its period.</summary>
    public static string Verdict(TimeoutHistory history, string branch)
    {
        string main = FindingText.Name(branch);
        double p99 = history.Cited.P99;
        double limit = history.OldMs!.Value;
        bool seconds = InSeconds([p99, limit]);
        return history.Verdict switch
        {
            TimeoutVerdictKind.Rerun =>
                $"The old limit cleared p99 on {main}, and this runner was {Factor(history.Cited.Factor!.Factor)}× slower: re-run, don't change the test.",
            TimeoutVerdictKind.SuiteSlowdown =>
                $"The old limit cleared p99 on {main}, but the suite ran {Factor(history.Cited.Factor!.Factor)}× slower and production code changed: slow runner or shared code changed.",
            TimeoutVerdictKind.LimitHeld =>
                $"p99 {Duration(p99, seconds)} on {main} is within the old {Duration(limit, seconds)} limit.",
            _ =>
                $"p99 {Duration(p99, seconds)} on {main} is above the old {Duration(limit, seconds)} limit: it was already tight.",
        };
    }

    /// <summary>A slowdown factor for text: one decimal, a trailing <c>.0</c> dropped (§9.1).</summary>
    public static string Factor(double factor) =>
        Decimals.Round(factor, 1).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>A <c>timeoutChange</c> item's text (§9.2), with its period.</summary>
    public static string Item(TimeoutSignal signal)
    {
        double? old = TimeoutPairing.Declared(signal.Old.Limit);
        string oldText = FindingText.Quote(signal.Old.Limit.Text);
        if (signal.Change == TimeoutChangeKind.Raised)
        {
            (string o, string n) = Pair(old!.Value, TimeoutPairing.Declared(signal.New!.Limit)!.Value);
            string text = $"Timeout raised from {o} to {n}";
            if (signal.Ratio is { } ratio)
                text += $" ({Ratio(ratio)}×)";
            if (!string.Equals(signal.Old.Limit.Source, signal.New.Limit.Source, StringComparison.Ordinal))
                text += $" ({oldText} → {FindingText.Quote(signal.New.Limit.Text)})";
            return text + ".";
        }

        if (signal.Change == TimeoutChangeKind.Unbounded)
            return $"Timeout of {Single(old!.Value)} made unbounded: {FindingText.Quote(signal.New!.Limit.Text)}.";

        return old is { } ms
            ? $"Timeout of {Single(ms)} removed: {oldText}."
            : $"Timeout removed: {oldText}.";
    }

    /// <summary>The <c>unseenLimit</c> item's text (§9.2), with its period.</summary>
    public static string Unseen(IReadOnlyList<string> helperNames)
    {
        string more = helperNames.Count > 1
            ? $" and {(helperNames.Count - 1).ToString(CultureInfo.InvariantCulture)} more"
            : string.Empty;
        return $"The test now calls {FindingText.Quote(helperNames[0])}{more}, which may set the limit.";
    }

    private static (string Old, string New) Pair(double old, double @new)
    {
        bool seconds = InSeconds([old, @new]);
        return (Duration(old, seconds), Duration(@new, seconds));
    }

    private static string Single(double ms) => Duration(ms, InSeconds([ms]));
}
