// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xping.Session.Models.Executions;
using Xping.Session.Signatures;

namespace Xping.Core.Triage.Indexes;

/// <summary>
/// One failure's stored signature, as triage groups and shows it.
/// </summary>
/// <remarks>
/// <para>
/// Grouping uses the stored <c>failure.signature</c> only, never one recomputed here (Spec 001 §1).
/// The readable parts are rebuilt from the raw failure for display, since the stored signature keeps
/// only the hash.
/// </para>
/// <para>
/// A failure with no stored signature never groups with another test's failure and never forms a
/// cluster (§4 step 5). A test's own unsigned failures are shown together, one mode per outcome, so
/// a test that always fails without detail is not read as failing a new way every run.
/// </para>
/// </remarks>
/// <param name="Key">
/// The grouping key: version, dialect and hash for a stored signature, since signatures compare only
/// when version and dialect are equal; a per-test key for an unsigned failure.
/// </param>
/// <param name="Hash">The published hash: the stored one, or the per-test key's hash when unsigned.</param>
/// <param name="ExceptionType">The type the producer recorded, or <see langword="null"/>.</param>
/// <param name="NormalisedMessage">The message with run-varying detail replaced by tokens.</param>
/// <param name="Frames">The frames the signature was built from.</param>
/// <param name="Degraded">Whether no user frames were found.</param>
/// <param name="Unavailable">Whether the failure had no stored signature.</param>
/// <param name="TimedOut">Whether the failure timed out.</param>
internal sealed record TriageSignature(
    string Key,
    string Hash,
    string? ExceptionType,
    string NormalisedMessage,
    IReadOnlyList<string> Frames,
    bool Degraded,
    bool Unavailable,
    bool TimedOut)
{
    private const char Separator = '\u001f';

    /// <summary>Reads the stored signature of one failed execution.</summary>
    /// <param name="execution">The failed execution.</param>
    /// <returns>Its signature as triage uses it.</returns>
    public static TriageSignature Of(TestExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);

        bool timedOut = execution.Outcome == TestOutcome.Timeout;
        Failure? failure = execution.Failure;
        FailureSignature? stored = failure?.Signature;

        if (stored is null)
        {
            string hash = Unsigned(execution.Identity.Key, timedOut);
            return new TriageSignature(
                "unsigned:" + hash, hash, null, string.Empty, [], Degraded: true, Unavailable: true, timedOut);
        }

        // Display only. The repository root is unknown here, so a Python or JavaScript frame may read
        // differently from the one the producer signed; the hash is the stored one either way.
        SignatureComputation readable = FailureSignatureBuilder.Compute(
            execution.Outcome, failure!.ExceptionType, failure.Message, failure.StackTrace);

        return new TriageSignature(
            string.Create(
                CultureInfo.InvariantCulture,
                $"v{stored.Version}:{FailureSignatureBuilder.DialectName(stored.Dialect)}:{stored.Hash}"),
            stored.Hash,
            stored.ExceptionType ?? (string.IsNullOrWhiteSpace(failure.ExceptionType) ? null : failure.ExceptionType.Trim()),
            readable.NormalizedMessage,
            readable.Frames,
            stored.Quality == SignatureQuality.Degraded,
            Unavailable: false,
            timedOut);
    }

    // Keyed on the test and the outcome, so it can only meet this test's other unsigned failures of
    // the same outcome.
    private static string Unsigned(string identityKey, bool timedOut)
    {
        string canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"unsigned{Separator}{(timedOut ? "timeout" : "failed")}{Separator}{identityKey}");

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(hash.AsSpan(0, 8));
    }
}
