// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Evidence.Trx;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xping.Testing;

namespace Xping.Evidence.Tests.Trx;

/// <summary>The TRX fixtures (Spec 021 §13), imported with Spec 020 §13's fixed context.</summary>
internal static class TrxSamples
{
    public static string Directory { get; } = RepositoryPaths.Combine("samples", "results", "trx");

    public static TrxImporter Importer { get; } = new("0.0.0-test");

    /// <summary>Every report that gives a session, as a path relative to <see cref="Directory"/>.</summary>
    public static IEnumerable<string> Reports() =>
        System.IO.Directory.EnumerateFiles(Directory, "*.trx", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Directory, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith("invalid/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    /// <summary>Every file of <c>invalid/</c>.</summary>
    public static IEnumerable<string> Invalid() =>
        System.IO.Directory.EnumerateFiles(Path.Combine(Directory, "invalid"), "*.trx")
            .Select(f => "invalid/" + Path.GetFileName(f))
            .Order(StringComparer.Ordinal);

    /// <summary>The VSTest captures that have the JUnit report of the same run beside them.</summary>
    public static IEnumerable<string> WithJUnit() =>
        Reports().Where(r => r.StartsWith("vstest-", StringComparison.Ordinal) && File.Exists(PathOf(JUnitOf(r))));

    public static string PathOf(string report) => Path.Combine(Directory, report);

    public static string ExpectedOf(string report) => PathOf(report[..^".trx".Length] + ".session.json");

    public static string JUnitOf(string report) => report[..^".trx".Length] + ".junit.xml";

    /// <summary>Spec 020 §13's fixed context, with the report's fingerprints if it has any.</summary>
    public static ImportContext Context(string? report = null) =>
        JUnit.JUnitSamples.Context() with { Fingerprints = report is null ? null : Fingerprints(report) };

    public static Task<ImportResult> ImportAsync(string report) =>
        Importer.ImportAsync(PathOf(report), Context(report), CancellationToken.None);

    public static async Task<TestSession> SessionAsync(string report)
    {
        ImportResult result = await ImportAsync(report);
        return Assert.Single(result.Sessions);
    }

    /// <summary>The executions whose display name is the one given.</summary>
    public static IReadOnlyList<TestExecution> Named(TestSession session, string displayName) =>
        [.. session.Executions.Where(e => e.Identity.DisplayName == displayName)];

    private static FingerprintLookup? Fingerprints(string report)
    {
        string path = PathOf(report[..^".trx".Length] + ".fingerprints.json");
        if (!File.Exists(path))
            return null;

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        return FingerprintLookup.From(
        [
            .. document.RootElement.EnumerateArray().Select(e => (
                e.GetProperty("runName").GetString()!,
                new FingerprintEntry(
                    e.GetProperty("fingerprint").GetString()!,
                    e.GetProperty("declaringFullyQualifiedName").GetString()!,
                    e.GetProperty("isParameterized").GetBoolean()))),
        ]);
    }
}
