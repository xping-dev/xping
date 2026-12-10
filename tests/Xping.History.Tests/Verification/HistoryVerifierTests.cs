// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.History.Fold;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Verification;
using static Xping.History.Tests.Fold.TestHistory;

namespace Xping.History.Tests.Verification;

public sealed class HistoryVerifierTests
{
    private const string A = HistoryModels.AddsItem;
    private const string B = HistoryModels.RemovesItem;
    private const string Fp = HistoryModels.Fingerprinted;

    private static readonly string InvalidRun = "runs/" + new string('0', 40) + "-1-1-00000000.json";

    // ---- Breakdown acceptance ----

    [Fact]
    public async Task AnUntouchedHistoryPasses()
    {
        var log = new HistoryLogBuilder();
        foreach (string file in Directory.GetFiles(Path.Combine(HistoryModels.SamplesDirectory, "runs")).Order(StringComparer.Ordinal))
            log.Files[HistoryPaths.Runs + Path.GetFileName(file)] = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
        log.Commit();
        await log.CompactAsync(After(HistoryModels.T0.AddDays(3)));

        DateTimeOffset day = HistoryModels.T0.AddDays(4);
        log.Append(day, Pass(A), Pass(B));
        log.AppendChange(day.AddMinutes(10), Finding("XP001", 1, 1));
        log.Append(day.AddDays(1), Fail(A), Flaky(B));
        log.AppendChange(day.AddDays(1).AddMinutes(10));
        log.Append(day.AddDays(2), [Alias(A, Fp)], Pass(Fp));
        await log.CompactAsync(After(day.AddDays(2)), window: 5);
        log.Append(day.AddDays(3), Pass(Fp));
        log.Append(day.AddDays(4), Flaky(Fp), Pass(B));
        log.AppendChange(day.AddDays(4).AddMinutes(10), Finding("XP003", 0, 2));
        await log.CompactAsync(After(day.AddDays(4)), window: 3, retainDays: 3);
        log.Append(day.AddDays(5), Pass(Fp));
        await log.CompactAsync(After(day.AddDays(5)), window: 3, retainDays: 3);
        log.Append(day.AddDays(6), Pass(Fp));

        HistoryVerification verification = await log.VerifyAsync();

        Assert.Contains(log.History.State!.Aliases, a => a.From == A && a.To == Fp && a.Status == AliasStatus.Applied);
        Assert.NotNull(log.History.State!.PrunedBefore);
        Assert.Equal(2, log.History.State!.ChangeTotals?.Analyzed);
        Assert.Single(log.History.Changes);
        Assert.Empty(verification.Mismatches);
        Assert.True(verification.Passed);
        Assert.False(verification.NewerMajor);
        Assert.Null(verification.LastGood);
        Assert.Equal(log.Tip, verification.Verified);
        Assert.Equal(log.Commits.Count, verification.Commits);
        Assert.Equal(4, verification.Compactions);
        Assert.Equal(log.Files.Count, verification.Files);
        Assert.Empty(verification.RolledBack);
    }

    [Fact]
    public async Task ACommitEditingAnOldRunFileIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string run = log.History.Runs[0];
        string before = log.Tip;
        log.TouchRun(run);
        string bad = log.Commit();
        log.Append(Day(5), Pass(A));

        HistoryVerification verification = await log.VerifyAsync();

        Assert.False(verification.Passed);
        HistoryMismatch mismatch = Assert.Single(verification.Mismatches);
        Assert.Equal((bad, HistoryMismatchKind.Edited, run), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Equal($"Commit {bad[..7]} changed {run}; run and change files are never edited.", mismatch.Message);
        Assert.Equal(before, verification.LastGood);
    }

