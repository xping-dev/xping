// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Diagnostics;

namespace Xping.Core.Facts;

/// <summary>What the caller of an <see cref="IStaticAnalyzer"/> does around each file (Spec 003 §4).</summary>
public static class StaticAnalysis
{
    /// <summary>
    /// Runs the analyzer on one file. An exception becomes a file whose sides weren't analyzed
    /// (<see cref="NotAnalyzedReason.AnalyzerFailed"/>, XPD008), so one bad file doesn't stop the
    /// run. Cancellation of <paramref name="cancellationToken"/> does.
    /// </summary>
    /// <param name="analyzer">The analyzer for the file's language.</param>
    /// <param name="file">The file pair.</param>
    /// <param name="cancellationToken">The run's token.</param>
    /// <returns>The file's facts.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static FileFacts Run(IStaticAnalyzer analyzer, SourceFilePair file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(analyzer);
        ArgumentNullException.ThrowIfNull(file);

        try
        {
            return analyzer.Analyze(file, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Rules are isolated the same way (Spec 018): the file's tests become unknown.
            return NotAnalyzed(file, NotAnalyzedReason.AnalyzerFailed);
        }
    }

    /// <summary>
    /// The facts of a file none of whose sides were analyzed: no tests, one XPD008 per side. An added
    /// file has no old side, a deleted one no new side.
    /// </summary>
    /// <param name="file">The file pair.</param>
    /// <param name="reason">Why it wasn't analyzed.</param>
    /// <returns>The file's facts.</returns>
    public static FileFacts NotAnalyzed(SourceFilePair file, NotAnalyzedReason reason)
    {
        ArgumentNullException.ThrowIfNull(file);

        bool hasOld = file.Status != FileChangeStatus.Added;
        bool hasNew = file.Status != FileChangeStatus.Deleted;
        FactsSide side = new() { Analysis = SideAnalysis.NotAnalyzed, NotAnalyzedReason = reason };

        List<Diagnostic> diagnostics = [];
        if (hasOld)
            diagnostics.Add(FileNotAnalyzed(file.Path, "old", reason));
        if (hasNew)
            diagnostics.Add(FileNotAnalyzed(file.Path, "new", reason));

        return new FileFacts
        {
            Path = file.Path,
            OldPath = file.OldPath,
            Status = file.Status,
            Language = file.Language,
            Old = hasOld ? side : null,
            New = hasNew ? side : null,
            Diagnostics = diagnostics,
        };
    }

    /// <summary>The XPD008 diagnostic for one side of a file (§8).</summary>
    /// <param name="path">The file's path.</param>
    /// <param name="side"><c>old</c> or <c>new</c>.</param>
    /// <param name="reason">Why it wasn't analyzed.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic FileNotAnalyzed(string path, string side, NotAnalyzedReason reason) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.FileNotAnalyzed,
            $"The {side} version of {path} was not analyzed ({JsonNamingPolicy.CamelCase.ConvertName(reason.ToString())}); its tests get no findings.",
            path);
}
