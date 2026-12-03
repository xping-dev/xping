// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Changes;

public sealed class FileClassifierTests
{
    internal static ClassificationOptions Options(
        string[]? tests = null, string[]? production = null, string[]? snapshots = null, params string[] languages) =>
        new(
            new AnalysisConfig(
                tests is null ? null : Globs(tests),
                production is null ? null : Globs(production),
                snapshots is null ? AnalysisConfig.Default.Snapshots : Globs(snapshots)),
            new HashSet<string>(languages.Length == 0 ? ["csharp"] : languages, StringComparer.Ordinal));

    private static GlobPattern[] Globs(string[] patterns) => [.. patterns.Select(p => GlobPattern.TryParse(p, out _)!)];

    private static FileRole Role(string path, ClassificationOptions? options = null) =>
        FileClassifier.Classify(path, options ?? Options());

    [Fact]
    public void EachLanguageComesFromItsExtension()
    {
        Assert.Equal("csharp", FileClassifier.LanguageOf("src/A.cs"));
        Assert.Equal("csharp", FileClassifier.LanguageOf("src/A.CS"));
        Assert.Equal("java", FileClassifier.LanguageOf("src/A.java"));
        Assert.Equal("python", FileClassifier.LanguageOf("a.py"));
        foreach (string ext in new[] { "js", "jsx", "mjs", "cjs" })
            Assert.Equal("javascript", FileClassifier.LanguageOf($"web/a.{ext}"));
        foreach (string ext in new[] { "ts", "tsx", "mts", "Cts" })
            Assert.Equal("typescript", FileClassifier.LanguageOf($"web/a.{ext}"));
        Assert.Equal("other", FileClassifier.LanguageOf("main.go"));
        Assert.Equal("other", FileClassifier.LanguageOf("Makefile"));
        Assert.Equal("other", FileClassifier.LanguageOf("a.cs/readme"));
    }

    [Fact]
    public void ABuiltInTestNeedsAnAnalyzedLanguage()
    {
        Assert.Equal(FileRole.Production, Role("tests/test_cart.py"));
        Assert.Equal(FileRole.Test, Role("tests/test_cart.py", Options(languages: ["csharp", "python"])));
        Assert.Equal(FileRole.Production, Role("src/CartTest.java"));
    }

    [Fact]
    public void TestFoldersMatchBySegment()
    {
        Assert.Equal(FileRole.Test, Role("tests/Shared/Builders.cs"));
        Assert.Equal(FileRole.Test, Role("src/Acme.UnitTests/Cart.cs"));
        Assert.Equal(FileRole.Test, Role("web/__tests__/Cart.cs"));
        Assert.Equal(FileRole.Test, Role("TEST/Cart.cs"));
        Assert.Equal(FileRole.Test, Role("Specs/Cart.cs"));
        Assert.Equal(FileRole.Test, Role("src/IntegrationTests/Cart.cs"));
        Assert.Equal(FileRole.Test, Role("src/Acme.Tests/Cart.cs"));
        Assert.Equal(FileRole.Test, Role("src/cart-tests/Cart.cs"));
        Assert.Equal(FileRole.Test, Role("src/cart_test/Cart.cs"));
        Assert.Equal(FileRole.Production, Role("src/Latest/Cart.cs"));
        Assert.Equal(FileRole.Production, Role("src/contest/Cart.cs"));
        Assert.Equal(FileRole.Production, Role("src/tests.cs"));
        Assert.Equal(FileRole.Production, Role("tests.cs"));
    }

    [Fact]
    public void TestFileNamesMatchPerLanguage()
    {
        ClassificationOptions all = Options(languages: ["csharp", "java", "python", "javascript", "typescript"]);

        Assert.Equal(FileRole.Test, Role("src/CartTest.cs", all));
        Assert.Equal(FileRole.Test, Role("src/CartTests.cs", all));
        Assert.Equal(FileRole.Production, Role("src/Cartests.cs", all));
        Assert.Equal(FileRole.Test, Role("src/CartTest.java", all));
        Assert.Equal(FileRole.Test, Role("src/CartTests.java", all));
        Assert.Equal(FileRole.Test, Role("src/CartIT.java", all));
        Assert.Equal(FileRole.Production, Role("src/CartIt.java", all));
        Assert.Equal(FileRole.Test, Role("src/test_cart.py", all));
        Assert.Equal(FileRole.Test, Role("src/cart_test.py", all));
        Assert.Equal(FileRole.Production, Role("src/cart.py", all));
        Assert.Equal(FileRole.Test, Role("web/cart.test.js", all));
        Assert.Equal(FileRole.Test, Role("web/cart.spec.tsx", all));
        Assert.Equal(FileRole.Production, Role("web/cart.js", all));
        Assert.Equal(FileRole.Production, Role("src/CartTest.py", all));
    }

