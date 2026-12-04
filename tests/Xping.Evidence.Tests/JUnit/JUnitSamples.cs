// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Evidence.JUnit;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Testing;

namespace Xping.Evidence.Tests.JUnit;

/// <summary>
/// The JUnit fixtures (Spec 020 §13) and the fixed context their expected sessions were imported
/// with.
/// </summary>
internal static class JUnitSamples
{
    public const string RepositoryRoot = "/home/runner/work/acme/acme";

    public static string Directory { get; } = RepositoryPaths.Combine("samples", "results", "junit");

    public static JUnitImporter Importer { get; } = new("0.0.0-test");

    /// <summary>Every report that gives a session, as a path relative to <see cref="Directory"/>.</summary>
    public static IEnumerable<string> Reports() =>
        System.IO.Directory.EnumerateFiles(Directory, "*.xml", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Directory, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith("invalid/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    /// <summary>Every file of <c>invalid/</c>.</summary>
    public static IEnumerable<string> Invalid() =>
        System.IO.Directory.EnumerateFiles(Path.Combine(Directory, "invalid"), "*.xml")
            .Select(f => "invalid/" + Path.GetFileName(f))
            .Order(StringComparer.Ordinal);

    public static string PathOf(string report) => Path.Combine(Directory, report);

    /// <summary>The expected session's path for a report.</summary>
    public static string ExpectedOf(string report) => PathOf(report[..^".xml".Length] + ".session.json");

    /// <summary>
    /// The fixed context (§13): no run, linux-x64/test, the repository root under
    /// <c>/home/runner/work/acme/acme</c>, and the report's fingerprints if it has any.
    /// </summary>
    public static ImportContext Context(string? report = null, string? repositoryRoot = RepositoryRoot) =>
        new(
            Run: null,
            // A stored key is opaque and never rebuilt (Spec 024 §6): the golden sessions' ids were
            // derived over this one, so it stays fixed rather than following the key format.
            new SessionEnvironment
            {
                Key = "linux-x64/test",
                KeySource = EnvironmentKeySource.Auto,
                RunnerClass = new RunnerClass { Os = RunnerOs.Linux, Arch = RunnerArch.X64 },
                Job = new JobIdentity { Name = "test" },
            },
            repositoryRoot,
            TimeProvider.System,
            report is null ? null : Fingerprints(report));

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
        string path = PathOf(report[..^".xml".Length] + ".fingerprints.json");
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
