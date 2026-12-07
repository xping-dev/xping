// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.Fingerprints;

/// <summary>One other use of a fingerprint (Spec 033 §2), as the rules cite it.</summary>
/// <param name="Path">The repo-relative path on head.</param>
/// <param name="Name">The test's declaring name.</param>
/// <param name="Span">The declaration on head.</param>
/// <param name="Resolved">The value is the test's resolved fingerprint, by the search or the facts.</param>
/// <param name="Language">The file's language, for the use name.</param>
/// <param name="InDiff">The use is a judged version (§8.2).</param>
/// <param name="Established">The use is established (§2): keyed by the value and not made by the diff.</param>
internal sealed record OtherUse(string Path, string Name, Span Span, bool Resolved, string Language, bool InDiff, bool Established);

/// <summary>
/// What the three fingerprint rules share (Spec 033 §2): the judged versions, their changes, kept
/// values, and the uses of a value on head (the search plus the head versions in the diff).
/// </summary>
internal sealed class FingerprintUses
{
    private static readonly Comparer<TestVersion> VersionOrder = Comparer<TestVersion>.Create(CompareVersions);

    private readonly Dictionary<(string Path, string Name), List<TestVersion>> _live = [];
    private readonly HashSet<(string Path, string Name)> _disabled = [];
    private readonly Dictionary<TestVersion, List<TestChange>> _into = [];
    private readonly HashSet<string>? _changedPaths;

    private FingerprintUses(IReadOnlyList<TestChange> changes, IReadOnlyList<ChangedFile>? changedFiles)
    {
        _changedPaths = changedFiles is null ? null : [.. changedFiles.Select(f => f.File.Path)];

        HashSet<TestVersion> heads = [];
        foreach (TestChange change in changes)
        {
            if (change.New is not { } @new)
                continue;

            if (!_into.TryGetValue(@new, out List<TestChange>? into))
                _into[@new] = into = [];
            into.Add(change);

            if (!heads.Add(@new))
                continue;
            (string, string) key = (@new.Path, @new.Test.Name);
            if (@new.Test.Disabled is not null)
            {
                _disabled.Add(key);
                continue;
            }

            if (!_live.TryGetValue(key, out List<TestVersion>? versions))
                _live[key] = versions = [];
            versions.Add(@new);
        }

        foreach (List<TestVersion> versions in _live.Values)
            versions.Sort(VersionOrder);
        foreach (List<TestChange> into in _into.Values)
            into.Sort((a, b) => CompareOld(a.Old, b.Old));

        Judged =
        [
            .. _into
                .Where(e => e.Key.Test.Disabled is null && e.Value.Any(c => c.Kind != TestChangeKind.Unchanged))
                .Select(e => e.Key)
                .Order(VersionOrder),
        ];
    }

    /// <summary>The judged versions (§2), in subject order: path, span start, span end.</summary>
    public IReadOnlyList<TestVersion> Judged { get; }

    /// <summary>Builds the scope of one rule run.</summary>
    /// <param name="changes">The context's test changes.</param>
    /// <param name="changedFiles">The changed files; null when the rule doesn't read them (XP006, XP008).</param>
    public static FingerprintUses Of(IReadOnlyList<TestChange> changes, IReadOnlyList<ChangedFile>? changedFiles) =>
        new(changes, changedFiles);

    /// <summary>
    /// An identity pair (§2): both sides live, paired by fingerprint, name or body. Not containment:
    /// a split part or merge source is a new test.
    /// </summary>
    public static bool IsIdentityPair(TestChange change) =>
        change is { Old.Test.Disabled: null, New.Test.Disabled: null }
        && change.PairedBy is TestPairing.Fingerprint or TestPairing.Name or TestPairing.Body;

    /// <summary>
    /// The change a judged version's finding goes on (§2): for a merge, the identity pair when there
    /// is one, else the first by old version.
    /// </summary>
    public TestChange ChangeOf(TestVersion version)
    {
        List<TestChange> into = _into[version];
        return into.FirstOrDefault(IsIdentityPair) ?? into[0];
    }

    /// <summary>Every change into a head version, ordered by old version.</summary>
    public IReadOnlyList<TestChange> Into(TestVersion version) =>
        _into.TryGetValue(version, out List<TestChange>? into) ? into : [];

    /// <summary>
    /// Whether the version's fingerprint is kept (§2): some identity pair into it has an old
    /// version with the same fingerprint. False for a version without one.
    /// </summary>
    public bool IsKept(TestVersion version) =>
        version.Test.Fingerprint is { } fingerprint
        && Into(version).Any(c => IsIdentityPair(c) && string.Equals(c.Old!.Test.Fingerprint, fingerprint, StringComparison.Ordinal));

