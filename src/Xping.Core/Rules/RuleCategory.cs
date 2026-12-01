// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>What a rule looks for (Spec 004 §3.1). A closed set.</summary>
public enum RuleCategory
{
    /// <summary>A test was made weaker.</summary>
    Weakening,

    /// <summary>A failing test is explained.</summary>
    Triage,

    /// <summary>Test fingerprints.</summary>
    Fingerprint,

    /// <summary>A change a reviewer should look at.</summary>
    Review,

    /// <summary>The test pipeline.</summary>
    Pipeline,
}
