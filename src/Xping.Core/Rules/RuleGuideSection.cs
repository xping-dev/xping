// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>The fixed level-2 sections of a rule guide, in their order (Spec 046 §3.4).</summary>
public enum RuleGuideSection
{
    /// <summary><c>## What it finds</c>: the signals.</summary>
    WhatItFinds,

    /// <summary><c>## Why it matters</c>: the weakening it catches.</summary>
    WhyItMatters,

    /// <summary><c>## Examples</c>: one <c>###</c> per signal, code and message.</summary>
    Examples,

    /// <summary><c>## Not flagged</c>: what looks similar but isn't reported.</summary>
    NotFlagged,

    /// <summary><c>## How to fix</c>: what to do about a finding.</summary>
    HowToFix,
}
