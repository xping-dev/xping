// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics.Baselines;

namespace Xping.Core.Rules.TestSkipped;

/// <summary>
/// Spec 030 §9: XP003's item texts and message parts. Untrusted text goes through
/// <see cref="FindingText"/>: reasons and excerpts quoted, names as names.
/// </summary>
internal static class TestSkippedText
{
    /// <summary>The <c>how</c> value of a skip in <c>data</c>, as in the facts (Spec 003 §5).</summary>
    public static string? How(SkipHow? how) => how switch
    {
        SkipHow.Attribute => "attribute",
        SkipHow.Explicit => "explicit",
        SkipHow.Runtime => "runtime",
        SkipHow.Inconclusive => "inconclusive",
        _ => null,
    };

    /// <summary>The <c>how</c> value of a disabled test in <c>data</c>, as in the facts.</summary>
    public static string? How(DisabledHow? how) => how switch
    {
        DisabledHow.CommentedOut => "commentedOut",
        DisabledHow.Preprocessor => "preprocessor",
        DisabledHow.AttributeRemoved => "attributeRemoved",
        _ => null,
    };

    /// <summary>A skip's reason, or null when it has none (an empty one included).</summary>
    public static string? Reason(SkipFact skip) => string.IsNullOrEmpty(skip.Reason) ? null : skip.Reason;

    /// <summary>The <c>testSkipped</c> item's text.</summary>
    public static string SkipItem(StopSignal signal)
    {
        SkipFact skip = signal.Version.Test.Skip!;
        if (signal.Widened)
        {
            return signal.ScopeWidened
                ? "Skip widened from some cases to the whole test."
                : "Skip no longer depends on a condition.";
        }

        string how = skip.How switch
        {
            SkipHow.Attribute => " by an attribute",
            SkipHow.Explicit => " as explicit",
            SkipHow.Runtime => " at run time",
            SkipHow.Inconclusive => " as inconclusive",
            _ => string.Empty,
        };
        string text = "Skip added"
            + (skip.Cases ? " to some cases" : string.Empty)
            + (skip.Conditional ? " under a condition" : string.Empty)
            + how;

        // Spec 015 §6 leaves the reason out both when there is none and when it can't be read, so
        // the text never says "no reason".
        if (Reason(skip) is { } reason)
            text += ": " + FindingText.Quote(reason);
        return text + ".";
    }

    /// <summary>The <c>testDisabled</c> item's text.</summary>
    public static string DisabledItem(DisabledHow? how) => how switch
    {
        DisabledHow.CommentedOut => "Test commented out.",
        DisabledHow.Preprocessor => "Test compiled out by a constant-false `#if`.",
        DisabledHow.AttributeRemoved => "Test attribute removed: the method no longer runs as a test.",
        _ => "Test disabled.",
    };

    /// <summary>The <c>testDeleted</c> item's text.</summary>
    public static string DeletedItem(TestChange change)
    {
        string text = change.Old!.File.Status == FileChangeStatus.Deleted ? "Test deleted along with its file" : "Test deleted";
        if (change.AmbiguousWith.Count > 0)
            text += "; it may have been renamed to " + Candidates(change.AmbiguousWith);
        return text + ".";
    }

    /// <summary>The <c>flakinessClaim</c> item's text.</summary>
    public static string ClaimItem(ClaimSource source)
    {
        string who = source.From switch
        {
            ClaimFrom.SkipReason => "The skip reason",
            ClaimFrom.Title => "The PR title",
            ClaimFrom.Description => "The PR description",
            _ => "A commit message",
        };
        return $"{who} says flaky: {FindingText.Quote(source.Excerpt)}.";
    }

    /// <summary>The <c>classUnderTestChanged</c> item's text.</summary>
    public static string ClassItem(ClassUnderTestChange classUnderTest, IReadOnlyList<string> deletedPaths) =>
        $"{FindingText.Name(classUnderTest.Type)} also changed in this diff{DeletedPart(deletedPaths)}.";

