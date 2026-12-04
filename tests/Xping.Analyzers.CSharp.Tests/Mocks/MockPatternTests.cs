// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp.Mocks;

namespace Xping.Analyzers.CSharp.Tests.Mocks;

public sealed class MockPatternTests
{
    private const string Libraries = """
        "libraries": [
          { "library": "moq", "when": { "using": "Moq" } },
          { "library": "fakeiteasy", "when": "always" }
        ]
        """;

    // One table per §4.4 rule, each breaking only that rule.
    public static TheoryData<string, string> InvalidTables { get; } = new()
    {
        { "unknown field", Table("""{ "id": "moq:Returns", "library": "moq", "kind": "link", "member": "Returns", "returns": 0, "colour": "red" }""") },
        { "unknown kind", Table("""{ "id": "moq:Returns", "library": "moq", "kind": "chain", "member": "Returns", "returns": 0 }""") },
        { "unknown form", Table("""{ "id": "moq:Setup", "library": "moq", "kind": "setup", "form": "magic", "member": "Setup", "target": { "lambda": 0 } }""") },
        {
            "duplicate id",
            Table("""
                { "id": "moq:Returns", "library": "moq", "kind": "link", "member": "Returns", "returns": 0 },
                { "id": "moq:Returns", "library": "moq", "kind": "link", "member": "ReturnsAsync", "returns": 0 }
                """)
        },
        { "undeclared library", Table("""{ "id": "nsubstitute:Returns", "library": "nsubstitute", "kind": "link", "member": "Returns", "returns": 0 }""") },
        { "creation without mocked", Table("""{ "id": "moq:new Mock", "library": "moq", "kind": "creation", "form": "new", "type": "Mock", "handle": "wrapper" }""") },
        { "creation without handle", Table("""{ "id": "moq:new Mock", "library": "moq", "kind": "creation", "form": "new", "type": "Mock", "mocked": "typeArg" }""") },
        { "setup without target", Table("""{ "id": "moq:Setup", "library": "moq", "kind": "setup", "form": "wrapperCall", "member": "Setup" }""") },
        { "link without returns or callsBase", Table("""{ "id": "moq:Callback", "library": "moq", "kind": "link", "member": "Callback" }""") },
    };

    [Fact]
    public void TheMockTableLoadsAndValidates()
    {
        MockPatterns patterns = MockPatterns.Default;

        Assert.Equal(["moq", "nsubstitute", "fakeiteasy", "autofixture"], patterns.Libraries.Select(l => l.Name));
        Assert.Null(patterns.Library("fakeiteasy").Using);
        Assert.Equal("AutoFixture", patterns.Library("autofixture").Using);
        Assert.All(patterns.Rows, r => Assert.StartsWith(r.Library + ":", r.Id, StringComparison.Ordinal));
        Assert.Equal("moq", patterns.Rows.Single(r => r.Id == "autofixture:Freeze<Mock>").Makes);
        Assert.True(patterns.Link("moq", "CallBase")!.CallsBase);
    }

    [Theory]
    [InlineData("moq", "Returns", true)]
    [InlineData("fakeiteasy", "Returns", true)]
    [InlineData("fakeiteasy", "ReturnsLazily", true)]
    [InlineData("fakeiteasy", "ReturnsNextFromSequence", true)]
    [InlineData("moq", "Callback", false)]
    [InlineData("fakeiteasy", "Throws", false)]
    [InlineData("fakeiteasy", "DoesNothing", false)]
    [InlineData("fakeiteasy", "Invokes", false)]
    public void ALinkConfiguresAReturnOnlyWhenItSetsOne(string library, string member, bool configuresReturn) =>
        Assert.Equal(configuresReturn, MockPatterns.Default.Link(library, member)!.ConfiguresReturn);

    [Theory]
    [MemberData(nameof(InvalidTables))]
    public void AnInvalidMockTableIsRefused(string rule, string json)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => MockPatterns.Parse(json));
        Assert.False(string.IsNullOrEmpty(error.Message), rule);
    }

    [Fact]
    public void AValidInTestTableLoads()
    {
        MockPatterns patterns = MockPatterns.Parse(Table("""{ "id": "moq:Returns", "library": "moq", "kind": "link", "member": "Returns", "returns": 0 }"""));

        Assert.Single(patterns.Rows);
    }

    private static string Table(string rows) => "{ " + Libraries + ", \"rows\": [ " + rows + " ] }";
}
