// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;

namespace Xping.History.Tests.Stores;

public sealed class InMemoryHistoryStoreTests : HistoryStoreContract
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected override Task<IHistoryStore> CreateAsync() =>
        Task.FromResult<IHistoryStore>(new InMemoryHistoryStore(HistoryModels.Producer));

    protected override async Task<int> ChangesAsync(IHistoryStore store) =>
        await store.OpenAsync(Ct) is { } snapshot ? int.Parse(snapshot.Version, System.Globalization.CultureInfo.InvariantCulture) : 0;

    [Fact]
    public async Task MetaRecordsTheProducerAndTheClock()
    {
        var store = new InMemoryHistoryStore(HistoryModels.Producer, new FixedTime(HistoryModels.T0));
        await store.AppendRunAsync("runs/a.json", new byte[] { 1 }, Ct);

        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;
        HistoryRead<HistoryMeta> meta = HistoryJson.ReadMeta((await snapshot.ReadAsync(HistoryPaths.Meta, Ct))!.Value, HistoryPaths.Meta);

        Assert.Equal(HistoryModels.Meta(), meta.Value);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
