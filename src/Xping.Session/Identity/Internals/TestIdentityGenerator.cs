// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Session.Identity.Internals;

/// <inheritdoc/>
internal sealed class TestIdentityGenerator : ITestIdentityGenerator
{
    /// <inheritdoc/>
    public TestIdentity Generate(
        string fullyQualifiedName,
        string? assembly,
        object?[]? parameters = null,
        string? displayName = null,
        string? sourceFile = null,
        int? sourceLineNumber = null,
        string? testFingerprint = null)
    {
        if (string.IsNullOrWhiteSpace(fullyQualifiedName))
            throw new ArgumentNullException(nameof(fullyQualifiedName));

        // A blank assembly is recorded as absent rather than rejected. Adapters can't always resolve
        // one, and every adapter records inside a catch-all, so throwing dropped the execution.
        return new TestIdentityBuilder()
            .WithFullyQualifiedName(fullyQualifiedName)
            .WithFingerprint(testFingerprint)
            .WithCaseId(parameters is { Length: > 0 } ? FormatCaseId(parameters) : null, CaseIdSource.Producer)
            .WithDisplayName(displayName)
            .WithAssembly(assembly)
            .WithSource(sourceFile, sourceLineNumber)
            .Build();
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Examples: <c>[2, 3, 5]</c> → <c>2,3,5</c>; <c>["hello", null, 42]</c> → <c>hello,null,42</c>;
    /// <c>[new[] {1, 2}, "test"]</c> → <c>[1,2],test</c>.
    /// </remarks>
    public string FormatCaseId(object?[] parameters) =>
        string.Join(",", (parameters ?? throw new ArgumentNullException(nameof(parameters))).Select(FormatParameter));

    private static string FormatParameter(object? parameter) => parameter switch
    {
        null => "null",
        string text => text,
        bool flag => flag ? "true" : "false",
        float single => single.ToString("G9", CultureInfo.InvariantCulture),
        double number => number.ToString("G17", CultureInfo.InvariantCulture),
        DateTime time => time.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture),
        DateTimeOffset time => time.ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture),
        Guid id => id.ToString("D"),
        IFormattable formattable when IsInteger(parameter) || parameter is decimal => formattable.ToString(null, CultureInfo.InvariantCulture),
        System.Collections.IEnumerable items => "[" + string.Join(",", items.Cast<object?>().Select(FormatParameter)) + "]",
        _ => $"{parameter.GetType().Name}:{parameter}",
    };

    private static bool IsInteger(object value) =>
        value is byte or sbyte or short or ushort or int or uint or long or ulong;
}
