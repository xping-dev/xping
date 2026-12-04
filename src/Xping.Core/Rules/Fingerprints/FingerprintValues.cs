// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.Fingerprints;

/// <summary>The fingerprint values XP006 and XP007 may ask the search for (Spec 033 §4.5).</summary>
public static class FingerprintValues
{
    /// <summary>
    /// Every fingerprint on either side of every change that isn't <c>unchanged</c>, without
    /// repeats, in ordinal order: a judged version's value (XP006) and an identity pair's old value
    /// (XP007). The CLI prefetches them in one lookup.
    /// </summary>
    /// <param name="changes">The change set's test changes.</param>
    /// <returns>The values.</returns>
    public static IReadOnlyList<string> Of(IReadOnlyList<TestChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        return
        [
            .. changes
                .Where(c => c.Kind != TestChangeKind.Unchanged)
                .SelectMany(c => new[] { c.Old?.Test.Fingerprint, c.New?.Test.Fingerprint })
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }
}
