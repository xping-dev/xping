// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.SutMocked;

/// <summary>A new version XP004 judges (Spec 031 §4): its change and its group's live old versions.</summary>
/// <param name="Change">The change the finding goes on.</param>
/// <param name="Version">The judged new version.</param>
/// <param name="Old">The group's old versions that aren't disabled, in group order; empty for an added test.</param>
internal sealed record JudgedVersion(TestChange Change, TestVersion Version, IReadOnlyList<TestVersion> Old);

/// <summary>A real acted-on object the new version replaced with a mock (§5.1).</summary>
/// <param name="Mock">The new mock.</param>
/// <param name="Construction">The old acted-on construction it matches.</param>
/// <param name="Owner">The old version that holds the construction.</param>
internal sealed record Replacement(MockFact Mock, ConstructionFact Construction, TestVersion Owner);

/// <summary>An assertion on a value the test's own mock was set up to return (§5.2).</summary>
/// <param name="Assertion">The assertion.</param>
/// <param name="Root">Its subject's root.</param>
/// <param name="MockVariable">The variable its value origin names.</param>
/// <param name="Mock">The mock fact of that variable; null when the facts lack it.</param>
/// <param name="Returns">The setup return it expects, when one matches its expected value.</param>
/// <param name="Cited">The one setup with that return, when only one has it.</param>
internal sealed record MockReturn(
    AssertionFact Assertion,
    string Root,
    string MockVariable,
    MockFact? Mock,
    string? Returns,
    MockSetup? Cited);

/// <summary>A new mock that matches a guessed class under test (§5.3).</summary>
/// <param name="Mock">The new mock.</param>
/// <param name="Guess">The guess it matches.</param>
/// <param name="Head">Whether the guess is the judged version's own.</param>
internal sealed record GuessedMock(MockFact Mock, ClassUnderTest Guess, bool Head);

/// <summary>What a judged version yields, each list in span order.</summary>
internal sealed record VersionSignals(
    JudgedVersion Judged,
    IReadOnlyList<Replacement> Replacements,
    IReadOnlyList<MockReturn> MockReturns,
    IReadOnlyList<GuessedMock> Guesses)
{
    /// <summary>Whether any signal fired.</summary>
    public bool Any => Replacements.Count > 0 || MockReturns.Count > 0 || Guesses.Count > 0;
}

/// <summary>XP004's reading of the changes (Spec 031 §4) and its signals (§5).</summary>
internal static class MockSignals
{
    /// <summary>
    /// The versions XP004 judges (§4): each live new version of a group that isn't unchanged, then
    /// each live added test in subject order. Deleted tests are XP003's.
    /// </summary>
    public static IEnumerable<JudgedVersion> Judged(IReadOnlyList<TestChange> changes, CancellationToken cancellationToken)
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

            // Disabled versions are dropped one by one, so disabling one piece can't hide another.
            TestVersion[] old = [.. group.Old.Where(v => v.Test.Disabled is null)];

            // A re-enabled test: disabled facts hold no mocks, so nothing says what this diff added.
            if (old.Length == 0)
                continue;

