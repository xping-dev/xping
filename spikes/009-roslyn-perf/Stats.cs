// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Spikes.RoslynPerf;

/// <summary>Distribution summaries for the JSON output.</summary>
internal static class Stats
{
    /// <summary>Nearest-rank percentiles, plus min, max and the spread (max − min).</summary>
    public static Distribution Percentiles(IReadOnlyCollection<double> values)
    {
        double[] sorted = [.. values.Order()];
        double At(double p) => sorted.Length == 0 ? 0 : Math.Round(sorted[Math.Min(sorted.Length - 1, Math.Max(0, (int)Math.Ceiling(p * sorted.Length) - 1))], 3);
        return sorted.Length == 0
            ? new Distribution(0, 0, 0, 0, 0, 0)
            : new Distribution(sorted.Length, Math.Round(sorted[0], 3), At(0.50), At(0.95), Math.Round(sorted[^1], 3), Math.Round(sorted[^1] - sorted[0], 3));
    }
}

/// <summary>A summary of measured values.</summary>
internal sealed record Distribution(int Count, double Min, double P50, double P95, double Max, double Spread);
