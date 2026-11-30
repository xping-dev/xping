// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Security.Cryptography;
using System.Text;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Session.Identity;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Findings.FindingSamples;

namespace Xping.Core.Tests.Findings;

public sealed class FindingIdTests
{
    [Fact]
    public void AFindingIdIsTheTruncatedHashOfRuleAnchorAndDiscriminator()
    {
        string expected = "xf_" + Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes("XP010\nfile:.github/workflows/ci.yml\ncontinue-on-error\nx: 1")))[..16];

        FindingId id = FindingIds.ForFile(RuleIds.PipelineWeakened, ".github/workflows/ci.yml", "continue-on-error\nx: 1");

        Assert.Equal(expected, id.Value);
        Assert.Equal("continue-on-error\nx: 1", id.Discriminator);
    }

    [Fact]
    public void AnEmptyDiscriminatorIsStoredAsAbsent()
    {
        FindingId none = FindingIds.ForFile(RuleIds.ExpectationChanged, "snap/a.snap", null);
        FindingId empty = FindingIds.ForFile(RuleIds.ExpectationChanged, "snap/a.snap", string.Empty);

        Assert.Null(none.Discriminator);
        Assert.Equal(none, empty);
        Assert.Equal(
            "xf_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("XP009\nfile:snap/a.snap\n")))[..16],
            none.Value);
    }

    [Fact]
    public void AFindingIdIgnoresPositions()
    {
        Finding before = FileFinding(RuleIds.PipelineWeakened, "ci.yml", new FindingLocation("ci.yml", LocationSide.Head, Line(3)));
        Finding after = FileFinding(RuleIds.PipelineWeakened, "ci.yml", new FindingLocation("ci.yml", LocationSide.Head, Line(43)));

        Assert.Equal(before.Id, after.Id);

        TestExecution moved = Execution("fqn:A.B.M", source: new SourceLocation { File = "A/B.cs", Line = 10 });
        TestExecution movedAgain = moved with { Identity = moved.Identity with { Source = new SourceLocation { File = "A/B.cs", Line = 50 } } };
        Assert.Equal(ResultsFinding(moved).Id, ResultsFinding(movedAgain).Id);
    }

    [Fact]
    public void AFindingIdDependsOnRuleSubjectAndDiscriminator()
    {
        FindingId baseline = FindingIds.ForFile(RuleIds.PipelineWeakened, "ci.yml", "a");
        FindingId[] others =
        [
            FindingIds.ForFile(RuleIds.ExpectationChanged, "ci.yml", "a"),
            FindingIds.ForFile(RuleIds.PipelineWeakened, "build.yml", "a"),
            FindingIds.ForFile(RuleIds.PipelineWeakened, "ci.yml", "b"),
            FindingIds.ForFile(RuleIds.PipelineWeakened, "ci.yml", null),
        ];

        Assert.All(others, other => Assert.NotEqual(baseline.Value, other.Value));
        Assert.Equal(others.Length, others.Select(id => id.Value).Distinct(StringComparer.Ordinal).Count());
        Assert.NotEqual(
            FindingIds.ForExecution(RuleIds.FailureTriage, "fqn:A.B.M", null).Value,
            FindingIds.ForExecution(RuleIds.FailureTriage, "fqn:A.B.N", null).Value);
    }

    [Fact]
    public void AFileAnchorCantCollideWithATestKey()
    {
        // A key always starts with fp: or fqn:, an anchor of a file with file:.
        Assert.NotEqual(
            FindingIds.ForFile(RuleIds.FailureTriage, "fqn:A", null).Value,
            FindingIds.ForExecution(RuleIds.FailureTriage, "fqn:A", null).Value);
    }

    [Fact]
    public void AResultsFindingUsesTheExecutionKey()
    {
        string key = IdentityKeys.ForFingerprint("cart-adds", "Shop.Tests.SqlCartTests", "1");
        TestExecution execution = Execution(
            key,
            fullyQualifiedName: "Shop.Tests.CartTestsBase.AddsItem",
            fingerprint: "cart-adds",
            concreteClass: "Shop.Tests.SqlCartTests",
            caseId: "1");

        Finding finding = ResultsFinding(execution);

        TestSubject subject = Assert.IsType<TestSubject>(finding.Subject);
        Assert.Equal("fp:cart-adds@Shop.Tests.SqlCartTests#1", subject.Key);
        Assert.Equal(SubjectOrigin.Results, subject.Origin);
        Assert.Equal("Shop.Tests.SqlCartTests.AddsItem", subject.Name);
        Assert.Equal("cart-adds", subject.Fingerprint);
        Assert.Equal("1", subject.CaseId);
        Assert.Null(subject.PreviousName);
        Assert.Equal(FindingIds.Hash(RuleIds.FailureTriage, key, null), finding.Id.Value);
    }

    [Fact]
    public void XP005FindingsDifferByEnvironmentAndTarget()
    {
        const string key = "fqn:Shop.Tests.CartTests.AddsItem#1";

        FindingId linux = FindingIds.ForExecution(RuleIds.FailureTriage, key, "linux-x64");
        FindingId windows = FindingIds.ForExecution(RuleIds.FailureTriage, key, "windows-x64");
        Assert.NotEqual(linux.Value, windows.Value);

        FindingId net8 = FindingIds.ForExecution(RuleIds.FailureTriage, key, "linux-x64\nnet8.0");
        FindingId net10 = FindingIds.ForExecution(RuleIds.FailureTriage, key, "linux-x64\nnet10.0");
        Assert.NotEqual(net8.Value, net10.Value);
        Assert.NotEqual(linux.Value, net8.Value);
        Assert.Equal("linux-x64\nnet8.0", net8.Discriminator);
    }

    [Fact]
    public void AFileIdRefusesAPathThatIsNotRepoRelative() =>
        Assert.Throws<ArgumentException>(() => FindingIds.ForFile(RuleIds.PipelineWeakened, "/ci.yml", null));
}
