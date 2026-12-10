// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §7: MSBuild files and solutions.</summary>
public sealed class BuildFileTests
{
    private const string Props = "Directory.Build.props";
    private const string Csproj = "tests/Shop.Tests/Shop.Tests.csproj";

    [Theory]
    [InlineData("<IsTestProject>false</IsTestProject>")]
    [InlineData("<istestproject> False </istestproject>")]
    public void IsTestProjectFalseFires(string head)
    {
        Finding finding = Assert.Single(MSBuild("<IsTestProject>true</IsTestProject>", head, Csproj));

        Assert.Equal("testProjectDisabled", finding.Evidence[0].Kind);
        Assert.StartsWith("Test project disabled: `IsTestProject` set to `", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnIsTestProjectFalseAlreadyOnBaseIsSilent() =>
        Assert.Empty(MSBuild("<IsTestProject>false</IsTestProject>", "<IsTestProject>FALSE</IsTestProject><X>1</X>"));

    [Theory]
    [InlineData("80", "60")]
    [InlineData("80,70", "80,60")]
    [InlineData("80,70", "90,60")]
    [InlineData("80%2c70", "80,60")]
    [InlineData("80", "79.5")]
    public void AThresholdComponentLoweredFires(string old, string @new)
    {
        Finding finding = Assert.Single(MSBuild(Threshold(old), Threshold(@new)));

        Assert.Equal("coverageThresholdLowered", finding.Evidence[0].Kind);
        Assert.Equal($"Coverage threshold lowered from `{old}` to `{@new}`.", finding.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<Threshold></Threshold>")]
    public void ARemovedThresholdFiresOnBase(string head)
    {
        Finding finding = Assert.Single(MSBuild(Threshold("80"), head));

        Assert.Equal("Coverage threshold `80` removed.", finding.Message);
        Assert.Equal(LocationSide.Base, finding.PrimaryLocation!.Side);
    }

    [Theory]
    [InlineData("80", "90")]
    [InlineData("80", "80.0")]
    [InlineData("80,70", "80,75")]
    [InlineData("$(Min)", "60")]
    [InlineData("80", "$(Min)")]
    public void AThresholdRaisedIsSilent(string old, string @new) => Assert.Empty(MSBuild(Threshold(old), Threshold(@new)));

    [Fact]
    public void TheLastValueCounts() =>
        Assert.Empty(MSBuild(Threshold("90") + Threshold("80"), Threshold("10") + Threshold("80")));

    [Fact]
    public void AFilterPropertyFires()
    {
        Assert.Equal(["testFilterAdded"], Xp010.Kinds(MSBuild("", "<vstesttestcasefilter>a</vstesttestcasefilter>")));
        Assert.Equal(
            ["testFilterChanged"],
            Xp010.Kinds(MSBuild("<VSTestTestCaseFilter>a</VSTestTestCaseFilter>", "<VSTestTestCaseFilter>b</VSTestTestCaseFilter>")));
        Assert.Empty(MSBuild("<VSTestTestCaseFilter>a</VSTestTestCaseFilter>", ""));
    }

    [Theory]
    [InlineData("--filter-class A", "testFilterAdded", "Test filter added to `TestingPlatformCommandLineArguments`: `--filter-class A`.")]
    [InlineData("--list-tests", "testsSkipped", "Tests skipped on `TestingPlatformCommandLineArguments`: `--list-tests`.")]
    [InlineData("--ignore-exit-code 8", "failuresIgnored", "Test failures ignored on `TestingPlatformCommandLineArguments`: `--ignore-exit-code`.")]
    public void PlatformArgumentsAreReadAsFlags(string arguments, string kind, string message)
    {
        Finding finding = Assert.Single(MSBuild(
            "<TestingPlatformCommandLineArguments>--report-trx</TestingPlatformCommandLineArguments>",
            $"<TestingPlatformCommandLineArguments>--report-trx {arguments}</TestingPlatformCommandLineArguments>"));

        Assert.Equal((kind, message), (finding.Evidence[0].Kind, finding.Message));
        Assert.Equal("TestingPlatformCommandLineArguments", Xp010.Text(finding.Evidence[0], "setting"));
    }

    [Fact]
    public void AFlagAddedToAnEarlierPlatformArgumentsDefinitionFires()
    {
        string appended = "\n" + Arguments("$(TestingPlatformCommandLineArguments) --coverage");
        Finding finding = Assert.Single(MSBuild(
            Arguments("--report-trx") + appended,
            Arguments("--report-trx --ignore-exit-code 2") + appended));

        Assert.Equal("failuresIgnored", finding.Evidence[0].Kind);
        Assert.Equal(3, finding.PrimaryLocation!.Span!.Line);
    }

    [Fact]
    public void AFlagMovedBetweenPlatformArgumentsDefinitionsIsSilent() =>
        Assert.Empty(MSBuild(
            Arguments("--ignore-exit-code 2") + Arguments("$(TestingPlatformCommandLineArguments) --coverage"),
            Arguments("--coverage") + Arguments("$(TestingPlatformCommandLineArguments) --ignore-exit-code 2")));

    [Fact]
    public void APropertyOutsideAPropertyGroupIsNotRead() =>
        Assert.Empty(Xp010.Run(Xp010.Modified(Props, "<Project/>", "<Project><ItemGroup><IsTestProject>false</IsTestProject></ItemGroup></Project>")));

    [Fact]
    public void ANamespaceAndATargetAreRead() =>
        Assert.Single(Xp010.Run(Xp010.Modified(
            Props, "<Project/>",
            "<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"><Target><PropertyGroup><IsTestProject>false</IsTestProject></PropertyGroup></Target></Project>")));

    [Fact]
    public void ACsprojDeletedIsNotCompared() => Assert.Empty(Xp010.Run(Xp010.Deleted(Csproj, Project(Threshold("80")))));

    [Fact]
    public void AnAddedCsprojIsNotCompared() =>
        Assert.Empty(Xp010.Run(Xp010.Added("src/Testing/Testing.csproj", Project("<IsTestProject>false</IsTestProject>"))));

    [Fact]
    public void PropsCompareWithAnEmptySide()
    {
        Assert.Equal(["testProjectDisabled"], Xp010.Kinds(Xp010.Run(Xp010.Added(Props, Project("<IsTestProject>false</IsTestProject>")))));
        Assert.Equal(["coverageThresholdLowered"], Xp010.Kinds(Xp010.Run(Xp010.Deleted(Props, Project(Threshold("80"))))));
    }

    [Theory]
    [InlineData(".sln")]
    [InlineData(".slnx")]
    [InlineData(".slnf")]
    public void ARemovedTestProjectFires(string extension)
    {
        string path = "Shop" + extension;
        Finding finding = Assert.Single(Xp010.Run(Xp010.Modified(path, Solution(extension, "src/Shop/Shop.csproj", Csproj), Solution(extension, "src/Shop/Shop.csproj"))));

        Assert.Equal("testProjectRemoved", finding.Evidence[0].Kind);
        Assert.Equal($"Test project `{Csproj}` removed from the solution.", finding.Message);
        Assert.Equal(LocationSide.Base, finding.PrimaryLocation!.Side);
        Assert.Contains("Shop.Tests.csproj", Xp010.Text(finding.Evidence[0], "text"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Shop.sln", "Shop.Test/Shop.Test.csproj")]
    [InlineData("Shop.sln", "qa.tests/Shop.Checks.csproj")]
    [InlineData("build/Shop.sln", "../src/ShopTests.fsproj")]
    public void ATestProjectIsKnownByName(string solution, string project) =>
        Assert.Single(Xp010.Run(Xp010.Modified(solution, Solution(".sln", project), "")));

    [Theory]
    [InlineData("src/Shop/Shop.csproj")]
    [InlineData("src/Latest/Latest.csproj")]
    [InlineData("tests")]
    [InlineData("../tests/Shop.Tests.csproj")]
    public void ANonTestProjectRemovedIsSilent(string project) =>
        Assert.Empty(Xp010.Run(Xp010.Modified("Shop.sln", Solution(".sln", project), "")));

    [Fact]
    public void AProjectMovedToAnotherChangedSolutionIsSilent() =>
        Assert.Empty(Xp010.Run(
            Xp010.Modified("build/Shop.sln", Solution(".sln", "..\\tests\\Shop.Tests\\Shop.Tests.csproj"), ""),
            Xp010.Added("Tests.slnx", Solution(".slnx", Csproj))));

    [Fact]
    public void ADeletedSolutionRemovesItsTestProjects() =>
        Assert.Equal(["testProjectRemoved"], Xp010.Kinds(Xp010.Run(Xp010.Deleted("Shop.slnx", Solution(".slnx", Csproj)))));

    [Fact]
    public void ARenamedProjectFolderIsSilent()
    {
        const string Moved = "qa/Shop.Tests/Shop.Tests.csproj";
        ChangedFile solution = Xp010.Modified("Shop.sln", Solution(".sln", Csproj), Solution(".sln", Moved));

        Assert.Empty(Xp010.Run(solution, Xp010.Renamed(Csproj, Moved, Project(""), Project(""))));
        Assert.Single(Xp010.Run(solution));
    }

    [Fact]
    public void ADeletedProjectIsXP003s() =>
        Assert.Empty(Xp010.Run(
            Xp010.Modified("Shop.sln", Solution(".sln", Csproj), ""),
            Xp010.Deleted(Csproj, Project(""))));

    [Fact]
    public void AnUnreadableSolutionIsSilent()
    {
        string old = Solution(".slnx", Csproj);

        Assert.Empty(Xp010.Run(Xp010.Modified("Shop.slnx", old, "<Solution>")));
        Assert.Empty(Xp010.Run(Xp010.Modified("Shop.slnx", "<Solution>", "<Solution/>")));
    }

    private static IReadOnlyList<Finding> MSBuild(string old, string @new, string path = Props) =>
        Xp010.Run(Xp010.Modified(path, Project(old), Project(@new)));

    private static string Project(string properties) => $"<Project>\n  <PropertyGroup Condition=\"'$(CI)' != ''\">\n    {properties}\n  </PropertyGroup>\n</Project>\n";

    private static string Arguments(string value) => $"<TestingPlatformCommandLineArguments>{value}</TestingPlatformCommandLineArguments>";

    private static string Threshold(string value) => $"<Threshold>{value}</Threshold>";

    private static string Solution(string extension, params string[] projects) => extension switch
    {
        ".slnx" => $"<Solution>\n{Lines(projects, p => $"<Project Path=\"{p}\" />")}\n</Solution>",
        ".slnf" => $"{{ \"solution\": {{ \"projects\": [\n{Lines(projects, p => $"\"{p}\",")}\n], \"path\": \"All.sln\" }} }}",
        _ => Lines(projects, p => $"Project(\"{{9A19103F-16F7-4668-BE54-9A1E7A4F7556}}\") = \"X\", \"{p}\", \"{{33333333-3333-3333-3333-333333333333}}\"\nEndProject"),
    };

    private static string Lines(string[] items, Func<string, string> line) => string.Join('\n', items.Select(line));
}
