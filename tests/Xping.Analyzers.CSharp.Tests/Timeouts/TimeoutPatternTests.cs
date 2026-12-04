// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp.Timeouts;

namespace Xping.Analyzers.CSharp.Tests.Timeouts;

/// <summary>The pattern table's loader and its validation (Spec 014 §4.4).</summary>
public sealed class TimeoutPatternTests
{
    private const string Cts = """
        { "id": "bcl:CancellationTokenSource", "source": "cancellationToken", "kind": "creation", "member": "CancellationTokenSource",
          "params": [{ "names": ["millisecondsDelay", "delay"], "role": "limit" }, { "names": ["timeProvider"], "role": "ignored", "optional": true }],
          "infinite": "minusOne" }
        """;

    [Fact]
    public void ThePatternTableLoadsAndValidates()
    {
        TimeoutPatterns patterns = TimeoutPatterns.Default;

        Assert.Equal(patterns.Rows.Count, patterns.Rows.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count());
        TimeoutRow cts = Assert.Single(patterns.Of(PatternKind.Creation, "CancellationTokenSource"));
        Assert.Equal("cancellationToken", cts.Source);
        Assert.Equal(LimitValues.MinusOne, cts.Infinite);
        TimeoutRow mstest = Assert.Single(patterns.Of(PatternKind.Attribute, "Timeout"), r => r.Framework == "mstest");
        Assert.Equal(LimitValues.MaxInt, mstest.Infinite);
        Assert.Equal(LimitValues.NonPositive, mstest.UnresolvedAt);
        Assert.Contains("Monitor", Assert.Single(patterns.Of(PatternKind.InstanceCall, "Wait")).ExcludeReceivers);

        // The example table in §4.1 is a valid table too.
        TimeoutPatterns example = TimeoutPatterns.Parse(Table(
            """{ "id": "xunit:Timeout", "source": "frameworkAttribute", "kind": "testAttributeArgument", "framework": "xunit", "member": "Timeout", "infinite": "nonPositive" }""",
            """{ "id": "nunit:Timeout", "source": "frameworkAttribute", "kind": "attribute", "framework": "nunit", "member": "Timeout", "on": ["method", "class"], "params": [{ "names": ["timeout"], "role": "limit" }], "infinite": "nonPositive" }""",
            Cts,
            """
            { "id": "bcl:WaitAsync", "source": "waitAsync", "kind": "instanceCall", "member": "WaitAsync",
              "params": [{ "names": ["millisecondsTimeout", "timeout"], "role": "limit", "ifUnknown": "token" },
                         { "names": ["timeProvider", "cancellationToken"], "role": "ignored", "optional": true },
                         { "names": ["cancellationToken"], "role": "ignored", "optional": true }],
              "infinite": "minusOne" }
            """));
        Assert.Equal(4, example.Rows.Count);
    }

    [Theory]
    [InlineData("an unknown field", """{ "id": "a", "source": "s", "kind": "creation", "member": "T", "params": [{ "names": ["x"], "role": "limit" }], "colour": "red" }""")]
    [InlineData("an unknown parameter field", """{ "id": "a", "source": "s", "kind": "creation", "member": "T", "params": [{ "names": ["x"], "role": "limit", "unit": "ms" }] }""")]
    [InlineData("an unknown kind", """{ "id": "a", "source": "s", "kind": "property", "member": "T", "params": [{ "names": ["x"], "role": "limit" }] }""")]
    [InlineData("an unknown role", """{ "id": "a", "source": "s", "kind": "creation", "member": "T", "params": [{ "names": ["x"], "role": "deadline" }] }""")]
    [InlineData("an unknown ifUnknown", """{ "id": "a", "source": "s", "kind": "creation", "member": "T", "params": [{ "names": ["x"], "role": "limit", "ifUnknown": "guess" }] }""")]
    [InlineData("an unknown infinite", """{ "id": "a", "source": "s", "kind": "creation", "member": "T", "params": [{ "names": ["x"], "role": "limit" }], "infinite": "zero" }""")]
    [InlineData("no limit parameter", """{ "id": "a", "source": "s", "kind": "creation", "member": "T", "params": [{ "names": ["x"], "role": "ignored" }] }""")]
    [InlineData("two limit parameters", """{ "id": "a", "source": "s", "kind": "creation", "member": "T", "params": [{ "names": ["x"], "role": "limit" }, { "names": ["y"], "role": "limit" }] }""")]
    [InlineData("a testAttributeArgument row with a parameter", """{ "id": "a", "source": "s", "kind": "testAttributeArgument", "framework": "xunit", "member": "Timeout", "params": [{ "names": ["x"], "role": "limit" }] }""")]
    [InlineData("an attribute row without a framework", """{ "id": "a", "source": "s", "kind": "attribute", "member": "Timeout", "params": [{ "names": ["x"], "role": "limit" }] }""")]
    [InlineData("a testAttributeArgument row without a framework", """{ "id": "a", "source": "s", "kind": "testAttributeArgument", "member": "Timeout" }""")]
    public void AnInvalidPatternTableIsRefused(string rule, string row)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => TimeoutPatterns.Parse(Table(row)));
        Assert.False(string.IsNullOrEmpty(error.Message), rule);
    }

    [Fact]
    public void TwoRowsWithOneIdAreRefused() =>
        Assert.Throws<InvalidDataException>(() => TimeoutPatterns.Parse(Table(Cts, Cts.Replace("\"creation\"", "\"instanceCall\"", StringComparison.Ordinal))));

    [Fact]
    public void TwoRowsThatBindTheSameArgumentCountAreRefused() =>
        Assert.Throws<InvalidDataException>(() => TimeoutPatterns.Parse(Table(
            Cts,
            """{ "id": "other", "source": "s", "kind": "creation", "member": "CancellationTokenSource", "params": [{ "names": ["x"], "role": "limit" }] }""")));

    [Fact]
    public void RowsThatBindDifferentArgumentCountsAreAccepted() =>
        Assert.Equal(2, TimeoutPatterns.Parse(Table(
            Cts,
            """{ "id": "three", "source": "s", "kind": "creation", "member": "CancellationTokenSource", "params": [{ "names": ["a"], "role": "ignored" }, { "names": ["b"], "role": "ignored" }, { "names": ["x"], "role": "limit" }] }""")).Rows.Count);

    private static string Table(params string[] rows) => "{ \"rows\": [" + string.Join(",", rows) + "] }";
}
