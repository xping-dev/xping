// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.Fingerprints;

/// <summary>The evidence and messages of XP006–XP008 (Spec 033 §8).</summary>
internal static class FingerprintText
{
    /// <summary>The most other uses a finding cites (§8.2).</summary>
    public const int MaxCited = 10;

    public const string MissingMessage = "No fingerprint, so a rename loses this test's history; run `xping fingerprint add`.";

    /// <summary>
    /// How a message names another test (§2): for C#, the last two <c>.</c>-separated parts of its
    /// name, so a copy into another class doesn't read as the test itself; the whole name elsewhere.
    /// </summary>
    public static string UseName(string name, string language)
    {
        if (!string.Equals(language, "csharp", StringComparison.Ordinal))
            return name;

        int last = name.LastIndexOf('.');
        if (last <= 0)
            return name;
        int previous = name.LastIndexOf('.', last - 1);
        return previous < 0 ? name : name[(previous + 1)..];
    }

    /// <summary>A <c>fingerprintUse</c> item (§8.2) and its location.</summary>
    public static (Evidence Item, FindingLocation Location) Use(string fingerprint, OtherUse use)
    {
        Dictionary<string, EvidenceValue> data = new()
        {
            ["fingerprint"] = EvidenceValue.Of(fingerprint),
            ["name"] = EvidenceValue.Of(use.Name),
            ["path"] = EvidenceValue.Of(use.Path),
            ["line"] = EvidenceValue.Of(use.Span.Line),
            ["inDiff"] = EvidenceValue.Of(use.InDiff),
        };
        string text = $"{FindingText.Name(UseName(use.Name, use.Language))} in {FindingText.Name(use.Path)} line {Number(use.Span.Line)} has the same fingerprint.";
        return (Item("fingerprintUse", data, text), new FindingLocation(use.Path, LocationSide.Head, use.Span));
    }

    /// <summary>The <c>fingerprintDuplicated</c> item's text.</summary>
    public static string Duplicated(string fingerprint, int others, bool kept)
    {
        string tests = others == 1 ? "1 other test" : $"{Number(others)} other tests";
        return kept
            ? $"Fingerprint {FindingText.Quote(fingerprint)} is also on {tests}; this test had it before this change."
            : $"Fingerprint {FindingText.Quote(fingerprint)} is also on {tests}.";
    }

    /// <summary>XP006's message (§8.3).</summary>
    public static string DuplicatedMessage(string fingerprint, OtherUse first, int others, bool kept) =>
        $"Fingerprint {FindingText.Quote(fingerprint)} is also on {Named(first)}{More(others)}"
        + (kept ? "; this test already had it." : ".");

    /// <summary>The <c>fingerprintChanged</c> item's text.</summary>
    public static string Changed(string old, string? @new) =>
        @new is null
            ? $"Fingerprint {FindingText.Quote(old)} removed."
            : $"Fingerprint changed from {FindingText.Quote(old)} to {FindingText.Quote(@new)}.";

    /// <summary>XP007's message (§8.3); <paramref name="first"/> is set for a duplicate fix.</summary>
    public static string ChangedMessage(string old, string? @new, OtherUse? first, int others)
    {
        string f = FindingText.Quote(old);
        if (first is null)
        {
            return @new is null
                ? $"Fingerprint {f} removed: the test's history stays under it."
                : $"Fingerprint changed from {f} to {FindingText.Quote(@new)}: the test's history stays under the old one.";
        }

        return @new is null
            ? $"Fingerprint {f} removed, fixing a duplicate: it stays on {Named(first)}{More(others)}."
            : $"Fingerprint changed from {f} to {FindingText.Quote(@new)}, fixing a duplicate: {f} stays on {Named(first)}{More(others)}.";
    }

    /// <summary>The <c>testPaired</c> item's text.</summary>
    public static string Paired(TestChange change)
    {
        TestVersion old = change.Old!;
        string previous = FindingText.Name(UseName(old.Test.Name, old.File.Language));
        if (change.PairedBy == TestPairing.Body)
            return $"Paired with {previous} by body, {Number(Percent(change.Score!.Value))} % similar.";

        return string.Equals(old.Test.Name, change.New!.Test.Name, StringComparison.Ordinal)
            ? "Same test name as before."
            : $"Paired with {previous} by method name after a class rename.";
    }

    /// <summary>A score as a whole percentage, rounded down (§8.2).</summary>
    public static long Percent(double score)
    {
        // Through decimal, so 0.29 reads as 29, not 28 from 28.999999999999996.
        return (long)decimal.Floor((decimal)score * 100);
    }

    /// <summary>The <c>fingerprintMissing</c> item's text.</summary>
    public static string Missing(TestChangeKind kind) =>
        kind == TestChangeKind.Added ? "Added without a fingerprint." : "Changed without a fingerprint.";

    /// <summary>A change kind as evidence data, camelCase.</summary>
    public static string Kind(TestChangeKind kind) => kind switch
    {
        TestChangeKind.Unchanged => "unchanged",
        TestChangeKind.Modified => "modified",
        TestChangeKind.Renamed => "renamed",
        TestChangeKind.Moved => "moved",
        TestChangeKind.Split => "split",
        TestChangeKind.Merged => "merged",
        TestChangeKind.Added => "added",
        _ => "deleted",
    };

    /// <summary>A diff evidence item, its text cut as a sentence.</summary>
    public static Evidence Item(string kind, Dictionary<string, EvidenceValue> data, string text) =>
        new(kind, EvidenceSource.Diff, data, FindingText.Sentence(text));

    private static string Named(OtherUse use) => FindingText.Name(UseName(use.Name, use.Language));

    private static string More(int others) =>
        others > 1 ? $" (and {Number(others - 1)} more)" : string.Empty;

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
