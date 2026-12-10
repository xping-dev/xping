// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;
using static Xping.Core.Tests.Rerun.Reruns;

namespace Xping.Core.Tests.Rerun;

public sealed class DotnetTestPlansTests
{
    private static string Clauses(string m) => "FullyQualifiedName=" + m;

    private static RerunPlan Mtp(string[] arguments, params RerunTest[] tests) =>
        Plan(["dotnet", "test", .. arguments], tests, DotnetTestMode.Mtp);

    [Fact]
    public void TheSpecsExampleIsRewrittenAsItSays()
    {
        RerunPlan plan = Plan(
            [
                "dotnet", "test", "Acme.sln", "-c", "Release", "--logger", "trx;LogFileName=/out/r.trx",
                "--logger", "console;verbosity=normal", "--", "RunConfiguration.TreatNoTestsAsError=true",
            ],
            [Test(), Test("Acme.Shop.Tests.PriceTests.Rounds", "2", displayName: "Rounds(qty: 2)")]);

        RerunInvocation invocation = Only(plan);
        Assert.Equal(
            [
                "dotnet", "test", "Acme.sln", "-c", "Release", "--logger", "console;verbosity=normal", "--no-build",
                "--filter",
                "FullyQualifiedName=Acme.Shop.Tests.CartTests.AddsItem|FullyQualifiedName=Acme.Shop.Tests.PriceTests.Rounds",
                "--logger", "trx", "--results-directory", "/r/1", "--", "RunConfiguration.TreatNoTestsAsError=true",
            ],
            invocation.Argv);
        Assert.Equal("/r/1", invocation.ResultsDirectory);
        Assert.False(invocation.CmdSafe);
    }

    [Fact]
    public void AFailedCaseReRunsItsWholeMethod()
    {
        RerunInvocation invocation = Only(VSTest(Test("N.C.Rounds", "2", displayName: "N.C.Rounds(qty: 2)")));

        Assert.Equal(Clauses("N.C.Rounds"), After(invocation, "--filter"));
        Assert.Equal(["fqn:N.C.Rounds#2"], invocation.Keys);
        Assert.Equal(RerunScope.Method, invocation.Scope);
    }

    [Fact]
    public void TwoCasesOfOneMethodShareOneFilter()
    {
        RerunInvocation invocation = Only(VSTest(Test("N.C.Rounds", "2"), Test("N.C.Rounds", "1")));

        Assert.Equal(Clauses("N.C.Rounds"), After(invocation, "--filter"));
        Assert.Equal(["fqn:N.C.Rounds#1", "fqn:N.C.Rounds#2"], invocation.Keys);
    }

    [Fact]
    public void TheRunClassIsUsedForInheritedTests() =>
        Assert.Equal(
            Clauses("N.SqlCart.Saves"),
            After(Only(VSTest(Test("N.CartBase.Saves", concreteClass: "N.SqlCart"))), "--filter"));

    [Theory]
    [InlineData("N.Outer+Inner.Works")]
    [InlineData("N.GenericFixture<Int32>.Works")]
    [InlineData("N.GenericFixture<System.Int32>.Works")]
    public void NestedAndGenericRunNamesAreKeptAsPrinted(string name) =>
        Assert.Equal(Clauses(name), After(Only(VSTest(Test(name))), "--filter"));

    [Fact]
    public void FilterCharactersAreEscaped() =>
        Assert.Equal(
            Clauses(@"N\\\(1\)\&\|\=\!\~.C.M"),
            After(Only(VSTest(Test(@"N\(1)&|=!~.C.M"))), "--filter"));

    [Fact]
    public void MsBuildSeparatorsAreEncodedInVSTestFilters() =>
        Assert.Equal(
            Clauses(@"N%25%3B.F\(%22a%22\)<Int32%2CString>.M"),
            After(Only(VSTest(Test("N%;.F(\"a\")<Int32,String>.M"))), "--filter"));

    [Theory]
    [InlineData("bin/Tests.dll")]
    [InlineData("bin/Tests.EXE")]
    public void DllModeFiltersAreNotMsBuildEncoded(string binary) =>
        Assert.Equal(
            Clauses("N.F<Int32,String>.M"),
            After(Only(Plan(["dotnet", "test", binary], [Test("N.F<Int32,String>.M")])), "--filter"));

