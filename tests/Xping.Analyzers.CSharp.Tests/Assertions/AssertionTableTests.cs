// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp.Assertions;

namespace Xping.Analyzers.CSharp.Tests.Assertions;

public sealed class AssertionTableTests
{
    private const string Subject = """{ "name": "actual", "role": "subject" }""";
    private const string Expected = """{ "name": "expected", "role": "expected" }""";

    [Fact]
    public void EveryTableLoadsAndValidates()
    {
        IReadOnlyList<AssertionTable> tables = AssertionTables.All;

        Assert.Equal(AssertionTables.ResourceNames().Count, tables.Count);
        Assert.Equal(["fakeiteasy", "fluentassertions", "moq", "mstest", "nsubstitute", "nunit", "shouldly", "xunit"], tables.Select(t => t.Library));
        Assert.All(tables, t => Assert.NotEmpty(t.Rows));
        Assert.Contains("nunit:Assert.That(Is.EqualTo)", tables.Single(t => t.Library == "nunit").Constraints.Values.Select(r => r.MatcherId));
        Assert.Contains("ExpectedException", tables.Single(t => t.Library == "mstest").AttributeEntryPoints);
        Assert.Contains("Should", tables.Single(t => t.Library == "fluentassertions").ChainEntryPoints);
        Assert.Contains("Should", tables.Single(t => t.Library == "shouldly").PrefixEntryPoints);
        Assert.Contains("Should", tables.Single(t => t.Library == "shouldly").StaticEntryPoints);
        Assert.Contains("Verify", tables.Single(t => t.Library == "moq").VerificationEntryPoints);
        Assert.Contains("moq:Verify(Times.Exactly)", tables.Single(t => t.Library == "moq").Times.Values.Select(r => r.MatcherId));
        Assert.Contains("Received", tables.Single(t => t.Library == "nsubstitute").ReceivedEntryPoints);
        Assert.Contains("A.CallTo", tables.Single(t => t.Library == "fakeiteasy").CallToEntryPoints);
        Assert.Contains("fakeiteasy:MustHaveHappened(Times.OrMore)", tables.Single(t => t.Library == "fakeiteasy").Times.Values.Select(r => r.MatcherId));
    }

    [Fact]
    public void AValidTimesTableLoads()
    {
        AssertionTable table = AssertionTables.Parse(TimesTable("""{ "member": "Times.Exactly", "params": [{ "name": "n", "role": "exactCount" }], "level": "exact" }"""));

        AssertionRow row = Assert.Single(table.Times.Values);
        Assert.Equal("t:Check.Calls(Times.Exactly)", row.MatcherId);
        Assert.Equal(2, table.AllRows.Count());
    }

