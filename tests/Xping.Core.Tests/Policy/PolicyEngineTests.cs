// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Findings;
using Xping.Core.Policy;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Tests.Config;
using Xping.Core.Tests.Findings;

namespace Xping.Core.Tests.Policy;

public sealed class PolicyEngineTests
{
    private const string Version = "schemaVersion: \"1.0\"\n";

    private static readonly AuthorshipVerdict Agent =
        new(Authorship.Agent, [new PolicySignal("coAuthor", "Co-authored-by: Claude in 3 commits.")]);

    private static readonly AuthorshipVerdict Human = new(Authorship.Human, []);

    private static readonly string?[] Paths =
    [
        null, "src/Cart.cs", "tests/CartTests.cs", "legacy/OldTests.cs", "legacy/deep/x/y.cs",
        "a/b.cs", "a/b/c.cs", ".github/workflows/ci.yml", "README.md",
    ];

    private static XpingConfig Config(string yaml) => ConfigTestHelpers.Valid(Version + yaml);

    private static RuleDescriptor Rule(string id) => RuleCatalog.Find(id)!;

    private static Finding At(string ruleId, string? path, PolicyLevel? ceiling = null, string? discriminator = null) =>
        new(
            FindingIds.ForFile(ruleId, path ?? "none.cs", discriminator),
            ruleId,
            new FileSubject(path ?? "none.cs"),
            path is null ? [] : [new FindingLocation(path, LocationSide.Head)],
            "Something changed.",
            [FindingSamples.DiffEvidence()],
            DetectionConfidence.High,
            ceiling);

    private static PolicyResult Resolve(ConfigSides sides, AuthorshipVerdict authorship, params Finding[] findings) =>
        PolicyEngine.Resolve(findings, sides, hasDiffBase: true, testChanges: null, authorship);

    private static PolicyLevel? LevelOf(ConfigSides sides, AuthorshipVerdict authorship, Finding finding) =>
        Resolve(sides, authorship, finding).Findings.SingleOrDefault()?.Level;

    private static PolicyLevel? LevelOf(XpingConfig config, Finding finding, AuthorshipVerdict? authorship = null) =>
        LevelOf(ConfigSides.Single(config), authorship ?? AuthorshipVerdict.Unknown, finding);

    // Resolution

    [Fact]
    public void CatalogDefaultApplies()
    {
        Assert.Equal(PolicyLevel.Warn, LevelOf(XpingConfig.Default, At(RuleIds.AssertionRemoved, "src/A.cs")));
        Assert.Equal(PolicyLevel.Info, LevelOf(XpingConfig.Default, At(RuleIds.FingerprintMissing, "src/A.cs")));
    }

    [Theory]
    [InlineData("policy:\n  default: block\n", PolicyLevel.Block)]
    [InlineData("policy:\n  default: block\n  categories:\n    weakening: info\n", PolicyLevel.Info)]
    [InlineData("policy:\n  default: info\n  categories:\n    weakening: off\n  rules:\n    XP001: block\n", PolicyLevel.Block)]
    [InlineData("policy:\n  categories:\n    fingerprint: block\n", PolicyLevel.Warn)]
    public void DefaultThenCategoryThenRule(string yaml, PolicyLevel expected) =>
        Assert.Equal(expected, LevelOf(Config(yaml), At(RuleIds.AssertionRemoved, "src/A.cs")));

    [Fact]
    public void AnOverrideDefaultBeatsARootRule()
    {
        XpingConfig config = Config(
            "policy:\n  rules:\n    XP001: block\n"
            + "overrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      default: info\n");

        Assert.Equal(PolicyLevel.Info, LevelOf(config, At(RuleIds.AssertionRemoved, "legacy/OldTests.cs")));
        Assert.Equal(PolicyLevel.Block, LevelOf(config, At(RuleIds.AssertionRemoved, "src/A.cs")));
    }

