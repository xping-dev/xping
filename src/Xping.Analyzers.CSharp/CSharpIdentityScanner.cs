// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Session.Identity;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// The C# identity scan (Spec 012 §9): every test file at once, so a test inherited across files
/// gets one entry per concrete class it runs on, with or without a fingerprint.
/// </summary>
public sealed class CSharpIdentityScanner : IIdentityScanner
{
    /// <inheritdoc/>
    public IReadOnlyList<string> Languages { get; } = ["csharp"];

    /// <inheritdoc/>
    public IdentityScan Scan(IReadOnlyList<SourceFile> files, CancellationToken cancellationToken) =>
        Scan(files, parallel: true, cancellationToken);

    /// <summary>Scans the files, in parallel or one at a time; the result is the same.</summary>
    /// <param name="files">The test files.</param>
    /// <param name="parallel">Whether to parse files in parallel (§9.5).</param>
    /// <param name="cancellationToken">Stops the scan.</param>
    /// <returns>The scan.</returns>
    internal static IdentityScan Scan(IReadOnlyList<SourceFile> files, bool parallel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);

        // Each tree is reduced to its class models and tests, then dropped (§9.5); the reduced
        // files are put back in path order, so the order of work never shows.
        ScannedFile[] scanned = new ScannedFile[files.Count];
        if (parallel)
        {
            ParallelOptions options = new()
            {
                MaxDegreeOfParallelism = Environment.ProcessorCount,
                CancellationToken = cancellationToken,
            };
            Parallel.For(0, files.Count, options, i => scanned[i] = Reduce(files[i], cancellationToken));
        }
        else
        {
            for (int i = 0; i < files.Count; i++)
                scanned[i] = Reduce(files[i], cancellationToken);
        }

        Array.Sort(scanned, (a, b) => string.CompareOrdinal(a.Path, b.Path) is var byPath and not 0
            ? byPath
            : string.CompareOrdinal(a.Text, b.Text));

        ClassResolver resolver = new(
            scanned.SelectMany(f => f.Classes),
            globalUsings: scanned.SelectMany(f => f.GlobalUsings),
            globalAliases: scanned.SelectMany(f => f.GlobalAliases));

        HashSet<IdentityScanEntry> entries = [];
        foreach (ScannedFile file in scanned)
        {
            foreach (ScannedTest test in file.Tests)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FingerprintEntry entry = new(test.Fingerprint, test.DeclaringName, test.Parameterized);
                foreach (string runsOn in resolver.RunsOn(test.DeclaringClass, test.MethodName, test.Framework))
                    entries.Add(new IdentityScanEntry(runsOn + "." + test.MethodName, entry));
            }
        }

        return new IdentityScan(
            [.. entries
                .OrderBy(e => e.RunName, StringComparer.Ordinal)
                .ThenBy(e => e.Entry.DeclaringFullyQualifiedName, StringComparer.Ordinal)
                .ThenBy(e => e.Entry.Fingerprint is not null)
                .ThenBy(e => e.Entry.Fingerprint, StringComparer.Ordinal)
                .ThenBy(e => e.Entry.IsParameterized)],
            files.Count,
            scanned.Sum(f => f.Tests.Count),
            [.. scanned.Where(f => !f.Parsed).Select(f => f.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
    }

    private static ScannedFile Reduce(SourceFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        FileDiscovery discovery = CSharpTestDiscovery.Discover(file.Path, file.Text, cancellationToken);
        return new ScannedFile(
            file.Path,
            file.Text,
            discovery.Parsed,
            discovery.Classes,
            discovery.GlobalUsings,
            discovery.GlobalAliases,
            [.. discovery.Tests.Select(t => new ScannedTest(
                t.DeclaringClass, t.MethodName, t.DeclaringName, t.Framework, t.Parameterized, t.Fingerprint))]);
    }

    // What the scan keeps of a file once its trees are gone. The text only orders two files with
    // the same path, which a caller shouldn't pass but which must not make the scan depend on order.
    private sealed record ScannedFile(
        string Path,
        string Text,
        bool Parsed,
        IReadOnlyList<ClassModel> Classes,
        IReadOnlyList<TypeName> GlobalUsings,
        IReadOnlyList<string> GlobalAliases,
        IReadOnlyList<ScannedTest> Tests);

    private sealed record ScannedTest(
        ClassModel DeclaringClass,
        string MethodName,
        string DeclaringName,
        string Framework,
        bool Parameterized,
        string? Fingerprint);
}
