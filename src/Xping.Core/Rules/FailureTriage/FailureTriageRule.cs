// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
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
        string? branch = context.Baselines?.Branch;

        List<Finding> findings = [];
        foreach (FailingGroup group in FailingGroups.Of(results, cancellationToken))
            findings.Add(Report(group, changes, files, branch));
        return findings;
    }

    private Finding Report(
        FailingGroup group,
        IReadOnlyList<TestChange>? changes,
        IReadOnlyList<ChangedFile>? files,
        string? branch)
    {
        TestExecution failure = group.First.FailureAttempt.Execution;
        Reruns? reruns = group.Indistinct ? null : RerunEvidence.Of(group);
        LinkResult link = ChangeLinks.Of(group.Key, failure, changes, files);
        Triage triage = TriageVerdicts.Of(group, reruns);

        // §9: one testFailed per failing test only for an indistinct group.
        List<Evidence> evidence = [.. (group.Indistinct ? group.Failing : [group.First]).Select(t => TestFailedItem(t, group))];
        if (reruns is not null)
            evidence.AddRange(reruns.Sources.Select(RerunItem));
        if (link.Link is { } changeLink)
            evidence.Add(LinkItem(changeLink));

        // TODO(spec): Spec 032 phase 2 adds failureHistory, recentFailures and signatureHistory
        // (§6), the history rows of §8 and historyConfidence.
        evidence.Add(VerdictItem(triage, link.Linked, branch));

        string message = FailureTriageText.Message(triage, reruns, FailureTriageText.NoHistory(branch, group.Shared));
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
            DetectionConfidence.High);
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
