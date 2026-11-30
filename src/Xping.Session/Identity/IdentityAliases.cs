// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Session.Identity;

/// <summary>
/// History continuity at adoption (Spec 002 §8): when a test gets a fingerprint, the FQN key it had
/// before is aliased to its new fingerprint key, so its earlier history carries over.
/// </summary>
public static class IdentityAliases
{
    /// <summary>The alias one execution implies: the FQN key it would have had without its fingerprint → its key.</summary>
    /// <param name="identity">The identity.</param>
    /// <returns>The alias, or null when the identity is not fingerprinted or is indistinct.</returns>
    public static (string From, string To)? Of(TestIdentity identity)
    {
        if (identity is null)
            throw new ArgumentNullException(nameof(identity));

        // An indistinct key is shared by two tests, so neither may claim the old history.
        if (identity.KeyKind != IdentityKeyKind.Fingerprint || identity.Indistinct == true)
            return null;

        string runName = IdentityKeys.RunName(identity.FullyQualifiedName, identity.ConcreteClass);
        return (IdentityKeys.ForRunName(runName, identity.CaseId), identity.Key);
    }

    /// <summary>
    /// Collects the aliases a sequence of sessions implies, each with the position of the first
    /// session that implies it. Ambiguous aliases are left out: an FQN key that maps to two
    /// fingerprint keys (two tests renamed into each other's names) or a fingerprint key that two FQN
    /// keys map to (a copied fingerprint). Their old histories stay under their FQN keys.
    /// </summary>
    /// <param name="sessionsInRecordOrder">The sessions, oldest first, in the order they were recorded.</param>
    /// <returns>The aliases to apply, by <see cref="IdentityAlias.FirstSeen"/> then <see cref="IdentityAlias.From"/>.</returns>
    public static IReadOnlyList<IdentityAlias> Collect(IReadOnlyList<TestSession> sessionsInRecordOrder)
    {
        if (sessionsInRecordOrder is null)
            throw new ArgumentNullException(nameof(sessionsInRecordOrder));

        Dictionary<(string From, string To), int> firstSeen = [];
        for (int position = 0; position < sessionsInRecordOrder.Count; position++)
        {
            foreach (TestExecution execution in sessionsInRecordOrder[position].Executions)
            {
                if (Of(execution.Identity) is { } alias && !firstSeen.ContainsKey(alias))
                    firstSeen.Add(alias, position);
            }
        }

        HashSet<string> ambiguousFrom = Repeated(firstSeen.Keys.Select(a => a.From));
        HashSet<string> ambiguousTo = Repeated(firstSeen.Keys.Select(a => a.To));

        return
        [
            .. firstSeen
                .Where(a => !ambiguousFrom.Contains(a.Key.From) && !ambiguousTo.Contains(a.Key.To))
                .Select(a => new IdentityAlias(a.Key.From, a.Key.To, a.Value))
                .OrderBy(a => a.FirstSeen)
                .ThenBy(a => a.From, StringComparer.Ordinal),
        ];
    }

    // The pairs are distinct, so a key seen twice on one side maps to two keys on the other.
    private static HashSet<string> Repeated(IEnumerable<string> keys) =>
        [.. keys.GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Skip(1).Any()).Select(g => g.Key)];
}

/// <summary>An FQN key whose history carries over to a fingerprint key (Spec 002 §8).</summary>
/// <param name="From">The FQN key.</param>
/// <param name="To">The fingerprint key.</param>
/// <param name="FirstSeen">The position of the first session that implies the alias.</param>
public sealed record IdentityAlias(string From, string To, int FirstSeen)
{
    /// <summary>
    /// Whether a run under <see cref="From"/> at <paramref name="position"/> belongs to the
    /// fingerprinted test. Only runs recorded before the alias was first seen do: a later run under
    /// the old FQN key is a new test that took the name.
    /// </summary>
    /// <param name="position">The run's position in the same record order.</param>
    /// <returns>True for positions before <see cref="FirstSeen"/>.</returns>
    public bool Covers(int position) => position < FirstSeen;
}
