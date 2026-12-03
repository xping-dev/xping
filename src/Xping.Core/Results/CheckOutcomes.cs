// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules;

namespace Xping.Core.Results;

/// <summary>Outcome and exit code of a check (Spec 007 §6).</summary>
public static class CheckOutcomes
{
    /// <summary>
    /// The outcome of <paramref name="findings"/>: <c>block</c> when any is at <c>block</c>,
    /// <c>warn</c> when the highest is <c>warn</c>, else <c>pass</c>. Suppressed findings never count.
    /// </summary>
    /// <param name="findings">The findings.</param>
    /// <returns>The outcome; never <see cref="CheckOutcome.Error"/>.</returns>
    public static CheckOutcome From(IEnumerable<ReportedFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        PolicyLevel highest = PolicyLevel.Off;
        foreach (ReportedFinding finding in findings)
        {
            if (finding.Suppression is null && finding.Level > highest)
                highest = finding.Level;
        }

        return highest switch
        {
            PolicyLevel.Block => CheckOutcome.Block,
            PolicyLevel.Warn => CheckOutcome.Warn,
            _ => CheckOutcome.Pass,
        };
    }

    /// <summary>The exit code of <paramref name="outcome"/>.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <param name="errorCode">
    /// For <see cref="CheckOutcome.Error"/> only: <see cref="ExitCodes.InputError"/> or
    /// <see cref="ExitCodes.InternalError"/>.
    /// </param>
    /// <returns>The exit code.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An error without code 2 or 70, or a code given with another outcome.</exception>
    public static int ExitCode(CheckOutcome outcome, int? errorCode = null)
    {
        if (outcome != CheckOutcome.Error && errorCode is not null)
            throw new ArgumentOutOfRangeException(nameof(errorCode), errorCode, "Only an error outcome takes an error code.");

        return outcome switch
        {
            CheckOutcome.Pass or CheckOutcome.Warn => ExitCodes.Success,
            CheckOutcome.Block => ExitCodes.Blocked,
            CheckOutcome.Error when errorCode is ExitCodes.InputError or ExitCodes.InternalError => errorCode.Value,
            CheckOutcome.Error => throw new ArgumentOutOfRangeException(
                nameof(errorCode), errorCode, "An error result exits with 2 or 70."),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Unknown outcome."),
        };
    }
}
