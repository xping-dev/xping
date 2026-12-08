// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Stores;
using Xping.History.Tests.Stores;

namespace Xping.History.Tests.Git;

/// <summary>Every Spec 006 §14 store test against the git store, over a <c>file://</c> remote (Spec 026 §12).</summary>
public sealed class GitHistoryStoreContract : HistoryStoreContract, IAsyncDisposable
{
    private readonly GitFixture _fixture = new();
    private readonly Dictionary<IHistoryStore, HistoryRemote> _remotes = [];

    protected override Task<IHistoryStore> CreateAsync()
    {
        HistoryRemote remote = _fixture.Remote();
        IHistoryStore store = _fixture.Store(remote);
        _remotes[store] = remote;
        return Task.FromResult(store);
    }

    protected override Task<int> ChangesAsync(IHistoryStore store) => Task.FromResult(_remotes[store].Commits());

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();
}
