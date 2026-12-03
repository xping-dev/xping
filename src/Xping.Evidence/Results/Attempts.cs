// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Evidence.Results;

/// <summary>
/// Numbers the attempts of result files (Spec 020 §7.3): within an attempt group, from 1 in
/// order. The first is <see cref="AttemptOrigin.Initial"/>, later ones
/// <see cref="AttemptOrigin.FrameworkRetry"/>, a retry the reporting tool saw.
/// </summary>
internal static class Attempts
{
    /// <summary>The attempt of each item, in order.</summary>
    /// <typeparam name="TGroup">What makes two items one test's attempts.</typeparam>
    /// <param name="groups">Each item's attempt group, in document order.</param>
    /// <param name="comparer">How groups compare.</param>
    /// <returns>One attempt per item.</returns>
    public static IReadOnlyList<Attempt> Number<TGroup>(IEnumerable<TGroup> groups, IEqualityComparer<TGroup>? comparer = null)
        where TGroup : notnull
    {
        ArgumentNullException.ThrowIfNull(groups);

        Dictionary<TGroup, int> seen = new(comparer);
        List<Attempt> attempts = [];
        foreach (TGroup group in groups)
        {
            int number = seen.TryGetValue(group, out int previous) ? previous + 1 : 1;
            seen[group] = number;
            attempts.Add(new Attempt
            {
                Number = number,
                Origin = number == 1 ? AttemptOrigin.Initial : AttemptOrigin.FrameworkRetry,
            });
        }

        return attempts;
    }
}
