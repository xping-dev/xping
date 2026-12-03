// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Assertions;

/// <summary>Runs the assertion extractor over source text, as the facts analyzer does (Spec 013 §3).</summary>
internal static class AssertionHarness
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Every test of the source with its assertions, helper calls and used rows, in source order.</summary>
    /// <param name="source">A C# file.</param>
    /// <returns>The tests by declaring name.</returns>
    public static IReadOnlyList<(string Name, ExtractedAssertions Extracted)> Extract(string source)
    {
        FileDiscovery discovery = CSharpTestDiscovery.Discover("Tests.cs", source, TestContext.Current.CancellationToken);
        Assert.True(discovery.Parsed, "The source doesn't parse.");

        ClassResolver resolver = new(discovery.Classes, nearOnly: true);
        Dictionary<Microsoft.CodeAnalysis.SyntaxTree, AssertionExtractor> extractors = [];
        List<(string, ExtractedAssertions)> tests = [];
        foreach (DiscoveredTest test in discovery.Tests)
        {
            Microsoft.CodeAnalysis.SyntaxTree tree = test.Declaration.SyntaxTree;
            if (!extractors.TryGetValue(tree, out AssertionExtractor? extractor))
                extractors[tree] = extractor = new AssertionExtractor(new AssertionFile(tree, discovery.Classes, resolver), AssertionTables.All);
            tests.Add((test.DeclaringName, extractor.Extract(test.Declaration, test.Framework)));
        }

        return tests;
    }

    /// <summary>The one test's facts.</summary>
    /// <param name="source">A C# file with one test.</param>
    /// <returns>The facts.</returns>
    public static ExtractedAssertions Single(string source) => Assert.Single(Extract(source)).Extracted;

    /// <summary>An xUnit test class around a body.</summary>
    /// <param name="body">The test body's statements.</param>
    /// <param name="members">Other members of the class.</param>
    /// <param name="usings">Extra using directives.</param>
    /// <returns>The source.</returns>
    public static string XUnit(string body, string members = "", string usings = "") => $$"""
        using System;
        using System.Linq;
        using Xunit;
        {{usings}}

        namespace Acme.Tests;

        public class CartTests
        {
            [Fact]
            public async Task Checks()
            {
                {{body}}
            }

            {{members}}
        }
        """;

    /// <summary>An NUnit test class around a body.</summary>
    /// <param name="body">The test body's statements.</param>
    /// <param name="members">Other members of the class.</param>
    /// <returns>The source.</returns>
    public static string NUnit(string body, string members = "") => $$"""
        using System;
        using NUnit.Framework;
        using NUnit.Framework.Legacy;

        namespace Acme.Tests;

        public class CartTests
        {
            [Test]
            public async Task Checks()
            {
                {{body}}
            }

            {{members}}
        }
        """;

    /// <summary>An MSTest test class around a body.</summary>
    /// <param name="body">The test body's statements.</param>
    /// <param name="attributes">Attributes on the test besides <c>[TestMethod]</c>.</param>
    /// <returns>The source.</returns>
    public static string MSTest(string body, string attributes = "") => $$"""
        using System;
        using Microsoft.VisualStudio.TestTools.UnitTesting;

        namespace Acme.Tests;

        [TestClass]
        public class CartTests
        {
            [TestMethod]
            {{attributes}}
            public async Task Checks()
            {
                {{body}}
            }
        }
        """;

    /// <summary>
    /// The JSON form of each test's assertions and helper calls (Spec 013 §14.1): the fields as
    /// Spec 003's JSON form writes them, in canonical order.
    /// </summary>
    /// <param name="tests">The tests.</param>
    /// <returns>An array of <c>{ name, assertions, helperCalls }</c>.</returns>
    public static JsonArray Json(IEnumerable<(string Name, ExtractedAssertions Extracted)> tests)
    {
        JsonArray array = [];
        foreach ((string name, ExtractedAssertions extracted) in tests)
        {
            TestFacts facts = new()
            {
                Name = name,
                Span = new Span { Line = 1, Column = 1, EndLine = 1, EndColumn = 1 },
                Assertions = extracted.Assertions,
                HelperCalls = extracted.HelperCalls,
            };
            ChangeSetFacts wrapper = new()
            {
                Files =
                [
                    new FileFacts
                    {
                        Path = "x.cs",
                        Status = FileChangeStatus.Added,
                        Language = "csharp",
                        New = new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = [facts] },
                    },
                ],
            };

            JsonObject test = (JsonObject)JsonNode.Parse(FactsJson.Write(wrapper))!["files"]![0]!["new"]!["tests"]![0]!;
            JsonObject entry = new() { ["name"] = name };
            foreach (string field in new[] { "assertions", "helperCalls" })
            {
                if (test[field] is { } value)
                    entry[field] = value.DeepClone();
            }

            array.Add(entry);
        }

        return array;
    }

    /// <summary>One fact as indented JSON, for messages.</summary>
    /// <param name="fact">The fact.</param>
    /// <returns>The JSON.</returns>
    public static string Show(AssertionFact fact) => Json([("t", new ExtractedAssertions([fact], [], new HashSet<string>()))])[0]!["assertions"]![0]!.ToJsonString(Indented);
}
