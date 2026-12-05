// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.Session.Identity;
using Xping.Session.Models.Runs;
using Xping.Testing;
using RunInput = Xping.Core.Results.RunInput;

namespace Xping.Reporters.Tests.Json;

/// <summary>
/// The check result goldens of Spec 007 §15, built in C# with fixed timing. Each is written byte
/// for byte to <c>samples/check-results/&lt;name&gt;.json</c>. Evidence kinds and data keys are
/// illustrative: each rule spec owns its kinds and changes these when it fixes them.
/// </summary>
internal static class CheckResultSamples
{
    public static string Directory { get; } = RepositoryPaths.Combine("samples", "check-results");

    private const string HistoryRef = "refs/heads/xping/history";
    private const string BaseSha = "4f1c2a9e8b7d6c5b4a3f2e1d0c9b8a7f6e5d4c3b";
    private const string HeadSha = "9a8b7c6d5e4f3a2b1c0d9e8f7a6b5c4d3e2f1a0b";
    private const string MergeSha = "c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d2";

    private static readonly ProducerInfo Producer = ProducerInfo.Xping("0.4.0+9a8b7c6");

    /// <summary>Every golden the writer writes, by file name without extension.</summary>
    public static IReadOnlyDictionary<string, CheckResult> All { get; } = new Dictionary<string, CheckResult>(StringComparer.Ordinal)
    {
        ["problem1-timeout"] = Problem1Timeout(),
        ["problem2-hollowed"] = Problem2Hollowed(),
        ["problem3-triage"] = Problem3Triage(),
        ["error-config"] = ErrorConfig(),
        ["no-history"] = NoHistory(),
        ["batch"] = Batch(),
        ["full"] = Full(),
        ["hostile-claim"] = HostileClaim(),
        ["many-failing"] = ManyFailing(),
        ["expectations"] = Expectations(),
        ["oversized"] = Oversized(),
    };

    /// <summary>The goldens of Spec 035 §13 that hold hundreds of findings of one shape, for the comment's caps.</summary>
    public static IReadOnlySet<string> Bulk { get; } = new HashSet<string>(StringComparer.Ordinal) { "many-failing", "expectations", "oversized" };

    /// <summary>
    /// The PR description of <c>hostile-claim</c> (Spec 030 §12.3): a backtick, HTML, a link, a
    /// mention, emphasis, a newline and a control character (BEL) next to "flaky".
    /// </summary>
    public static string HostileDescription =>
        "flaky `x` <script>alert(1)</script> [x](http://evil.example) @team **bold**" + "\n" + (char)7 + "!";

    public static string PathOf(string name) => Path.Combine(Directory, name + ".json");

    private static CheckResult Problem1Timeout()
    {
        const string file = "tests/Acme.Orders.Tests/OrderServiceTests.cs";
        const string test = "Acme.Orders.Tests.OrderServiceTests.OrderService_ProcessesBatch_Under250ms";
        const string environment = "linux-x64-ubuntu-24.04";

        ReportedFinding timeout = Finding(
            RuleIds.TimeoutLoosened,
            PolicyLevel.Warn,
            "Timeout raised 8× (250 ms → 2000 ms); p99 236 ms over the last 100 of 412 runs; runner 1.7× slower: re-run, don't change the test.",
            FactsTest(test),
            [new FindingLocation(file, LocationSide.Head, Span(13, 25, 13, 77))],
            [
                Evidence(
                    "timeoutChange",
                    EvidenceSource.Diff,
                    "Timeout raised from 250 ms to 2000 ms (8×).",
                    ("change", "raised"),
                    ("source", "cancellationToken"),
                    ("oldMs", 250L),
                    ("newMs", 2000L),
                    ("ratio", 8.0),
                    ("oldText", "new CancellationTokenSource(TimeSpan.FromMilliseconds(250))"),
                    ("newText", "new CancellationTokenSource(TimeSpan.FromSeconds(2))"),
                    ("oldLine", 13L),
                    ("newLine", 13L)),
                Evidence(
                    "durationBaseline",
                    EvidenceSource.History,
                    "p99 236 ms over the last 100 of 412 runs on `main`.",
                    ("p50Ms", 141.2),
                    ("p95Ms", 212.75),
                    ("p99Ms", 236.46),
                    ("samples", 100L),
                    ("window", 100L),
                    ("runs", 412L),
                    ("dispersion", 0.18),
                    ("quantile", "p99")),
                Evidence(
                    "runnerSpeed",
                    EvidenceSource.History,
                    "This run's runner was 1.7× slower than usual (median of 120 tests).",
                    ("factor", 1.7),
                    ("tests", 120L),
                    ("environmentKey", environment)),
                Evidence(
                    "timeoutVerdict",
                    EvidenceSource.Verdict,
                    "The old limit cleared p99 on `main`, and this runner was 1.7× slower: re-run, don't change the test.",
                    ("verdict", "rerun"),
                    ("oldMs", 250L),
                    ("p99Ms", 236.46),
                    ("environmentKey", environment),
                    ("factor", 1.7),
                    ("productionChanged", false)),
            ],
            historyConfidence: new HistoryConfidence(HistoryConfidenceLevel.High, 100));

        return Result(
            CheckMode.Ci,
            new CheckInputs
            {
                Provider = CiProvider.GitHub,
                Repository = "acme/orders",
                Event = RunEvent.PullRequest,
                Run = new RunInput("11223344556", 1),
                PullRequest = new PullRequestInput(218, "main", "perf/batch-timeout"),
                Base = new BaseInput(BaseSha, "main"),
                Head = new HeadInput(MergeSha, "refs/pull/218/merge"),
                Changes = new ChangeCounts(1, 1),
                Results = [new ResultFileInput("artifacts/test-results/orders.trx", ResultFormats.Trx, ResultFileState.Imported, 1, 412)],
                History = new HistoryInput(HistoryState.Available, HistoryRef, 412),
            },
            new PolicySummary(Authorship.Human, AppliedPolicy.Base, []),
            [timeout],
            [],
            [],
            Timing(2026, 11, 30, 9, 14, 3, 120, 6182));
    }

