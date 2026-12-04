// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Matching;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;

namespace Xping.Cli.Analysis;

/// <summary>
/// The diff half of a check (Spec 027 §5): range, config, change set, static analysis, matcher and
/// the class-under-test flag. <c>analyze</c>, <c>check</c> and <c>check --local</c> all run it, so a
/// study finding is what a pull request would have shown. Keeps nothing between calls.
/// </summary>
internal sealed class DiffPipeline
{
    private readonly GitChangeSource _git;
    private readonly IReadOnlyList<IStaticAnalyzer> _analyzers;
    private readonly IReadOnlyList<IDeclaredTypeReader> _readers;
    private readonly TimeProvider _time;
    private readonly IReadOnlySet<string> _languages;

    /// <param name="git">Reads the range, the change set and the config files.</param>
    /// <param name="analyzers">The test analyzers; the first that reads a language is used.</param>
    /// <param name="readers">The declared-type readers (Spec 018 §5.2).</param>
    /// <param name="time">Measures the stages.</param>
    public DiffPipeline(
        GitChangeSource git, IReadOnlyList<IStaticAnalyzer> analyzers, IReadOnlyList<IDeclaredTypeReader> readers, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(analyzers);
        ArgumentNullException.ThrowIfNull(readers);
        ArgumentNullException.ThrowIfNull(time);
        _git = git;
        _analyzers = analyzers;
        _readers = readers;
        _time = time;
        _languages = analyzers.SelectMany(a => a.Languages).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>§5.2–§5.4 steps 1–3.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Kills git and stops the analysis.</param>
    /// <returns>
    /// The analysis; null when Spec 011's <see cref="GitChangeSource.Resolve"/> finds no range (a
    /// check run without a diff base). Never null in batch, which always has a base.
    /// </returns>
    /// <exception cref="DiffInputException">XPD024, or an invalid head config (XPD009).</exception>
    public DiffAnalysis? Analyze(DiffRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ChangeRequest change = request.Change;

        long gitStarted = _time.GetTimestamp();
        ChangeRange? range;
        try
        {
            range = _git.Resolve(change, cancellationToken);
        }
        catch (ChangeSetException ex)
        {
            throw new DiffInputException([ex.Diagnostic], ex);
        }

        if (range is null)
            return null;

        // §5.3: range, then config, then the change set, since the analysis globs come from base.
        (ConfigSides sides, IReadOnlyList<Diagnostic> configDiagnostics) = ReadConfig(request, range, cancellationToken);
        ClassificationOptions classification = new(sides.Analysis, _languages);
        ChangeSet changes;
        try
        {
            changes = _git.Load(change, range, classification, cancellationToken);
        }
        catch (ChangeSetException ex)
        {
            throw new DiffInputException([.. configDiagnostics, ex.Diagnostic], ex);
        }

        StageTiming git = Stage("git", gitStarted);

        long analysisStarted = _time.GetTimestamp();
        ChangeSetFacts facts = new()
        {
            Files =
            [
                .. changes.Files
                    .Where(file => file.Role == FileRole.Test)
                    .OrderBy(file => file.File.Path, StringComparer.Ordinal)
                    .Select(file => AnalyzeFile(file.File, cancellationToken)),
            ],
        };
        TestMatch match = TestChangeMatcher.Match(facts, cancellationToken);
        (IReadOnlyList<ProductionTypes> production, IReadOnlyList<Diagnostic> typeDiagnostics) =
            DeclaredTypes.Read(changes.Files, _readers, cancellationToken);
        IReadOnlyList<TestChange> testChanges = ClassUnderTestFlags.Apply(match.Changes, production);
        StageTiming analysis = Stage("analysis", analysisStarted);

        Diagnostic[] diagnostics =
        [
            .. changes.Diagnostics,
            .. configDiagnostics,
            .. facts.Files.SelectMany(file => file.Diagnostics),
            .. facts.Diagnostics,
            .. match.Diagnostics,
            .. typeDiagnostics,
        ];

        return new DiffAnalysis(
            changes,
            sides,
            facts,
            match,
            testChanges,
            classification,
            new PullRequestText(request.Title, request.Description, [.. changes.Commits.Select(commit => commit.Message)]),
            diagnostics,
            [git, analysis]);
    }

    // Spec 005 §10: base from M, head from H, or from the working tree with --local.
    private (ConfigSides Sides, IReadOnlyList<Diagnostic> Diagnostics) ReadConfig(
        DiffRequest request, ChangeRange range, CancellationToken cancellationToken)
    {
        string? baseText;
        string? headText;
        try
        {
            baseText = _git.ReadFile(request.RepoRoot, range.MergeBaseSha, ConfigLocation.FileName, request.Change.AllowFetch, cancellationToken);
            headText = range.Mode == ChangeMode.WorkingTree
                ? ReadWorkingTreeConfig(request.RepoRoot)
                : _git.ReadFile(request.RepoRoot, range.HeadSha, ConfigLocation.FileName, request.Change.AllowFetch, cancellationToken);
        }
        catch (ChangeSetException ex)
        {
            throw new DiffInputException([ex.Diagnostic], ex);
        }

        (ConfigSides? sides, IReadOnlyList<Diagnostic> diagnostics) = ConfigSides.ForPullRequest(
            baseText, $"{range.MergeBaseSha}:{ConfigLocation.FileName}", headText, ConfigLocation.FileName);

        // An invalid head file is the PR's own doing: exit 2 (Spec 005 §8).
        return sides is null ? throw new DiffInputException(diagnostics) : (sides, diagnostics);
    }

    private static string? ReadWorkingTreeConfig(string repoRoot)
    {
        string path = Path.Combine(repoRoot, ConfigLocation.FileName);
        return File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal) : null;
    }

    private FileFacts AnalyzeFile(SourceFilePair file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IStaticAnalyzer? analyzer = _analyzers.FirstOrDefault(
            a => a.Languages.Contains(file.Language, StringComparer.Ordinal));
        if (analyzer is not null)
            return StaticAnalysis.Run(analyzer, file, cancellationToken);

        // Spec 011 §7.1 omits a language no analyzer reads; a pair that still has text is not analyzed either.
        return file.Omitted is not null
            ? StaticAnalysis.ForOmitted(file)
            : StaticAnalysis.NotAnalyzed(file, NotAnalyzedReason.UnsupportedLanguage);
    }

    private StageTiming Stage(string name, long started) =>
        new(name, (long)_time.GetElapsedTime(started).TotalMilliseconds);
}
