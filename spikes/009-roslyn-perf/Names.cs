// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Spikes.RoslynPerf;

/// <summary>
/// The name tables the walkers match against. They approximate Specs 012–016's tables (Spec 009
/// §5.1): close enough in size and shape to cost the same, not the specs' real contents.
/// </summary>
internal static class Names
{
    /// <summary>Test attributes, simple name without the Attribute suffix, mapped to the framework.</summary>
    public static readonly Dictionary<string, string> TestAttributes = new(StringComparer.Ordinal)
    {
        ["Fact"] = "xunit",
        ["Theory"] = "xunit", // NUnit has [Theory] too; Frameworks.Of looks at the file's usings.
        ["ConditionalFact"] = "xunit",
        ["ConditionalTheory"] = "xunit",
        ["SkippableFact"] = "xunit",
        ["SkippableTheory"] = "xunit",
        ["StaFact"] = "xunit",
        ["StaTheory"] = "xunit",
        ["UIFact"] = "xunit",
        ["UITheory"] = "xunit",
        ["WpfFact"] = "xunit",
        ["WpfTheory"] = "xunit",
        ["AvaloniaFact"] = "xunit",
        ["Test"] = "nunit",
        ["TestCase"] = "nunit",
        ["TestCaseSource"] = "nunit",
        ["Combinatorial"] = "nunit",
        ["Pairwise"] = "nunit",
        ["Sequential"] = "nunit",
        ["TestMethod"] = "mstest",
        ["DataTestMethod"] = "mstest",
        ["STATestMethod"] = "mstest",
        ["UITestMethod"] = "mstest",
    };

    /// <summary>Data-row attributes: one test each (Spec 009 §6).</summary>
    public static readonly HashSet<string> DataRows = new(StringComparer.Ordinal)
    {
        "InlineData", "InlineAutoData", "InlineAutoNSubstituteData", "BitAutoData", "TestCase", "DataRow",
    };

    /// <summary>Assertion method names, any library.</summary>
    public static readonly HashSet<string> Assertions = new(StringComparer.Ordinal)
    {
        // xUnit
        "Equal", "NotEqual", "Same", "NotSame", "True", "False", "Null", "NotNull", "Empty", "NotEmpty",
        "Contains", "DoesNotContain", "StartsWith", "EndsWith", "Matches", "DoesNotMatch", "InRange",
        "NotInRange", "IsType", "IsNotType", "IsAssignableFrom", "IsNotAssignableFrom", "Throws",
        "ThrowsAsync", "ThrowsAny", "ThrowsAnyAsync", "Single", "Collection", "All", "AllAsync",
        "Subset", "Superset", "ProperSubset", "ProperSuperset", "Distinct", "Raises", "RaisesAsync",
        "RaisesAny", "RaisesAnyAsync", "PropertyChanged", "PropertyChangedAsync", "Equivalent",
        "StrictEqual", "NotStrictEqual", "Fail", "Multiple", "MultipleAsync", "Skip", "SkipUnless", "SkipWhen",
        // NUnit
        "That", "AreEqual", "AreNotEqual", "AreSame", "AreNotSame", "IsTrue", "IsFalse", "IsNull",
        "IsNotNull", "IsEmpty", "IsNotEmpty", "IsNaN", "Greater", "GreaterOrEqual", "Less", "LessOrEqual",
        "Positive", "Negative", "Zero", "NotZero", "IsInstanceOf", "IsNotInstanceOf", "Catch", "CatchAsync",
        "DoesNotThrow", "DoesNotThrowAsync", "Pass", "Ignore", "Inconclusive", "Warn", "EqualTo",
        "EquivalentTo", "SameAs", "GreaterThan", "LessThan", "InstanceOf", "TypeOf", "Exactly", "Some",
        "None", "Member", "SubsetOf", "SupersetOf", "Ordered", "Unique", "Within", "Property", "Count",
        "Length", "Message", "InnerException", "AtLeast", "AtMost", "Not", "Or", "And", "ThrowsArgumentNullException",
        // MSTest
        "IsInstanceOfType", "IsNotInstanceOfType", "ThrowsException", "ThrowsExceptionAsync",
        "ThrowsExactly", "ThrowsExactlyAsync", "HasCount", "IsGreaterThan", "IsLessThan",
        "IsGreaterThanOrEqualTo", "IsLessThanOrEqualTo", "ContainsSingle", "AllItemsAreNotNull",
        "AllItemsAreUnique", "AreEquivalent", "AreNotEquivalent", "IsSubsetOf", "IsNotSubsetOf",
        "DoesNotStartWith", "DoesNotEndWith", "MatchesRegex",
        // FluentAssertions / AwesomeAssertions
        "Should", "Be", "NotBe", "BeNull", "NotBeNull", "BeTrue", "BeFalse", "BeEmpty", "NotBeEmpty",
        "BeEquivalentTo", "NotBeEquivalentTo", "HaveCount", "Contain", "NotContain", "ContainSingle",
        "BeOfType", "BeAssignableTo", "Throw", "ThrowAsync", "ThrowExactly", "ThrowExactlyAsync",
        "NotThrow", "NotThrowAsync", "WithMessage", "BeGreaterThan", "BeLessThan", "BeInAscendingOrder",
        "StartWith", "EndWith", "Match", "HaveValue", "NotHaveValue", "BeSameAs", "AllSatisfy",
        "OnlyContain", "Equal", "BeOneOf", "BeCloseTo", "BeApproximately", "Satisfy", "BeNullOrEmpty",
        // Shouldly
        "ShouldBe", "ShouldNotBe", "ShouldBeNull", "ShouldNotBeNull", "ShouldBeTrue", "ShouldBeFalse",
        "ShouldBeEmpty", "ShouldNotBeEmpty", "ShouldContain", "ShouldNotContain", "ShouldThrow",
        "ShouldThrowAsync", "ShouldNotThrow", "ShouldBeOfType", "ShouldBeAssignableTo",
        "ShouldBeGreaterThan", "ShouldBeLessThan", "ShouldBeSameAs", "ShouldAllBe", "ShouldHaveSingleItem",
        "ShouldBeEquivalentTo", "ShouldStartWith", "ShouldEndWith", "ShouldMatch", "ShouldSatisfyAllConditions",
        // Verify and friends
        "Verify", "VerifyJson", "VerifyXml",
    };