    private static CheckResult Problem2Hollowed()
    {
        const string file = "tests/Acme.Billing.Tests/FeeCalculatorTests.cs";
        const string standard = "Acme.Billing.Tests.FeeCalculatorTests.Calculate_StandardOrder_AppliesFeeAndTax";
        const string crossBorder = "Acme.Billing.Tests.FeeCalculatorTests.Calculate_CrossBorderOrder_AddsSurcharge";

        ReportedFinding AssertionRemoved(int line, string assertion, string root, ReportedSuppression? suppression = null) =>
            Finding(
                RuleIds.AssertionRemoved,
                PolicyLevel.Block,
                $"Assertion on `{root}` removed; nothing else checks it.",
                FactsTest(standard),
                [new FindingLocation(file, LocationSide.Base, Span(line, 9, line, 9 + assertion.Length))],
                [
                    Evidence(
                        "assertionRemoved",
                        EvidenceSource.Diff,
                        $"`{assertion}` removed.",
                        ("text", assertion),
                        ("root", root),
                        ("level", "exact"),
                        ("oldLine", (long)line)),
                ],
                discriminator: root,
                suppression: suppression);

        ReportedFinding skipped = Finding(
            RuleIds.TestSkipped,
            PolicyLevel.Warn,
            "Test skipped as flaky, but 0 failures in 380 runs on `main`.",
            FactsTest(crossBorder),
            [new FindingLocation(file, LocationSide.Head, Span(21, 5, 21, 26))],
            [
                Evidence(
                    "testSkipped",
                    EvidenceSource.Diff,
                    "Skip added by an attribute: `flaky`.",
                    ("change", "added"),
                    ("how", "attribute"),
                    ("scope", "test"),
                    ("conditional", false),
                    ("reason", "flaky"),
                    ("newLine", 21L)),
                Evidence(
                    "flakinessClaim",
                    EvidenceSource.Diff,
                    "The skip reason says flaky: `flaky`.",
                    ("from", "skipReason"),
                    ("keyword", "flaky"),
                    ("excerpt", "flaky"),
                    ("namesTest", false),
                    ("targeted", false)),
                Evidence(
                    "failureHistory",
                    EvidenceSource.History,
                    "0 failures in 380 runs on `main`.",
                    ("runs", 380L),
                    ("firstAttemptFailures", 0L),
                    ("finalFailures", 0L),
                    ("flakyRuns", 0L),
                    ("rate", 0.0),
                    ("rateLow", 0.0),
                    ("rateHigh", 0.0097),
                    ("runsSinceLastFailure", 380L),
                    ("environmentKey", "linux-x64-ubuntu-24.04"),
                    ("test", crossBorder)),
                Evidence(
                    "flakinessVerdict",
                    EvidenceSource.Verdict,
                    "History doesn't back the claim: 0 failures in 380 runs on `main`.",
                    ("verdict", "notFlaky"),
                    ("firstAttemptFailures", 0L),
                    ("runs", 380L),
                    ("environmentKey", "linux-x64-ubuntu-24.04")),
            ],
            historyConfidence: new HistoryConfidence(HistoryConfidenceLevel.High, 380));

        ReportedFinding mocked = Finding(
            RuleIds.SutMocked,
            PolicyLevel.Block,
            "Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return.",
            FactsTest(standard),
            [new FindingLocation(file, LocationSide.Head, Span(12, 26, 12, 52))],
            [
                Evidence(
                    "mockReplacedReal",
                    EvidenceSource.Diff,
                    "Real `FeeCalculator` replaced by a mock of `IFeeCalculator`: `new Mock<IFeeCalculator>()`.",
                    ("type", "FeeCalculator"),
                    ("via", "new"),
                    ("oldVariable", "calculator"),
                    ("oldLine", 12L),
                    ("mockType", "IFeeCalculator"),
                    ("mockVariable", "calculator"),
                    ("library", "moq"),
                    ("partial", false),
                    ("mockText", "new Mock<IFeeCalculator>()"),
                    ("newLine", 12L)),
                Evidence(
                    "mockReturnAsserted",
                    EvidenceSource.Diff,
                    "`Assert.Equal(42.50m, fee)` checks `fee`, which comes from mock `calculator`, and expects what its setup returns: `42.5`.",
                    ("root", "fee"),
                    ("text", "Assert.Equal(42.50m, fee)"),
                    ("newLine", 18L),
                    ("mockVariable", "calculator"),
                    ("mockType", "IFeeCalculator"),
                    ("library", "moq"),
                    ("expectsSetupReturn", true),
                    ("member", "Calculate"),
                    ("returns", "42.5"),
                    ("setupLine", 13L)),
            ]);

        var suppression = new ReportedSuppression(
            SuppressionSource.Inline,
            [RuleIds.AssertionRemoved],
            "Currency is checked by CurrencyTests.",
            file,
            16,
            AddedInChange: true);

        return Result(
            CheckMode.Ci,
            new CheckInputs
            {
                Provider = CiProvider.GitHub,
                Repository = "acme/billing",
                Event = RunEvent.PullRequest,
                Run = new RunInput("11223399001", 1),
                PullRequest = new PullRequestInput(73, "main", "agent/fee-calculator-refactor"),
                Base = new BaseInput(BaseSha, "main"),
                Head = new HeadInput(MergeSha, "refs/pull/73/merge"),
                Changes = new ChangeCounts(3, 1),
                Results = [new ResultFileInput("artifacts/test-results/billing.trx", ResultFormats.Trx, ResultFileState.Imported, 1, 186)],
                History = new HistoryInput(HistoryState.Available, HistoryRef, 380),
            },
            new PolicySummary(
                Authorship.Agent,
                AppliedPolicy.Agent,
                [new PolicySignal("coAuthoredBy", "`Co-authored-by: Claude` in 3 commits.")]),
            [
                AssertionRemoved(19, "Assert.Equal(8.93m, breakdown.Tax)", "breakdown.Tax"),
                AssertionRemoved(20, "Assert.Equal(51.43m, breakdown.Total)", "breakdown.Total"),
                skipped,
                mocked,
            ],
            [AssertionRemoved(21, "Assert.Equal(\"EUR\", breakdown.Currency)", "breakdown.Currency", suppression)],
            [],
            Timing(2026, 11, 30, 10, 2, 41, 7, 7310));
    }