    [Fact]
    public void ACustomDisplayNameIsSkipped()
    {
        RerunPlan plan = VSTest(Test("N.C.Adds 1.5 items"));

        Assert.Empty(plan.Invocations);
        Assert.Null(plan.Unavailable);
        Assert.Equal([new RerunSkip("fqn:N.C.Adds 1.5 items", RerunSkipReason.CustomName)], plan.Skipped);
    }

    [Fact]
    public void IndistinctTestsAreSkipped()
    {
        RerunPlan plan = VSTest(Test("N.C.A", indistinct: true), Test("N.C.B"));

        Assert.Equal([new RerunSkip("fqn:N.C.A", RerunSkipReason.Indistinct)], plan.Skipped);
        Assert.Equal(["fqn:N.C.B"], Only(plan).Keys);
    }

    [Theory]
    [InlineData("--filter", "Category=A")]
    [InlineData("--filter=Category=A")]
    [InlineData("--filter:Category=A")]
    [InlineData("--results-directory", "/out")]
    [InlineData("--results-directory=/out")]
    [InlineData("--results-directory:/out")]
    [InlineData("--logger", "trx;LogFileName=/out/r.trx")]
    [InlineData("--logger=junit")]
    [InlineData("--logger:html")]
    [InlineData("-l", "GitHubActions")]
    [InlineData("-l=GitHubActions")]
    [InlineData("-l:GitHubActions")]
    public void TheTeamsFilterResultsDirectoryAndFileLoggersAreReplaced(params string[] options)
    {
        RerunInvocation invocation = Only(Plan(["dotnet", "test", "A.sln", .. options, "-c", "Release"], [Test()]));

        Assert.Equal(
            [
                "dotnet", "test", "A.sln", "-c", "Release", "--no-build", "--filter", Clauses(Adds),
                "--logger", "trx", "--results-directory", "/r/1",
            ],
            invocation.Argv);
    }

    [Theory]
    [InlineData("--logger", "console;verbosity=normal")]
    [InlineData("--logger:Console")]
    [InlineData("-l", "console")]
    public void AConsoleLoggerIsKept(params string[] options) =>
        Assert.Equal(
            ["dotnet", "test", .. options, "--no-build"],
            Only(Plan(["dotnet", "test", .. options], [Test()])).Argv.TakeWhile(a => a != "--filter"));

    [Fact]
    public void RunSettingsArgumentsStayAfterTheSeparator() =>
        Assert.Equal(
            ["/r/1", "--", "MSTest.Parallelize.Workers=1", "--filter"],
            Only(Plan(["dotnet", "test", "--", "MSTest.Parallelize.Workers=1", "--filter"], [Test()])).Argv.TakeLast(4));

    [Fact]
    public void TailResultsDirectoryAndFilterAreDropped()
    {
        string[] dropped = ["RunConfiguration.ResultsDirectory=/out", "RunConfiguration.TestCaseFilter=A=B"];

        Assert.Equal(
            ["/r/1", "--", "RunConfiguration.MaxCpuCount=1"],
            Only(Plan(["dotnet", "test", "--", .. dropped, "RunConfiguration.MaxCpuCount=1"], [Test()])).Argv.TakeLast(3));
        Assert.Equal("/r/1", Only(Plan(["dotnet", "test", "--", .. dropped], [Test()])).Argv[^1]);
    }

    [Fact]
    public void NoBuildIsAddedOnce() =>
        Assert.Single(Only(Plan(["dotnet", "test", "--no-build"], [Test()])).Argv, a => a == "--no-build");

    [Fact]
    public void NoBuildIsNotAddedForADll()
    {
        Assert.DoesNotContain("--no-build", Only(Plan(["dotnet", "test", "bin/Tests.dll"], [Test()])).Argv);

        // The program itself is no test binary.
        Assert.Contains("--no-build", Only(Plan(["dotnet.exe", "test"], [Test()])).Argv);
    }

    [Fact]
    public void BatchesStayWithinTheBudget()
    {
        RerunTest[] tests = [.. Enumerable.Range(0, 1000).Select(i => Test($"Acme.Shop.Tests.CartTests.Adds_{i:0000}"))];

        RerunPlan plan = VSTest(tests);

        Assert.True(plan.Invocations.Count > 5);
        Assert.All(plan.Invocations, i => Assert.InRange(string.Join(' ', i.Argv).Length, 1, 8000));

        // Each batch but the last is full: one more method (under 70 characters) wouldn't fit.
        Assert.All(plan.Invocations.SkipLast(1), i => Assert.InRange(string.Join(' ', i.Argv).Length, 7900, 8000));
        Assert.Equal(tests.Select(t => t.Key), plan.Invocations.SelectMany(i => i.Keys));
    }

