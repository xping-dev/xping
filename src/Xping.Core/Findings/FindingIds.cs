// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Security.Cryptography;
using System.Text;

namespace Xping.Core.Findings;

/// <summary>
/// A finding's stable ID and the discriminator it was built from (Spec 004 §5). Only
/// <see cref="FindingIds"/> makes one, so no rule hashes by hand.
/// </summary>
public sealed record FindingId
{
    internal FindingId(string value, string? discriminator)
    {
        Value = value;
        Discriminator = discriminator;
    }

    /// <summary><c>xf_</c> and 16 lowercase hex characters.</summary>
    public string Value { get; }

    /// <summary>What tells two findings of one rule on one anchor apart; null when empty.</summary>
    public string? Discriminator { get; }

    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>Builds finding IDs (Spec 004 §5).</summary>
/// <remarks>TODO(spec): <c>ForTest</c> with the shared-key part (Spec 004 phase 2).</remarks>
public static class FindingIds
{
    /// <summary>The prefix of every finding ID.</summary>
    public const string Prefix = "xf_";

    private const string FilePrefix = "file:";
    private const int HexLength = 16;

    /// <summary>The ID of a results finding (XP005), keyed by the execution key.</summary>
    /// <param name="ruleId">The rule ID.</param>
    /// <param name="executionKey">The stored <c>identity.key</c>, with any <c>@</c> and <c>#</c> parts.</param>
    /// <param name="ruleDiscriminator">The rule's own part; null or empty for none.</param>
    /// <returns>The ID.</returns>
    public static FindingId ForExecution(string ruleId, string executionKey, string? ruleDiscriminator)
    {
        ArgumentException.ThrowIfNullOrEmpty(executionKey);
        return Build(ruleId, executionKey, ruleDiscriminator);
    }

    /// <summary>The ID of a file finding, anchored on <c>file:</c> and the path.</summary>
    /// <param name="ruleId">The rule ID.</param>
    /// <param name="path">The subject's repo-relative path.</param>
    /// <param name="ruleDiscriminator">The rule's own part; null or empty for none.</param>
    /// <returns>The ID.</returns>
    public static FindingId ForFile(string ruleId, string path, string? ruleDiscriminator)
    {
        RepoPaths.Require(path, nameof(path));
        return Build(ruleId, FileAnchor(path), ruleDiscriminator);
    }

    /// <summary>The anchor of a file subject.</summary>
    /// <param name="path">The repo-relative path.</param>
    /// <returns><c>file:</c> and the path.</returns>
    internal static string FileAnchor(string path) => FilePrefix + path;

    /// <summary>
    /// <c>xf_</c> + hex16(SHA-256(UTF-8(ruleId \n anchor \n discriminator))).
    /// </summary>
    /// <param name="ruleId">The rule ID.</param>
    /// <param name="anchor">The subject key, or <c>file:</c> and the path.</param>
    /// <param name="discriminator">The full discriminator; null for empty.</param>
    /// <returns>The ID value.</returns>
    internal static string Hash(string ruleId, string anchor, string? discriminator)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(ruleId + "\n" + anchor + "\n" + discriminator));
        return Prefix + Convert.ToHexStringLower(hash, 0, HexLength / 2);
    }

    private static FindingId Build(string ruleId, string anchor, string? discriminator)
    {
        ArgumentException.ThrowIfNullOrEmpty(ruleId);
        string? stored = string.IsNullOrEmpty(discriminator) ? null : discriminator;
        return new FindingId(Hash(ruleId, anchor, stored), stored);
    }
}
