// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests;

/// <summary>Spec 012 §8: identity, span, body and suppressions of each test.</summary>
public sealed class CSharpTestAnalyzerTests
{
    [Fact]
    public void ReadsCSharp() => Assert.Equal(["csharp"], new CSharpTestAnalyzer().Languages);

    [Fact]
    public void IdentityFieldsComeFromDiscovery()
    {
        TestFacts test = Single("""
            namespace Acme.Tests;
            public class FeeTests
            {
                [TestFingerprint("fp-1")]
                [Theory]
                public void Refunds(int amount) { }
            }
            """);

        Assert.Equal("Acme.Tests.FeeTests.Refunds", test.Name);
        Assert.Equal("fp-1", test.Fingerprint);
        Assert.True(test.Parameterized);
        Assert.Equal("xunit", test.Framework);
        Assert.Empty(test.ConcreteClasses);
    }

    [Fact]
    public void LocalsAndParametersBecomeDollar()
    {
        TestFacts test = Single("""
            class T
            {
                [Theory]
                void M(int p)
                {
                    var a = p;
                    if (Parse(out var b) && a is int c) { }
                    foreach (var d in Items) { }
                    try { } catch (Exception e) { Log(e); }
                    using var f = Open();
                    var q = from g in Items let h = g select h;
                    Run(i => i + 1, (j, k) => j);
                    int Local(int l) => l;
                    Other(Items);
                }
            }
            """);

        string[] locals = ["a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l", "p", "q"];
        Assert.DoesNotContain(test.Body!.Tokens, locals.Contains);
        Assert.Contains("Items", test.Body.Tokens);
        Assert.Contains("Local", test.Body.Tokens);
        Assert.Contains("Other", test.Body.Tokens);
    }

    [Fact]
    public void MemberNamesAfterADotStay()
    {
        TestFacts test = Single("""
            class T
            {
                [Fact]
                void M()
                {
                    var Count = 1;
                    Use(list.Count, list?.Count, ptr->Count, this.Count, Count);
                }
            }
            """);

        Assert.Equal(
            ["var", "$", "=", "1", ";", "Use", "(", "list", ".", "Count", ",", "list", "?", ".", "Count", ",",
             "ptr", "->", "Count", ",", "this", ".", "Count", ",", "$", ")", ";"],
            test.Body!.Tokens);
    }

    [Fact]
    public void NamedArgumentLabelsStay()
    {
        TestFacts test = Single("""
            class T
            {
                [Fact]
                void M()
                {
                    var rate = 1;
                    var x = new Fee { rate = rate } with { rate = rate };
                    Use(rate: rate);
                }
            }
            """);

        Assert.Equal(
            ["var", "$", "=", "1", ";",
             "var", "$", "=", "new", "Fee", "{", "rate", "=", "$", "}", "with", "{", "rate", "=", "$", "}", ";",
             "Use", "(", "rate", ":", "$", ")", ";"],
            test.Body!.Tokens);
    }

    [Fact]
    public void AnExpressionBodyHasNoArrowOrSemicolon()
    {
        TestFacts test = Single("""
            class T
            {
                [Fact]
                void M() => Assert.True(true);
            }
            """);

        Assert.Equal(["Assert", ".", "True", "(", "true", ")"], test.Body!.Tokens);
        Assert.Equal(BodyHash.Of(test.Body.Tokens), test.Body.Hash);
    }

    [Fact]
    public void CommentsAndDirectivesAreNotTokens()
    {
        TestFacts test = Single("""
            class T
            {
                [Fact]
                void M()
                {
                    // a comment
                    Run(); /* another */
            #if DEBUG
                    Debug();
            #endif
                }
            }
            """);

        // The second tree, with DEBUG defined, has the test (§3.2).
        Assert.Equal(["Run", "(", ")", ";", "Debug", "(", ")", ";"], test.Body!.Tokens);
    }

    [Fact]
    public void ATestWithoutABodyHasNoBody()
    {
        TestFacts test = Single("""
            class T
            {
                [Fact]
                static extern void M();
            }
            """);

        Assert.Null(test.Body);
        Assert.Equal(new Span { Line = 3, Column = 5, EndLine = 4, EndColumn = 28 }, test.Span);
    }

