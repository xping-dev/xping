// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.AssertionRemoved;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.ExpectationChanged;

/// <summary>
/// XP009 (Spec 085): an expected value, an exact count or a snapshot changed, so a person should
/// confirm it. Not a weakening: the assertion keeps its level. One finding per test and one per
/// snapshot file.
/// </summary>
public sealed class ExpectationChangedRule : IRule
{
    // §6.1: the most changed keys a snapshotChanged item lists.
    private const int MaxEntries = 20;

    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.ExpectationChanged)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        IReadOnlyList<TestChange> changes = context.TestChanges ?? [];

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

        findings.AddRange(SnapshotChanges.Find(context.ChangedFiles ?? []).Select(Snapshot));
        return findings;
    }

    private Finding? Compare(ChangeGroup group, IReadOnlyList<TestChange> changes)
    {
        AssertionSide old = AssertionSide.Of(group.Old);
        AssertionSide @new = AssertionSide.Of(group.New);
        IReadOnlyList<ExpectationChange> items = ExpectationComparison.Find(AssertionPairs.Match(old.Assertions, @new.Assertions));
        if (items.Count == 0)
            return null;

        List<Evidence> evidence = [.. items.Select(ChangeItem)];

        // Context only (§7.2): the flag picks the wording and the group, never whether to report.
        ClassUnderTestChange? classUnderTest = group.Primary.ClassUnderTest;
        string? type = classUnderTest is null ? null : ExpectationChangedText.ClassName(classUnderTest.Type);
        if (type is not null)
            evidence.Add(ClassItem(type, classUnderTest!));

        return new Finding(
            FindingIds.ForTest(Descriptor.Id, group.Primary.Subject, changes, null),
            Descriptor.Id,
            TestSubject.From(group.Primary),
            Locations(group, old, @new, items),
            FindingText.Sentence(ExpectationChangedText.Message(items[0], items.Count - 1, type, classUnderTest?.Changed)),
            evidence,
            DetectionConfidence.High);
    }

    // The message's line first, so a PR comment lands where the message points; then the head
    // test; then each old assertion.
    private static IEnumerable<FindingLocation> Locations(ChangeGroup group, AssertionSide old, AssertionSide @new, IReadOnlyList<ExpectationChange> items)
    {
        AssertionPair first = items[0].Pair;
        List<FindingLocation> locations =
        [
            new FindingLocation(@new.Owners[first.NewIndex].Path, LocationSide.Head, first.New.Span),
            FindingLocation.From(group.Primary.New!),
        ];
        foreach (AssertionPair pair in items.Select(i => i.Pair))
        {
            TestVersion owner = old.Owners[pair.OldIndex];
            locations.Add(new FindingLocation(owner.Path, LocationSide.Base, pair.Old.Span, FindingLocation.From(owner).HeadPath));
        }

        return locations.Distinct();
    }

    private static Evidence ChangeItem(ExpectationChange change)
    {
        AssertionFact before = change.Pair.Old;
        AssertionFact after = change.Pair.New;
        Dictionary<string, EvidenceValue> data = new()
        {
            ["root"] = EvidenceValue.Of(after.Subject!.Root),
            ["oldText"] = EvidenceValue.Of(before.Text),
            ["newText"] = EvidenceValue.Of(after.Text),
            ["oldLine"] = EvidenceValue.Of(before.Span.Line),
            ["newLine"] = EvidenceValue.Of(after.Span.Line),
        };
        AddIf(data, "oldMatcher", before.Matcher);
        AddIf(data, "newMatcher", after.Matcher);

        string kind;
        if (change.Kind == ExpectationChangeKind.ExactCount)
        {
            kind = "exactCountChanged";
            data["oldCount"] = EvidenceValue.Of((long)AssertionPairs.ExactCount(before)!.Value);
            data["newCount"] = EvidenceValue.Of((long)AssertionPairs.ExactCount(after)!.Value);
        }
        else
        {
            kind = "expectedChanged";
            data["aspect"] = EvidenceValue.Of(AssertionRemovedRule.AspectName(AssertionPairs.AspectOf(after)));
            data["level"] = EvidenceValue.Of(AssertionRemovedRule.LevelName(after.Level!.Value));
            data["oldExpected"] = EvidenceValue.Of(before.Expected!.Fingerprint);
            data["newExpected"] = EvidenceValue.Of(after.Expected!.Fingerprint);
            AddIf(data, "oldResolved", before.Expected.Resolved);
            AddIf(data, "newResolved", after.Expected.Resolved);
        }

        return Item(kind, data, ExpectationChangedText.ChangeItem(change));
    }

    private static Evidence ClassItem(string type, ClassUnderTestChange change)
    {
        Dictionary<string, EvidenceValue> data = new() { ["classUnderTest"] = EvidenceValue.Of(type) };
        if (change.Changed is { } changed)
            data["changed"] = EvidenceValue.Of(changed);
        if (change.Changed == true)
            data["paths"] = EvidenceValue.List(change.Paths);
        return Item("classUnderTest", data, ExpectationChangedText.ClassItem(type, change.Changed));
    }

    // §6: always a file finding; a snapshot's path doesn't name its test reliably.
    private Finding Snapshot(SnapshotChange change)
    {
        Dictionary<string, EvidenceValue> data = new() { ["path"] = EvidenceValue.Of(change.Path) };
        AddIf(data, "oldPath", change.OldPath);
        if (change.Entries is { } entries)
        {
            data["entries"] = EvidenceValue.List(entries.Take(MaxEntries));
            data["entryCount"] = EvidenceValue.Of(entries.Count);
        }

        List<Evidence> evidence = [Item("snapshotChanged", data, ExpectationChangedText.SnapshotItem(change))];
        if (SnapshotChanges.GuessClass(change.Path) is { } type)
        {
            evidence.Add(Item(
                "classUnderTest",
                new() { ["classUnderTest"] = EvidenceValue.Of(type) },
                ExpectationChangedText.GuessedClassItem(type)));
        }

        List<FindingLocation> locations = [new FindingLocation(change.Path, LocationSide.Head)];
        if (change.OldPath is { } oldPath)
            locations.Add(new FindingLocation(oldPath, LocationSide.Base, headPath: change.Path));

        return new Finding(
            FindingIds.ForFile(Descriptor.Id, change.Path, null),
            Descriptor.Id,
            new FileSubject(change.Path),
            locations,
            FindingText.Sentence(ExpectationChangedText.SnapshotMessage(change)),
            evidence,
            DetectionConfidence.High);
    }

    private static Evidence Item(string kind, Dictionary<string, EvidenceValue> data, string text) =>
        new(kind, EvidenceSource.Diff, data, FindingText.Sentence(text));

    private static void AddIf(Dictionary<string, EvidenceValue> data, string key, string? value)
    {
        if (value is not null)
            data[key] = EvidenceValue.Of(value);
    }
}
