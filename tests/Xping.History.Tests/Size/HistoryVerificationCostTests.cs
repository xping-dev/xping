// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Xping.Core.Git;
using Xping.History.Git;
using Xping.History.Verification;
using Xping.Testing;

namespace Xping.History.Tests.Size;

/// <summary>
/// The cost of verifying a history (Spec 084 §10): Spec 006 §12's generator writes the history, with a
/// compaction rebuilt over a late run every week, and the verifier walks it through the real
/// <see cref="GitHistoryLog"/>. The small scale runs with every test run; the full year is a manual step
/// (<c>dotnet test --project tests/Xping.History.Tests -c Release -- --filter-method "*TheFullVerificationCost" --explicit only</c>)
/// whose report goes to <c>artifacts/history-verify-cost.md</c> and into Spec 084 §10.
/// </summary>
public sealed class HistoryVerificationCostTests
{
    [Fact]
    public async Task TheVerificationCostRuns()
    {
        VerificationCostReport report = await RunAsync(HistorySizeScenario.Small with { LateRunEveryDays = 3 });

        Assert.True(report.Verification.Passed, string.Join("\n", report.Verification.Mismatches.Select(m => m.Message)));
        Assert.Equal(1 + report.History.Runs + report.History.Compactions, report.Verification.Commits);
        Assert.Equal(report.History.Compactions, report.Verification.Compactions);
        Assert.InRange(report.History.Rebuilt, 1, report.History.Compactions);

        // The verifier's own count, not the generator's: each late run must force the §4.3 step 5 replay.
        Assert.Equal(report.History.Rebuilt, report.Verification.Rebuilt);
    }

    [Fact(Explicit = true)]
    public async Task TheFullVerificationCost()
    {
        VerificationCostReport report = await RunAsync(HistorySizeScenario.Full with { LateRunEveryDays = 7 });

        string markdown = report.ToMarkdown();
        string path = RepositoryPaths.Combine("artifacts", "history-verify-cost.md");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, markdown, TestContext.Current.CancellationToken);
        TestContext.Current.TestOutputHelper?.WriteLine(markdown);
        Assert.True(report.Verification.Passed, markdown);
    }

    private static async Task<VerificationCostReport> RunAsync(HistorySizeScenario scenario)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string root = Path.Combine(Path.GetTempPath(), "xping-history-verify-" + Guid.NewGuid().ToString("N"));
        try
        {
            GeneratedHistory kept = await BuildWithoutTreeAsync(scenario, root, cancellationToken);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();

            var log = new GitHistoryLog(new GitRunner(), new GitHistoryClone(kept.Repository, kept.Tip));
            await using var memory = MemorySampler.Start();
            long allocated = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            HistoryVerification verification = await HistoryVerifier.VerifyAsync(
                log, kept.Tip, upTo: null, HistorySizeGenerator.End(scenario), cancellationToken);
            watch.Stop();
            allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
            (long baseline, long peakHeap, long peakWorkingSet) = await memory.StopAsync();

            return new VerificationCostReport(kept, verification, watch.Elapsed, baseline, peakHeap, peakWorkingSet, allocated);
        }
        finally
        {
            GitCli.DeleteRoot(root);
        }
    }

    /// <summary>The generator's tree is not the verifier's to hold: it is left out of the memory measured.</summary>
    private static async Task<GeneratedHistory> BuildWithoutTreeAsync(HistorySizeScenario scenario, string root, CancellationToken cancellationToken) =>
        await HistorySizeGenerator.BuildAsync(scenario, root, cancellationToken) with { Tree = null! };

    /// <summary>
    /// Samples the managed heap and the working set while the verifier runs: neither has a peak the
    /// runtime reports on every platform.
    /// </summary>
    private sealed class MemorySampler : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly long _baseline = GC.GetTotalMemory(forceFullCollection: false);
        private readonly Task _sampling;
        private long _peakHeap;
        private long _peakWorkingSet;

        private MemorySampler()
        {
            _sampling = Task.Run(SampleEveryTickAsync);
        }

        public static MemorySampler Start() => new();

        public async Task<(long Baseline, long PeakHeap, long PeakWorkingSet)> StopAsync()
        {
            await _stop.CancelAsync();
            await _sampling;
            Sample();
            return (_baseline, _peakHeap, _peakWorkingSet);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_stop.IsCancellationRequested)
                await StopAsync();
            _stop.Dispose();
        }

        private async Task SampleEveryTickAsync()
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
            try
            {
                do
                    Sample();
                while (await timer.WaitForNextTickAsync(_stop.Token));
            }
            catch (OperationCanceledException)
            {
                // Stopped.
            }
        }

        private void Sample()
        {
            using Process process = Process.GetCurrentProcess();
            _peakHeap = Math.Max(_peakHeap, GC.GetTotalMemory(forceFullCollection: false));
            _peakWorkingSet = Math.Max(_peakWorkingSet, process.WorkingSet64);
        }
    }
}

/// <summary>What the cost measurement found (Spec 084 §10).</summary>
internal sealed record VerificationCostReport(
    GeneratedHistory History,
    HistoryVerification Verification,
    TimeSpan Verify,
    long BaselineHeapBytes,
    long PeakHeapBytes,
    long PeakWorkingSetBytes,
    long AllocatedBytes)
{
    public string ToMarkdown()
    {
        HistorySizeScenario s = History.Scenario;
        var text = new StringBuilder();
        Line($"Scenario: {s.Tests} tests × {s.Environments} environments, {s.RunsPerWeekday} runs per weekday per environment, window {s.Window}, retainDays {s.RetainDays}, {s.Days} days, a late run every {s.LateRunEveryDays} days.");
        Line($"Machine: {Environment.OSVersion}, {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}, {Environment.ProcessorCount} cores, .NET {Environment.Version}.");
        Line("");
        Line("| Measure | Value |");
        Line("|---|---|");
        Line($"| Commits walked | {Verification.Commits} ({History.Runs} run files, {History.Compactions} compactions) |");
        Line($"| Compactions replayed | {Verification.Compactions}, of which {Verification.Rebuilt} matched a candidate replay (§4.3 step 5; {History.Rebuilt} rebuilt over a late run) |");
        Line($"| Result | {(Verification.Passed ? "Passed" : $"Failed, {Verification.Mismatches.Count} mismatches")} |");
        Line($"| Verify (fetch excluded) | {Minutes(Verify)} |");
        Line($"| Managed heap: before / peak (sampled every 50 ms) | {Mb(BaselineHeapBytes)} / {Mb(PeakHeapBytes)} |");
        Line($"| Peak working set (sampled, whole test process) | {Mb(PeakWorkingSetBytes)} |");
        Line($"| Allocated while verifying | {Mb(AllocatedBytes)} |");
        Line($"| Generation (not part of the cost) | {Minutes(History.Generation)} |");
        return text.ToString();

        void Line(string line) => text.Append(line).Append('\n');
    }

    private static string Mb(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1_000_000.0:0.0} MB");

    private static string Minutes(TimeSpan time) => string.Create(CultureInfo.InvariantCulture, $"{time.TotalMinutes:0.00} min ({time.TotalSeconds:0.0} s)");
}
