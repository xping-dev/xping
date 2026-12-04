// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp.Skips;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Skips;

/// <summary>The skip table's loader and its validation (Spec 015 §4.5).</summary>
public sealed class SkipPatternTests
{
    private const string FactSkip = """
        { "id": "xunit:Fact.Skip", "how": "attribute", "kind": "namedArgument", "framework": "xunit",
          "attributes": ["test"], "member": "Skip", "value": "reason", "none": ["null", "empty"] }
        """;

    private const string AssertIgnore = """
        { "id": "nunit:Assert.Ignore", "how": "runtime", "kind": "staticCall", "framework": "nunit", "member": "Assert.Ignore",
          "throws": ["IgnoreException"], "params": [{ "names": ["message"], "value": "reason", "optional": true }] }
        """;

    [Fact]
    public void TheSkipTableLoadsAndValidates()
    {
        SkipPatterns patterns = SkipPatterns.Default;

        Assert.Equal(patterns.Rows.Count, patterns.Rows.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count());
        SkipRow skip = Assert.Single(patterns.Of(SkipKind.NamedArgument, "Skip"), r => r.Attributes!.Contains("test"));
        Assert.Equal(SkipHow.Attribute, skip.How);
        Assert.Equal(NoneValues.Null | NoneValues.Empty, skip.None);
        SkipRow skipWhen = Assert.Single(patterns.Of(SkipKind.NamedArgument, "SkipWhen"), r => r.Attributes!.Contains("test"));
        Assert.True(skipWhen.IsModifier);
        Assert.Equal(2, patterns.Of(SkipKind.StaticCall, "Assume.That").Count);
        Assert.All(patterns.Rows, r => Assert.NotNull(r.Framework));

        // The example table in §4.1 is a valid table too.
        SkipPatterns example = SkipPatterns.Parse(Table(
            FactSkip,
            """
            { "id": "xunit:Fact.SkipWhen", "kind": "namedArgument", "framework": "xunit",
              "attributes": ["test"], "member": "SkipWhen", "value": "makesConditional", "modifies": ["Skip"] }
            """,
            """
            { "id": "xunit:InlineData.Skip", "how": "attribute", "kind": "namedArgument", "framework": "xunit",
              "attributes": ["InlineData", "MemberData", "ClassData"], "scope": "cases",
              "member": "Skip", "value": "reason", "none": ["null", "empty"] }
            """,
            """
            { "id": "nunit:Ignore", "how": "attribute", "kind": "attribute", "framework": "nunit",
              "member": "Ignore", "on": ["method", "class"],
              "params": [{ "names": ["reason"], "value": "reason" }],
              "properties": [{ "name": "Until", "value": "makesConditional" }] }
            """,
            """
            { "id": "xunit:Assert.SkipWhen", "how": "runtime", "kind": "staticCall", "framework": "xunit",
              "member": "Assert.SkipWhen", "throws": ["SkipException"],
              "params": [{ "names": ["condition"], "value": "skipWhenTrue" }, { "names": ["reason"], "value": "reason" }] }
            """,
            """
            { "id": "nunit:IgnoreException", "how": "runtime", "kind": "throw", "framework": "nunit",
              "member": "IgnoreException",
              "throws": ["IgnoreException", "ResultStateException"],
              "params": [{ "names": ["message"], "value": "reason" }, { "names": ["inner"], "value": "ignored", "optional": true }] }
            """));
        Assert.Equal(6, example.Rows.Count);
    }

