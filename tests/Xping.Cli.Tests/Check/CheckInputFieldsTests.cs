// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Check;
using Xping.Core.Changes;
using Xping.Core.Facts;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Tests.Check;

/// <summary><c>inputs</c> from the context and the change set (Spec 038 §4.7).</summary>
public sealed class CheckInputFieldsTests
{
    private const string MergeBase = "1111111111111111111111111111111111111111";
    private const string Head = "2222222222222222222222222222222222222222";

    private static readonly ProviderContext Pr = new()
    {
        Provider = SessionCiProvider.GitLab,
        Event = RunEvent.PullRequest,
        Repository = "acme/shop",
        RunId = "9",
        RunAttempt = 2,
        Branch = "feature",
        DiffBase = new DiffBase("3333333333333333333333333333333333333333", "develop"),
        PullRequest = new PullRequestRef { Number = 12, BaseBranch = "main", HeadBranch = "feature" },
    };

    private static readonly ChangeSet Changes = new(
        new ChangeRange(MergeBase, MergeBase, Head, ChangeMode.Commits, BaseSource.DiffBaseSha, "main", 0, []),
        [File("src/Cart.cs", FileRole.Production), File("tests/CartTests.cs", FileRole.Test), File("tests/OrderTests.cs", FileRole.Test)],
        [],
        CommitsComplete: true,
        [],
        HasUncommitted: false);

    private static ChangedFile File(string path, FileRole role) =>
        new(new SourceFilePair(path, null, FileChangeStatus.Modified, "csharp", "old", "new"), role);

    [Fact]
    public void InputsComeFromTheContextAndTheChangeSet()
    {
        CheckInputs inputs = CheckInputFields.WithChange(CheckInputFields.FromContext(Pr), Pr, explicitBase: null, Changes, Head);

        // provider, repository, event, run, pullRequest: the context.
        Assert.Equal(SessionCiProvider.GitLab, inputs.Provider);
        Assert.Equal("acme/shop", inputs.Repository);
        Assert.Equal(RunEvent.PullRequest, inputs.Event);
        Assert.Equal(new Xping.Core.Results.RunInput("9", 2), inputs.Run);
        Assert.Equal(new PullRequestInput(12, "main", "feature"), inputs.PullRequest);

        // base: M, and the PR's base branch; head: H and the context's branch; changes: the change set.
        Assert.Equal(new BaseInput(MergeBase, "main"), inputs.Base);
        Assert.Equal(new HeadInput(Head, "feature"), inputs.Head);
        Assert.Equal(new ChangeCounts(3, 2), inputs.Changes);
    }

    [Fact]
    public void TheBaseRefIsTheExplicitBaseThenThePullRequestThenTheDiffBase()
    {
        Assert.Equal("v2", CheckInputFields.WithChange(CheckInputs.Empty, Pr, "v2", Changes, Head).Base!.Ref);
        Assert.Equal("main", CheckInputFields.WithChange(CheckInputs.Empty, Pr, null, Changes, Head).Base!.Ref);
        Assert.Equal("develop", CheckInputFields.WithChange(CheckInputs.Empty, Pr with { PullRequest = null }, null, Changes, Head).Base!.Ref);
    }

    [Fact]
    public void WithoutAContextOnlyTheChangeSetAndHeadAreSet()
    {
        CheckInputs inputs = CheckInputFields.WithChange(CheckInputFields.FromContext(null), null, "main", Changes, Head);

        Assert.Null(inputs.Provider);
        Assert.Null(inputs.Run);
        Assert.Null(inputs.PullRequest);
        Assert.Equal(new BaseInput(MergeBase, "main"), inputs.Base);
        Assert.Equal(new HeadInput(Head), inputs.Head);
    }

    [Fact]
    public void ARunWithoutADiffHasNoBaseOrChanges()
    {
        CheckInputs inputs = CheckInputFields.WithChange(CheckInputFields.FromContext(Pr), Pr, null, changes: null, Head);

        Assert.Null(inputs.Base);
        Assert.Null(inputs.Changes);
        Assert.Equal(new HeadInput(Head, "feature"), inputs.Head);
    }

    [Fact]
    public void ARunWithoutARunIdHasNoRun() =>
        Assert.Null(CheckInputFields.FromContext(Pr with { RunId = null }).Run);
}
