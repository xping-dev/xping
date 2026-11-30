// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;

namespace Xping.Core.Rules;

/// <summary>
/// A rule: reads its declared inputs and returns findings (Spec 004 §6.1). Rules are listed in one
/// place in the CLI (Spec 018); no reflection, no plugins.
/// </summary>
public interface IRule
{
    /// <summary>What the rule is, from <see cref="RuleCatalog"/>.</summary>
    RuleDescriptor Descriptor { get; }

    /// <summary>
    /// Evaluates the rule. Pure and deterministic: no IO, no clock, no environment. The same context
    /// gives the same findings whatever the order of the input lists. An exception is a bug (Spec 018
    /// reports it), except <see cref="OperationCanceledException"/> for
    /// <paramref name="cancellationToken"/>, which propagates.
    /// </summary>
    /// <param name="context">The inputs the rule declared.</param>
    /// <param name="cancellationToken">The run's token.</param>
    /// <returns>The findings, in any order; empty when the rule can't judge.</returns>
    IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken);
}