    [Fact]
    public void EachInvocationHasItsOwnResultsDirectory()
    {
        RerunPlan plan = VSTest([.. Enumerable.Range(0, 400).Select(i => Test($"Acme.Shop.Tests.CartTests.Adds_{i:000}"))]);

        Assert.Equal(Enumerable.Range(1, plan.Invocations.Count).Select(n => $"/r/{n}"), plan.Invocations.Select(i => i.ResultsDirectory));
        Assert.All(plan.Invocations, i => Assert.Equal(i.ResultsDirectory, After(i, "--results-directory")));
    }

    [Theory]
    [InlineData(DotnetTestMode.VSTest)]
    [InlineData(DotnetTestMode.Mtp)]
    public void ARunNameLongerThanTheBudgetIsSkipped(DotnetTestMode mode)
    {
        string name = "N.C." + new string('B', 8000);
        RerunPlan plan = Plan(["dotnet", "test"], [Test("N.C.A"), Test(name), Test("N.C.C")], mode);

        Assert.Equal([new RerunSkip("fqn:" + name, RerunSkipReason.TooLong)], plan.Skipped);
        Assert.Equal(["fqn:N.C.A", "fqn:N.C.C"], plan.Invocations.SelectMany(i => i.Keys).Distinct());
    }

    [Fact]
    public void AFixtureWithArgumentsGetsItsOwnBatch()
    {
        RerunTest[] tests = [Test("N.A.M"), Test("N.Args('(').M"), Test("N.Args(1).M"), Test("N.Z.M")];

        Assert.Equal(
            ["fqn:N.A.M,fqn:N.Z.M", "fqn:N.Args('(').M", "fqn:N.Args(1).M"],
            VSTest(tests).Invocations.Select(i => string.Join(',', i.Keys)));
        Assert.Equal(6, Mtp([], tests).Invocations.Count);
    }

    [Fact]
    public void MtpGivesOneInvocationPerFilterSyntax()
    {
        RerunPlan plan = Mtp([], Test("N.F<Int32,String>.M"), Test("N.O+I.W"));

        Assert.Equal(RerunRunner.DotnetTestMtp, plan.Runner);
        Assert.Equal(2, plan.Invocations.Count);
        Assert.Equal(
            [
                "dotnet", "test", "--no-build", "--filter", Clauses("N.F<Int32,String>.M") + "|" + Clauses("N.O+I.W"),
                "--report-trx", "--results-directory", "/r/1",
            ],
            plan.Invocations[0].Argv);
        Assert.Equal(
            [
                "dotnet", "test", "--no-build", "--filter-method", "N.F<Int32,String>.M", "N.O+I.W",
                "--report-xunit-junit", "--results-directory", "/r/2",
            ],
            plan.Invocations[1].Argv);
        Assert.Equal(plan.Invocations[0].Keys, plan.Invocations[1].Keys);
    }

    [Fact]
    public void MtpRemovesMultiValueFilterOptions() =>
        Assert.Equal(
            ["dotnet", "test", "--project", "tests/A", "--timeout", "5m", "--no-build"],
            Mtp(
                [
                    "--project", "tests/A", "--filter-class", "N.A", "N.B", "--filter-not-trait=A=B", "C=D",
                    "--filter", "X", "--treenode-filter", "/*", "--results-directory", "/out", "--report-trx",
                    "--report-trx-filename", "r.trx", "--timeout", "5m",
                ],
                Test()).Invocations[0].Argv.TakeWhile(a => a != "--filter"));

    [Fact]
    public void MtpArgumentsStayAfterTheSeparator() =>
        Assert.All(
            Mtp(["--", "--parallel", "none"], Test()).Invocations,
            i => Assert.Equal([i.ResultsDirectory!, "--", "--parallel", "none"], i.Argv.TakeLast(4)));

    [Fact]
    public void MtpOptionsAfterTheSeparatorAreReplacedToo() =>
        Assert.All(
            Mtp(
                ["--", "--results-directory", "/out", "--filter-class", "N.A", "N.B", "--report-trx", "--parallel", "none"],
                Test()).Invocations,
            i => Assert.Equal([i.ResultsDirectory!, "--", "--parallel", "none"], i.Argv.TakeLast(4)));

