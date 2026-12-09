// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers;

namespace Xping.Cli.Compact;

/// <summary><c>xping compact</c>'s options (Spec 041 §3).</summary>
/// <param name="HistoryRef"><c>--history-ref</c>; null for the config's.</param>
/// <param name="RetainDays"><c>--retain-days</c>; null for the config's.</param>
/// <param name="Provider"><c>--provider</c>.</param>
/// <param name="DryRun"><c>--dry-run</c>: every stage but the commit.</param>
/// <param name="Verbose"><c>--verbose</c>: every mismatch of a failed verification, not the capped list (Spec 084 §7.2).</param>
internal sealed record CompactOptions(string? HistoryRef, int? RetainDays, ProviderChoice Provider, bool DryRun, bool Verbose = false);