    [Fact]
    public void TheLastMatchingOverrideWins()
    {
        XpingConfig config = Config(
            "overrides:\n"
            + "  - paths: [\"legacy/**\"]\n    policy:\n      default: info\n"
            + "  - paths: [\"legacy/keep/**\"]\n    policy:\n      default: block\n"
            + "  - paths: [\"other/**\"]\n    policy:\n      default: off\n");

        Assert.Equal(PolicyLevel.Block, LevelOf(config, At(RuleIds.AssertionRemoved, "legacy/keep/A.cs")));
        Assert.Equal(PolicyLevel.Info, LevelOf(config, At(RuleIds.AssertionRemoved, "legacy/B.cs")));
    }

    [Fact]
    public void AFindingWithoutALocationGetsTheRootPolicy()
    {
        XpingConfig config = Config(
            "policy:\n  default: info\n"
            + "overrides:\n  - paths: [\"**\"]\n    policy:\n      default: block\n");

        Assert.Equal(PolicyLevel.Info, LevelOf(config, At(RuleIds.AssertionRemoved, path: null)));
        Assert.Equal(PolicyLevel.Block, LevelOf(config, At(RuleIds.AssertionRemoved, "src/A.cs")));
    }

    [Fact]
    public void ABaseLocationUsesItsHeadPath()
    {
        XpingConfig config = Config("overrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      default: block\n");
        var location = new FindingLocation("old/CartTests.cs", LocationSide.Base, headPath: "legacy/CartTests.cs");
        var finding = new Finding(
            FindingIds.ForFile(RuleIds.TestSkipped, "old/CartTests.cs", null),
            RuleIds.TestSkipped,
            new FileSubject("old/CartTests.cs"),
            [location],
            "Deleted.",
            [FindingSamples.DiffEvidence()],
            DetectionConfidence.High);

        Assert.Equal(PolicyLevel.Block, LevelOf(config, finding));
    }

    [Fact]
    public void DecideNamesTheDecidingEntry()
    {
        XpingConfig config = Config(
            "policy:\n  default: info\n  categories:\n    weakening: warn\n  rules:\n    XP002: warn\n"
            + "  agents:\n    categories:\n      weakening: block\n      fingerprint: warn\n"
            + "overrides:\n"
            + "  - paths: [\"a/**\"]\n    policy:\n      default: warn\n"
            + "  - paths: [\"b/**\"]\n    policy:\n      rules:\n        XP003: block\n");

        Assert.Equal(new PolicyDecision(PolicyLevel.Warn, null), PolicyEngine.Decide(XpingConfig.Default, Rule(RuleIds.AssertionRemoved), null, agentRun: false));
        Assert.Equal(new PolicyDecision(PolicyLevel.Info, "policy.default"), PolicyEngine.Decide(config, Rule(RuleIds.ExpectationChanged), null, agentRun: false));
        Assert.Equal(new PolicyDecision(PolicyLevel.Warn, "policy.categories.weakening"), PolicyEngine.Decide(config, Rule(RuleIds.AssertionRemoved), null, agentRun: false));
        Assert.Equal(new PolicyDecision(PolicyLevel.Warn, "policy.rules.XP002"), PolicyEngine.Decide(config, Rule(RuleIds.TimeoutLoosened), null, agentRun: false));
        Assert.Equal(new PolicyDecision(PolicyLevel.Warn, "overrides[0].policy.default"), PolicyEngine.Decide(config, Rule(RuleIds.ExpectationChanged), "a/x.cs", agentRun: false));
        Assert.Equal(new PolicyDecision(PolicyLevel.Block, "overrides[1].policy.rules.XP003"), PolicyEngine.Decide(config, Rule(RuleIds.TestSkipped), "b/x.cs", agentRun: false));

        // The overlay only when it raised: weakening warn → block; fingerprint info → warn; a tie keeps the base entry.
        Assert.Equal(new PolicyDecision(PolicyLevel.Block, "policy.agents.categories.weakening"), PolicyEngine.Decide(config, Rule(RuleIds.AssertionRemoved), null, agentRun: true));
        Assert.Equal(new PolicyDecision(PolicyLevel.Block, "overrides[1].policy.rules.XP003"), PolicyEngine.Decide(config, Rule(RuleIds.TestSkipped), "b/x.cs", agentRun: true));
        Assert.Equal(new PolicyDecision(PolicyLevel.Warn, "policy.agents.categories.fingerprint"), PolicyEngine.Decide(config, Rule(RuleIds.FingerprintMissing), null, agentRun: true));
        Assert.Equal(new PolicyDecision(PolicyLevel.Warn, "overrides[0].policy.default"), PolicyEngine.Decide(config, Rule(RuleIds.FingerprintMissing), "a/x.cs", agentRun: true));

        Assert.Equal(new PolicyDecision(PolicyLevel.Info, null), PolicyEngine.Decide(config, Rule(RuleIds.FailureTriage), "a/x.cs", agentRun: true));
    }

