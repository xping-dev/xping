// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>
/// Plans and writes fingerprint markers into one test file (Spec 042 §12.1), for
/// <c>xping fingerprint add</c>. One per language; <c>Xping.Core</c> can't reference an analyzer, so
/// the command goes through this. Every member is pure: no IO, no values drawn.
/// </summary>
public interface IFingerprintWriter
{
    /// <summary>The languages this writer reads, as in <see cref="FileFacts.Language"/>.</summary>
    IReadOnlyList<string> Languages { get; }

    /// <summary>
    /// The fingerprint attribute classes a file declares (§7.2): every top-level class whose name
    /// passes <c>FingerprintAttributes.IsMatch</c>, accepted or not, so <c>--attribute</c> can see a
    /// rejected <c>Xping.TestFingerprintAttribute</c> (§7.3 <c>typeExists</c>).
    /// </summary>
    /// <param name="path">The repo-relative path.</param>
    /// <param name="text">The file's text.</param>
    /// <param name="cancellationToken">Stops the parse.</param>
    /// <returns>The classes, in source order.</returns>
    IReadOnlyList<AttributeClass> FindAttributeClasses(string path, string text, CancellationToken cancellationToken);

    /// <summary>Plans one file: what happens to each of its tests (§5, §6).</summary>
    /// <param name="path">The repo-relative path.</param>
    /// <param name="text">The file as read, line ends kept (§11.1).</param>
    /// <param name="projectAttribute">The project attribute (§7.2), or null when the project has none.</param>
    /// <param name="cancellationToken">Stops the parse.</param>
    /// <returns>The plan.</returns>
    FingerprintPlan Plan(string path, string text, AttributeClass? projectAttribute, CancellationToken cancellationToken);

    /// <summary>Writes a plan's markers.</summary>
    /// <param name="plan">A plan this writer made.</param>
    /// <param name="values"><see cref="FingerprintPlan.ValuesNeeded"/> new values, in order.</param>
    /// <returns>The new text; the plan's own text when nothing changes.</returns>
    string Apply(FingerprintPlan plan, IReadOnlyList<string> values);
}

/// <summary>A class a file declares whose name is a fingerprint attribute's (Spec 042 §7.2).</summary>
/// <param name="Namespace">The namespace it is declared in, dotted; null for the global namespace.</param>
/// <param name="Name">The class name as declared (<c>TestFingerprintAttribute</c>).</param>
/// <param name="Accepted">Whether it passes §7.2, so <c>[Name("…")]</c> compiles against it.</param>
public sealed record AttributeClass(string? Namespace, string Name, bool Accepted);

/// <summary>How a file was planned (Spec 042 §5.2).</summary>
public enum FilePlanStatus
{
    /// <summary>Parsed and planned.</summary>
    Planned,

    /// <summary>The file doesn't parse (Spec 012 §3.1): its tests are unknown.</summary>
    Unparsed,

    /// <summary>A generated file: left alone, counted.</summary>
    Generated,
}

/// <summary>The plan for one file (Spec 042 §12.1).</summary>
/// <param name="Path">The repo-relative path.</param>
/// <param name="Text">The file as read.</param>
/// <param name="Status">How it was planned.</param>
/// <param name="Tests">Every test (§2), by span start, then name; empty unless <see cref="FilePlanStatus.Planned"/>.</param>
/// <param name="ProjectAttributeName">Rule 1's qualified name (§6.2); null when the project has none.</param>
/// <param name="ValuesNeeded">The new values <see cref="IFingerprintWriter.Apply"/> takes; twins share one (§5.1).</param>
public sealed record FingerprintPlan(
    string Path,
    string Text,
    FilePlanStatus Status,
    IReadOnlyList<PlannedTest> Tests,
    string? ProjectAttributeName,
    int ValuesNeeded);

/// <summary>The kind of a new marker (Spec 042 §6.2).</summary>
public enum MarkerKind
{
    /// <summary>The native attribute.</summary>
    Attribute,

    /// <summary>The <c>// xping:fp</c> comment.</summary>
    Comment,
}

/// <summary>
/// What happens to one test (Spec 042 §5). The CLI, not the writer, turns <see cref="Add"/>,
/// <see cref="FillLiteral"/> and <see cref="CopyFromTwin"/> into "not added" for a file it won't
/// write (§4.3).
/// </summary>
public enum TestAction
{
    /// <summary>The test has a fingerprint: left alone.</summary>
    HasFingerprint,

    /// <summary>A new marker with a new value.</summary>
    Add,

    /// <summary>A new value written inside a blank literal (§5.3).</summary>
    FillLiteral,

    /// <summary>A twin's value written (§5.1): in a new marker, or inside a blank literal.</summary>
    CopyFromTwin,

    /// <summary>A native marker whose first argument isn't a plain string literal (§5.3).</summary>
    NotLiteral,

    /// <summary>Markers that disagree and leave no fingerprint (§5.3).</summary>
    Conflict,

    /// <summary>No anchor for the marker (§6.4).</summary>
    NoPlace,

    /// <summary>Twins that carry two or more values or have a marker problem (§5.1).</summary>
    TwinsDisagree,
}

/// <summary>One test of a plan (Spec 042 §12.1).</summary>
/// <param name="Name">The declaring name (Spec 012 §5).</param>
/// <param name="Span">The facts' span (Spec 012 §8.1).</param>
/// <param name="Fingerprint">The resolved fingerprint (Spec 012 §6.3); null when there is none.</param>
/// <param name="Values">Every raw marker value, as Spec 033's <see cref="MarkedTest.Values"/>.</param>
/// <param name="Action">What happens to it.</param>
/// <param name="Marker">
/// <see cref="TestAction.Add"/> and <see cref="TestAction.CopyFromTwin"/>: the kind of the marker
/// written (§6.2); null when a blank literal is filled.
/// </param>
/// <param name="AttributeName">For an attribute written: its name, as rule 1 or 2 gives it.</param>
/// <param name="ValueIndex"><see cref="TestAction.Add"/>, <see cref="TestAction.FillLiteral"/>: the index into Apply's values.</param>
/// <param name="TwinValue"><see cref="TestAction.CopyFromTwin"/>: the twin's value.</param>
public sealed record PlannedTest(
    string Name,
    Span Span,
    string? Fingerprint,
    IReadOnlyList<string> Values,
    TestAction Action,
    MarkerKind? Marker,
    string? AttributeName,
    int? ValueIndex,
    string? TwinValue);
