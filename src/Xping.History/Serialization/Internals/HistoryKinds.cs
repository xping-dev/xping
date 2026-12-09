// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Serialization.Internals;

/// <summary>The <c>kind</c> of each history file (Spec 006 §4).</summary>
internal static class HistoryKinds
{
    public const string Meta = "meta";
    public const string Run = "run";
    public const string State = "state";
    public const string Shard = "shard";
    public const string Change = "change";
}
