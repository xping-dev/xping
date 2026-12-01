// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Reading;

/// <summary>What <see cref="HistoryView.LoadAsync"/> reads (Spec 006 §9.1).</summary>
public sealed record HistoryReadOptions
{
    /// <summary>
    /// The configured window (<c>history.window</c>), from 1. Stored windows longer than it are cut,
    /// as the next compaction will cut them, so the view equals what compaction will write.
    /// </summary>
    public required int Window { get; init; }

    /// <summary>
    /// The declaration keys to load; null loads every shard. Only their shards are read, plus the
    /// shard of each FQN key a pending alias merges into a requested key. Entries of other keys are
    /// left out of the view.
    /// </summary>
    public IReadOnlyCollection<string>? DeclarationKeys { get; init; }
}