    [Theory]
    [InlineData("two times rows with one path", """{ "member": "Times.Once", "params": [], "level": "exact" }, { "member": "Times.Once", "params": [], "level": "bounded" }""")]
    [InlineData("a times row with a qualifier", """{ "member": "Times.Once", "qualifier": "q", "params": [], "level": "exact" }""")]
    [InlineData("a times row without a level", """{ "member": "Times.Once", "params": [] }""")]
    [InlineData("a trivial times row", """{ "member": "Times.Once", "params": [], "level": "trivial" }""")]
    [InlineData("a times row with a subject", """{ "member": "Times.Once", "params": [SUBJECT], "level": "exact" }""")]
    [InlineData("an optional times argument", """{ "member": "Times.Exactly", "params": [{ "name": "n", "role": "ignored", "optional": true }], "level": "exact" }""")]
    [InlineData("a times row that isn't an assertion", """{ "member": "Times.Once", "kind": "notAnAssertion", "params": [] }""")]
    [InlineData("a times row with an expected value", """{ "member": "Times.Once", "params": [], "expected": "1", "level": "exact" }""")]
    public void AnInvalidTimesTableIsRefused(string rule, string times)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => AssertionTables.Parse(TimesTable(times)));
        Assert.False(string.IsNullOrEmpty(error.Message), rule);
    }

    [Fact]
    public void ATimesTableNeedsAnOwner()
    {
        string json = Table("""{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT], "level": "exact" }""")
            .Replace("\"rows\"", "\"times\": [{ \"member\": \"Times.Once\", \"params\": [], \"level\": \"exact\" }], \"rows\"", StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => AssertionTables.Parse(json));
    }

    [Theory]
    [InlineData("a verification row without a receiver parameter", """{ "verification": "Verify" }""", """{ "member": "Verify", "params": [], "aspect": "calls", "level": "shape" }""")]
    [InlineData("a call-to link without a parameter for the call", """{ "callTo": "A.CallTo" }""", """{ "member": "MustHaveHappened", "params": [], "aspect": "calls", "level": "shape" }""")]
    [InlineData("a call-to entry point that isn't T.M", """{ "callTo": "CallTo" }""", """{ "member": "MustHaveHappened", "params": [SUBJECT], "aspect": "calls", "level": "shape" }""")]
    [InlineData("a row of no verification entry point", """{ "verification": "Verify" }""", """{ "member": "Expect", "params": [SUBJECT], "level": "exact" }""")]
    public void AnInvalidVerificationTableIsRefused(string rule, string entryPoint, string rows)
    {
        ArgumentNullException.ThrowIfNull(entryPoint);
        ArgumentNullException.ThrowIfNull(rows);
        string json = Table(rows).Replace("""{ "static": "Check" }""", entryPoint, StringComparison.Ordinal);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => AssertionTables.Parse(json));
        Assert.False(string.IsNullOrEmpty(error.Message), rule);
    }

    [Theory]
    [InlineData("a chain row without a receiver parameter", """{ "chain": "Should" }""", """{ "member": "Should().Be", "params": [], "level": "exact" }""")]
    [InlineData("a prefix row without a receiver parameter", """{ "prefix": "Should" }""", """{ "member": "ShouldBe", "params": [], "level": "exact" }""")]
    [InlineData("a row of no entry point", """{ "chain": "Should" }""", """{ "member": "Expect().Be", "params": [SUBJECT], "level": "exact" }""")]
    public void AnInvalidChainOrPrefixTableIsRefused(string rule, string entryPoint, string rows)
    {
        ArgumentNullException.ThrowIfNull(entryPoint);
        ArgumentNullException.ThrowIfNull(rows);
        string json = Table(rows).Replace("""{ "static": "Check" }""", entryPoint, StringComparison.Ordinal);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => AssertionTables.Parse(json));
        Assert.False(string.IsNullOrEmpty(error.Message), rule);
    }

    [Fact]
    public void MatcherIdsAreUniqueAcrossTables()
    {
        string[] ids = [.. AssertionTables.All.SelectMany(t => t.AllRows).Select(r => r.MatcherId)];
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());

        AssertionTable first = AssertionTables.Parse(Table("""{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT], "level": "exact" }"""));
        AssertionTable second = AssertionTables.Parse(Table("""{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT], "level": "exact" }""", library: "u"));
        AssertionTable clash = AssertionTables.Parse(Table("""{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT], "level": "exact" }"""));
        AssertionTables.ValidateAcross([first, second]);
        Assert.Throws<InvalidDataException>(() => AssertionTables.ValidateAcross([first, clash]));
    }

    [Fact]
    public void AValidTestTableLoads()
    {
        AssertionTable table = AssertionTables.Parse(Table("""{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT], "level": "exact" }"""));

        AssertionRow row = Assert.Single(table.Rows);
        Assert.Equal("t:Check.Equal", row.MatcherId);
        Assert.Contains("Check", table.StaticEntryPoints);
    }

    [Theory]
    [InlineData("unknown row field", """{ "member": "Check.Equal", "colour": "red", "params": [EXPECTED, SUBJECT], "level": "exact" }""")]
    [InlineData("unknown parameter field", """{ "member": "Check.Equal", "params": [EXPECTED, { "name": "actual", "role": "subject", "colour": "red" }], "level": "exact" }""")]
    [InlineData("unknown role", """{ "member": "Check.Equal", "params": [EXPECTED, { "name": "actual", "role": "victim" }], "level": "exact" }""")]
    [InlineData("unknown level", """{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT], "level": "loose" }""")]
    [InlineData("unknown argument class", """{ "member": "Check.Equal", "params": [EXPECTED, { "name": "actual", "role": "subject", "accepts": ["bignum"] }], "level": "exact" }""")]
    [InlineData("duplicate matcher ID", """{ "member": "Check.Equal", "qualifier": "q", "params": [EXPECTED, SUBJECT], "level": "exact" }, { "member": "Check.Equal", "qualifier": "q", "params": [SUBJECT], "level": "exact" }""")]
    [InlineData("two base rows", """{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT], "level": "exact" }, { "member": "Check.Equal", "params": [SUBJECT], "level": "exact" }""")]
    [InlineData("assertion without a level", """{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT] }""")]
    [InlineData("level on a condition row", """{ "member": "Check.True", "params": [{ "name": "condition", "role": "condition" }], "level": "exact" }""")]
    [InlineData("trivial level", """{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT], "level": "trivial" }""")]
    [InlineData("two subjects", """{ "member": "Check.Equal", "params": [SUBJECT, { "name": "other", "role": "subject" }], "level": "exact" }""")]
    [InlineData("subject and condition", """{ "member": "Check.True", "params": [SUBJECT, { "name": "condition", "role": "condition" }] }""")]
    [InlineData("container without a body", """{ "member": "Check.All", "kind": "container", "params": [{ "name": "items", "role": "ignored" }] }""")]
    [InlineData("perElement on an assertion", """{ "member": "Check.Equal", "perElement": true, "params": [EXPECTED, SUBJECT], "level": "exact" }""")]
    [InlineData("typeArgs expected with an expected parameter", """{ "member": "Check.IsType", "typeArgs": "expected", "params": [EXPECTED, SUBJECT], "level": "shape" }""")]
    [InlineData("lambdaCalls without a lambda parameter", """{ "member": "Check.Equal", "lambdaCalls": ["Excluding"], "params": [{ "name": "expected", "role": "expected", "accepts": ["other"] }, { "name": "actual", "role": "subject", "accepts": ["other"] }], "level": "exact" }""")]
    [InlineData("optional non-ignored parameter", """{ "member": "Check.Equal", "params": [EXPECTED, { "name": "actual", "role": "subject", "optional": true }], "level": "exact" }""")]
    [InlineData("strict on a non-bound", """{ "member": "Check.Equal", "params": [{ "name": "expected", "role": "expected", "strict": true }, SUBJECT], "level": "exact" }""")]
    [InlineData("empty accepts", """{ "member": "Check.Equal", "params": [EXPECTED, { "name": "actual", "role": "subject", "accepts": [] }], "level": "exact" }""")]
    [InlineData("duplicate parameter names", """{ "member": "Check.Equal", "params": [EXPECTED, { "name": "expected", "role": "subject" }], "level": "exact" }""")]
    [InlineData("implied non-numeric role", """{ "member": "Check.Positive", "params": [SUBJECT], "implied": [{ "role": "expected", "value": 0 }], "level": "bounded" }""")]
    [InlineData("implied without a value", """{ "member": "Check.Positive", "params": [SUBJECT], "implied": [{ "role": "lowerBound" }], "level": "bounded" }""")]
    [InlineData("implied strict on a non-bound", """{ "member": "Check.Once", "params": [SUBJECT], "implied": [{ "role": "exactCount", "value": 1, "strict": true }], "level": "exact" }""")]
    [InlineData("implied unknown field", """{ "member": "Check.Positive", "params": [SUBJECT], "implied": [{ "role": "lowerBound", "value": 0, "colour": "red" }], "level": "bounded" }""")]
    public void AnInvalidTableIsRefused(string rule, string rows)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => AssertionTables.Parse(Table(rows)));
        Assert.False(string.IsNullOrEmpty(error.Message), rule);
    }

    [Fact]
    public void AValidConstraintTableLoads()
    {
        AssertionTable table = AssertionTables.Parse(ConstraintTable("""{ "member": "Is.EqualTo", "params": [{ "name": "expected", "role": "expected" }], "level": "exact" }, { "member": "Is.True", "params": [] }"""));

        Assert.Equal(["t:Check.That(Is.EqualTo)", "t:Check.That(Is.True)"], table.Constraints.Values.Select(r => r.MatcherId).Order(StringComparer.Ordinal));
        Assert.Equal(3, table.AllRows.Count());
    }

    [Theory]
    [InlineData("two constraints with one path", """{ "member": "Is.Null", "params": [], "level": "exact" }, { "member": "Is.Null", "params": [], "level": "shape" }""")]
    [InlineData("a constraint with a qualifier", """{ "member": "Is.Null", "qualifier": "q", "params": [], "level": "exact" }""")]
    [InlineData("a constraint with a subject", """{ "member": "Is.EqualTo", "params": [SUBJECT], "level": "exact" }""")]
    [InlineData("a condition constraint with arguments", """{ "member": "Is.True", "params": [EXPECTED] }""")]
    [InlineData("an optional constraint argument", """{ "member": "Is.EqualTo", "params": [{ "name": "expected", "role": "ignored", "optional": true }], "level": "exact" }""")]
    [InlineData("a trivial constraint", """{ "member": "Is.Null", "params": [], "level": "trivial" }""")]
    [InlineData("a constraint that isn't an assertion", """{ "member": "Is.Null", "kind": "notAnAssertion", "params": [] }""")]
    public void AnInvalidConstraintTableIsRefused(string rule, string constraints)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => AssertionTables.Parse(ConstraintTable(constraints)));
        Assert.False(string.IsNullOrEmpty(error.Message), rule);
    }

    [Fact]
    public void AConstraintTableNeedsOneOwner()
    {
        string json = Table("""{ "member": "Check.Equal", "params": [EXPECTED, SUBJECT], "level": "exact" }""")
            .Replace("\"rows\"", "\"constraints\": [{ \"member\": \"Is.Null\", \"params\": [], \"level\": \"exact\" }], \"rows\"", StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => AssertionTables.Parse(json));
    }

    [Theory]
    [InlineData("unknown library field", """{ "library": "t", "colour": "red", "when": { "framework": "xunit" }, "entryPoints": [], "rows": [] }""")]
    [InlineData("unknown when", """{ "library": "t", "when": { "moon": "full" }, "entryPoints": [], "rows": [] }""")]
    [InlineData("unknown entry point kind", """{ "library": "t", "when": { "framework": "xunit" }, "entryPoints": [{ "gateway": "Check" }], "rows": [] }""")]
    [InlineData("not JSON", """{ "library": """)]
    [InlineData("versions as text", """{ "library": "t", "versions": "2.9 and 3.x", "when": { "framework": "xunit" }, "entryPoints": [], "rows": [] }""")]
    [InlineData("versions as numbers", """{ "library": "t", "versions": [2, 3], "when": { "framework": "xunit" }, "entryPoints": [], "rows": [] }""")]
    [InlineData("version not a major", """{ "library": "t", "versions": ["2.9"], "when": { "framework": "xunit" }, "entryPoints": [], "rows": [] }""")]
    public void AnInvalidTableHeaderIsRefused(string rule, string json)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => AssertionTables.Parse(json));
        Assert.False(string.IsNullOrEmpty(error.Message), rule);
    }

    private static string ConstraintTable(string constraints) =>
        Table("""{ "member": "Check.That", "params": [SUBJECT, { "name": "expression", "role": "constraint", "accepts": ["constraint"] }] }""")
            .Replace("\"rows\"", "\"constraints\": [" + Fill(constraints) + "], \"rows\"", StringComparison.Ordinal);

    private static string TimesTable(string times) =>
        Table("""{ "member": "Check.Calls", "params": [{ "name": "mock", "role": "calls" }, { "name": "times", "role": "times", "accepts": ["times"] }], "aspect": "calls" }""")
            .Replace("\"rows\"", "\"times\": [" + Fill(times) + "], \"rows\"", StringComparison.Ordinal);

    private static string Fill(string rows) =>
        rows.Replace("SUBJECT", Subject, StringComparison.Ordinal).Replace("EXPECTED", Expected, StringComparison.Ordinal);

    private static string Table(string rows, string library = "t") =>
        $$"""{ "library": "{{library}}", "when": { "framework": "xunit" }, "entryPoints": [{ "static": "Check" }], "rows": [{{rows.Replace("SUBJECT", Subject, StringComparison.Ordinal).Replace("EXPECTED", Expected, StringComparison.Ordinal)}}] }""";
}
