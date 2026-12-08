// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Tests;

public sealed class HistoryPathsTests
{
    [Fact]
    public void EveryCaseAndClassOfADeclarationSharesOneShard()
    {
        string shard = HistoryPaths.Shard("fp:pin");

        Assert.Matches("^stats/tests/[0-9a-f]{2}\\.json$", shard);
        Assert.Equal(shard, HistoryPaths.Shard("fp:pin#1,\"a\""));
        Assert.Equal(shard, HistoryPaths.Shard("fp:pin@Shop.SqlCartTests#2"));
        Assert.Equal(HistoryPaths.Shard("fqn:Shop.T.M"), HistoryPaths.Shard("fqn:Shop.T.M#case"));
    }

    [Fact]
    public void AFoldMarkerIsNamedAsItsRunFile()
    {
        Assert.Equal("stats/folded/abc-1-1-1e110b91.json", HistoryPaths.FoldMarker("runs/abc-1-1-1e110b91.json"));
        Assert.Throws<ArgumentException>(() => HistoryPaths.FoldMarker("stats/state.json"));
    }
}
