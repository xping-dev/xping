// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Results;

namespace Xping.Reporters;

/// <summary>
/// Renders a <see cref="CheckResult"/> to one destination (Spec 007 §11). A reporter is built with
/// its destination (stdout, an <c>--output</c> file, a provider client); the result is its only input.
/// </summary>
public interface IReporter
{
    /// <summary>
    /// Gets the reporter's name, for timing and diagnostics: <c>text</c>, <c>json</c>, <c>sarif</c>,
    /// <c>prComment</c> or <c>jobSummary</c>.
    /// </summary>
    string Name { get; }

    /// <summary>Writes <paramref name="result"/> to the reporter's destination.</summary>
    /// <param name="result">The result.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>
    /// Expected failures (no token, a fork PR, an unwritable <c>--output</c>) as diagnostics. They
    /// are never thrown: an exception is a bug.
    /// </returns>
    Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken);
}
