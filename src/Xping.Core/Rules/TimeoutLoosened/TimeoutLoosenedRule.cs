// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics;
using Xping.Core.Statistics.Baselines;

namespace Xping.Core.Rules.TimeoutLoosened;

/// <summary>
/// XP002 (Spec 029): a test gave itself more time. Compares the old and new timeouts of each group
/// and reports raised, unbounded and removed limits, one finding per test.
/// </summary>
public sealed class TimeoutLoosenedRule : IRule
{
    /// <summary>
    /// How many times larger a limit must get to fire (Spec 029 §5.1), as XP001's
    /// <c>LooserRatio</c>: below it is tuning more often than weakening. Spec 065 tunes it.
    /// </summary>
    public const double RaisedRatio = 2;

    /// <summary>
    /// The runner slowdown factor from which a slow runner may explain a timeout (Spec 029 §7.3).
    /// </summary>
    public const double SlowRunnerFactor = 1.2;

    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.TimeoutLoosened)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        IReadOnlyList<TestChange>? changes = context.TestChanges;
        if (changes is null)
            return [];

        IBaselineSource? baselines = context.Baselines;
        TimeoutVerdicts? verdicts = baselines is null
            ? null
            : new TimeoutVerdicts(baselines, context.Results, context.ChangedFiles, changes);

        List<Finding> findings = [];
        foreach (ChangeGroup group in ChangeGroups.Of(changes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Primary.Kind == TestChangeKind.Unchanged
                || group.Old.Concat(group.New).Any(v => v.Test.Disabled is not null))
            {
                continue;
            }

            if (Compare(group, changes, verdicts, baselines?.Branch) is { } finding)
                findings.Add(finding);
        }

        return findings;
    }

    private Finding? Compare(ChangeGroup group, IReadOnlyList<TestChange> changes, TimeoutVerdicts? verdicts, string? branch)
    {
        string[] newHelpers = NewHelpers(group);
        IReadOnlyList<TimeoutSignal> signals = TimeoutPairing.Signals(group, newHelpers.Length > 0);
        if (signals.Count == 0)
            return null;

        List<Evidence> evidence = [.. signals.Select(ChangeItem)];
        if (newHelpers.Length > 0
            && signals.Any(s => s.Change == TimeoutChangeKind.Removed && TimeoutPairing.Declared(s.Old.Limit) is not null))
        {
            evidence.Add(Item("unseenLimit", new() { ["helperNames"] = EvidenceValue.List(newHelpers) }, TimeoutText.Unseen(newHelpers)));
        }

        // Context only (§3): never decides whether there is a finding or how sure it is.
        ClassUnderTestChange? classUnderTest = group.Primary.ClassUnderTest;
        bool classChanged = classUnderTest?.Changed == true;
        if (classChanged)
        {
            evidence.Add(Item(
                "classUnderTestChanged",
                new()
                {
                    ["type"] = EvidenceValue.Of(classUnderTest!.Type),
                    ["paths"] = EvidenceValue.List(classUnderTest.Paths),
                },
                $"{FindingText.Name(classUnderTest.Type)} also changed in this diff."));
        }

        // §7, §10: history adds items, the message's tail and historyConfidence; nothing else.
        TimeoutHistory? history = verdicts?.For(group, signals);
        if (history is not null)
            evidence.AddRange(HistoryItems(history, branch!));

        bool seconds = TimeoutText.MessageInSeconds(signals[0], history?.Cited.P99);
        string message = TimeoutText.Change(signals[0], seconds);
        if (signals.Count > 1)
            message += $" (and {(signals.Count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)} more)";
        if (history is not null)
        {
            message += "; " + TimeoutText.Baseline(history.Cited.Durations, seconds) + TimeoutText.VerdictPart(history);
            if (history.Confidence?.Level == HistoryConfidenceLevel.Low)
                message += " (low confidence)";
        }

        message += ".";
        if (classChanged)
            message += $" {FindingText.Name(classUnderTest!.Type)} also changed.";

        bool high = signals.Any(s => s.High);
        return new Finding(
            FindingIds.ForTest(Descriptor.Id, group.Primary.Subject, changes, null),
            Descriptor.Id,
            TestSubject.From(group.Primary),
            Locations(group, signals),
            FindingText.Sentence(message),
            evidence,
            high ? DetectionConfidence.High : DetectionConfidence.Medium,
            high ? null : PolicyLevel.Info,
            history?.Confidence);
    }

    // §7.4: the cited candidate's p99, its runner's speed when it has a factor, the verdict.
    private static IEnumerable<Evidence> HistoryItems(TimeoutHistory history, string branch)
    {
        TimeoutCandidate cited = history.Cited;
        if (BaselineEvidence.DurationBaseline(cited.Stats, DurationQuantile.P99, branch) is { } baseline)
            yield return baseline;

        if (cited.Factor is { } factor)
        {
            Dictionary<string, EvidenceValue> speed = new()
            {
                ["factor"] = EvidenceValue.Of(Decimals.Round(factor.Factor, 2)),
                ["tests"] = EvidenceValue.Of((long)factor.Tests),
                ["environmentKey"] = EvidenceValue.Of(cited.Stats.EnvironmentKey),
            };
            if (cited.Stats.Target is { } target)
                speed["target"] = EvidenceValue.Of(target);
            yield return new Evidence("runnerSpeed", EvidenceSource.History, speed, FindingText.Sentence(TimeoutText.RunnerSpeed(factor)));
        }

        if (history.Verdict is not { } verdict)
            yield break;

        Dictionary<string, EvidenceValue> data = new()
        {
            ["verdict"] = EvidenceValue.Of(verdict switch
            {
                TimeoutVerdictKind.LimitTight => "limitTight",
                TimeoutVerdictKind.Rerun => "rerun",
                TimeoutVerdictKind.SuiteSlowdown => "suiteSlowdown",
                _ => "limitHeld",
            }),
            ["oldMs"] = EvidenceValue.Of(BaselineText.DataMilliseconds(history.OldMs!.Value)),
            ["p99Ms"] = EvidenceValue.Of(BaselineText.DataMilliseconds(cited.P99)),
            ["environmentKey"] = EvidenceValue.Of(cited.Stats.EnvironmentKey),
            ["productionChanged"] = EvidenceValue.Of(history.ProductionChanged),
        };
        if (cited.Stats.Target is { } verdictTarget)
            data["target"] = EvidenceValue.Of(verdictTarget);
        if (verdict is TimeoutVerdictKind.Rerun or TimeoutVerdictKind.SuiteSlowdown)
            data["factor"] = EvidenceValue.Of(Decimals.Round(cited.Factor!.Factor, 2));

        yield return new Evidence("timeoutVerdict", EvidenceSource.Verdict, data, FindingText.Sentence(TimeoutText.Verdict(history, branch)));
    }

    // Spec 028 §6.2: a helper name called more often on the new side, each side counting a name as
    // often as the one test that calls it most, so a split repeating a call isn't a new call.
    private static string[] NewHelpers(ChangeGroup group)
    {
        Dictionary<string, int> old = HelperCounts(group.Old);
        return
        [
            .. HelperCounts(group.New)
                .Where(h => h.Value > old.GetValueOrDefault(h.Key))
                .Select(h => h.Key)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static Dictionary<string, int> HelperCounts(IReadOnlyList<TestVersion> versions)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (TestVersion version in versions)
        {
            foreach (IGrouping<string, HelperCall> calls in version.Test.HelperCalls.GroupBy(c => c.Name, StringComparer.Ordinal))
                counts[calls.Key] = Math.Max(calls.Count(), counts.GetValueOrDefault(calls.Key));
        }

        return counts;
    }

    private static Evidence ChangeItem(TimeoutSignal signal)
    {
        TimeoutFact old = signal.Old.Limit;
        TimeoutFact? @new = signal.New?.Limit;
        Dictionary<string, EvidenceValue> data = new()
        {
            ["change"] = EvidenceValue.Of(signal.Change switch
            {
                TimeoutChangeKind.Raised => "raised",
                TimeoutChangeKind.Unbounded => "unbounded",
                _ => "removed",
            }),
            ["source"] = EvidenceValue.Of(old.Source),
            ["oldText"] = EvidenceValue.Of(old.Text),
            ["oldLine"] = EvidenceValue.Of(old.Span.Line),
        };
        if (TimeoutPairing.Declared(old) is { } oldMs)
            data["oldMs"] = EvidenceValue.Of(BaselineText.DataMilliseconds(oldMs));
        if (old.Subject is not null)
            data["subject"] = EvidenceValue.Of(old.Subject);
        if (@new is not null)
        {
            if (!string.Equals(old.Source, @new.Source, StringComparison.Ordinal))
                data["newSource"] = EvidenceValue.Of(@new.Source);
            if (signal.Change == TimeoutChangeKind.Raised)
                data["newMs"] = EvidenceValue.Of(BaselineText.DataMilliseconds(TimeoutPairing.Declared(@new)!.Value));
            data["newText"] = EvidenceValue.Of(@new.Text);
            data["newLine"] = EvidenceValue.Of(@new.Span.Line);
        }

        if (signal.Ratio is { } ratio && double.IsFinite(ratio))
            data["ratio"] = EvidenceValue.Of(ratio);

        return Item("timeoutChange", data, TimeoutText.Item(signal));
    }

    // §8: the primary signal's new limit (the head test for a removal), the head test, then every
    // signal's old limit on base.
    private static IEnumerable<FindingLocation> Locations(ChangeGroup group, IReadOnlyList<TimeoutSignal> signals)
    {
        List<FindingLocation> locations = [];
        if (signals[0].New is { } primary)
            locations.Add(new FindingLocation(primary.Owner.Path, LocationSide.Head, primary.Limit.Span));

        locations.Add(FindingLocation.From(group.Primary.New!));
        foreach (TimeoutSignal signal in signals)
        {
            TestVersion owner = signal.Old.Owner;
            locations.Add(new FindingLocation(owner.Path, LocationSide.Base, signal.Old.Limit.Span, FindingLocation.From(owner).HeadPath));
        }

        return locations.Distinct();
    }

    private static Evidence Item(string kind, Dictionary<string, EvidenceValue> data, string text) =>
        new(kind, EvidenceSource.Diff, data, FindingText.Sentence(text));
}