    /// <summary>
    /// The other uses of <paramref name="fingerprint"/> (§5.1, §6.2): the search's plus the live head
    /// versions in the diff that carry it, without repeats by path and name, minus every use with
    /// <paramref name="self"/>'s path and name. Search uses of a disabled head version are dropped
    /// (§4.3). In path, span start, name order.
    /// </summary>
    /// <param name="fingerprint">The value.</param>
    /// <param name="self">The test the value is asked for.</param>
    /// <param name="search">The fingerprint search; null to use the diff only.</param>
    /// <param name="cancellationToken">The rule's token.</param>
    /// <exception cref="FingerprintTooCommonException">The search can't look the value up.</exception>
    public IReadOnlyList<OtherUse> Others(string fingerprint, TestVersion self, IFingerprintSearch? search, CancellationToken cancellationToken)
    {
        Dictionary<(string Path, string Name), (Span Span, bool Resolved, string? Language)> uses = [];
        if (search is not null)
        {
            foreach (FingerprintUse use in search.Find(fingerprint, cancellationToken))
            {
                (string, string) key = (use.Path, use.TestName);
                if (_disabled.Contains(key))
                    continue;
                Merge(uses, key, use.Span, use.Resolved, null);
            }
        }

        foreach (((string Path, string Name) key, List<TestVersion> versions) in _live)
        {
            foreach (TestVersion version in versions)
            {
                if (string.Equals(version.Test.Fingerprint, fingerprint, StringComparison.Ordinal))
                    Merge(uses, key, version.Test.Span, resolved: true, version.File.Language);
            }
        }

        (string, string) own = (self.Path, self.Test.Name);
        return
        [
            .. uses
                .Where(u => u.Key != own)
                .Select(u => Use(u.Key, u.Value.Span, u.Value.Resolved, u.Value.Language))
                .Order(Comparer<OtherUse>.Create(CompareUses)),
        ];
    }

    private static void Merge(
        Dictionary<(string Path, string Name), (Span Span, bool Resolved, string? Language)> uses,
        (string Path, string Name) key,
        Span span,
        bool resolved,
        string? language)
    {
        if (uses.TryGetValue(key, out (Span Span, bool Resolved, string? Language) seen))
        {
            uses[key] = (
                Span.Compare(span, seen.Span) < 0 ? span : seen.Span,
                resolved || seen.Resolved,
                seen.Language ?? language);
            return;
        }

        uses[key] = (span, resolved, language);
    }

    private OtherUse Use((string Path, string Name) key, Span span, bool resolved, string? language)
    {
        bool inDiff = false;
        bool established;
        if (_live.TryGetValue(key, out List<TestVersion>? versions))
        {
            language ??= versions[0].File.Language;
            inDiff = versions.Any(IsJudged);

            // An unchanged test, or a judged one whose value the diff didn't put there.
            established = resolved && versions.All(v => !IsJudged(v) || IsKept(v));
        }
        else
        {
            // A search use in a changed file the diff doesn't show may have been made by the diff.
            established = resolved && _changedPaths is not null && !_changedPaths.Contains(key.Path);
        }

        return new OtherUse(key.Path, key.Name, span, resolved, language ?? Changes.FileClassifier.LanguageOf(key.Path), inDiff, established);
    }

    private bool IsJudged(TestVersion version) =>
        version.Test.Disabled is null && Into(version).Any(c => c.Kind != TestChangeKind.Unchanged);

    private static int CompareUses(OtherUse left, OtherUse right)
    {
        int order = string.CompareOrdinal(left.Path, right.Path);
        if (order == 0)
            order = Span.Compare(left.Span, right.Span);
        if (order == 0)
            order = string.CompareOrdinal(left.Name, right.Name);
        return order;
    }

    private static int CompareOld(TestVersion? left, TestVersion? right) =>
        (left, right) switch
        {
            (null, null) => 0,
            (null, _) => -1,
            (_, null) => 1,
            _ => CompareVersions(left, right),
        };

    // Path, then span start and end; then name and position, so equal spans still order.
    private static int CompareVersions(TestVersion left, TestVersion right)
    {
        int order = string.CompareOrdinal(left.Path, right.Path);
        if (order == 0)
            order = Span.Compare(left.Test.Span, right.Test.Span);
        if (order == 0)
            order = left.Side.CompareTo(right.Side);
        if (order == 0)
            order = string.CompareOrdinal(left.Test.Name, right.Test.Name);
        if (order == 0)
            order = left.Ordinal.CompareTo(right.Ordinal);
        return order;
    }
}
