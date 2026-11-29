// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Session.Identity;

/// <summary>
/// Builds test identities from what a .NET test framework reports, so every producer derives the
/// same identity key from the same test.
/// </summary>
public interface ITestIdentityGenerator
{
    /// <summary>Builds the identity of one test run.</summary>
    /// <param name="fullyQualifiedName">The fully qualified test name (Namespace.Class.Method).</param>
    /// <param name="assembly">The test assembly, or blank when the adapter could not resolve one.</param>
    /// <param name="parameters">The arguments of a parameterized test; they become its case ID.</param>
    /// <param name="displayName">The display name, raw, as the framework gave it.</param>
    /// <param name="sourceFile">The source file, repo-relative.</param>
    /// <param name="sourceLineNumber">The line the test is declared on.</param>
    /// <param name="testFingerprint">The <c>[TestFingerprint]</c> value (matched by name), as written.</param>
    /// <returns>The identity.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fullyQualifiedName"/> is blank.</exception>
    TestIdentity Generate(
        string fullyQualifiedName,
        string? assembly,
        object?[]? parameters = null,
        string? displayName = null,
        string? sourceFile = null,
        int? sourceLineNumber = null,
        string? testFingerprint = null);

    /// <summary>
    /// Formats a parameterized test's arguments as its case ID: invariant culture, comma-separated,
    /// collections in brackets.
    /// </summary>
    /// <param name="parameters">The arguments.</param>
    /// <returns>The case ID; empty for no arguments.</returns>
    string FormatCaseId(object?[] parameters);
}
