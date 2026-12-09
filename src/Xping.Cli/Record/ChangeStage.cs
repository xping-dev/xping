// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging;
using Xping.Cli.Analysis;
using Xping.Cli.Hosting;
using Xping.Core.Changes;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Policy;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.History;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Providers;

namespace Xping.Cli.Record;

/// <summary>
/// <c>record</c>'s change stage (Spec 083 §5.2): analyzes HEAD's first-parent change as a PR check
/// would and makes its change file, the per-rule findings counts <c>xping stats</c> reads. Counting is
/// optional: every failure is one XPD072, never an exit code.
/// </summary>
internal sealed partial class ChangeStage
{
    private readonly GitRunner _git;
    private readonly DiffPipeline _diff;
    private readonly AnalyzerSet _analyzers;
    private readonly IReadOnlyList<IRule>? _rules;
    private readonly TimeProvider _time;
    private readonly ILogger _log;

    /// <param name="git">Runs git: <c>HEAD</c>, its raw commit, the diff and the fingerprint search.</param>
    /// <param name="analyzers">The analyzers the diff pipeline runs.</param>
    /// <param name="rules">Null: check's rules, through <see cref="CheckEvaluation"/>. Tests pass their own.</param>
    /// <param name="time">The clock: <c>recordedAt</c> and the diff's stage times.</param>
    /// <param name="log">The verbose log.</param>
    public ChangeStage(GitRunner git, AnalyzerSet analyzers, IReadOnlyList<IRule>? rules, TimeProvider time, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(analyzers);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(log);
        _git = git;
        _analyzers = analyzers;
        _rules = rules;
        _time = time;
        _log = log;
        _diff = new DiffPipeline(new GitChangeSource(git), analyzers.Analyzers, analyzers.Readers, time);
    }

