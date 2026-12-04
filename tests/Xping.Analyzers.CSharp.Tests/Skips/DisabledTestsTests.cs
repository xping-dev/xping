// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests.Skips;

/// <summary>Spec 015 §10–§11: tests commented out, compiled out, or with their attribute removed.</summary>
public sealed class DisabledTestsTests
{
    private const string Test = """
            [Fact]
            public void Syncs()
            {
                var order = Order.Sample();
                Assert.True(order.IsValid);
            }
        """;

    [Fact]
    public void ACommentedOutTestKeepsItsBodyHashAndFingerprint()
    {
        TestFacts live = Assert.Single(Analyze(null, Class("// xping:fp 3f2b9c1e\n" + Test)).Tests);
        TestFacts disabled = Assert.Single(Analyze(null, Class(Commented("// xping:fp 3f2b9c1e\n" + Test))).Tests);

        Assert.Equal(DisabledHow.CommentedOut, disabled.Disabled?.How);
        Assert.Equal("Acme.Tests.SyncTests.Syncs", disabled.Name);
        Assert.Equal("3f2b9c1e", disabled.Fingerprint);
        Assert.Equal(live.Body, disabled.Body, (a, b) => a!.Hash == b!.Hash && a.Tokens.SequenceEqual(b.Tokens));
        Assert.Null(disabled.Framework);
        Assert.Empty(disabled.Assertions);
    }

    [Fact]
    public void ACommentedOutTestSpansFromTheSlashesOfItsFirstLine()
    {
        TestFacts disabled = Assert.Single(Analyze(null, Class(Commented(Test))).Tests);

        // Class() puts the test's first line on line 8, indented four; `// }` ends it.
        Assert.Equal(new Span { Line = 8, Column = 5, EndLine = 13, EndColumn = 9 }, disabled.Span);
    }

    [Fact]
    public void AProseLineAboveACommentedTestIsSkipped()
    {
        TestFacts disabled = Assert.Single(Analyze(null, Class(Commented("// TODO: re-enable after #123\n" + Test))).Tests);

        Assert.Equal(DisabledHow.CommentedOut, disabled.Disabled?.How);
        Assert.Equal(9, disabled.Span.Line);
    }

    [Fact]
    public void AMarkerAboveACommentedTestStaysAttached()
    {
        string source = Class(Commented("xping:ignore XP003: moved to the integration suite\n" + Test) + """

                    [Fact]
                    public void Live()
                    {
                        Assert.True(true);
                    }
            """);

        IReadOnlyList<TestFacts> tests = Analyze(null, source).Tests;

        TestFacts disabled = Assert.Single(tests, t => t.Disabled is not null);
        SuppressionFact suppression = Assert.Single(disabled.Suppressions);
        Assert.Equal(["XP003"], suppression.Rules);
        Assert.Equal("moved to the integration suite", suppression.Reason);
        Assert.Equal(8, disabled.Span.Line);

        // The commented test owns its lines, so its marker is not the live test's too.
        Assert.Empty(Assert.Single(tests, t => t.Disabled is null).Suppressions);
    }

    [Fact]
    public void AMarkerStaysAttachedAcrossAProseLine()
    {
        string source = Class(Commented("xping:ignore XP003: retired\nTODO: delete after Q3\n" + Test));

        TestFacts disabled = Assert.Single(Analyze(null, source).Tests);

        Assert.Equal(DisabledHow.CommentedOut, disabled.Disabled?.How);
        Assert.Equal(["XP003"], Assert.Single(disabled.Suppressions).Rules);
        Assert.Equal(8, disabled.Span.Line);
    }

    [Fact]
    public void AStringLineThatStartsWithABlockCommentDoesNotStopTheScan()
    {
        // `/* header` is text in a verbatim string, with no `*/` after it in the file.
        string source = Class("        private const string Sql = @\"\n/* header\n\";\n\n" + Commented(Test));

        TestFacts disabled = Assert.Single(Analyze(null, source).Tests);

        Assert.Equal(DisabledHow.CommentedOut, disabled.Disabled?.How);
    }