    [Fact]
    public void LevelOnIsDecidesLevel()
    {
        XpingConfig config = Config(
            "policy:\n  default: info\n  agents:\n    default: block\n"
            + "overrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      rules:\n        XP001: warn\n");

        foreach (RuleDescriptor rule in RuleCatalog.All)
        {
            foreach (string? path in Paths)
            {
                foreach (bool agentRun in new[] { false, true })
                {
                    Assert.Equal(
                        PolicyEngine.Decide(config, rule, path, agentRun).Level,
                        PolicyEngine.LevelOn(config, rule, path, agentRun));
                }
            }
        }
    }

    // Agents

    private const string Overlay = "policy:\n  agents:\n    rules:\n      XP001: block\n";

    [Fact]
    public void TheOverlayRaisesWarnToBlockOnAnAgentRun() =>
        Assert.Equal(PolicyLevel.Block, LevelOf(Config(Overlay), At(RuleIds.AssertionRemoved, "src/A.cs"), Agent));

    [Fact]
    public void HumanAndUnknownGetTheBasePolicy()
    {
        XpingConfig config = Config(Overlay);
        Assert.Equal(PolicyLevel.Warn, LevelOf(config, At(RuleIds.AssertionRemoved, "src/A.cs"), Human));
        Assert.Equal(PolicyLevel.Warn, LevelOf(config, At(RuleIds.AssertionRemoved, "src/A.cs"), AuthorshipVerdict.Unknown));
    }

    [Fact]
    public void TheOverlayNeverLowers()
    {
        // Built in code, skipping Spec 005 §8's check: the overlay is below the root.
        var rules = new Dictionary<string, PolicyLevel>(StringComparer.Ordinal) { [RuleIds.AssertionRemoved] = PolicyLevel.Block };
        var overlay = new Dictionary<string, PolicyLevel>(StringComparer.Ordinal) { [RuleIds.AssertionRemoved] = PolicyLevel.Off };
        XpingConfig config = XpingConfig.Default with
        {
            Policy = new PolicyConfig(
                PolicyLayer.Empty with { Rules = rules },
                PolicyLayer.Empty with { Default = PolicyLevel.Info, Rules = overlay }),
        };

        Assert.Equal(PolicyLevel.Block, LevelOf(config, At(RuleIds.AssertionRemoved, "src/A.cs"), Agent));
        Assert.Equal(PolicyLevel.Warn, LevelOf(config, At(RuleIds.TimeoutLoosened, "src/A.cs"), Agent));
    }

    [Fact]
    public void TheOverlayAppliesAfterOverrides()
    {
        XpingConfig config = Config(
            "policy:\n  agents:\n    default: warn\n"
            + "overrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      default: off\n");

        Assert.Equal(PolicyLevel.Warn, LevelOf(config, At(RuleIds.ExpectationChanged, "legacy/A.cs"), Agent));
        Assert.Null(LevelOf(config, At(RuleIds.ExpectationChanged, "legacy/A.cs"), Human));
    }

