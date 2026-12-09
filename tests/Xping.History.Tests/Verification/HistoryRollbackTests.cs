// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.History.Verification;
using static Xping.History.Tests.Fold.TestHistory;

namespace Xping.History.Tests.Verification;

/// <summary><see cref="HistoryRollback"/> (Spec 084 §4.5, §6 step 5): each plan, applied, verifies.</summary>
public sealed class HistoryRollbackTests
{
    private const string A = HistoryModels.AddsItem;
    private const string B = HistoryModels.RemovesItem;

    private static readonly string InvalidRun = "runs/" + new string('0', 40) + "-1-1-00000000.json";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RollbackPlanRestoresEditedAndDeletedFilesAndKeepsNewRuns()
    {
        HistoryLogBuilder log = await StandardAsync();
        string good = log.Tip;
        IReadOnlyDictionary<string, string> goodTree = await log.Log.TreeAsync(good, Ct);
        string edited = log.History.Runs[0];
        string deleted = log.History.Runs[1];
        log.TouchRun(edited);
        log.Files.Remove(deleted);
        string bad = log.Commit();
        string later = log.Append(Day(4), Pass(A));

        HistoryRollbackPlan plan = await PlanAsync(log);

        Assert.Equal(good, plan.Target);
        Assert.Equal(
            new Dictionary<string, string?> { [edited] = goodTree[edited], [deleted] = goodTree[deleted] },
            plan.Paths);
        Assert.Equal((2, 1, 0, 0), (plan.Undone, plan.KeptRuns, plan.KeptChanges, plan.Removed));

        string rollback = await ApplyAsync(log, plan);
        HistoryVerification verification = await log.VerifyAsync();
        Assert.True(verification.Passed);
        Assert.Equal(new HistoryRollbackSeen(rollback, good, bad, log.Commits[^2]), Assert.Single(verification.RolledBack));
        Assert.Contains(later, log.Files.Keys);
    }

    [Fact]
    public async Task RollbackPlanRemovesInvalidFiles()
    {
        HistoryLogBuilder log = await StandardAsync();
        string good = log.Tip;
        log.TouchRun(log.History.Runs[0]);
        log.Commit();
        log.Files[InvalidRun] = Encoding.UTF8.GetBytes("{}");
        log.Commit();

        HistoryRollbackPlan plan = await PlanAsync(log);

        Assert.Equal(good, plan.Target);
        Assert.Null(plan.Paths[InvalidRun]);
        Assert.Equal((2, 0, 1), (plan.Undone, plan.KeptRuns, plan.Removed));
        await ApplyAsync(log, plan);
        Assert.True((await log.VerifyAsync()).Passed);
    }

    [Fact]
    public async Task RollbackPlanRemovesAnInvalidFileAtTheTipAlone()
    {
        HistoryLogBuilder log = await StandardAsync();
        log.Files[InvalidRun] = Encoding.UTF8.GetBytes("{}");
        string tip = log.Commit();

        HistoryRollbackPlan plan = await PlanAsync(log);

        Assert.Equal(tip, plan.Target);
        Assert.Equal(new Dictionary<string, string?> { [InvalidRun] = null }, plan.Paths);
        Assert.Equal((0, 0, 1), (plan.Undone, plan.KeptRuns, plan.Removed));
        await ApplyAsync(log, plan);
        Assert.True((await log.VerifyAsync()).Passed);
    }

    [Fact]
    public async Task NoRollbackFromABadRoot()
    {
        // The root added runs without meta.json: no commit is good.
        var noMeta = new HistoryLogBuilder();
        noMeta.Files.Remove(HistoryPaths.Meta);
        noMeta.Append(Day(0), Pass(A));

        // The last good commit has no meta.json: it held no history files yet.
        var before = new HistoryLogBuilder();
        before.Files.Clear();
        before.Files["README.md"] = Encoding.UTF8.GetBytes("history\n");
        string readme = before.Commit();
        before.Files[InvalidRun] = Encoding.UTF8.GetBytes("{}");
        before.Commit();

        // The root added an invalid meta.json.
        var invalid = new HistoryLogBuilder();
        invalid.Files[HistoryPaths.Meta] = Encoding.UTF8.GetBytes("{}");
        invalid.Append(Day(0), Pass(B));
        string root = invalid.Tip;

        Assert.Equal("its first commit is already bad, so no commit is good", await RefusalAsync(noMeta));
        Assert.Equal($"the last good commit {readme[..7]} has no meta.json", await RefusalAsync(before));
        Assert.Equal($"the last good commit {root[..7]} has an invalid meta.json", await RefusalAsync(invalid));
    }

    [Fact]
    public async Task APassedVerificationIsNotRolledBack()
    {
        HistoryLogBuilder log = await StandardAsync();
        HistoryVerification verification = await log.VerifyAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => HistoryRollback.PlanAsync(log.Log, verification, Ct));
    }

    private static async Task<HistoryRollbackPlan> PlanAsync(HistoryLogBuilder log)
    {
        HistoryVerification verification = await log.VerifyAsync();
        Assert.False(verification.Passed);
        HistoryRollbackResult result = await HistoryRollback.PlanAsync(log.Log, verification, Ct);
        Assert.Null(result.Refusal);
        return result.Plan!;
    }

    private static async Task<string?> RefusalAsync(HistoryLogBuilder log)
    {
        HistoryVerification verification = await log.VerifyAsync();
        Assert.False(verification.Passed);
        HistoryRollbackResult result = await HistoryRollback.PlanAsync(log.Log, verification, Ct);
        Assert.Null(result.Plan);
        return result.Refusal;
    }

    // Commits the tip's files with the plan applied, as history repair builds it.
    private static async Task<string> ApplyAsync(HistoryLogBuilder log, HistoryRollbackPlan plan)
    {
        string[] blobs = [.. plan.Paths.Values.OfType<string>()];
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> contents = await log.Log.ReadBlobsAsync(blobs, Ct);
        foreach (KeyValuePair<string, string?> path in plan.Paths)
        {
            if (path.Value is { } blob)
                log.Files[path.Key] = contents[blob].ToArray();
            else
                log.Files.Remove(path.Key);
        }

        return log.Commit();
    }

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
}
