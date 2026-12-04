// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;

namespace Xping.Core.Facts;

/// <summary>Puts facts in the §2 order, so the same facts always write the same bytes.</summary>
internal static class FactsCanonicalForm
{
    public static ChangeSetFacts Of(ChangeSetFacts facts) => facts with
    {
        Files = [.. facts.Files.OrderBy(f => f.Path, StringComparer.Ordinal).Select(File)],
        Diagnostics = Sorted(facts.Diagnostics),
    };

    private static FileFacts File(FileFacts file) => file with
    {
        Old = Side(file, file.Old, "old"),
        New = Side(file, file.New, "new"),

        // The file is the entry's own path, so the JSON form doesn't repeat it.
        Diagnostics = Sorted(file.Diagnostics.Select(d => d with { File = null })),
    };

    private static FactsSide? Side(FileFacts file, FactsSide? side, string name)
    {
        if (side is null)
            return null;

        if (side.Analysis == SideAnalysis.NotAnalyzed && side.Tests.Count > 0)
        {
            throw new ArgumentException(
                $"The {name} side of {file.Path} wasn't analyzed but has tests; its tests are unknown.",
                nameof(file));
        }

        return side with
        {
            // Span end breaks the tie of one method written in both branches of an #if (Spec 012 §8.4).
            Tests =
            [
                .. side.Tests
                    .OrderBy(t => t.Span.Line)
                    .ThenBy(t => t.Name, StringComparer.Ordinal)
                    .ThenBy(t => t.Span.EndLine)
                    .ThenBy(t => t.Span.EndColumn)
                    .Select(Test),
            ],
        };
    }

    internal static TestFacts Test(TestFacts test) => test with
    {
        ConcreteClasses = [.. test.ConcreteClasses.Order(StringComparer.Ordinal)],
        Assertions = [.. BySpan(test.Assertions, a => a.Span).Select(Assertion)],
        HelperCalls = [.. BySpan(test.HelperCalls, h => h.Span)],
        Timeouts = [.. BySpan(test.Timeouts, t => t.Span)],
        Mocks = [.. BySpan(test.Mocks, m => m.Span).Select(m => m with { Setups = [.. BySpan(m.Setups, s => s.Span)] })],
        Constructions = [.. BySpan(test.Constructions, c => c.Span)],
        ClassUnderTest = test.ClassUnderTest is { } guess
            ? guess with { From = [.. guess.From.Distinct().Order()] }
            : null,
        Suppressions =
        [
            .. BySpan(test.Suppressions, s => s.Span).Select(s => s with { Rules = [.. s.Rules.Order(StringComparer.Ordinal)] }),
        ],
    };

    private static AssertionFact Assertion(AssertionFact assertion) => assertion with
    {
        Parameters = [.. assertion.Parameters.OrderBy(p => p.Role).ThenBy(p => p.Value)],
        Site = assertion.Site is { IsEmpty: false } site ? site : null,
    };

    private static IEnumerable<T> BySpan<T>(IEnumerable<T> items, Func<T, Span> span) =>
        items.Order(Comparer<T>.Create((a, b) => Span.Compare(span(a), span(b))));

    private static List<Diagnostic> Sorted(IEnumerable<Diagnostic> diagnostics) =>
    [
        .. diagnostics
            .OrderBy(d => d.Code, StringComparer.Ordinal)
            .ThenBy(d => d.Line ?? 0)
            .ThenBy(d => d.Message, StringComparer.Ordinal)
            .ThenBy(d => d.File, StringComparer.Ordinal),
    ];
}
