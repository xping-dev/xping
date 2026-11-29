// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Serialization;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;

namespace Xping.Session.Tests.Serialization;

public sealed class XpingSerializerOptionsTests
{
    [Fact]
    public void FileOptions_ShouldBeCaseInsensitive()
    {
        Assert.True(XpingSerializerOptions.FileOptions.PropertyNameCaseInsensitive);
    }

    [Fact]
    public void FileOptions_ShouldSerializeEnumsAsStrings()
    {
        // TestOutcome is an enum — with JsonStringEnumConverter it should serialize as a string
        var obj = new { Outcome = TestOutcome.Passed };
        var json = JsonSerializer.Serialize(obj, XpingSerializerOptions.FileOptions);
        Assert.Contains("\"passed\"", json, StringComparison.Ordinal); // camelCase enum + string form
    }

    /// <summary>
    /// The wire form of an outcome is its camelCase name, so the name — not the numeric value — is
    /// what every stored session is pinned to.
    /// </summary>
    [Fact]
    public void FileOptions_TimeoutOutcome_RoundTripsAsTheStringTimeout()
    {
        var json = JsonSerializer.Serialize(
            new { Outcome = TestOutcome.Timeout }, XpingSerializerOptions.FileOptions);

        Assert.Contains("\"timeout\"", json, StringComparison.Ordinal);

        var roundTripped = JsonSerializer.Deserialize<TestOutcome>(
            "\"timeout\"", XpingSerializerOptions.FileOptions);

        Assert.Equal(TestOutcome.Timeout, roundTripped);
    }

    [Fact]
    public void FileOptions_TimeoutBudget_RoundTripsAsMilliseconds()
    {
        string json = JsonSerializer.Serialize(TimeoutBudget.Declared(TimeSpan.FromSeconds(5)), XpingSerializerOptions.FileOptions);

        Assert.Equal("""{"kind":"declared","ms":5000}""", json);
        Assert.Equal(TimeoutBudget.Declared(TimeSpan.FromSeconds(5)), JsonSerializer.Deserialize<TimeoutBudget>(json, XpingSerializerOptions.FileOptions));
    }

    // ---------------------------------------------------------------------------
    // FileOptions
    // ---------------------------------------------------------------------------

    [Fact]
    public void FileOptions_ShouldUseCamelCaseNaming()
    {
        Assert.Equal(JsonNamingPolicy.CamelCase, XpingSerializerOptions.FileOptions.PropertyNamingPolicy);
    }

    [Fact]
    public void FileOptions_ShouldNotWriteIndented()
    {
        Assert.False(XpingSerializerOptions.FileOptions.WriteIndented);
    }

    [Fact]
    public void FileOptions_ShouldIgnoreNullWhenWriting()
    {
        Assert.Equal(JsonIgnoreCondition.WhenWritingNull, XpingSerializerOptions.FileOptions.DefaultIgnoreCondition);
    }

    [Fact]
    public void FileOptions_ShouldBeSameInstance_OnMultipleAccesses()
    {
        Assert.Same(XpingSerializerOptions.FileOptions, XpingSerializerOptions.FileOptions);
    }

    // ---------------------------------------------------------------------------
    // IndentedOptions
    // ---------------------------------------------------------------------------

    [Fact]
    public void IndentedOptions_ShouldWriteIndented()
    {
        Assert.True(XpingSerializerOptions.IndentedOptions.WriteIndented);
    }

    [Fact]
    public void IndentedOptions_ShouldUseCamelCaseNaming()
    {
        Assert.Equal(JsonNamingPolicy.CamelCase, XpingSerializerOptions.IndentedOptions.PropertyNamingPolicy);
    }

    [Fact]
    public void IndentedOptions_ShouldBeSameInstance_OnMultipleAccesses()
    {
        Assert.Same(XpingSerializerOptions.IndentedOptions, XpingSerializerOptions.IndentedOptions);
    }

    // ---------------------------------------------------------------------------
    // Null-suppression verification (integration)
    // ---------------------------------------------------------------------------

    [Fact]
    public void FileOptions_ShouldOmitNullProperties_InSerializedOutput()
    {
        var obj = new { Name = "test", Optional = (string?)null };
        var json = JsonSerializer.Serialize(obj, XpingSerializerOptions.FileOptions);
        Assert.DoesNotContain("optional", json, StringComparison.Ordinal);
        Assert.Contains("\"name\"", json, StringComparison.Ordinal);
    }
}