    private static CheckResult Problem3Triage()
    {
        const string ciEnvironment = "linux-x64-ubuntu-24.04";
        const string inventory = "Acme.Orders.Tests.InventoryTests.Reserve_ConcurrentOrders_KeepsStockConsistent";
        const string discount = "Acme.Billing.Tests.DiscountTests.Apply_LoyaltyTier_ReducesTotal";

        ReportedEvidence Failed(string name) =>
            Evidence(
                "testFailed",
                EvidenceSource.Results,
                $"`{name}` failed with `System.InvalidOperationException` in the test.",
                ("exceptionType", "System.InvalidOperationException"),
                ("site", "test"));

        ReportedFinding flaky = Finding(
            RuleIds.FailureTriage,
            PolicyLevel.Info,
            "Flaky on `main` (6.1 %), not linked to this change: re-run (history from another environment).",
            ResultsTest(inventory),
            [new FindingLocation("tests/Acme.Orders.Tests/InventoryTests.cs", LocationSide.Head, Span(42, 1, 43, 1))],
            [
                Failed("InventoryTests.Reserve_ConcurrentOrders_KeepsStockConsistent"),
                Evidence(
                    "failureHistory",
                    EvidenceSource.History,
                    "23 of 376 runs on `main` failed first time (6.1 %); 20 passed on retry.",
                    ("runs", 376L),
                    ("firstAttemptFailures", 23L),
                    ("finalFailures", 3L),
                    ("flakyRuns", 20L),
                    ("rate", 0.061),
                    ("rateLow", 0.041),
                    ("rateHigh", 0.0901),
                    ("runsSinceLastFailure", 2L),
                    ("lastFailure", "2026-11-28T17:40:12.000Z"),
                    ("environmentKey", ciEnvironment),
                    ("ownEnvironment", false)),
                Evidence(
                    "triageVerdict",
                    EvidenceSource.Verdict,
                    "Verdict: re-run, from history on `main`.",
                    ("verdict", "rerun"),
                    ("reason", "flakyOnMain"),
                    ("source", "history"),
                    ("linked", false)),
            ],
            historyConfidence: new HistoryConfidence(HistoryConfidenceLevel.High, 376));

        ReportedFinding regression = Finding(
            RuleIds.FailureTriage,
            PolicyLevel.Info,
            "Never failed in 377 runs on `main`, and this change touches it: investigate (history from another environment).",
            ResultsTest(discount),
            [],
            [
                Failed("DiscountTests.Apply_LoyaltyTier_ReducesTotal"),
                Evidence(
                    "changeLink",
                    EvidenceSource.Diff,
                    "`src/Acme.Billing/Discount.cs` changed in this diff; it matches the test class's name.",
                    ("link", "namesChangedFile"),
                    ("paths", EvidenceValue.List(["src/Acme.Billing/Discount.cs"]))),
                Evidence(
                    "failureHistory",
                    EvidenceSource.History,
                    "0 failures in 377 runs on `main`.",
                    ("runs", 377L),
                    ("firstAttemptFailures", 0L),
                    ("finalFailures", 0L),
                    ("flakyRuns", 0L),
                    ("rate", 0.0),
                    ("rateLow", 0.0),
                    ("rateHigh", 0.0098),
                    ("runsSinceLastFailure", 377L),
                    ("environmentKey", ciEnvironment),
                    ("ownEnvironment", false)),
                Evidence(
                    "triageVerdict",
                    EvidenceSource.Verdict,
                    "Verdict: investigate, from history on `main`.",
                    ("verdict", "investigate"),
                    ("reason", "neverFailsOnMain"),
                    ("source", "history"),
                    ("linked", true)),
            ],
            historyConfidence: new HistoryConfidence(HistoryConfidenceLevel.High, 377));

        return Result(
            CheckMode.Local,
            new CheckInputs
            {
                Base = new BaseInput(BaseSha, "origin/main", new DateTimeOffset(2026, 11, 30, 8, 55, 19, TimeSpan.Zero)),
                Head = new HeadInput(HeadSha, "feature/loyalty-discount", WorkingTree: true),
                Changes = new ChangeCounts(4, 1),
                Results = [new ResultFileInput("TestResults/results.trx", ResultFormats.Trx, ResultFileState.Imported, 1, 214)],
                History = new HistoryInput(HistoryState.Available, HistoryRef, 377),
            },
            new PolicySummary(Authorship.Unknown, AppliedPolicy.Base, []),
            [flaky, regression],
            [],
            [],
            Timing(2026, 11, 30, 11, 20, 0, 504, 2950));
    }

