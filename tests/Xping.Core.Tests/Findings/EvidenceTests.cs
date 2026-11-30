// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules;
using static Xping.Core.Tests.Findings.FindingSamples;

namespace Xping.Core.Tests.Findings;

public sealed class EvidenceTests
{
    [Fact]
    public void EvidenceDataIsFlat()
    {
        EvidenceValue list = EvidenceValue.List([1L, 2L]);

        Assert.Throws<ArgumentException>(() => EvidenceValue.List([list]));
        Assert.Throws<ArgumentException>(() => EvidenceValue.List([EvidenceValue.Of(1L), EvidenceValue.Of("a")]));
        Assert.Equal(EvidenceValueKind.WholeNumber, list.ItemKind);
        Assert.Null(EvidenceValue.List(Array.Empty<string>()).ItemKind);
    }

    [Fact]
    public void EvidenceKeysAreWrittenInOrdinalOrder()
    {
        Evidence evidence = new(
            "timeoutChange",
            EvidenceSource.Diff,
            new Dictionary<string, EvidenceValue>
            {
                ["ratio"] = EvidenceValue.Of(8L),
                ["oldMs"] = EvidenceValue.Of(250L),
                ["newMs"] = EvidenceValue.Of(2000L),
            },
            "Timeout raised from 250 ms to 2000 ms (8×).");

        Assert.Equal(["newMs", "oldMs", "ratio"], evidence.Data.Keys);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void EvidenceRefusesNaNAndInfinity(double value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => EvidenceValue.Of(value));
        Assert.Throws<ArgumentOutOfRangeException>(() => EvidenceValue.List([1.5, value]));
    }

    [Theory]
    [InlineData("NewMs")]
    [InlineData("new_ms")]
    [InlineData("new-ms")]
    [InlineData("1ms")]
    [InlineData("")]
    [InlineData("néw")]
    public void EvidenceKeysAreCamelCase(string key)
    {
        Dictionary<string, EvidenceValue> data = new() { [key] = EvidenceValue.Of(1L) };

        Assert.Throws<ArgumentException>(() => new Evidence("timeoutChange", EvidenceSource.Diff, data, "Text."));
        Assert.Throws<ArgumentException>(() =>
            new Evidence(key, EvidenceSource.Diff, new Dictionary<string, EvidenceValue>(), "Text."));
    }

    [Fact]
    public void EvidenceComparesByValue()
    {
        static Evidence Build() => new(
            "durationBaseline",
            EvidenceSource.History,
            new Dictionary<string, EvidenceValue>
            {
                ["p99Ms"] = EvidenceValue.Of(236.5),
                ["names"] = EvidenceValue.List(["a", "b"]),
            },
            "p99 236.5 ms.");

        Assert.Equal(Build(), Build());
        Assert.Equal(Build().GetHashCode(), Build().GetHashCode());
    }

    [Fact]
    public void AFindingRefusesACeilingAboveWarn() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Finding(
            FindingIds.ForFile(RuleIds.PipelineWeakened, "ci.yml", null),
            RuleIds.PipelineWeakened,
            new FileSubject("ci.yml"),
            [],
            "Weakened.",
            [DiffEvidence()],
            DetectionConfidence.High,
            ceiling: PolicyLevel.Block));

    [Fact]
    public void AFindingCarriesItsDiscriminatorAndComparesByValue()
    {
        Finding one = FileFinding(RuleIds.PipelineWeakened, "ci.yml", new FindingLocation("ci.yml", LocationSide.Head, Line(3)), "p1");
        Finding two = FileFinding(RuleIds.PipelineWeakened, "ci.yml", new FindingLocation("ci.yml", LocationSide.Head, Line(3)), "p1");

        Assert.Equal("p1", one.Discriminator);
        Assert.Equal(one, two);
        Assert.Equal(one.GetHashCode(), two.GetHashCode());
    }
}
