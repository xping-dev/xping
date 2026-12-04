// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Rules.TestSkipped;
using Xping.Core.Tests.Rules.AssertionRemoved;

namespace Xping.Core.Tests.Rules.TestSkipped;

/// <summary>
/// XP003's unit-case builder (Spec 030 §12.3), on top of Spec 028's: tests with skips and disabled
/// states, deletions with candidates, PR text and changed files, built in code. No Roslyn.
/// </summary>
internal static class Xp003
{
    public const string FilePath = Xp001.Path;
    public const string Prefix = "Acme.Tests.FeeTests.";

    public static TestSkippedRule Rule { get; } = new();

    /// <summary>A skip at <paramref name="line"/>.</summary>
    public static SkipFact Skip(
        string? reason = null,
        SkipHow? how = SkipHow.Attribute,
        bool conditional = false,
        bool cases = false,
        int line = 9) =>
        new()
        {
            How = how,
            Reason = reason,
            Conditional = conditional,
            Cases = cases,
            Span = new Span { Line = line, Column = 5, EndLine = line, EndColumn = 30 },
        };

    /// <summary>A test, skipped or disabled when given.</summary>
    public static TestFacts Test(string name = "RefundsOrder", int line = 10, SkipFact? skip = null) =>
        Xp001.Test(name, line) with { Skip = skip };

    public static TestFacts Disabled(this TestFacts test, DisabledHow? how = DisabledHow.CommentedOut) =>
        test with { Disabled = new DisabledFact { How = how } };

    /// <summary>One modified test.</summary>
    public static IReadOnlyList<TestChange> Modified(TestFacts old, TestFacts @new, ClassUnderTestChange? classUnderTest = null) =>
        Xp001.Modified(old, @new, classUnderTest);

    /// <summary>Modified tests in one file, one change per pair; the pairs have distinct names.</summary>
    public static IReadOnlyList<TestChange> Pairs(params (TestFacts Old, TestFacts New)[] pairs)
    {
        FileFacts file = RuleSamples.File(FilePath, old: [.. pairs.Select(p => p.Old)], @new: [.. pairs.Select(p => p.New)]);
        return [.. pairs.Select(p => RuleSamples.Paired(TestChangeKind.Modified, file, p.Old, p.New))];
    }

    /// <summary>
    /// A deleted test, ambiguous with the added <paramref name="candidates"/> when given. The file
    /// is deleted when <paramref name="status"/> says so (then there are no candidates).
    /// </summary>
    public static IReadOnlyList<TestChange> Deleted(
        TestFacts old,
        FileChangeStatus status = FileChangeStatus.Modified,
        ClassUnderTestChange? classUnderTest = null,
        params TestFacts[] candidates)
    {
        FileFacts file = RuleSamples.File(FilePath, status, old: [old], @new: candidates);
        TestVersion before = RuleSamples.Base(file, old);
        TestVersion[] after = [.. candidates.Select(c => RuleSamples.Head(file, c))];
        List<TestChange> changes =
        [
            new TestChange(TestChangeKind.Deleted, before, null, ambiguousWith: after) { ClassUnderTest = classUnderTest },
        ];
        changes.AddRange(after.Select(a => new TestChange(TestChangeKind.Added, null, a, ambiguousWith: [before])));
        return changes;
    }

    public static PullRequestText Pr(string? title = null, string? description = null, params string[] commits) =>
        new(title, description, commits);

    public static ChangedFile DeletedFile(string path) =>
        new(new SourceFilePair(path, null, FileChangeStatus.Deleted, "csharp", null, null), FileRole.Production);

    /// <summary>
    /// Evaluates XP003 and runs Spec 004 §8's three harness checks and §10's claim check on the same
    /// inputs, so every unit case is also a harness case.
    /// </summary>
    public static IReadOnlyList<Finding> Run(
        IReadOnlyList<TestChange> changes,
        PullRequestText? pr = null,
        IReadOnlyList<ChangedFile>? files = null,
        IBaselineSource? baselines = null)
    {
        RuleInputs inputs = new(TestChanges: changes, PullRequestText: pr, ChangedFiles: files, Baselines: baselines);
        RuleHarness.AssertWellFormed(Rule, inputs);
        RuleHarness.AssertDeterministic(Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Rule, inputs);
        AssertClaimInvariant(inputs);
        return RuleHarness.Evaluate(Rule, inputs);
    }

    public static IReadOnlyList<Finding> Run(TestFacts old, TestFacts @new, PullRequestText? pr = null) => Run(Modified(old, @new), pr);

    public static Finding One(TestFacts old, TestFacts @new, PullRequestText? pr = null) => Assert.Single(Run(old, @new, pr));

    /// <summary>
    /// §10 (Q28): PR text changes only the claim and verdict items and the message. Findings,
    /// subjects, locations, confidence, ceiling and every other item are the same without it.
    /// </summary>
    public static void AssertClaimInvariant(RuleInputs inputs)
    {
        IReadOnlyList<Finding> with = RuleHarness.Evaluate(Rule, inputs);
        IReadOnlyList<Finding> without = RuleHarness.Evaluate(Rule, inputs with { PullRequestText = null });
        Assert.Equal(without.Select(f => f.Id), with.Select(f => f.Id));
        for (int i = 0; i < with.Count; i++)
        {
            Finding a = without[i];
            Finding b = with[i];
            Assert.Equal(a.Subject, b.Subject);
            Assert.Equal(a.Locations, b.Locations);
            Assert.Equal((a.Confidence, a.Ceiling), (b.Confidence, b.Ceiling));
            Assert.Equal(Unclaimed(a), Unclaimed(b));
        }
    }

    public static Evidence Item(Finding finding, string kind) => Assert.Single(finding.Evidence, e => e.Kind == kind);

    public static string Text(Evidence item, string key) => item.Data[key].TextValue;

    public static string[] Kinds(Finding finding) => [.. finding.Evidence.Select(e => e.Kind)];

    public static string Name(Finding finding) => ((TestSubject)finding.Subject).Name;

    // The skip reason's claim is a diff item, so a PR claim can't replace it; any claim item may
    // differ, and the rest must not.
    private static IEnumerable<Evidence> Unclaimed(Finding finding) =>
        finding.Evidence.Where(e => e.Kind is not ("flakinessClaim" or "flakinessVerdict"));
}