    [Fact]
    public void ATestWithItsClassMarkerRemovedGetsNoFingerprintDiagnostics()
    {
        const string Old = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace Acme.Tests;

            [TestClass]
            public class SyncTests
            {
                [TestMethod]
                [TestFingerprint(Ids.First)]
                public void First() { }
            }
            """;

        FileFacts facts = new CSharpTestAnalyzer().Analyze(
            new SourceFilePair("Tests.cs", null, FileChangeStatus.Modified, "csharp", Old, Old.Replace("[TestClass]\n", string.Empty, StringComparison.Ordinal)),
            TestContext.Current.CancellationToken);

        Assert.Equal(DisabledHow.AttributeRemoved, Assert.Single(facts.New!.Tests).Disabled?.How);
        Assert.Empty(facts.Diagnostics);
    }

    [Fact]
    public void AMarkerOfACommentedTestDoesNotReachTheLiveTestInTheScan()
    {
        string source = Class(Commented("xping:fp 3f2b9c1e\n" + Test) + """

                    [Fact]
                    public void Live()
                    {
                        Assert.True(true);
                    }
            """);

        DiscoveredTest live = Assert.Single(CSharpTestDiscovery.Discover("Tests.cs", source, TestContext.Current.CancellationToken).Tests);

        Assert.Null(live.Fingerprint);
        Assert.Empty(live.Markers);
    }

    [Fact]
    public void AMarkerOfACommentedTestDoesNotReachTheLiveTestAcrossADocComment()
    {
        // No blank line: the doc comment sits right under the commented test.
        string source = Class(Commented("xping:fp 3f2b9c1e\n" + Test) + "\n" + """
                    /// <summary>The live one.</summary>
                    [Fact]
                    public void Live()
                    {
                        Assert.True(true);
                    }
            """);

        DiscoveredTest live = Assert.Single(CSharpTestDiscovery.Discover("Tests.cs", source, TestContext.Current.CancellationToken).Tests);

        Assert.Null(live.Fingerprint);
        Assert.Empty(live.Markers);
    }

    [Fact]
    public void ALiveMarkerBelowADocCommentDoesNotPickUpTheCommentedTestsMarker()
    {
        string source = Class(Commented("xping:fp 3f2b9c1e\n" + Test) + "\n" + """
                    /// <summary>The live one.</summary>
                    // xping:fp 7a1d0e44
                    [Fact]
                    public void Live()
                    {
                        Assert.True(true);
                    }
            """);

        DiscoveredTest live = Assert.Single(CSharpTestDiscovery.Discover("Tests.cs", source, TestContext.Current.CancellationToken).Tests);

        Assert.Equal("7a1d0e44", live.Fingerprint);
        Assert.False(live.FingerprintConflict);
    }

    [Fact]
    public void AHalfCommentedTestIsNothing()
    {
        string half = string.Join('\n', Commented(Test).Split('\n')[..^1]);

        Assert.Empty(Analyze(null, Class(half)).Tests);
    }

    [Fact]
    public void ACommentedCopyOfALiveTestIsNotWritten()
    {
        TestFacts test = Assert.Single(Analyze(null, Class(Commented(Test) + "\n\n" + Test)).Tests);

        Assert.Null(test.Disabled);
    }

    [Fact]
    public void CommentedStatementsInABodyAreNotTests()
    {
        string source = Class("""
                    [Fact]
                    public void Live()
                    {
                        // [Fact]
                        // public void Inner() { }
                        Assert.True(true);
                    }
            """);

        Assert.Null(Assert.Single(Analyze(null, source).Tests).Disabled);
    }

    [Fact]
    public void ACommentedTestOutsideAClassIsNothing() =>
        Assert.Empty(Analyze(null, "using Xunit;\n\nnamespace Acme.Tests;\n\n" + Commented(Test) + "\n").Tests);

    [Fact]
    public void AWholeCommentedFileKeepsItsNamespace()
    {
        string file = Commented("using Xunit;\n\nnamespace Acme.Gone;\n\npublic class GoneTests\n{\n" + Test + "\n}");

        TestFacts disabled = Assert.Single(Analyze(null, file + "\n").Tests);

        Assert.Equal("Acme.Gone.GoneTests.Syncs", disabled.Name);
    }

    [Theory]
    [InlineData("false", true)]
    [InlineData("A && !A", true)]
    [InlineData("!(A || !A)", true)]
    [InlineData("A == !A", true)]
    [InlineData("DISABLED", false)]
    [InlineData("A || !A", false)]
    [InlineData("!DEBUG", false)]
    public void OnlyConstantFalseRegionsAreCompiledOut(string condition, bool compiledOut)
    {
        TestFacts test = Assert.Single(Analyze(null, Class($"#if {condition}\n{Test}\n#endif")).Tests);

        Assert.Equal(compiledOut ? DisabledHow.Preprocessor : null, test.Disabled?.How);
    }

    [Fact]
    public void AnElseOrElifRuledOutByEarlierBranchesIsCompiledOut()
    {
        string source = Class($"#if true\n#elif A\n{Test}\n#else\n{Test.Replace("Syncs", "Other", StringComparison.Ordinal)}\n#endif");

        IReadOnlyList<TestFacts> tests = Analyze(null, source).Tests;

        Assert.Equal(2, tests.Count);
        Assert.All(tests, t => Assert.Equal(DisabledHow.Preprocessor, t.Disabled?.How));
    }

    [Fact]
    public void ANestedConstantFalseBranchIsReadOnce()
    {
        TestFacts test = Assert.Single(Analyze(null, Class($"#if false\n#if NET8_0\n{Test}\n#endif\n#if false\n#endif\n#endif")).Tests);

        Assert.Equal(DisabledHow.Preprocessor, test.Disabled?.How);
    }

    [Fact]
    public void ARegionInsideAnOuterSymbolBranchIsNamedFromTheClassAroundIt()
    {
        // The class is live only with NET8_0 defined: disabled text in the tree with no symbols.
        string guarded = $"#if NET8_0\n    public class Net8Tests\n    {{\n#if false\n{Test}\n#endif\n    }}\n#endif";

        TestFacts top = Assert.Single(Analyze(null, $"using Xunit;\n\nnamespace Acme;\n\n{guarded}\n").Tests);
        TestFacts nested = Assert.Single(Analyze(null, Class(guarded)).Tests);

        Assert.Equal(DisabledHow.Preprocessor, top.Disabled?.How);
        Assert.Equal("Acme.Net8Tests.Syncs", top.Name);
        Assert.Equal("Acme.Tests.SyncTests+Net8Tests.Syncs", nested.Name);
    }

    [Fact]
    public void ARegionThatStartsInAMethodGivesNothing()
    {
        string source = Class("""
                    [Fact]
                    public void Live()
                    {
                        Assert.True(true);
            #if false
                    }

                    [Fact]
                    public void Inside()
                    {
                        Assert.True(true);
            #endif
                    }
            """);

        Assert.Null(Assert.Single(Analyze(null, source).Tests).Disabled);
    }

    [Theory]
    [InlineData(12, true)]
    [InlineData(13, false)]
    public void MoreThanTwelveSymbolsIsNotConstantFalse(int symbols, bool compiledOut)
    {
        string others = string.Concat(Enumerable.Range(1, symbols - 1).Select(i => $" && S{i}"));

        IReadOnlyList<TestFacts> tests = Analyze(null, Class($"#if A && !A{others}\n{Test}\n#endif")).Tests;

        // With 13 symbols the branch is inactive in both P4 trees and not constant-false: lost.
        Assert.Equal(compiledOut ? 1 : 0, tests.Count);
    }

    [Fact]
    public void ARemovedAttributeNeedsTheOldTest()
    {
        string without = Class(Test.Replace("[Fact]", string.Empty, StringComparison.Ordinal));

        Assert.Equal(DisabledHow.AttributeRemoved, Assert.Single(Analyze(Class(Test), without).Tests).Disabled?.How);
        Assert.Empty(Analyze(null, without).Tests);
        Assert.Empty(Analyze(without, without).Tests);

        // A renamed file compares with its old text.
        FileFacts renamed = new CSharpTestAnalyzer().Analyze(
            new SourceFilePair("New.cs", "Old.cs", FileChangeStatus.Renamed, "csharp", Class(Test), without),
            TestContext.Current.CancellationToken);
        Assert.Equal(DisabledHow.AttributeRemoved, Assert.Single(renamed.New!.Tests).Disabled?.How);
    }

    [Theory]
    [InlineData("Syncs();")]
    [InlineData("this.Syncs();")]
    [InlineData("Action run = Syncs;")]
    [InlineData("var name = nameof(Syncs);")]
    public void ACalledMethodIsAHelperNotADisabledTest(string reference)
    {
        string helper = Test.Replace("[Fact]", string.Empty, StringComparison.Ordinal);
        string caller = $$"""

                    [Fact]
                    public void Caller()
                    {
                        {{reference}}
                    }
            """;

        IReadOnlyList<TestFacts> tests = Analyze(Class(Test + caller), Class(helper + caller)).Tests;

        Assert.Null(Assert.Single(tests).Disabled);
    }

    [Fact]
    public void OverloadsAreNotARemovedAttribute()
    {
        string overloads = Test.Replace("[Fact]", string.Empty, StringComparison.Ordinal)
            + "\n        public void Syncs(int count) { }";

        Assert.Empty(Analyze(Class(Test), Class(overloads)).Tests);
    }

    [Fact]
    public void ARemovedTestClassDisablesItsTests()
    {
        const string Old = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace Acme.Tests;

            [TestClass]
            public class SyncTests
            {
                [TestMethod]
                public void First() { }

                [TestMethod]
                public void Second() { }
            }
            """;

        IReadOnlyList<TestFacts> tests = Analyze(Old, Old.Replace("[TestClass]\n", string.Empty, StringComparison.Ordinal)).Tests;

        Assert.Equal(["Acme.Tests.SyncTests.First", "Acme.Tests.SyncTests.Second"], tests.Select(t => t.Name));
        Assert.All(tests, t =>
        {
            Assert.Equal(DisabledHow.AttributeRemoved, t.Disabled?.How);
            Assert.Null(t.Framework);
        });
    }

