// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;

namespace Xping.Core.Rules.Inputs;

/// <summary>How a test changed between base and head (Spec 004 §7.1, owner Spec 017 §6).</summary>
public enum TestChangeKind
{
    /// <summary>
    /// Paired in the same file with the same name, and the facts are equal once every span and text
    /// is ignored: reformatted or moved down, nothing a rule could see.
    /// </summary>
    Unchanged,

    /// <summary>
    /// Paired in the same file with the same name, facts not equal: the body changed, or the same
    /// body gained a skip, a timeout or a new fingerprint.
    /// </summary>
    Modified,

    /// <summary>Paired in the same file with another name.</summary>
    Renamed,

    /// <summary>Paired across files, whatever the name.</summary>
    Moved,

    /// <summary>One old test became several (Spec 017 §5.1); one change per piece, all share the old version.</summary>
    Split,

    /// <summary>Several old tests became one (Spec 017 §5.2); one change per piece, all share the new version.</summary>
    Merged,

    /// <summary>Only on head: no pair and not in a split or merge.</summary>
    Added,

    /// <summary>Only on base: no pair and not in a split or merge.</summary>
    Deleted,
}

/// <summary>How the matcher found a pair (Spec 017 §9).</summary>
public enum TestPairing
{
    /// <summary>The same fingerprint, one test on each side (§4.1).</summary>
    Fingerprint,

    /// <summary>The same name, or the same member name in one file with the body score (§4.2).</summary>
    Name,

    /// <summary>The body's Dice score with a lead over the runner-up (§4.3).</summary>
    Body,

    /// <summary>A split part or merge source, by containment (§5).</summary>
    Containment,
}

/// <summary>One test change of the change set (Spec 004 §7.1, reshaped by Spec 017 §9).</summary>
public sealed record TestChange
{
    /// <summary>Creates a test change.</summary>
    /// <param name="kind">How the test changed.</param>
    /// <param name="old">The base version; null for an added test.</param>
    /// <param name="new">The head version; null for a deleted test.</param>
    /// <param name="pairedBy">How the pair was found; null exactly for added and deleted.</param>
    /// <param name="score">The Dice or containment score; present exactly for body and containment pairs.</param>
    /// <param name="ambiguousWith">
    /// For an added or deleted test, the other side's tests it was ambiguous with; empty otherwise.
    /// </param>
    /// <param name="isPrimary">False only for the non-primary pieces of a split.</param>
    public TestChange(
        TestChangeKind kind,
        TestVersion? old,
        TestVersion? @new,
        TestPairing? pairedBy = null,
        double? score = null,
        IReadOnlyList<TestVersion>? ambiguousWith = null,
        bool isPrimary = true)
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

        bool unpaired = kind is TestChangeKind.Added or TestChangeKind.Deleted;
        if ((pairedBy is null) != unpaired)
            throw new ArgumentException("Exactly an added or deleted test has no pairing.", nameof(pairedBy));
        if (pairedBy is { } how && !Enum.IsDefined(how))
            throw new ArgumentOutOfRangeException(nameof(pairedBy), pairedBy, "Unknown pairing.");

        bool scored = pairedBy is TestPairing.Body or TestPairing.Containment;
        if ((score is null) == scored)
            throw new ArgumentException("A score goes with exactly a body or containment pair.", nameof(score));
        if (score is { } value && !(value > 0 && value <= 1))
            throw new ArgumentOutOfRangeException(nameof(score), score, "A score lies in (0, 1].");

        IReadOnlyList<TestVersion> ambiguous = ambiguousWith ?? [];
        LocationSide? otherSide = kind switch
        {
            TestChangeKind.Added => LocationSide.Base,
            TestChangeKind.Deleted => LocationSide.Head,
            _ => null,
        };
        if (ambiguous.Any(v => v is null || v.Side != otherSide))
            throw new ArgumentException("Only an added or deleted test is ambiguous, with tests on the other side.", nameof(ambiguousWith));

        if (!isPrimary && kind != TestChangeKind.Split)
            throw new ArgumentException("Only a piece of a split can be non-primary.", nameof(isPrimary));

