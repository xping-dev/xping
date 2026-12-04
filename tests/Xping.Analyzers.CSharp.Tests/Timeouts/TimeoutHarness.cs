// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Nodes;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Analyzers.CSharp.Timeouts;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Timeouts;

/// <summary>Runs the timeout extractor over source text, as the facts analyzer does (Spec 014 §3).</summary>
internal static class TimeoutHarness
{
    /// <summary>Every test of the source with its timeouts and matched rows, in source order.</summary>
    /// <param name="source">A C# file.</param>
    /// <param name="patterns">The table; the embedded one when null.</param>
    /// <returns>The tests by declaring name.</returns>
    public static IReadOnlyList<(string Name, ExtractedTimeouts Extracted)> Extract(string source, TimeoutPatterns? patterns = null)
    {
        FileDiscovery discovery = CSharpTestDiscovery.Discover("Tests.cs", source, TestContext.Current.CancellationToken);
        Assert.True(discovery.Parsed, "The source doesn't parse.");

        ClassResolver resolver = new(discovery.Classes, nearOnly: true);
        Dictionary<Microsoft.CodeAnalysis.SyntaxTree, (AssertionExtractor Assertions, TimeoutExtractor Timeouts)> extractors = [];
        List<(string, ExtractedTimeouts)> tests = [];
        foreach (DiscoveredTest test in discovery.Tests)
        {
            Microsoft.CodeAnalysis.SyntaxTree tree = test.Declaration.SyntaxTree;
            if (!extractors.TryGetValue(tree, out (AssertionExtractor Assertions, TimeoutExtractor Timeouts) pair))
            {
                AssertionFile file = new(tree, discovery.Classes, resolver);
                extractors[tree] = pair = (new AssertionExtractor(file, AssertionTables.All), new TimeoutExtractor(file, patterns ?? TimeoutPatterns.Default));
            }

            ExtractedAssertions assertions = pair.Assertions.Extract(test.Declaration, test.Framework);
            tests.Add((test.DeclaringName, pair.Timeouts.Extract(test.Declaration, test.Framework, assertions)));
        }

        return tests;
    }

    /// <summary>The one test's timeouts.</summary>
    /// <param name="source">A C# file with one test.</param>
    /// <returns>The facts.</returns>
    public static IReadOnlyList<TimeoutFact> Single(string source) => Assert.Single(Extract(source)).Extracted.Timeouts;

    /// <summary>The one timeout of the one test.</summary>
    /// <param name="source">A C# file with one test that sets one limit.</param>
    /// <returns>The fact.</returns>
    public static TimeoutFact One(string source) => Assert.Single(Single(source));

    /// <summary>An xUnit test class around a body.</summary>
    /// <param name="body">The test body's statements.</param>
    /// <param name="members">Other members of the class.</param>
    /// <param name="attribute">The test attribute.</param>
    /// <returns>The source.</returns>
    public static string XUnit(string body, string members = "", string attribute = "Fact") => $$"""
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Xunit;

        namespace Acme.Tests;

        public class SyncTests
        {
            [{{attribute}}]
            public async Task Syncs()
            {
                {{body}}
            }

            {{members}}
        }
        """;

    /// <summary>The JSON form of each test's timeouts (§12.1): Spec 003's JSON form, in canonical order.</summary>
    /// <param name="tests">The tests.</param>
    /// <returns>An array of <c>{ name, timeouts }</c>.</returns>
    public static JsonArray Json(IEnumerable<(string Name, ExtractedTimeouts Extracted)> tests)
    {
        JsonArray array = [];
        foreach ((string name, ExtractedTimeouts extracted) in tests)
        {
            ChangeSetFacts wrapper = new()
            {
                Files =
                [
                    new FileFacts
                    {
                        Path = "x.cs",
                        Status = FileChangeStatus.Added,
                        Language = "csharp",
                        New = new FactsSide
                        {
                            Analysis = SideAnalysis.Analyzed,
                            Tests = [new TestFacts { Name = name, Span = new Span { Line = 1, Column = 1, EndLine = 1, EndColumn = 1 }, Timeouts = extracted.Timeouts }],
                        },
                    },
                ],
            };

            JsonObject test = (JsonObject)JsonNode.Parse(FactsJson.Write(wrapper))!["files"]![0]!["new"]!["tests"]![0]!;
            JsonObject entry = new() { ["name"] = name };
            if (test["timeouts"] is { } timeouts)
                entry["timeouts"] = timeouts.DeepClone();
            array.Add(entry);
        }

        return array;
    }
}
