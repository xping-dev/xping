// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging;
using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Cli.Check;

/// <summary>
/// Spec 039 §6 step 1: the edits <see cref="ResultFreshness"/> compares, read from disk by the
/// pipeline so the check itself stays pure.
/// </summary>
internal static partial class ChangedFileTimes
{
    /// <summary>
    /// Each changed file with a head side, role <c>Test</c> or <c>Production</c>, in an analyzed
    /// language, with its <c>lstat</c> modification time. A symlink or a file missing on disk is
    /// skipped; a stat that fails otherwise skips the file with a verbose line.
    /// </summary>
    /// <param name="repoRoot">The repository's folder.</param>
    /// <param name="files">The change set's files.</param>
    /// <param name="languages">The languages an analyzer reads (Spec 011 §6.2).</param>
    /// <param name="log">The verbose log.</param>
    /// <returns>The edits, in the change set's order.</returns>
    public static IReadOnlyList<ChangedFileTime> Read(
        string repoRoot, IReadOnlyList<ChangedFile> files, IReadOnlySet<string> languages, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(languages);
        ArgumentNullException.ThrowIfNull(log);

        List<ChangedFileTime> edits = [];
        foreach (ChangedFile file in files)
        {
            if (file.File.Status == FileChangeStatus.Deleted
                || file.Role is not (FileRole.Test or FileRole.Production)
                || !languages.Contains(file.File.Language))
            {
                continue;
            }

            try
            {
                // FileInfo doesn't follow a symlink: its times are the link's own, as lstat gives.
                FileInfo info = new(Path.Combine(repoRoot, file.File.Path));
                if (!info.Exists || info.LinkTarget is not null)
                    continue;

                edits.Add(new ChangedFileTime(file.File.Path, file.Role == FileRole.Test, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                LogStatFailed(log, file.File.Path, ex.Message);
            }
        }

        return edits;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "results freshness: skipped {Path}: {Reason}")]
    private static partial void LogStatFailed(ILogger logger, string path, string reason);
}
