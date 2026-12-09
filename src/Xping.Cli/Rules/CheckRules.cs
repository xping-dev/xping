// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules;
using Xping.Core.Rules.AssertionRemoved;
using Xping.Core.Rules.ExpectationChanged;
using Xping.Core.Rules.FailureTriage;
using Xping.Core.Rules.Fingerprints;
using Xping.Core.Rules.SutMocked;
using Xping.Core.Rules.TestSkipped;
using Xping.Core.Rules.TimeoutLoosened;

namespace Xping.Cli.Rules;

/// <summary>
/// The rules <c>check</c> runs (Spec 018 §4): the only place rules are listed (Q26). A static list:
/// no reflection scan, no assembly loading. A paid build has its own composition root with its own
/// list.
/// </summary>
internal static class CheckRules
{
    /// <summary>
    /// Every rule, in ID order. Rules are stateless singletons.
    /// TODO(spec): XP010 (Spec 086), one line when it lands.
    /// </summary>
    public static IReadOnlyList<IRule> All { get; } =
    [
        new AssertionRemovedRule(),
        new TimeoutLoosenedRule(),
        new TestSkippedRule(),
        new SutMockedRule(),
        new FailureTriageRule(),
        new FingerprintDuplicatedRule(),
        new FingerprintChangedRule(),
        new FingerprintMissingRule(),
        new ExpectationChangedRule(),
    ];
}
