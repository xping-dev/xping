// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Model;

/// <summary>
/// <c>meta.json</c> (Spec 006 §3): marks the branch as Xping history. Written once, by the first
/// append. No settings: retention and window come from <c>.xping.yml</c>.
/// </summary>
public sealed record HistoryMeta
{
    /// <summary>When the history was created.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>The Xping CLI that created it.</summary>
    public required HistoryProducer Producer { get; init; }
}

/// <summary>The Xping CLI that wrote a history file. Never a session producer.</summary>
/// <param name="Name">The producer name, <c>xping</c>.</param>
/// <param name="Version">Its version.</param>
public sealed record HistoryProducer(string Name, string Version);
