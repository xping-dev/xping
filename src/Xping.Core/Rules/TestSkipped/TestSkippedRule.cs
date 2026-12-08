// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics.Baselines;

namespace Xping.Core.Rules.TestSkipped;

/// <summary>
/// XP003 (Spec 030): a test stopped running. Reports a skip added or widened, a test disabled and
/// a test deleted, one finding per test, and quotes a flakiness claim from the skip reason or the
/// PR text. Reads source, never results: a test that didn't run is "not run" (Q25).
/// </summary>
public sealed class TestSkippedRule : IRule
{
    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.TestSkipped)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        IReadOnlyList<TestChange>? changes = context.TestChanges;
        if (changes is null)
            return [];

        IBaselineSource? baselines = context.Baselines;
        PullRequestClaims claims = PullRequestClaims.Of(context.PullRequestText, changes);
        HashSet<string>? deletedFiles = context.ChangedFiles is { } files
            ? [.. files.Where(f => f.File.Status == FileChangeStatus.Deleted).Select(f => f.File.Path)]
            : null;

        List<Finding> findings = [];
        foreach (StopSignal signal in Signals(changes, cancellationToken))
            findings.Add(Report(signal, changes, claims, deletedFiles, baselines));

        return findings;
    }

    // §4: each new version of a paired group that isn't unchanged, then every deletion.
    private static IEnumerable<StopSignal> Signals(IReadOnlyList<TestChange> changes, CancellationToken cancellationToken)
    {
        Dictionary<TestVersion, TestChange> splitPieces = [];
        foreach (TestChange change in changes)
        {
            if (change.Kind == TestChangeKind.Split)
                splitPieces.TryAdd(change.New!, change);
        }

        foreach (ChangeGroup group in ChangeGroups.Of(changes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Primary.Kind == TestChangeKind.Unchanged)
                continue;

            // A split piece is judged on its own (Spec 017 §9); a merge's changes share the new version.
            foreach (TestVersion version in group.New)
            {
                TestChange change = group.Primary.Kind == TestChangeKind.Split ? splitPieces[version] : group.Primary;
                if (SkipComparison.ForNew(group, change, version) is { } signal)
                    yield return signal;
            }
        }

        foreach (TestChange change in changes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SkipComparison.ForDeleted(change) is { } signal)
                yield return signal;
        }
    }

    private Finding Report(
        StopSignal signal,
        IReadOnlyList<TestChange> changes,
        PullRequestClaims claims,
        HashSet<string>? deletedFiles,
        IBaselineSource? baselines)
    {
        TestChange change = signal.Change;
        List<Evidence> evidence = [SignalItem(signal)];

        // §6.3: a claim adds words only, never a finding, a level or a confidence (Q28).
        ClaimSource? own = signal.Kind == StopKind.Skipped
            ? FlakinessClaims.FromReason(TestSkippedText.Reason(signal.Version.Test.Skip!))
            : null;
        CitedClaim? claim = claims.For(own, FlakinessClaims.ShortName(change.Subject));
        if (claim is not null)
            evidence.Add(ClaimItem(claim));

        // §8.2: context only; deleting a test with its class is not lowered (Q17).
        string? classSuffix = null;
        if (change.ClassUnderTest is { Changed: true } classUnderTest)
        {
            string[] deletedPaths = deletedFiles is null ? [] : [.. classUnderTest.Paths.Where(deletedFiles.Contains)];
            Dictionary<string, EvidenceValue> data = new()
            {
                ["type"] = EvidenceValue.Of(classUnderTest.Type),
                ["paths"] = EvidenceValue.List(classUnderTest.Paths),
            };
            if (deletedPaths.Length > 0)
                data["deletedPaths"] = EvidenceValue.List(deletedPaths);
            evidence.Add(Item("classUnderTestChanged", EvidenceSource.Diff, data, TestSkippedText.ClassItem(classUnderTest, deletedPaths)));
            classSuffix = TestSkippedText.ClassSuffix(classUnderTest, deletedPaths);
        }

        // §7, §10: history adds items, the message's tail and historyConfidence; nothing else.
        CitedHistory? history = baselines is null ? null : FlakinessHistory.For(baselines, signal, claim is not null);
        if (history is not null)
            evidence.AddRange(HistoryItems(history, baselines!.Branch));

        bool high = signal.High;
        return new Finding(
            FindingIds.ForTest(Descriptor.Id, change.Subject, changes, null),
            Descriptor.Id,
            TestSubject.From(change),
            Locations(signal),
            FindingText.Sentence(TestSkippedText.Message(signal, claim, history, baselines?.Branch, classSuffix)),
            evidence,
            high ? DetectionConfidence.High : DetectionConfidence.Medium,
            high ? null : PolicyLevel.Info,
            history?.Confidence);
    }

    // §7.4: the cited group's failureHistory, with where its numbers come from, then the verdict.
    private static IEnumerable<Evidence> HistoryItems(CitedHistory history, string branch)
    {
        BaselineStats stats = history.Cited.Stats;
        Evidence failures = BaselineEvidence.FailureHistory(stats, branch)!;
        Dictionary<string, EvidenceValue> data = new(failures.Data, StringComparer.Ordinal)
        {
            ["environmentKey"] = EvidenceValue.Of(stats.EnvironmentKey),
            ["test"] = EvidenceValue.Of(history.Cited.Version.Test.Name),
        };
        if (stats.Target is { } target)
            data["target"] = EvidenceValue.Of(target);
        yield return new Evidence(failures.Kind, failures.Source, data, failures.Text);

        if (history.Verdict is not { } verdict)
            yield break;

        FailureStats lifetime = stats.Lifetime;
        Dictionary<string, EvidenceValue> verdictData = new(StringComparer.Ordinal)
        {
            ["verdict"] = EvidenceValue.Of(verdict switch
            {
                FlakinessVerdictKind.NotFlaky => "notFlaky",
                FlakinessVerdictKind.Flaky => "flaky",
                _ => "failedNotFlaky",
            }),
            ["firstAttemptFailures"] = EvidenceValue.Of(lifetime.FirstAttemptFailures),
            ["runs"] = EvidenceValue.Of(lifetime.Runs),
            ["environmentKey"] = EvidenceValue.Of(stats.EnvironmentKey),
        };
        if (stats.Cases > 1)
            verdictData["caseRuns"] = EvidenceValue.Of(lifetime.Trials);
        if (stats.Target is { } verdictTarget)
            verdictData["target"] = EvidenceValue.Of(verdictTarget);
        yield return new Evidence("flakinessVerdict", EvidenceSource.Verdict, verdictData, FindingText.Sentence(TestSkippedText.VerdictItem(history, branch)));
    }

    private static Evidence SignalItem(StopSignal signal)
    {
        TestFacts test = signal.Version.Test;
        Dictionary<string, EvidenceValue> data = [];
        switch (signal.Kind)
        {
            case StopKind.Skipped:
                SkipFact skip = test.Skip!;
                data["change"] = EvidenceValue.Of(signal.Widened ? "widened" : "added");
                if (TestSkippedText.How(skip.How) is { } skipHow)
                    data["how"] = EvidenceValue.Of(skipHow);
                data["scope"] = EvidenceValue.Of(Scope(skip));
                data["conditional"] = EvidenceValue.Of(skip.Conditional);
                if (TestSkippedText.Reason(skip) is { } reason)
                    data["reason"] = EvidenceValue.Of(reason);
                if (signal.Widened)
                {
                    SkipFact oldSkip = signal.Compared.Test.Skip!;
                    data["oldScope"] = EvidenceValue.Of(Scope(oldSkip));
                    data["oldConditional"] = EvidenceValue.Of(oldSkip.Conditional);
                }

                data["newLine"] = EvidenceValue.Of(skip.Span.Line);
                return Item("testSkipped", EvidenceSource.Diff, data, TestSkippedText.SkipItem(signal));

            case StopKind.Disabled:
                if (TestSkippedText.How(test.Disabled!.How) is { } disabledHow)
                    data["how"] = EvidenceValue.Of(disabledHow);
                data["oldLine"] = EvidenceValue.Of(signal.Compared.Test.Span.Line);
                data["newLine"] = EvidenceValue.Of(test.Span.Line);
                return Item("testDisabled", EvidenceSource.Diff, data, TestSkippedText.DisabledItem(test.Disabled.How));

            default:
                TestChange change = signal.Change;
                data["oldLine"] = EvidenceValue.Of(test.Span.Line);
                data["fileDeleted"] = EvidenceValue.Of(signal.Version.File.Status == FileChangeStatus.Deleted);
                if (change.AmbiguousWith.Count > 0)
                    data["ambiguousWith"] = EvidenceValue.List(change.AmbiguousWith.Select(c => c.Test.Name));
                return Item("testDeleted", EvidenceSource.Diff, data, TestSkippedText.DeletedItem(change));
        }
    }

    private static Evidence ClaimItem(CitedClaim claim)
    {
        ClaimSource source = claim.Source;
        Dictionary<string, EvidenceValue> data = new()
        {
            ["from"] = EvidenceValue.Of(source.From switch
            {
                ClaimFrom.SkipReason => "skipReason",
                ClaimFrom.Title => "title",
                ClaimFrom.Description => "description",
                _ => "commitMessage",
            }),
            ["keyword"] = EvidenceValue.Of(source.Match.Keyword),
            ["excerpt"] = EvidenceValue.Of(FindingText.Collapse(source.Excerpt)),
            ["namesTest"] = EvidenceValue.Of(claim.NamesTest),
            ["targeted"] = EvidenceValue.Of(claim.Targeted),
        };
        EvidenceSource from = source.From == ClaimFrom.SkipReason ? EvidenceSource.Diff : EvidenceSource.PullRequest;
        return Item("flakinessClaim", from, data, TestSkippedText.ClaimItem(source));
    }

    // §8.1: the signal's own span first, then the test's other side or the deletion's candidates.
    private static IEnumerable<FindingLocation> Locations(StopSignal signal)
    {
        TestVersion version = signal.Version;
        List<FindingLocation> locations = [];
        switch (signal.Kind)
        {
            case StopKind.Skipped:
                locations.Add(new FindingLocation(version.Path, LocationSide.Head, version.Test.Skip!.Span));
                locations.Add(FindingLocation.From(version));
                break;
            case StopKind.Disabled:
                locations.Add(FindingLocation.From(version));
                locations.Add(FindingLocation.From(signal.Compared));
                break;
            default:
                locations.Add(FindingLocation.From(version));
                locations.AddRange(signal.Change.AmbiguousWith.Select(FindingLocation.From));
                break;
        }

        return locations.Distinct();
    }

    private static string Scope(SkipFact skip) => skip.Cases ? "cases" : "test";

    private static Evidence Item(string kind, EvidenceSource source, Dictionary<string, EvidenceValue> data, string text) =>
        new(kind, source, data, FindingText.Sentence(text));
}
