// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Time.Testing;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Findings;
using Xping.Session.Identity;
using Xping.Session.Models.Executions;
using Xunit.Sdk;
using static Xping.Core.Tests.Rules.Engine.EngineRules;
using static Xping.Core.Tests.Rules.RuleSamples;
using static Xping.Core.Tests.Rules.TestRules;

namespace Xping.Core.Tests.Rules.Engine;

public sealed class RuleEngineTests
{
    private static readonly TestFacts Kept = Test("Shop.Tests.CartTests.Keeps", "cart-keeps", line: 10);
    private static readonly TestFacts Changed = Test("Shop.Tests.CartTests.Adds", "cart-adds", line: 30);
    private static readonly TestFacts Added = Test("Shop.Tests.CartTests.Clears", line: 50);
    private static readonly TestFacts Gone = Test("Shop.Tests.LegacyTests.Refunds", line: 10);

    [Fact]
    public void AThrowingRuleBecomesADiagnostic()
    {
        ThrowingRule throwing = new("XP920", () => new InvalidOperationException("boom"));

        RuleEngineResult result = Run([new EchoRule(), throwing], Inputs());

        RuleRun run = result.Runs[1];
        Assert.Equal(RuleRunState.Failed, run.State);
        Assert.IsType<InvalidOperationException>(run.Error);
        Assert.Equal(0, run.Findings);
        Diagnostic failure = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.RuleFailed, failure.Code);
        Assert.Equal("XP920 failed (InvalidOperationException); its findings are left out.", failure.Message);
        Assert.NotEmpty(result.Findings);
        Assert.All(result.Findings, f => Assert.Equal("XP901", f.RuleId));
    }

    [Fact]
    public void ARuleFailureIsOnlyAWarning()
    {
        RuleEngineResult result = Run([new ThrowingRule("XP920", () => new InvalidOperationException())], Inputs());

        Assert.Equal(DiagnosticSeverity.Warning, Assert.Single(result.Diagnostics).Severity);
    }

    [Fact]
    public void XPD030NamesTheExceptionTypeNotItsMessage()
    {
        string secret = new('s', 10_000);

        RuleEngineResult result = Run([new ThrowingRule("XP920", () => new FormatException(secret))], Inputs());

        string message = Assert.Single(result.Diagnostics).Message;
        Assert.Contains("FormatException", message, StringComparison.Ordinal);
        Assert.DoesNotContain("sss", message, StringComparison.Ordinal);
        Assert.Equal(secret, result.Runs[0].Error!.Message);
    }

    [Fact]
    public void ARuleThatFailsOnlyWithHistoryKeepsItsDiffFindings()
    {
        IBaselineSource extreme = Source("Extreme");
        ThrowingRule throwing = new("XP920", () => new OverflowException(), onlyWithHistory: true);
        MalformedWithHistoryRule malformed = new();

        foreach (IRule rule in new IRule[] { throwing, malformed })
        {
            RuleEngineResult without = Run([rule], Inputs());
            RuleEngineResult with = Run([rule], Inputs() with { Baselines = extreme });

            Assert.NotEmpty(without.Findings);
            Assert.Equal(without.Findings, with.Findings);
            Assert.Equal(RuleRunState.Ran, with.Runs[0].State);
            Assert.Equal(with.Findings.Count, with.Runs[0].Findings);
            Diagnostic failure = Assert.Single(with.Diagnostics);
            Assert.Equal(DiagnosticCodes.RuleFailed, failure.Code);
            Assert.EndsWith("its findings are shown without history evidence.", failure.Message, StringComparison.Ordinal);
        }

        Assert.Equal(
            "XP920 failed with history (OverflowException); its findings are shown without history evidence.",
            Run([throwing], Inputs() with { Baselines = extreme }).Diagnostics[0].Message);
        Assert.IsType<OverflowException>(Run([throwing], Inputs() with { Baselines = extreme }).Runs[0].Error);
        Assert.Null(Run([malformed], Inputs() with { Baselines = extreme }).Runs[0].Error);
        Assert.Contains(
            "with history: xf_",
            Run([malformed], Inputs() with { Baselines = extreme }).Diagnostics[0].Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ARuleThatFailsWithoutHistoryIsNotRetried()
    {
        ThrowingRule throwing = new("XP920", () => new InvalidOperationException());

        RuleEngineResult result = Run([throwing], Inputs());

        Assert.Equal(1, throwing.Calls);
        Assert.Equal(RuleRunState.Failed, result.Runs[0].State);
    }

    [Fact]
    public void ARuleThatFailsBothTimesIsFailedOnce()
    {
        int calls = 0;
        ThrowingRule throwing = new("XP920", () => ++calls == 1 ? new OverflowException() : new InvalidOperationException());

        RuleEngineResult result = Run([throwing], Inputs() with { Baselines = Source("Extreme") });

        Assert.Equal(2, throwing.Calls);
        Assert.Equal(RuleRunState.Failed, result.Runs[0].State);
        Assert.IsType<InvalidOperationException>(result.Runs[0].Error);
        Assert.Empty(result.Findings);
        Assert.Equal(
            "XP920 failed (InvalidOperationException); its findings are left out.",
            Assert.Single(result.Diagnostics).Message);
    }

    [Fact]
    public void ARequiredBaselinesRuleIsNotRetried()
    {
        ThrowingRule throwing = new(
            "XP920", () => new OverflowException(), onlyWithHistory: true, Required(RuleInput.TestChanges), Required(RuleInput.Baselines));

        RuleEngineResult result = Run([throwing], Inputs() with { Baselines = Source("Extreme") });

        Assert.Equal(1, throwing.Calls);
        Assert.Equal(RuleRunState.Failed, result.Runs[0].State);
        Assert.Empty(result.Findings);
    }

    [Fact]
    public void ProblemsNeverQuoteFindingText()
    {
        string key = new('k', 10_000);
        string message = new('m', 10_000);
        RuleDescriptor descriptor = Descriptor("XP925", Required(RuleInput.TestChanges));
        Finding finding = new(
            FindingIds.ForExecution("XP925", key, null),
            "XP925",
            new TestSubject(key, SubjectOrigin.Results, "Name", null, null, null, "Name", onHead: true),
            [],
            message,
            [new Evidence("kind", EvidenceSource.Diff, new Dictionary<string, EvidenceValue>(), message)],
            DetectionConfidence.High);

        IReadOnlyList<string> problems = FindingChecks.Problems(descriptor, [finding]);
        RuleEngineResult result = Run([new FixedRule(descriptor, finding)], Inputs());

        Assert.Equal(3, problems.Count);
        Assert.All(problems, p => Assert.StartsWith(finding.Id.Value, p, StringComparison.Ordinal));
        Assert.All(problems, p => Assert.True(p.Length < 100, p));
        Assert.True(Assert.Single(result.Diagnostics).Message.Length < 200);
    }

    [Fact]
    public void TheFirstProblemDoesNotDependOnOrder()
    {
        IReadOnlyList<TestChange> changes = Inputs().TestChanges!;
        RuleDescriptor descriptor = Descriptor("XP925", Required(RuleInput.TestChanges));
        Finding medium = ForChange("XP925", changes[1], changes, confidence: DetectionConfidence.Medium);
        Finding longMessage = ForChange("XP925", changes[2], changes, message: new string('x', 201));

        string first = FindingChecks.Problems(descriptor, [medium, longMessage])[0];

        Assert.Equal(first, FindingChecks.Problems(descriptor, [longMessage, medium])[0]);
        Assert.Equal(
            Run([new FixedRule(descriptor, medium, longMessage)], Inputs()).Diagnostics[0].Message,
            Run([new FixedRule(descriptor, longMessage, medium)], Inputs()).Diagnostics[0].Message);
    }

    [Fact]
    public void AMalformedOutputIsARuleFailure()
    {
        RuleEngineResult result = Run([new DuplicateIdRule(), new UngatedMediumRule(), new NullListRule(), new EchoRule()], Inputs());

        Assert.Equal(
            [RuleRunState.Failed, RuleRunState.Failed, RuleRunState.Failed, RuleRunState.Ran],
            result.Runs.Select(r => r.State));
        Assert.All(result.Runs.Take(3), r => Assert.Null(r.Error));
        Assert.All(result.Findings, f => Assert.Equal("XP901", f.RuleId));
        Assert.Equal(3, result.Diagnostics.Count);
        Assert.Matches(@"^XP906 returned malformed findings: xf_[0-9a-f]{16} is returned 2 times; its findings are left out\.$", result.Diagnostics[0].Message);
        Assert.Matches(@"^XP909 returned malformed findings: xf_[0-9a-f]{16} is medium confidence without ceiling info; its findings are left out\.$", result.Diagnostics[1].Message);
        Assert.Equal("XP923 returned malformed findings: the list is null; its findings are left out.", result.Diagnostics[2].Message);
    }

    [Fact]
    public void AnUndeclaredInputReadIsARuleFailure()
    {
        RuleEngineResult result = Run([new UndeclaredInputRule()], Inputs());

        Assert.Equal(RuleRunState.Failed, result.Runs[0].State);
        Assert.IsType<UndeclaredRuleInputException>(result.Runs[0].Error);
        Assert.Equal("XP905 failed (UndeclaredRuleInputException); its findings are left out.", Assert.Single(result.Diagnostics).Message);
    }

    [Fact]
    public void CancellationPropagates()
    {
        using CancellationTokenSource source = new();
        CountingRule next = new("XP926");

        Assert.ThrowsAny<OperationCanceledException>(() =>
            RuleEngine.Run([new CancellingRule(source), next], Inputs(), new HashSet<string>(), new FakeTimeProvider(), source.Token));
        Assert.Equal(0, next.Calls);
    }

    [Fact]
    public void AnOperationCanceledWithoutCancellationIsARuleFailure()
    {
        RuleEngineResult result = Run([new ThrowingRule("XP920", () => new OperationCanceledException()), new EchoRule()], Inputs());

        Assert.Equal([RuleRunState.Failed, RuleRunState.Ran], result.Runs.Select(r => r.State));
        Assert.Equal("XP920 failed (OperationCanceledException); its findings are left out.", Assert.Single(result.Diagnostics).Message);
    }

    [Fact]
    public void AMissingRequiredInputSkipsTheRule()
    {
        CountingRule rule = new("XP926", inputs: [Required(RuleInput.TestChanges), Required(RuleInput.Results)]);

        RuleEngineResult result = Run([rule], Inputs());

        Assert.Equal(0, rule.Calls);
        Assert.Equal(RuleRunState.Skipped, result.Runs[0].State);
        Diagnostic skip = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.RuleSkipped, skip.Code);
        Assert.Equal(DiagnosticSeverity.Info, skip.Severity);
        Assert.Equal("No test results: skipped XP926.", skip.Message);
    }

    [Fact]
    public void OneSkipDiagnosticPerMissingInput()
    {
        IRule[] rules =
        [
            new CountingRule("XP928", inputs: [Required(RuleInput.Results), Required(RuleInput.PullRequestText)]),
            new CountingRule("XP927", inputs: [Required(RuleInput.Results)]),
            new CountingRule("XP929", inputs: [Required(RuleInput.ChangedFiles)]),
        ];

        RuleEngineResult result = Run(rules, Inputs());

        Assert.Equal(
            [
                "No changed files: skipped XP929.",
                "No test results: skipped XP927, XP928.",
                "No pull request text: skipped XP928.",
            ],
            result.Diagnostics.Select(d => d.Message));
    }

    [Fact]
    public void AnEmptyListIsNotMissing()
    {
        CountingRule rule = new("XP926");

        RuleEngineResult result = Run([rule], new RuleInputs(TestChanges: []));

        Assert.Equal(1, rule.Calls);
        Assert.Equal(RuleRunState.Ran, result.Runs[0].State);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void AMissingOptionalInputRunsTheRuleWithNull()
    {
        RuleEngineResult result = Run([new EchoRule()], Inputs());

        Assert.Equal(RuleRunState.Ran, result.Runs[0].State);
        Assert.Empty(result.Diagnostics);
        Assert.NotEmpty(result.Findings);
        Assert.All(result.Findings, f => Assert.DoesNotContain(f.Evidence, e => e.Source == EvidenceSource.History));
    }

    [Fact]
    public void AnOffRuleDoesNotRunAndIsNotReported()
    {
        CountingRule off = new("XP926", inputs: [Required(RuleInput.Results)]);

        RuleEngineResult result = Run([off, new EchoRule()], Inputs(), off: ["XP926", "XP901"]);

        Assert.Equal(0, off.Calls);
        Assert.Equal(
            [new RuleRun("XP926", RuleRunState.Off, TimeSpan.Zero, 0, null), new RuleRun("XP901", RuleRunState.Off, TimeSpan.Zero, 0, null)],
            result.Runs);
        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.Findings);
    }

    [Fact]
    public void ALockedRuleRunsEvenWhenListedOff()
    {
        LockedRule locked = new();

        RuleEngineResult result = Run([locked], Inputs(), off: ["XP924"]);

        Assert.Equal(1, locked.Calls);
        Assert.Equal(RuleRunState.Ran, result.Runs[0].State);
    }

    [Fact]
    public void FindingsAreInFindingOrder()
    {
        RuleEngineResult result = Run([new HistoryVerdictRule(), new EchoResultsRule(), new EchoRule()], FullInputs());

        Assert.Equal([.. result.Findings.Order(FindingOrder.Comparer)], result.Findings);
        Assert.Equal(["XP901", "XP903", "XP911"], result.Findings.Select(f => f.RuleId).Distinct());
    }

    [Fact]
    public void TheSameInputsGiveTheSameFindingsWhateverTheRuleOrder()
    {
        IRule[] rules = [new EchoRule(), new HistoryVerdictRule(), new EchoResultsRule()];
        RuleInputs inputs = FullInputs();
        SplitMix64 random = new(7);
        RuleInputs shuffled = inputs with
        {
            TestChanges = random.Shuffle(inputs.TestChanges!),
            Results = inputs.Results! with { Sessions = random.Shuffle(inputs.Results.Sessions) },
        };

        IReadOnlyList<Finding> expected = Run(rules, inputs).Findings;
        IReadOnlyList<Finding> actual = Run([.. rules.Reverse()], shuffled).Findings;

        Assert.NotEmpty(expected);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void RunsAreInListOrderWithTheirState()
    {
        IRule[] rules =
        [
            new EchoRule(),
            new CountingRule("XP926", inputs: [Required(RuleInput.Results)]),
            new ThrowingRule("XP920", () => new InvalidOperationException()),
            new CountingRule("XP927"),
        ];

        RuleEngineResult result = Run(rules, Inputs(), off: ["XP927"]);

        Assert.Equal(
            [("XP901", RuleRunState.Ran), ("XP926", RuleRunState.Skipped), ("XP920", RuleRunState.Failed), ("XP927", RuleRunState.Off)],
            result.Runs.Select(r => (r.RuleId, r.State)));
        Assert.Equal(result.Findings.Count, result.Runs[0].Findings);
        Assert.Equal([DiagnosticCodes.RuleSkipped, DiagnosticCodes.RuleFailed], result.Diagnostics.Select(d => d.Code));
    }

    [Fact]
    public void ElapsedComesFromTheTimeProvider()
    {
        FakeTimeProvider time = new();
        IRule[] rules =
        [
            new CountingRule("XP926", time, TimeSpan.FromMilliseconds(14)),
            new CountingRule("XP927", time, TimeSpan.FromMilliseconds(3)),
        ];

        RuleEngineResult result = RuleEngine.Run(rules, Inputs(), new HashSet<string>(), time, CancellationToken.None);

        Assert.Equal([TimeSpan.FromMilliseconds(14), TimeSpan.FromMilliseconds(3)], result.Runs.Select(r => r.Elapsed));
    }

    [Fact]
    public void TwoRulesWithOneIdAreRefused()
    {
        CountingRule first = new("XP926");

        Assert.Throws<ArgumentException>(() => Run([first, new CountingRule("XP926")], Inputs()));
        Assert.Equal(0, first.Calls);
    }

    [Fact]
    public void TheEngineIsHistoryInvariant()
    {
        IRule[] rules = [new EchoRule(), new HistoryVerdictRule()];
        RuleInputs inputs = Inputs();
        RuleEngineResult without = Run(rules, inputs);

        foreach (IBaselineSource source in AdversarialBaselines.All(inputs))
        {
            RuleEngineResult with = Run(rules, inputs with { Baselines = source });

            Assert.Empty(with.Diagnostics);
            Assert.Equal(without.Findings.Select(f => f.Id), with.Findings.Select(f => f.Id));
            Assert.Equal(without.Findings.Select(f => (f.Confidence, f.Ceiling)), with.Findings.Select(f => (f.Confidence, f.Ceiling)));
            Assert.Equal(without.Findings.Select(NonHistoryEvidence), with.Findings.Select(NonHistoryEvidence));
        }
    }

    [Fact]
    public void FindingChecksMatchTheHarness()
    {
        RuleInputs inputs = Inputs();
        IRule[] rules =
        [
            new EchoRule(), new HistoryLoweringRule(), new HistoryVerdictRule(), new OrderDependentRule(),
            new DuplicateIdRule(), new LongMessageRule(), new HistoryOnlyEvidenceRule(), new UngatedMediumRule(),
            new CaseKeyFactsRule(),
        ];

        foreach (IRule rule in rules)
        {
            bool harnessPasses = Record.Exception(() => RuleHarness.AssertWellFormed(rule, inputs)) is not XunitException;
            bool checksPass = FindingChecks.Problems(rule.Descriptor, rule.Evaluate(new RuleContext(rule.Descriptor, inputs), CancellationToken.None)).Count == 0;

            Assert.True(harnessPasses == checksPass, rule.Descriptor.Id);
        }
    }

    private static string NonHistoryEvidence(Finding finding) =>
        string.Join("|", finding.Evidence.Where(e => e.Source is not (EvidenceSource.History or EvidenceSource.Verdict)).Select(e => e.Kind + ":" + e.Text));

    private static RuleEngineResult Run(IReadOnlyList<IRule> rules, RuleInputs inputs, params string[] off) =>
        RuleEngine.Run(rules, inputs, new HashSet<string>(off, StringComparer.Ordinal), new FakeTimeProvider(), CancellationToken.None);

    private static IBaselineSource Source(string name) =>
        AdversarialBaselines.All(Inputs()).Single(s => s.ToString() == name);

    private static RuleInputs Inputs()
    {
        FileFacts cart = File(
            "tests/CartTests.cs",
            old: [Kept, Changed],
            @new: [Kept, Changed with { Span = Changed.Span with { EndLine = 40 } }, Added]);
        FileFacts legacy = File("tests/LegacyTests.cs", FileChangeStatus.Deleted, old: [Gone]);
        TestChange[] changes =
        [
            Paired(TestChangeKind.Unchanged, cart, Kept, Kept),
            Paired(TestChangeKind.Modified, cart, Changed, cart.New!.Tests[1]),
            RuleSamples.Added(cart, Added),
            Deleted(legacy, Gone),
        ];
        return new RuleInputs(TestChanges: changes);
    }

    private static RuleInputs FullInputs()
    {
        static TestExecution Failing(string fqn, string? caseId) =>
            FindingSamples.Execution(IdentityKeys.ForRunName(fqn, caseId), fqn, caseId: caseId) with { Outcome = TestOutcome.Failed };

        return Inputs() with
        {
            Results = new TestRun(
            [
                NewSession("linux-x64", Failing("Shop.Tests.CartTests.Adds", "1"), Failing("Shop.Tests.CartTests.Adds", "2")),
                NewSession("windows-x64", Failing("Shop.Tests.CartTests.Clears", null)),
            ]),
        };
    }
}
