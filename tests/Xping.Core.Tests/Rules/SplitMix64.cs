// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Tests.Rules;

/// <summary>
/// A tiny fixed generator (SplitMix64) so harness values don't change between .NET versions, as
/// <see cref="Random"/>'s might (Spec 004 §8).
/// </summary>
internal sealed class SplitMix64
{
    private ulong _state;

    public SplitMix64(ulong seed) => _state = seed;

    public ulong Next()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>A value in [0, <paramref name="exclusiveMax"/>).</summary>
    public int Next(int exclusiveMax) => exclusiveMax <= 0 ? 0 : (int)(Next() % (ulong)exclusiveMax);

    /// <summary>A value in [0, 1).</summary>
    public double NextDouble() => (Next() >> 11) * (1.0 / (1UL << 53));

    /// <summary>A stable seed from strings (FNV-1a over UTF-16), unlike <see cref="string.GetHashCode()"/>.</summary>
    public static ulong Mix(ulong seed, params string?[] parts)
    {
        ulong hash = 0xCBF29CE484222325UL ^ seed;
        foreach (string? part in parts)
        {
            foreach (char c in part ?? "\0null")
            {
                hash ^= c;
                hash *= 0x100000001B3UL;
            }

            hash ^= 0xFF;
            hash *= 0x100000001B3UL;
        }

        return hash;
    }

    /// <summary>A Fisher–Yates shuffle into a new list.</summary>
    public List<T> Shuffle<T>(IEnumerable<T> items)
    {
        List<T> list = [.. items];
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }
}
