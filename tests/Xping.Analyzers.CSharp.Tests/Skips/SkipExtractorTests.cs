// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Skips;

/// <summary>Spec 015 §4–§8: what a skip is, its reason, whether it is conditional, and which one wins.</summary>
public sealed class SkipExtractorTests
{
    [Theory]
    [InlineData("""Fact(Skip = "")""")]
    [InlineData("""Fact(Skip = null)""")]
    [InlineData("""Theory(Skip = "")""")]
    public void AnEmptyXunitSkipIsNotASkip(string attribute) =>
        Assert.Null(SkipHarness.Single(SkipHarness.XUnit("Assert.True(true);", attribute)));

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("Always", true)]
    [InlineData("Never", false)]
    [InlineData("Settings.Explicit", false)]
    public void AFlagOnlyCountsWhenTrue(string value, bool skipped)
    {
        const string members = "private const bool Always = true; private const bool Never = false;";
        SkipFact? skip = SkipHarness.Single(SkipHarness.XUnit("Assert.True(true);", $"Fact(Explicit = {value})", members));

        Assert.Equal(skipped, skip is not null);
        if (skip is not null)
            Assert.Equal(SkipHow.Explicit, skip.How);
    }

    [Theory]
    [InlineData("Fact(SkipWhen = nameof(Down))")]
    [InlineData("Fact(SkipUnless = nameof(Up))")]
    [InlineData("Fact(Skip = \"\", SkipWhen = nameof(Down))")]
    public void AModifierAloneIsNothing(string attribute) =>
        Assert.Null(SkipHarness.Single(SkipHarness.XUnit("Assert.True(true);", attribute)));

    [Fact]
    public void AModifierMakesTheSkipItModifiesConditional()
    {
        SkipFact skip = SkipHarness.One(SkipHarness.XUnit("Assert.True(true);", "Fact(Skip = \"needs the sandbox\", SkipWhen = nameof(Down))"));

        Assert.True(skip.Conditional);
        Assert.Equal("needs the sandbox", skip.Reason);
    }

    [Theory]
    [InlineData("\"tab\\there\"", "tab\there")]
    [InlineData("@\"C:\\temp \"\"quoted\"\"\"", "C:\\temp \"quoted\"")]
    [InlineData("\"\"\"raw \"quoted\" text\"\"\"", "raw \"quoted\" text")]
    [InlineData("$\"plain {{braces}}\"", "plain {braces}")]
    [InlineData("\"  padded  \"", "  padded  ")]
    [InlineData("\"flaky \" + \"on CI\"", "flaky on CI")]
    [InlineData("Reason", "from a constant")]
    [InlineData("Prefix + \"!\"", "from a constant!")]
    [InlineData("\"\\u00e9t\\u00e9\"", "été")]
    public void ReasonsAreDecodedVerbatim(string argument, string reason)
    {
        const string members = "private const string Reason = \"from a constant\"; private const string Prefix = Reason;";
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit("Assert.Pass();", $"Test, Ignore({argument})", members: members));

        Assert.Equal(reason, skip.Reason);
    }

    [Fact]
    public void ARuntimeReasonFoldsALocal()
    {
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit("""
            const string why = "sandbox down";
            Assert.Ignore(why);
            """));

        Assert.Equal("sandbox down", skip.Reason);
    }

    [Theory]
    [InlineData("Ignore(TestConstants.Reason)")]
    [InlineData("Ignore(Reason)")]
    [InlineData("Ignore(nameof(SyncTests))")]
    [InlineData("Ignore($\"down in {nameof(SyncTests)}\")")]
    [InlineData("Ignore(\"\")")]
    public void AReasonFromAnotherFileIsAbsentButTheSkipStays(string attribute)
    {
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit("Assert.Pass();", "Test, " + attribute));

        Assert.Equal(SkipHow.Attribute, skip.How);
        Assert.Null(skip.Reason);
    }

    [Theory]
    [InlineData("Fact(Skip = TestConstants.Off)")]
    [InlineData("Fact(Skip = Off)")]
    public void AnXunitSkipFromAnotherFileIsNothing(string attribute) =>
        Assert.Null(SkipHarness.Single(SkipHarness.XUnit("Assert.True(true);", attribute)));

    [Fact]
    public void AnXunitSkipThatCantBeNullSkipsWithoutAReason()
    {
        SkipFact skip = SkipHarness.One(SkipHarness.XUnit("Assert.True(true);", "Fact(Skip = nameof(SyncTests))"));

        Assert.Equal(SkipHow.Attribute, skip.How);
        Assert.Null(skip.Reason);
    }

    [Theory]
    [InlineData("if (Sandbox.IsDown) Assert.Ignore(\"down\");")]
    [InlineData("if (Sandbox.IsUp) { } else { Assert.Ignore(\"down\"); }")]
    [InlineData("switch (Sandbox.State) { case 0: Assert.Ignore(\"down\"); break; }")]
    [InlineData("for (int i = 0; i < 1; i++) Assert.Ignore(\"down\");")]
    [InlineData("while (Sandbox.IsDown) Assert.Ignore(\"down\");")]
    [InlineData("try { Sandbox.Reset(); } catch (System.IO.IOException) { Assert.Ignore(\"down\"); }")]
    [InlineData("Sandbox.OnDown(() => Assert.Ignore(\"down\"));")]
    [InlineData("Sandbox.OnDown(delegate { Assert.Ignore(\"down\"); });")]
    [InlineData("void Skip() => Assert.Ignore(\"down\"); Skip();")]
    [InlineData("var port = Sandbox.IsUp ? 1 : throw new IgnoreException(\"down\");")]
    [InlineData("var url = Sandbox.Url ?? throw new IgnoreException(\"down\");")]
    [InlineData("try { Assert.Ignore(\"down\"); } catch (Exception e) when (e.Message == \"\") { }")]
    [InlineData("try { Assert.Ignore(\"down\"); } catch (IgnoreException) { throw; }")]
    [InlineData("try { Assert.Ignore(\"down\"); } catch (IgnoreException) { throw; } catch (Exception) { }")]
    public void ASkipUnderABranchIsConditional(string body)
    {
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit(body));

        Assert.True(skip.Conditional);
        Assert.Equal("down", skip.Reason);
    }

    [Theory]
    [InlineData("try { Assert.Ignore(\"down\"); } finally { Sandbox.Reset(); }")]
    [InlineData("try { Assert.Ignore(\"down\"); } catch (System.IO.IOException) { }")]
    [InlineData("try { Sandbox.Reset(); } finally { Assert.Ignore(\"down\"); }")]
    [InlineData("using (var s = Sandbox.Open()) { Assert.Ignore(\"down\"); }")]
    [InlineData("lock (Sandbox.Gate) { Assert.Ignore(\"down\"); }")]
    [InlineData("checked { Assert.Ignore(\"down\"); }")]
    [InlineData("start: Assert.Ignore(\"down\");")]
    [InlineData("{ Assert.Ignore(\"down\"); }")]
    [InlineData("throw new IgnoreException(\"down\");")]
    public void ASkipInATryBlockIsNot(string body) =>
        Assert.False(SkipHarness.One(SkipHarness.NUnit(body)).Conditional);

    [Theory]
    [InlineData("try { Assert.Ignore(\"down\"); } catch (Exception) { }")]
    [InlineData("try { Assert.Ignore(\"down\"); } catch (System.Exception) { }")]
    [InlineData("try { Assert.Ignore(\"down\"); } catch { }")]
    [InlineData("try { Assert.Ignore(\"down\"); } catch (IgnoreException) { }")]
    [InlineData("try { Assert.Ignore(\"down\"); } catch (ResultStateException e) { Sandbox.Log(e); }")]
    [InlineData("if (Sandbox.IsDown) { try { Assert.Ignore(\"down\"); } catch (Exception) { } }")]
    [InlineData("try { if (Sandbox.IsDown) Assert.Ignore(\"down\"); } catch (Exception) { }")]
    public void ASwallowedSkipIsNoSkip(string body) =>
        Assert.Null(SkipHarness.Single(SkipHarness.NUnit(body)));

    [Fact]
    public void AnExpressionBodiedSkipIsUnconditional()
    {
        const string source = """
            using NUnit.Framework;

            public class SyncTests
            {
                [Test]
                public void Syncs() => Assert.Ignore("sandbox down");
            }
            """;
        SkipFact skip = SkipHarness.One(source);

        Assert.Equal(new SkipFact { How = SkipHow.Runtime, Reason = "sandbox down", Span = skip.Span }, skip);
        Assert.Equal(new Span { Line = 6, Column = 28, EndLine = 6, EndColumn = 57 }, skip.Span);
    }

    [Theory]
    [InlineData("IgnoreDown();", false)]
    [InlineData("try { IgnoreDown(); } finally { Sandbox.Reset(); }", false)]
    [InlineData("if (Sandbox.IsDown) IgnoreDown();", true)]
    [InlineData("Sandbox.OnDown(() => IgnoreDown());", true)]
    [InlineData("try { IgnoreDown(); } catch (Exception e) when (e.Message == \"\") { }", true)]
    [InlineData("IgnoreWhenDown();", true)]
    public void AHelperSkipIsConditionalWhenItsCallIs(string body, bool conditional)
    {
        const string members = """
            private static void IgnoreDown() { Assert.Ignore("sandbox down"); }

            private static void IgnoreWhenDown() { if (Sandbox.IsDown) Assert.Ignore("sandbox down"); }
            """;
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit(body, members: members));

        Assert.Equal(SkipHow.Runtime, skip.How);
        Assert.Equal(conditional, skip.Conditional);
        Assert.Equal("sandbox down", skip.Reason);

        // §9: the span stays in the helper, below the test (which ends on line 13).
        Assert.True(skip.Span.Line > 13, $"The span is at line {skip.Span.Line}, not in the helper.");
    }

    [Theory]
    [InlineData("try { IgnoreDown(); } catch (Exception) { }")]
    [InlineData("try { IgnoreDown(); } catch (IgnoreException) { }")]
    [InlineData("IgnoreButSwallow();")]
    [InlineData("IgnoreThroughAnotherHelper();")]
    [InlineData("Sandbox.IgnoreDown();")]
    public void AHelperSkipThatDoesntReachTheTestIsNothing(string body)
    {
        const string members = """
            private static void IgnoreDown() { Assert.Ignore("sandbox down"); }

            private static void IgnoreButSwallow() { try { Assert.Ignore("sandbox down"); } catch (Exception) { } }

            private static void IgnoreThroughAnotherHelper() { IgnoreDown(); }
            """;

        Assert.Null(SkipHarness.Single(SkipHarness.NUnit(body, members: members)));
    }

    [Theory]
    [InlineData("public void Syncs() => IgnoreDownAsync();", false)]
    [InlineData("public async Task Syncs() => IgnoreDownAsync();", false)]
    [InlineData("public Task Syncs() => IgnoreDownAsync();", true)]
    public void AnAsyncHelperIsASkipOnlyWhenAnArrowBodyHandsItsTaskBack(string test, bool skipped)
    {
        string source = $$"""
            using System.Threading.Tasks;
            using NUnit.Framework;

            public class SyncTests
            {
                [Test]
                {{test}}

                private static async Task IgnoreDownAsync()
                {
                    await Task.Yield();
                    Assert.Ignore("sandbox down");
                }
            }
            """;

        Assert.Equal(skipped, SkipHarness.Single(source) is not null);
    }

    [Theory]
    [InlineData("AssumeUp(false);", true, false)]
    [InlineData("AssumeUp(true);", false, false)]
    [InlineData("AssumeUp(Sandbox.IsUp);", true, true)]
    [InlineData("AssumeUp();", false, false)]
    public void AHelperConditionIsReadAfterSubstitution(string body, bool skipped, bool conditional)
    {
        const string members = """
            private static void AssumeUp(bool up = true) { Assume.That(up, "sandbox down"); }
            """;
        SkipFact? skip = SkipHarness.Single(SkipHarness.NUnit(body, members: members));

        Assert.Equal(skipped, skip is not null);
        if (skip is not null)
        {
            Assert.Equal(conditional, skip.Conditional);
            Assert.Equal("sandbox down", skip.Reason);
        }
    }

    [Theory]
    [InlineData("Assume.That(Sandbox.IsUp);", true, null)]
    [InlineData("Assume.That(Sandbox.IsUp, \"sandbox down\");", true, "sandbox down")]
    [InlineData("Assume.That(Sandbox.Url, Is.Not.Null);", true, null)]
    [InlineData("Assume.That(Sandbox.Url, Is.Not.Null, \"no url\");", true, null)]
    [InlineData("Assume.That(false);", false, null)]
    public void AssumeOverloadsAreToldApartByArgumentClass(string body, bool conditional, string? reason)
    {
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit(body));

        Assert.Equal(SkipHow.Inconclusive, skip.How);
        Assert.Equal(conditional, skip.Conditional);
        Assert.Equal(reason, skip.Reason);
    }

    [Fact]
    public void AnAssumeThatBindsNoRowIsNothing() =>
        Assert.Null(SkipHarness.Single(SkipHarness.NUnit("Assume.That(Sandbox.Url, constraint);")));

    [Theory]
    [InlineData("Assert.SkipWhen(true, \"r\");", true, false)]
    [InlineData("Assert.SkipWhen(false, \"r\");", false, false)]
    [InlineData("Assert.SkipWhen(Sandbox.IsDown, \"r\");", true, true)]
    [InlineData("Assert.SkipUnless(false, \"r\");", true, false)]
    [InlineData("Assert.SkipUnless(true, \"r\");", false, false)]
    [InlineData("Skip.If(true);", true, false)]
    [InlineData("Skip.IfNot(Sandbox.IsUp);", true, true)]
    public void ALiteralConditionDecides(string body, bool skipped, bool conditional)
    {
        SkipFact? skip = SkipHarness.Single(SkipHarness.XUnit(body));

        Assert.Equal(skipped, skip is not null);
        if (skip is not null)
            Assert.Equal(conditional, skip.Conditional);
    }

    [Theory]
    [InlineData("Test, Ignore(\"until the fix\", Until = \"2027-01-01\")", true)]
    [InlineData("Test, Ignore(\"until the fix\", Until = null)", false)]
    [InlineData("Test, Ignore(\"until the fix\")", false)]
    public void ADatedIgnoreIsConditional(string attribute, bool conditional)
    {
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit("Assert.Pass();", attribute));

        Assert.Equal(conditional, skip.Conditional);
        Assert.Equal("until the fix", skip.Reason);
    }

    [Fact]
    public void AWholeTestSkipWinsOverACaseSkip()
    {
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit(
            "Assert.Pass();",
            "TestCase(1, Ignore = \"one case\"), TestCase(2), Platform(\"Win\", Reason = \"the whole test\")"));

        Assert.False(skip.Cases);
        Assert.True(skip.Conditional);
        Assert.Equal("the whole test", skip.Reason);
    }

    [Fact]
    public void ACaseSkipIsWrittenWithoutAWholeTestSkip()
    {
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit("Assert.Pass();", "TestCase(1, Ignore = \"one case\"), TestCase(2)"));

        Assert.Equal(new SkipFact { How = SkipHow.Attribute, Cases = true, Reason = "one case", Span = skip.Span }, skip);
    }

    [Fact]
    public void AnUnconditionalSkipWinsOverAConditionalOne()
    {
        SkipFact skip = SkipHarness.One(SkipHarness.NUnit(
            """
            if (Sandbox.IsDown)
                Assert.Ignore("conditional");
            Assert.Inconclusive("unconditional");
            """,
            "Test, Platform(\"Win\")"));

        Assert.False(skip.Conditional);
        Assert.Equal(SkipHow.Inconclusive, skip.How);
        Assert.Equal("unconditional", skip.Reason);
    }

    [Fact]
    public void AClassSkipAppliesToTheTestsItDeclares()
    {
        const string source = """
            using NUnit.Framework;

            [Ignore("the base waits for the sandbox")]
            public class BaseTests
            {
                [Test]
                public void Declared() => Assert.Pass();

                public class NestedTests
                {
                    [Test]
                    public void Nested() => Assert.Pass();
                }
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public void Derived() => Assert.Pass();
            }
            """;
        Dictionary<string, SkipFact?> skips = SkipHarness.Extract(source).ToDictionary(t => t.Name, t => t.Extracted.Skip);

        Assert.Equal("the base waits for the sandbox", skips["BaseTests.Declared"]?.Reason);
        Assert.Null(skips["BaseTests+NestedTests.Nested"]);
        Assert.Null(skips["DerivedTests.Derived"]);
    }

    [Fact]
    public void AnAttributeSkipSpansTheWholeAttribute()
    {
        const string source = """
            using Xunit;

            public class SyncTests
            {
                [Fact(Timeout = 100, Skip = "flaky")]
                public void Syncs() { }
            }
            """;

        Assert.Equal(new Span { Line = 5, Column = 6, EndLine = 5, EndColumn = 41 }, SkipHarness.One(source).Span);
    }

    [Fact]
    public void ATestOfAnotherFrameworkIgnoresTheRow() =>
        Assert.Null(SkipHarness.Single(SkipHarness.XUnit("Assert.True(true);", "Fact, NUnit.Framework.Ignore(\"not read\")")));

    [Fact]
    public void TheSameTextGivesTheSameFacts()
    {
        string source = File.ReadAllText(Xping.Testing.RepositoryPaths.Combine("samples", "skips", "nunit", "new.cs"));
        SourceFilePair pair = new("Tests.cs", null, FileChangeStatus.Added, "csharp", null, source);

        string first = FactsJson.Write(Wrap(new CSharpTestAnalyzer().Analyze(pair, TestContext.Current.CancellationToken)));
        string second = FactsJson.Write(Wrap(new CSharpTestAnalyzer().Analyze(pair, TestContext.Current.CancellationToken)));

        Assert.Equal(first, second);
        Assert.Contains("\"skip\"", first, StringComparison.Ordinal);

        static ChangeSetFacts Wrap(FileFacts file) => new() { Files = [file] };
    }
}
