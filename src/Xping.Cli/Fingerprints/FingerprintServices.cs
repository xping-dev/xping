// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp;
using Xping.Core.Facts;
using Xping.Session.Identity;

namespace Xping.Cli.Fingerprints;

/// <summary>
/// What <c>fingerprint add</c> is built with (Spec 042 §12.2): the writers and the value generator.
/// Always <see cref="Default"/>; a seam so tests draw sequential values, swap a writer, or act
/// between the stages.
/// </summary>
/// <param name="Writers">The writers; the first that reads a language is used.</param>
/// <param name="Generator">Draws the new values (Spec 002 §6.1).</param>
internal sealed record FingerprintServices(IReadOnlyList<IFingerprintWriter> Writers, IFingerprintGenerator Generator)
{
    /// <summary>The C# writer and random v4 GUIDs.</summary>
    public static FingerprintServices Default { get; } = new([new CSharpFingerprintWriter()], new RandomFingerprintGenerator());

    /// <summary>Gets a hook run after verification, before the first file is written (§4.8); tests only.</summary>
    public Action? BeforeWrite { get; init; }

    /// <summary>Gets a hook run after each source file is written, with its repo-relative path; tests only.</summary>
    public Action<string>? AfterWrite { get; init; }
}
