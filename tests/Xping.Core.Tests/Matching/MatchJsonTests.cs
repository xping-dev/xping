// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using Xping.Core.Matching;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Matching.MatchingSamples;

namespace Xping.Core.Tests.Matching;

/// <summary><c>pairs.json</c> (Spec 027 §7.2).</summary>
public sealed class MatchJsonTests
{
    private static string Write(TestMatch match, IReadOnlyList<TestChange>? changes = null)
    {
        using MemoryStream stream = new();
        MatchJson.Write(match, changes ?? match.Changes, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact]
    public void NoneIsWrittenExplicitly()
    {
        string json = Write(new TestMatch([], [], []));

        Assert.Equal("{\n  \"pairsVersion\": 1,\n  \"changes\": [],\n  \"candidates\": [],\n  \"diagnostics\": []\n}\n", json);
    }

    [Fact]
    public void ABodyPairIsWrittenWithItsScoreAndCandidate()
    {
        TestMatch match = Run(F("tests/CartTests.cs", [T("AddCounts", W("w", 1, 23))], [T("AddCountsOne", W("w", 1, 23))]));

        string json = Write(match);

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement change = Assert.Single(document.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal(
            ["kind", "isPrimary", "old", "new", "pairedBy", "score", "ambiguousWith"],
            change.EnumerateObject().Select(p => p.Name));
        Assert.Equal("renamed", change.GetProperty("kind").GetString());
        Assert.Equal("body", change.GetProperty("pairedBy").GetString());
        Assert.Equal("AddCounts", change.GetProperty("old").GetProperty("name").GetString());
        Assert.Equal(["line", "column", "endLine", "endColumn"], change.GetProperty("new").GetProperty("span").EnumerateObject().Select(p => p.Name));
        Assert.Contains("\"score\": 1.0,", json, StringComparison.Ordinal);

        JsonElement candidate = Assert.Single(document.RootElement.GetProperty("candidates").EnumerateArray());
        Assert.Equal(["old", "new", "measure", "score", "runnerUp", "outcome"], candidate.EnumerateObject().Select(p => p.Name));
        Assert.Equal("dice", candidate.GetProperty("measure").GetString());
        Assert.Equal("paired", candidate.GetProperty("outcome").GetString());
        Assert.Contains("\"runnerUp\": 0.0,", json, StringComparison.Ordinal);
        Assert.DoesNotContain("null", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownClassUnderTestFlagLeavesChangedOut()
    {
        TestMatch match = Run(F("tests/CartTests.cs", null, [T("AddCounts", W("w", 1, 23))]));
        TestChange added = Assert.Single(match.Changes);

        string unknown = Write(match, [added with { ClassUnderTest = new ClassUnderTestChange("Acme.Cart", null, []) }]);
        string changed = Write(match, [added with { ClassUnderTest = new ClassUnderTestChange("Acme.Cart", true, ["src/Cart.cs"]) }]);

        Assert.Contains("\"classUnderTest\": {\n        \"type\": \"Acme.Cart\",\n        \"paths\": []\n      }", unknown, StringComparison.Ordinal);
        Assert.Contains("\"changed\": true,", changed, StringComparison.Ordinal);
        Assert.Contains("\"src/Cart.cs\"", changed, StringComparison.Ordinal);
        Assert.Contains("\"kind\": \"added\",\n      \"isPrimary\": true,\n      \"new\"", unknown, StringComparison.Ordinal);
    }
}
