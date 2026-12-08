// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Rules.Fingerprints;

/// <summary>
/// A fingerprint search over uses given directly (Spec 033 §10.2). Records the values asked, and
/// throws <see cref="FingerprintTooCommonException"/> for the values it is told are too common.
/// </summary>
internal sealed class InMemoryFingerprintSearch : IFingerprintSearch
{
    private readonly Dictionary<string, List<FingerprintUse>> _uses = new(StringComparer.Ordinal);
    private readonly HashSet<string> _tooCommon = new(StringComparer.Ordinal);
    private readonly List<string> _asked = [];

    /// <summary>The values asked, in call order, repeats included.</summary>
    public IReadOnlyList<string> Asked => _asked;

    /// <summary>
    /// The search a fixture's head would give (§10.1): every live head test with a fingerprint is a
    /// resolved use of it.
    /// </summary>
    public static InMemoryFingerprintSearch FromHead(ChangeSetFacts facts)
    {
        InMemoryFingerprintSearch search = new();
        foreach (FileFacts file in facts.Files)
        {
            foreach (TestFacts test in file.New?.Tests ?? [])
            {
                if (test.Disabled is null && test.Fingerprint is { } fingerprint)
                    search.Add(fingerprint, new FingerprintUse(file.Path, test.Name, test.Span, Resolved: true));
            }
        }

        return search;
    }

    /// <summary>Adds a use of a value.</summary>
    public InMemoryFingerprintSearch Add(string fingerprint, FingerprintUse use)
    {
        if (!_uses.TryGetValue(fingerprint, out List<FingerprintUse>? uses))
            _uses[fingerprint] = uses = [];
        uses.Add(use);
        return this;
    }

    /// <summary>Adds a use of a value by path, name and line.</summary>
    public InMemoryFingerprintSearch Add(string fingerprint, string path, string name, int line, bool resolved = true) =>
        Add(fingerprint, new FingerprintUse(path, name, new Span { Line = line, Column = 5, EndLine = line + 5, EndColumn = 6 }, resolved));

    /// <summary>Makes a value too common to look up.</summary>
    public InMemoryFingerprintSearch TooCommon(string fingerprint)
    {
        _tooCommon.Add(fingerprint);
        return this;
    }

    /// <inheritdoc />
    public IReadOnlyList<FingerprintUse> Find(string fingerprint, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        _asked.Add(fingerprint);
        if (_tooCommon.Contains(fingerprint))
            throw new FingerprintTooCommonException(fingerprint, 1_001);

        return _uses.TryGetValue(fingerprint, out List<FingerprintUse>? uses)
            ?
            [
                .. uses
                    .OrderBy(u => u.Path, StringComparer.Ordinal)
                    .ThenBy(u => u.Span.Line)
                    .ThenBy(u => u.Span.Column)
                    .ThenBy(u => u.TestName, StringComparer.Ordinal),
            ]
            : [];
    }
}
