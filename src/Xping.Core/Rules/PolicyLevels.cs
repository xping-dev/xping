// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>Operations on <see cref="PolicyLevel"/>.</summary>
public static class PolicyLevels
{
    /// <summary>
    /// The lower of <paramref name="level"/> and <paramref name="ceiling"/> (Spec 004 §4.5): a
    /// ceiling only lowers.
    /// </summary>
    /// <param name="level">The level resolved from policy.</param>
    /// <param name="ceiling">
    /// The finding's ceiling, <see cref="PolicyLevel.Info"/> or <see cref="PolicyLevel.Warn"/>; null
    /// for none.
    /// </param>
    /// <returns>The capped level.</returns>
    public static PolicyLevel ApplyCeiling(PolicyLevel level, PolicyLevel? ceiling)
    {
        if (ceiling is null)
            return level;
        RequireCeiling(ceiling.Value, nameof(ceiling));
        return level < ceiling.Value ? level : ceiling.Value;
    }

    /// <summary>Refuses a ceiling that isn't <see cref="PolicyLevel.Info"/> or <see cref="PolicyLevel.Warn"/>.</summary>
    /// <param name="ceiling">The ceiling.</param>
    /// <param name="parameterName">The parameter it came from.</param>
    internal static void RequireCeiling(PolicyLevel ceiling, string parameterName)
    {
        if (ceiling is not (PolicyLevel.Info or PolicyLevel.Warn))
            throw new ArgumentOutOfRangeException(parameterName, ceiling, "A ceiling is info or warn.");
    }
}
