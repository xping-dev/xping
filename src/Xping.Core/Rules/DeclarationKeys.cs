// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Session.Identity;

namespace Xping.Core.Rules;

/// <summary>
/// Declaration keys of a facts test (Spec 004 §7.4): keys without a class or case part, which
/// bridge diff findings (keyed by declaration) and history (keyed by execution).
/// </summary>
public static class DeclarationKeys
{
    /// <summary>
    /// The key a facts finding's subject uses (§4.1): <c>fp:</c> and the fingerprint when the test
    /// has one, else <c>fqn:</c> and the declaring name.
    /// </summary>
    /// <param name="test">The test's facts.</param>
    /// <returns>The declaration key.</returns>
    public static string Subject(TestFacts test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return string.IsNullOrEmpty(test.Fingerprint)
            ? IdentityKeys.ForRunName(test.Name, null)
            : IdentityKeys.ForFingerprint(test.Fingerprint, null, null);
    }

    /// <summary>
    /// Every declaration key history for <paramref name="test"/> may be stored under. With a
    /// fingerprint, just its <c>fp:</c> key. Without, <c>fqn:</c> and the declaring name plus
    /// <c>fqn:</c> and the run name on each of the facts' concrete classes, because an inherited
    /// test's execution key uses the concrete class.
    /// </summary>
    /// <param name="test">The test's facts.</param>
    /// <returns>The keys, ordinal, without duplicates.</returns>
    public static IReadOnlyList<string> Of(TestFacts test)
    {
        ArgumentNullException.ThrowIfNull(test);
        if (!string.IsNullOrEmpty(test.Fingerprint))
            return [IdentityKeys.ForFingerprint(test.Fingerprint, null, null)];

        return
        [
            .. test.ConcreteClasses
                .Select(concrete => IdentityKeys.ForRunName(IdentityKeys.RunName(test.Name, concrete), null))
                .Append(IdentityKeys.ForRunName(test.Name, null))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }
}
