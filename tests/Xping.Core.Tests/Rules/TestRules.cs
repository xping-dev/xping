// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;
using static Xping.Core.Tests.Rules.RuleSamples;

namespace Xping.Core.Tests.Rules;

/// <summary>Test-only rules outside the catalog, for the harness self-tests (Spec 004 §10).</summary>
internal static class TestRules
{
    public static Evidence Diff(string text = "Seen in the diff.") =>
        new("echo", EvidenceSource.Diff, new Dictionary<string, EvidenceValue>(), text);

    public static Evidence History(IBaselineSource baselines, IReadOnlyList<TestBaseline> found)
    {
        long runs = found.Sum(b => (long)b.Runs);
        return new Evidence(
            "baselineCount",
            EvidenceSource.History,
            new Dictionary<string, EvidenceValue>
            {
                ["baselines"] = EvidenceValue.Of(found.Count),
                ["runs"] = EvidenceValue.Of(runs),
            },
            FindingText.Sentence(string.Create(
                CultureInfo.InvariantCulture,
                $"{found.Count} baselines, {runs} runs on {FindingText.Name(baselines.Branch)}.")));
    }

    /// <summary>A finding for one change: its subject, ID, location and one diff item.</summary>
    public static Finding ForChange(
        string ruleId,
        TestChange change,
        IReadOnlyList<TestChange> changes,
        string? message = null,
        IEnumerable<Evidence>? evidence = null,
        DetectionConfidence confidence = DetectionConfidence.High,
        PolicyLevel? ceiling = null,
        HistoryConfidence? historyConfidence = null) =>
        new(
            FindingIds.ForTest(ruleId, change.Subject, changes, null),
            ruleId,
            TestSubject.From(change),
            [FindingLocation.From(change.Subject)],
            message ?? FindingText.Sentence($"Test {FindingText.Name(change.Subject.Test.Name)} changed."),
            evidence ?? [Diff()],
            confidence,
            ceiling,
            historyConfidence);

    private static IEnumerable<TestChange> Changed(RuleContext context) =>
        (context.TestChanges ?? []).Where(c => c.Kind != TestChangeKind.Unchanged);

    /// <summary>
    /// One finding per changed test. Reads history when it is there, and only adds an item and a
    /// history confidence from it.
    /// </summary>
    public sealed class EchoRule : IRule
    {
        public RuleDescriptor Descriptor { get; } =
            RuleSamples.Descriptor("XP901", Required(RuleInput.TestChanges), Optional(RuleInput.Baselines));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            IBaselineSource? baselines = context.Baselines;
            List<Finding> findings = [];
            foreach (TestChange change in Changed(context))
            {
                List<Evidence> evidence = [Diff()];
                HistoryConfidence? confidence = null;
                if (baselines is not null)
                {
                    IReadOnlyList<TestBaseline> found = baselines.ForDeclaration(DeclarationKeys.Of(change.Subject.Test));
                    evidence.Add(History(baselines, found));
                    confidence = new HistoryConfidence(HistoryConfidenceLevel.Low, found.Count);
                }

                findings.Add(ForChange(Descriptor.Id, change, changes, evidence: evidence, historyConfidence: confidence));
            }