    /// <summary>Runs §5.2's steps.</summary>
    /// <param name="context">The run's context: its event and commit.</param>
    /// <param name="snapshot">The history as opened (Spec 040 §4.6); null before the first run.</param>
    /// <param name="repoRoot">The repository's top-level folder.</param>
    /// <param name="cancellationToken">Stops the stage; cancellation propagates.</param>
    /// <returns>The change file, or none when skipped; XPD072 when the change couldn't be analyzed.</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public Task<ChangeStageResult> RunAsync(
        ProviderContext context, IHistorySnapshot? snapshot, string repoRoot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);

        // The diff pipeline and the rules are synchronous; the signature leaves room for a store read.
        return Task.FromResult(Run(context, snapshot, repoRoot, cancellationToken));
    }

    private ChangeStageResult Run(ProviderContext context, IHistorySnapshot? snapshot, string repoRoot, CancellationToken cancellationToken)
    {
        // Step 0: a scheduled or manual run re-tests a commit a push already brought (§5.1).
        if (context.Event != RunEvent.Push)
        {
            if (_log.IsEnabled(LogLevel.Information))
            {
                string reason = $"not a push run ({context.Event})";
                LogSkipped(_log, reason);
            }

            return Skipped();
        }

        string? head = null;
        try
        {
            // Step 1.
            head = ResolveHead(repoRoot, cancellationToken);
            if (context.CommitSha is { Length: > 0 } commit && !string.Equals(commit, head, StringComparison.OrdinalIgnoreCase))
            {
                return Failed(
                    $"HEAD is not the run's commit: HEAD is {head}, the CI provider says it ran {commit}. "
                    + "Its run is recorded; its findings are not counted.");
            }

            // Step 2: a missing ref (first run) goes on.
            string path = HistoryPaths.Change(head);
            if (snapshot is not null && snapshot.List(path).Contains(path, StringComparer.Ordinal))
            {
                if (_log.IsEnabled(LogLevel.Information))
                {
                    string reason = $"{path} is already in history";
                    LogSkipped(_log, reason);
                }

                return Skipped();
            }

            // Step 3.
            if (FirstParent(repoRoot, head, cancellationToken) is not { } parent)
            {
                if (_log.IsEnabled(LogLevel.Information))
                {
                    string reason = $"{Short(head)} is a root commit";
                    LogSkipped(_log, reason);
                }

                return Skipped();
            }

            // Step 4.
            (DiffAnalysis diff, Evaluation evaluation) = Analyze(repoRoot, head, cancellationToken);

            // Step 5.
            ChangeFile change = new(
                new HistoryProducer(ProducerInfo.XpingName, XpingApp.InformationalVersion),
                head,
                diff.Changes.Range.BaseSha,
                _time.GetUtcNow(),
                Count(evaluation.Policy.Findings));
            if (_log.IsEnabled(LogLevel.Information))
            {
                string shortHead = Short(head);
                string shortParent = Short(parent);
                LogParent(_log, shortHead, shortParent);
            }

            // Step 6 is the pipeline's append. Spec 005 §10: an invalid base config is the base defaults and
            // XPD012, and still counted; the rest is about a merged change nobody can act on here.
            Diagnostic[] raised = [.. evaluation.Diagnostics.Where(d => d.Code == DiagnosticCodes.BaseConfigUnusable)];
            foreach (Diagnostic other in evaluation.Diagnostics.Where(d => d.Code != DiagnosticCodes.BaseConfigUnusable))
                LogDiagnostic(_log, other.Code, other.Message);
            return new ChangeStageResult(change, KeyValuePair.Create(path, (ReadOnlyMemory<byte>)HistoryJson.Write(change)), raised);
        }
        catch (DiffInputException ex)
        {
            string message = ex.Diagnostics.Count > 0 ? ex.Diagnostics[0].Message : ex.Message;
            return Failed($"Change {Short(head)} not analyzed: {message.TrimEnd('.')}. Its run is recorded; its findings are not counted.");
        }
#pragma warning disable CA1031 // Spec 083 §5.2: an optional count never costs a run in history or turns the branch red.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            if (_log.IsEnabled(LogLevel.Information))
            {
                string detail = Redaction.Scrub(ex.ToString());
                LogFailed(_log, detail);
            }

            return Failed(
                $"Change {Short(head)} not analyzed: {ex.GetType().FullName}: {ex.Message.TrimEnd('.')}. "
                + "Its run is recorded; its findings are not counted.");
        }
    }

    // §5.2 step 4: Spec 011's Commits mode, rule 0. B and M are P: no merge-base, no deepening; P is fetched once at depth 1.
    private (DiffAnalysis Diff, Evaluation Evaluation) Analyze(string repoRoot, string head, CancellationToken cancellationToken)
    {
        ChangeRequest request = new(
            repoRoot,
            ChangeMode.Commits,
            ExplicitBase: null,
            DiffBaseSha: null,
            DiffBaseRef: null,
            Head: head,
            ProviderCommitSha: null,
            PullRequestHeadSha: null,
            DiffExpected: true,
            ProviderMergeCommitPossible: false,
            AllowFetch: true,
            FirstParent: true);
        DiffAnalysis diff = _diff.Analyze(new DiffRequest(repoRoot, request, Title: null, Description: null), cancellationToken)
            ?? throw new InvalidOperationException("The diff pipeline found no range for a first-parent change.");

        // The fingerprint search check uses (Spec 033 §4.5), over H.
        IFingerprintSearch fingerprints = FingerprintSearches.Create(
            diff, _git, repoRoot, _analyzers.MarkerReaders, _time, noLazyFetch: false, cancellationToken).Search;
        Evaluation evaluation = _rules is null
            ? CheckEvaluation.Evaluate(
                diff, sides: null, results: null, baselines: null, fingerprints, AuthorshipVerdict.Unknown, _time, cancellationToken)
            : CheckEvaluation.Evaluate(
                _rules, diff, sides: null, results: null, baselines: null, fingerprints, AuthorshipVerdict.Unknown, _time, cancellationToken);
        return (diff, evaluation);
    }

    /// <summary>§5.2 step 5: per rule, resolved findings (any level) and suppressed ones, sorted by rule ID.</summary>
    /// <param name="findings">The findings after policy.</param>
    /// <returns>The counts.</returns>
    internal static IReadOnlyList<ChangeFindingCount> Count(IReadOnlyList<ResolvedFinding> findings) =>
    [
        .. findings
            .GroupBy(finding => finding.Finding.RuleId, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new ChangeFindingCount(
                group.Key, group.Count(finding => finding.Suppression is null), group.Count(finding => finding.Suppression is not null))),
    ];

    private string ResolveHead(string repoRoot, CancellationToken cancellationToken)
    {
        GitResult result = _git.Run(repoRoot, ["rev-parse", "--verify", "--quiet", "--end-of-options", "HEAD^{commit}"], cancellationToken);
        return result.Succeeded && result.FirstLine.Length > 0
            ? result.FirstLine
            : throw new InvalidOperationException($"git rev-parse HEAD failed: {result.Error.Trim()}");
    }

    // The raw commit lists parents also past a depth-1 clone's shallow boundary.
    private string? FirstParent(string repoRoot, string head, CancellationToken cancellationToken)
    {
        GitResult result = _git.Run(repoRoot, ["cat-file", "commit", head], cancellationToken);
        if (!result.Succeeded)
            throw new InvalidOperationException($"git cat-file commit {head} failed: {result.Error.Trim()}");
        foreach (string line in result.OutputText.Split('\n'))
        {
            if (line.Length == 0)
                break;
            if (line.StartsWith("parent ", StringComparison.Ordinal))
                return line["parent ".Length..].Trim();
        }

        return null;
    }

    private static string Short(string? sha) => sha is null ? "at HEAD" : sha[..Math.Min(7, sha.Length)];

    private static ChangeStageResult Skipped() => new(null, null, []);

    private static ChangeStageResult Failed(string message) =>
        new(null, null, [DiagnosticCodes.Create(DiagnosticCodes.ChangeNotAnalyzed, message)]);

    [LoggerMessage(Level = LogLevel.Information, Message = "change not counted: {Reason}")]
    private static partial void LogSkipped(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "change {Head}: analyzed against its first parent {Parent}")]
    private static partial void LogParent(ILogger logger, string head, string parent);

    [LoggerMessage(Level = LogLevel.Information, Message = "change analysis: {Code} {Message}")]
    private static partial void LogDiagnostic(ILogger logger, string code, string message);

    [LoggerMessage(Level = LogLevel.Information, Message = "change stage failed: {Detail}")]
    private static partial void LogFailed(ILogger logger, string detail);
}

/// <summary>What <see cref="ChangeStage.RunAsync"/> found (Spec 083 §9).</summary>
/// <param name="Change">The change file, for the stdout line; null when skipped or failed.</param>
/// <param name="File">Its path and bytes for the append; null when skipped or failed.</param>
/// <param name="Diagnostics">XPD072 when the change couldn't be analyzed; XPD012 for an invalid base config.</param>
internal sealed record ChangeStageResult(
    ChangeFile? Change, KeyValuePair<string, ReadOnlyMemory<byte>>? File, IReadOnlyList<Diagnostic> Diagnostics);
