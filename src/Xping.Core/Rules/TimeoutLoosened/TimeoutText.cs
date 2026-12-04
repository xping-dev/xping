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

    /// <summary>The message's change part (§9.3).</summary>
    public static string Change(TimeoutSignal signal)
    {
        double? old = TimeoutPairing.Declared(signal.Old.Limit);
        if (signal.Change == TimeoutChangeKind.Raised)
        {
            (string o, string n) = Pair(old!.Value, TimeoutPairing.Declared(signal.New!.Limit)!.Value);
            return signal.Ratio is { } ratio
                ? $"Timeout raised {Ratio(ratio)}× ({o} → {n})"
                : $"Timeout raised from {o} to {n}";
        }

        if (signal.Change == TimeoutChangeKind.Unbounded)
            return $"Timeout of {Single(old!.Value)} made unbounded";

        return old is { } ms
            ? $"Timeout of {Single(ms)} removed"
            : $"Timeout {FindingText.Quote(signal.Old.Limit.Text)} removed";
    }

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
