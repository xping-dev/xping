// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Rules.TimeoutLoosened;
using Xping.Core.Tests.Rules.AssertionRemoved;

namespace Xping.Core.Tests.Rules.TimeoutLoosened;

/// <summary>
/// XP002's unit-case builder (Spec 029 §12.3), on top of Spec 028's: tests with timeouts and helper
/// calls, built in code. No Roslyn.
/// </summary>
internal static class Xp002
{
    public const string Cts = "cancellationToken";
    public const string Attr = "frameworkAttribute";
    public const string WaitAsync = "waitAsync";
    public const string Elapsed = "elapsedAssertion";

    public static TimeoutLoosenedRule Rule { get; } = new();

    /// <summary>A limit; its text is built from the source and value unless given.</summary>
    public static TimeoutFact T(
        int line,
        double? ms,
        string source = Cts,
        string? text = null,
        TimeoutValueKind kind = TimeoutValueKind.Declared,
        string? subject = null) =>
        new()
        {
            Source = source,
            Value = new TimeoutValue { Kind = kind, Ms = kind == TimeoutValueKind.Declared ? ms : null },
            Subject = subject,
            Span = new Span { Line = line, Column = 9, EndLine = line, EndColumn = 60 },
            Text = text ?? DefaultText(source, ms?.ToString(CultureInfo.InvariantCulture), subject),
        };

    private static string DefaultText(string source, string? ms, string? subject) =>
        source switch
        {
            Cts => $"new CancellationTokenSource({ms})",
            Attr => $"Timeout = {ms}",
            WaitAsync => $"WaitAsync(TimeSpan.FromMilliseconds({ms}))",
            Elapsed => $"Assert.True({subject}.ElapsedMilliseconds < {ms})",
            _ => $"Limit({ms})",
        };

    public static TimeoutFact Infinite(int line, string source = Attr, string text = "Timeout = Timeout.Infinite") =>
        T(line, null, source, text, TimeoutValueKind.Infinite);

    public static TimeoutFact Unresolved(int line, string source = WaitAsync, string text = "WaitAsync(Settings.ImportTimeout)") =>
        T(line, null, source, text, TimeoutValueKind.Unresolved);

    public static TimeoutFact Timer(int line, string subject, double ms) => T(line, ms, Elapsed, subject: subject);

    /// <summary>A test with the given limits.</summary>
    public static TestFacts Test(string name, int line, params TimeoutFact[] timeouts) =>
        Xp001.Test(name, line) with { Timeouts = timeouts };

    /// <summary>The test <c>Import</c> at line 10.</summary>
    public static TestFacts Test(params TimeoutFact[] timeouts) => Test("Import", 10, timeouts);

    public static TestFacts WithHelpers(this TestFacts test, params string[] names) =>
        test with { HelperCalls = [.. names.Select((n, i) => Xp001.Helper(n, 40 + i))] };

    /// <summary>Evaluates XP002 and runs Spec 004 §8's three harness checks on the same inputs.</summary>
    public static IReadOnlyList<Finding> Run(IReadOnlyList<TestChange> changes)
    {
        RuleInputs inputs = new(TestChanges: changes);
        RuleHarness.AssertWellFormed(Rule, inputs);
        RuleHarness.AssertDeterministic(Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Rule, inputs);
        return RuleHarness.Evaluate(Rule, inputs);
    }

    public static IReadOnlyList<Finding> Run(TestFacts old, TestFacts @new) => Run(Xp001.Modified(old, @new));

    public static IReadOnlyList<Finding> Run(TimeoutFact[] old, TimeoutFact[] @new) => Run(Test(old), Test(@new));

    public static Finding One(TimeoutFact[] old, TimeoutFact[] @new) => Assert.Single(Run(old, @new));

    public static Finding One(TestFacts old, TestFacts @new) => Assert.Single(Run(old, @new));

    /// <summary>Each <c>timeoutChange</c> item's <c>change</c>, in order.</summary>
    public static string[] ChangeKinds(Finding finding) =>
        [.. finding.Evidence.Where(e => e.Kind == "timeoutChange").Select(e => e.Data["change"].TextValue)];

    public static Evidence Change(Finding finding) => Assert.Single(finding.Evidence, e => e.Kind == "timeoutChange");
}
