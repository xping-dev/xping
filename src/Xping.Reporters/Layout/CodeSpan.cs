// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;

namespace Xping.Reporters.Layout;

/// <summary>Code spans for values a reporter wraps itself (Spec 034 §6.2).</summary>
public static class CodeSpan
{
    /// <summary>
    /// Wraps <paramref name="value"/> in a code span with Spec 004 §4.3's fence rule, never cut:
    /// a cut name can't be searched for.
    /// </summary>
    /// <param name="value">A name, path or snippet.</param>
    /// <returns>The code span.</returns>
    public static string Of(string value) => FindingText.CodeSpan(value);
}
