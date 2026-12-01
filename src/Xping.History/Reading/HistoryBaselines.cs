// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.Session.Identity;

namespace Xping.History.Reading;

/// <summary>
/// The rules' view of history (Spec 006 §9.2, Spec 004 §7.4), answered from a
/// <see cref="HistoryView"/>. A key the view didn't load has no history; it is never an error.
/// </summary>
public sealed class HistoryBaselines : IBaselineSource
{
    private readonly HistoryView _view;

    /// <summary>Creates the source.</summary>
    /// <param name="view">The history.</param>
    /// <param name="branch">The branch the history was recorded on (the default branch), for messages.</param>
    public HistoryBaselines(HistoryView view, string branch)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(branch);
        _view = view;
        Branch = branch;
    }

    /// <inheritdoc/>
    public string Branch { get; }

    /// <inheritdoc/>
    public TestBaseline? Find(string testKey, string environmentKey, string? target) =>
        _view.Find(testKey, environmentKey, target) is { } entry ? Baseline(entry) : null;

    /// <inheritdoc/>
    public IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys)
    {
        ArgumentNullException.ThrowIfNull(declarationKeys);

        var keys = new HashSet<string>(declarationKeys, StringComparer.Ordinal);

        // The view's entries are already in the promised order.
        return [.. _view.Entries.Where(e => keys.Contains(IdentityKeys.DeclarationKey(e.Key))).Select(Baseline)];
    }

    // A sample's time is dropped: Spec 025's numbers come from window order and counts.
    private static TestBaseline Baseline(StatsEntry entry) => new(
        entry.Key,
        entry.EnvironmentKey,
        entry.Target,
        entry.Runs,
        entry.FlakyRuns,
        entry.FinalFailures,
        entry.RunsSinceLastFailure,
        entry.FirstSeen,
        entry.LastFailure,
        [.. entry.Window.Select(s => new BaselineSample(s.Outcome, s.DurationMs, s.Attempts, s.Signature))]);
}
