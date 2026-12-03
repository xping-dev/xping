// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers;

/// <summary>Shapes the untrusted text a provider gives (§4.4).</summary>
internal static class ProviderText
{
    /// <summary>
    /// Cuts a value to at most <paramref name="max"/> UTF-16 code units, one shorter when the cut would
    /// split a surrogate pair.
    /// </summary>
    public static string? Cut(string? value, int max)
    {
        if (value is null || value.Length <= max)
            return value;

        int length = char.IsHighSurrogate(value[max - 1]) ? max - 1 : max;
        return value[..length];
    }
}
