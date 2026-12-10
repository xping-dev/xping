// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Xping.Core.Diagnostics;

namespace Xping.Core.Facts;

/// <summary>What the caller of an <see cref="IStaticAnalyzer"/> does around each file (Spec 003 §4).</summary>
public static class StaticAnalysis
{
    /// <summary>
    /// Runs the analyzer on one file. Sides whose text was omitted (Spec 011 §7.2) are not analyzed
    /// (<see cref="ForOmitted"/>), and the analyzer sees only the side that has text. An exception
    /// becomes a file whose sides weren't analyzed (<see cref="NotAnalyzedReason.AnalyzerFailed"/>,
    /// XPD008), so one bad file doesn't stop the run. Cancellation of
    /// <paramref name="cancellationToken"/> does.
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

        if (file.Omitted is null)
            return Analyze(analyzer, file, cancellationToken);

        FileFacts omitted = ForOmitted(file);
        bool oldLeft = HasOld(file) && omitted.Old is null;
        bool newLeft = HasNew(file) && omitted.New is null;
        if (!oldLeft && !newLeft)
            return omitted;

        // The side with text is analyzed as if it were the only one, so the analyzer never reads a
        // null text as an absent side.
        SourceFilePair rest = newLeft
            ? file with { Status = FileChangeStatus.Added, OldPath = null, OldText = null, Omitted = null, OmittedSides = null, SameContent = false }
            : file with { Status = FileChangeStatus.Deleted, Path = file.OldPath ?? file.Path, OldPath = null, NewText = null, Omitted = null, OmittedSides = null, SameContent = false };
        FileFacts analyzed = Analyze(analyzer, rest, cancellationToken);

        return analyzed with
        {
            Path = file.Path,
            OldPath = file.OldPath,
            Status = file.Status,
            Language = file.Language,
            Old = oldLeft ? analyzed.Old : omitted.Old,
            New = newLeft ? analyzed.New : omitted.New,
            Diagnostics =
            [
                .. omitted.Diagnostics,
                .. analyzed.Diagnostics.Select(d => string.Equals(d.File, rest.Path, StringComparison.Ordinal) ? d with { File = file.Path } : d),
            ],
        };
    }

    /// <summary>
    /// The not-analyzed side(s) of a file whose text was omitted (Spec 011 §7.2), each with XPD008.
    /// Sides that exist and have text are null here. <see cref="ContentOmitted.TooLarge"/> is
    /// <see cref="NotAnalyzedReason.TooLarge"/>, <see cref="ContentOmitted.FileCap"/>
    /// <see cref="NotAnalyzedReason.FileCap"/>, <see cref="ContentOmitted.Binary"/>
    /// <see cref="NotAnalyzedReason.ParseError"/> and <see cref="ContentOmitted.NotNeeded"/>
    /// <see cref="NotAnalyzedReason.UnsupportedLanguage"/>.
    /// </summary>
    /// <param name="file">A file pair with <see cref="SourceFilePair.Omitted"/> set.</param>
    /// <returns>The file's facts for its omitted sides.</returns>
    /// <exception cref="ArgumentException"><see cref="SourceFilePair.Omitted"/> is null.</exception>
    public static FileFacts ForOmitted(SourceFilePair file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Omitted is not { } omitted)
            throw new ArgumentException("The file has no omitted side.", nameof(file));

        NotAnalyzedReason reason = omitted switch
        {
            ContentOmitted.TooLarge => NotAnalyzedReason.TooLarge,
            ContentOmitted.FileCap => NotAnalyzedReason.FileCap,
            ContentOmitted.Binary => NotAnalyzedReason.ParseError,
            ContentOmitted.NotNeeded => NotAnalyzedReason.UnsupportedLanguage,
            _ => throw new ArgumentOutOfRangeException(nameof(file), omitted, "Not a content omission."),
        };

        // NotNeeded and FileCap are whole-file decisions (§7.2), whatever OmittedSides says.
        OmittedSides sides = omitted is ContentOmitted.NotNeeded or ContentOmitted.FileCap
            ? OmittedSides.Both
            : file.OmittedSides ?? OmittedSides.Both;
        bool old = HasOld(file) && sides is OmittedSides.Old or OmittedSides.Both;
        bool @new = HasNew(file) && sides is OmittedSides.New or OmittedSides.Both;

        return Sides(file, reason, old, @new);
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
        return Sides(file, reason, HasOld(file), HasNew(file));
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

    [SuppressMessage("Design", "CA1031", Justification = "An analyzer failure of any kind makes the file's tests unknown instead of failing the run (Spec 018).")]
    private static FileFacts Analyze(IStaticAnalyzer analyzer, SourceFilePair file, CancellationToken cancellationToken)
    {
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

    private static FileFacts Sides(SourceFilePair file, NotAnalyzedReason reason, bool old, bool @new)
    {
        FactsSide side = new() { Analysis = SideAnalysis.NotAnalyzed, NotAnalyzedReason = reason };

        List<Diagnostic> diagnostics = [];
        if (old)
            diagnostics.Add(FileNotAnalyzed(file.Path, "old", reason));
        if (@new)
            diagnostics.Add(FileNotAnalyzed(file.Path, "new", reason));

        return new FileFacts
        {
            Path = file.Path,
            OldPath = file.OldPath,
            Status = file.Status,
            Language = file.Language,
            Old = old ? side : null,
            New = @new ? side : null,
            Diagnostics = diagnostics,
        };
    }

    private static bool HasOld(SourceFilePair file) => file.Status != FileChangeStatus.Added;

    private static bool HasNew(SourceFilePair file) => file.Status != FileChangeStatus.Deleted;
}
