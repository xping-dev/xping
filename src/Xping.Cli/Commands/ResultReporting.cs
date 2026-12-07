// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;
using Xping.Cli.Summary;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Reporters;

namespace Xping.Cli.Commands;

/// <summary>Hands a result to the <c>--format</c> reporter, last (Spec 034 §3, §10; Spec 007 §11). Used by <c>check</c> and <c>analyze</c>.</summary>
internal static class ResultReporting
{
    /// <summary>
    /// Prints the result's diagnostics not yet on stderr, then runs the reporter for
    /// <paramref name="format"/> to stdout or <paramref name="outputPath"/>.
    /// </summary>
    /// <param name="context">Where to write.</param>
    /// <param name="format">The <c>--format</c> value.</param>
    /// <param name="outputPath">The <c>--output</c> path; null for stdout.</param>
    /// <param name="result">The final result.</param>
    /// <param name="scrubber">The scrubber the result was built with.</param>
    /// <param name="writeStderr">
    /// False on the way to an internal error: XpingApp writes its stderr line, and nothing here may
    /// add to it.
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <param name="logSection">
    /// The job-log section, written after the reporter from the same result (Spec 036 §7.1); null
    /// where there is none. TODO(spec 038): <c>check</c> passes it.
    /// </param>
    /// <returns>The exit code: the result's, or <see cref="ExitCodes.InputError"/> when the output couldn't be written.</returns>
    public static async Task<int> ReportAsync(
        CliContext context,
        ReportFormat format,
        string? outputPath,
        CheckResult result,
        MessageScrubber scrubber,
        bool writeStderr,
        CancellationToken cancellationToken,
        LogSectionWriter? logSection = null)
    {
        // Each diagnostic on stderr once, whatever the format (Spec 007 §7).
        if (writeStderr)
            RepoConfig.WriteDiagnostics(context, [.. result.Diagnostics.Where(diagnostic => !context.Printed.Contains(diagnostic, scrubber))]);

        IReporter reporter = context.Reporters.Create(format, outputPath, scrubber);
        IReadOnlyList<Diagnostic> problems = await reporter.ReportAsync(result, cancellationToken).ConfigureAwait(false);
        if (writeStderr)
            RepoConfig.WriteDiagnostics(context, problems.Select(problem => problem with { Message = Redaction.Scrub(problem.Message) }));

        // An output that can't be written is exit 2; an error result keeps its own code.
        bool unwritten = problems.Any(problem => problem.Severity == DiagnosticSeverity.Error);
        logSection?.Write(result, formatReporterFailed: unwritten);
        return unwritten && result.ExitCode is ExitCodes.Success or ExitCodes.Blocked ? ExitCodes.InputError : result.ExitCode;
    }
}