    private static CheckResult ErrorConfig() =>
        new(
            CheckResultSchema.Current,
            Producer,
            CheckMode.Ci,
            CheckOutcome.Error,
            ExitCodes.InputError,
            new CheckInputs
            {
                Provider = CiProvider.AzureDevOps,
                Repository = "Acme/Payments",
                Event = RunEvent.PullRequest,
                Run = new RunInput("20871", 1),
                PullRequest = new PullRequestInput(1406, "main", "feature/retry-policy"),
                Base = new BaseInput(BaseSha, "main"),
                Head = new HeadInput(MergeSha, "refs/pull/1406/merge"),
            },
            Policy: null,
            [],
            [],
            [
                DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, "Unknown key `polcy`.", ".xping.yml", 3, 1),
                DiagnosticCodes.Create(
                    DiagnosticCodes.ConfigInvalid,
                    "`level` must be one of `off`, `info`, `warn`, `block`.",
                    ".xping.yml",
                    9,
                    14),
            ],
            Timing(2026, 11, 30, 12, 0, 0, 0, 412, stages: ["startup", "provider", "git"]));

    private static CheckResult NoHistory()
    {
        const string test = "Acme.Platform.Billing.Tests.InvoiceTests.Total_IncludesShipping";

        ReportedFinding missing = Finding(
            RuleIds.FingerprintMissing,
            PolicyLevel.Info,
            "`InvoiceTests.Total_IncludesShipping` has no fingerprint, so a rename starts a new history.",
            FactsTest(test),
            [new FindingLocation("tests/Billing.Tests/InvoiceTests.cs", LocationSide.Head, Span(14, 5, 22, 6))],
            [
                Evidence(
                    "fingerprintMissing",
                    EvidenceSource.Diff,
                    "The test is new and has no `[TestFingerprint]` or `// xping:fp`.",
                    ("change", "added"),
                    ("framework", "xunit")),
            ]);

        return Result(
            CheckMode.Ci,
            new CheckInputs
            {
                Provider = CiProvider.GitLab,
                Repository = "acme/platform/billing",
                Event = RunEvent.PullRequest,
                Run = new RunInput("8812345"),
                PullRequest = new PullRequestInput(57, "main", "invoice-shipping"),
                Base = new BaseInput(BaseSha, "main"),
                Head = new HeadInput(HeadSha, "invoice-shipping"),
                Changes = new ChangeCounts(2, 1),
                Results = [new ResultFileInput("reports/junit.xml", ResultFormats.JUnit, ResultFileState.Imported, 1, 96)],
                History = new HistoryInput(HistoryState.Missing),
            },
            new PolicySummary(Authorship.Human, AppliedPolicy.Base, []),
            [missing],
            [],
            [],
            Timing(2026, 11, 30, 13, 45, 10, 250, 3104));
    }

    private static CheckResult Batch() =>
        Result(
            CheckMode.Batch,
            new CheckInputs
            {
                Base = new BaseInput(BaseSha, "v1.4.0"),
                Head = new HeadInput(HeadSha, "v1.5.0"),
                Changes = new ChangeCounts(37, 9),
            },
            new PolicySummary(Authorship.Unknown, AppliedPolicy.Base, []),
            [],
            [],
            [new Diagnostic("XPD029", DiagnosticSeverity.Info, "No test results: skipped XP005.")],
            Timing(2026, 11, 30, 14, 0, 0, 0, 1288, stages: ["git", "analysis", "rules", "policy"]));

    private static CheckResult Full()
    {
        const string orders = "tests/Acme.Orders.Tests/OrderServiceTests.cs";
        const string environment = "linux-x64-ubuntu-24.04";

        ReportedFinding assertion = Finding(
            RuleIds.AssertionRemoved,
            PolicyLevel.Block,
            "Assertion on `result.Processed` removed; nothing else checks it.",
            FactsTest(
                "Acme.Orders.Tests.OrderServiceTests.ProcessAsync_FullBatch_ProcessesAll",
                fingerprint: "7Q2M4KX9",
                previousName: "Acme.Orders.Tests.OrderServiceTests.ProcessAsync_ProcessesAll"),
            [
                new FindingLocation(orders, LocationSide.Head, Span(30, 5, 38, 6)),
                new FindingLocation(orders, LocationSide.Base, Span(36, 9, 36, 44)),
            ],
            [
                Evidence(
                    "assertionRemoved",
                    EvidenceSource.Diff,
                    "`Assert.Equal(500, result.Processed)` removed.",
                    ("text", "Assert.Equal(500, result.Processed)"),
                    ("root", "result.Processed"),
                    ("level", "exact"),
                    ("oldLine", 36L)),
            ],
            discriminator: "result.Processed");

        ReportedFinding triage = Finding(
            RuleIds.FailureTriage,
            PolicyLevel.Info,
            "Flaky on `main` (4.8 %), same failure as there: re-run.",
            ResultsTest("Acme.Orders.Tests.ShippingTests.Quote_ForRegion", caseId: "region-eu"),
            [new FindingLocation("tests/Acme.Orders.Tests/ShippingTests.cs", LocationSide.Head, Span(55, 1, 56, 1))],
            [
                Evidence(
                    "testFailed",
                    EvidenceSource.Results,
                    "`ShippingTests.Quote_ForRegion(region: \"eu\")` failed with `System.TimeoutException` in a dependency.",
                    ("exceptionType", "System.TimeoutException"),
                    ("site", "dependency")),
                Evidence(
                    "rerunAttempts",
                    EvidenceSource.Attempts,
                    "Passed on 2 of 3 re-runs from framework retries.",
                    ("attempts", 3L),
                    ("passed", 2L),
                    ("source", "frameworkRetry"),
                    ("durationsMs", EvidenceValue.List([812.5, 799.0, 1E-07]))),
                Evidence(
                    "failureHistory",
                    EvidenceSource.History,
                    "2 of 42 runs on `main` failed first time (4.8 %); 2 passed on retry.",
                    ("runs", 42L),
                    ("firstAttemptFailures", 2L),
                    ("finalFailures", 0L),
                    ("flakyRuns", 2L),
                    ("rate", 0.048),
                    ("runsSinceLastFailure", 11L),
                    ("environmentKey", environment),
                    ("target", "net10.0"),
                    ("ownEnvironment", true)),
                Evidence(
                    "triageVerdict",
                    EvidenceSource.Verdict,
                    "Verdict: re-run, from framework retries.",
                    ("verdict", "rerun"),
                    ("reason", "flakyOnMain"),
                    ("source", "frameworkRetry")),
            ],
            historyConfidence: new HistoryConfidence(HistoryConfidenceLevel.Medium, 42));

        ReportedFinding fingerprint = Finding(
            RuleIds.FingerprintChanged,
            PolicyLevel.Info,
            "Fingerprint of `InventoryTests.Reserve_LowStock_Fails` changed from `A1B2C3D4` to `Z9Y8X7W6`.",
            FactsTest("Acme.Orders.Tests.InventoryTests.Reserve_LowStock_Fails", fingerprint: "Z9Y8X7W6"),
            [
                new FindingLocation(
                    "tests/Acme.Orders.Tests/Legacy/InventoryTests.cs",
                    LocationSide.Base,
                    Span(18, 5, 18, 32),
                    headPath: "tests/Acme.Orders.Tests/InventoryTests.cs"),
            ],
            [
                Evidence(
                    "fingerprintChange",
                    EvidenceSource.Diff,
                    "`[TestFingerprint(\"A1B2C3D4\")]` became `[TestFingerprint(\"Z9Y8X7W6\")]`.",
                    ("oldFingerprint", "A1B2C3D4"),
                    ("newFingerprint", "Z9Y8X7W6"),
                    ("renamedFile", true)),
            ],
            confidence: DetectionConfidence.Medium,
            ceiling: PolicyLevel.Info);

        ReportedFinding expectation = Finding(
            RuleIds.ExpectationChanged,
            PolicyLevel.Warn,
            "Expected value on `quote.Total` changed from `12.5` to `14` with no change to `ShippingQuote`. Was the old value wrong?",
            FactsTest("Acme.Orders.Tests.ShippingTests.Quote_ForRegion"),
            [new FindingLocation("tests/Acme.Orders.Tests/ShippingTests.cs", LocationSide.Head, Span(61, 9, 61, 44))],
            [
                Evidence(
                    "expectationChange",
                    EvidenceSource.Diff,
                    "Expected value on `quote.Total` changed from `12.5` to `14`.",
                    ("root", "quote.Total"),
                    ("oldValues", EvidenceValue.List(["12.5"])),
                    ("newValues", EvidenceValue.List(["14"]))),
                Evidence(
                    "changeClaim",
                    EvidenceSource.PullRequest,
                    "The pull request says: `fix shipping rounding`.",
                    ("claim", "fix shipping rounding"),
                    ("where", "title")),
                Evidence(
                    "expectationHistory",
                    EvidenceSource.History,
                    "The old value held in 12 runs on `main`.",
                    ("runs", 12L),
                    ("held", true)),
            ],
            ceiling: PolicyLevel.Warn,
            historyConfidence: new HistoryConfidence(HistoryConfidenceLevel.Low, 12));

        ReportedFinding pipeline = Finding(
            RuleIds.PipelineWeakened,
            PolicyLevel.Block,
            "The test step now ignores failures: `continue-on-error: true`.",
            new ReportedFileSubject(".github/workflows/ci.yml"),
            [new FindingLocation(".github/workflows/ci.yml", LocationSide.Head)],
            [
                Evidence(
                    "testStepWeakened",
                    EvidenceSource.Diff,
                    "`continue-on-error: true` added to step `test` on lines 41 and 42.",
                    ("step", "test"),
                    ("change", "continueOnError"),
                    ("lines", EvidenceValue.List([41L, 42L])),
                    ("flags", EvidenceValue.List([EvidenceValue.Of(true), EvidenceValue.Of(false)]))),
            ]);

        ReportedFinding skipped = Finding(
            RuleIds.TestSkipped,
            PolicyLevel.Warn,
            "Test skipped as flaky, but it never failed in 380 runs on `main`.",
            FactsTest("Acme.Orders.Tests.RefundTests.Refund_PartialOrder_RestoresStock"),
            [new FindingLocation("tests/Acme.Orders.Tests/RefundTests.cs", LocationSide.Head, Span(12, 5, 12, 26))],
            [
                Evidence(
                    "testSkipped",
                    EvidenceSource.Diff,
                    "Skipped with `[Fact(Skip = \"flaky\")]`.",
                    ("how", "skipAttribute"),
                    ("text", "[Fact(Skip = \"flaky\")]"),
                    ("newLine", 12L)),
            ],
            historyConfidence: new HistoryConfidence(HistoryConfidenceLevel.High, 380),
            suppression: new ReportedSuppression(
                SuppressionSource.Config,
                [RuleIds.TestSkipped],
                "Quarantined until #412 is fixed.",
                ".xping.yml",
                18,
                Test: "Acme.Orders.Tests.RefundTests.Refund_PartialOrder_RestoresStock",
                AddedInChange: false));

        ReportedFinding duplicated = Finding(
            RuleIds.FingerprintDuplicated,
            PolicyLevel.Warn,
            "Fingerprint `K3L4M5N6` is also used by `LegacyOrderTests.Create_Works`.",
            FactsTest("Acme.Orders.Tests.Legacy.LegacyOrderTests.Create_Copy", fingerprint: "K3L4M5N6"),
            [new FindingLocation("tests/Legacy/LegacyOrderTests.cs", LocationSide.Head, Span(40, 5, 40, 32))],
            [
                Evidence(
                    "fingerprintShared",
                    EvidenceSource.Diff,
                    "`LegacyOrderTests.Create_Works` has the same fingerprint.",
                    ("fingerprint", "K3L4M5N6"),
                    ("others", EvidenceValue.List(["Acme.Orders.Tests.Legacy.LegacyOrderTests.Create_Works"]))),
            ],
            suppression: new ReportedSuppression(
                SuppressionSource.Config,
                [RuleIds.FingerprintDuplicated, RuleIds.FingerprintMissing],
                "Legacy tests are being rewritten in ORD-88.",
                ".xping.yml",
                24,
                Path: "tests/Legacy/**",
                AddedInChange: true));

        ReportedFinding unfingerprinted = Finding(
            RuleIds.FingerprintMissing,
            PolicyLevel.Info,
            "`LegacyOrderTests.Cancel_Works` has no fingerprint, so a rename starts a new history.",
            FactsTest("Acme.Orders.Tests.Legacy.LegacyOrderTests.Cancel_Works"),
            [new FindingLocation("tests/Legacy/LegacyOrderTests.cs", LocationSide.Head, Span(52, 5, 60, 6))],
            [
                Evidence(
                    "fingerprintMissing",
                    EvidenceSource.Diff,
                    "The test is new and has no `[TestFingerprint]` or `// xping:fp`.",
                    ("change", "added"),
                    ("framework", "xunit")),
            ],
            suppression: new ReportedSuppression(
                SuppressionSource.Inline,
                [RuleIds.FingerprintMissing],
                "Generated test; fingerprints come with ORD-88.",
                "tests/Legacy/LegacyOrderTests.cs",
                51));

        return Result(
            CheckMode.Ci,
            new CheckInputs
            {
                Provider = CiProvider.GitHub,
                Repository = "acme/orders",
                Event = RunEvent.MergeQueue,
                Run = new RunInput("11223377889", 2),
                PullRequest = new PullRequestInput(231, "main", "shipping-quotes"),
                Base = new BaseInput(BaseSha, "main", new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero)),
                Head = new HeadInput(MergeSha, "gh-readonly-queue/main/pr-231-4f1c2a9", WorkingTree: true),
                Changes = new ChangeCounts(9, 4),
                Results =
                [
                    new ResultFileInput("artifacts/broken.trx", ResultFormats.Trx, ResultFileState.Failed),
                    new ResultFileInput("artifacts/orders.trx", ResultFormats.Trx, ResultFileState.Imported, 1, 240),
                    new ResultFileInput("artifacts/xping/session.json", ResultFormats.XpingSession, ResultFileState.Imported, 2, 18),
                ],
                History = new HistoryInput(HistoryState.Unreadable, HistoryRef),
            },
            new PolicySummary(
                Authorship.Unknown,
                AppliedPolicy.Base,
                [new PolicySignal("agentBranchName", "Branch `shipping-quotes` doesn't name an agent, but a commit trailer does.")]),
            [assertion, triage, fingerprint, expectation, pipeline],
            [skipped, duplicated, unfingerprinted],
            [
                DiagnosticCodes.Create(
                    DiagnosticCodes.InputUnreadable, "Not valid XML: unexpected end of file on line 1201.", "artifacts/broken.trx", 1201, 3),
                DiagnosticCodes.Create(
                    DiagnosticCodes.TestsWithoutFingerprint,
                    "12 tests have no fingerprint and are keyed by name, for example `OrderServiceTests.Create_Works`.",
                    "artifacts/orders.trx"),
                DiagnosticCodes.Create(
                    DiagnosticCodes.BaseConfigUnusable,
                    "Unknown key `polcy`.",
                    BaseSha + ":.xping.yml",
                    4,
                    3),
                DiagnosticCodes.Create(
                    DiagnosticCodes.HistoryFileInvalid,
                    "History file `stats/state.json` doesn't match the schema; the check goes on without history."),
            ],
            Timing(
                2026,
                11,
                30,
                9,
                14,
                3,
                120,
                8421,
                stages: ["startup", "provider", "git", "analysis", "import", "history", "rules", "policy", "posting"]));
    }

    // Spec 034 §9: one XP003 warn finding whose claim comes from a hostile PR description. Its
    // message and claim text quote it with FindingText.Quote, as XP003 does.
    private static CheckResult HostileClaim()
    {
        const string test = "Acme.Shop.Tests.CheckoutTests.Pay_WithSavedCard_Charges";
        string quoted = FindingText.Quote(HostileDescription);

        ReportedFinding skipped = Finding(
            RuleIds.TestSkipped,
            PolicyLevel.Warn,
            FindingText.Sentence($"Test skipped as flaky: {quoted}; 0 failures in 120 runs on `main`."),
            FactsTest(test),
            [new FindingLocation("tests/Acme.Shop.Tests/CheckoutTests.cs", LocationSide.Head, Span(33, 5, 33, 26))],
            [
                Evidence(
                    "testSkipped",
                    EvidenceSource.Diff,
                    "Skip added by an attribute.",
                    ("change", "added"),
                    ("how", "attribute"),
                    ("scope", "test"),
                    ("conditional", false),
                    ("newLine", 33L)),
                Evidence(
                    "flakinessClaim",
                    EvidenceSource.PullRequest,
                    FindingText.Sentence($"The pull request description says flaky: {quoted}."),
                    ("from", "description"),
                    ("keyword", "flaky"),
                    ("excerpt", "flaky `x` <script>alert(1)</script> [x](http://evil.example) @team **bold** !"),
                    ("namesTest", false),
                    ("targeted", false)),
            ]);

        return Result(
            CheckMode.Ci,
            new CheckInputs
            {
                Provider = CiProvider.GitHub,
                Repository = "acme/shop",
                Event = RunEvent.PullRequest,
                Run = new RunInput("11223355667", 1),
                PullRequest = new PullRequestInput(301, "main", "checkout-skip"),
                Base = new BaseInput(BaseSha, "main"),
                Head = new HeadInput(MergeSha, "refs/pull/301/merge"),
                Changes = new ChangeCounts(1, 1),
                Results = [new ResultFileInput("artifacts/test-results/shop.trx", ResultFormats.Trx, ResultFileState.Imported, 1, 88)],
                History = new HistoryInput(HistoryState.Available, HistoryRef, 120),
            },
            new PolicySummary(Authorship.Human, AppliedPolicy.Base, []),
            [skipped],
            [],
            [],
            Timing(2026, 11, 30, 15, 30, 0, 0, 4210));
    }

    // Spec 035 §13: 200 tests failing at once (a database outage, Spec 032 §17), one of them on a
    // second environment too. Pins the comment's FailingTests cap, which counts tests.
    private static CheckResult ManyFailing()
    {
        const string file = "tests/Acme.Orders.Tests/OrderRepositoryTests.cs";
        List<ReportedFinding> findings = [];
        for (int i = 1; i <= 200; i++)
        {
            string name = $"Acme.Orders.Tests.OrderRepositoryTests.Query_{i:D3}_ReturnsOrders";
            IEnumerable<string?> environments = i == 1 ? [null, "windows-x64"] : [null];
            foreach (string? environment in environments)
            {
                findings.Add(Finding(
                    RuleIds.FailureTriage,
                    PolicyLevel.Info,
                    "Never failed in 120 runs on `main`, and this change doesn't touch it: investigate the environment.",
                    ResultsTest(name),
                    [new FindingLocation(file, LocationSide.Head, Span(10 + (i * 8), 1, 11 + (i * 8), 1))],
                    [
                        Evidence(
                            "testFailed",
                            EvidenceSource.Results,
                            "Failed with `Npgsql.NpgsqlException` in the test.",
                            ("exceptionType", "Npgsql.NpgsqlException"),
                            ("site", "test")),
                    ],
                    discriminator: environment));
            }
        }

        return Result(
            CheckMode.Ci,
            new CheckInputs
            {
                Provider = CiProvider.GitHub,
                Repository = "acme/orders",
                Event = RunEvent.PullRequest,
                Run = new RunInput("11223377889", 1),
                PullRequest = new PullRequestInput(412, "main", "orders-index"),
                Base = new BaseInput(BaseSha, "main"),
                Head = new HeadInput(MergeSha, "refs/pull/412/merge"),
                Changes = new ChangeCounts(2, 0),
                Results = [new ResultFileInput("artifacts/test-results/orders.trx", ResultFormats.Trx, ResultFileState.Imported, 1, 640)],
                History = new HistoryInput(HistoryState.Available, HistoryRef, 120),
            },
            new PolicySummary(Authorship.Human, AppliedPolicy.Base, []),
            InFindingOrder(findings),
            [],
            [],
            Timing(2026, 11, 30, 16, 0, 0, 0, 5120));
    }

    // Spec 035 §13: 40 XP009 info findings over three classes under test and one finding group
    // without a class. Pins the grouping and both of the section's caps.
    private static CheckResult Expectations()
    {
        (string? Class, string File, int Count)[] groups =
        [
            ("FeeCalculator", "tests/Acme.Billing.Tests/FeeCalculatorTests.cs", 12),
            ("TaxCalculator", "tests/Acme.Billing.Tests/TaxCalculatorTests.cs", 8),
            ("DiscountPolicy", "tests/Acme.Billing.Tests/DiscountPolicyTests.cs", 3),
            (null, "tests/Acme.Billing.Tests/InvoiceTests.cs", 17),
        ];

        List<ReportedFinding> findings = [];
        foreach ((string? type, string file, int count) in groups)
        {
            string testClass = Path.GetFileNameWithoutExtension(file);
            for (int i = 1; i <= count; i++)
            {
                List<(string, object)> data = [("oldText", $"{i}.00m"), ("newText", $"{i}.50m")];
                if (type is not null)
                    data.Add(("classUnderTest", type));

                findings.Add(Finding(
                    RuleIds.ExpectationChanged,
                    PolicyLevel.Info,
                    $"Expected value changed from `{i}.00m` to `{i}.50m`.",
                    FactsTest($"Acme.Billing.Tests.{testClass}.Case_{i:D2}"),
                    [new FindingLocation(file, LocationSide.Head, Span(10 * i, 9, 10 * i, 40))],
                    [Evidence("expectedValueChanged", EvidenceSource.Diff, $"`{i}.00m` → `{i}.50m`.", [.. data])]));
            }
        }

        return Result(
            CheckMode.Ci,
            new CheckInputs
            {
                Provider = CiProvider.GitHub,
                Repository = "acme/billing",
                Event = RunEvent.PullRequest,
                Run = new RunInput("11223388990", 1),
                PullRequest = new PullRequestInput(88, "main", "rounding-rules"),
                Base = new BaseInput(BaseSha, "main"),
                Head = new HeadInput(MergeSha, "refs/pull/88/merge"),
                Changes = new ChangeCounts(5, 4),
                Results = [new ResultFileInput("artifacts/test-results/billing.trx", ResultFormats.Trx, ResultFileState.Imported, 1, 214)],
                History = new HistoryInput(HistoryState.Available, HistoryRef, 300),
            },
            new PolicySummary(Authorship.Human, AppliedPolicy.Base, []),
            InFindingOrder(findings),
            [],
            [],
            Timing(2026, 11, 30, 16, 30, 0, 0, 3300));
    }

    // Spec 004 §5.1's order for findings of one rule, all on head with a span: path, line, column, ID.
    private static List<ReportedFinding> InFindingOrder(IEnumerable<ReportedFinding> findings) =>
    [
        .. findings
            .OrderBy(finding => finding.Locations[0].Path, StringComparer.Ordinal)
            .ThenBy(finding => finding.Locations[0].Span!.Line)
            .ThenBy(finding => finding.Locations[0].Span!.Column)
            .ThenBy(finding => finding.Id, StringComparer.Ordinal),
    ];

    // Spec 035 §13: 400 XP001 block findings with long messages and evidence, far over the
    // comment's budget. Pins truncation.
    private static CheckResult Oversized()
    {
        List<ReportedFinding> findings = [];
        for (int i = 1; i <= 400; i++)
        {
            string file = $"tests/Acme.Ledger.Tests/Postings/PostingRulesFor{(i - 1) / 50:D2}Tests.cs";
            string root = $"ledger.Entries[{i}].PostingAmountInReportingCurrency";
            int line = 20 + (((i - 1) % 50) * 12);
            findings.Add(Finding(
                RuleIds.AssertionRemoved,
                PolicyLevel.Block,
                $"Assertion on `{root}` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry {i}.",
                FactsTest($"Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry{i:D3}_RoundsToReportingCurrency"),
                [new FindingLocation(file, LocationSide.Base, Span(line, 9, line, 80))],
                [
                    Evidence(
                        "assertionRemoved",
                        EvidenceSource.Diff,
                        $"`Assert.Equal(expected.PostingAmountInReportingCurrency, {root})` removed from the test, with the two assertions that checked its rounding.",
                        ("root", root),
                        ("oldLine", (long)line)),
                ],
                discriminator: root));
        }

        return Result(
            CheckMode.Ci,
            new CheckInputs
            {
                Provider = CiProvider.GitHub,
                Repository = "acme/ledger",
                Event = RunEvent.PullRequest,
                Run = new RunInput("11223399112", 1),
                PullRequest = new PullRequestInput(905, "main", "postings-rewrite"),
                Base = new BaseInput(BaseSha, "main"),
                Head = new HeadInput(MergeSha, "refs/pull/905/merge"),
                Changes = new ChangeCounts(8, 8),
                Results = [new ResultFileInput("artifacts/test-results/ledger.trx", ResultFormats.Trx, ResultFileState.Imported, 1, 2400)],
                History = new HistoryInput(HistoryState.Available, HistoryRef, 250),
            },
            new PolicySummary(Authorship.Human, AppliedPolicy.Base, []),
            findings,
            [],
            [],
            Timing(2026, 11, 30, 17, 0, 0, 0, 9100));
    }

    private static CheckResult Result(
        CheckMode mode,
        CheckInputs inputs,
        PolicySummary policy,
        IReadOnlyList<ReportedFinding> findings,
        IReadOnlyList<ReportedFinding> suppressed,
        IReadOnlyList<Diagnostic> diagnostics,
        CheckTiming timing)
    {
        CheckOutcome outcome = CheckOutcomes.From(findings);
        return new CheckResult(
            CheckResultSchema.Current,
            Producer,
            mode,
            outcome,
            CheckOutcomes.ExitCode(outcome),
            inputs,
            policy,
            findings,
            suppressed,
            diagnostics,
            timing);
    }

    private static ReportedFinding Finding(
        string ruleId,
        PolicyLevel level,
        string message,
        ReportedSubject subject,
        IReadOnlyList<FindingLocation> locations,
        IReadOnlyList<ReportedEvidence> evidence,
        DetectionConfidence confidence = DetectionConfidence.High,
        PolicyLevel? ceiling = null,
        HistoryConfidence? historyConfidence = null,
        string? discriminator = null,
        ReportedSuppression? suppression = null)
    {
        RuleDescriptor descriptor = RuleCatalog.Find(ruleId)!;

        // The ID hashes the rule, the anchor and the discriminator (Spec 004 §5); ForExecution
        // hashes any anchor, so the goldens carry real IDs for their subjects.
        string anchor = subject switch
        {
            ReportedTestSubject test => test.Key,
            ReportedFileSubject file => "file:" + file.Path,
            _ => throw new ArgumentException("Unknown subject.", nameof(subject)),
        };
        string id = FindingIds.ForExecution(ruleId, anchor, discriminator).Value;

        return new ReportedFinding(
            id,
            ruleId,
            descriptor.Slug,
            descriptor.Title,
            descriptor.Category,
            level,
            message,
            subject,
            locations,
            evidence,
            confidence,
            ceiling,
            historyConfidence,
            discriminator,
            suppression);
    }

    private static ReportedTestSubject FactsTest(string name, string? fingerprint = null, string? previousName = null) =>
        new(
            fingerprint is null ? IdentityKeys.ForRunName(name, null) : IdentityKeys.ForFingerprint(fingerprint, null, null),
            SubjectOrigin.Facts,
            name,
            fingerprint,
            PreviousName: previousName);

    private static ReportedTestSubject ResultsTest(string name, string? caseId = null) =>
        new(IdentityKeys.ForRunName(name, caseId), SubjectOrigin.Results, name, CaseId: caseId);

    private static ReportedEvidence Evidence(
        string kind, EvidenceSource source, string text, params (string Key, object Value)[] data) =>
        new(
            kind,
            source,
            data.ToDictionary(
                entry => entry.Key,
                entry => entry.Value switch
                {
                    string value => EvidenceValue.Of(value),
                    long value => EvidenceValue.Of(value),
                    double value => EvidenceValue.Of(value),
                    bool value => EvidenceValue.Of(value),
                    EvidenceValue value => value,
                    _ => throw new ArgumentException($"Unsupported value for {entry.Key}.", nameof(data)),
                },
                StringComparer.Ordinal),
            text);

    private static Span Span(int line, int column, int endLine, int endColumn) =>
        new() { Line = line, Column = column, EndLine = endLine, EndColumn = endColumn };

    private static CheckTiming Timing(
        int year,
        int month,
        int day,
        int hour,
        int minute,
        int second,
        int millisecond,
        long durationMs,
        IReadOnlyList<string>? stages = null)
    {
        stages ??= ["startup", "provider", "git", "analysis", "import", "history", "rules", "policy"];

        // Split the duration over the stages: each gets an equal share and the first the rest, so
        // the stages add up to the total.
        long share = durationMs / stages.Count;
        StageTiming[] timings =
        [
            .. stages.Select((name, index) => new StageTiming(
                name, index == 0 ? durationMs - (share * (stages.Count - 1)) : share)),
        ];
        return new CheckTiming(
            new DateTimeOffset(year, month, day, hour, minute, second, millisecond, TimeSpan.Zero),
            durationMs,
            timings);
    }
}
