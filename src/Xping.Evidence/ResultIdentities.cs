// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;
using Xping.Session.Models.Builders;

namespace Xping.Evidence;

/// <summary>
/// Starts the identity of one result from a format without source (TRX, JUnit), so every importer
/// applies the fingerprint lookup and the case rules alike (Spec 002 §4.3, §5.1, §6.3).
/// </summary>
public static class ResultIdentities
{
    /// <summary>
    /// A builder holding the result's name, display name, case and, when the lookup knows the test,
    /// its fingerprint and declaring name. The importer adds the assembly and the source.
    /// </summary>
    /// <param name="name">The name read from the result (<see cref="TestNames.FromResult"/>).</param>
    /// <param name="displayName">The raw display name, when the result has one.</param>
    /// <param name="escaping">The writer's escaping of the display name.</param>
    /// <param name="fingerprints">The lookup, or <see langword="null"/> when none is known.</param>
    /// <param name="parseCase">
    /// <see langword="false"/> for a name outside the .NET rules (a JUnit result outside a .NET suite,
    /// Spec 020 §5.1): no case is parsed and the lookup is skipped, so the run name is the whole key.
    /// </param>
    /// <returns>The builder.</returns>
    /// <remarks>
    /// With an entry whose declaring name differs from the run name (an inherited test, or a closed
    /// generic fixture), the declaring name becomes the fully qualified name and the run name's class
    /// the concrete class. Without one, the run name is the fully qualified name. Either way the run
    /// name, and so an FQN key, is the same.
    /// </remarks>
    public static TestIdentityBuilder Builder(
        ResultName name,
        string? displayName,
        DisplayNameEscaping escaping,
        IFingerprintLookup? fingerprints,
        bool parseCase = true)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!parseCase)
        {
            return new TestIdentityBuilder()
                .WithFullyQualifiedName(name.RunName)
                .WithDisplayName(displayName);
        }

        CaseIdResult parsed = CaseIds.FromDisplayName(displayName, escaping);

        // An unparsable list has no case ID but was an argument list: it must not take a
        // parameterless method's fingerprint (§4.3 step 5).
        bool hasCaseId = parsed.CaseId is not null || parsed.Unsafe == CaseIdUnsafeReason.Unparsable;

        // A custom display name joins nothing in source (§4.3 step 4).
        FingerprintEntry? entry = name.MethodRecovered ? fingerprints?.Find(name.RunName, hasCaseId) : null;

        TestIdentityBuilder builder = new TestIdentityBuilder()
            .WithFullyQualifiedName(entry?.DeclaringFullyQualifiedName ?? name.RunName)
            .WithFingerprint(entry?.Fingerprint)
            .WithDisplayName(displayName)
            .WithDisplayNameCase(displayName, escaping);

        if (entry is not null && !string.Equals(entry.DeclaringFullyQualifiedName, name.RunName, StringComparison.Ordinal))
            builder.WithConcreteClass(ClassOf(name.RunName));

        return builder;
    }

    private static string? ClassOf(string runName)
    {
        int dot = runName.LastIndexOf('.');
        return dot < 0 ? null : runName[..dot];
    }
}
