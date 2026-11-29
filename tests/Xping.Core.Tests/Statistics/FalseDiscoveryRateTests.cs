// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Triage;
using Xping.Core.Triage.Model;
using Xping.Core.Triage.Providers;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Core.Tests.Triage;

/// <summary>
/// What a suite-sized store reports when there is nothing in it to report.
/// </summary>
/// <remarks>
/// <para>
/// The other test classes here ask whether a provider notices one planted effect. This one asks the
/// opposite and larger question — what the report says about three hundred tests that are merely
/// unreliable — because that is the question a per-comparison threshold cannot answer however well
/// it is calibrated. A bar that fires once in twenty fires fifteen times on three hundred tests, and
/// every one of those fifteen is a developer's afternoon.
/// </para>
/// <para>
/// The store is the issue's own model of a bad suite: three hundred tests, a tenth of them failing
/// about three runs in ten and the rest solid, with the failures independent of everything measurable.
/// There is no effect anywhere in it. The proportion matters — a
/// suite where every test failed three runs in ten would have most of its runs discarded as
/// environmental before any of this was reached, which is a different bug being tested.
/// </para>
/// </remarks>
public sealed class FalseDiscoveryRateTests
{
    /// <summary>Tests in the synthetic suite.</summary>
    private const int Tests = 300;

    /// <summary>
    /// Tests that are unreliable; the rest of the suite is solid.
    /// </summary>
    /// <remarks>
    /// A tenth, which is what the issue models and what keeps a run's failure rate under
    /// <see cref="Xping.Core.Triage.LocalAnalysisConstants.EnvironmentalSessionFailureRate"/>. Making
    /// every test unreliable would have half the window written off as an outage, and the providers
    /// would then be declining runs rather than declining findings.
    /// </remarks>
    private const int Unreliable = 30;

    /// <summary>Chance one of those fails a given run, alike for every test and every run.</summary>
    private const double FailureRate = 0.30;

    /// <summary>Seed of the first of them; the rest follow it.</summary>
    private const int FirstSeed = 1000;

    /// <summary>
    /// Kinds that count rather than test are untouched by any of this.
    /// </summary>
    /// <remarks>
    /// The bypass, asserted where it matters rather than only on a stub, and on the kind it matters
    /// most for. `Flaky` is a statement about how often a test failed, not a hypothesis about why,
    /// so a store of flaky tests is a report of flaky tests and the multiplicity pass has no opinion
    /// about any of them. It is one of nine kinds of thirteen that carry no p-value at all.
    /// </remarks>
    [Fact]
    public void CountedKindsSurviveASuiteSizedStoreUncorrected()
    {
        AnalysisContext context = NullStore(sessions: 20, seed: FirstSeed);

        using var warnings = new StringWriter();
        AnalysisResult result = new FindingCoordinator([new FailureModeProvider()])
            .Run(context, null, warnings);

        // Every candidate the provider offered is a finding: the pass took nothing.
        Assert.Equal(
            new FailureModeProvider().Analyze(context).Candidates.Count, result.Findings.Count);

        Assert.Equal(0, result.ExcludedNotSignificant);

        // And it is the unreliable tests rather than a handful of survivors. Nothing here is a
        // hypothesis, so the size of the suite is not a reason to say less about it.
        Assert.True(
            result.Findings.Count > Unreliable * 0.9,
            $"{result.Findings.Count} findings from {Unreliable} unreliable tests");
    }

    /// <summary>
    /// Builds a suite-sized window in which failures are independent of everything measurable.
    /// </summary>
    /// <param name="sessions">Runs in the window.</param>
    /// <param name="seed">Fixes the failures, so the store is the same one on every machine.</param>
    /// <returns>The window, its sessions and its indexes.</returns>
    private static AnalysisContext NullStore(int sessions, int seed)
    {
        var random = new Sequence(seed);
        var built = new List<TestSession>(sessions);

        for (int ordinal = 0; ordinal < sessions; ordinal++)
        {
            var executions = new List<TestExecution>(Tests);

            for (int test = 0; test < Tests; test++)
                executions.Add(Execution($"Test{test}", test < Unreliable && random.Fraction() < FailureRate));

            built.Add(TestSessionFactory.Session(ordinal, executions, startedAt: TestSessionFactory.Epoch.Date.AddDays(ordinal)));
        }

        return TestSessionFactory.Context([.. built]);
    }

    private static TestExecution Execution(string name, bool failed) =>
        TestSessionFactory.Execution(
            name,
            failed ? TestOutcome.Failed : TestOutcome.Passed,
            // Its own message per test. One shared message would make every failure in a run the
            // same signature, and the report would correctly read three hundred tests failing alike
            // as one shared cause rather than as three hundred unreliable tests.
            errorMessage: failed ? $"{name} did not agree" : null);

    /// <summary>
    /// A seeded stream of pseudo-random numbers, written out rather than taken from the framework.
    /// </summary>
    /// <remarks>
    /// A false discovery rate is a claim about a distribution, so the store this class asserts on
    /// has to be one particular sample of it and the same one everywhere. <see cref="Random"/> is
    /// seedable but its sequence is explicitly not guaranteed stable across runtimes, so a store
    /// built from it can change under a framework upgrade and take the assertions with it. This is
    /// Numerical Recipes' 64-bit linear congruential generator, which is a dozen lines and fixed.
    /// Every draw comes off the high bits; see <see cref="Below"/> for why that is load-bearing.
    /// </remarks>
    /// <param name="seed">Fixes the stream.</param>
    private sealed class Sequence(int seed)
    {
        private ulong state = (ulong)seed;

        /// <summary>Draws a value in [0, bound).</summary>
        /// <param name="bound">One past the largest value drawn.</param>
        /// <returns>The value.</returns>
        /// <remarks>
        /// From the high bits, which for a power-of-two-modulus generator is not a refinement. The
        /// low bit of an LCG taken modulo 2^64 has period two and the low two bits have period four,
        /// so <c>Next() % 4</c> returns a strict cycle rather than a draw. A store built that way is
        /// one configuration dressed as a sample.
        /// </remarks>
        public int Below(int bound) => (int)((Next() >> 33) % (ulong)bound);

        /// <summary>Draws a value in [0, 1).</summary>
        /// <returns>The value.</returns>
        public double Fraction() => (Next() >> 11) * (1.0 / (1UL << 53));

        private ulong Next() => state = (state * 6364136223846793005UL) + 1442695040888963407UL;
    }
}