    /// <summary>Mock method and type names (Spec 016).</summary>
    public static readonly HashSet<string> Mocks = new(StringComparer.Ordinal)
    {
        "Mock", "Of", "Setup", "SetupGet", "SetupSet", "SetupSequence", "SetupProperty", "SetupAllProperties",
        "Returns", "ReturnsAsync", "ReturnsForAnyArgs", "Callback", "Throws", "ThrowsAsync", "Verifiable",
        "VerifyAll", "VerifyNoOtherCalls", "IsAny", "Is", "IsIn", "IsNotNull", "IsRegex", "Substitute",
        "For", "ForPartsOf", "Received", "DidNotReceive", "ReceivedWithAnyArgs", "DidNotReceiveWithAnyArgs",
        "Any", "Do", "When", "Configure", "ClearReceivedCalls", "Fake", "CallsTo", "MustHaveHappened",
        "MustNotHaveHappened", "MustHaveHappenedOnceExactly", "A", "That",
    };

    /// <summary>Skip names (Spec 015).</summary>
    public static readonly HashSet<string> Skips = new(StringComparer.Ordinal)
    {
        "Skip", "SkipUnless", "SkipWhen", "Ignore", "Ignored", "Explicit", "Inconclusive", "Assume",
        "QuarantinedTest", "ActiveIssue", "SkipOnHelix", "SkipOnCI", "OSSkipCondition", "Trait", "Category",
    };

    /// <summary>Timeout names (Spec 014): attributes, named arguments and calls.</summary>
    public static readonly HashSet<string> Timeouts = new(StringComparer.Ordinal)
    {
        "Timeout", "CancelAfter", "MaxTime", "WaitAsync", "TimeoutAfter", "DefaultTimeout", "OrTimeout",
        "Wait", "WaitOne", "WaitAll", "WaitAny", "After", "Delay", "FromSeconds", "FromMilliseconds",
        "FromMinutes",
    };

    /// <summary>Every name the L2 walk matches: about 200, the size Spec 009 §5.1 asks for.</summary>
    public static readonly HashSet<string> L2 = new(
        Assertions.Concat(Mocks).Concat(Skips).Concat(Timeouts), StringComparer.Ordinal);

    /// <summary>
    /// A custom test attribute by its suffix (<c>DatabaseTheory</c>, <c>BillingFact</c>): xUnit's
    /// conditional facts and teams' own subclasses. Null when the name doesn't end like one.
    /// </summary>
    public static string? FrameworkBySuffix(string name) =>
        name.EndsWith("Fact", StringComparison.Ordinal) || name.EndsWith("Theory", StringComparison.Ordinal) ? "xunit"
        : name.EndsWith("TestMethod", StringComparison.Ordinal) ? "mstest"
        : null;

    /// <summary>Strips a qualifier and the Attribute suffix: <c>Xunit.FactAttribute</c> → <c>Fact</c>.</summary>
    public static string AttributeName(string written)
    {
        int alias = written.LastIndexOf("::", StringComparison.Ordinal);
        string name = alias >= 0 ? written[(alias + 2)..] : written;
        name = name[(name.LastIndexOf('.') + 1)..];
        int generic = name.IndexOf('<', StringComparison.Ordinal);
        if (generic >= 0)
            name = name[..generic];
        return name.EndsWith("Attribute", StringComparison.Ordinal) && name.Length > 9 ? name[..^9] : name;
    }
}
