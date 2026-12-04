// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Analyzers.CSharp.Mocks;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Mocks;

/// <summary>Runs the mock extractor over source text, as the facts analyzer does (Spec 016 §3).</summary>
internal static class MockHarness
{
    /// <summary>Every test of the source with its mocks, constructions and matched rows, in source order.</summary>
    /// <param name="source">A C# file.</param>
    /// <param name="patterns">The table; the embedded one when null.</param>
    /// <returns>The tests by declaring name.</returns>
    public static IReadOnlyList<(string Name, ExtractedMocks Extracted)> Extract(string source, MockPatterns? patterns = null) =>
        [.. ExtractWithAssertions(source, patterns).Select(t => (t.Name, t.Mocks))];

    /// <summary>Every test of the source with its assertions and its mocks, in source order.</summary>
    /// <param name="source">A C# file.</param>
    /// <param name="patterns">The table; the embedded one when null.</param>
    /// <returns>The tests by declaring name.</returns>
    public static IReadOnlyList<(string Name, ExtractedAssertions Assertions, ExtractedMocks Mocks)> ExtractWithAssertions(
        string source,
        MockPatterns? patterns = null)
    {
        FileDiscovery discovery = CSharpTestDiscovery.Discover("Tests.cs", source, TestContext.Current.CancellationToken);
        Assert.True(discovery.Parsed, "The source doesn't parse.");

        ClassResolver resolver = new(discovery.Classes, nearOnly: true);
        Dictionary<SyntaxTree, (AssertionExtractor Assertions, MockExtractor Mocks)> extractors = [];
        List<(string, ExtractedAssertions, ExtractedMocks)> tests = [];
        foreach (DiscoveredTest test in discovery.Tests)
        {
            SyntaxTree tree = test.Declaration.SyntaxTree;
            if (!extractors.TryGetValue(tree, out (AssertionExtractor Assertions, MockExtractor Mocks) set))
            {
                AssertionFile file = new(tree, discovery.Classes, resolver);
                extractors[tree] = set = (new AssertionExtractor(file, AssertionTables.All), new MockExtractor(file, patterns ?? MockPatterns.Default));
            }

            ExtractedAssertions assertions = set.Assertions.Extract(test.Declaration, test.Framework);
            tests.Add((test.DeclaringName, assertions, set.Mocks.Extract(test.Declaration, assertions)));
        }

        return tests;
    }

    /// <summary>The facts of every test of the source, as the analyzer writes them, in source order.</summary>
    /// <param name="source">A C# file.</param>
    /// <returns>The tests.</returns>
    public static IReadOnlyList<TestFacts> Facts(string source)
    {
        FileFacts facts = new CSharpTestAnalyzer().Analyze(
            new SourceFilePair("Tests.cs", null, FileChangeStatus.Added, "csharp", null, source),
            TestContext.Current.CancellationToken);
        return facts.New!.Tests;
    }

    /// <summary>The facts of the one test.</summary>
    /// <param name="source">A C# file with one test.</param>
    /// <returns>The test's facts.</returns>
    public static TestFacts OneTest(string source) => Assert.Single(Facts(source));

    /// <summary>The value origin of the one test's one assertion.</summary>
    /// <param name="source">A C# file with one test and one assertion.</param>
    /// <returns>The origin; null when none is written.</returns>
    public static ValueOrigin? OneOrigin(string source) => Assert.Single(OneTest(source).Assertions).ValueOrigin;

    /// <summary>The mocks and constructions of the one test.</summary>
    /// <param name="source">A C# file with one test.</param>
    /// <returns>The extraction.</returns>
    public static ExtractedMocks Single(string source) => Assert.Single(Extract(source)).Extracted;

    /// <summary>The one mock of the one test.</summary>
    /// <param name="source">A C# file with one test.</param>
    /// <returns>The mock.</returns>
    public static MockFact OneMock(string source) => Assert.Single(Single(source).Mocks);

    /// <summary>An xUnit test class around a test.</summary>
    /// <param name="body">The test body's statements.</param>
    /// <param name="usings">Extra <c>using</c> directives.</param>
    /// <param name="members">Other members of the class.</param>
    /// <param name="parameters">The test's parameters.</param>
    /// <returns>The source.</returns>
    public static string XUnit(string body, string usings = "using Moq;", string members = "", string parameters = "") => $$"""
        using System;
        using Xunit;
        {{usings}}

        namespace Acme.Tests;

        public class FeeCalculatorTests
        {
            {{members}}

            [Fact]
            public void Calculates({{parameters}})
            {
                {{body}}
            }
        }
        """;
}
