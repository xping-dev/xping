// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.History.Git;

namespace Xping.History.Tests.Git;

public sealed class HistoryRefGuardTests
{
    [Theory]
    [InlineData("main", "main", null)]
    [InlineData("release", "main", "release")]
    public void AHistoryRefEqualToTheDefaultOrCurrentBranchIsXPD043(string historyRef, string? defaultBranch, string? currentBranch)
    {
        Diagnostic? refused = HistoryRefGuard.Check(historyRef, defaultBranch, currentBranch);

        Assert.NotNull(refused);
        Assert.Equal(DiagnosticCodes.HistoryRefRefused, refused.Code);
        Assert.Equal(DiagnosticSeverity.Error, refused.Severity);
        Assert.Contains(historyRef, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("xping-history", "main", "feature")]
    [InlineData("xping-history", null, null)]
    [InlineData("Main", "main", null)]
    public void AnyOtherRefIsAllowed(string historyRef, string? defaultBranch, string? currentBranch) =>
        Assert.Null(HistoryRefGuard.Check(historyRef, defaultBranch, currentBranch));
}
