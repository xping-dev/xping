// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.TestSkipped;

/// <summary>Which way a test stopped running (Spec 030 §5).</summary>
internal enum StopKind
{
    /// <summary>A skip added or widened (§5.1).</summary>
    Skipped,

    /// <summary>No longer a test (§5.2).</summary>
    Disabled,

    /// <summary>No new version (§5.3).</summary>
    Deleted,
}

/// <summary>
/// One XP003 signal: a new version (or, for a deletion, the old one) that stopped running.
/// </summary>
/// <param name="Kind">Which signal.</param>
/// <param name="Change">The change the finding goes on (§4).</param>
/// <param name="Version">The new version; the old one for a deletion.</param>
/// <param name="Compared">The compared old version (§5.1, §5.2); the old version for a deletion.</param>
/// <param name="HistoryVersions">
/// The old versions history is read for (§7.1): every one a skip widens, every running one for a
/// disabled test, the old version for a deletion. <paramref name="Compared"/> is the first.
/// </param>
/// <param name="Widened">For a skip: an old skip got wider, rather than a skip being added.</param>
/// <param name="ScopeWidened">For a widened skip: its scope got wider (scope wins when both did).</param>
internal sealed record StopSignal(
    StopKind Kind,
    TestChange Change,
    TestVersion Version,
    TestVersion Compared,
    IReadOnlyList<TestVersion> HistoryVersions,
    bool Widened = false,
    bool ScopeWidened = false)
{
    /// <summary>
    /// §5: <c>high</c> except for a conditional skip and an ambiguous deletion, which are
    /// <c>medium</c> with ceiling <c>info</c>.
    /// </summary>
    public bool High => Kind switch
    {
        StopKind.Skipped => !Version.Test.Skip!.Conditional,
        StopKind.Deleted => Change.AmbiguousWith.Count == 0,
        _ => true,
    };
}

/// <summary>Spec 030 §5: which new versions and deletions stopped a test from running.</summary>
internal static class SkipComparison
{
    /// <summary>A version without <c>disabled</c> (§2).</summary>
    public static bool Live(TestFacts test) => test.Disabled is null;

    /// <summary>
    /// Live and without an unconditional whole-test skip (§5.2): a test that ran, at least in
    /// part.
    /// </summary>
    public static bool Running(TestFacts test) =>
        Live(test) && test.Skip is not { Conditional: false, Cases: false };

    /// <summary>
    /// §5.1: the signal of one new version of a group, compared with the group's old versions;
    /// null when it didn't stop running.
    /// </summary>
    public static StopSignal? ForNew(ChangeGroup group, TestChange change, TestVersion version)
    {
        TestFacts test = version.Test;
        if (test.Disabled is not null)
        {
            TestVersion[] running = [.. group.Old.Where(o => Running(o.Test))];
            return running.Length == 0 ? null : new StopSignal(StopKind.Disabled, change, version, running[0], running);
        }

        if (test.Skip is not { } skip)
            return null;

        // The first widened old version decides the wording; every one is read for history (§7.1).
        List<TestVersion> widened = [];
        StopSignal? signal = null;
        foreach (TestVersion old in group.Old)
        {
            if (!Live(old.Test))
                continue;

            if (old.Test.Skip is not { } oldSkip)
            {
                widened.Add(old);
                signal ??= new StopSignal(StopKind.Skipped, change, version, old, widened);
                continue;
            }

            int scope = Scope(skip).CompareTo(Scope(oldSkip));
            int firmness = Firmness(skip).CompareTo(Firmness(oldSkip));
            if (scope >= 0 && firmness >= 0 && (scope > 0 || firmness > 0))
            {
                widened.Add(old);
                signal ??= new StopSignal(StopKind.Skipped, change, version, old, widened, Widened: true, ScopeWidened: scope > 0);
            }
        }

        return signal;
    }

    /// <summary>§5.3: a deletion of a running test; null for any other change.</summary>
    public static StopSignal? ForDeleted(TestChange change) =>
        change is { Kind: TestChangeKind.Deleted, Old: { } old } && Running(old.Test)
            ? new StopSignal(StopKind.Deleted, change, old, old, [old])
            : null;

    // cases < test.
    private static int Scope(SkipFact skip) => skip.Cases ? 0 : 1;

    // conditional < unconditional.
    private static int Firmness(SkipFact skip) => skip.Conditional ? 0 : 1;
}
