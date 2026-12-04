// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Policy;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Config;
using Xping.Core.Tests.Facts;
using Xping.Core.Tests.Findings;
using static Xping.Core.Tests.Rules.RuleSamples;

namespace Xping.Core.Tests.Policy;

public sealed class SuppressionTests
{
    private const string Version = "schemaVersion: \"1.0\"\n";
    private const string TestPath = "tests/CartTests.cs";

    private static XpingConfig Config(string yaml) => ConfigTestHelpers.Valid(Version + yaml);

    private static SuppressionFact Comment(int line, string? reason, params string[] rules) =>
        new() { Rules = rules, Reason = reason, Span = new Span { Line = line, Column = 5, EndLine = line, EndColumn = 60 } };

    private static TestFacts Declared(string name, params SuppressionFact[] comments) =>
        Test(name) with { Suppressions = comments };

    private static TestFacts Declared(string name, string fingerprint, int line, params SuppressionFact[] comments) =>
        Test(name, fingerprint, line) with { Suppressions = comments };

    private static Finding On(string ruleId, TestChange change, IReadOnlyList<TestChange> changes)
    {
        TestVersion version = change.Subject;
        return new Finding(
            FindingIds.ForTest(ruleId, version, changes, null),
            ruleId,
            TestSubject.From(change),
            [new FindingLocation(version.Path, version.Side, version.Test.Span)],
            "Weakened.",
            [FindingSamples.DiffEvidence()],
            DetectionConfidence.High);
    }

    private static PolicyResult Resolve(
        IReadOnlyList<TestChange> changes, Finding[] findings, ConfigSides? sides = null, bool hasDiffBase = true) =>
        PolicyEngine.Resolve(findings, sides ?? ConfigSides.Single(XpingConfig.Default), hasDiffBase, changes, AuthorshipVerdict.Unknown);

    // A modified test: base and head versions of one file.
    private static (TestChange Change, TestChange[] Changes) Modified(TestFacts old, TestFacts @new)
    {
        FileFacts file = File(TestPath, old: [old], @new: [@new]);
        TestChange change = Paired(TestChangeKind.Modified, file, old, @new);
        return (change, [change]);
    }

    private static (TestChange Change, TestChange[] Changes) AddedTest(TestFacts test)
    {
        FileFacts file = File(TestPath, FileChangeStatus.Added, @new: [test]);
        TestChange change = Added(file, test);
        return (change, [change]);
    }

    private static ResolvedFinding Single(PolicyResult result) => Assert.Single(result.Findings);

    // Inline

