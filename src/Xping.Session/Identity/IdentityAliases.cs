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
    /// Collects the aliases a sequence of runs implies, each with the position of the first run that
    /// implies it (Spec 002 §8). Two aliases conflict when they share an FQN key with different
    /// fingerprint keys, or a fingerprint key with different FQN keys. First pair wins: an alias that
    /// conflicts with one first seen in an earlier run is superseded (a fingerprinted test renamed, a
    /// fingerprint changed or copied after adoption). Among the rest, conflicting aliases first seen
    /// in the same run are ambiguous (two tests renamed into each other's names, a fingerprint copied
    /// in the change that adds it). Neither kind is applied; their old histories stay under their FQN
    /// keys.
    /// </summary>
    /// <param name="runsInOrder">The runs, each a list of sessions, oldest first in history's run order.</param>
    /// <returns>The aliases to apply, by <see cref="IdentityAlias.FirstSeen"/> then <see cref="IdentityAlias.From"/>.</returns>
    public static IReadOnlyList<IdentityAlias> Collect(IReadOnlyList<IReadOnlyList<TestSession>> runsInOrder)
    {
        if (runsInOrder is null)
            throw new ArgumentNullException(nameof(runsInOrder));

        Dictionary<(string From, string To), int> firstSeen = [];
        for (int position = 0; position < runsInOrder.Count; position++)
        {
            foreach (TestSession session in runsInOrder[position])
            {
                foreach (TestExecution execution in session.Executions)
                {
                    if (Of(execution.Identity) is { } alias && !firstSeen.ContainsKey(alias))
                        firstSeen.Add(alias, position);
                }
            }
        }

        // Superseded: a pair on the same key was first seen in an earlier run, whatever that pair's
        // own status. The earliest run per key is all it takes.
        Dictionary<string, int> earliestFrom = Earliest(firstSeen, p => p.From);
        Dictionary<string, int> earliestTo = Earliest(firstSeen, p => p.To);
        var standing = firstSeen
            .Where(p => p.Value == earliestFrom[p.Key.From] && p.Value == earliestTo[p.Key.To])
            .ToList();

        // Ambiguous, among the pairs left only (a superseded pair can't make another ambiguous). The
        // pairs left on one key were all first seen in that key's earliest run, so two of them conflict.
        HashSet<string> ambiguousFrom = Repeated(standing.Select(p => p.Key.From));
        HashSet<string> ambiguousTo = Repeated(standing.Select(p => p.Key.To));

        return
        [
            .. standing
                .Where(p => !ambiguousFrom.Contains(p.Key.From) && !ambiguousTo.Contains(p.Key.To))
                .Select(p => new IdentityAlias(p.Key.From, p.Key.To, p.Value))
                .OrderBy(a => a.FirstSeen)
                .ThenBy(a => a.From, StringComparer.Ordinal),
        ];
    }

    private static Dictionary<string, int> Earliest(
        Dictionary<(string From, string To), int> firstSeen, Func<(string From, string To), string> side)
    {
        var earliest = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (KeyValuePair<(string From, string To), int> pair in firstSeen)
        {
            string key = side(pair.Key);
            if (!earliest.TryGetValue(key, out int seen) || pair.Value < seen)
                earliest[key] = pair.Value;
        }

        return earliest;
    }

    // The pairs are distinct, so a key seen twice on one side maps to two keys on the other.
    private static HashSet<string> Repeated(IEnumerable<string> keys) =>
        [.. keys.GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Skip(1).Any()).Select(g => g.Key)];
}

/// <summary>An FQN key whose history carries over to a fingerprint key (Spec 002 §8).</summary>
/// <param name="From">The FQN key.</param>
/// <param name="To">The fingerprint key.</param>
/// <param name="FirstSeen">The position of the first run that implies the alias.</param>
public sealed record IdentityAlias(string From, string To, int FirstSeen)
{
    /// <summary>
    /// Whether a run under <see cref="From"/> at <paramref name="position"/> belongs to the
    /// fingerprinted test. Only runs recorded before the alias was first seen do: a later run under
    /// the old FQN key is a new test that took the name.
    /// </summary>
    /// <param name="position">The run's position in the same run order.</param>
    /// <returns>True for positions before <see cref="FirstSeen"/>.</returns>
    public bool Covers(int position) => position < FirstSeen;
}
