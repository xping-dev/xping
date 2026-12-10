// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Facts;
using Xping.Core.Findings;

namespace Xping.Core.Rules.ExpectationChanged;

/// <summary>XP009's phrases, messages and item texts (Spec 085 §7.2, §7.3).</summary>
internal static class ExpectationChangedText
{
    /// <summary>The most UTF-16 code units of a value the message prints (§2).</summary>
    private const int MaxShownLength = 40;

    /// <summary>The phrase of a change: lower case, no period.</summary>
    public static string Phrase(ExpectationChange change)
    {
        AssertionFact before = change.Pair.Old;
        AssertionFact after = change.Pair.New;
        SubjectAspect aspect = AssertionPairs.AspectOf(after);
        string root = FindingText.Quote(after.Subject!.Root);

        if (change.Kind == ExpectationChangeKind.ExactCount)
        {
            string count = aspect == SubjectAspect.Calls ? "call count" : "count";
            return $"exact {count} on {root} changed from {Number(AssertionPairs.ExactCount(before)!.Value)} to {Number(AssertionPairs.ExactCount(after)!.Value)}";
        }

        // What a throws assertion expects is a type: named by the assertion, never shown.
        if (aspect == SubjectAspect.Throws)
            return $"expected exception of {FindingText.Quote(after.Text)} changed";
        if (!IsShown(before.Expected!) || !IsShown(after.Expected!))
            return $"expected value of {FindingText.Quote(after.Text)} changed";

        string noun = aspect == SubjectAspect.Count ? "expected count of" : "expected value on";
        return $"{noun} {root} changed from {Value(before.Expected!)} to {Value(after.Expected!)}";
    }

    /// <summary>The message of a test finding (§7.3).</summary>
    /// <param name="first">The first change.</param>
    /// <param name="more">How many other changes the finding has.</param>
    /// <param name="type">The class under test; null when there is no guess.</param>
    /// <param name="typeChanged">Whether it changed; null when unknown.</param>
    public static string Message(ExpectationChange first, int more, string? type, bool? typeChanged)
    {
        string phrase = Phrase(first);
        string suffix = more == 0 ? string.Empty : $" (and {more.ToString(CultureInfo.InvariantCulture)} more)";
        return (type, typeChanged) switch
        {
            ({ } t, true) => $"Behaviour change in {FindingText.Name(t)}: {phrase}{suffix}. Confirm it's intended.",
            ({ } t, false) => $"{Capitalize(phrase)}{suffix} with no change to {FindingText.Name(t)}. Was the old value wrong?",
            _ => $"{Capitalize(phrase)}{suffix}.",
        };
    }

    /// <summary>A change item's text.</summary>
    public static string ChangeItem(ExpectationChange change) => Capitalize(Phrase(change)) + ".";

    /// <summary>A snapshot finding's message.</summary>
    public static string SnapshotMessage(SnapshotChange change) => $"Snapshot {FindingText.Name(change.Path)} changed.";

    /// <summary>The <c>snapshotChanged</c> item's text.</summary>
    public static string SnapshotItem(SnapshotChange change) =>
        change.OldPath is { } oldPath
            ? $"Snapshot {FindingText.Name(oldPath)} renamed to {FindingText.Name(change.Path)} and changed."
            : SnapshotMessage(change);

    /// <summary>The <c>classUnderTest</c> item's text on a test finding.</summary>
    public static string ClassItem(string type, bool? changed) => changed switch
    {
        true => $"Class under test {FindingText.Name(type)} also changed.",
        false => $"Class under test {FindingText.Name(type)} didn't change.",
        null => $"Class under test {FindingText.Name(type)}; whether it changed is unknown.",
    };

    /// <summary>The <c>classUnderTest</c> item's text on a snapshot finding.</summary>
    public static string GuessedClassItem(string type) => $"Class under test {FindingText.Name(type)}, guessed from the file name.";

    /// <summary>
    /// The name findings are grouped by (§7.2): the guessed type's simple name, without an
    /// interface's <c>I</c>. Null when no name is left.
    /// </summary>
    public static string? ClassName(string type)
    {
        string name = ClassUnderTestFlags.SimpleName(type);
        if (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]))
            name = name[1..];
        return name.Length == 0 ? null : name;
    }

    private static bool IsShown(ExpectedValue value) =>
        (value.Literal || value.Resolved is not null) && AssertionPairs.EffectiveValue(value).Length <= MaxShownLength;

    // Name, not Quote: it keeps runs of spaces, which may be all that changed.
    private static string Value(ExpectedValue value) => FindingText.Name(AssertionPairs.EffectiveValue(value));

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Capitalize(string phrase) => char.ToUpperInvariant(phrase[0]) + phrase[1..];
}