            foreach (TestVersion version in group.New)
            {
                if (version.Test.Disabled is not null)
                    continue;
                TestChange change = group.Primary.Kind == TestChangeKind.Split ? splitPieces[version] : group.Primary;
                yield return new JudgedVersion(change, version, old);
            }
        }

        IEnumerable<TestChange> added = changes
            .Where(c => c.Kind == TestChangeKind.Added && c.New is { Test.Disabled: null })
            .Order(Comparer<TestChange>.Create(static (a, b) => CompareSubjects(a.New!, b.New!)));
        foreach (TestChange change in added)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new JudgedVersion(change, change.New!, []);
        }
    }

    /// <summary>The signals of one judged version (§5).</summary>
    public static VersionSignals For(JudgedVersion judged)
    {
        TestFacts test = judged.Version.Test;
        IReadOnlyList<TestVersion> old = judged.Old;
        MockFact[] mocks = [.. test.Mocks.Order(Comparer<MockFact>.Create(static (a, b) => Span.Compare(a.Span, b.Span)))];

        List<Replacement> replacements = [];
        foreach (MockFact mock in mocks)
        {
            if (Replaced(test, old, mock) is { } replacement)
                replacements.Add(replacement);
        }

        List<MockReturn> mockReturns = [];
        foreach (AssertionFact assertion in test.Assertions.Order(Comparer<AssertionFact>.Create(static (a, b) => Span.Compare(a.Span, b.Span))))
        {
            if (MockReturnOf(test, assertion) is { } item && !PreExisting(item, old))
                mockReturns.Add(item);
        }

        List<GuessedMock> guessed = [];
        List<(ClassUnderTest Guess, bool Head)> guesses = Guesses(test, old);
        ConstructionFact[] actedOn =
        [
            .. test.Constructions.Concat(old.SelectMany(v => v.Test.Constructions)).Where(c => c.ActedOn),
        ];
        foreach (MockFact mock in mocks)
        {
            // A mock that loosely matches an acted-on construction is §5.1's to decide, exactly.
            if (replacements.Exists(r => ReferenceEquals(r.Mock, mock))
                || Array.Exists(actedOn, c => LooseMatch(c.Type, mock.Type))
                || !IsNew(mock, old, loose: true))
            {
                continue;
            }

            foreach ((ClassUnderTest guess, bool head) in guesses)
            {
                if (LooseMatch(guess.Type, mock.Type))
                {
                    guessed.Add(new GuessedMock(mock, guess, head));
                    break;
                }
            }
        }

        return new VersionSignals(judged, replacements, mockReturns, guessed);
    }

    /// <summary>Q10's exact match (Spec 016 §9.5); an empty type matches nothing.</summary>
    public static bool Match(string a, string b) => a.Length > 0 && b.Length > 0 && TypeNames.Matches(a, b);

    /// <summary>The match against a guess, which Spec 016 §9.1 groups without type arguments.</summary>
    public static bool LooseMatch(string a, string b) =>
        Match(TypeNames.WithoutTypeArguments(a), TypeNames.WithoutTypeArguments(b));

    // §5.1: the first old acted-on construction the mock matches, when the new version no longer
    // acts on a real one and the mock is new.
    private static Replacement? Replaced(TestFacts test, IReadOnlyList<TestVersion> old, MockFact mock)
    {
        (ConstructionFact Construction, TestVersion Owner)? found = null;
        foreach (TestVersion version in old)
        {
            ConstructionFact? construction = version.Test.Constructions
                .Where(c => c.ActedOn && Match(c.Type, mock.Type))
                .Order(Comparer<ConstructionFact>.Create(static (a, b) => Span.Compare(a.Span, b.Span)))
                .FirstOrDefault();
            if (construction is not null)
            {
                found = (construction, version);
                break;
            }
        }

        if (found is not { } real)
            return null;

        string type = real.Construction.Type;
        if (test.Constructions.Any(c => c.ActedOn && Match(c.Type, type)))
            return null;

        // A second look for a missing actedOn; it can only silence. Spec 016 §9.1 gives a partial
        // mock actingCall too, so the guess says nothing when one matches.
        bool partialMatches = test.Mocks.Any(m => m.Partial && Match(m.Type, type));
        if (!partialMatches
            && test.ClassUnderTest is { } guess
            && guess.From.Contains(ClassUnderTestSignal.Construction)
            && guess.From.Contains(ClassUnderTestSignal.ActingCall)
            && LooseMatch(guess.Type, type))
        {
            return null;
        }

        return IsNew(mock, old, loose: false) ? new Replacement(mock, real.Construction, real.Owner) : null;
    }

    // §5.4: an old full mock of the type covers any new one; an old partial one only a partial one.
    private static bool IsNew(MockFact mock, IReadOnlyList<TestVersion> old, bool loose) =>
        !old.Any(v => v.Test.Mocks.Any(m =>
            (loose ? LooseMatch(m.Type, mock.Type) : Match(m.Type, mock.Type)) && (!m.Partial || mock.Partial)));

    // §5.2: an origin without a mock variable, or an assertion without a subject, is a facts bug
    // and reads as unknown.
    private static MockReturn? MockReturnOf(TestFacts test, AssertionFact assertion)
    {
        if (assertion.ValueOrigin is not { Kind: ValueOriginKind.MockReturn, Mock: { Length: > 0 } variable }
            || assertion.Subject is not { } subject)
        {
            return null;
        }

        MockFact? mock = MockOf(test, variable);
        string? returns = null;
        MockSetup? cited = null;
        if (mock is not null && assertion.Expected is { } expected)
        {
            MockSetup[] same =
            [
                .. mock.Setups.Where(s => s.Returns is { } r && string.Equals(r.Fingerprint, expected.Fingerprint, StringComparison.Ordinal)),
            ];
            if (same.Length > 0)
            {
                returns = expected.Fingerprint;
                cited = same.Length == 1 ? same[0] : null;
            }
        }

        return new MockReturn(assertion, subject.Root, variable, mock, returns, cited);
    }

    // §5.4: an old mock-return assertion on the same root whose mock matches this one's type; the
    // variables when either mock fact is missing.
    private static bool PreExisting(MockReturn item, IReadOnlyList<TestVersion> old)
    {
        foreach (TestVersion version in old)
        {
            foreach (AssertionFact assertion in version.Test.Assertions)
            {
                if (assertion.ValueOrigin is not { Kind: ValueOriginKind.MockReturn, Mock: { } variable }
                    || !string.Equals(assertion.Subject?.Root, item.Root, StringComparison.Ordinal))
                {
                    continue;
                }

                MockFact? oldMock = MockOf(version.Test, variable);
                bool same = item.Mock is not null && oldMock is not null
                    ? Match(oldMock.Type, item.Mock.Type)
                    : string.Equals(variable, item.MockVariable, StringComparison.Ordinal);
                if (same)
                    return true;
            }
        }

        return false;
    }

    // §5.3: the new version's guess, then each old version's, without repeats.
    private static List<(ClassUnderTest Guess, bool Head)> Guesses(TestFacts test, IReadOnlyList<TestVersion> old)
    {
        List<(ClassUnderTest, bool)> guesses = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        if (test.ClassUnderTest is { } own && seen.Add(TypeNames.WithoutTypeArguments(own.Type)))
            guesses.Add((own, true));
        foreach (TestVersion version in old)
        {
            if (version.Test.ClassUnderTest is { } guess && seen.Add(TypeNames.WithoutTypeArguments(guess.Type)))
                guesses.Add((guess, false));
        }

        return guesses;
    }

    private static MockFact? MockOf(TestFacts test, string variable) =>
        test.Mocks.FirstOrDefault(m => string.Equals(m.Variable, variable, StringComparison.Ordinal));

    // Path, then span; the name only so equal spans still order.
    private static int CompareSubjects(TestVersion left, TestVersion right)
    {
        int order = string.CompareOrdinal(left.Path, right.Path);
        if (order == 0)
            order = Span.Compare(left.Test.Span, right.Test.Span);
        if (order == 0)
            order = string.CompareOrdinal(left.Test.Name, right.Test.Name);
        if (order == 0)
            order = left.Ordinal.CompareTo(right.Ordinal);
        return order;
    }
}
