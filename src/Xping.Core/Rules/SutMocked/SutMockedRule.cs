// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.SutMocked;

/// <summary>
/// XP004 (Spec 031): a test no longer tests the real class. Reports a real acted-on object replaced
/// by a mock, an assertion on a value the test's own mock returns, and a new mock of the guessed
/// class under test, one finding per test. Reports only what the diff introduced; reads no history.
/// </summary>
public sealed class SutMockedRule : IRule
{
    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.SutMocked)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        IReadOnlyList<TestChange>? changes = context.TestChanges;
        if (changes is null)
            return [];

        List<Finding> findings = [];
        foreach (JudgedVersion judged in MockSignals.Judged(changes, cancellationToken))
        {
            VersionSignals signals = MockSignals.For(judged);
            if (signals.Any)
                findings.Add(Report(signals, changes));
        }

        return findings;
    }

    private Finding Report(VersionSignals signals, IReadOnlyList<TestChange> changes)
    {
        JudgedVersion judged = signals.Judged;
        TestVersion version = judged.Version;
        TestChange change = judged.Change;

        // §7: evidence in kind order, each kind in span order (MockSignals keeps that order).
        List<Signal> all = [];
        all.AddRange(signals.Replacements.Select(r => new Signal(
            r.Mock.Partial ? 2 : 0,
            ReplacedItem(r),
            r.Mock.Span,
            r.Mock.Variable,
            joined => SutMockedText.Replaced(r, joined))));
        all.AddRange(signals.MockReturns.Select(m => new Signal(
            1,
            MockReturnItem(m),
            m.Assertion.Span,
            m.MockVariable,
            _ => SutMockedText.MockReturned(m))));
        all.AddRange(signals.Guesses.Select(g => new Signal(
            3,
            GuessedItem(g),
            g.Mock.Span,
            g.Mock.Variable,
            _ => SutMockedText.Guessed(g))));

        List<Evidence> evidence =
        [
            .. all.Where(s => s.Rank is 0 or 2).Select(s => s.Item),
            .. all.Where(s => s.Rank == 1).Select(s => s.Item),
            .. all.Where(s => s.Rank == 3).Select(s => s.Item),
        ];

        // §8.2: high before medium, then by kind; OrderBy is stable, so evidence order within a kind.
        Signal[] ranked = [.. all.OrderBy(s => s.Rank)];
        Signal primary = ranked[0];
        Signal? joined = primary.Rank == 0
            ? Array.Find(ranked, s => s.Rank == 1 && string.Equals(s.MockVariable, primary.MockVariable, StringComparison.Ordinal))
            : null;

        // Context only (§3, Q17): never decides whether there is a finding or how sure it is.
        string? classSuffix = null;
        if (change.ClassUnderTest is { Changed: true } classUnderTest)
        {
            evidence.Add(Item(
                "classUnderTestChanged",
                new()
                {
                    ["type"] = EvidenceValue.Of(classUnderTest.Type),
                    ["paths"] = EvidenceValue.List(classUnderTest.Paths),
                },
                SutMockedText.ClassItem(classUnderTest.Type)));
            classSuffix = $" {FindingText.Name(classUnderTest.Type)} also changed.";
        }

        int more = ranked.Length - 1 - (joined is null ? 0 : 1);
        string message = primary.Message(joined is not null);
        if (more > 0)
            message += $" (and {more.ToString(CultureInfo.InvariantCulture)} more)";
        message += "." + classSuffix;

        bool high = ranked[0].Rank < 2;
        return new Finding(
            FindingIds.ForTest(Descriptor.Id, change.Subject, changes, null),
            Descriptor.Id,
            TestSubject.From(change),
            Locations(version, primary, signals.Replacements),
            FindingText.Sentence(message),
            evidence,
            high ? DetectionConfidence.High : DetectionConfidence.Medium,
            high ? null : PolicyLevel.Info);
    }

    // §7: the primary signal's line, the head test, then each replaced old construction on base.
    private static IEnumerable<FindingLocation> Locations(TestVersion version, Signal primary, IReadOnlyList<Replacement> replacements)
    {
        List<FindingLocation> locations =
        [
            new FindingLocation(version.Path, LocationSide.Head, primary.Span),
            FindingLocation.From(version),
        ];
        foreach (Replacement replacement in replacements)
        {
            TestVersion owner = replacement.Owner;
            locations.Add(new FindingLocation(owner.Path, LocationSide.Base, replacement.Construction.Span, FindingLocation.From(owner).HeadPath));
        }

        return locations.Distinct();
    }

    private static Evidence ReplacedItem(Replacement replacement)
    {
        ConstructionFact construction = replacement.Construction;
        MockFact mock = replacement.Mock;
        Dictionary<string, EvidenceValue> data = new()
        {
            ["type"] = EvidenceValue.Of(construction.Type),
            ["via"] = EvidenceValue.Of(SutMockedText.Via(construction.Via)),
        };
        if (construction.Variable is { } variable)
            data["oldVariable"] = EvidenceValue.Of(variable);
        data["oldLine"] = EvidenceValue.Of(construction.Span.Line);
        data["mockType"] = EvidenceValue.Of(mock.Type);
        data["mockVariable"] = EvidenceValue.Of(mock.Variable);
        data["library"] = EvidenceValue.Of(mock.Library);
        data["partial"] = EvidenceValue.Of(mock.Partial);
        data["mockText"] = EvidenceValue.Of(mock.Text);
        data["newLine"] = EvidenceValue.Of(mock.Span.Line);
        return Item("mockReplacedReal", data, SutMockedText.ReplacedItem(replacement));
    }

    private static Evidence MockReturnItem(MockReturn item)
    {
        Dictionary<string, EvidenceValue> data = new()
        {
            ["root"] = EvidenceValue.Of(item.Root),
            ["text"] = EvidenceValue.Of(item.Assertion.Text),
            ["newLine"] = EvidenceValue.Of(item.Assertion.Span.Line),
            ["mockVariable"] = EvidenceValue.Of(item.MockVariable),
        };
        if (item.Mock is { } mock)
        {
            data["mockType"] = EvidenceValue.Of(mock.Type);
            data["library"] = EvidenceValue.Of(mock.Library);
        }

        data["expectsSetupReturn"] = EvidenceValue.Of(item.Returns is not null);
        if (item.Cited is { } setup)
            data["member"] = EvidenceValue.Of(setup.Member);
        if (item.Returns is { } returns)
            data["returns"] = EvidenceValue.Of(returns);
        if (item.Cited is { } cited)
            data["setupLine"] = EvidenceValue.Of(cited.Span.Line);
        return Item("mockReturnAsserted", data, SutMockedText.MockReturnItem(item));
    }

    private static Evidence GuessedItem(GuessedMock item)
    {
        Dictionary<string, EvidenceValue> data = new()
        {
            ["type"] = EvidenceValue.Of(item.Guess.Type),
            ["guessConfidence"] = EvidenceValue.Of(SutMockedText.Confidence(item.Guess.Confidence)),
            ["guessFrom"] = EvidenceValue.List(item.Guess.From.Distinct().Order().Select(SutMockedText.Signal)),
            ["guessSide"] = EvidenceValue.Of(item.Head ? "head" : "base"),
            ["mockType"] = EvidenceValue.Of(item.Mock.Type),
            ["mockVariable"] = EvidenceValue.Of(item.Mock.Variable),
            ["library"] = EvidenceValue.Of(item.Mock.Library),
            ["partial"] = EvidenceValue.Of(item.Mock.Partial),
            ["mockText"] = EvidenceValue.Of(item.Mock.Text),
            ["newLine"] = EvidenceValue.Of(item.Mock.Span.Line),
        };
        return Item("guessedClassMocked", data, SutMockedText.GuessedItem(item));
    }

    private static Evidence Item(string kind, Dictionary<string, EvidenceValue> data, string text) =>
        new(kind, EvidenceSource.Diff, data, FindingText.Sentence(text));

    // One signal of §8.2. Rank: 0 replaced, 1 mock return asserted (high); 2 replaced by a partial
    // mock, 3 guessed class mocked (medium). Message takes whether a mock-return item joined it.
    private sealed record Signal(int Rank, Evidence Item, Span Span, string MockVariable, Func<bool, string> Message);
}
