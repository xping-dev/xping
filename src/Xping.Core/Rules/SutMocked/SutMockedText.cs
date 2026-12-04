// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;

namespace Xping.Core.Rules.SutMocked;

/// <summary>
/// Spec 031 §8: XP004's item texts and message parts. Types and variables go through
/// <see cref="FindingText.Name"/>; source text, roots and returns through <see cref="FindingText.Quote"/>.
/// </summary>
internal static class SutMockedText
{
    /// <summary>The <c>via</c> value in <c>data</c>, as Spec 003 writes it.</summary>
    public static string Via(ConstructionVia via) => via switch
    {
        ConstructionVia.New => "new",
        ConstructionVia.Factory => "factory",
        _ => "declared",
    };

    /// <summary>A guess's confidence in <c>data</c>.</summary>
    public static string Confidence(Confidence confidence) => confidence switch
    {
        Facts.Confidence.High => "high",
        Facts.Confidence.Medium => "medium",
        _ => "low",
    };

    /// <summary>A guess signal in <c>data</c>.</summary>
    public static string Signal(ClassUnderTestSignal signal) => signal switch
    {
        ClassUnderTestSignal.Name => "name",
        ClassUnderTestSignal.Construction => "construction",
        _ => "actingCall",
    };

    /// <summary>The <c>mockReplacedReal</c> item's text.</summary>
    public static string ReplacedItem(Replacement replacement)
    {
        MockFact mock = replacement.Mock;
        string kind = mock.Partial ? "a partial mock" : "a mock";
        return $"Real {FindingText.Name(replacement.Construction.Type)} replaced by {kind} of {FindingText.Name(mock.Type)}: {FindingText.Quote(mock.Text)}.";
    }

    /// <summary>The <c>mockReturnAsserted</c> item's text.</summary>
    public static string MockReturnItem(MockReturn item)
    {
        string text = $"{FindingText.Quote(item.Assertion.Text)} checks {FindingText.Quote(item.Root)}, which comes from mock {FindingText.Name(item.MockVariable)}";
        if (item.Returns is { } returns)
            text += $", and expects what its setup returns: {FindingText.Quote(returns)}";
        return text + ".";
    }

    /// <summary>The <c>guessedClassMocked</c> item's text.</summary>
    public static string GuessedItem(GuessedMock item)
    {
        string text = $"Mock {FindingText.Name(item.Mock.Variable)} of {FindingText.Name(item.Mock.Type)} matches {FindingText.Name(item.Guess.Type)}, the class under test guessed";
        string[] from = [.. item.Guess.From.Distinct().Order().Select(Source)];
        return from.Length == 0 ? text + "." : $"{text} from {Join(from)}.";
    }

    /// <summary>The <c>classUnderTestChanged</c> item's text.</summary>
    public static string ClassItem(string type) => $"{FindingText.Name(type)} also changed in this diff.";

    /// <summary>A replacement signal's message text (§8.3), without its period.</summary>
    public static string Replaced(Replacement replacement, bool joined)
    {
        string type = FindingText.Name(replacement.Construction.Type);
        if (replacement.Mock.Partial)
            return $"Real {type} replaced by a partial mock";
        string text = $"Real {type} replaced by a mock of {FindingText.Name(replacement.Mock.Type)}";
        return joined ? text + ", and the test asserts the mock's own return" : text;
    }

    /// <summary>The mock-return signal's message text, without its period.</summary>
    public static string MockReturned(MockReturn item) =>
        $"Assertion on {FindingText.Quote(item.Root)} checks the value mock {FindingText.Name(item.MockVariable)} was set up to return";

    /// <summary>The guessed-class signal's message text, without its period.</summary>
    public static string Guessed(GuessedMock item) =>
        $"Mocks {FindingText.Name(item.Mock.Type)}, which looks like the class under test {FindingText.Name(item.Guess.Type)}";

    private static string Source(ClassUnderTestSignal signal) => signal switch
    {
        ClassUnderTestSignal.Name => "the test class name",
        ClassUnderTestSignal.Construction => "a construction",
        _ => "an acting call",
    };

    private static string Join(string[] parts) =>
        parts.Length == 1 ? parts[0] : string.Join(", ", parts[..^1]) + " and " + parts[^1];
}
