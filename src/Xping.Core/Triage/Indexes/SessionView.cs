// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;

namespace Xping.Core.Triage.Indexes;

/// <summary>
/// One analysed session, with the counts every provider would otherwise recompute.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IsLikelyEnvironmental"/> is the flag that keeps one bad afternoon out of every test's
/// history. When a third of a suite fails at once, the tests did not all break simultaneously —
/// something underneath them did, and counting that run against each of them individually turns the
/// whole report into noise for as long as it stays in the window.
/// </para>
/// <para>
/// It is a classification against two thresholds, not a claim about what went wrong. The report says
/// a session looks environmental; it never says why, and it never says so about a test.
/// </para>
/// <para>
/// <see cref="IsPartial"/> is the other flag, and it answers a different question: not whether the
/// session's outcomes can be trusted, but whether its silences can. Where the test framework said
/// what it discovered and what it ran, that is <see cref="ReportedPartial"/> and <see cref="For"/>
/// knows it. Where it did not, the flag is a guess made against the rest of the window, so
/// <see cref="For"/> cannot decide it — see <see cref="AnalysisContext.PartialSessionCount"/>.
/// </para>
/// </remarks>
/// <param name="Session">The session itself.</param>
/// <param name="Index">Its position in the window; 0 is the newest.</param>
/// <param name="Tests">Distinct tests it ran.</param>
/// <param name="Failures">How many of them ended it as a failure, judged on their last attempt.</param>
/// <param name="FailureRate"><paramref name="Failures"/> over <paramref name="Tests"/>.</param>
/// <param name="IsLikelyEnvironmental">
/// Whether the session failed widely enough to be suspected instead of the tests in it.
/// </param>
/// <param name="ReportedPartial">
/// Whether the session ran less than its test framework discovered, or <see langword="null"/> when
/// the framework did not report counts that can be compared. A fact where present, which is why it
/// wins over the count <see cref="AnalysisContext"/> otherwise falls back to.
/// </param>
internal sealed record SessionView(
    TestSession Session,
    int Index,
    int Tests,
    int Failures,
    double FailureRate,
    bool IsLikelyEnvironmental,
    bool? ReportedPartial)
{
    /// <summary>
    /// Gets a value indicating whether the session covered only part of the suite.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A run under a <c>dotnet test --filter</c> is not a run in which the tests it excluded failed
    /// to appear — it is a run that never asked about them. A kind reading absence has to set such a
    /// session aside, or every unselected test looks deleted.
    /// </para>
    /// <para>
    /// Decided in two ways, and <see cref="AnalysisContext"/> sets it either way. Where the session
    /// carries <see cref="ReportedPartial"/> the flag is that fact: a filtered run discovered the
    /// tests it did not select, a run cut short recorded fewer tests than it selected, and a run
    /// after a deletion did neither. Only xUnit reports it today.
    /// </para>
    /// <para>
    /// Everywhere else it is <see cref="Tests"/> against
    /// <see cref="LocalAnalysisConstants.PartialSessionShare"/> of the largest run in the window,
    /// which one session cannot measure on its own. That is a classification against a threshold
    /// and not a claim about what happened, in the same way <see cref="IsLikelyEnvironmental"/> is:
    /// the report says the session covered part of the suite, and never says a filter was the
    /// reason, because a deletion produces the same count.
    /// </para>
    /// </remarks>
    public bool IsPartial { get; init; }

    /// <summary>
    /// Measures one session.
    /// </summary>
    /// <param name="session">The session to measure.</param>
    /// <param name="index">Its position in the window; 0 is the newest.</param>
    /// <returns>The view.</returns>
    public static SessionView For(TestSession session, int index)
    {
        (int tests, int failures) = SessionOutcomes.Tally(session);

        double rate = tests == 0 ? 0 : (double)failures / tests;

        // Both bounds are load-bearing. The rate alone would condemn a five-test suite with two
        // failures, which is not an outage; the count alone would condemn a thousand-test suite with
        // ten unrelated failures, which is a Tuesday.
        bool environmental =
            rate >= LocalAnalysisConstants.EnvironmentalSessionFailureRate &&
            failures >= LocalAnalysisConstants.EnvironmentalSessionMinFailures;

        return new SessionView(session, index, tests, failures, rate, environmental, ReportedPartialOf(session));
    }

    /// <summary>
    /// Reads whether the producer said the session stopped early.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <remarks>
    /// A <see cref="TestSessionState.Partial"/> session's silences are no evidence. A complete one
    /// says only that the run finished, not that nothing was filtered, so it falls back to the
    /// threshold like a session that said nothing.
    /// </remarks>
    private static bool? ReportedPartialOf(TestSession session) =>
        session.State == TestSessionState.Partial ? true : null;

}