    [Theory]
    [InlineData("public abstract class SyncTests")]
    [InlineData("public class SyncTests")]
    public void ATestClassStillRunByAMarkedClassStaysLive(string declaration)
    {
        string old = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace Acme.Tests;

            [TestClass]
            {{declaration}}
            {
                [TestMethod]
                public void First() { }
            }

            [TestClass]
            public class DerivedTests : SyncTests
            {
            }
            """;

        string @new = old.Replace($"[TestClass]\n{declaration}", declaration, StringComparison.Ordinal);

        Assert.Null(Assert.Single(Analyze(old, @new).Tests).Disabled);
    }

    [Fact]
    public void TheSameTextGivesTheSameDisabledTests()
    {
        string folder = RepositoryPaths.Combine("samples", "skips", "commented-out");
        SourceFilePair pair = new(
            "Tests.cs",
            null,
            FileChangeStatus.Modified,
            "csharp",
            File.ReadAllText(Path.Combine(folder, "old.cs")),
            File.ReadAllText(Path.Combine(folder, "new.cs")));

        string first = FactsJson.Write(new ChangeSetFacts { Files = [new CSharpTestAnalyzer().Analyze(pair, TestContext.Current.CancellationToken)] });
        string second = FactsJson.Write(new ChangeSetFacts { Files = [new CSharpTestAnalyzer().Analyze(pair, TestContext.Current.CancellationToken)] });

        Assert.Equal(first, second);
    }

    private static FactsSide Analyze(string? old, string @new) =>
        new CSharpTestAnalyzer().Analyze(
            new SourceFilePair("Tests.cs", null, old is null ? FileChangeStatus.Added : FileChangeStatus.Modified, "csharp", old, @new),
            TestContext.Current.CancellationToken).New!;

    // An xUnit class whose members start on line 8.
    private static string Class(string members) => $$"""
        using System;
        using Xunit;

        namespace Acme.Tests;

        public class SyncTests
        {
        {{members}}
        }
        """;

    // Every line commented with `// ` at its own indentation, as an editor does.
    private static string Commented(string text) => string.Join('\n', text.Split('\n').Select(line =>
    {
        int indent = line.Length - line.TrimStart().Length;
        return string.Concat(line.AsSpan(0, indent), "// ", line.AsSpan(indent));
    }));
}