    [Fact]
    public void AnOverlayThatLowersIsAConfigError()
    {
        string text = File.ReadAllText(Path.Combine(ConfigTestHelpers.SamplesDirectory, "invalid", "overlay-below-root.xping.yml"));

        ConfigLoadResult result = ConfigTestHelpers.Parse(text);

        Assert.Null(result.Config);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("is lower than", StringComparison.Ordinal));
    }

    // Sides

    [Fact]
    public void TheStricterSideWins()
    {
        XpingConfig block = Config("policy:\n  rules:\n    XP001: block\n");
        XpingConfig info = Config("policy:\n  rules:\n    XP001: info\n");
        XpingConfig warn = XpingConfig.Default;
        Finding finding = At(RuleIds.AssertionRemoved, "src/A.cs");

        Assert.Equal(PolicyLevel.Block, LevelOf(new ConfigSides(block, info), AuthorshipVerdict.Unknown, finding));
        Assert.Equal(PolicyLevel.Block, LevelOf(new ConfigSides(warn, block), AuthorshipVerdict.Unknown, finding));
    }

    [Fact]
    public void EachSideAppliesItsOwnOverlay()
    {
        XpingConfig withOverlay = Config(Overlay);
        XpingConfig without = XpingConfig.Default;
        Finding finding = At(RuleIds.AssertionRemoved, "src/A.cs");

        // Head removes base's overlay: base's still applies. Head adds one: it applies at once.
        Assert.Equal(PolicyLevel.Block, LevelOf(new ConfigSides(withOverlay, without), Agent, finding));
        Assert.Equal(PolicyLevel.Block, LevelOf(new ConfigSides(without, withOverlay), Agent, finding));
        Assert.Equal(PolicyLevel.Warn, LevelOf(new ConfigSides(without, withOverlay), Human, finding));
    }

    [Fact]
    public void OneSideWhenBothAreTheSameFile()
    {
        XpingConfig config = Config("policy:\n  default: info\n");
        ConfigSides sides = ConfigSides.Single(config);

        Assert.Same(config, Assert.Single(sides.PolicySides));
        Assert.Equal(PolicyLevel.Info, LevelOf(sides, AuthorshipVerdict.Unknown, At(RuleIds.AssertionRemoved, "src/A.cs")));
    }

    // Ceiling and off

    [Fact]
    public void ACeilingCapsTheResolvedLevel()
    {
        XpingConfig config = Config("policy:\n  default: block\n");

        Assert.Equal(PolicyLevel.Info, LevelOf(config, At(RuleIds.SutMocked, "src/A.cs", PolicyLevel.Info)));
        Assert.Equal(PolicyLevel.Warn, LevelOf(config, At(RuleIds.SutMocked, "src/A.cs", PolicyLevel.Warn)));
        Assert.Equal(PolicyLevel.Info, LevelOf(Config("policy:\n  default: info\n"), At(RuleIds.SutMocked, "src/A.cs", PolicyLevel.Warn)));
    }

    [Fact]
    public void OffFindingsAreDropped()
    {
        XpingConfig config = Config("policy:\n  rules:\n    XP001: off\n");

        PolicyResult result = Resolve(
            ConfigSides.Single(config), AuthorshipVerdict.Unknown,
            At(RuleIds.AssertionRemoved, "src/A.cs"), At(RuleIds.TimeoutLoosened, "src/A.cs"));

        ResolvedFinding kept = Assert.Single(result.Findings);
        Assert.Equal(RuleIds.TimeoutLoosened, kept.Finding.RuleId);
        Assert.Null(kept.Suppression);
    }

    // Locked

    [Fact]
    public void ALockedRuleIgnoresEveryDefault()
    {
        XpingConfig config = Config(
            "policy:\n  default: block\n  agents:\n    default: block\n"
            + "overrides:\n  - paths: [\"**\"]\n    policy:\n      default: off\n");
        Finding triage = FindingSamples.ResultsFinding(FindingSamples.Execution("k1"));

        Assert.Equal(PolicyLevel.Info, LevelOf(config, triage, Agent));
        foreach (string? path in Paths)
            Assert.Equal(PolicyLevel.Info, PolicyEngine.LevelOn(config, Rule(RuleIds.FailureTriage), path, agentRun: true));
    }

    [Fact]
    public void ALockedRuleIsNeverOff()
    {
        XpingConfig config = Config("policy:\n  default: off\n");

        Assert.DoesNotContain(RuleIds.FailureTriage, PolicyEngine.OffRuleIds(ConfigSides.Single(config)));
        Assert.Equal(PolicyLevel.Info, LevelOf(config, FindingSamples.ResultsFinding(FindingSamples.Execution("k1"))));
    }

    // Off set

    [Fact]
    public void ARuleOffEverywhereIsInTheSet()
    {
        XpingConfig config = Config(
            "policy:\n  categories:\n    fingerprint: off\n  rules:\n    XP001: off\n"
            + "overrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      rules:\n        XP002: info\n");

        Assert.Equal(
            [RuleIds.AssertionRemoved, RuleIds.FingerprintDuplicated, RuleIds.FingerprintChanged, RuleIds.FingerprintMissing],
            PolicyEngine.OffRuleIds(ConfigSides.Single(config)).Order(StringComparer.Ordinal));
        Assert.Empty(PolicyEngine.OffRuleIds(ConfigSides.Single(XpingConfig.Default)));
    }

    [Fact]
    public void ARuleOnUnderOneOverrideIsNotInTheSet()
    {
        XpingConfig config = Config(
            "policy:\n  rules:\n    XP001: off\n"
            + "overrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      categories:\n        weakening: info\n");

        Assert.DoesNotContain(RuleIds.AssertionRemoved, PolicyEngine.OffRuleIds(ConfigSides.Single(config)));
    }

    [Fact]
    public void ARuleRaisedByTheOverlayIsNotInTheSet()
    {
        XpingConfig config = Config("policy:\n  rules:\n    XP001: off\n    XP002: off\n  agents:\n    rules:\n      XP001: warn\n");

        IReadOnlySet<string> off = PolicyEngine.OffRuleIds(ConfigSides.Single(config));

        // The set takes no authorship: the same for every run.
        Assert.DoesNotContain(RuleIds.AssertionRemoved, off);
        Assert.Contains(RuleIds.TimeoutLoosened, off);
    }

    [Fact]
    public void OffMeansOffOnBothSides()
    {
        XpingConfig off = Config("policy:\n  rules:\n    XP001: off\n");

        Assert.DoesNotContain(RuleIds.AssertionRemoved, PolicyEngine.OffRuleIds(new ConfigSides(XpingConfig.Default, off)));
        Assert.DoesNotContain(RuleIds.AssertionRemoved, PolicyEngine.OffRuleIds(new ConfigSides(off, XpingConfig.Default)));
        Assert.Contains(RuleIds.AssertionRemoved, PolicyEngine.OffRuleIds(new ConfigSides(off, Config("policy:\n  rules:\n    XP001: off\n"))));
    }

    [Fact]
    public void TheOffSetIsSafe()
    {
        List<XpingConfig> configs =
        [
            .. Directory.GetFiles(ConfigTestHelpers.SamplesDirectory, "*.xping.yml", SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetFiles(Path.Combine(ConfigTestHelpers.SamplesDirectory, "valid"), "*.xping.yml"))
                .Select(file => ConfigTestHelpers.Valid(File.ReadAllText(file))),
            XpingConfig.Default,
            Config("policy:\n  default: off\n"),
            Config("policy:\n  default: off\n  agents:\n    categories:\n      review: info\n"),
            Config("policy:\n  default: off\noverrides:\n  - paths: [\"a/**\"]\n    policy:\n      rules:\n        XP009: info\n"),
            Config("policy:\n  default: warn\noverrides:\n  - paths: [\"**\"]\n    policy:\n      default: off\n"),
            Config("policy:\n  categories:\n    weakening: off\noverrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      default: info\n"),
        ];

        foreach (XpingConfig baseSide in configs)
        {
            foreach (XpingConfig headSide in configs)
            {
                var sides = new ConfigSides(baseSide, headSide);
                foreach (string ruleId in PolicyEngine.OffRuleIds(sides))
                {
                    RuleDescriptor rule = Rule(ruleId);
                    foreach (string? path in Paths)
                    {
                        foreach (bool agentRun in new[] { false, true })
                        {
                            Assert.All(sides.PolicySides, side =>
                                Assert.Equal(PolicyLevel.Off, PolicyEngine.LevelOn(side, rule, path, agentRun)));
                        }
                    }
                }
            }
        }

        // The configs above do put rules in the set, so the loop checked something.
        Assert.All(configs.Skip(configs.Count - 5).Take(3), config => Assert.NotEmpty(PolicyEngine.OffRuleIds(ConfigSides.Single(config))));
    }

    [Fact]
    public void AHiddenOverrideKeepsARuleOutOfTheSet()
    {
        // XP001 is off for every path (a later `**` override always hides `a/**`), but §5 counts
        // every override: safe, not exact.
        XpingConfig config = Config(
            "policy:\n  rules:\n    XP001: off\n"
            + "overrides:\n"
            + "  - paths: [\"a/**\"]\n    policy:\n      rules:\n        XP001: warn\n"
            + "  - paths: [\"**\"]\n    policy:\n      rules:\n        XP001: off\n");

        Assert.DoesNotContain(RuleIds.AssertionRemoved, PolicyEngine.OffRuleIds(ConfigSides.Single(config)));
        Assert.Equal(PolicyLevel.Off, PolicyEngine.LevelOn(config, Rule(RuleIds.AssertionRemoved), "a/b.cs", agentRun: false));
    }

    // Summary

    [Fact]
    public void AppliedIsAgentOnlyWithAnOverlay()
    {
        ConfigSides withOverlay = new(Config(Overlay), XpingConfig.Default);
        ConfigSides without = ConfigSides.Single(XpingConfig.Default);

        Assert.Equal(AppliedPolicy.Agent, Resolve(withOverlay, Agent).Summary.Applied);
        Assert.Equal(AppliedPolicy.Base, Resolve(without, Agent).Summary.Applied);
        Assert.Equal(AppliedPolicy.Base, Resolve(withOverlay, Human).Summary.Applied);
        Assert.Equal(AppliedPolicy.Base, Resolve(withOverlay, AuthorshipVerdict.Unknown).Summary.Applied);
    }

    [Fact]
    public void SignalsArePassedThrough()
    {
        PolicySummary summary = Resolve(ConfigSides.Single(XpingConfig.Default), Agent).Summary;

        Assert.Equal(Authorship.Agent, summary.Authorship);
        Assert.Equal(Agent.Signals, summary.Signals);
    }

    [Fact]
    public void UnknownIsTheDefaultVerdict()
    {
        Assert.Equal(new AuthorshipVerdict(Authorship.Unknown, []), AuthorshipVerdict.Unknown);

        PolicyResult result = Resolve(ConfigSides.Single(XpingConfig.Default), AuthorshipVerdict.Unknown);

        Assert.Equal(new PolicySummary(Authorship.Unknown, AppliedPolicy.Base, []), result.Summary);
        Assert.Empty(result.Diagnostics);
    }

    // Invariants

    [Fact]
    public void HistoryNeverChangesALevel()
    {
        // Suppressions too: neither the level nor the matching suppression may follow history.
        ConfigSides sides = ConfigSides.Single(Config(
            "policy:\n  default: block\n  categories:\n    fingerprint: info\n"
            + "suppressions:\n  - rules: [XP001]\n    path: \"src/A.cs\"\n    reason: known\n"
            + "  - rules: [XP005]\n    test: Shop.Tests.CartTests.AddsItem\n    reason: flaky\n"));
        Finding[] findings =
        [
            At(RuleIds.AssertionRemoved, "src/A.cs"),
            At(RuleIds.TimeoutLoosened, "src/B.cs", PolicyLevel.Warn),
            At(RuleIds.FingerprintMissing, "src/C.cs"),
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
                DetectionConfidence.Medium == f.Confidence ? DetectionConfidence.High : DetectionConfidence.Medium,
                f.Ceiling,
                new HistoryConfidence(HistoryConfidenceLevel.Low, 3))),
        ];

        PolicyResult before = PolicyEngine.Resolve(findings, sides, hasDiffBase: true, testChanges: null, Agent);
        PolicyResult after = PolicyEngine.Resolve(rewritten, sides, hasDiffBase: true, testChanges: null, Agent);

        Assert.Equal(2, before.Findings.Count(r => r.Suppression is not null));
        Assert.Equal(
            before.Findings.Select(r => (r.Finding.Id, r.Level, r.Suppression)),
            after.Findings.Select(r => (r.Finding.Id, r.Level, r.Suppression)));
    }

    [Fact]
    public void TheOutputIsInFindingOrder()
    {
        Finding[] findings =
        [
            At(RuleIds.TimeoutLoosened, "b/A.cs"),
            At(RuleIds.AssertionRemoved, "z/A.cs"),
            At(RuleIds.AssertionRemoved, path: null),
            At(RuleIds.AssertionRemoved, "a/A.cs"),
            At(RuleIds.PipelineWeakened, ".github/workflows/ci.yml"),
            FindingSamples.ResultsFinding(FindingSamples.Execution("k1")),
        ];
        Finding[] expected = [.. findings.Order(FindingOrder.Comparer)];

        // Every rotation of the input, forwards and backwards.
        for (int rotation = 0; rotation < findings.Length * 2; rotation++)
        {
            IEnumerable<Finding> ordered = rotation < findings.Length ? findings : findings.Reverse();
            Finding[] shuffled = [.. ordered.Skip(rotation % findings.Length), .. ordered.Take(rotation % findings.Length)];

            PolicyResult result = Resolve(ConfigSides.Single(XpingConfig.Default), AuthorshipVerdict.Unknown, shuffled);

            Assert.Equal(expected, result.Findings.Select(r => r.Finding));
        }
    }

    [Fact]
    public void AnUnknownRuleIdIsABug() =>
        Assert.Throws<ArgumentException>(() =>
            Resolve(ConfigSides.Single(XpingConfig.Default), AuthorshipVerdict.Unknown, At("XP099", "src/A.cs")));

    // Exit codes

    [Theory]
    [InlineData("block", ExitCodes.Blocked)]
    [InlineData("warn", ExitCodes.Success)]
    [InlineData("info", ExitCodes.Success)]
    [InlineData("off", ExitCodes.Success)]
    public void ExitCodesFollowThePolicy(string level, int expected)
    {
        ConfigSides sides = ConfigSides.Single(Config($"policy:\n  rules:\n    XP001: {level}\n"));

        PolicyResult result = Resolve(sides, AuthorshipVerdict.Unknown, At(RuleIds.AssertionRemoved, "src/A.cs"), At(RuleIds.FingerprintMissing, "src/A.cs"));

        Assert.Equal(expected, ExitCodeOf(result));
    }

    [Fact]
    public void FailingTestsAloneDoNotBlock()
    {
        ConfigSides sides = ConfigSides.Single(Config("policy:\n  default: block\n"));

        PolicyResult result = Resolve(
            sides, Agent,
            FindingSamples.ResultsFinding(FindingSamples.Execution("k1")),
            FindingSamples.ResultsFinding(FindingSamples.Execution("k2", "Shop.Tests.CartTests.RemovesItem")));

        Assert.All(result.Findings, r => Assert.Equal(PolicyLevel.Info, r.Level));
        Assert.Equal(ExitCodes.Success, ExitCodeOf(result));
    }

    private static int ExitCodeOf(PolicyResult result) =>
        CheckOutcomes.ExitCode(CheckOutcomes.From(result.Findings.Select(ReportedFinding.From)));
}