    [Fact]
    public void SuppressionsAboveAndInsideTheTestAreRead()
    {
        TestFacts test = Single("""
            class T
            {
                // xping:ignore XP001: above
                [Fact]
                // xping:ignore XP002
                public void M()
                {
                    // xping:ignore XP003, XP004: inside
                    Run(); // xping:ignore XP005
                    // not a suppression
                }
                // xping:ignore XP006: the next member's
            }
            """);

        Assert.Equal(
            [
                new("XP001", "above", 3),
                new("XP002", null, 5),
                new("XP003,XP004", "inside", 8),
                new("XP005", null, 9),
            ],
            test.Suppressions.Select(s => new Suppression(string.Join(',', s.Rules), s.Reason, s.Span.Line)));
        Assert.Equal(new Span { Line = 9, Column = 16, EndLine = 9, EndColumn = 37 }, test.Suppressions[3].Span);
    }

    [Fact]
    public void ASuppressionAboveABlankLineIsNotTheTests()
    {
        TestFacts test = Single("""
            class T
            {
                // xping:ignore XP001

                [Fact]
                public void M() { }
            }
            """);

        Assert.Empty(test.Suppressions);
        Assert.Equal(5, test.Span.Line);
    }

    [Fact]
    public void TheSpanStartsAtTheTopmostMarker()
    {
        TestFacts test = Single("""
            class T
            {
                /// <summary>Doc.</summary>
                // xping:fp fp-1
                // a plain comment
                // xping:ignore XP001
                [Fact]
                public void M()
                {
                }
            }
            """);

        Assert.Equal(new Span { Line = 4, Column = 5, EndLine = 10, EndColumn = 6 }, test.Span);
    }

    [Fact]
    public void WithoutAMarkerTheSpanStartsAtTheAttributes()
    {
        TestFacts test = Single("""
            class T
            {
                /// <summary>Doc.</summary>
                // a plain comment
                [Fact] public void M() { }
            }
            """);

        Assert.Equal(new Span { Line = 5, Column = 5, EndLine = 5, EndColumn = 31 }, test.Span);
    }

    [Fact]
    public void ConcreteClassesAreTheSameFileDerivedClasses()
    {
        TestFacts test = Single("""
            namespace Acme.Tests
            {
                public abstract class Base
                {
                    [Fact] public void M() { }
                }

                public class B : Base { }
                public class A : Base { }
                public abstract class Middle : Base { }
                public class C : Middle { }
                public class G<T> : Base { }
                public class Hides : Base { public void M() { } }
            }
            """);

        Assert.Equal(["Acme.Tests.A", "Acme.Tests.B", "Acme.Tests.C"], test.ConcreteClasses);
    }

    [Fact]
    public void AConcreteBaseIsNotItsOwnConcreteClass()
    {
        TestFacts test = Single("""
            public class Base { [Fact] public void M() { } }
            public class Derived : Base { }
            """);

        Assert.Equal(["Derived"], test.ConcreteClasses);
    }

    [Fact]
    public void ABaseFoundOnlyPastTheInnermostNamespaceIsNotFollowed()
    {
        // A file the analyzer doesn't see could declare Acme.Tests.Inner.Base, or the using
        // namespace could hold another Base.
        TestFacts test = Single("""
            using Shared;
            namespace Acme.Tests
            {
                public abstract class Base { [Fact] public void M() { } }
                namespace Inner
                {
                    public class FromParent : Base { }
                }
            }
            namespace Shared
            {
                public class FromUsing : Acme.Tests.Base { }
            }
            namespace Acme.Tests
            {
                public class Nested
                {
                    public class FromContaining : Base { }
                }
                public class FromQualified : global::Acme.Tests.Base { }
            }
            """);

        Assert.Equal(["Acme.Tests.Nested+FromContaining"], test.ConcreteClasses);
    }

    [Fact]
    public void ABaseNestedInTheContainingClassIsFollowed()
    {
        TestFacts test = Single("""
            namespace Acme.Tests;
            public class Outer
            {
                public abstract class Base { [Fact] public void M() { } }
                public class Derived : Base { }
            }
            """);

        Assert.Equal(["Acme.Tests.Outer+Derived"], test.ConcreteClasses);
    }

    [Fact]
    public void AnMSTestBaseTestRunsOnlyOnATestClassInTheFile()
    {
        TestFacts test = Single("""
            public abstract class Base { [TestMethod] public void M() { } }
            [TestClass] public class Marked : Base { }
            public class Unmarked : Base { }
            """);

        Assert.Equal(["Marked"], test.ConcreteClasses);
    }

