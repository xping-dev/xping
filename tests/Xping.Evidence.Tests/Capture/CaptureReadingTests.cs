// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.Evidence.JUnit;
using Xping.Evidence.Results;
using Xping.Evidence.Sessions;
using Xping.Evidence.Tests.Sessions;
using Xping.Session.Models;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Evidence.Tests.Capture;

/// <summary>Reading capture groups beside <c>--results</c>, config <c>results</c> and the store (Spec 080 §6.3, §6.4).</summary>
public sealed class CaptureReadingTests : IDisposable
{
    private const string Report = "out/report.xml";

    private static readonly string JUnit = RepositoryPaths.Combine("samples", "results", "junit", "generic", "basic.xml");

    private readonly string _root = Directory.CreateTempSubdirectory("xping-captures-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Captures => Path.Combine(_root, ".xping", "capture");

    private string StoreSessions => Path.Combine(_root, ".xping", "sessions");

    private string Place(string sample, string name, string? startedAt = null, Action<JsonObject>? summary = null, Action<JsonObject>? session = null) =>
        CaptureSamples.Place(sample, Path.Combine(Captures, name), startedAt, summary, session);

    private string PlaceReport(string relative = Report)
    {
        string path = Path.GetFullPath(Path.Combine(_root, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(JUnit, path);
        return path;
    }

    private static ResultReader Reader() => new(
        [SessionSamples.Importer, new JUnitImporter("0.0.0-test")], new SessionStoreReader(SessionSamples.Importer));

    private ImportContext Context(RunContext? run) => SessionSamples.Context() with { RepositoryRoot = _root, Run = run };

    // No --results: config patterns, anchored at the repository's root.
    private Task<ResultRead> ReadDefaultAsync(RunContext? run, params string[] config) =>
        ReadAsync(run, new ResultPatterns(config, _root, FromCommandLine: false));

    private Task<ResultRead> ReadResultsAsync(RunContext? run, params string[] results) =>
        ReadAsync(run, new ResultPatterns(results, _root, FromCommandLine: true));

    private async Task<ResultRead> ReadAsync(RunContext? run, ResultPatterns patterns, bool captureGroups = true)
    {
        ResultReader reader = Reader();
        ResultListing listing = await reader.ListAsync(patterns, _root, Path.Combine(_root, ".xping"), run, Ct, captureGroups);
        return await reader.ImportAsync(listing, Context(run), Ct);
    }

    // Where each read file was: its folder's name.
    private static string[] Folders(ResultRead read) =>
        [.. read.Inputs.Select(i => Path.GetFileName(Path.GetDirectoryName(i.File!)!)).Distinct()];

    private static string[] Codes(ResultRead read) => [.. read.Diagnostics.Select(d => d.Code)];

    private static string[] Executions(ResultRead read) =>
        [.. read.Inputs.SelectMany(i => i.Session.Executions).Select(e => e.Identity.Key).Distinct().Order(StringComparer.Ordinal)];

    private async Task<(DateTime First, DateTime Last)> StoreStartsAsync()
    {
        StoreSelection store = await new SessionStoreReader(SessionSamples.Importer).SelectAsync(StoreSessions, Context(null), Ct);
        return (store.Sessions.Min(s => s.StartedAt!.Value), store.Sessions.Max(s => s.StartedAt!.Value));
    }

    private static void Spans(JsonObject summary, DateTime from, DateTime to)
    {
        summary.Remove("headCommit");
        summary["startedAt"] = Utc(from);
        summary["endedAt"] = Utc(to);
    }

    private static string Utc(DateTime time) => time.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    [Fact]
    public async Task SelectedGroupsReplaceConfigResultsAndTheStore()
    {
        Place("complete", "a");
        StoreCases.Write("solution-run", StoreSessions);
        PlaceReport();

        ResultRead config = await ReadDefaultAsync(CaptureSamples.Run(), "out/*.xml");
        ResultRead store = await ReadDefaultAsync(CaptureSamples.Run());

        Assert.Equal(["a"], Folders(config));
        Assert.Equal(["a"], Folders(store));
        Assert.Equal(3, config.Files.Count);
        Assert.All(config.Files, f => Assert.Equal((EvidenceFormat.XpingSession, ResultFileState.Imported), (f.Format, f.State)));
        Assert.All(config.Files, f => Assert.StartsWith(".xping/capture/a/session-", f.Path, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReplacingConfigResultsIsXPD070()
    {
        Place("complete", "a");

        ResultRead config = await ReadDefaultAsync(CaptureSamples.Run(), "out/*.xml");
        ResultRead nothing = await ReadDefaultAsync(CaptureSamples.Run());
        StoreCases.Write("solution-run", StoreSessions);
        ResultRead store = await ReadDefaultAsync(CaptureSamples.Run());

        Assert.Contains("'out/*.xml'", Assert.Single(config.Diagnostics, d => d.Code == DiagnosticCodes.ResultsFromCaptureOnly).Message, StringComparison.Ordinal);
        Assert.Contains("session store", Assert.Single(store.Diagnostics, d => d.Code == DiagnosticCodes.ResultsFromCaptureOnly).Message, StringComparison.Ordinal);
        Assert.DoesNotContain(DiagnosticCodes.ResultsFromCaptureOnly, Codes(nothing));
    }

    [Fact]
    public async Task WithoutAGroupConfigResultsAreRead()
    {
        Place("complete", "other", summary: s => s["run"]!["runId"] = "999");
        Place("cancelled", "empty");
        PlaceReport();

        ResultRead read = await ReadDefaultAsync(CaptureSamples.Run(), "out/*.xml");

        Assert.Equal(["out"], Folders(read));
        Assert.DoesNotContain(DiagnosticCodes.ResultsFromCaptureOnly, Codes(read));
    }

    [Fact]
    public async Task OtherRunsAreXPD034()
    {
        Place("complete", "a");
        Place("complete", "other", summary: s => s["run"]!["runId"] = "999");

        Diagnostic diagnostic = Assert.Single(
            (await ReadDefaultAsync(CaptureSamples.Run())).Diagnostics, d => d.Code == DiagnosticCodes.StoredSessionsNotSelected);

        Assert.Equal(Captures, diagnostic.File);
        Assert.Contains("1 group in the capture folder", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("1 another run", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRunlessFallbackIsXPD035()
    {
        // Not a git repository, so only a group without a commit can be current.
        Place("complete", "a", summary: s =>
        {
            CaptureSamples.NoRun(s);
            s.Remove("headCommit");
        });

        ResultRead read = await ReadDefaultAsync(CaptureSamples.Run());

        Assert.Equal(["a"], Folders(read));
        Assert.Contains(DiagnosticCodes.StoredSessionsSelectedByTime, Codes(read));
    }

    [Fact]
    public async Task ResultsOptionReplacesEverything()
    {
        Place("complete", "a");
        PlaceReport();

        ResultRead read = await ReadResultsAsync(CaptureSamples.Run(), Report);

        Assert.Equal(["out"], Folders(read));
        Assert.DoesNotContain(DiagnosticCodes.ResultsFromCaptureOnly, Codes(read));
    }

    [Fact]
    public async Task CaptureReadsItsOwnFilesNotAGroup()
    {
        Place("complete", "a");
        PlaceReport();

        ResultRead read = await ReadAsync(
            CaptureSamples.Run(), new ResultPatterns(["out/*.xml"], _root, FromCommandLine: false), captureGroups: false);

        Assert.Equal(["out"], Folders(read));
    }

    [Fact]
    public async Task ANamedGroupIsReadWhole()
    {
        Place("complete", "a", summary: s => s["run"]!["runId"] = "999");

        ResultRead read = await ReadResultsAsync(CaptureSamples.Run(), ".xping/capture/a");

        Assert.Equal(3, read.Inputs.Count);
        Assert.Equal([DiagnosticCodes.TestsWithoutFingerprint], Codes(read).Distinct());
    }

    [Fact]
    public async Task ANamedCaptureFolderIsSelectedFrom()
    {
        Place("complete", "a");
        Place("complete", "other", summary: s => s["run"]!["runId"] = "999");

        Assert.Equal(["a"], Folders(await ReadResultsAsync(CaptureSamples.Run(), ".xping/capture")));
    }

    [Fact]
    public async Task AWalkReadsGroupsNotTheirFiles()
    {
        // What init's fan-in job downloads: a folder whose subfolders are groups.
        CaptureSamples.Place("complete", Path.Combine(_root, "sessions-in", "a"));
        CaptureSamples.Place("rerunning", Path.Combine(_root, "sessions-in", "leg", "b"), summary: s => s["run"]!["runId"] = "999");
        CaptureSamples.Place("cancelled", Path.Combine(_root, "sessions-in", "c"));
        PlaceReport("sessions-in/report.xml");

        ResultRead read = await ReadResultsAsync(CaptureSamples.Run(), "sessions-in");

        Assert.Equal(["sessions-in", "a", "b"], Folders(read));
        Assert.DoesNotContain(DiagnosticCodes.ResultFilesNotRecognized, Codes(read));
    }

    [Fact]
    public async Task AWalkOfXpingSelectsCaptureGroups()
    {
        Place("complete", "a");
        Place("complete", "other", summary: s => s["run"]!["runId"] = "999");

        ResultRead read = await ReadResultsAsync(CaptureSamples.Run(), ".");

        Assert.Equal(["a"], Folders(read));
        Assert.Contains(DiagnosticCodes.StoredSessionsNotSelected, Codes(read));
    }

    [Fact]
    public async Task NamingXpingReadsTheStoreAndTheGroups()
    {
        Place("complete", "a", summary: s => s.Remove("headCommit"));
        StoreCases.Write("solution-run", StoreSessions);

        Assert.Equal(["a", "sessions"], Folders(await ReadResultsAsync(null, ".xping")));
    }

    [Fact]
    public async Task StoreSessionsInsideAGroupsSpanAreDropped()
    {
        StoreCases.Write("solution-run", StoreSessions);
        ResultRead store = await ReadResultsAsync(null, ".xping");
        DateTime[] starts = [.. store.Inputs.Select(i => i.Session.StartedAt!.Value).Order()];
        Assert.True(starts.Length > 1);
        void Span(JsonObject summary, DateTime from)
        {
            summary.Remove("headCommit");
            summary["startedAt"] = Utc(from);
            summary["endedAt"] = Utc(starts[^1]);
        }

        Place("complete", "a", summary: s => Span(s, starts[^1]));
        Assert.Equal(starts.Length - 1, (await ReadResultsAsync(null, ".xping")).Inputs.Count(i => i.File!.Contains("sessions", StringComparison.Ordinal)));

        Place("complete", "a", summary: s => Span(s, starts[0]));
        Assert.Equal(["a"], Folders(await ReadResultsAsync(null, ".xping")));
        Assert.Equal(["a"], Folders(await ReadResultsAsync(null, ".xping", ".xping/capture/a")));
    }

    [Fact]
    public async Task AStoreRunInsideAnyGroupsSpanIsNotNewer()
    {
        // Two captures overlapped: the older one wrapped the store's run, the newer one ended before it.
        StoreCases.Write("solution-run", StoreSessions);
        (DateTime first, _) = await StoreStartsAsync();

        Place("complete", "older", summary: s => Spans(s, first.AddMinutes(-20), first.AddMinutes(20)));
        Place("complete", "newer", summary: s => Spans(s, first.AddMinutes(-15), first.AddMinutes(-14)));

        // The newer group ran the older one's tests again, so only it is left of the two.
        Assert.Equal(["newer"], Folders(await ReadDefaultAsync(null)));
    }

    [Fact]
    public async Task AGlobReadsAGroupsFilesAsFiles()
    {
        Place("complete", "a");

        ResultRead read = await ReadResultsAsync(CaptureSamples.Run(), ".xping/capture/**");

        Assert.Equal(3, read.Inputs.Count);
        Assert.Contains(DiagnosticCodes.ResultFilesNotRecognized, Codes(read));
    }

    [Fact]
    public async Task ALaterAttemptReplacesOnlyTheProjectsItReRan()
    {
        // Attempt 1 ran two projects; attempt 2 re-ran one of them.
        Place("rerunning", "1-cart");
        Place("rerunning", "1-price", session: s =>
        {
            JsonNode identity = s["executions"]![0]!["identity"]!;
            identity["key"] = "fqn:Price.Tests.A.B";
            identity["assembly"] = "Price.Tests";
        });
        Place("rerunning", "2-cart", summary: s => CaptureSamples.Attempt(s, 2), session: s => CaptureSamples.Attempt(s, 2));

        ResultRead read = await ReadDefaultAsync(CaptureSamples.Run(attempt: 2));

        Assert.Equal(["1-price", "2-cart"], Folders(read));
        Assert.Contains(
            "1 superseded by a newer attempt",
            Assert.Single(read.Diagnostics, d => d.Code == DiagnosticCodes.StoredSessionsNotSelected).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocallyChainedGroupsAreReadTogether()
    {
        void Local(JsonObject s) => s.Remove("headCommit");
        Place("complete", "1-old", "2026-12-02T10:15:00Z", Local);
        Place("rerunning", "2-new", "2026-12-02T10:19:00Z", Local);

        ResultRead read = await ReadDefaultAsync(null);

        // The newer group ran Total first: the older one's Total goes, its re-runs with it.
        Assert.Equal(["1-old", "2-new"], Folders(read));
        Assert.Equal(
            ["fqn:Shop.Tests.CartTests.Adds", "fqn:Shop.Tests.CartTests.Empties", "fqn:Shop.Tests.CartTests.Total"],
            Executions(read));
        Assert.Equal(2, read.Inputs.Count);
        Assert.Equal(1, read.Inputs.SelectMany(i => i.Session.Executions).Count(e => e.Identity.Key.EndsWith("Total", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ALocalGroupFromAnotherBranchIsNotRead()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("base", ("a.txt", "a"));
        string old = repo.Run("rev-parse", "HEAD");
        repo.Run("checkout", "-q", "-b", "other");
        repo.Commit("other", ("b.txt", "b"));
        string other = repo.Run("rev-parse", "HEAD");
        repo.Run("checkout", "-q", "main");
        repo.Commit("next", ("c.txt", "c"));
        string captures = Path.Combine(repo.Root, ".xping", "capture");
        CaptureSamples.Place("complete", Path.Combine(captures, "ancestor"), "2026-12-02T10:00:00Z", s => s["headCommit"] = old);
        CaptureSamples.Place("complete", Path.Combine(captures, "other"), "2026-12-02T10:01:00Z", s => s["headCommit"] = other);
        CaptureSamples.Place("complete", Path.Combine(captures, "none"), "2026-12-02T10:02:00Z", s => s.Remove("headCommit"));

        ResultListing listing = await Reader().ListAsync(
            new ResultPatterns([], repo.Root, FromCommandLine: false), repo.Root, Path.Combine(repo.Root, ".xping"), null, Ct);

        Assert.Equal("ancestor", Path.GetFileName(Assert.Single(Assert.Single(listing.Groups).Groups).Directory));
    }

    [Fact]
    public async Task LocallyTheNewerOfGroupAndStoreIsRead()
    {
        StoreCases.Write("solution-run", StoreSessions);
        (_, DateTime last) = await StoreStartsAsync();

        Place("complete", "a", summary: s => Spans(s, last.AddMinutes(1), last.AddMinutes(2)));
        Assert.Equal(["a"], Folders(await ReadDefaultAsync(null)));

        Place("complete", "a", summary: s => Spans(s, last.AddHours(-1), last.AddSeconds(-1)));
        Assert.Equal(["sessions"], Folders(await ReadDefaultAsync(null)));

        Directory.Delete(StoreSessions, recursive: true);
        Assert.Equal(["a"], Folders(await ReadDefaultAsync(null)));
    }

    [Fact]
    public async Task ARunRightAfterACaptureIsNewerThanIt()
    {
        // The capture wrote the store's first session; the last started once it was over, close
        // enough to chain with it.
        StoreCases.Write("solution-run", StoreSessions);
        (DateTime first, DateTime last) = await StoreStartsAsync();
        Assert.True(first < last);

        Place("complete", "a", summary: s => Spans(s, first, last.AddSeconds(-1)));
        ResultRead read = await ReadDefaultAsync(null);

        Assert.Equal(["sessions"], Folders(read));
        Assert.Equal(last, Assert.Single(read.Inputs).Session.StartedAt);
    }

    [Fact]
    public async Task OneNameInTwoProjectsIsTwoTests()
    {
        void Local(JsonObject s) => s.Remove("headCommit");
        Place("rerunning", "1-cart", "2026-12-02T10:15:00Z", Local);
        Place("rerunning", "2-price", "2026-12-02T10:16:00Z", Local, s => s["executions"]![0]!["identity"]!["assembly"] = "Price.Tests");
        Place("rerunning", "3-leg", "2026-12-02T10:17:00Z", Local, s => s["environment"]!["key"] = "linux-x64/job:ci.yml:test/leg:b");
        Assert.Equal(["1-cart", "2-price", "3-leg"], Folders(await ReadDefaultAsync(null)));

        // Without an assembly, nothing says it is another test.
        Place("rerunning", "4-bare", "2026-12-02T10:18:00Z", Local, s => s["executions"]![0]!["identity"]!.AsObject().Remove("assembly"));
        Assert.Equal(["3-leg", "4-bare"], Folders(await ReadDefaultAsync(null)));
    }

    [Fact]
    public async Task AnUnreadableSessionCostsOnlyItself()
    {
        string group = Place("complete", "a");
        string broken = Directory.GetFiles(group, "session-*.json.gz").Order(StringComparer.Ordinal).First();
        await File.WriteAllTextAsync(broken, "not a session", Ct);

        ResultRead read = await ReadDefaultAsync(CaptureSamples.Run());

        Assert.False(read.HasErrors);
        Assert.Equal(2, read.Inputs.Count);
        Assert.Equal(broken, Assert.Single(read.Diagnostics, d => d.Code == DiagnosticCodes.StoredSessionUnreadable).File);
        Assert.Equal(1, read.Files.Count(f => f.State == ResultFileState.Failed));
    }

    [Fact]
    public async Task AFileAndItsGroupAreReadOnce()
    {
        string file = PlaceReport();
        RunContext run = CaptureSamples.Run();
        ImportResult imported = await new JUnitImporter("0.0.0-test").ImportAsync(file, Context(run), Ct);
        string group = Place("cancelled", "a");
        await File.WriteAllBytesAsync(
            Path.Combine(group, "session-0639318033010000000-00000001.json.gz"),
            SessionSamples.Gzip(Encoding.UTF8.GetBytes(SessionDocument.Write(Assert.Single(imported.Sessions)))),
            Ct);

        ResultRead read = await ReadResultsAsync(run, Report, ".xping/capture/a");
        TestRun assembled = RunAssembler.Assemble(read.Inputs).Run;

        Assert.Equal(2, read.Inputs.Count);
        TestSession session = Assert.Single(assembled.Sessions);
        Assert.Equal(imported.Sessions[0].Executions.Count, session.Executions.Count);
    }
}
