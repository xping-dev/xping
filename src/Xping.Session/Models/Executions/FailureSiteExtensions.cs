// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Models.Executions;

/// <summary>
/// Questions about a <see cref="FailureSite"/> that more than one caller needs to ask.
/// </summary>
public static class FailureSiteExtensions
{
    /// <summary>
    /// Returns whether the failure happened in shared lifecycle code rather than in a test body.
    /// </summary>
    /// <param name="site">The site to classify.</param>
    /// <returns><see langword="true"/> for every site except <see cref="FailureSite.TestBody"/>.</returns>
    /// <remarks>
    /// Deliberately broader than "was it a one-time fixture". A <c>[SetUp]</c> that throws for every
    /// test in a class produces the same symptom a broken <c>[OneTimeSetUp]</c> does, and the fix is
    /// the same. An absent site is not lifecycle evidence; callers ask only of a known site.
    /// </remarks>
    public static bool IsLifecycle(this FailureSite site) => site != FailureSite.TestBody;
}
