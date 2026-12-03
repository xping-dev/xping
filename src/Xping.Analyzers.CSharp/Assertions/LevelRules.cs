// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// The level rules every library follows (Spec 013 §7.2, §7.3), applied after the row or the
/// condition form, and the step from a draft to Spec 003's assertion fact.
/// </summary>
internal static class LevelRules
{
    private static readonly HashSet<string> ExceptionSpellings = new(StringComparer.Ordinal)
    {
        "Exception", "System . Exception", "global :: System . Exception",
    };

    /// <summary>Spec 003's role for a numeric row role; null for the others.</summary>
    /// <param name="role">The row role.</param>
    /// <returns>The parameter role.</returns>
    public static ParameterRole? NumericRole(ParameterRoleKind role) => role switch
    {
        ParameterRoleKind.Tolerance => ParameterRole.Tolerance,
        ParameterRoleKind.Precision => ParameterRole.Precision,
        ParameterRoleKind.ExactCount => ParameterRole.ExactCount,
        ParameterRoleKind.MinCount => ParameterRole.MinCount,
        ParameterRoleKind.MaxCount => ParameterRole.MaxCount,
        ParameterRoleKind.LowerBound => ParameterRole.LowerBound,
        ParameterRoleKind.UpperBound => ParameterRole.UpperBound,
        _ => null,
    };

    /// <summary>Applies §7.2 and §7.3 and writes the fact.</summary>
    /// <param name="draft">The draft.</param>
    /// <param name="matcher">The row's matcher ID.</param>
    /// <param name="scopes">Where the root's names are looked up, for the constant check.</param>
    /// <param name="site">The site, or null.</param>
    /// <param name="span">The assertion's span.</param>
    /// <param name="text">The assertion's text.</param>
    /// <returns>The fact.</returns>
    public static AssertionFact Apply(DraftFact draft, string matcher, AssertionScopes scopes, AssertionSite? site, Span span, string text)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(scopes);

        AssertionLevel level = draft.Level;
        List<DraftParameter> parameters = draft.Parameters;

        // Rule 2: a throw of Exception is any exception.
        if (draft.Aspect == SubjectAspect.Throws && level == AssertionLevel.Exact && draft.ExpectsExceptionType
            && draft.Expected is { } type && ExceptionSpellings.Contains(type.Fingerprint))
        {
            level = AssertionLevel.Shape;
        }

        // Rule 3: "not empty" is one check, whatever the spelling; a count of at least 0 can't fail.
        if (draft.Aspect == SubjectAspect.Count && parameters is [{ Role: ParameterRole.LowerBound } lower])
        {
            if ((lower.Strict && lower.Value == 0) || (!lower.Strict && lower.Value == 1))
            {
                level = AssertionLevel.Shape;
                parameters = [];
            }
            else if (!lower.Strict && lower.Value == 0)
            {
                level = AssertionLevel.Trivial;
            }
        }

        // Rule 4: at least once is one check; at least zero times can't fail.
        if (draft.Aspect == SubjectAspect.Calls && parameters is [{ Role: ParameterRole.MinCount } min])
        {
            if (min.Value == 1)
                level = AssertionLevel.Shape;
            else if (min.Value == 0)
                level = AssertionLevel.Trivial;
        }

        // §7.3: a constant subject, or the same text on both sides, can't fail.
        if (draft.Root is { } root
            && (ConstantValues.IsConstant(root, scopes.ScopeOf) || SameText(draft)))
        {
            level = AssertionLevel.Trivial;
        }

        return new AssertionFact
        {
            Matcher = matcher,
            Level = level,
            Subject = draft.RootText is { } rootText ? new AssertionSubject { Root = rootText, Aspect = draft.Aspect } : null,
            Parameters = [.. parameters.Select(p => new NumericParameter { Role = p.Role, Value = p.Value })],
            Expected = draft.Expected,
            Site = site,
            Span = span,
            Text = text,
        };
    }

    private static bool SameText(DraftFact draft) =>
        draft.Unfolded is { } subject
        && draft.ExpectedSyntax is { } expected
        && !AssertionScopes.IsUnmapped(expected)
        && string.Equals(SyntaxText.Normalized(subject), SyntaxText.Normalized(SubjectNormalizer.Root(expected)), StringComparison.Ordinal);
}
