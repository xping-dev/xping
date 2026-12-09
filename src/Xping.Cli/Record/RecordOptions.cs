// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers;

namespace Xping.Cli.Record;

/// <summary><c>xping record</c>'s options (Spec 040 §3).</summary>
/// <param name="Results"><c>--results</c>; empty when not given.</param>
/// <param name="Env"><c>--env</c>: the matrix leg (Spec 024 §7).</param>
/// <param name="HistoryRef"><c>--history-ref</c>; null for the config's.</param>
/// <param name="Provider"><c>--provider</c>.</param>
/// <param name="FanIn"><c>--fan-in</c>: record every selected environment, not only this job's (§7.1).</param>
/// <param name="Sarif"><c>--sarif</c>: where the empty SARIF baseline goes (Spec 037 §10).</param>
internal sealed record RecordOptions(
    IReadOnlyList<string> Results, string? Env, string? HistoryRef, ProviderChoice Provider, bool FanIn, string? Sarif);
