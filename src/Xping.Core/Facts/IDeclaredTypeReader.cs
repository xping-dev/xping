// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>
/// Reads which types a production source file declares (Spec 018 §5.2). <see cref="IStaticAnalyzer"/>
/// only reads test files (Spec 003 §4), so the class-under-test flag needs this second, smaller reader.
/// </summary>
public interface IDeclaredTypeReader
{
    /// <summary>The languages this reader reads, as in <see cref="FileFacts.Language"/>.</summary>
    IReadOnlyList<string> Languages { get; }

    /// <summary>
    /// The simple names of the types the text declares, nested ones included; ordinal, distinct.
    /// Pure and deterministic. An exception is a bug or cancellation.
    /// </summary>
    /// <param name="text">One version of a production file.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The declared type names.</returns>
    IReadOnlyList<string> Read(string text, CancellationToken cancellationToken);
}