    [Fact]
    public async Task AHandEditedWindowDurationInAShardIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string shard = HistoryPaths.Shard(A);
        log.EditShard(shard, s => s with
        {
            Entries = [.. s.Entries.Select(e => e.Key == A ? e with { Window = [.. e.Window.Select(w => w with { DurationMs = w.DurationMs * 10 })] } : e)],
        });
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Stats, shard), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Equal($"Commit {bad[..7]} changed {shard} without a compaction.", mismatch.Message);
    }

    [Fact]
    public async Task AMalformedFileIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Files[InvalidRun] = await InvalidSampleAsync("run-truncated.json");
        log.Commit();

        HistoryVerification verification = await log.VerifyAsync();

        HistoryMismatch mismatch = Assert.Single(verification.Mismatches);
        Assert.Equal((null, HistoryMismatchKind.Invalid, InvalidRun), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.StartsWith($"{InvalidRun} is invalid: it is not valid JSON", mismatch.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSameHistoryGivesTheSameReport()
    {
        static async Task<HistoryLogBuilder> BuildAsync()
        {
            HistoryLogBuilder log = await StandardAsync();
            log.TouchRun(log.History.Runs[0]);
            log.Commit();
            log.Append(Day(4), Pass(A));
            await log.History.CompactAsync(After(Day(4)));
            log.EditState(s => s with { PrunedBefore = Day(1) });
            log.Commit();
            return log;
        }

        HistoryLogBuilder first = await BuildAsync();
        HistoryLogBuilder second = await BuildAsync();
        HistoryVerification[] reports = [await first.VerifyAsync(), await first.VerifyAsync(), await second.VerifyAsync()];

        Assert.All(reports, r => Assert.Equal(Summary(reports[0]), Summary(r)));
        Assert.All(reports, r => Assert.Equal(reports[0].Mismatches, r.Mismatches));
        Assert.Equal(2, reports[0].Mismatches.Count);
    }

    // ---- Each kind of edit ----

    [Fact]
    public async Task AForgedCompactionIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A));
        string shard = await ForgeCompactionAsync(log);
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Compaction, shard), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Equal(
            $"Compaction {bad[..7]} doesn't match its replay: {shard}, 1 entry differs; first {A} on {Env}: runs 6, replay 5.",
            mismatch.Message);
    }

    [Fact]
    public async Task AWrongPrunedBeforeIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A));
        await log.History.CompactAsync(After(Day(4)));
        log.EditState(s => s with { PrunedBefore = Day(1) });
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Compaction, HistoryPaths.State), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Contains("prunedBefore 2026-06-02T10:00:00.000Z, replay none", mismatch.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunDeletedOutsideACompactionIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string run = log.Append(Day(4), Pass(A));
        string bad = log.Commit(f => f.Remove(run));

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Deleted, run), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Equal($"Commit {bad[..7]} deleted {run} outside a compaction.", mismatch.Message);
    }

    [Fact]
    public async Task AnEditedChangeFileIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string change = log.AppendChange(Day(4), Finding("XP001", 1));
        ChangeFile stored = HistoryJson.ReadChange(log.Files[change], change).Value!;
        string bad = log.Commit(f => f[change] = HistoryJson.Write(stored with { Findings = [Finding("XP001", 2)] }));

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Edited, change), (mismatch.Commit, mismatch.Kind, mismatch.Path));
    }

    [Fact]
    public async Task AChangeFileDeletedOutsideACompactionIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string change = log.AppendChange(Day(4));
        string bad = log.Commit(f => f.Remove(change));

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Deleted, change), (mismatch.Commit, mismatch.Kind, mismatch.Path));
    }

    [Fact]
    public async Task AWrongPrunedRunsIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A));
        await log.History.CompactAsync(After(Day(4)), retainDays: 2);
        long pruned = log.History.State!.PrunedRuns;
        log.EditState(s => s with { PrunedRuns = s.PrunedRuns + 1 });
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.True(pruned > 0);
        Assert.Equal((bad, HistoryMismatchKind.Compaction, HistoryPaths.State), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Contains($"prunedRuns {pruned + 1}, replay {pruned}", mismatch.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWrongChangeTotalsIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.AppendChange(Day(1), Finding("XP001", 1));
        log.Append(Day(4), Pass(A));
        await log.History.CompactAsync(After(Day(4)), retainDays: 2);
        log.EditState(s => s with { ChangeTotals = s.ChangeTotals! with { Findings = [Finding("XP001", 2)] } });
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Compaction, HistoryPaths.State), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Contains("changeTotals 1 analyzed, 1 with findings", mismatch.Detail, StringComparison.Ordinal);
        Assert.Contains("XP001 2/0, replay 1 analyzed", mismatch.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFoldedChangeFileKeptIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string change = log.AppendChange(Day(1), Finding("XP003", 0, 1));
        byte[] content = log.Files[change];
        log.Append(Day(4), Pass(A));
        CompactionPlan plan = await log.History.CompactAsync(After(Day(4)), retainDays: 2);
        log.Files[change] = content;
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal([change], plan.FoldedChanges);
        Assert.Equal((bad, HistoryMismatchKind.Compaction, change), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.EndsWith($"{change}, kept, but the replay deletes it.", mismatch.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnInvalidChangeFileAtTheTipIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        ChangeFile change = NewChange(77, Day(4), Finding("XP001", 1));
        string misnamed = HistoryPaths.Change(Sha(78));
        log.Commit(f => f[misnamed] = HistoryJson.Write(change));

        HistoryVerification verification = await log.VerifyAsync();

        HistoryMismatch mismatch = Assert.Single(verification.Mismatches);
        Assert.Equal((null, HistoryMismatchKind.Invalid, misnamed), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Contains("the one its commitSha names", mismatch.Message, StringComparison.Ordinal);
        Assert.Equal(log.Tip, verification.LastGood);
    }

    [Fact]
    public async Task MetaChangedIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string bad = log.Commit(f => f[HistoryPaths.Meta] = HistoryJson.Write(HistoryModels.Meta() with { CreatedAt = Day(9) }));

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Meta, HistoryPaths.Meta), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Equal($"Commit {bad[..7]} changed meta.json.", mismatch.Message);
    }

    [Fact]
    public async Task StatsChangedWithoutStateIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string marker = log.Files.Keys.First(k => k.StartsWith(HistoryPaths.Folded, StringComparison.Ordinal));
        string bad = log.Commit(f => f.Remove(marker));

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Stats, marker), (mismatch.Commit, mismatch.Kind, mismatch.Path));
    }

    [Fact]
    public async Task AFileAddedInACompactionIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A));
        await log.History.CompactAsync(After(Day(4)));
        string added = log.History.Add(Day(5), Pass(A));
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Compaction, added), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.EndsWith($"{added}, added; the replay doesn't write it.", mismatch.Message, StringComparison.Ordinal);
    }

    // ---- Compactions ----

    [Theory]
    [InlineData("eligible")]
    [InlineData("before prunedBefore")]
    [InlineData("alias")]
    [InlineData("old change file")]
    public async Task ACompactionRebuiltOnANewerTipPasses(string landing)
    {
        var log = new HistoryLogBuilder();
        log.Append(Day(0), Pass(A));
        log.Append(Day(1), Pass(A));
        await log.CompactAsync(After(Day(1)), retainDays: 1);
        log.Append(Day(2), Pass(A));
        Assert.NotNull(log.History.State!.PrunedBefore);

        // Planned on this commit; a run lands before the compaction is committed on the new tip.
        DateTimeOffset now = After(Day(2));
        CompactionPlan plan = await HistoryCompaction.PlanAsync(
            log.History.Snapshot(),
            new HistoryOptions { Producer = HistoryModels.Producer, Window = 100, RetainDays = 1 },
            now,
            TestContext.Current.CancellationToken);
        _ = landing switch
        {
            "eligible" => log.Append(Day(1.5), Pass(B)),
            "before prunedBefore" => log.Append(Day(0.1), Pass(B)),
            "old change file" => log.AppendChange(Day(0.5), Finding("XP001", 1)),
            _ => log.Append(Day(2.5), [Alias(B, Fp)], Pass(Fp)),
        };
        log.Append(Day(2.6), Pass(B));

        foreach (KeyValuePair<string, ReadOnlyMemory<byte>?> change in plan.Changes())
        {
            if (change.Value is { } content)
                log.Files[change.Key] = content.ToArray();
            else
                log.Files.Remove(change.Key);
        }

        log.Commit();

        HistoryVerification verification = await log.VerifyAsync();

        Assert.Empty(verification.Mismatches);
        Assert.True(verification.Passed);
    }

    [Fact]
    public async Task ACompactionWithSubMillisecondNowReplays()
    {
        var log = new HistoryLogBuilder();
        log.Append(Day(0), Pass(A));
        await log.CompactAsync(After(Day(0)).AddTicks(4321), retainDays: 1);

        Assert.Equal(After(Day(0)), log.History.State!.CompactedAt);
        Assert.True((await log.VerifyAsync()).Passed);
    }

    [Fact]
    public async Task ACompactedAtInTheFutureIsReported()
    {
        var log = new HistoryLogBuilder();
        log.Append(Day(0), Pass(A));
        string bad = await log.CompactAsync(HistoryLogBuilder.Now.AddHours(2));

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Future, HistoryPaths.State), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Equal($"Compaction {bad[..7]} has compactedAt 2027-07-06T12:00:00.000Z, after this run.", mismatch.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACompactionThatCantBeReplayedIsReported(bool earliestTime)
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A));
        await log.History.CompactAsync(After(Day(4)));
        log.EditState(s => earliestTime ? s with { CompactedAt = DateTimeOffset.MinValue } : s with { RetainDays = int.MaxValue });
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Compaction, HistoryPaths.State), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.EndsWith("can't be replayed", mismatch.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("flakyRuns")]
    [InlineData("finalFailures")]
    [InlineData("runsSinceLastFailure")]
    [InlineData("firstSeen")]
    [InlineData("lastFailure")]
    [InlineData("window has")]
    [InlineData("not in the replay")]
    public async Task AForgedShardFieldIsNamed(string field)
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A));
        await log.History.CompactAsync(After(Day(4)));
        string shard = HistoryPaths.Shard(A);
        log.EditShard(shard, s => s with { Entries = Forge(s.Entries, field) });
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Compaction, shard), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Contains("1 entry differs; first " + A + " on ", mismatch.Detail, StringComparison.Ordinal);
        Assert.Contains(": " + field, mismatch.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AShardEntryTheReplayHasButTheStoreDropsIsNamed()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A), Pass(B));
        await log.History.CompactAsync(After(Day(4)));
        string shard = HistoryPaths.Shard(A);
        log.EditShard(shard, s => s with { Entries = [.. s.Entries.Where(e => e.Key != A)] });
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches, m => m.Path == shard);

        Assert.Equal(bad, mismatch.Commit);
        Assert.Contains(": missing, the replay has it", mismatch.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFoldedRunDroppedFromStateIsCounted()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A));
        await log.History.CompactAsync(After(Day(4)));
        int folded = 0;
        log.EditState(s =>
        {
            folded = s.Folded.Count;
            return s with { Folded = [.. s.Folded.Skip(1)] };
        });
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Compaction, HistoryPaths.State), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Contains($"folded has {folded - 1} runs, replay {folded}", mismatch.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStateDifferenceTheDetailCantNameIsDescribedAsAWhole()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A));
        await log.History.CompactAsync(After(Day(4)));
        log.EditState(s => s with { Folded = [.. s.Folded.Select((f, i) => i == 0 ? f with { StartedAt = f.StartedAt.AddSeconds(1) } : f)] });
        string bad = log.Commit();

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Compaction, HistoryPaths.State), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Equal($"{HistoryPaths.State}, differs from the replay", mismatch.Detail);
    }

    [Fact]
    public async Task AMergeCommitIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string bad = log.Merge(log.Commits[1]);

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Merge, (string?)null), (mismatch.Commit, mismatch.Kind, mismatch.Path));
        Assert.Equal($"Commit {bad[..7]} has 2 parents; history is linear.", mismatch.Message);
    }

    [Fact]
    public async Task NonHistoryFilesAreIgnored()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Commit(f => f["README.md"] = "# History\n"u8.ToArray());
        log.Commit(f => f["badge/xping.svg"] = "<svg/>"u8.ToArray());
        log.Commit(f => f["README.md"] = "# Our history\n"u8.ToArray());
        log.Append(Day(4), Pass(A));
        await log.CompactAsync(After(Day(4)));
        log.Commit(f => f.Remove("README.md"));

        HistoryVerification verification = await log.VerifyAsync();

        Assert.True(verification.Passed);
        Assert.Equal(log.Files.Count - 1, verification.Files);
    }

    // ---- Invalid files ----

    [Fact]
    public async Task DeletingAnInvalidFilePasses()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Files[InvalidRun] = await InvalidSampleAsync("run-unknown-outcome.json");
        log.Commit();
        log.Commit(f => f.Remove(InvalidRun));

        Assert.True((await log.VerifyAsync()).Passed);
    }

    [Fact]
    public async Task AnInvalidFileRemovedBeforeTheTipPasses()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Files[InvalidRun] = await InvalidSampleAsync("run-truncated.json");
        log.Append(Day(4), Pass(A));
        await log.CompactAsync(After(Day(4)));
        log.Commit(f => f.Remove(InvalidRun));
        log.Append(Day(5), Pass(A));

        Assert.True((await log.VerifyAsync()).Passed);
    }

    [Fact]
    public async Task AnInvalidFileAtTheTipFailsWithTheTipAsLastGood()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Files[InvalidRun] = await InvalidSampleAsync("run-commit-not-hex.json");
        log.Commit();

        HistoryVerification verification = await log.VerifyAsync();

        Assert.False(verification.Passed);
        Assert.Equal(HistoryMismatchKind.Invalid, Assert.Single(verification.Mismatches).Kind);
        Assert.Equal(log.Tip, verification.LastGood);
    }

    // ---- Rollback ----

    [Fact]
    public async Task ARevertedEditPasses()
    {
        HistoryLogBuilder log = await StandardAsync();
        string good = log.Tip;
        string run = log.History.Runs[0];
        byte[] original = log.Files[run];
        log.TouchRun(run);
        string bad = log.Commit();
        string revert = log.Commit(f => f[run] = original);

        HistoryVerification verification = await log.VerifyAsync();

        Assert.True(verification.Passed);
        Assert.Equal(new HistoryRollbackSeen(revert, good, bad, bad), Assert.Single(verification.RolledBack));
    }

    [Fact]
    public async Task ARollbackUndoesAForgedCompaction()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A));
        string good = log.Tip;
        SortedDictionary<string, byte[]> saved = log.Save();
        await ForgeCompactionAsync(log);
        string forged = log.Commit();
        log.Restore(saved);
        string rollback = log.Commit();

        HistoryVerification verification = await log.VerifyAsync();

        Assert.Empty(verification.Mismatches);
        Assert.Equal(new HistoryRollbackSeen(rollback, good, forged, forged), Assert.Single(verification.RolledBack));
    }

    [Fact]
    public async Task ARollbackKeepsLaterRuns()
    {
        HistoryLogBuilder log = await StandardAsync();
        string run = log.History.Runs[0];
        byte[] original = log.Files[run];
        log.TouchRun(run);
        log.Commit();
        string later = log.Append(Day(4), Pass(A));
        log.Commit(f => f[run] = original);
        await log.CompactAsync(After(Day(4)));

        HistoryVerification verification = await log.VerifyAsync();

        Assert.Empty(verification.Mismatches);
        Assert.Single(verification.RolledBack);
        Assert.Contains(log.History.State!.Folded, f => f.Path == later);
    }

    [Fact]
    public async Task ARollbackThatDropsANewRunIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        SortedDictionary<string, byte[]> saved = log.Save();
        log.TouchRun(log.History.Runs[0]);
        log.Commit();
        string later = log.Append(Day(4), Pass(A));
        log.Restore(saved);
        string bad = log.Commit();

        HistoryVerification verification = await log.VerifyAsync();

        Assert.False(verification.Passed);
        Assert.Empty(verification.RolledBack);
        Assert.Contains(verification.Mismatches, m => m.Commit == bad && m.Kind == HistoryMismatchKind.Deleted && m.Path == later);
    }

    [Fact]
    public async Task ARollbackToABadCommitIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.TouchRun(log.History.Runs[0]);
        string bad1 = log.Commit();
        log.Append(Day(4), Pass(A));
        SortedDictionary<string, byte[]> saved = log.Save();
        log.TouchRun(log.History.Runs[1]);
        string bad2 = log.Commit();
        log.Restore(saved);
        string bad3 = log.Commit();

        HistoryVerification verification = await log.VerifyAsync();

        Assert.Empty(verification.RolledBack);
        Assert.Equal([bad1, bad2, bad3], verification.Mismatches.Select(m => m.Commit));
        Assert.All(verification.Mismatches, m => Assert.Equal(HistoryMismatchKind.Edited, m.Kind));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARollbackKeepsTheFirstAddOfAReaddedPath(bool firstAdd)
    {
        HistoryLogBuilder log = await StandardAsync();
        string run = log.History.Runs[0];
        byte[] original = log.Files[run];
        log.TouchRun(run);
        log.Commit();
        string later = log.Append(Day(4), Pass(A));
        byte[] first = log.Files[later];
        log.Commit(f => f.Remove(later));
        log.Files[later] = first;
        log.TouchRun(later);
        log.Commit();
        log.Files[run] = original;
        if (firstAdd)
            log.Files[later] = first;
        log.Commit();

        HistoryVerification verification = await log.VerifyAsync();

        Assert.Equal(firstAdd, verification.Passed);
        Assert.Equal(firstAdd ? 1 : 0, verification.RolledBack.Count);
    }

    [Fact]
    public async Task DeletingStateOutsideARollbackIsReported()
    {
        HistoryLogBuilder log = await StandardAsync();
        string bad = log.Commit(f => f.Remove(HistoryPaths.State));

        HistoryMismatch mismatch = Assert.Single((await log.VerifyAsync()).Mismatches);

        Assert.Equal((bad, HistoryMismatchKind.Stats, HistoryPaths.State), (mismatch.Commit, mismatch.Kind, mismatch.Path));
    }

    [Fact]
    public async Task AnOversizedReplayIsAMismatch()
    {
        HistoryLogBuilder log = await StandardAsync();

        HistoryVerification verification = await HistoryVerifier.VerifyAsync(
            log.Log, log.Tip, null, HistoryLogBuilder.Now, maxFileBytes: 200, TestContext.Current.CancellationToken);

        Assert.False(verification.Passed);
        HistoryMismatch first = verification.Mismatches[0];
        Assert.Equal((log.Commits[2], HistoryMismatchKind.Compaction), (first.Commit, first.Kind));
        Assert.StartsWith(HistoryPaths.Shards, first.Path, StringComparison.Ordinal);
        Assert.Contains("the replay can't write", first.Detail, StringComparison.Ordinal);
        Assert.Contains("over the limit of 200 bytes", first.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommitsAfterARollbackAreJudgedAsUsual()
    {
        HistoryLogBuilder log = await StandardAsync();
        string run = log.History.Runs[0];
        byte[] original = log.Files[run];
        log.TouchRun(run);
        log.Commit();
        log.Commit(f => f[run] = original);
        log.TouchRun(log.History.Runs[1]);
        string bad = log.Commit();

        HistoryVerification verification = await log.VerifyAsync();

        Assert.Single(verification.RolledBack);
        Assert.Equal(bad, Assert.Single(verification.Mismatches).Commit);
        Assert.Equal(log.Commits[^2], verification.LastGood);
    }

    // ---- Result ----

    [Fact]
    public async Task AFileOfANewerMajorStopsWithNewerMajor()
    {
        HistoryLogBuilder log = await StandardAsync();
        string run = log.History.Runs[0];
        log.Files[InvalidRun] = Encoding.UTF8.GetBytes("{\"schemaVersion\":\"2.0\",\"kind\":\"run\"}\n");
        log.Commit();
        log.TouchRun(run);
        log.Commit();

        HistoryVerification verification = await log.VerifyAsync();

        Assert.True(verification.NewerMajor);
        Assert.False(verification.Passed);
        Assert.Null(verification.LastGood);
        Assert.Empty(verification.Mismatches);
        Assert.Equal(DiagnosticCodes.HistoryVersionUnsupported, Assert.Single(verification.Diagnostics).Code);
    }

    [Fact]
    public async Task VerificationStopsAtUpTo()
    {
        HistoryLogBuilder log = await StandardAsync();
        string snapshot = log.Tip;
        log.TouchRun(log.History.Runs[0]);
        log.Commit();

        HistoryVerification verification = await log.VerifyAsync(upTo: snapshot);

        Assert.True(verification.Passed);
        Assert.Equal(snapshot, verification.Verified);
        Assert.Equal(log.Commits.Count - 1, verification.Commits);
    }

    [Fact]
    public async Task AnUpToNotOnTheChainIsRewritten()
    {
        HistoryLogBuilder log = await StandardAsync();
        string other = log.Log.Add(new Dictionary<string, byte[]> { [HistoryPaths.Meta] = HistoryJson.Write(HistoryModels.Meta()) });

        HistoryVerification verification = await log.VerifyAsync(upTo: other);

        Assert.False(verification.Passed);
        Assert.Equal(0, verification.Commits);
        HistoryMismatch mismatch = Assert.Single(verification.Mismatches);
        Assert.Equal((other, HistoryMismatchKind.Rewritten), (mismatch.Commit, mismatch.Kind));
        Assert.Equal($"Commit {other[..7]} is not on the history ref any more; the ref was rewritten.", mismatch.Message);
    }

    [Fact]
    public async Task LastGoodIsTheParentOfTheFirstBadCommit()
    {
        HistoryLogBuilder log = await StandardAsync();
        string good = log.Tip;
        log.TouchRun(log.History.Runs[0]);
        log.Commit();
        log.TouchRun(log.History.Runs[1]);
        log.Commit();

        Assert.Equal(good, (await log.VerifyAsync()).LastGood);

        // A bad root leaves no good commit.
        var rootless = new HistoryLogBuilder();
        rootless.Files.Remove(HistoryPaths.Meta);
        rootless.Append(Day(0), Pass(A));
        HistoryVerification verification = await rootless.VerifyAsync();

        Assert.Equal(HistoryMismatchKind.Meta, Assert.Single(verification.Mismatches).Kind);
        Assert.Null(verification.LastGood);
    }

    [Fact]
    public void MismatchDiagnosticsAreCappedUnlessAll()
    {
        List<HistoryMismatch> mismatches =
        [
            .. Enumerable.Range(0, 15).Select(i => new HistoryMismatch("aaaaaaaaaa", HistoryMismatchKind.Edited, $"runs/{i:D2}.json", $"changed runs/{i:D2}.json")),
            .. Enumerable.Range(0, 120).Select(i => new HistoryMismatch($"c{i / 10:D9}", HistoryMismatchKind.Deleted, $"runs/{i:D3}.json", $"deleted runs/{i:D3}.json")),
        ];
        var verification = new HistoryVerification(false, false, "tip", null, 13, 0, 0, 0, mismatches, [], []);

        IReadOnlyList<Diagnostic> capped = verification.MismatchDiagnostics(all: false);
        IReadOnlyList<Diagnostic> all = verification.MismatchDiagnostics(all: true);

        Assert.Equal(101, capped.Count);
        Assert.Equal(10, capped.Count(d => d.Message.StartsWith("Commit aaaaaaa ", StringComparison.Ordinal)));
        Assert.Equal("… and 35 more mismatches.", capped[^1].Message);
        Assert.Equal(135, all.Count);
        Assert.All(all, d => Assert.Equal((DiagnosticCodes.HistoryMismatch, DiagnosticSeverity.Error), (d.Code, d.Severity)));
        Assert.Equal("runs/00.json", all[0].File);
    }

    [Fact]
    public async Task EachBlobIsParsedOnce()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Append(Day(4), Pass(A), Flaky(B));
        log.Append(Day(5), Fail(A));
        await log.CompactAsync(After(Day(5)), retainDays: 3);
        log.Append(Day(6), Pass(A));
        await log.CompactAsync(After(Day(6)), window: 2, retainDays: 3);
        log.Append(Day(7), Pass(A));
        var counting = new CountingLog(log.Log);

        HistoryVerification verification = await log.VerifyAsync(log: counting);

        Assert.True(verification.Passed);
        Assert.All(counting.Reads, r => Assert.Equal(1, r.Value));

        // Shards come from the replay, never from git.
        HashSet<string> shards = [];
        foreach (string commit in log.Commits)
        {
            IReadOnlyDictionary<string, string> tree = await log.Log.TreeAsync(commit, TestContext.Current.CancellationToken);
            shards.UnionWith(tree.Where(f => f.Key.StartsWith(HistoryPaths.Shards, StringComparison.Ordinal)).Select(f => f.Value));
        }

        Assert.NotEmpty(shards);
        Assert.DoesNotContain(counting.Reads.Keys, shards.Contains);
    }

    /// <summary>Appends and two compactions: every run folded and kept, no prune.</summary>
    private static async Task<HistoryLogBuilder> StandardAsync()
    {
        var log = new HistoryLogBuilder();
        log.Append(Day(0), Pass(A), Pass(B));
        log.Append(Day(1), Fail(A), Pass(B));
        await log.CompactAsync(After(Day(1)));
        log.Append(Day(2), Pass(A), Flaky(B));
        log.Append(Day(3), Pass(A));
        await log.CompactAsync(After(Day(3)));
        return log;
    }

    /// <summary>A real compaction of the pending runs with one count raised in A's entry; returns its shard.</summary>
    private static async Task<string> ForgeCompactionAsync(HistoryLogBuilder log)
    {
        await log.History.CompactAsync(After(Day(4)));
        string shard = HistoryPaths.Shard(A);
        log.EditShard(shard, s => s with
        {
            Entries = [.. s.Entries.Select(e => e.Key == A ? e with { Runs = e.Runs + 1, RunsSinceLastFailure = e.RunsSinceLastFailure + 1 } : e)],
        });
        log.EditState(s => s with { CompactedAt = s.CompactedAt.AddMinutes(-1) });
        return shard;
    }

    /// <summary>A's entry with one field changed, or a copy on an environment the replay doesn't have.</summary>
    private static List<StatsEntry> Forge(IReadOnlyList<StatsEntry> entries, string field)
    {
        if (field == "not in the replay")
            return [.. entries, entries.First(e => e.Key == A) with { EnvironmentKey = "forged" }];

        return [.. entries.Select(e => e.Key != A ? e : field switch
        {
            "flakyRuns" => e with { FlakyRuns = e.FlakyRuns + 1 },
            "finalFailures" => e with { FinalFailures = e.FinalFailures + 1 },
            "runsSinceLastFailure" => e with { RunsSinceLastFailure = e.RunsSinceLastFailure + 1 },
            "firstSeen" => e with { FirstSeen = e.FirstSeen.AddDays(-1) },
            "lastFailure" => e with { LastFailure = (e.LastFailure ?? Day(0)).AddDays(-1) },
            "window has" => e with { Window = [.. e.Window.Skip(1)] },
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, null),
        })];
    }

    private static Task<byte[]> InvalidSampleAsync(string name) =>
        File.ReadAllBytesAsync(Path.Combine(HistoryModels.SamplesDirectory, "invalid", name), TestContext.Current.CancellationToken);

    private static (bool, bool, string, string?, int, int, int, int) Summary(HistoryVerification v) =>
        (v.Passed, v.NewerMajor, v.Verified, v.LastGood, v.Commits, v.Compactions, v.Files, v.RolledBack.Count);

    /// <summary>A log that counts how often each blob is read.</summary>
    private sealed class CountingLog(IHistoryLog inner) : IHistoryLog
    {
        public Dictionary<string, int> Reads { get; } = new(StringComparer.Ordinal);

        public string ObjectFormat => inner.ObjectFormat;

        public Task<IReadOnlyList<HistoryCommit>> ChainAsync(string upTo, CancellationToken cancellationToken) =>
            inner.ChainAsync(upTo, cancellationToken);

        public Task<IReadOnlyDictionary<string, string>> TreeAsync(string commit, CancellationToken cancellationToken) =>
            inner.TreeAsync(commit, cancellationToken);

        public Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadBlobsAsync(IReadOnlyList<string> blobIds, CancellationToken cancellationToken)
        {
            foreach (string blob in blobIds)
                Reads[blob] = Reads.GetValueOrDefault(blob) + 1;
            return inner.ReadBlobsAsync(blobIds, cancellationToken);
        }
    }
}
