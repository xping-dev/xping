// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Model;

/// <summary>
/// The precision a measured duration keeps in history (Spec 006 §2): 0.1 ms below 10 ms, whole
/// milliseconds from there, half away from zero. It is the precision Spec 025's text shows; finer
/// digits are noise that git can't delta away, and every test result is stored twice, in its run file
/// and in a window sample (FU-006-0001, Spec 006 §12.1).
/// </summary>
internal static class HistoryDuration
{
    /// <summary>Rounds a measured duration in milliseconds.</summary>
    public static decimal Round(decimal milliseconds)
    {
        // Decided on the value rounded to 0.1 ms, so 9.96 is 10, not 10.0, as Spec 025 §8.4's text.
        decimal tenths = Math.Round(milliseconds, 1, MidpointRounding.AwayFromZero);
        return Math.Abs(tenths) < 10m ? tenths : Math.Round(milliseconds, 0, MidpointRounding.AwayFromZero);
    }
}