            return findings;
        }
    }

    /// <summary>Drops a finding when a baseline says the test never fails: lowers by history.</summary>
    public sealed class HistoryLoweringRule : IRule
    {
        public RuleDescriptor Descriptor { get; } =
            RuleSamples.Descriptor("XP902", Required(RuleInput.TestChanges), Optional(RuleInput.Baselines));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            IBaselineSource? baselines = context.Baselines;
            return
            [
                .. Changed(context)
                    .Where(change => baselines is null || !baselines.ForDeclaration(DeclarationKeys.Of(change.Subject.Test))
                        .Any(b => b.Runs > 0 && b.FinalFailures == 0 && b.FlakyRuns == 0))
                    .Select(change => ForChange(Descriptor.Id, change, changes)),
            ];
        }
    }

    /// <summary>Changes only its verdict item and message with history: allowed.</summary>
    public sealed class HistoryVerdictRule : IRule
    {
        public RuleDescriptor Descriptor { get; } =
            RuleSamples.Descriptor("XP903", Required(RuleInput.TestChanges), Optional(RuleInput.Baselines));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            IBaselineSource? baselines = context.Baselines;
            List<Finding> findings = [];
            foreach (TestChange change in Changed(context))
            {
                IReadOnlyList<TestBaseline> found = baselines?.ForDeclaration(DeclarationKeys.Of(change.Subject.Test)) ?? [];
                string verdict = found.Count == 0 ? "insufficientEvidence"
                    : found.Any(b => b.FinalFailures > 0) ? "investigate"
                    : "rerun";
                Evidence item = new(
                    "triageVerdict",
                    EvidenceSource.Verdict,
                    new Dictionary<string, EvidenceValue> { ["verdict"] = EvidenceValue.Of(verdict) },
                    $"Verdict: {verdict}.");
                findings.Add(ForChange(Descriptor.Id, change, changes, message: $"Changed: {verdict}.", evidence: [Diff(), item]));
            }

            return findings;
        }
    }

    /// <summary>Keeps only the first change it sees: depends on input order.</summary>
    public sealed class OrderDependentRule : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor("XP904", Required(RuleInput.TestChanges));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            return changes.Count == 0 ? [] : [ForChange(Descriptor.Id, changes[0], changes)];
        }
    }

    /// <summary>Reads results without declaring them.</summary>
    public sealed class UndeclaredInputRule : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor("XP905", Required(RuleInput.TestChanges));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken) =>
            context.Results is null ? [] : [];
    }

    /// <summary>Returns every finding twice.</summary>
    public sealed class DuplicateIdRule : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor("XP906", Required(RuleInput.TestChanges));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            return [.. Changed(context).SelectMany(c => Enumerable.Repeat(ForChange(Descriptor.Id, c, changes), 2))];
        }
    }

    /// <summary>A message over 200 code units.</summary>
    public sealed class LongMessageRule : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor("XP907", Required(RuleInput.TestChanges));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            return [.. Changed(context).Select(c => ForChange(Descriptor.Id, c, changes, message: new string('x', 201)))];
        }
    }

    /// <summary>A finding whose only evidence is history.</summary>
    public sealed class HistoryOnlyEvidenceRule : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor("XP908", Required(RuleInput.TestChanges));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            Evidence history = new("baseline", EvidenceSource.History, new Dictionary<string, EvidenceValue>(), "Seen on main.");
            return [.. Changed(context).Select(c => ForChange(Descriptor.Id, c, changes, evidence: [history]))];
        }
    }

    /// <summary><c>medium</c> confidence without a ceiling.</summary>
    public sealed class UngatedMediumRule : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor("XP909", Required(RuleInput.TestChanges));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            return [.. Changed(context).Select(c => ForChange(Descriptor.Id, c, changes, confidence: DetectionConfidence.Medium))];
        }
    }

    /// <summary>A facts subject with a case part in its key.</summary>
    public sealed class CaseKeyFactsRule : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor("XP910", Required(RuleInput.TestChanges));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken) =>
        [
            .. Changed(context).Select(change =>
            {
                string key = DeclarationKeys.Subject(change.Subject.Test) + "#1";
                return new Finding(
                    FindingIds.ForExecution(Descriptor.Id, key, null),
                    Descriptor.Id,
                    new TestSubject(key, SubjectOrigin.Facts, change.Subject.Test.Name, null, "1", null, change.Subject.Test.Name, onHead: true),
                    [FindingLocation.From(change.Subject)],
                    "Changed.",
                    [Diff()],
                    DetectionConfidence.High);
            }),
        ];
    }

    /// <summary>One finding per failing execution key, environment and target, folded.</summary>
    public sealed class EchoResultsRule : IRule
    {
        public RuleDescriptor Descriptor { get; } =
            RuleSamples.Descriptor("XP911", Required(RuleInput.Results), Optional(RuleInput.Baselines));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IBaselineSource? baselines = context.Baselines;
            var failures = (context.Results?.Environments ?? [])
                .SelectMany(environment => environment.Tests
                    .SelectMany(test => test.Attempts)
                    .Select(attempt => (Environment: environment.Key, attempt.Execution)))
                .Where(pair => pair.Execution.Outcome == TestOutcome.Failed)
                .GroupBy(pair => (pair.Execution.Identity.Key, pair.Environment, pair.Execution.Target));

            List<Finding> findings = [];
            foreach (var group in failures)
            {
                TestExecution first = group.Select(p => p.Execution).MinBy(e => e.Identity.FullyQualifiedName, StringComparer.Ordinal)!;
                string discriminator = group.Key.Target is null ? group.Key.Environment : group.Key.Environment + "\n" + group.Key.Target;
                List<Evidence> evidence =
                [
                    new("failure", EvidenceSource.Results, new Dictionary<string, EvidenceValue> { ["count"] = EvidenceValue.Of(group.Count()) }, "Failed."),
                ];
                TestBaseline? baseline = baselines?.Find(group.Key.Key, group.Key.Environment, group.Key.Target);
                if (baseline is not null)
                {
                    evidence.Add(new Evidence(
                        "triageVerdict",
                        EvidenceSource.Verdict,
                        new Dictionary<string, EvidenceValue> { ["verdict"] = EvidenceValue.Of(baseline.FinalFailures > 0 ? "investigate" : "rerun") },
                        "Verdict from history."));
                }

                findings.Add(new Finding(
                    FindingIds.ForExecution(Descriptor.Id, group.Key.Key, discriminator),
                    Descriptor.Id,
                    TestSubject.From(first),
                    FindingLocation.FromSession(first.Identity.Source) is { } location ? [location] : [],
                    FindingText.Sentence($"{FindingText.Name(TestSubject.From(first).Name)} failed."),
                    evidence,
                    DetectionConfidence.High));
            }

            return findings;
        }
    }

    /// <summary>A session whose id is derived from its content, so two different sessions never share one.</summary>
    public static TestSession NewSession(string? environmentKey, params TestExecution[] executions)
    {
        TestSession session = new()
        {
            Producer = new SessionProducer("test", "1.0.0"),
            SessionId = Guid.Empty,
            State = TestSessionState.Complete,
            Environment = environmentKey is null
                ? null
                : new SessionEnvironment { Key = environmentKey, KeySource = EnvironmentKeySource.Override },
            Executions = executions,
        };
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(SessionDocument.Write(session)));
        return session with { SessionId = new Guid(hash.AsSpan(0, 16)) };
    }

    /// <summary>The sessions assembled into a run, as the CLI builds <see cref="RuleInputs.Results"/> (Spec 023).</summary>
    public static TestRun Run(params IEnumerable<TestSession> sessions) =>
        RunAssembler.Assemble([.. sessions.Select(s => new RunInput(s, null))]).Run;
}
