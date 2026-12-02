// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Tests.Size;

/// <summary>The history the size generator builds (Spec 006 §12).</summary>
/// <param name="Tests">Tests per environment.</param>
/// <param name="Environments">Environments, one job each.</param>
/// <param name="RunsPerWeekday">Default-branch runs per weekday per environment.</param>
/// <param name="Window">The rolling window.</param>
/// <param name="RetainDays">Run file retention.</param>
/// <param name="Days">Calendar days generated, with one compaction each.</param>
/// <param name="DeclarationsRead">The declarations <c>check</c> loads.</param>
internal sealed record HistorySizeScenario(
    int Tests, int Environments, int RunsPerWeekday, int Window, int RetainDays, int Days, int DeclarationsRead)
{
    /// <summary>
    /// §12: 5 000 tests × 3 environments, 10 runs per weekday, window 100, 90 days, one year. Ends on a
    /// Monday, so that day's runs are pending.
    /// </summary>
    public static HistorySizeScenario Full { get; } = new(5000, 3, 10, 100, 90, 365, 20);

    /// <summary>
    /// The same shape, small enough for every test run. Ends on a Friday, so Thursday's and Friday's
    /// runs are pending.
    /// </summary>
    public static HistorySizeScenario Small { get; } = new(60, 2, 3, 10, 5, 19, 5);
}
