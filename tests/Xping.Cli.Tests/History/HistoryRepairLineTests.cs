// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.History;
using Xping.History.Verification;

namespace Xping.Cli.Tests.History;

/// <summary>The stdout line of a rollback (Spec 084 §7.3): only the parts the plan has.</summary>
public sealed class HistoryRepairLineTests
{
    private const string Target = "0123456789abcdef0123456789abcdef01234567";

    [Theory]
    [InlineData(1, 0, 0, 0, false, "Rolled back `xping-history` to 0123456: undid 1 commit.")]
    [InlineData(2, 3, 1, 0, false, "Rolled back `xping-history` to 0123456: undid 2 commits, kept 3 run files and 1 change file added since.")]
    [InlineData(1, 0, 2, 0, false, "Rolled back `xping-history` to 0123456: undid 1 commit, kept 2 change files added since.")]
    [InlineData(0, 0, 0, 2, false, "Rolled back `xping-history` to 0123456: removed 2 invalid files.")]
    [InlineData(1, 1, 0, 1, true, "Would roll back `xping-history` to 0123456: undid 1 commit, kept 1 run file added since, removed 1 invalid file.")]
    [InlineData(0, 0, 0, 0, true, "Would roll back `xping-history` to 0123456.")]
    public void TheLineNamesOnlyWhatTheRollbackDoes(int undone, int keptRuns, int keptChanges, int removed, bool dryRun, string expected)
    {
        HistoryRollbackPlan plan = new(Target, new Dictionary<string, string?>(), undone, keptRuns, keptChanges, removed);

        Assert.Equal(expected, HistoryRepairPipeline.RolledBackLine("xping-history", plan, dryRun));
    }
}
