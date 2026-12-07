// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Security;
using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Providers.Summary;
using Xping.Reporters;
using Xping.Reporters.Summary;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Summary;

/// <summary>
/// The CI summary side reporter (Spec 036 §3, §5.1, §9): the Markdown summary on GitHub and Azure
/// DevOps, the Code Quality report on GitLab. Never a call, never the exit code: a failure is one
/// XPD051.
/// </summary>
/// <param name="target">Where the summary goes, read from env by the provider's adapter.</param>
/// <param name="provider">The provider: it picks the Markdown dialect.</param>
/// <param name="stdout">Where Azure DevOps' upload command goes by default.</param>
/// <param name="stderr">Where it goes when stdout carries a document.</param>
/// <param name="stdoutCarriesDocument">
/// <see cref="StdoutCarriesDocument"/>: stdout must hold only the document (Spec 034 §10).
/// </param>
/// <param name="scrubber">Scrubs XPD051's message.</param>
internal sealed class JobSummaryReporter(
    SummaryTarget target,
    SessionCiProvider provider,
    TextWriter stdout,
    TextWriter stderr,
    bool stdoutCarriesDocument,
    MessageScrubber scrubber) : IReporter
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public string Name => "jobSummary";

    /// <summary>
    /// Whether the <c>--format</c> reporter writes a document to stdout: no <c>--output</c> and
    /// <c>json</c> or <c>sarif</c> (Spec 036 §5.1, Spec 037 §3). Azure DevOps' upload command then
    /// goes to stderr.
    /// </summary>
    /// <param name="format">The <c>--format</c> value.</param>
    /// <param name="outputPath">The <c>--output</c> path; null for stdout.</param>
    /// <returns>True when stdout must carry only the document.</returns>
    internal static bool StdoutCarriesDocument(ReportFormat format, string? outputPath) =>
        outputPath is null && format is ReportFormat.Json or ReportFormat.Sarif;

    public async Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.Mode != CheckMode.Ci)
            return [];

        // GitLab: only on an MR, whose report the widget compares with the target branch's (§3), and
        // never on an error, where [] would say "no issues" when nothing was checked.
        if (provider == SessionCiProvider.GitLab
            && (result.Outcome == CheckOutcome.Error || result.Inputs.PullRequest is null))
        {
            return [];
        }

        string? failure = target switch
        {
            NoSummaryTarget missing => Message(missing),
            StepSummaryFile file => await AppendAsync(file.Path, SummaryReport.Render(result, provider), cancellationToken).ConfigureAwait(false),
            UploadedSummaryFile file => await UploadAsync(file.Path, SummaryReport.Render(result, provider), cancellationToken).ConfigureAwait(false),
            CodeQualityFile file => await ReplaceAsync(file.Path, CodeQuality(result), cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidOperationException($"Unknown summary target {target.GetType().Name}."),
        };

        return failure is null
            ? []
            : [scrubber.Scrub(DiagnosticCodes.Create(DiagnosticCodes.SummaryNotWritten, failure))];
    }

    /// <summary>XPD051's text for a target that couldn't be read from env (§9).</summary>
    internal static string Message(NoSummaryTarget missing) => missing.Problem switch
    {
        SummaryVariableProblem.NotAbsolute => $"CI summary not written: {missing.Variable} is not an absolute path.",
        SummaryVariableProblem.UnusableCharacter => $"CI summary not written: {missing.Variable} holds a character the summary can't use.",
        _ => $"CI summary not written: {missing.Variable} is not set.",
    };

    private static byte[] CodeQuality(CheckResult result)
    {
        using var stream = new MemoryStream();
        CodeQualityReport.Write(result, stream);
        return stream.ToArray();
    }

    /// <summary>
    /// GitHub: other steps write the same file, so the body is appended after <c>\n</c>s that make the
    /// file end in two (none when it is empty), and an earlier summary never runs into this one.
    /// </summary>
    private static async Task<string?> AppendAsync(string path, string body, CancellationToken cancellationToken)
    {
        try
        {
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            await using (stream.ConfigureAwait(false))
            {
                int newlines = await TrailingNewlinesAsync(stream, cancellationToken).ConfigureAwait(false);
                string separator = stream.Length == 0 ? string.Empty : new string('\n', 2 - newlines);
                stream.Seek(0, SeekOrigin.End);
                await stream.WriteAsync(Utf8.GetBytes(separator + body), cancellationToken).ConfigureAwait(false);
            }

            return null;
        }
        catch (Exception ex) when (IsWriteFailure(ex))
        {
            return Message(path, ex);
        }
    }

    /// <summary>How many of the file's last two bytes are <c>\n</c>, counted from the end.</summary>
    private static async Task<int> TrailingNewlinesAsync(FileStream stream, CancellationToken cancellationToken)
    {
        int length = (int)Math.Min(stream.Length, 2);
        if (length == 0)
            return 0;

        byte[] tail = new byte[length];
        stream.Seek(-length, SeekOrigin.End);
        await stream.ReadExactlyAsync(tail, cancellationToken).ConfigureAwait(false);

        int count = 0;
        for (int i = length - 1; i >= 0 && tail[i] == '\n'; i--)
            count++;
        return count;
    }

    /// <summary>
    /// Azure DevOps: the file, then the command that attaches it. The command is the reporter's own,
    /// written as is: the printer would break it, and the path was checked when it was read (§4).
    /// </summary>
    private async Task<string?> UploadAsync(string path, string body, CancellationToken cancellationToken)
    {
        if (await ReplaceAsync(path, Utf8.GetBytes(body), cancellationToken).ConfigureAwait(false) is { } failure)
            return failure;

        // Stdout unless it must hold only the document: failOnStderr fails a step on any stderr line.
        TextWriter writer = stdoutCarriesDocument ? stderr : stdout;
        try
        {
            await writer.WriteLineAsync($"##vso[task.uploadsummary]{path}".AsMemory(), cancellationToken).ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (IOException ex)
        {
            return Message(path, ex);
        }
    }

    /// <summary>
    /// A file Xping owns: written to <c>&lt;path&gt;.&lt;pid&gt;.tmp</c> and moved over the target, its
    /// directories created (Spec 036 §2). The temp file is deleted if the write fails.
    /// </summary>
    private static async Task<string?> ReplaceAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        string temp = $"{path}.{Environment.ProcessId}.tmp";
        bool moved = false;
        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
                Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
            moved = true;
            return null;
        }
        catch (Exception ex) when (IsWriteFailure(ex))
        {
            return Message(path, ex);
        }
        finally
        {
            if (!moved)
                TryDelete(temp);
        }
    }

    private static bool IsWriteFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;

    // The OS message usually ends in its own period; the sentence ends in one.
    private static string Message(string path, Exception ex) =>
        $"CI summary not written to {path}: {ex.Message.TrimEnd().TrimEnd('.')}.";

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The write already failed; that is what XPD051 says.
        }
    }
}
