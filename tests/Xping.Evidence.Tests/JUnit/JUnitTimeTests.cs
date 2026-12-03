// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Xping.Evidence.JUnit;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.JUnit;

/// <summary>Durations and times (Spec 020 §8).</summary>
public sealed class JUnitTimeTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-junit-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Theory]
    [InlineData("0.0018320", 18_320L)]
    [InlineData("2.5E-3", 25_000L)]
    [InlineData("1e-9", 0L)]
    [InlineData("-0", 0L)]
    [InlineData(" 1.5 ", 15_000_000L)]
    [InlineData("0", 0L)]
    public void ATimeIsReadInSeconds(string time, long ticks) =>
        Assert.Equal(TimeSpan.FromTicks(ticks), JUnitReader.Seconds(time));

    [Theory]
    [InlineData("")]
    [InlineData("1,234.5")]
    [InlineData("1,5")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("0x10")]
    [InlineData("1s")]
    public void AnUnreadableTimeIsAbsent(string time) => Assert.Null(JUnitReader.Seconds(time));

    [Theory]
    [InlineData("-1")]
    [InlineData("-0.001")]
    public void ANegativeTimeIsAbsent(string time) => Assert.Null(JUnitReader.Seconds(time));

    [Theory]
    [InlineData("1e306")]
    [InlineData("1e20")]
    public void AHugeTimeIsAbsentNotInfinite(string time) => Assert.Null(JUnitReader.Seconds(time));

    [Fact]
    public async Task UnreadableTimesInAReportAreAbsentWithoutADiagnostic()
    {
        ImportResult result = await JUnitSamples.ImportAsync("generic/gitlab.xml");
        TestSession session = Assert.Single(result.Sessions);

        Assert.Null(Assert.Single(JUnitSamples.Named(session, "has no classname")).Duration);
        Assert.Null(Assert.Single(JUnitSamples.Named(session, "panics")).Duration);
        Assert.Null(Assert.Single(JUnitSamples.Named(session, "fails and skips")).Duration);
        Assert.Equal([null, TimeSpan.FromMilliseconds(2.5)], JUnitSamples.Named(session, "renders v1.2 header").Select(e => e.Duration));
        Assert.DoesNotContain(result.Diagnostics, d => d.Message.Contains("time", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ASkippedTestHasNoDuration()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/times.xml");

        Assert.Null(Assert.Single(JUnitSamples.Named(session, "never ran")).Duration);

        // On a test that ran, 0 is a measurement rounded by the writer.
        Assert.Equal(TimeSpan.Zero, Assert.Single(JUnitSamples.Named(session, "quick test")).Duration);
    }

    [Fact]
    public async Task AnExpandedTestcaseHasNoDurationsOrStartTimes()
    {
        TestSession session = await JUnitSamples.SessionAsync("surefire/cart.xml");

        // One time for several runs: the writer doesn't say which it measured.
        Assert.All(JUnitSamples.Named(session, "totalIncludesTax"), e => Assert.Equal((null, null), (e.Duration, e.StartedAt)));
        Assert.All(JUnitSamples.Named(session, "failsOnceThenPasses"), e => Assert.Null(e.Duration));

        // A testcase with one run keeps its time.
        Assert.Equal(TimeSpan.FromMilliseconds(7), Assert.Single(JUnitSamples.Named(session, "pricedItem(int, String)[1]")).Duration);
    }

    [Fact]
    public async Task ATimestampWithoutAnOffsetIsAbsent()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/times.xml");
        TestSession logger = await JUnitSamples.SessionAsync("junitxml-logger/nunit4.xml");

        Assert.Equal(new DateTime(2026, 11, 30, 9, 0, 0, 250, DateTimeKind.Utc), Assert.Single(JUnitSamples.Named(session, "long test")).StartedAt);
        Assert.Null(Assert.Single(JUnitSamples.Named(session, "local time")).StartedAt);

        // JunitXml.TestLogger writes suite timestamps without an offset.
        Assert.Null(logger.StartedAt);
        Assert.Null(logger.EndedAt);
    }

    [Fact]
    public async Task TheSessionEndsWhenItsLastSuiteEnds()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/times.xml");

        // "slow" started first and ended last; "fast" started last. A suite with no testcase is no
        // leaf and doesn't count.
        Assert.Equal(new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc), session.StartedAt);
        Assert.Equal(new DateTime(2026, 11, 30, 9, 0, 10, DateTimeKind.Utc), session.EndedAt);
    }

    [Fact]
    public async Task SessionBoundsNeedEveryLeafSuite()
    {
        // A leaf suite without a timestamp, and one with a timestamp but no offset.
        TestSession gitlab = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        // A testcase outside any suite.
        TestSession outside = await JUnitSamples.SessionAsync("generic/outside-suite.xml");

        Assert.Equal((null, null), (gitlab.StartedAt, gitlab.EndedAt));
        Assert.Equal((null, null), (outside.StartedAt, outside.EndedAt));
    }

    [Fact]
    public async Task RepeatedTestcasesKeepTheirOwnTimes()
    {
        // Each repeated testcase is its own element with its own time. AnExpandedTestcaseHasNo
        // DurationsOrStartTimes comes with Surefire's flaky* and rerun* children (§7.1, phase 2).
        TestSession session = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        Assert.Equal(
            [TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(150)],
            JUnitSamples.Named(session, "retries the payment").Select(e => e.Duration));
    }

    [Fact]
    public async Task FiveThousandTestcasesImportWellUnderTheImportBudget()
    {
        StringBuilder xml = new("<testsuites>");
        for (int suite = 0; suite < 50; suite++)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<testsuite name=\"Acme.Shop.Tests.dll\" timestamp=\"2026-11-30T09:00:00Z\" time=\"1\">");
            for (int test = 0; test < 100; test++)
            {
                xml.Append(CultureInfo.InvariantCulture, $"<testcase classname=\"Acme.Shop.Tests.Class{suite}\" name=\"Test{test}(value: {test})\" time=\"0.001\">");
                if (test % 10 == 0)
                    xml.Append("<failure type=\"System.Exception\" message=\"boom\">at Acme.Shop.Tests.Class.Test() in /home/runner/work/acme/acme/Class.cs:line 1</failure>");
                xml.Append("<system-out>output</system-out></testcase>");
            }

            xml.Append("</testsuite>");
        }

        xml.Append("</testsuites>");
        string path = Path.Combine(_directory, "large.xml");
        await File.WriteAllTextAsync(path, xml.ToString(), TestContext.Current.CancellationToken);

        Stopwatch stopwatch = Stopwatch.StartNew();
        ImportResult result = await JUnitSamples.Importer.ImportAsync(path, JUnitSamples.Context(), TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.Equal(5_000, Assert.Single(result.Sessions).Executions.Count);

        // Q24's import stage is 3 s; one file must take a small part of it.
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"Took {stopwatch.Elapsed}.");
    }
}
