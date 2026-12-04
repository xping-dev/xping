// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Results;

namespace Xping.Cli.Hosting;

/// <summary>
/// The diagnostics already on stderr in this invocation (Spec 034 §3). Config and provider
/// diagnostics are printed as they are found; before the <c>--format</c> reporter runs, the CLI
/// prints the result's others, so each reaches stderr once whatever the format.
/// </summary>
internal sealed class PrintedDiagnostics
{
    private readonly List<Diagnostic> _printed = [];

    /// <summary>Records that <paramref name="diagnostic"/> is on stderr.</summary>
    /// <param name="diagnostic">The diagnostic as printed.</param>
    public void Add(Diagnostic diagnostic) => _printed.Add(diagnostic);

    /// <summary>
    /// Whether <paramref name="diagnostic"/>, as a result holds it, is already on stderr. A result's
    /// diagnostics are scrubbed, so a printed one matches as it was or scrubbed.
    /// </summary>
    /// <param name="diagnostic">A diagnostic of the result.</param>
    /// <param name="scrubber">The scrubber the result was built with.</param>
    /// <returns>True when it was printed.</returns>
    public bool Contains(Diagnostic diagnostic, MessageScrubber scrubber) =>
        _printed.Any(printed => printed == diagnostic || scrubber.Scrub(printed) == diagnostic);
}
