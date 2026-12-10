// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Reporters;

namespace Xping.Cli.Stats;

/// <summary><c>xping stats</c>'s options (Spec 083 §3).</summary>
/// <param name="HistoryRef"><c>--history-ref</c>; null for the config's.</param>
/// <param name="Format"><c>--format</c>: text or JSON.</param>
/// <param name="Output"><c>--output</c>; null for standard output.</param>
internal sealed record StatsOptions(string? HistoryRef, ReportFormat Format, string? Output);
