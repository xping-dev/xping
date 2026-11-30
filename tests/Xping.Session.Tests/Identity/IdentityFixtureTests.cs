// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Session.Identity;

namespace Xping.Session.Tests.Identity;

/// <summary>The name and case ID rules (Spec 002 §4, §5) against real reports (§10).</summary>
public sealed class IdentityFixtureTests
{
    [Fact]
    public void EveryFixtureReportAppearsInItsFile()
    {
        var (claimed, missing, unclaimed) = IdentitySamples.Claim();

        Assert.Empty(missing);
        Assert.Empty(unclaimed);
        Assert.NotEmpty(claimed);
        Assert.All(IdentitySamples.Files.Keys, file => Assert.Contains(claimed, c => c.Record.File == file));
    }

    [Fact]
    public void EveryFixtureCaseIsDeclaredWhereItSays()
    {
        Assert.All(IdentitySamples.Cases, identityCase =>
        {
            string[] lines = File.ReadAllLines(Path.Combine(IdentitySamples.Directory, identityCase.Source.File));
            string method = identityCase.Expected.FullyQualifiedName[(identityCase.Expected.FullyQualifiedName.LastIndexOf('.') + 1)..];

            Assert.Matches(@"\bvoid " + method + @"\b", lines[identityCase.Source.Line - 1]);
        });
    }

    [Fact]
    public void EveryReportOfOneTestGivesTheSameRunName()
    {
        Assert.All(IdentitySamples.Claim().Claimed, pair =>
        {
            ResultName name = TestNames.FromResult(pair.Record.ClassName, pair.Record.MethodName, pair.Record.Escaping);

            Assert.True(
                pair.Case.Expected.RunName == name.RunName,
                $"{pair.Case} / {pair.Record}: run name {name.RunName}, expected {pair.Case.Expected.RunName}");
            Assert.Equal(!pair.Case.Expected.RunName.Contains(' ', StringComparison.Ordinal), name.MethodRecovered);
        });
    }

    [Fact]
    public void EveryReportOfOneCaseGivesTheSameCaseId()
    {
        Assert.All(IdentitySamples.Claim().Claimed, pair =>
        {
            CaseIdResult result = CaseIds.FromDisplayName(pair.Record.DisplayName, pair.Record.Escaping);

            Assert.True(
                pair.Case.Expected.CaseId == result.CaseId,
                $"{pair.Case} / {pair.Record}: case ID {result.CaseId ?? "(none)"}, expected {pair.Case.Expected.CaseId ?? "(none)"}");
            Assert.Equal(pair.Case.Expected.Unsafe, result.Unsafe is { } reason ? JsonNamingPolicy.CamelCase.ConvertName(reason.ToString()) : null);
        });
    }

    [Fact]
    public void AGermanXunitRunGivesTheSameCaseIdsAsAnEnglishOne()
    {
        string[] german = [.. IdentitySamples.Files.Where(f => f.Key.StartsWith("xunit-", StringComparison.Ordinal) && f.Value.Culture == "de-DE").Select(f => f.Key)];
        Assert.NotEmpty(german);

        // Every German record lands in a case that the same writer's English report also gives,
        // except an argument the culture itself changed ("10.5" parsed as a de-DE decimal is 105).
        var claimed = IdentitySamples.Claim().Claimed;
        Assert.All(claimed.Where(c => german.Contains(c.Record.File)), pair =>
        {
            string english = pair.Record.File.Replace("-de.", ".", StringComparison.Ordinal);
            if (pair.Case.Edge == "cultureConvertedArgument")
                Assert.DoesNotContain(claimed, c => c.Case == pair.Case && c.Record.File == english);
            else
                Assert.Contains(claimed, c => c.Case == pair.Case && c.Record.File == english);
        });

        Assert.Contains(claimed, c => german.Contains(c.Record.File) && c.Record.DisplayName.Contains("c: 3,5", StringComparison.Ordinal));
    }

    [Fact]
    public void ClosedGenericFixturesAreTwoTestsButOneDeclaration()
    {
        IdentityCase[] fixtures = [.. IdentitySamples.Cases.Where(c => c.Expected.RunName.Contains("GenericFixture<", StringComparison.Ordinal))];

        Assert.Equal(2, fixtures.Select(c => c.Expected.RunName).Distinct().Count());
        Assert.All(fixtures, c => Assert.Equal(c.Expected.FullyQualifiedName, TestNames.Open(c.Expected.RunName)));
        Assert.Single(fixtures.Select(c => c.Expected.FullyQualifiedName).Distinct());
    }
}
