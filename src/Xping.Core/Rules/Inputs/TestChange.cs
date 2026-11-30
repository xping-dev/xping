// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;

namespace Xping.Core.Rules.Inputs;

/// <summary>How a test changed between base and head (Spec 004 §7.1, owner Spec 017).</summary>
public enum TestChangeKind
{
    /// <summary>Same body on both sides.</summary>
    Unchanged,

    /// <summary>Same declaration, body changed.</summary>
    Modified,

    /// <summary>Same file, another name.</summary>
    Renamed,

    /// <summary>Another file.</summary>
    Moved,

    /// <summary>One old test became several; one change per pair.</summary>
    Split,

    /// <summary>Several old tests became one; one change per pair.</summary>
    Merged,

    /// <summary>Only on head.</summary>
    Added,

    /// <summary>Only on base.</summary>
    Deleted,
}

/// <summary>
/// One paired test of the change set (Spec 004 §7.1). Until Spec 017 ships, tests build these by
/// hand from Spec 003 facts.
/// </summary>
public sealed record TestChange
{
    /// <summary>Creates a test change.</summary>
    /// <param name="kind">How the test changed.</param>
    /// <param name="old">The base version; null for an added test.</param>
    /// <param name="new">The head version; null for a deleted test.</param>
    /// <param name="similarity">The body similarity, when paired by it.</param>
    /// <param name="classUnderTestChanged">Spec 018's flag (Q17); null when unknown.</param>
    public TestChange(
        TestChangeKind kind,
        TestVersion? old,
        TestVersion? @new,
        double? similarity = null,
        bool? classUnderTestChanged = null)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown test change kind.");
        if ((old is null) != (kind == TestChangeKind.Added))
            throw new ArgumentException("Only an added test has no old version.", nameof(old));
        if ((@new is null) != (kind == TestChangeKind.Deleted))
            throw new ArgumentException("Only a deleted test has no new version.", nameof(@new));
        if (old is not null && old.Side != LocationSide.Base)
            throw new ArgumentException("The old version is on base.", nameof(old));
        if (@new is not null && @new.Side != LocationSide.Head)
            throw new ArgumentException("The new version is on head.", nameof(@new));

        Kind = kind;
        Old = old;
        New = @new;
        Similarity = similarity;
        ClassUnderTestChanged = classUnderTestChanged;
    }

    /// <summary>How the test changed.</summary>
    public TestChangeKind Kind { get; }

    /// <summary>The base version; null for an added test.</summary>
    public TestVersion? Old { get; }

    /// <summary>The head version; null for a deleted test.</summary>
    public TestVersion? New { get; }

    /// <summary>The body similarity, when paired by it.</summary>
    public double? Similarity { get; }

    /// <summary>Whether production code of the class under test changed (Q17); null when unknown.</summary>
    public bool? ClassUnderTestChanged { get; }

    /// <summary>
    /// The version a finding is about (§4.1): the new one, or the old one for a deleted test.
    /// </summary>
    public TestVersion Subject => New ?? Old!;
}

/// <summary>
/// One test declaration on one side of one file (Spec 004 §7.1). Refuses a side the file doesn't
/// have and a test that isn't in the file's facts on that side.
/// </summary>
public sealed record TestVersion
{
    /// <summary>Creates a test version.</summary>
    /// <param name="file">The file's facts.</param>
    /// <param name="side">Which version of the file the test is in.</param>
    /// <param name="test">The test, one of the file's tests on <paramref name="side"/>.</param>
    public TestVersion(FileFacts file, LocationSide side, TestFacts test)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(test);
        if (!Enum.IsDefined(side))
            throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown side.");

        FactsSide? facts = side switch
        {
            LocationSide.Base when file.Status != FileChangeStatus.Added => file.Old,
            LocationSide.Head when file.Status != FileChangeStatus.Deleted => file.New,
            _ => null,
        };
        if (facts is null)
            throw new ArgumentException($"The file {file.Path} has no {side} side.", nameof(side));

        TestFacts[] sameName =
        [
            .. facts.Tests
                .Where(t => string.Equals(t.Name, test.Name, StringComparison.Ordinal))
                .OrderBy(t => t.Span, Comparer<Span>.Create(Span.Compare)),
        ];
        int index = Array.IndexOf(sameName, test);
        if (index < 0)
            throw new ArgumentException($"The test {test.Name} is not in {file.Path} on {side}.", nameof(test));

        File = file;
        Side = side;
        Test = test;
        Path = side == LocationSide.Base ? file.OldPath ?? file.Path : file.Path;
        Ordinal = index + 1;
    }

    /// <summary>The file's facts.</summary>
    public FileFacts File { get; }

    /// <summary>Which version of the file the test is in.</summary>
    public LocationSide Side { get; }

    /// <summary>The test.</summary>
    public TestFacts Test { get; }

    /// <summary>The file's path on this side: the old path on base, the path on head.</summary>
    public string Path { get; }

    /// <summary>
    /// The 1-based position among declarations on this side of this file with this name, in
    /// source order (the <c>n</c> of the shared-key part, §4.1).
    /// </summary>
    public int Ordinal { get; }
}