    [Fact]
    public void PipelineTestConfigAndBuildFilesAreBuiltIn()
    {
        Assert.Equal(FileRole.Pipeline, Role(".github/workflows/ci.yml"));
        Assert.Equal(FileRole.Pipeline, Role(".github/workflows/ci.yaml"));
        Assert.Equal(FileRole.Pipeline, Role(".github/actions/setup/action.yml"));
        Assert.Equal(FileRole.Pipeline, Role(".gitlab-ci.yml"));
        Assert.Equal(FileRole.Pipeline, Role("ci/build.gitlab-ci.yml"));
        Assert.Equal(FileRole.Pipeline, Role(".gitlab/ci/test.yaml"));
        Assert.Equal(FileRole.Pipeline, Role("azure-pipelines.yml"));
        Assert.Equal(FileRole.Pipeline, Role("build/azure-pipelines-pr.yaml"));
        Assert.Equal(FileRole.Pipeline, Role(".azuredevops/pr.yml"));
        Assert.Equal(FileRole.Production, Role(".github/workflows/nested/ci.yml"));

        Assert.Equal(FileRole.TestConfig, Role("tests/ci.runsettings"));
        Assert.Equal(FileRole.TestConfig, Role("legacy.testsettings"));
        Assert.Equal(FileRole.TestConfig, Role("tests/Acme.Tests/xunit.runner.json"));
        Assert.Equal(FileRole.TestConfig, Role("testconfig.json"));

        Assert.Equal(FileRole.Build, Role("src/Acme/Acme.csproj"));
        Assert.Equal(FileRole.Build, Role("Directory.Build.props"));
        Assert.Equal(FileRole.Build, Role("Directory.Packages.targets"));
        Assert.Equal(FileRole.Build, Role("Acme.slnx"));
        Assert.Equal(FileRole.Build, Role("global.json"));
    }

    [Fact]
    public void TheRootXpingFileIsTestConfig()
    {
        Assert.Equal(FileRole.TestConfig, Role(".xping.yml"));
        Assert.Equal(FileRole.Production, Role("src/.xping.yml"));
        Assert.Equal(FileRole.Production, Role(".xping.yaml"));
    }

    [Fact]
    public void BuiltInRoleIgnoresGlobs()
    {
        Assert.Equal(FileRole.Pipeline, FileClassifier.BuiltInRole(".github/workflows/ci.yml"));
        Assert.Equal(FileRole.TestConfig, FileClassifier.BuiltInRole(".xping.yml"));
        Assert.Equal(FileRole.Build, FileClassifier.BuiltInRole("a/b.csproj"));
        Assert.Null(FileClassifier.BuiltInRole("tests/CartTests.cs"));
        Assert.Null(FileClassifier.BuiltInRole("src/Cart.cs"));
        Assert.Null(FileClassifier.BuiltInRole("tests/ci.yml"));
    }

    [Fact]
    public void AWorkflowRenamedIntoAGlobTestFolderStaysPipeline()
    {
        ClassificationOptions options = Options(tests: ["tests/**"]);

        Assert.Equal(FileRole.Test, FileClassifier.Classify("tests/ci.yml", options));
        Assert.Equal(FileRole.Pipeline, FileClassifier.Classify("tests/ci.yml", ".github/workflows/ci.yml", options));
    }

    [Fact]
    public void TestGlobsAddToTheBuiltInClassification()
    {
        ClassificationOptions options = Options(tests: ["qa/**"]);

        Assert.Equal(FileRole.Test, Role("qa/CartChecks.cs", options));
        Assert.Equal(FileRole.Test, Role("qa/cart.feature", options));
        Assert.Equal(FileRole.Test, Role("tests/Cart.cs", options));
        Assert.Equal(FileRole.Production, Role("src/Cart.cs", options));
    }

    [Fact]
    public void ProductionGlobsNeverReclassifyATest()
    {
        ClassificationOptions options = Options(production: ["**"]);

        Assert.Equal(FileRole.Test, Role("tests/CartTests.cs", options));
        Assert.Equal(FileRole.Production, Role("src/Cart.cs", options));
    }

    [Fact]
    public void SnapshotsWinOverTestGlobs()
    {
        ClassificationOptions options = Options(tests: ["qa/**"]);

        Assert.Equal(FileRole.Snapshot, Role("qa/Cart.verified.txt", options));
        Assert.Equal(FileRole.Snapshot, Role("qa/__snapshots__/cart.js.snap", options));
    }

    [Fact]
    public void GlobsNeverTakePipelineTestConfigOrBuildFiles()
    {
        ClassificationOptions options = Options(tests: ["**"], production: ["**"], snapshots: ["tests/**", "**"]);

        Assert.Equal(FileRole.Pipeline, Role(".github/workflows/ci.yml", options));
        Assert.Equal(FileRole.TestConfig, Role("tests/ci.runsettings", options));
        Assert.Equal(FileRole.Build, Role("tests/Acme.Tests.csproj", options));
    }

    [Fact]
    public void ABuiltInTestIsNeverASnapshotFile()
    {
        Assert.Equal(FileRole.Test, Role("tests/CartTests.cs"));
        Assert.Equal(FileRole.Snapshot, Role("tests/Snapshots/Foo.verified.cs"));
        Assert.Equal(FileRole.Snapshot, Role("tests/CartTests.cs", Options(snapshots: ["tests/**"])));
    }

    [Fact]
    public void WithoutProductionGlobsEveryFileLeftIsProduction()
    {
        Assert.Equal(FileRole.Production, Role("README.md"));
        Assert.Equal(FileRole.Production, Role("src/Cart.cs"));
    }

    [Fact]
    public void WithProductionGlobsTheRestIsOther()
    {
        ClassificationOptions options = Options(production: ["src/**"]);

        Assert.Equal(FileRole.Production, Role("src/Cart.cs", options));
        Assert.Equal(FileRole.Other, Role("README.md", options));
        Assert.Equal(FileRole.Other, Role("docs/Cart.cs", options));
    }
}
