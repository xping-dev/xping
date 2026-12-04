// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Analyzers.CSharp.Skips;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Skips;

/// <summary>Runs the skip extractor over source text, as the facts analyzer does (Spec 015 §3).</summary>
internal static class SkipHarness
{
    /// <summary>Every test of the source with its skip and matched rows, in source order.</summary>
    /// <param name="source">A C# file.</param>
    /// <param name="patterns">The table; the embedded one when null.</param>
    /// <returns>The tests by declaring name.</returns>
    public static IReadOnlyList<(string Name, ExtractedSkip Extracted)> Extract(string source, SkipPatterns? patterns = null)
    {
        FileDiscovery discovery = CSharpTestDiscovery.Discover("Tests.cs", source, TestContext.Current.CancellationToken);
        Assert.True(discovery.Parsed, "The source doesn't parse.");

        ClassResolver resolver = new(discovery.Classes, nearOnly: true);
        Dictionary<SyntaxTree, (AssertionExtractor Assertions, SkipExtractor Skips)> extractors = [];
        List<(string, ExtractedSkip)> tests = [];
        foreach (DiscoveredTest test in discovery.Tests)
        {
            SyntaxTree tree = test.Declaration.SyntaxTree;
            if (!extractors.TryGetValue(tree, out (AssertionExtractor Assertions, SkipExtractor Skips) pair))
            {
                AssertionFile file = new(tree, discovery.Classes, resolver);
                extractors[tree] = pair = (new AssertionExtractor(file, AssertionTables.All), new SkipExtractor(file, patterns ?? SkipPatterns.Default));
            }

            // Spec 015 §9: the helpers Spec 013 followed are the ones whose skips are read.
            ExtractedAssertions assertions = pair.Assertions.Extract(test.Declaration, test.Framework);
            tests.Add((test.DeclaringName, pair.Skips.Extract(test.Declaration, test.Framework, assertions)));
        }

        return tests;
    }

    /// <summary>The skip of the one test, or null.</summary>
    /// <param name="source">A C# file with one test.</param>
    /// <returns>The fact.</returns>
    public static SkipFact? Single(string source) => Assert.Single(Extract(source)).Extracted.Skip;

    /// <summary>The skip of the one test, which must have one.</summary>
    /// <param name="source">A C# file with one test.</param>
    /// <returns>The fact.</returns>
    public static SkipFact One(string source) => Single(source) ?? throw new InvalidOperationException("The test has no skip.");

    /// <summary>An xUnit test class around a test.</summary>
    /// <param name="body">The test body's statements.</param>
    /// <param name="attribute">The test attribute list's content.</param>
    /// <param name="members">Other members of the class.</param>
    /// <returns>The source.</returns>
    public static string XUnit(string body, string attribute = "Fact", string members = "") => $$"""
        using System;
        using Xunit;

        namespace Acme.Tests;

        public class SyncTests
        {
            [{{attribute}}]
            public void Syncs(int value = 0)
            {
                {{body}}
            }

            {{members}}
        }
        """;

    /// <summary>An NUnit test class around a test.</summary>
    /// <param name="body">The test body's statements.</param>
    /// <param name="attribute">The test attribute list's content.</param>
    /// <param name="classAttribute">The class's attribute list, if any.</param>
    /// <param name="members">Other members of the class.</param>
    /// <returns>The source.</returns>
    public static string NUnit(string body, string attribute = "Test", string classAttribute = "", string members = "") => $$"""
        using System;
        using NUnit.Framework;

        namespace Acme.Tests;

        {{classAttribute}}
        public class SyncTests
        {
            [{{attribute}}]
            public void Syncs()
            {
                {{body}}
            }

            {{members}}
        }
        """;

    /// <summary>The JSON form of each test's skip (§13): Spec 003's JSON form, in canonical order.</summary>
    /// <param name="tests">The tests.</param>
    /// <returns>An array of <c>{ name, skip }</c>.</returns>
    public static JsonArray Json(IEnumerable<(string Name, ExtractedSkip Extracted)> tests)
    {
        JsonArray array = [];
        foreach ((string name, ExtractedSkip extracted) in tests)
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
                            Tests = [new TestFacts { Name = name, Span = new Span { Line = 1, Column = 1, EndLine = 1, EndColumn = 1 }, Skip = extracted.Skip }],
                        },
                    },
                ],
            };

            JsonObject test = (JsonObject)JsonNode.Parse(FactsJson.Write(wrapper))!["files"]![0]!["new"]!["tests"]![0]!;
            JsonObject entry = new() { ["name"] = name };
            if (test["skip"] is { } skip)
                entry["skip"] = skip.DeepClone();
            array.Add(entry);
        }

        return array;
    }
}
