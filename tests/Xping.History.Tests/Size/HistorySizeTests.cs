// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Testing;

namespace Xping.History.Tests.Size;

/// <summary>
/// The size generator of Spec 006 §12. The small scale runs with every test run; the full scale is a
/// manual step (<c>dotnet test --project tests/Xping.History.Tests -- --filter-method "*TheFullSizeEstimate" --explicit only</c>)
/// whose report goes to <c>artifacts/history-size.md</c> and into Spec 006 §12.1.
/// </summary>
public sealed class HistorySizeTests
{
    [Fact]
    public async Task TheSizeEstimateRuns()
    {
        HistorySizeScenario scenario = HistorySizeScenario.Small;

        HistorySizeReport report = await RunAsync(scenario);

        int weekdays = Enumerable.Range(0, scenario.Days).Count(d => new DateTime(2026, 1, 5).AddDays(d).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
        Assert.Equal(weekdays * scenario.RunsPerWeekday * scenario.Environments, report.RunFiles);
        Assert.Equal(scenario.Tests * scenario.Environments, report.Entries);
        Assert.Equal(scenario.DeclarationsRead * scenario.Environments, report.DeclarationEntries);
        Assert.Equal(0, report.ViewDiagnostics);
        Assert.InRange(report.RetainedRuns, report.PendingRuns + 1, report.RunFiles - 1);
        Assert.InRange(report.PendingRuns, 1, report.RetainedRuns);
        Assert.True(report.BloblessPackBytes < report.Depth1PackBytes, report.ToMarkdown());
        Assert.True(report.Depth1ShardBytes > 0 && report.Depth1RunBytes > 0 && report.CheckBlobBytes > 0, report.ToMarkdown());
        Assert.True(report.RepackedRepositoryBytes > report.Depth1PackBytes, report.ToMarkdown());
    }

    [Fact(Explicit = true)]
    public async Task TheFullSizeEstimate()
    {
        HistorySizeReport report = await RunAsync(HistorySizeScenario.Full);

        string markdown = report.ToMarkdown();
        string path = RepositoryPaths.Combine("artifacts", "history-size.md");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, markdown, TestContext.Current.CancellationToken);
        TestContext.Current.TestOutputHelper?.WriteLine(markdown);
    }

    [Fact(Explicit = true)]
    public async Task Experiment()
    {
        string[] modes = ["2dp", "3sig", "2sig", "1ms"];
        await Task.WhenAll(modes.Select(m => Task.Run(async () =>
        {
            TestPopulation.Mode.Value = m;
            HistorySizeReport report = await RunAsync(new HistorySizeScenario(1000, 3, 10, 100, 90, 120, 20));
            Directory.CreateDirectory(RepositoryPaths.Combine("artifacts"));
            await File.WriteAllTextAsync(RepositoryPaths.Combine("artifacts", "size-exp-" + m + ".md"), report.ToMarkdown());
        })));
    }

    private static async Task<HistorySizeReport> RunAsync(HistorySizeScenario scenario)
    {
        string root = Path.Combine(Path.GetTempPath(), "xping-history-size-" + Guid.NewGuid().ToString("N"));
        try
        {
            return await HistorySizeGenerator.RunAsync(scenario, root, TestContext.Current.CancellationToken);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                // Git marks object files read-only, which Directory.Delete refuses on Windows.
                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