    [Theory]
    [InlineData("an unknown field", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit", "member": "Ignore", "colour": "red" }""")]
    [InlineData("an unknown kind", """{ "id": "a", "how": "attribute", "kind": "property", "framework": "nunit", "member": "Ignore" }""")]
    [InlineData("an unknown how", """{ "id": "a", "how": "disabled", "kind": "attribute", "framework": "nunit", "member": "Ignore" }""")]
    [InlineData("an unknown scope", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit", "member": "Ignore", "scope": "class" }""")]
    [InlineData("an unknown on", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit", "member": "Ignore", "on": ["assembly"] }""")]
    [InlineData("an unknown value", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit", "member": "Ignore", "params": [{ "names": ["r"], "value": "why" }] }""")]
    [InlineData("an unknown parameter field", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit", "member": "Ignore", "params": [{ "names": ["r"], "value": "reason", "unit": "ms" }] }""")]
    [InlineData("an unknown argument class", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit", "member": "Ignore", "params": [{ "names": ["r"], "value": "reason", "accepts": ["text"] }] }""")]
    [InlineData("a row without a framework", """{ "id": "a", "how": "attribute", "kind": "attribute", "member": "Ignore" }""")]
    [InlineData("a namedArgument row without attributes", """{ "id": "a", "how": "attribute", "kind": "namedArgument", "framework": "xunit", "member": "Skip", "value": "reason" }""")]
    [InlineData("a namedArgument row with params", """{ "id": "a", "how": "attribute", "kind": "namedArgument", "framework": "xunit", "attributes": ["test"], "member": "Skip", "value": "reason", "params": [{ "names": ["r"], "value": "reason" }] }""")]
    [InlineData("an attribute row without a member", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit" }""")]
    [InlineData("none on a value other than reason", """{ "id": "a", "how": "explicit", "kind": "namedArgument", "framework": "xunit", "attributes": ["test"], "member": "Explicit", "value": "flag", "none": ["null"] }""")]
    [InlineData("a namedArgument row with how and a reasonOnly value", """{ "id": "a", "how": "attribute", "kind": "namedArgument", "framework": "nunit", "attributes": ["TestCase"], "member": "Reason", "value": "reasonOnly" }""")]
    [InlineData("a namedArgument row with how and an ignored value", """{ "id": "a", "how": "attribute", "kind": "namedArgument", "framework": "nunit", "attributes": ["TestCase"], "member": "Reason", "value": "ignored" }""")]
    [InlineData("a staticCall modifier", """{ "id": "a", "kind": "staticCall", "framework": "nunit", "member": "Assert.Ignore", "throws": ["IgnoreException"], "modifies": ["Skip"] }""")]
    [InlineData("a throw modifier", """{ "id": "a", "kind": "throw", "framework": "nunit", "member": "IgnoreException", "throws": ["IgnoreException"], "modifies": ["Skip"] }""")]
    [InlineData("a modifier without modifies", """{ "id": "a", "kind": "namedArgument", "framework": "xunit", "attributes": ["test"], "member": "SkipWhen", "value": "makesConditional" }""")]
    [InlineData("a modifier of a member no row has", """{ "id": "a", "kind": "namedArgument", "framework": "xunit", "attributes": ["test"], "member": "SkipWhen", "value": "makesConditional", "modifies": ["Ignore"] }""")]
    [InlineData("a row with how and modifies", """{ "id": "a", "how": "attribute", "kind": "namedArgument", "framework": "xunit", "attributes": ["test"], "member": "Skip", "value": "reason", "modifies": ["Skip"] }""")]
    [InlineData("an attribute modifier", """{ "id": "a", "kind": "attribute", "framework": "nunit", "member": "Ignore", "modifies": ["Skip"] }""")]
    [InlineData("a staticCall row read on a class", """{ "id": "a", "how": "runtime", "kind": "staticCall", "framework": "nunit", "member": "Assert.Ignore", "throws": ["IgnoreException"], "on": ["class"] }""")]
    [InlineData("a staticCall row with properties", """{ "id": "a", "how": "runtime", "kind": "staticCall", "framework": "nunit", "member": "Assert.Ignore", "throws": ["IgnoreException"], "properties": [{ "name": "P", "value": "reason" }] }""")]
    [InlineData("a staticCall row with attributes", """{ "id": "a", "how": "runtime", "kind": "staticCall", "framework": "nunit", "member": "Assert.Ignore", "throws": ["IgnoreException"], "attributes": ["test"] }""")]
    [InlineData("a staticCall row with value", """{ "id": "a", "how": "runtime", "kind": "staticCall", "framework": "nunit", "member": "Assert.Ignore", "throws": ["IgnoreException"], "value": "reason" }""")]
    [InlineData("a throw row with attributes", """{ "id": "a", "how": "runtime", "kind": "throw", "framework": "nunit", "member": "IgnoreException", "throws": ["IgnoreException"], "attributes": ["test"] }""")]
    [InlineData("a throw row with value", """{ "id": "a", "how": "runtime", "kind": "throw", "framework": "nunit", "member": "IgnoreException", "throws": ["IgnoreException"], "value": "reason" }""")]
    [InlineData("an attribute row with attributes", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit", "member": "Ignore", "attributes": ["test"] }""")]
    [InlineData("an attribute row with value", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit", "member": "Ignore", "value": "reason" }""")]
    [InlineData("an attribute row with throws", """{ "id": "a", "how": "attribute", "kind": "attribute", "framework": "nunit", "member": "Ignore", "throws": ["IgnoreException"] }""")]
    [InlineData("a staticCall row without throws", """{ "id": "a", "how": "runtime", "kind": "staticCall", "framework": "nunit", "member": "Assert.Ignore" }""")]
    [InlineData("a throw row without throws", """{ "id": "a", "how": "runtime", "kind": "throw", "framework": "nunit", "member": "IgnoreException" }""")]
    public void AnInvalidSkipTableIsRefused(string rule, string row)
    {
        // A valid neighbour, so a rule that looks across rows (modifies) has something to look at.
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SkipPatterns.Parse(Table(FactSkip, row)));
        Assert.False(string.IsNullOrEmpty(error.Message), rule);
    }

    [Fact]
    public void AnUnknownTopLevelFieldIsRefused() =>
        Assert.Throws<InvalidDataException>(() => SkipPatterns.Parse("{ \"rows\": [], \"comment\": \"x\" }"));

    [Fact]
    public void TwoRowsWithOneIdAreRefused() =>
        Assert.Throws<InvalidDataException>(() => SkipPatterns.Parse(Table(AssertIgnore, AssertIgnore.Replace("\"staticCall\"", "\"throw\"", StringComparison.Ordinal))));

    [Fact]
    public void TwoCallRowsThatBindTheSameCallAreRefused() =>
        Assert.Throws<InvalidDataException>(() => SkipPatterns.Parse(Table(
            AssertIgnore,
            """
            { "id": "other", "how": "runtime", "kind": "staticCall", "framework": "nunit", "member": "Assert.Ignore",
              "throws": ["IgnoreException"], "params": [{ "names": ["format"], "value": "reason" }, { "names": ["args"], "value": "ignored", "params": true }] }
            """)));

    [Fact]
    public void CallRowsToldApartByArgumentClassAreAccepted() =>
        Assert.Equal(2, SkipPatterns.Parse(Table(
            """
            { "id": "condition", "how": "inconclusive", "kind": "staticCall", "framework": "nunit", "member": "Assume.That", "throws": ["InconclusiveException"],
              "params": [{ "names": ["condition"], "value": "skipWhenFalse" }, { "names": ["message"], "value": "reason", "optional": true, "accepts": ["string"] }] }
            """,
            """
            { "id": "constraint", "how": "inconclusive", "kind": "staticCall", "framework": "nunit", "member": "Assume.That", "throws": ["InconclusiveException"],
              "conditional": true, "params": [{ "names": ["actual"], "value": "ignored" }, { "names": ["expression"], "value": "ignored", "accepts": ["constraint"] }] }
            """)).Rows.Count);

    [Fact]
    public void CallRowsOfDifferentFrameworksAreAccepted() =>
        Assert.Equal(2, SkipPatterns.Parse(Table(AssertIgnore, AssertIgnore.Replace("nunit", "mstest", StringComparison.Ordinal))).Rows.Count);

    private static string Table(params string[] rows) => "{ \"rows\": [" + string.Join(",", rows) + "] }";
}
