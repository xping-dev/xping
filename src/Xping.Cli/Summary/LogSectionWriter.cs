// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Results;
using Xping.Providers;
using Xping.Reporters.Summary;
using Xping.Reporters.Text;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Summary;

/// <summary>
/// The job log's copy of the <c>--output</c> file (Spec 036 §7): the text report in the provider's
/// collapsed section on stdout, after the <c>--format</c> reporter, from the final result. Not a
/// reporter: it adds no diagnostic.
/// </summary>
/// <param name="context">The provider context; null outside CI.</param>
/// <param name="outputPath">The <c>--output</c> path; null when stdout already carries the report or the JSON.</param>
/// <param name="stdout">Stdout.</param>
/// <param name="glyphs">Stdout's glyphs, as for the text report.</param>
/// <param name="time">The clock GitLab's markers read.</param>
internal sealed class LogSectionWriter(
    ProviderContext? context,
    string? outputPath,
    TextWriter stdout,
    ReportGlyphs glyphs,
    TimeProvider time)
{
    /// <summary>
    /// Writes the section when <c>--output</c> is set, a provider context exists and the result's
    /// mode is <c>ci</c> (§7.1), unless the <c>--format</c> reporter failed: its result would say
    /// exit 0 or 1, and stderr already has the error.
    /// </summary>
    /// <param name="result">The final result, as the <c>--format</c> reporter got it.</param>
    /// <param name="formatReporterFailed">Whether the <c>--format</c> reporter returned an error (XPD046).</param>
    /// <returns>Whether the section was written.</returns>
    public bool Write(CheckResult result, bool formatReporterFailed)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (outputPath is null
            || context is not { Provider: SessionCiProvider.GitHub or SessionCiProvider.GitLab or SessionCiProvider.AzureDevOps }
            || result.Mode != CheckMode.Ci
            || formatReporterFailed)
        {
            return false;
        }

        try
        {
            LogSection.Write(result, context.Provider, stdout, glyphs, time);
            stdout.Flush();
        }
        catch (IOException)
        {
            // A closed stdout is not an error (Spec 034 §3): the reader went away.
        }

        return true;
    }
}
