// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xping.Core.Facts;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;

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
public static class FindingIds
{
    /// <summary>The prefix of every finding ID.</summary>
    public const string Prefix = "xf_";

    private const string FilePrefix = "file:";
    private const int HexLength = 16;

    /// <summary>
    /// The ID of a facts finding, anchored on <paramref name="version"/>'s declaration key. When
    /// another distinct subject version among <paramref name="changes"/> has the same declaration
    /// key, the discriminator starts with <c>side|path|name|n</c> (§4.1, shared key).
    /// </summary>
    /// <param name="ruleId">The rule ID.</param>
    /// <param name="version">The subject version (<see cref="TestChange.Subject"/>).</param>
    /// <param name="changes">The context's test changes.</param>
    /// <param name="ruleDiscriminator">The rule's own part; null or empty for none.</param>
    /// <returns>The ID.</returns>
    public static FindingId ForTest(
        string ruleId,
        TestVersion version,
        IReadOnlyList<TestChange> changes,
        string? ruleDiscriminator)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(changes);

        string key = DeclarationKeys.Subject(version.Test);
        bool shared = changes.Any(change =>
        {
            TestVersion other = change.Subject;
            return SameDeclarationKey(version.Test, other.Test) && !SameDeclaration(version, other);
        });

        string? discriminator = (shared, string.IsNullOrEmpty(ruleDiscriminator)) switch
        {
            (false, _) => ruleDiscriminator,
            (true, true) => DeclarationPart(version),
            (true, false) => DeclarationPart(version) + "\n" + ruleDiscriminator,
        };
        return Build(ruleId, key, discriminator);
    }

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

    // One string per distinct subject version: the side, the path on that side, the name and the
    // position among same-named declarations there. No line numbers, so the ID survives line moves.
    private static string DeclarationPart(TestVersion version) =>
        string.Join(
            '|',
            version.Side == LocationSide.Head ? "head" : "base",
            version.Path,
            version.Test.Name,
            version.Ordinal.ToString(CultureInfo.InvariantCulture));

    // Equal to comparing DeclarationKeys.Subject of both, without building a key per change: ForTest
    // scans every test change in the context, unchanged ones included (§7.1).
    private static bool SameDeclarationKey(TestFacts left, TestFacts right)
    {
        bool leftHasFingerprint = !string.IsNullOrEmpty(left.Fingerprint);
        if (leftHasFingerprint != !string.IsNullOrEmpty(right.Fingerprint))
            return false;
        return leftHasFingerprint
            ? string.Equals(left.Fingerprint, right.Fingerprint, StringComparison.Ordinal)
            : string.Equals(left.Name, right.Name, StringComparison.Ordinal);
    }

    // Equal to comparing DeclarationPart of both, without joining strings.
    private static bool SameDeclaration(TestVersion left, TestVersion right) =>
        left.Side == right.Side
        && left.Ordinal == right.Ordinal
        && string.Equals(left.Path, right.Path, StringComparison.Ordinal)
        && string.Equals(left.Test.Name, right.Test.Name, StringComparison.Ordinal);

    private static FindingId Build(string ruleId, string anchor, string? discriminator)
    {
        ArgumentException.ThrowIfNullOrEmpty(ruleId);
        string? stored = string.IsNullOrEmpty(discriminator) ? null : discriminator;
        return new FindingId(Hash(ruleId, anchor, stored), stored);
    }
}
