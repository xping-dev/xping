// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics.Baselines;
using Xping.Session.Models.Executions;

namespace Xping.Core.Rules.FailureTriage;

/// <summary>
/// XP005 (Spec 032): gives each failing test in the run a verdict, from re-runs on this commit
/// first, then history, then how the test relates to the diff. One finding per failing group
/// (execution key, environment and target). Locked at <c>info</c>: it never gates.
/// </summary>
public sealed class FailureTriageRule : IRule
{
    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.FailureTriage)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        TestRun? results = context.Results;
        if (results is null)
            return [];

        // §3: the link needs both; read them once.
        IReadOnlyList<TestChange>? changes = context.TestChanges;
        IReadOnlyList<ChangedFile>? files = context.ChangedFiles;
        IBaselineSource? baselines = context.Baselines;

        List<Finding> findings = [];
        foreach (FailingGroup group in FailingGroups.Of(results, cancellationToken))
            findings.Add(Report(group, changes, files, baselines));
        return findings;
    }

    private Finding Report(
        FailingGroup group,
        IReadOnlyList<TestChange>? changes,
        IReadOnlyList<ChangedFile>? files,
        IBaselineSource? baselines)
    {
        TestExecution failure = group.First.FailureAttempt.Execution;
        FailureSignature? signature = failure.Failure?.Signature;
        string? branch = baselines?.Branch;
        Reruns? reruns = group.Indistinct ? null : RerunEvidence.Of(group);
        LinkResult link = ChangeLinks.Of(group.Key, failure, changes, files);

        // §6: history only for a group that is neither indistinct nor shared.
        TriageHistory history = baselines is null ? TriageHistory.Without(HistoryGap.NoBaselines)
            : group.Shared ? TriageHistory.Without(HistoryGap.Shared)
            : group.Indistinct ? TriageHistory.Without(HistoryGap.None)
            : TriageHistory.Of(baselines, group);
        Triage triage = TriageVerdicts.Of(group, reruns, history, link.Linked);

        // §9: one testFailed per failing test only for an indistinct group.
        List<Evidence> evidence = [.. (group.Indistinct ? group.Failing : [group.First]).Select(t => TestFailedItem(t, group))];
        if (reruns is not null)
            evidence.AddRange(reruns.Sources.Select(RerunItem));
        if (link.Link is { } changeLink)
            evidence.Add(LinkItem(changeLink));

        List<HistoryConfidence?> cited = [];
        if (history.Stats is { } stats)
        {
            evidence.Add(HistoryItem(BaselineEvidence.FailureHistory(stats, branch!)!, history));
            cited.Add(history.LifetimeConfidence);
            if (triage.Reason == TriageReason.MainBroken)
            {
                evidence.Add(HistoryItem(BaselineEvidence.RecentFailures(stats, branch!)!, history));
                cited.Add(history.WindowConfidence);
            }

            if (history.Signature is { } matches)
            {
                evidence.Add(SignatureItem(matches, history, branch!));
                cited.Add(history.WindowConfidence);
            }
        }

        evidence.Add(VerdictItem(triage, link.Linked, branch));

        HistoryConfidence? confidence = HistoryConfidences.Weakest(cited);
        string message = FailureTriageText.Message(triage, reruns, history, link.Linked, branch, signature, confidence);
        string discriminator = group.Target is null
            ? group.Environment.Key
            : group.Environment.Key + "\n" + group.Target;

        return new Finding(
            FindingIds.ForExecution(Descriptor.Id, group.Key, discriminator),
            Descriptor.Id,
            TestSubject.From(failure),
            Location(failure, link),
            FindingText.Sentence(message),
            evidence,
            DetectionConfidence.High,
            historyConfidence: confidence);
    }

    // §10.1: Spec 025's item, plus where its numbers come from.
    private static Evidence HistoryItem(Evidence item, TriageHistory history)
    {
        Dictionary<string, EvidenceValue> data = new(item.Data, StringComparer.Ordinal);
        AddWhere(data, history);
        return new Evidence(item.Kind, item.Source, data, item.Text);
    }

    private static Evidence SignatureItem(SignatureMatches matches, TriageHistory history, string branch)
    {
        long window = history.Stats!.Recent.Runs;
        Dictionary<string, EvidenceValue> data = new(StringComparer.Ordinal)
        {
            ["matches"] = EvidenceValue.Of((long)matches.Matches),
            ["failuresWithSignature"] = EvidenceValue.Of((long)matches.FailuresWithSignature),
            ["failures"] = EvidenceValue.Of((long)matches.Failures),
            ["window"] = EvidenceValue.Of(window),
        };
        AddWhere(data, history);
        return new Evidence(
            "signatureHistory",
            EvidenceSource.History,
            data,
            FindingText.Sentence(FailureTriageText.SignatureItem(matches, window, branch)));
    }

    private static void AddWhere(Dictionary<string, EvidenceValue> data, TriageHistory history)
    {
        BaselineStats stats = history.Stats!;
        data["environmentKey"] = EvidenceValue.Of(stats.EnvironmentKey);
        if (stats.Target is { } target)
            data["target"] = EvidenceValue.Of(target);
        data["ownEnvironment"] = EvidenceValue.Of(history.OwnEnvironment);
    }

    // §9: the session's source; else the first matching change's head test; else none.
    private static IEnumerable<FindingLocation> Location(TestExecution failure, LinkResult link)
    {
        if (FindingLocation.FromSession(failure.Identity.Source) is { } session)
            return [session];
        return link.FirstMatching?.New is { } version ? [FindingLocation.From(version)] : [];
    }

    private static Evidence TestFailedItem(FailingTest test, FailingGroup group)
    {
        AssembledAttempt attempt = test.FailureAttempt;
        TestExecution execution = attempt.Execution;
        Failure? failure = execution.Failure;
        FailureSignature? signature = failure?.Signature;
        string? exceptionType = signature?.ExceptionType ?? failure?.ExceptionType;
        FailureSite? site = signature?.Site ?? failure?.Site;

        // Never message or stackTrace (Spec 007 §2): signature fields only.
        Dictionary<string, EvidenceValue> data = new()
        {
            ["outcome"] = EvidenceValue.Of(execution.Outcome == TestOutcome.Timeout ? "timeout" : "failed"),
            ["attempt"] = EvidenceValue.Of(attempt.Number),
        };
        if (exceptionType is not null)
            data["exceptionType"] = EvidenceValue.Of(exceptionType);
        if (site is { } knownSite)
            data["site"] = EvidenceValue.Of(FailureTriageText.Camel(knownSite));
        if (signature is not null)
        {
            data["signature"] = EvidenceValue.Of(signature.Hash);
            data["signatureQuality"] = EvidenceValue.Of(FailureTriageText.Camel(signature.Quality));
        }

        if (group.RunAttempt is { } runAttempt)
            data["runAttempt"] = EvidenceValue.Of(runAttempt);
        if (group.Tests.Count > 1 && test.Test.Assembly is { } assembly)
            data["assembly"] = EvidenceValue.Of(assembly);

        return new Evidence(
            "testFailed",
            EvidenceSource.Results,
            data,
            FindingText.Sentence(FailureTriageText.TestFailed(execution.Outcome, exceptionType, site)));
    }

    private static Evidence RerunItem(SourceReruns reruns)
    {
        Dictionary<string, EvidenceValue> data = new()
        {
            ["source"] = EvidenceValue.Of(FailureTriageText.Camel(reruns.Source)),
            ["alone"] = EvidenceValue.Of(reruns.Source == TriageSource.Capture),
            ["attempts"] = EvidenceValue.Of(reruns.Attempts),
            ["passed"] = EvidenceValue.Of(reruns.Passed),
            ["failed"] = EvidenceValue.Of(reruns.Failed),
            ["sameFailure"] = EvidenceValue.Of(reruns.SameFailure),
        };
        long[] runAttempts = [.. reruns.RunAttempts.OfType<int>().Select(r => (long)r)];
        if (reruns.Source == TriageSource.CiRerun && runAttempts.Length > 0)
            data["runAttempts"] = EvidenceValue.List(runAttempts);

        return new Evidence("rerunAttempts", EvidenceSource.Attempts, data, FindingText.Sentence(FailureTriageText.RerunItem(reruns)));
    }

    private static Evidence LinkItem(ChangeLink link)
    {
        Dictionary<string, EvidenceValue> data = new()
        {
            ["link"] = EvidenceValue.Of(FailureTriageText.Camel(link.Kind)),
            ["paths"] = EvidenceValue.List(link.Paths),
        };
        if (link.Kind == LinkKind.TestChanged)
            data["change"] = EvidenceValue.Of(FailureTriageText.Camel(link.Change!.Kind));
        if (link.Kind == LinkKind.ClassUnderTestChanged)
            data["type"] = EvidenceValue.Of(link.Change!.ClassUnderTest!.Type);

        return new Evidence("changeLink", EvidenceSource.Diff, data, FindingText.Sentence(FailureTriageText.LinkItem(link)));
    }

    private static Evidence VerdictItem(Triage triage, bool? linked, string? branch)
    {
        Dictionary<string, EvidenceValue> data = new()
        {
            ["verdict"] = EvidenceValue.Of(FailureTriageText.Camel(triage.Verdict)),
            ["reason"] = EvidenceValue.Of(FailureTriageText.Camel(triage.Reason)),
            ["source"] = EvidenceValue.Of(FailureTriageText.Camel(triage.Source)),
        };
        if (linked is { } known)
            data["linked"] = EvidenceValue.Of(known);

        return new Evidence("triageVerdict", EvidenceSource.Verdict, data, FindingText.Sentence(FailureTriageText.VerdictItem(triage, branch)));
    }
}