    [Theory]
    [InlineData("--results-directory", "/out", "tests/A")]
    [InlineData("--results-directory=/out", "tests/A")]
    [InlineData("--filter", "X", "tests/A")]
    [InlineData("--report-trx", "tests/A")]
    [InlineData("--report-trx-filename", "r.trx", "tests/A")]
    public void AProjectAfterARemovedMtpOptionIsKept(params string[] arguments) =>
        Assert.Equal(["dotnet", "test", "tests/A", "--no-build"], Mtp(arguments, Test()).Invocations[0].Argv.Take(4));

    [Theory]
    [InlineData("-p:CollectCoverage=true")]
    [InlineData("--property:CoverletOutput=/out/c.xml")]
    [InlineData("/p:coverletoutputformat=cobertura")]
    [InlineData("-p", "CollectCoverage=true")]
    [InlineData("-p:CollectCoverage=true;CoverletOutput=/out/")]
    public void CoveragePropertiesAreDropped(params string[] options) =>
        Assert.Equal(
            ["dotnet", "test", "A.sln", "--no-build"],
            Only(Plan(["dotnet", "test", .. options, "A.sln"], [Test()])).Argv.Take(4));

    [Theory]
    [InlineData("-p:Version=1")]
    [InlineData("--property", "Version=1")]
    [InlineData("-p")]
    public void OtherPropertiesAreKept(params string[] options) =>
        Assert.Equal(
            ["dotnet", "test", .. options, "--no-build"],
            Only(Plan(["dotnet", "test", .. options], [Test()])).Argv.TakeWhile(a => a != "--filter"));

    [Fact]
    public void OnlyTheCoverageOfAPropertyListIsDropped() =>
        Assert.Equal("-p:Version=1", Only(Plan(["dotnet", "test", "-p:CollectCoverage=true;Version=1"], [Test()])).Argv[2]);

    [Fact]
    public void MtpCoverageOptionsAreDropped() =>
        Assert.Equal(
            ["dotnet", "test", "tests/A", "--no-build"],
            Mtp(
                ["--coverage", "--coverage-output", "/out/c.xml", "--coverage-output-format=xml", "--coverlet", "tests/A"],
                Test()).Invocations[0].Argv.Take(4));

    [Theory]
    [InlineData("-e", @"CHROME_BIN=C:\chrome\chrome.exe")]
    [InlineData("--diag", "log.dll")]
    public void AnOptionsValueIsNoTestBinary(params string[] options) =>
        Assert.Contains("--no-build", Only(Plan(["dotnet", "test", .. options], [Test()])).Argv);

    [Theory]
    [InlineData("N.C.Loads appsettings.json", null)]
    [InlineData("N.Base.Loads appsettings.json", "N.SqlCart")]
    public void ACustomNameWithADotIsSkipped(string name, string? concreteClass) =>
        Assert.Equal(
            RerunSkipReason.CustomName, Assert.Single(VSTest(Test(name, concreteClass: concreteClass)).Skipped).Reason);

    [Theory]
    [InlineData("N.F<Int32, String>.M")]
    [InlineData("N.Fixture(1, \"a b\").M")]
    public void FixtureArgumentsMayHoldSpaces(string name) => Assert.Empty(VSTest(Test(name)).Skipped);

    [Fact]
    public void TestModulesGetNoNoBuild() =>
        Assert.All(
            Mtp(["--test-modules", "**/*Tests.dll"], Test()).Invocations,
            i => Assert.DoesNotContain("--no-build", i.Argv));

    [Fact]
    public void DuplicateKeysMergeTheSameWayInAnyOrder()
    {
        RerunTest first = Test("N.A.M", key: "fp:x", concreteClass: "N.Z");
        RerunTest second = Test("N.A.M", key: "fp:x");
        RerunTest third = Test("N.B.M", key: "fp:x");

        foreach (RerunTest[] order in (RerunTest[][])[[first, second, third], [third, second, first], [second, third, first]])
            Assert.Equal(Clauses("N.A.M"), After(Only(VSTest(order)), "--filter"));

        Assert.Equal(
            [new RerunSkip("fp:x", RerunSkipReason.Indistinct)],
            VSTest(second, third with { Indistinct = true }).Skipped);
    }
}