    [Fact]
    public void OnlyTheNewSideReportsDiagnostics()
    {
        const string Text = """
            class T
            {
                [TestFingerprint(Ids.A)]
                [Fact] public void NotLiteral() { }

                // xping:fp b
                [TestFingerprint("a")]
                [Fact] public void Conflict() { }
            }
            """;

        FileFacts facts = Analyze(new SourceFilePair("tests/T.cs", null, FileChangeStatus.Modified, "csharp", Text, Text));

        Assert.Equal(
            [(DiagnosticCodes.FingerprintConflict, 7), (DiagnosticCodes.FingerprintNotLiteral, 3)],
            facts.Diagnostics.Select(d => (d.Code, d.Line ?? 0)).Order());
        Assert.All(facts.Diagnostics, d => Assert.Equal("tests/T.cs", d.File));
        Assert.Equal(2, facts.Old!.Tests.Count);
    }

    [Fact]
    public void ASyntaxErrorMakesTheSideNotAnalyzed()
    {
        FileFacts facts = Analyze(new SourceFilePair(
            "tests/T.cs", "tests/Old.cs", FileChangeStatus.Renamed, "csharp",
            "class T { [Fact] void M() { } }",
            "class T { [Fact] void M( { }"));

        Assert.Equal(SideAnalysis.Analyzed, facts.Old!.Analysis);
        Assert.Single(facts.Old.Tests);
        Assert.Equal(SideAnalysis.NotAnalyzed, facts.New!.Analysis);
        Assert.Equal(NotAnalyzedReason.ParseError, facts.New.NotAnalyzedReason);
        Assert.Empty(facts.New.Tests);
        Diagnostic diagnostic = Assert.Single(facts.Diagnostics);
        Assert.Equal(DiagnosticCodes.FileNotAnalyzed, diagnostic.Code);
        Assert.Contains("new version", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAddedFileHasNoOldSideAndADeletedOneNoNewSide()
    {
        FileFacts added = Analyze(new SourceFilePair("a.cs", null, FileChangeStatus.Added, "csharp", null, "class T { }"));
        FileFacts deleted = Analyze(new SourceFilePair("d.cs", null, FileChangeStatus.Deleted, "csharp", "class T { }", null));

        Assert.Null(added.Old);
        Assert.Equal(SideAnalysis.Analyzed, added.New!.Analysis);
        Assert.Null(deleted.New);
        Assert.Equal(SideAnalysis.Analyzed, deleted.Old!.Analysis);
    }

    [Fact]
    public void TwinDeclarationsAreOrderedBySpanEnd()
    {
        // One attribute list, two methods: each tree attaches it to another one (§3.2).
        FactsSide side = Analyze(Added("""
            class T
            {
                [Fact]
            #if X
                public void M() { Longer(); }
            #else
                public void M() { }
            #endif
                [Fact] public void A() { }
            }
            """)).New!;

        Assert.Equal(
            [("T.M", 3, 5), ("T.M", 3, 7), ("T.A", 9, 9)],
            side.Tests.Select(t => (t.Name, t.Span.Line, t.Span.EndLine)));
    }

    [Fact]
    public void TheSameTextGivesTheSameFactsByteForByte()
    {
        const string Text = """
            namespace Acme;
            public abstract class Base
            {
                // xping:ignore XP001
                [Fact] public void M() { var x = 1; Use(x); }
            }
            public class D : Base { }
            """;

        string First() => FactsJson.Write(new ChangeSetFacts { Files = [Analyze(Added(Text))] });

        Assert.Equal(First(), First());
    }

    private static SourceFilePair Added(string text) => new("tests/T.cs", null, FileChangeStatus.Added, "csharp", null, text);

    private static FileFacts Analyze(SourceFilePair file) =>
        new CSharpTestAnalyzer().Analyze(file, TestContext.Current.CancellationToken);

    private static TestFacts Single(string text)
    {
        FileFacts facts = Analyze(Added(text));
        Assert.Equal(SideAnalysis.Analyzed, facts.New!.Analysis);
        return Assert.Single(facts.New.Tests);
    }

    private sealed record Suppression(string Rules, string? Reason, int Line);
}
