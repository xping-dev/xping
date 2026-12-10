// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.AssertionRemoved;

/// <summary>
/// XP001 (Spec 028): a test checks less than before. Compares the old and new versions of each
/// group and reports removed, swallowed, weaker and looser assertions, one finding per test.
/// Reads facts only: no history, no changed files.
/// </summary>
public sealed class AssertionRemovedRule : IRule
{
    /// <summary>
    /// How many times looser a tolerance, precision or count must get to fire (Spec 028 §8). Below
    /// it is noise more often than weakening; Spec 065 tunes it.
    /// </summary>
    public const double LooserRatio = 2;

    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.AssertionRemoved)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        IReadOnlyList<TestChange>? changes = context.TestChanges;
        if (changes is null)
            return [];

        List<Finding> findings = [];
        foreach (ChangeGroup group in ChangeGroups.Of(changes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Primary.Kind == TestChangeKind.Unchanged
                || group.Old.Concat(group.New).Any(v => v.Test.Disabled is not null))
            {
                continue;
            }

            if (Compare(group, changes) is { } finding)
                findings.Add(finding);
        }

        return findings;
    }

    private Finding? Compare(ChangeGroup group, IReadOnlyList<TestChange> changes)
    {
        AssertionSide old = AssertionSide.Of(group.Old);
        AssertionSide @new = AssertionSide.Of(group.New);
        AssertionPairing pairing = AssertionPairs.Match(old.Assertions, @new.Assertions);

        // A helper called more often than before may hold the moved assertions (§6.2).
        string[] newHelpers =
        [
            .. @new.HelperCounts
                .Where(h => h.Value > old.HelperCounts.GetValueOrDefault(h.Key))
                .Select(h => h.Key)
                .Order(StringComparer.Ordinal),
        ];
        int unrecognized = pairing.UnmatchedNew.Count(j => @new.Assertions[j].Level is null);
        bool unseen = newHelpers.Length > 0 || unrecognized > 0;

        AssertionPair[] swallows = [.. pairing.Pairs.Where(p => p.Pass == AssertionPairs.SwallowPass)];
        int removed = pairing.UnmatchedOld.Count - pairing.UnmatchedNew.Count;
        bool removal = removed > 0 && newHelpers.Length == 0;

        int[] kept =
        [
            .. pairing.Pairs
                .Where(p => p.Pass is 1 or 3 or 4 && p.Old.Level is not null)
                .Select(p => p.OldIndex)
                .Order(),
        ];
        IReadOnlyList<LevelDrop> drops = LevelComparison.Find(old, @new, kept);
        IReadOnlyList<LoosenedParameter> loosened = ParameterLoosening.Find(old, @new, kept, LooserRatio);

        if (!removal && swallows.Length == 0 && drops.Count == 0 && loosened.Count == 0)
            return null;

        bool medium = !removal && swallows.Length == 0 && unseen;
        List<Signal> signals = [];
        if (removal)
            signals.Add(Removal(old, @new, pairing, removed, swallows.Length));
        signals.AddRange(swallows.Select(Swallow).OrderBy(s => s.Order));
        signals.AddRange(drops.Select(d => Drop(old, @new, d)).OrderBy(s => s.Order));
        signals.AddRange(loosened.Select(l => Loosened(old, @new, l)).OrderBy(s => s.Order));

        List<Evidence> evidence = [.. signals.SelectMany(s => s.Items)];
        if (unseen && (drops.Count > 0 || loosened.Count > 0))
            evidence.Add(UnseenCheck(newHelpers, unrecognized));
        // Context only (§3): never decides whether there is a finding or how sure it is.
        ClassUnderTestChange? classUnderTest = group.Primary.ClassUnderTest;
        bool classChanged = classUnderTest?.Changed == true;
        if (classChanged)
            evidence.Add(ClassUnderTestChanged(classUnderTest!));

        Signal first = signals[0];
        string message = first.Message;
        if (signals.Count > 1)
            message += $" (and {AssertionRemovedText.Number(signals.Count - 1)} more)";
        message += ".";
        if (classChanged)
            message += $" {FindingText.Name(classUnderTest!.Type)} also changed.";

        return new Finding(
            FindingIds.ForTest(Descriptor.Id, group.Primary.Subject, changes, null),
            Descriptor.Id,
            TestSubject.From(group.Primary),
            Locations(group, old, @new, signals),
            FindingText.Sentence(message),
            evidence,
            medium ? DetectionConfidence.Medium : DetectionConfidence.High,
            medium ? PolicyLevel.Info : null);
    }

    private static Signal Removal(AssertionSide old, AssertionSide @new, AssertionPairing pairing, int removed, int swallowCount)
    {
        AssertionFact firstRemoved = old.Assertions[pairing.UnmatchedOld[0]];
        bool named = pairing.UnmatchedNew.Count == 0;
        string message = (@new.LiveCount, swallowCount, named) switch
        {
            (0, 0, _) => AssertionRemovedText.WholeTest(removed, firstRemoved),
            (_, _, true) => AssertionRemovedText.Removed(removed, firstRemoved),
            _ => AssertionRemovedText.Unmatched(removed),
        };

        List<Evidence> items =
        [
            Item(
                "assertionCount",
                new()
                {
                    ["oldCount"] = EvidenceValue.Of(old.LiveCount),
                    ["newCount"] = EvidenceValue.Of(@new.LiveCount),
                    ["newSwallowed"] = EvidenceValue.Of(@new.SwallowedCount),
                    ["newTrivial"] = EvidenceValue.Of(@new.TrivialCount),
                },
                $"Assertions that can fail: {AssertionRemovedText.Number(old.LiveCount)} before, {AssertionRemovedText.Number(@new.LiveCount)} now."),
        ];
        foreach (int i in pairing.UnmatchedOld)
        {
            AssertionFact assertion = old.Assertions[i];
            Dictionary<string, EvidenceValue> data = new()
            {
                ["text"] = EvidenceValue.Of(assertion.Text),
                ["oldLine"] = EvidenceValue.Of(assertion.Span.Line),
            };
            AddIf(data, "matcher", assertion.Matcher);
            AddIf(data, "level", assertion.Level is { } level ? LevelName(level) : null);
            AddIf(data, "root", assertion.Subject?.Root);
            AddIf(data, "aspect", assertion.Subject?.Aspect is { } aspect ? AspectName(aspect) : null);
            items.Add(named
                ? Item("assertionRemoved", data, $"Removed: {FindingText.Quote(assertion.Text)} (line {AssertionRemovedText.Number(assertion.Span.Line)}).")
                : Item("assertionUnmatched", data, $"Not found in the new version: {FindingText.Quote(assertion.Text)} (line {AssertionRemovedText.Number(assertion.Span.Line)})."));
        }

        return new Signal((0, 0, 0), items, message, NewIndex: null, [.. pairing.UnmatchedOld]);
    }

    private static Signal Swallow(AssertionPair pair)
    {
        string root = pair.Old.Subject!.Root;
        Dictionary<string, EvidenceValue> data = new()
        {
            ["root"] = EvidenceValue.Of(root),
            ["text"] = EvidenceValue.Of(pair.New.Text),
            ["oldLine"] = EvidenceValue.Of(pair.Old.Span.Line),
            ["newLine"] = EvidenceValue.Of(pair.New.Span.Line),
        };
        AddIf(data, "matcher", pair.New.Matcher);
        string message = AssertionRemovedText.Swallowed(root);
        return new Signal((pair.OldIndex, 0, 0), [Item("assertionSwallowed", data, message + ".")], message, pair.NewIndex, []);
    }

    private static Signal Drop(AssertionSide old, AssertionSide @new, LevelDrop drop)
    {
        AssertionFact before = old.Assertions[drop.OldIndex];
        AssertionFact after = @new.Assertions[drop.NewIndex];
        Dictionary<string, EvidenceValue> data = new()
        {
            ["root"] = EvidenceValue.Of(drop.Root),
            ["oldAspect"] = EvidenceValue.Of(AspectName(drop.Aspect)),
            ["newAspect"] = EvidenceValue.Of(AspectName(AssertionPairs.AspectOf(after))),
            ["oldLevel"] = EvidenceValue.Of(LevelName(before.Level!.Value)),
            ["newLevel"] = EvidenceValue.Of(LevelName(after.Level!.Value)),
            ["oldText"] = EvidenceValue.Of(before.Text),
            ["newText"] = EvidenceValue.Of(after.Text),
            ["oldLine"] = EvidenceValue.Of(before.Span.Line),
            ["newLine"] = EvidenceValue.Of(after.Span.Line),
        };
        AddIf(data, "oldMatcher", before.Matcher);
        AddIf(data, "newMatcher", after.Matcher);
        string message = AssertionRemovedText.LevelDropped(before, after, drop.Root);
        return new Signal((drop.OldIndex, 0, (int)drop.Aspect), [Item("levelDropped", data, message + ".")], message, drop.NewIndex, []);
    }

    private static Signal Loosened(AssertionSide old, AssertionSide @new, LoosenedParameter parameter)
    {
        AssertionFact before = old.Assertions[parameter.OldIndex];
        AssertionFact after = @new.Assertions[parameter.NewIndex];
        Dictionary<string, EvidenceValue> data = new()
        {
            ["root"] = EvidenceValue.Of(parameter.Root),
            ["role"] = EvidenceValue.Of(RoleName(parameter.Role)),
            ["oldValue"] = EvidenceValue.Of(parameter.OldValue),
            ["newValue"] = EvidenceValue.Of(parameter.NewValue),
            ["oldText"] = EvidenceValue.Of(before.Text),
            ["newText"] = EvidenceValue.Of(after.Text),
            ["oldLine"] = EvidenceValue.Of(before.Span.Line),
            ["newLine"] = EvidenceValue.Of(after.Span.Line),
        };
        if (parameter.Ratio is { } ratio && double.IsFinite(ratio))
            data["ratio"] = EvidenceValue.Of(AssertionRemovedText.RoundRatio(ratio));
        AddIf(data, "matcher", after.Matcher);
        string message = AssertionRemovedText.ParameterLoosened(
            parameter.Role, AssertionPairs.AspectOf(after), parameter.Root, parameter.OldValue, parameter.NewValue, parameter.Ratio);
        return new Signal(
            (parameter.OldIndex, (int)parameter.Role + 1, (int)AssertionPairs.AspectOf(before)),
            [Item("parameterLoosened", data, message + ".")],
            message,
            parameter.NewIndex,
            []);
    }

    private static Evidence UnseenCheck(string[] helperNames, int unrecognized)
    {
        Dictionary<string, EvidenceValue> data = new() { ["unrecognized"] = EvidenceValue.Of(unrecognized) };
        List<string> parts = [];
        if (helperNames.Length > 0)
        {
            data["helperNames"] = EvidenceValue.List(helperNames);
            parts.Add("calls " + string.Join(", ", helperNames.Select(FindingText.Quote)));
        }

        if (unrecognized > 0)
        {
            parts.Add(unrecognized == 1
                ? "has 1 assertion XP001 doesn't recognize"
                : $"has {AssertionRemovedText.Number(unrecognized)} assertions XP001 doesn't recognize");
        }

        return Item(
            "unseenCheck",
            data,
            $"The new version {string.Join(" and ", parts)}, which may hold the stronger check.");
    }

    private static Evidence ClassUnderTestChanged(ClassUnderTestChange change) =>
        Item(
            "classUnderTestChanged",
            new()
            {
                ["type"] = EvidenceValue.Of(change.Type),
                ["paths"] = EvidenceValue.List(change.Paths),
            },
            $"{FindingText.Name(change.Type)} also changed in this diff.");

    // The message's line first, so a PR comment lands where the message points; then the head
    // test; then each removed or unmatched old assertion.
    private static IEnumerable<FindingLocation> Locations(ChangeGroup group, AssertionSide old, AssertionSide @new, List<Signal> signals)
    {
        List<FindingLocation> locations = [];
        if (signals[0].NewIndex is { } newIndex)
            locations.Add(new FindingLocation(@new.Owners[newIndex].Path, LocationSide.Head, @new.Assertions[newIndex].Span));

        locations.Add(FindingLocation.From(group.Primary.New!));
        foreach (int i in signals.SelectMany(s => s.RemovedOld))
        {
            TestVersion owner = old.Owners[i];
            locations.Add(new FindingLocation(owner.Path, LocationSide.Base, old.Assertions[i].Span, FindingLocation.From(owner).HeadPath));
        }

        return locations.Distinct();
    }

    private static Evidence Item(string kind, Dictionary<string, EvidenceValue> data, string text) =>
        new(kind, EvidenceSource.Diff, data, FindingText.Sentence(text));

    private static void AddIf(Dictionary<string, EvidenceValue> data, string key, string? value)
    {
        if (value is not null)
            data[key] = EvidenceValue.Of(value);
    }

    // XP009 writes levels and aspects the same way.
    internal static string LevelName(AssertionLevel level) => level switch
    {
        AssertionLevel.Trivial => "trivial",
        AssertionLevel.Shape => "shape",
        AssertionLevel.Bounded => "bounded",
        _ => "exact",
    };

    internal static string AspectName(SubjectAspect aspect) => aspect switch
    {
        SubjectAspect.Count => "count",
        SubjectAspect.Throws => "throws",
        SubjectAspect.Calls => "calls",
        _ => "value",
    };

    private static string RoleName(ParameterRole role) => role switch
    {
        ParameterRole.Tolerance => "tolerance",
        ParameterRole.Precision => "precision",
        ParameterRole.ExactCount => "exactCount",
        ParameterRole.MinCount => "minCount",
        ParameterRole.MaxCount => "maxCount",
        ParameterRole.LowerBound => "lowerBound",
        _ => "upperBound",
    };

    // One signal of §9.3: its evidence items, its message without the period, the new assertion its
    // message names (for the primary location) and the old assertions it removed.
    private sealed record Signal(
        (int Old, int Role, int Aspect) Order,
        IReadOnlyList<Evidence> Items,
        string Message,
        int? NewIndex,
        IReadOnlyList<int> RemovedOld);
}