        Kind = kind;
        Old = old;
        New = @new;
        PairedBy = pairedBy;
        Score = score;
        AmbiguousWith = ambiguous;
        IsPrimary = isPrimary;
    }

    /// <summary>How the test changed.</summary>
    public TestChangeKind Kind { get; }

    /// <summary>The base version; null for an added test.</summary>
    public TestVersion? Old { get; }

    /// <summary>The head version; null for a deleted test.</summary>
    public TestVersion? New { get; }

    /// <summary>
    /// How the matcher found the pair (Spec 017 §9): for a split's successor or a merge's
    /// predecessor, what §4 found; null exactly for added and deleted.
    /// </summary>
    public TestPairing? PairedBy { get; }

    /// <summary>
    /// The Dice score for a body pair; <c>cont(n in o)</c> for a split part, <c>cont(o in n)</c>
    /// for a merge source. Null for every other pairing.
    /// </summary>
    public double? Score { get; }

    /// <summary>
    /// For an added or deleted test, the tests on the other side it was ambiguous with (§4.3), in
    /// path then span order. Empty for every other kind.
    /// </summary>
    public IReadOnlyList<TestVersion> AmbiguousWith { get; }

    /// <summary>
    /// True for every change but the non-primary pieces of a split. A rule that judges a group puts
    /// its finding on the primary change (Spec 017 §9).
    /// </summary>
    public bool IsPrimary { get; }

    /// <summary>
    /// Whether the guessed class under test changed in this diff (Spec 018 §5). Absent when neither
    /// version has a guess. The matcher leaves it absent; <see cref="ClassUnderTestFlags.Apply"/>
    /// sets it.
    /// </summary>
    public ClassUnderTestChange? ClassUnderTest { get; init; }

    /// <summary>
    /// The version a finding is about (§4.1): the new one, or the old one for a deleted test.
    /// </summary>
    public TestVersion Subject => New ?? Old!;
}

/// <summary>
/// The class-under-test flag of one test change (Spec 018 §5.1): which class was guessed and
/// whether a changed production file declares it.
/// </summary>
public sealed record ClassUnderTestChange
{
    /// <summary>Creates the flag; refuses a malformed shape.</summary>
    /// <param name="type">The guessed type, as in the facts.</param>
    /// <param name="changed">True, false, or null when unknown (§5.4).</param>
    /// <param name="paths">
    /// When <paramref name="changed"/> is true, the changed production files declaring it, ordinal
    /// and distinct; empty otherwise.
    /// </param>
    public ClassUnderTestChange(string type, bool? changed, IReadOnlyList<string> paths)
    {
        ArgumentException.ThrowIfNullOrEmpty(type);
        ArgumentNullException.ThrowIfNull(paths);
        if ((paths.Count > 0) != (changed == true))
            throw new ArgumentException("Paths are listed exactly when the class changed.", nameof(paths));
        for (int i = 0; i < paths.Count; i++)
        {
            if (string.IsNullOrEmpty(paths[i]))
                throw new ArgumentException("A path is not empty.", nameof(paths));
            if (i > 0 && string.CompareOrdinal(paths[i - 1], paths[i]) >= 0)
                throw new ArgumentException("Paths are ordinal and distinct.", nameof(paths));
        }

        Type = type;
        Changed = changed;
        Paths = [.. paths];
    }

    /// <summary>The guessed type, as in the facts (Spec 003 §3.5).</summary>
    public string Type { get; }

    /// <summary>True, false, or null when unknown (§5.4): never read null as false.</summary>
    public bool? Changed { get; }

    /// <summary>
    /// When <see cref="Changed"/> is true, the changed production files declaring the type
    /// (<c>ChangedFile.File.Path</c>), ordinal and distinct; empty otherwise.
    /// </summary>
    public IReadOnlyList<string> Paths { get; }

    /// <inheritdoc/>
    public bool Equals(ClassUnderTestChange? other) =>
        other is not null
        && string.Equals(Type, other.Type, StringComparison.Ordinal)
        && Changed == other.Changed
        && Paths.SequenceEqual(other.Paths, StringComparer.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Type, StringComparer.Ordinal);
        hash.Add(Changed);
        foreach (string path in Paths)
            hash.Add(path, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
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
