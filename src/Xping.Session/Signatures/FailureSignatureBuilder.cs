// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xping.Session.Diagnostics;
using Xping.Session.Models.Executions;

namespace Xping.Session.Signatures;

/// <summary>
/// Builds the signature a failure is grouped by: Spec 001 §4, version 1.
/// </summary>
/// <remarks>
/// <para>
/// The SDK and every importer call this, so the same failure gets the same signature whoever wrote
/// the session. The golden fixtures in <c>samples/signatures/</c> are the reference.
/// </para>
/// <para>
/// SHA-256 over a canonical string, never <see cref="object.GetHashCode"/>, which is randomized per
/// process on .NET Core and would give the same failure a new signature on every run.
/// </para>
/// </remarks>
public static class FailureSignatureBuilder
{
    /// <summary>The signature algorithm version this builder implements.</summary>
    public const int Version = 1;

    // Sixteen hex characters: long enough that two unrelated failures never collide in practice,
    // short enough to read out of a report.
    private const int HashBytes = 8;

    private const char UnitSeparator = '\u001f';
    private const char RecordSeparator = '\u001e';
    private const string TimeoutKey = "timeout";

    /// <summary>Builds the signature of one failure.</summary>
    /// <param name="outcome">How the execution ended. Only a timeout changes the hash.</param>
    /// <param name="exceptionType">The exception's type, as reported.</param>
    /// <param name="message">The raw message.</param>
    /// <param name="stackTrace">The raw stack trace.</param>
    /// <param name="site">Where in the lifecycle it failed. Copied, not hashed.</param>
    /// <param name="repositoryRoot">
    /// The checkout root, so Python and JavaScript frame paths are made repo-relative. Optional.
    /// </param>
    /// <returns>
    /// The signature, or <see langword="null"/> when there is nothing to sign: no exception type,
    /// an empty normalized message and no frames. Such a failure groups with no other.
    /// </returns>
    public static FailureSignature? Build(
        TestOutcome outcome,
        string? exceptionType,
        string? message,
        string? stackTrace,
        FailureSite? site = null,
        string? repositoryRoot = null) =>
        Compute(outcome, exceptionType, message, stackTrace, site, repositoryRoot).Signature;

    /// <summary>Builds the signature of a failure on a failed or timed-out execution.</summary>
    /// <param name="outcome">How the execution ended.</param>
    /// <param name="failure">The failure.</param>
    /// <param name="repositoryRoot">The checkout root, when known.</param>
    /// <returns>The signature, or <see langword="null"/> when there is nothing to sign.</returns>
    public static FailureSignature? Build(TestOutcome outcome, Failure failure, string? repositoryRoot = null)
    {
        if (failure is null)
            throw new System.ArgumentNullException(nameof(failure));

        return Build(outcome, failure.ExceptionType, failure.Message, failure.StackTrace, failure.Site, repositoryRoot);
    }

    /// <summary>Runs the algorithm and keeps the readable parts the hash was made from.</summary>
    internal static SignatureComputation Compute(
        TestOutcome outcome,
        string? exceptionType,
        string? message,
        string? stackTrace,
        FailureSite? site = null,
        string? repositoryRoot = null)
    {
        // Step 1: an empty or whitespace type counts as absent.
        string? type = string.IsNullOrWhiteSpace(exceptionType) ? null : exceptionType!.Trim();

        // Steps 2 and 3.
        string normalized = MessageNormaliser.Normalise(message);
        FrameExtraction extraction = StackFrameExtractor.Extract(stackTrace, repositoryRoot);

        // Step 4: the separators can't appear in any part, so no two part sets give one string.
        string signedType = WithoutSeparators(type ?? string.Empty);
        string signedMessage = WithoutSeparators(normalized);
        var frames = new List<string>(extraction.Frames.Count);
        foreach (string frame in extraction.Frames)
            frames.Add(WithoutSeparators(frame));

        // Step 5: nothing to sign.
        if (type is null && normalized.Length == 0 && frames.Count == 0)
            return new SignatureComputation(null, null, normalized, frames);

        // Step 6.
        var canonical = new StringBuilder();
        canonical.Append(DialectName(extraction.Dialect)).Append(UnitSeparator);
        if (outcome == TestOutcome.Timeout)
            canonical.Append(TimeoutKey).Append(UnitSeparator);

        canonical.Append(signedType).Append(UnitSeparator);
        canonical.Append(signedMessage).Append(UnitSeparator);
        canonical.Append(string.Join(RecordSeparator.ToString(), frames));

        string text = canonical.ToString();

        var signature = new FailureSignature
        {
            Version = Version,
            Hash = Hash(text),
            Dialect = extraction.Dialect,

            // Step 8.
            Quality = extraction.Degraded ? SignatureQuality.Degraded : SignatureQuality.Full,
            ExceptionType = type,
            Site = site,
        };

        return new SignatureComputation(signature, text, normalized, frames);
    }

    /// <summary>The dialect's name as the canonical string and the schema spell it.</summary>
    internal static string DialectName(SignatureDialect dialect) => dialect switch
    {
        SignatureDialect.DotNet => "dotnet",
        SignatureDialect.Jvm => "jvm",
        SignatureDialect.Python => "python",
        SignatureDialect.JavaScript => "javascript",
        SignatureDialect.Go => "go",
        _ => "none",
    };

    private static string WithoutSeparators(string value) =>
        value.IndexOf(UnitSeparator) < 0 && value.IndexOf(RecordSeparator) < 0
            ? value
            : value.Replace(UnitSeparator.ToString(), string.Empty).Replace(RecordSeparator.ToString(), string.Empty);

    // Step 7. SHA256.Create rather than HashData: this library targets netstandard2.0.
    private static string Hash(string canonical)
    {
        byte[] hash;
        using (SHA256 sha = SHA256.Create())
            hash = sha.ComputeHash(Encoding.UTF8.GetBytes(canonical));

        var builder = new StringBuilder(HashBytes * 2);
        for (int i = 0; i < HashBytes; i++)
            builder.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));

        return builder.ToString();
    }
}

/// <summary>A signature with the readable parts it was built from.</summary>
/// <param name="Signature">The signature, or <see langword="null"/> when there was nothing to sign.</param>
/// <param name="Canonical">The string that was hashed, or <see langword="null"/>.</param>
/// <param name="NormalizedMessage">The message after normalization; empty when there was none.</param>
/// <param name="Frames">The frames that were signed.</param>
internal sealed record SignatureComputation(
    FailureSignature? Signature,
    string? Canonical,
    string NormalizedMessage,
    IReadOnlyList<string> Frames);
