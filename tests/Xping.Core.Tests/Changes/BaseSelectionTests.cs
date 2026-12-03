// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;

namespace Xping.Core.Tests.Changes;

public sealed class BaseSelectionTests
{
    private const string Head = "1111111111111111111111111111111111111111";
    private const string PrHead = "2222222222222222222222222222222222222222";
    private const string Target = "3333333333333333333333333333333333333333";
    private const string DiffBase = "4444444444444444444444444444444444444444";

    private static readonly string[] MergeParents = [Target, PrHead];
    private static readonly string[] OneParent = [Target];

    private static ChangeRequest Ci(
        string? commitSha = Head, string? prHead = PrHead, string? diffBaseSha = DiffBase, string? diffBaseRef = null,
        bool mergeCommitPossible = true, bool diffExpected = true, string? explicitBase = null) =>
        new("/repo", ChangeMode.Commits, explicitBase, diffBaseSha, diffBaseRef, null, commitSha, prHead,
            diffExpected, mergeCommitPossible, AllowFetch: true);

    [Fact]
    public void NoBaseInputIsNull()
    {
        ChangeRequest push = Ci(prHead: null, diffBaseSha: null, mergeCommitPossible: false, diffExpected: false);

        Assert.Null(BaseSelection.Choose(push, Head, MergeParents));
        Assert.Null(BaseSelection.Choose(Ci(diffBaseSha: null), Head, OneParent));
    }

    [Fact]
    public void AnExplicitBaseWins()
    {
        Assert.Equal(BaseSource.Explicit, BaseSelection.Choose(Ci(explicitBase: "origin/main"), Head, MergeParents));
        ChangeRequest local = new("/repo", ChangeMode.WorkingTree, "main", null, null, null, null, null, false, false, false);
        Assert.Equal(BaseSource.Explicit, BaseSelection.Choose(local, Head, OneParent));
    }

    [Fact]
    public void FirstParentWinsOverEverything()
    {
        ChangeRequest record = Ci(explicitBase: "main") with { FirstParent = true };

        Assert.Equal(BaseSource.FirstParent, BaseSelection.Choose(record, Head, []));
    }

    [Fact]
    public void AProviderMergeCommitUsesItsFirstParent() =>
        Assert.Equal(BaseSource.ProviderMergeCommit, BaseSelection.Choose(Ci(), Head, MergeParents));

    [Fact]
    public void APrHeadThatIsAMergeIsNotTheProviderMerge() =>
        Assert.Equal(BaseSource.DiffBaseSha, BaseSelection.Choose(Ci(prHead: Head), Head, MergeParents));

    [Fact]
    public void AMergeGroupNeverUsesTheFirstParent() =>
        Assert.Equal(BaseSource.DiffBaseSha, BaseSelection.Choose(Ci(prHead: null, mergeCommitPossible: false), Head, MergeParents));

    [Fact]
    public void AGitLabMergeTrainUsesTheFirstParent() =>
        Assert.Equal(BaseSource.ProviderMergeCommit, BaseSelection.Choose(Ci(mergeCommitPossible: true), Head, MergeParents));

    [Fact]
    public void AHeadThatIsNotTheProviderCommitUsesTheDiffBase()
    {
        Assert.Equal(BaseSource.DiffBaseSha, BaseSelection.Choose(Ci(commitSha: Target), Head, MergeParents));
        Assert.Equal(BaseSource.DiffBaseSha, BaseSelection.Choose(Ci(commitSha: null), Head, MergeParents));
        Assert.Equal(BaseSource.DiffBaseSha, BaseSelection.Choose(Ci(), Head, OneParent));
    }

    [Fact]
    public void ARefOnlyDiffBaseUsesTheRemoteBranch() =>
        Assert.Equal(BaseSource.DiffBaseRef, BaseSelection.Choose(Ci(diffBaseSha: null, diffBaseRef: "main"), Head, OneParent));

    [Fact]
    public void LocalModeUsesOriginHead()
    {
        ChangeRequest local = new("/repo", ChangeMode.WorkingTree, null, null, null, null, null, null, false, false, false);

        Assert.Equal(BaseSource.OriginDefault, BaseSelection.Choose(local, Head, OneParent));
    }
}
