// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rerun;

/// <summary>The team's own re-run command, <c>capture.rerunCommand</c> (Spec 081 §7).</summary>
public static class RerunTemplate
{
    /// <summary>Checks a template.</summary>
    /// <param name="text">The template.</param>
    /// <returns>What is wrong with it, one sentence each; empty when it is valid.</returns>
    public static IReadOnlyList<string> Validate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return TemplateParser.Parse(text).Errors;
    }
}
