// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.Session.Identity;

/// <summary>
/// Builds identity keys (Spec 002 §3):
/// <c>fp:</c><i>fingerprint</i>[<c>@</c><i>concreteClass</i>][<c>#</c><i>caseId</i>] or
/// <c>fqn:</c><i>runName</i>[<c>#</c><i>caseId</i>]. Keys compare ordinal, case-sensitive.
/// </summary>
public static class IdentityKeys
{
    /// <summary>The prefix of a key built from a fingerprint.</summary>
    public const string FingerprintPrefix = "fp:";

    /// <summary>The prefix of a key built from the run name.</summary>
    public const string FqnPrefix = "fqn:";

    /// <summary>Separates the fingerprint from the concrete class in a fingerprint key.</summary>
    public const char ClassSeparator = '@';

    /// <summary>Separates the case ID, always the last part of a key.</summary>
    public const char CaseSeparator = '#';

    private const char Escape = '\\';

    /// <summary>The key of a fingerprinted test.</summary>
    /// <param name="fingerprint">The fingerprint, already normalized (<see cref="Fingerprints.Normalize"/>).</param>
    /// <param name="concreteClass">The class the test ran on, when it differs from the declaring class.</param>
    /// <param name="caseId">The case ID, or null for the method key.</param>
    /// <returns>The key.</returns>
    public static string ForFingerprint(string fingerprint, string? concreteClass, string? caseId)
    {
        if (string.IsNullOrEmpty(fingerprint))
            throw new ArgumentException("A fingerprint key needs a fingerprint.", nameof(fingerprint));

        StringBuilder key = new StringBuilder(FingerprintPrefix);
        AppendEscaped(key, fingerprint);
        if (!string.IsNullOrEmpty(concreteClass))
            AppendEscaped(key.Append(ClassSeparator), concreteClass!);
        return AppendCase(key, caseId);
    }

    /// <summary>The key of a test without a fingerprint.</summary>
    /// <param name="runName">The run name (<see cref="RunName"/>).</param>
    /// <param name="caseId">The case ID, or null for the method key.</param>
    /// <returns>The key.</returns>
    public static string ForRunName(string runName, string? caseId)
    {
        if (string.IsNullOrEmpty(runName))
            throw new ArgumentException("A name key needs a run name.", nameof(runName));

        return AppendCase(AppendEscaped(new StringBuilder(FqnPrefix), runName), caseId);
    }

    /// <summary>
    /// The run name (Spec 002 §2): <paramref name="concreteClass"/> + <c>.</c> + the method when the
    /// test ran on another class than the one declaring it, else the fully qualified name.
    /// </summary>
    /// <param name="fullyQualifiedName"><c>Namespace.Class.Method</c>, where the method is declared.</param>
    /// <param name="concreteClass">The class the test ran on, when it differs from the declaring class.</param>
    /// <returns>The run name.</returns>
    public static string RunName(string fullyQualifiedName, string? concreteClass)
    {
        if (string.IsNullOrEmpty(fullyQualifiedName))
            throw new ArgumentException("A run name needs a fully qualified name.", nameof(fullyQualifiedName));

        return string.IsNullOrEmpty(concreteClass)
            ? fullyQualifiedName
            : concreteClass + "." + MethodOf(fullyQualifiedName);
    }

    /// <summary>
    /// The method key: <paramref name="key"/> without its case part, so every case of one method
    /// gives the same method key (Spec 002 §7). Cut at the first unescaped <c>#</c>.
    /// </summary>
    /// <param name="key">An identity key.</param>
    /// <returns>The key up to its case separator, or the whole key when it has no case.</returns>
    public static string MethodKey(string key)
    {
        if (key is null)
            throw new ArgumentNullException(nameof(key));

        for (int i = 0; i < key.Length; i++)
        {
            if (key[i] == Escape)
                i++;
            else if (key[i] == CaseSeparator)
                return key.Substring(0, i);
        }

        return key;
    }

    /// <summary>
    /// The declaration key: <paramref name="key"/> without its class and case parts, so every
    /// concrete class and case of one declaration gives the same key (Spec 004 §7.4). Cut at the
    /// first unescaped <c>@</c> or <c>#</c>. An <c>fqn:</c> key escapes every <c>@</c>, so only
    /// <c>#</c> cuts it.
    /// </summary>
    /// <param name="key">An identity key.</param>
    /// <returns>The key up to its first separator, or the whole key when it has none.</returns>
    public static string DeclarationKey(string key)
    {
        if (key is null)
            throw new ArgumentNullException(nameof(key));

        for (int i = 0; i < key.Length; i++)
        {
            if (key[i] == Escape)
                i++;
            else if (key[i] is ClassSeparator or CaseSeparator)
                return key.Substring(0, i);
        }

        return key;
    }

    /// <summary>The method name: the fully qualified name after its last <c>.</c>.</summary>
    /// <param name="fullyQualifiedName"><c>Namespace.Class.Method</c>.</param>
    /// <returns>The method name.</returns>
    internal static string MethodOf(string fullyQualifiedName) =>
        fullyQualifiedName.Substring(fullyQualifiedName.LastIndexOf('.') + 1);

    /// <summary>The class part: the fully qualified name before its last <c>.</c>, or null.</summary>
    /// <param name="fullyQualifiedName"><c>Namespace.Class.Method</c>.</param>
    /// <returns>The class, or null when the name has no <c>.</c>.</returns>
    internal static string? ClassOf(string fullyQualifiedName)
    {
        int dot = fullyQualifiedName.LastIndexOf('.');
        return dot < 0 ? null : fullyQualifiedName.Substring(0, dot);
    }

    // Escaping the delimiters (and the escape itself) makes the key injective: the first unescaped
    // '@' and '#' are always delimiters, so no fingerprint or class can forge another's key.
    private static StringBuilder AppendEscaped(StringBuilder key, string value)
    {
        foreach (char c in value)
        {
            if (c is Escape or ClassSeparator or CaseSeparator)
                key.Append(Escape);
            key.Append(c);
        }

        return key;
    }

    // The case ID is the last part, so it is written verbatim: everything after the first unescaped
    // '#' belongs to it.
    private static string AppendCase(StringBuilder key, string? caseId) =>
        (string.IsNullOrEmpty(caseId) ? key : key.Append(CaseSeparator).Append(caseId)).ToString();
}
