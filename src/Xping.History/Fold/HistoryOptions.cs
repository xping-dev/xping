// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.History.Model;

namespace Xping.History.Fold;

/// <summary>
/// The settings compaction uses (Spec 006 §7.6), as plain values: the CLI maps Spec 005's
/// <c>history</c> config onto them.
/// </summary>
public sealed record HistoryOptions
{
    /// <summary>The Xping CLI writing <c>stats/state.json</c>.</summary>
    public required HistoryProducer Producer { get; init; }

    /// <summary>The rolling window per entry (<c>history.window</c>), from 1.</summary>
    public required int Window { get; init; }

    /// <summary>Folded run files older than this many days are deleted (<c>history.retainDays</c>), from 1.</summary>
    public required int RetainDays { get; init; }

    /// <summary>Whether run files keep a failure message excerpt (<c>history.failureMessages</c>).</summary>
    public FailureMessages FailureMessages { get; init; } = FailureMessages.None;
}
