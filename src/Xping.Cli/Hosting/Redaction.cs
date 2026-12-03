// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Concurrent;
using Xping.Core.Diagnostics;

namespace Xping.Cli.Hosting;

/// <summary>
/// The process-wide registry of known secrets. Scrubs them, and <see cref="SecretScrubber"/>'s
/// patterns, from text before it is shown or logged.
/// </summary>
/// <remarks>
/// <para>
/// One place, applied to every log message, every error message and every <c>--verbose</c> line,
/// so a new code path cannot forget it. It is a backstop, not a licence: code still must not put a
/// secret into a message in the first place.
/// </para>
/// <para>
/// Process-wide rather than per invocation because a secret known to one part of the process is a
/// secret everywhere in it. Tests that register a value use a unique one, so sharing is harmless.
/// Check results take a <see cref="Snapshot"/> instead, so their bytes don't depend on what else
/// the process registered (Spec 007 §12).
/// </para>
/// </remarks>
internal static class Redaction
{
    /// <summary>The text that replaces a secret.</summary>
    public const string Placeholder = SecretScrubber.Placeholder;

    private static readonly ConcurrentDictionary<string, byte> KnownSecrets = new(StringComparer.Ordinal);

    /// <summary>Registers a value this process holds, so it is scrubbed wherever it appears.</summary>
    /// <param name="secret">A token or API key. Short values are ignored (<see cref="SecretScrubber.MinimumSecretLength"/>).</param>
    public static void AddSecret(string? secret)
    {
        if (secret is { Length: >= SecretScrubber.MinimumSecretLength })
            KnownSecrets.TryAdd(secret, 0);
    }

    /// <summary>An immutable scrubber for the secrets registered so far.</summary>
    /// <returns>The scrubber.</returns>
    public static SecretScrubber Snapshot() => new(KnownSecrets.Keys);

    /// <summary>Returns <paramref name="text"/> with every secret replaced by <see cref="Placeholder"/>.</summary>
    /// <param name="text">The text to scrub.</param>
    /// <returns>The scrubbed text; empty for null.</returns>
    public static string Scrub(string? text) => Snapshot().Scrub(text);
}
