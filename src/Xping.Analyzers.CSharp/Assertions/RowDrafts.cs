// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// A matched row's draft fact (Spec 013 §8, §10): its subject or throwing code, expected value and
/// numeric parameters, in the caller's terms (§12.2). Shared by calls, attributes and NUnit
/// constraints, whose subject comes from <c>Assert.That</c>'s <c>actual</c> rather than the row.
/// </summary>
internal static class RowDrafts
{
    /// <summary>The draft of a call or attribute: the subject and throwing code are the row's own arguments.</summary>
    /// <param name="match">The match.</param>
    /// <param name="scopes">Where names are looked up and helper parameters substituted.</param>
    /// <returns>The draft.</returns>
    public static DraftFact Of(RowMatch match, AssertionScopes scopes)
    {
        ArgumentNullException.ThrowIfNull(match);
        return Of(match, scopes, match.Argument(ParameterRoleKind.Subject), match.Argument(ParameterRoleKind.Throws), match.Row.Aspect);
    }

    /// <summary>The draft of a row whose subject comes from elsewhere (an NUnit constraint's <c>actual</c>).</summary>
    /// <param name="match">The match.</param>
    /// <param name="scopes">Where names are looked up and helper parameters substituted.</param>
    /// <param name="subjectArgument">The subject, unsubstituted; null for none.</param>
    /// <param name="throwsArgument">The code that should throw, unsubstituted; null for none.</param>
    /// <param name="aspect">The aspect (<c>Has.Count.</c> sets count).</param>
    /// <returns>The draft.</returns>
    public static DraftFact Of(
        RowMatch match,
        AssertionScopes scopes,
        ExpressionSyntax? subjectArgument,
        ExpressionSyntax? throwsArgument,
        SubjectAspect aspect)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(scopes);

        AssertionRow row = match.Row;
        DraftFact draft = new() { Level = row.Level!.Value, Aspect = aspect };

        ExpressionSyntax? subject = subjectArgument is not null ? scopes.Substitute(subjectArgument) : null;
        ExpressionSyntax? expected = match.Argument(ParameterRoleKind.Expected) is { } x ? scopes.Substitute(x) : null;

        // §7.3: a constant subject with a non-constant expected value is the usual swap.
        if (subject is not null && expected is not null
            && ConstantValues.IsConstant(subject, scopes.ScopeOf)
            && !ConstantValues.IsConstant(expected, scopes.ScopeOf))
        {
            (subject, expected) = (expected, subject);
        }

        if (throwsArgument is not null)
        {
            ExpressionSyntax code = scopes.Substitute(throwsArgument);
            draft.SetRoot(AssertionScopes.IsUnmapped(code) ? null : SubjectNormalizer.ThrowingCode(code, scopes));
        }
        else
        {
            draft.SetSubject(subject, fold: aspect == SubjectAspect.Value);
        }

        if (expected is not null)
            draft.SetExpected(expected);
        else if (match.TypeArgument is { } type)
            draft.Expected = ExpectedValueReader.OfType(type);
        else if (row.Expected is { } implied)
            draft.Expected = ExpectedValueReader.OfSource(implied);
        else if (row.Kind == RowKind.Container && row.Aspect == SubjectAspect.Count && row.WithRole(ParameterRoleKind.Body) is { } body)
        {
            // Assert.Collection: the count is the number of inspectors (§6.1).
            int inspectors = match.Arguments.TryGetValue(body, out IReadOnlyList<ExpressionSyntax>? lambdas) ? lambdas.Count : 0;
            draft.Expected = new ExpectedValue { Fingerprint = inspectors.ToString(CultureInfo.InvariantCulture), Literal = true };
        }

        draft.ExpectsExceptionType = row.Aspect == SubjectAspect.Throws
            && (row.TypeArgs == RowTypeArgs.Expected || row.WithRole(ParameterRoleKind.Expected) is not null);

        AddParameters(draft, row, match.Arguments, scopes);
        return draft;
    }

    /// <summary>
    /// Adds a row's numeric parameters (§10.1) to a draft: the implied ones first, then those read
    /// from arguments that are numeric constants.
    /// </summary>
    /// <param name="draft">The draft.</param>
    /// <param name="row">The row.</param>
    /// <param name="arguments">The arguments bound to the row's parameters, unsubstituted.</param>
    /// <param name="scopes">Where names are looked up and helper parameters substituted.</param>
    public static void AddParameters(
        DraftFact draft,
        AssertionRow row,
        IReadOnlyDictionary<RowParameter, IReadOnlyList<ExpressionSyntax>> arguments,
        AssertionScopes scopes)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(scopes);

        foreach (ImpliedParameter implied in row.Implied)
            draft.Parameters.Add(new DraftParameter(LevelRules.NumericRole(implied.Role)!.Value, implied.Value, implied.Strict));

        foreach (RowParameter parameter in row.Parameters)
        {
            if (LevelRules.NumericRole(parameter.Role) is not { } role
                || !arguments.TryGetValue(parameter, out IReadOnlyList<ExpressionSyntax>? values)
                || values is not [{ } value])
            {
                continue;
            }

            if (Number(value, scopes) is { } number)
                draft.Parameters.Add(new DraftParameter(role, number, parameter.Strict));
        }
    }

    /// <summary>A numeric argument's value (§10.1), in the caller's terms; null when it isn't a numeric constant.</summary>
    /// <param name="argument">The argument, unsubstituted.</param>
    /// <param name="scopes">Where names are looked up.</param>
    /// <returns>The value.</returns>
    public static double? Number(ExpressionSyntax argument, AssertionScopes scopes)
    {
        ArgumentNullException.ThrowIfNull(argument);
        ArgumentNullException.ThrowIfNull(scopes);

        ExpressionSyntax substituted = scopes.Substitute(argument);
        return AssertionScopes.IsUnmapped(substituted) ? null : ConstantValues.Number(substituted, scopes.ScopeOf);
    }
}
