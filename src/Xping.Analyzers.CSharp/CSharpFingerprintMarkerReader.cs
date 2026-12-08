// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Xping.Analyzers.CSharp.Skips;
using Xping.Core.Facts;
using Xping.Session.Identity;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// The C# fingerprint marker reader (Spec 033 §4.2): <see cref="CSharpTestDiscovery"/> over one file,
/// each test with its facts name and span and every raw marker value.
/// </summary>
public sealed class CSharpFingerprintMarkerReader : IFingerprintMarkerReader
{
    /// <inheritdoc/>
    public IReadOnlyList<string> Languages { get; } = ["csharp"];

    /// <inheritdoc/>
    public IReadOnlyList<MarkedTest> Read(SourceFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);

        FileDiscovery discovery = CSharpTestDiscovery.Discover(file.Path, file.Text, cancellationToken);
        if (!discovery.Parsed)
            return [];

        // One map per tree: a test read from the second tree (§3.2) maps through it.
        Dictionary<SyntaxTree, DeclarationMap> maps = [];
        List<MarkedTest> tests = [];
        foreach (DiscoveredTest test in discovery.Tests)
        {
            SyntaxTree tree = test.Declaration.SyntaxTree;
            if (!maps.TryGetValue(tree, out DeclarationMap? map))
                maps[tree] = map = DeclarationMap.Of(tree);

            tests.Add(new MarkedTest(
                test.DeclaringName,
                CSharpTestAnalyzer.DeclarationSpan(test.Declaration, test.AttachedComments, map),
                test.Fingerprint,
                [.. test.Markers
                    .Select(Fingerprints.Normalize)
                    .OfType<string>()
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)]));
        }

        return tests;
    }
}