    /// <summary>The message's class suffix (§9.3), with its leading space.</summary>
    public static string ClassSuffix(ClassUnderTestChange classUnderTest, IReadOnlyList<string> deletedPaths) =>
        $" {FindingText.Name(classUnderTest.Type)} also changed{DeletedPart(deletedPaths)}.";

    /// <summary>The <c>flakinessVerdict</c> item's text (§9.2).</summary>
    public static string VerdictItem(CitedHistory history, string branch)
    {
        string phrase = BaselineEvidence.FailurePhrase(history.Cited.Stats, branch);
        return history.Verdict switch
        {
            FlakinessVerdictKind.NotFlaky => $"History doesn't back the claim: {phrase}.",
            FlakinessVerdictKind.Flaky => $"History backs the claim: {phrase}, so link an issue to track it.",
            _ => $"History shows failures but no retry passes: {phrase}.",
        };
    }

    /// <summary>
    /// The message (§9.3): change, <c>as flaky</c>, reason, candidates, history, low confidence,
    /// class suffix.
    /// </summary>
    public static string Message(StopSignal signal, CitedClaim? claim, CitedHistory? history, string? branch, string? classSuffix)
    {
        string message = Change(signal);
        if (claim is not null)
            message += " as flaky";
        if (signal.Kind == StopKind.Skipped && claim is null && Reason(signal.Version.Test.Skip!) is { } reason)
            message += ": " + FindingText.Quote(reason);
        if (signal.Kind == StopKind.Deleted && signal.Change.AmbiguousWith.Count > 0)
            message += " (or renamed to " + Candidates(signal.Change.AmbiguousWith) + ")";
        if (history is not null)
        {
            string phrase = BaselineEvidence.FailurePhrase(history.Cited.Stats, branch!);
            message += history.Verdict switch
            {
                FlakinessVerdictKind.NotFlaky => ", but " + phrase,
                FlakinessVerdictKind.Flaky => "; " + phrase + ": link an issue",
                FlakinessVerdictKind.FailedNotFlaky => "; " + phrase + ", none passed on retry",
                _ => "; " + phrase,
            };
            if (history.Confidence.Level == HistoryConfidenceLevel.Low)
                message += " (low confidence)";
        }

        return message + "." + classSuffix;
    }

    // The change part of the message.
    private static string Change(StopSignal signal)
    {
        TestFacts test = signal.Version.Test;
        switch (signal.Kind)
        {
            case StopKind.Deleted:
                return "Test deleted";
            case StopKind.Disabled:
                return test.Disabled!.How switch
                {
                    DisabledHow.CommentedOut => "Test commented out",
                    DisabledHow.Preprocessor => "Test compiled out",
                    DisabledHow.AttributeRemoved => "Test attribute removed",
                    _ => "Test disabled",
                };
        }

        if (signal.Widened)
            return signal.ScopeWidened ? "Skip widened to the whole test" : "Skip made unconditional";

        SkipFact skip = test.Skip!;
        string verb = skip.How switch
        {
            SkipHow.Explicit => "made explicit",
            SkipHow.Inconclusive => "made inconclusive",
            _ => "skipped",
        };
        return (skip.Cases ? "Some cases " : "Test ") + verb + (skip.Conditional ? " under a condition" : string.Empty);
    }

    // Short names (§2): `A`; one of `A`, `B`; one of `A`, `B` and 2 more.
    private static string Candidates(IReadOnlyList<TestVersion> candidates)
    {
        string[] names = [.. candidates.Select(c => FindingText.Name(FlakinessClaims.ShortName(c)))];
        return names.Length switch
        {
            1 => names[0],
            2 => $"one of {names[0]}, {names[1]}",
            _ => $"one of {names[0]}, {names[1]} and {More(names.Length - 2)} more",
        };
    }

    private static string DeletedPart(IReadOnlyList<string> deletedPaths) =>
        deletedPaths.Count switch
        {
            0 => string.Empty,
            1 => $": {FindingText.Name(deletedPaths[0])} deleted",
            _ => $": {FindingText.Name(deletedPaths[0])} and {More(deletedPaths.Count - 1)} more deleted",
        };

    private static string More(int count) => count.ToString(CultureInfo.InvariantCulture);
}
