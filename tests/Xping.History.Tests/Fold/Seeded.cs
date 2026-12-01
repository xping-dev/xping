// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Tests.Fold;

/// <summary>
/// A tiny fixed generator (SplitMix64) for generated histories, so they don't change between .NET
/// versions as <see cref="Random"/>'s might.
/// </summary>
internal sealed class Seeded(ulong seed)
{
    private ulong _state = seed;

    /// <summary>A value in [0, <paramref name="exclusiveMax"/>).</summary>
    public int Next(int exclusiveMax)
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (int)((z ^ (z >> 31)) % (ulong)exclusiveMax);
    }

    /// <summary>A value in [<paramref name="min"/>, <paramref name="exclusiveMax"/>).</summary>
    public int Next(int min, int exclusiveMax) => min + Next(exclusiveMax - min);
}
