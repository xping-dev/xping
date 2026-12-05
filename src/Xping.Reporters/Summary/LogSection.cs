// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core;
using Xping.Core.Results;
using Xping.Reporters.Layout;
using Xping.Reporters.Text;
using Xping.Session.Models.Runs;

namespace Xping.Reporters.Summary;

/// <summary>
/// The text report in a collapsed section of the job log (Spec 036 §7.2, §7.3), for a run whose
/// stdout doesn't carry it already.
/// </summary>
public static class LogSection
{
    private const string GitLabSection = "xping_report";
    private const char Escape = (char)0x1B;

    /// <summary>
    /// Writes the provider's start marker, the text report of <paramref name="result"/> with its
    /// diagnostics counted, and the end marker, <c>\n</c> line ends. The markers hold only the
    /// reporter's words and digits: the text report's <see cref="TerminalText.Printable"/> breaks any
    /// command a value holds (Spec 036 §8).
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="provider">The provider whose markers to write.</param>
    /// <param name="writer">Where to write: stdout.</param>
    /// <param name="glyphs">Stdout's glyphs.</param>
    /// <param name="time">The clock GitLab's markers read.</param>
    public static void Write(CheckResult result, CiProvider provider, TextWriter writer, ReportGlyphs glyphs, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(glyphs);
        ArgumentNullException.ThrowIfNull(time);

        string title = Title(result);
        writer.Write(provider switch
        {
            CiProvider.GitHub => $"::group::{title}\n",
            CiProvider.GitLab => $"{Escape}[0Ksection_start:{Unix(time)}:{GitLabSection}[collapsed=true]\r{Escape}[0K{title}\n",
            CiProvider.AzureDevOps => $"##[group]{title}\n",
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
        });

        TextReport.Write(result, writer, glyphs, DiagnosticsForm.Count);

        writer.Write(provider switch
        {
            CiProvider.GitHub => "::endgroup::\n",
            CiProvider.GitLab => $"{Escape}[0Ksection_end:{Unix(time)}:{GitLabSection}\r{Escape}[0K\n",
            _ => "##[endgroup]\n",
        });
    }

    /// <summary>
    /// <c>Xping report: &lt;outcome&gt;, &lt;counts&gt;</c> (§7.3): only the reporter's words and digits.
    /// </summary>
    internal static string Title(CheckResult result)
    {
        if (result.Outcome is not (CheckOutcome.Block or CheckOutcome.Warn or CheckOutcome.Pass))
        {
            return result.ExitCode switch
            {
                ExitCodes.InputError => "Xping report: check failed, invalid input",
                ExitCodes.InternalError => "Xping report: check failed, internal error",
                _ => "Xping report: check failed",
            };
        }

        string outcome = result.Outcome switch
        {
            CheckOutcome.Block => "blocked",
            CheckOutcome.Warn => "passed with warnings",
            _ => "passed",
        };
        string counts = ReportWords.CountList(ReportCounts.Of(result));
        return $"Xping report: {outcome}, {(counts.Length == 0 ? "no findings" : counts)}";
    }

    private static string Unix(TimeProvider time) =>
        time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
}