    [Fact]
    public void AnInlineSuppressionAppliesToTheWholeTest()
    {
        (TestChange change, TestChange[] changes) = Modified(
            Declared("Shop.CartTests.AddsItem"),
            Declared("Shop.CartTests.AddsItem", Comment(9, "requirement changed, see #123", RuleIds.AssertionRemoved)));

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)]);

        Assert.Equal(
            new ReportedSuppression(
                SuppressionSource.Inline, [RuleIds.AssertionRemoved], "requirement changed, see #123", TestPath, 9, AddedInChange: true),
            Single(result).Suppression);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void ACommentWithoutAReasonSuppressesNothing()
    {
        (TestChange change, TestChange[] changes) = Modified(
            Declared("Shop.CartTests.AddsItem"),
            Declared("Shop.CartTests.AddsItem", Comment(9, null, RuleIds.AssertionRemoved)));

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)]);

        Assert.Null(Single(result).Suppression);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(
            DiagnosticCodes.Create(
                DiagnosticCodes.InlineSuppressionIgnored,
                "`xping:ignore` has no reason, so it suppresses nothing; add one after ':'",
                TestPath, 9, 5),
            diagnostic);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void ACommentNamingTwoRulesSuppressesBoth()
    {
        (TestChange change, TestChange[] changes) = AddedTest(
            Declared("Shop.CartTests.AddsItem", Comment(9, "moved", RuleIds.AssertionRemoved, RuleIds.TimeoutLoosened)));

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes), On(RuleIds.TimeoutLoosened, change, changes)]);

        Assert.All(result.Findings, r => Assert.Equal([RuleIds.AssertionRemoved, RuleIds.TimeoutLoosened], r.Suppression!.Rules));
        Assert.Equal(2, result.Findings.Count);
    }

    [Fact]
    public void AnUnknownRuleIdIsIgnoredWithAWarning()
    {
        (TestChange change, TestChange[] changes) = AddedTest(
            Declared("Shop.CartTests.AddsItem", Comment(9, "moved", "XP099", RuleIds.AssertionRemoved)));

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)]);

        Assert.NotNull(Single(result).Suppression);
        Assert.Equal(
            "`xping:ignore` names XP099, which this Xping doesn't know; that ID is ignored",
            Assert.Single(result.Diagnostics).Message);
    }

    [Fact]
    public void ADeletedTestsBaseCommentDoesNotApply()
    {
        TestFacts old = Declared("Shop.CartTests.AddsItem", Comment(9, "obsolete", RuleIds.TestSkipped));
        FileFacts file = File(TestPath, old: [old]);
        TestChange change = Deleted(file, old);
        TestChange[] changes = [change];

        PolicyResult result = Resolve(changes, [On(RuleIds.TestSkipped, change, changes)]);

        Assert.Null(Single(result).Suppression);
    }

    [Fact]
    public void ASharedKeyFindsItsOwnVersion()
    {
        TestFacts first = Declared("Shop.CartTests.AddsItem", "fp1", 10, Comment(9, "known", RuleIds.AssertionRemoved));
        TestFacts second = Declared("Shop.CartTests.AddsItemTwice", "fp1", 30);
        FileFacts file = File(TestPath, FileChangeStatus.Added, @new: [first, second]);
        TestChange[] changes = [Added(file, first), Added(file, second)];

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, changes[0], changes), On(RuleIds.AssertionRemoved, changes[1], changes)]);

        Assert.Equal(TestSubject.From(changes[0]).Key, TestSubject.From(changes[1]).Key);
        Assert.Equal(1, result.Findings.Count(r => r.Suppression is not null));
        Assert.Same(first, ((TestSubject)result.Findings.Single(r => r.Suppression is not null).Finding.Subject).Version!.Test);
    }

    [Fact]
    public void AResultsFindingIsNotInlineSuppressed()
    {
        (_, TestChange[] changes) = AddedTest(
            Declared("Shop.Tests.CartTests.AddsItem", Comment(9, "flaky", RuleIds.FailureTriage)));

        PolicyResult result = Resolve(changes, [FindingSamples.ResultsFinding(FindingSamples.Execution("k1"))]);

        Assert.Null(Single(result).Suppression);
    }

    [Fact]
    public void TheSuppressedFixtureEndToEnd()
    {
        ChangeSetFacts facts = FactsFixtures.Read("suppressed");
        IReadOnlyList<TestChange> changes = PairByName(facts);

        PolicyResult result = Resolve(changes, [.. changes.Select(c => On(RuleIds.AssertionRemoved, c, changes))]);

        Dictionary<string, ReportedSuppression?> byTest = result.Findings.ToDictionary(
            r => ((TestSubject)r.Finding.Subject).Name, r => r.Suppression, StringComparer.Ordinal);
        Assert.Equal("requirement changed, see #123", byTest["Acme.Billing.Tests.LedgerTests.Post_BalancedEntry_Succeeds"]!.Reason);
        Assert.Equal("moved to the integration suite", byTest["Acme.Billing.Tests.LedgerTests.Post_UnbalancedEntry_IsRejected"]!.Reason);
        Assert.Null(byTest["Acme.Billing.Tests.LedgerTests.Close_EmptyPeriod_Succeeds"]);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.InlineSuppressionIgnored, diagnostic.Code);
        Assert.Equal(30, diagnostic.Line);
    }

    // Config

    [Fact]
    public void ANewTestSuppressionDoesNotApplyToADeletedTest()
    {
        TestFacts old = Declared("Shop.CartTests.AddsItem");
        FileFacts file = File(TestPath, old: [old]);
        TestChange change = Deleted(file, old);
        TestChange[] changes = [change];
        var sides = new ConfigSides(
            XpingConfig.Default,
            Config("suppressions:\n  - rules: [XP003]\n    test: Shop.CartTests.AddsItem\n    reason: gone\n"));

        Assert.Null(Single(Resolve(changes, [On(RuleIds.TestSkipped, change, changes)], sides)).Suppression);

        // The same entry on base too: it applies.
        XpingConfig both = Config("suppressions:\n  - rules: [XP003]\n    test: Shop.CartTests.AddsItem\n    reason: gone\n");
        Assert.NotNull(Single(Resolve(changes, [On(RuleIds.TestSkipped, change, changes)], new ConfigSides(both, both with { }))).Suppression);
    }

    [Fact]
    public void ANewTestSuppressionAppliesToAResultsFinding()
    {
        var sides = new ConfigSides(
            XpingConfig.Default,
            Config("suppressions:\n  - rules: [XP005]\n    test: Shop.Tests.CartTests.AddsItem\n    reason: known flaky\n"));

        ResolvedFinding resolved = Single(Resolve([], [FindingSamples.ResultsFinding(FindingSamples.Execution("k1"))], sides));

        Assert.Equal(
            new ReportedSuppression(
                SuppressionSource.Config, [RuleIds.FailureTriage], "known flaky", ".xping.yml", 3,
                Test: "Shop.Tests.CartTests.AddsItem", AddedInChange: true),
            resolved.Suppression);
    }

    [Fact]
    public void APathSuppressionMatchesTheHeadPath()
    {
        XpingConfig config = Config("suppressions:\n  - rules: [XP003]\n    path: \"legacy/**\"\n    reason: legacy\n");
        var location = new FindingLocation("old/CartTests.cs", LocationSide.Base, headPath: "legacy/CartTests.cs");
        var finding = new Finding(
            FindingIds.ForFile(RuleIds.TestSkipped, "old/CartTests.cs", null),
            RuleIds.TestSkipped,
            new FileSubject("old/CartTests.cs"),
            [location],
            "Deleted.",
            [FindingSamples.DiffEvidence()],
            DetectionConfidence.High);

        ReportedSuppression? suppression = Single(Resolve([], [finding], ConfigSides.Single(config))).Suppression;

        Assert.Equal(
            new ReportedSuppression(SuppressionSource.Config, [RuleIds.TestSkipped], "legacy", ".xping.yml", 3, Path: "legacy/**", AddedInChange: false),
            suppression);
    }

    [Fact]
    public void ALockedRuleCanBeSuppressed()
    {
        XpingConfig config = Config("suppressions:\n  - rules: [XP005]\n    test: Shop.Tests.CartTests.AddsItem\n    reason: known flaky\n");

        ResolvedFinding resolved = Single(Resolve([], [FindingSamples.ResultsFinding(FindingSamples.Execution("k1"))], ConfigSides.Single(config)));

        Assert.Equal(PolicyLevel.Info, resolved.Level);
        Assert.NotNull(resolved.Suppression);
    }

    // Order and marking

    [Fact]
    public void AnOffFindingIsNeverReportedAsSuppressed()
    {
        (TestChange change, TestChange[] changes) = AddedTest(
            Declared("Shop.CartTests.AddsItem", Comment(9, "known", RuleIds.AssertionRemoved)));

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)], ConfigSides.Single(Config("policy:\n  rules:\n    XP001: off\n")));

        Assert.Empty(result.Findings);
    }

    [Fact]
    public void InlineWinsOverConfig()
    {
        (TestChange change, TestChange[] changes) = AddedTest(
            Declared("Shop.CartTests.AddsItem", Comment(9, "inline", RuleIds.AssertionRemoved)));
        XpingConfig config = Config("suppressions:\n  - rules: [XP001]\n    test: Shop.CartTests.AddsItem\n    reason: config\n");

        ResolvedFinding resolved = Single(Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)], ConfigSides.Single(config)));

        Assert.Equal(SuppressionSource.Inline, resolved.Suppression!.Source);
    }

    [Fact]
    public void TheFirstConfigSuppressionInHeadOrderWins()
    {
        (TestChange change, TestChange[] changes) = AddedTest(Declared("Shop.CartTests.AddsItem"));
        XpingConfig config = Config(
            "suppressions:\n"
            + "  - rules: [XP001]\n    path: \"tests/**\"\n    reason: first\n"
            + "  - rules: [XP001, XP002, XP001]\n    test: Shop.CartTests.AddsItem\n    reason: second\n");

        ReportedSuppression suppression = Single(Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)], ConfigSides.Single(config))).Suppression!;
        Assert.Equal("first", suppression.Reason);

        // Head's order, without the path entry (wide, not on base): the test entry applies.
        var sides = new ConfigSides(XpingConfig.Default, config);
        suppression = Single(Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)], sides)).Suppression!;
        Assert.Equal("second", suppression.Reason);
        Assert.Equal([RuleIds.AssertionRemoved, RuleIds.TimeoutLoosened], suppression.Rules);
    }

    [Fact]
    public void SuppressedFindingsKeepTheirLevel()
    {
        (TestChange change, TestChange[] changes) = AddedTest(
            Declared("Shop.CartTests.AddsItem", Comment(9, "known", RuleIds.AssertionRemoved)));

        ResolvedFinding resolved = Single(Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)], ConfigSides.Single(Config("policy:\n  default: block\n"))));

        Assert.Equal(PolicyLevel.Block, resolved.Level);
        Assert.NotNull(resolved.Suppression);
        Assert.Equal(ExitCodes.Success, CheckOutcomes.ExitCode(CheckOutcomes.From([ReportedFinding.From(resolved)])));
    }

    [Fact]
    public void ANewInlineSuppressionIsAddedInChange()
    {
        SuppressionFact reasoned = Comment(9, "known", RuleIds.AssertionRemoved);

        (TestChange added, TestChange[] addedChanges) = AddedTest(Declared("Shop.CartTests.AddsItem", reasoned));
        Assert.True(Single(Resolve(addedChanges, [On(RuleIds.AssertionRemoved, added, addedChanges)])).Suppression!.AddedInChange);

        (TestChange modified, TestChange[] modifiedChanges) = Modified(Declared("Shop.CartTests.AddsItem"), Declared("Shop.CartTests.AddsItem", reasoned));
        Assert.True(Single(Resolve(modifiedChanges, [On(RuleIds.AssertionRemoved, modified, modifiedChanges)])).Suppression!.AddedInChange);

        (TestChange reasonless, TestChange[] reasonlessChanges) = Modified(
            Declared("Shop.CartTests.AddsItem", Comment(9, " \u0007 ", RuleIds.AssertionRemoved)),
            Declared("Shop.CartTests.AddsItem", reasoned));
        Assert.True(Single(Resolve(reasonlessChanges, [On(RuleIds.AssertionRemoved, reasonless, reasonlessChanges)])).Suppression!.AddedInChange);
    }

    [Fact]
    public void AnInlineSuppressionOnBaseIsNotAddedInChange()
    {
        (TestChange change, TestChange[] changes) = Modified(
            Declared("Shop.CartTests.AddsItem", Comment(9, "old words", RuleIds.AssertionRemoved)),
            Declared("Shop.CartTests.AddsItem", Comment(9, "new words", RuleIds.AssertionRemoved)));

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)]);

        Assert.False(Single(result).Suppression!.AddedInChange);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void AMergeIsAddedUnlessEveryOldVersionHadIt()
    {
        SuppressionFact comment = Comment(9, "known", RuleIds.AssertionRemoved);
        TestFacts merged = Declared("Shop.CartTests.Adds", comment);

        bool? AddedWith(TestFacts secondOld)
        {
            TestFacts firstOld = Declared("Shop.CartTests.AddsOne", "fpA", 10, comment);
            FileFacts file = File(TestPath, old: [firstOld, secondOld], @new: [merged]);
            TestVersion head = Head(file, merged);
            TestChange[] changes =
            [
                new(TestChangeKind.Merged, Base(file, firstOld), head, TestPairing.Containment, 0.8),
                new(TestChangeKind.Merged, Base(file, secondOld), head, TestPairing.Containment, 0.7),
            ];
            return Single(Resolve(changes, [On(RuleIds.AssertionRemoved, changes[0], changes)])).Suppression!.AddedInChange;
        }

        Assert.True(AddedWith(Declared("Shop.CartTests.AddsTwo", "fpB", 30)));
        Assert.False(AddedWith(Declared("Shop.CartTests.AddsTwo", "fpB", 30, Comment(29, "also known", RuleIds.AssertionRemoved))));
    }

    [Fact]
    public void NoDiffBaseMeansNoAddedInChange()
    {
        (TestChange change, TestChange[] changes) = AddedTest(
            Declared("Shop.CartTests.AddsItem", Comment(9, "known", RuleIds.AssertionRemoved)));
        XpingConfig config = Config("suppressions:\n  - rules: [XP005]\n    test: Shop.Tests.CartTests.AddsItem\n    reason: known flaky\n");

        PolicyResult result = Resolve(
            changes,
            [On(RuleIds.AssertionRemoved, change, changes), FindingSamples.ResultsFinding(FindingSamples.Execution("k1"))],
            ConfigSides.Single(config),
            hasDiffBase: false);

        Assert.Equal(2, result.Findings.Count);
        Assert.All(result.Findings, r => Assert.Null(r.Suppression!.AddedInChange));
    }

    // Reasons

    [Fact]
    public void AnInlineReasonIsCollapsedAndCut()
    {
        string reason = string.Concat(Enumerable.Repeat("a\n\u0001b\t\t", 2000));
        (TestChange change, TestChange[] changes) = AddedTest(
            Declared("Shop.CartTests.AddsItem", Comment(9, reason, RuleIds.AssertionRemoved)));

        string cleaned = Single(Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)])).Suppression!.Reason;

        Assert.Equal(SuppressionReasons.MaxLength, cleaned.Length);
        Assert.EndsWith("…", cleaned, StringComparison.Ordinal);
        Assert.StartsWith("a b a b", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', cleaned);
        Assert.DoesNotContain("  ", cleaned, StringComparison.Ordinal);
    }

    [Fact]
    public void AReasonIsNeverCutInsideASurrogatePair()
    {
        // Pairs start at even indexes, so the 499th code unit is a high surrogate: it goes too.
        string cleaned = SuppressionReasons.Clean(string.Concat(Enumerable.Repeat("\U0001F600", 300)));

        Assert.Equal(SuppressionReasons.MaxLength - 1, cleaned.Length);
        Assert.True(char.IsLowSurrogate(cleaned[^2]));
        Assert.Equal(SuppressionReasons.MaxLength, SuppressionReasons.Clean("x" + string.Concat(Enumerable.Repeat("\U0001F600", 300))).Length);
        Assert.Equal("short", SuppressionReasons.Clean("  short  "));
        Assert.Equal(new string('a', 500), SuppressionReasons.Clean(new string('a', 500)));
    }

    [Fact]
    public void AConfigReasonIsCollapsed()
    {
        XpingConfig config = Config("suppressions:\n  - rules: [XP005]\n    test: Shop.Tests.CartTests.AddsItem\n    reason: \"known\\n\\tflaky\\u200B now\"\n");

        ResolvedFinding resolved = Single(Resolve([], [FindingSamples.ResultsFinding(FindingSamples.Execution("k1"))], ConfigSides.Single(config)));

        Assert.Equal("known flaky now", resolved.Suppression!.Reason);
    }

    [Theory]
    [InlineData("\u0007")]
    [InlineData("\u200B")]
    public void AReasonOfOnlyControlOrFormatCharactersIsNoReason(string reason)
    {
        (TestChange change, TestChange[] changes) = AddedTest(
            Declared("Shop.CartTests.AddsItem", Comment(9, reason, RuleIds.AssertionRemoved)));

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)]);

        Assert.Null(Single(result).Suppression);
        Assert.Equal(DiagnosticCodes.InlineSuppressionIgnored, Assert.Single(result.Diagnostics).Code);

        string escaped = reason == "\u0007" ? "\\a" : "\\u200B";
        Diagnostic error = ConfigTestHelpers.SingleError(
            Version + $"suppressions:\n  - rules: [XP001]\n    test: Shop.CartTests.AddsItem\n    reason: \"{escaped}\"\n");
        Assert.Equal("suppression has no reason", error.Message);
        Assert.Equal(5, error.Line);
    }

    [Fact]
    public void UnknownIdsAreLeftOutOfTheReportedRules()
    {
        (TestChange change, TestChange[] changes) = AddedTest(
            Declared("Shop.CartTests.AddsItem", Comment(9, "known", RuleIds.TimeoutLoosened, "XP099", RuleIds.AssertionRemoved, RuleIds.TimeoutLoosened)));

        ResolvedFinding resolved = Single(Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)]));

        Assert.Equal([RuleIds.AssertionRemoved, RuleIds.TimeoutLoosened], resolved.Suppression!.Rules);
    }

    // XPD032 scope

    [Theory]
    [InlineData(RuleIds.FailureTriage, "test")]
    [InlineData(RuleIds.PipelineWeakened, "path")]
    public void ACommentNamingXP005OrXP010IsReported(string ruleId, string key)
    {
        (_, TestChange[] changes) = AddedTest(Declared("Shop.CartTests.AddsItem", Comment(9, "known", ruleId)));

        PolicyResult result = Resolve(changes, []);

        Assert.Contains(ruleId, PolicyEngine.InlineUnreachableRuleIds);
        Assert.Equal(
            $"`xping:ignore` can't suppress {ruleId}: its findings aren't tied to a test's source; add a `{key}` entry to `.xping.yml`",
            Assert.Single(result.Diagnostics).Message);
    }

    [Fact]
    public void TheUnreachableRulesComeFromTheCatalog()
    {
        Assert.Equal(
            RuleCatalog.All.Where(r => !r.InlineSuppressible).Select(r => r.Id).Order(StringComparer.Ordinal),
            PolicyEngine.InlineUnreachableRuleIds.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(RuleIds.ExpectationChanged, PolicyEngine.InlineUnreachableRuleIds);
    }

    [Fact]
    public void ADeletedTestsBaseCommentIsNeverReported()
    {
        TestFacts old = Declared("Shop.CartTests.AddsItem", Comment(9, null, "XP099"));
        FileFacts file = File(TestPath, old: [old]);
        TestChange change = Deleted(file, old);
        TestChange[] changes = [change];

        Assert.Empty(Resolve(changes, [On(RuleIds.TestSkipped, change, changes)]).Diagnostics);
    }

    [Fact]
    public void ACommentOnAnOffRuleIsNotReported()
    {
        TestFacts test = Declared("Shop.CartTests.AddsItem", Comment(9, null, RuleIds.AssertionRemoved));
        (TestChange change, TestChange[] changes) = Modified(test, test);
        ConfigSides sides = ConfigSides.Single(Config("policy:\n  rules:\n    XP001: off\n"));

        Assert.Empty(Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)], sides).Diagnostics);
    }

    [Fact]
    public void AnOldBrokenCommentIsNotReported()
    {
        (TestChange change, TestChange[] changes) = Modified(
            Declared("Shop.CartTests.AddsItem", Comment(9, "old words", "XP099")),
            Declared("Shop.CartTests.AddsItem", Comment(9, "new words", "XP099")));

        Assert.Empty(Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)]).Diagnostics);
    }

    [Fact]
    public void AnOldBrokenCommentThatWouldHaveMatteredIsReported()
    {
        TestFacts test = Declared("Shop.CartTests.AddsItem", Comment(9, null, RuleIds.AssertionRemoved));
        (TestChange change, TestChange[] changes) = Modified(test, test);

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, change, changes)]);

        Assert.Null(Single(result).Suppression);
        Assert.Equal(DiagnosticCodes.InlineSuppressionIgnored, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void EachCommentIsReportedOnce()
    {
        TestFacts merged = Declared("Shop.CartTests.Adds", Comment(9, null, RuleIds.AssertionRemoved));
        TestFacts firstOld = Declared("Shop.CartTests.AddsOne", "fpA", 10);
        TestFacts secondOld = Declared("Shop.CartTests.AddsTwo", "fpB", 30);
        FileFacts file = File(TestPath, old: [firstOld, secondOld], @new: [merged]);
        TestChange[] changes =
        [
            new(TestChangeKind.Merged, Base(file, firstOld), Head(file, merged), TestPairing.Containment, 0.8),
            new(TestChangeKind.Merged, Base(file, secondOld), Head(file, merged), TestPairing.Containment, 0.7),
        ];

        PolicyResult result = Resolve(changes, [On(RuleIds.AssertionRemoved, changes[0], changes)]);

        Assert.Single(result.Diagnostics);
    }

    // Invariants

    [Fact]
    public void HistoryNeverChangesASuppression()
    {
        (TestChange change, TestChange[] changes) = Modified(
            Declared("Shop.CartTests.AddsItem"),
            Declared("Shop.CartTests.AddsItem", Comment(9, "known", RuleIds.AssertionRemoved)));
        XpingConfig config = Config("suppressions:\n  - rules: [XP005]\n    test: Shop.Tests.CartTests.AddsItem\n    reason: known flaky\n");
        Finding[] findings =
        [
            On(RuleIds.AssertionRemoved, change, changes),
            On(RuleIds.TimeoutLoosened, change, changes),
            FindingSamples.ResultsFinding(FindingSamples.Execution("k1")),
        ];
        Finding[] rewritten =
        [
            .. findings.Select(f => new Finding(
                f.Id,
                f.RuleId,
                f.Subject,
                f.Locations,
                "Entirely different words.",
                [new Evidence("history", EvidenceSource.History, new Dictionary<string, EvidenceValue>(), "Failed 9 of 10 runs.")],
                DetectionConfidence.Medium,
                f.Ceiling,
                new HistoryConfidence(HistoryConfidenceLevel.Low, 3))),
        ];

        PolicyResult before = Resolve(changes, findings, ConfigSides.Single(config));
        PolicyResult after = Resolve(changes, rewritten, ConfigSides.Single(config));

        Assert.Equal(2, before.Findings.Count(r => r.Suppression is not null));
        Assert.Equal(
            before.Findings.Select(r => (r.Finding.Id, r.Level, r.Suppression)),
            after.Findings.Select(r => (r.Finding.Id, r.Level, r.Suppression)));
        Assert.Equal(before.Diagnostics, after.Diagnostics);
    }

    [Fact]
    public void TheSubjectVersionIsNotPartOfEquality()
    {
        (TestChange change, _) = AddedTest(Declared("Shop.CartTests.AddsItem"));
        TestSubject subject = TestSubject.From(change);
        var without = new TestSubject(
            subject.Key, subject.Origin, subject.Name, subject.Fingerprint, subject.CaseId, subject.PreviousName,
            subject.DeclaringName, subject.OnHead);

        Assert.Same(change.New, subject.Version);
        Assert.Equal(subject, without);
        Assert.Equal(subject.GetHashCode(), without.GetHashCode());
    }
}
