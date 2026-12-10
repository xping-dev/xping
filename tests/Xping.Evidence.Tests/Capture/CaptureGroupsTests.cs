// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Evidence.Capture;
using Xping.Evidence.Sessions;
using Xping.Session.Models.Runs;

namespace Xping.Evidence.Tests.Capture;

/// <summary>Recognizing and selecting capture groups (Spec 080 §6.1, §6.2).</summary>
public sealed class CaptureGroupsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("xping-groups-").FullName;
    private readonly List<Diagnostic> _diagnostics = [];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string At(string name) => Path.Combine(_folder, name);

    private string[] Select(RunContext? run, Func<string?, bool>? onLine = null) =>
        [.. SelectAll(run, onLine).Groups.Select(g => Path.GetFileName(g.Directory))];

    private CaptureSelection SelectAll(RunContext? run, Func<string?, bool>? onLine = null) =>
        CaptureGroups.Select(_folder, run, onLine ?? (_ => true), _diagnostics);

    [Fact]
    public void AGroupIsRecognizedByItsSummary()
    {
        CaptureSamples.Place("complete", At("a"));

        Assert.True(CaptureGroups.IsGroup(At("a")));
        Assert.Equal(3, CaptureGroups.Read(At("a"), _diagnostics)!.SessionFiles.Count);
        Assert.Empty(_diagnostics);
    }

    [Fact]
    public void ACoverageSummaryIsNotAGroup()
    {
        Directory.CreateDirectory(At("coverage"));
        File.Copy(Path.Combine(CaptureSamples.Directory, "coverage", "Summary.json"), Path.Combine(At("coverage"), "summary.json"));

        Assert.False(CaptureGroups.IsGroup(At("coverage")));
        Assert.Empty(Select(CaptureSamples.Run()));
        Assert.Empty(_diagnostics);
    }

    [Fact]
    public void AnEmptyGroupIsNeverSelected()
    {
        CaptureSamples.Place("cancelled", At("a"));

        Assert.Empty(Select(CaptureSamples.Run()));
        Assert.Empty(Select(null));
    }

    [Fact]
    public void ANewerMajorSkipsTheGroupWithXPD033()
    {
        CaptureSamples.Place("newer-major", At("a"));
        CaptureSamples.Place("complete", At("b"));

        Assert.Equal(["b"], Select(CaptureSamples.Run()));
        Diagnostic diagnostic = Assert.Single(_diagnostics);
        Assert.Equal(DiagnosticCodes.StoredSessionUnreadable, diagnostic.Code);
        Assert.Equal(At("a"), diagnostic.File);
    }

    [Fact]
    public void CiSelectsThisRunsGroups()
    {
        CaptureSamples.Place("complete", At("a"));
        CaptureSamples.Place("rerunning", At("b"));
        CaptureSamples.Place("complete", At("later"), summary: s => CaptureSamples.Attempt(s, 2));
        CaptureSamples.Place("complete", At("other"), summary: s => s["run"]!["runId"] = "999");
        CaptureSamples.Place("complete", At("provider"), summary: s => s["run"]!["provider"] = "gitLab");
        CaptureSamples.Place("complete", At("unknown"), summary: s => s["run"]!["provider"] = "newForge");
        CaptureSamples.Place("complete", At("runless"), summary: CaptureSamples.NoRun);
        CaptureSamples.Place("complete", At("unrecorded"), summary: s => s["run"]!.AsObject().Remove("runAttempt"));

        CaptureSelection selection = SelectAll(CaptureSamples.Run());

        Assert.Equal(["a", "b"], selection.Groups.Select(g => Path.GetFileName(g.Directory)));
        Assert.Equal(CaptureSelectionMode.ThisRun, selection.Mode);
        Assert.Equal(
            new Dictionary<SessionSkipReason, int>
            {
                [SessionSkipReason.AnotherRun] = 3,
                [SessionSkipReason.LaterAttempt] = 1,
                [SessionSkipReason.NoRunRecorded] = 1,
                [SessionSkipReason.AttemptNotRecorded] = 1,
            },
            selection.NotSelected);
    }

    [Fact]
    public void AnEarlierAttemptsGroupIsThisRuns()
    {
        CaptureSamples.Place("complete", At("a"));

        Assert.Equal(["a"], Select(CaptureSamples.Run(attempt: 2)));
    }

    [Fact]
    public void GroupsWithoutARunAreTheFallback()
    {
        CaptureSamples.Place("complete", At("old"), "2026-12-02T09:00:00Z", CaptureSamples.NoRun);
        CaptureSamples.Place("complete", At("new"), summary: CaptureSamples.NoRun);

        CaptureSelection selection = SelectAll(CaptureSamples.Run());

        Assert.Equal("new", Path.GetFileName(Assert.Single(selection.Groups).Directory));
        Assert.Equal(CaptureSelectionMode.Latest, selection.Mode);
        Assert.Empty(selection.NotSelected);
    }

    [Fact]
    public void GroupsWithoutARunAreNotReadInAReRun()
    {
        CaptureSamples.Place("complete", At("a"), summary: CaptureSamples.NoRun);

        CaptureSelection selection = SelectAll(CaptureSamples.Run(attempt: 2));

        Assert.Empty(selection.Groups);
        Assert.Equal(1, selection.NotSelected[SessionSkipReason.NoRunRecorded]);
    }

    [Fact]
    public void AnEmptyRunlessGroupAnchorsTheFallback()
    {
        CaptureSamples.Place("complete", At("old"), summary: CaptureSamples.NoRun);
        CaptureSamples.Place("cancelled", At("empty"), summary: CaptureSamples.NoRun);

        Assert.Empty(Select(CaptureSamples.Run()));
        Assert.Equal(["old"], Select(null));
    }

    [Fact]
    public void AnEmptyGroupOfThisRunStopsTheFallback()
    {
        CaptureSamples.Place("complete", At("old"), summary: CaptureSamples.NoRun);
        CaptureSamples.Place("cancelled", At("empty"));

        Assert.Empty(Select(CaptureSamples.Run()));
    }

    [Fact]
    public void ATextThatIsNotUnicodeSkipsTheGroupWithXPD033()
    {
        const string name = "headCommit";
        CaptureSamples.Place("complete", At("a"));
        string path = Path.Combine(At("a"), "summary.json");
        string json = File.ReadAllText(path);
        int value = json.IndexOf(name, StringComparison.Ordinal) + name.Length + 3;
        File.WriteAllText(path, json.Insert(value, "\\ud800"));

        Assert.Empty(Select(CaptureSamples.Run()));
        Assert.Equal(DiagnosticCodes.StoredSessionUnreadable, Assert.Single(_diagnostics).Code);
    }

    [Fact]
    public void LocallyGroupsWithinTwoMinutesAreChained()
    {
        // The sample runs for 161.78 s: "near" ends 2 minutes before "new" starts, "far" 3.
        CaptureSamples.Place("complete", At("new"), "2026-12-02T10:30:00Z");
        CaptureSamples.Place("complete", At("near"), "2026-12-02T10:25:18.220Z");
        CaptureSamples.Place("complete", At("far"), "2026-12-02T10:19:36Z");

        Assert.Equal(["near", "new"], Select(null));
    }

    [Fact]
    public void AGroupOffHeadsLineNeitherAnchorsNorJoins()
    {
        CaptureSamples.Place("complete", At("mine"));
        CaptureSamples.Place("complete", At("theirs"), "2026-12-02T10:16:00Z", s => s["headCommit"] = new string('b', 40));

        Assert.Equal(["mine"], Select(null, commit => commit != new string('b', 40)));
    }

    [Fact]
    public void AMissingFolderSelectsNothing() =>
        Assert.Empty(CaptureGroups.Select(At("absent"), null, _ => true, _diagnostics).Groups);
}
