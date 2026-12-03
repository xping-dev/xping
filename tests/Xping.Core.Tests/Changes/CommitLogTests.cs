// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Changes;

namespace Xping.Core.Tests.Changes;

public sealed class CommitLogTests
{
    private static byte[] Log(params string[] tokens) => Encoding.UTF8.GetBytes(string.Join('\0', tokens) + "\0");

    [Fact]
    public void CommitsAreReadInGroupsOfFour()
    {
        IReadOnlyList<CommitInfo> commits = CommitLog.Parse(Log(
            "Ada@Example.com", "noreply@github.com", "Bob <BOB@example.com>\u001fno address\u001fCo <a> <c@x.io>", "Fix cart\n\nBody\n",
            "ada@example.com", "ada@example.com", "", "Second\n"))!;

        Assert.Equal(2, commits.Count);
        Assert.Equal("ada@example.com", commits[0].AuthorEmail);
        Assert.Equal("noreply@github.com", commits[0].CommitterEmail);
        Assert.Equal(["bob@example.com", "c@x.io"], commits[0].CoAuthorEmails);
        Assert.Equal("Fix cart\n\nBody", commits[0].Message);
        Assert.Empty(commits[1].CoAuthorEmails);
        Assert.Equal("Second", commits[1].Message);
    }

    [Fact]
    public void AnOddTokenCountGivesNoCommits()
    {
        Assert.Null(CommitLog.Parse(Log("a@x", "b@x", "")));
        Assert.Empty(CommitLog.Parse([])!);
    }

    [Fact]
    public void MessagesAreCutAtACodePointBoundary()
    {
        string pair = "\U0001F600";
        string message = new string('a', CommitLog.MaxMessageLength - 1) + pair + "tail";

        string cut = CommitLog.CutMessage(message);

        Assert.Equal(CommitLog.MaxMessageLength - 1, cut.Length);
        Assert.False(char.IsHighSurrogate(cut[^1]));
        Assert.Equal(CommitLog.MaxMessageLength, CommitLog.CutMessage(new string('a', 10_000)).Length);
        Assert.Equal("short", CommitLog.CutMessage("short  \n\n"));
    }

    [Fact]
    public void AnEmptyMessageKeepsItsCommit()
    {
        CommitInfo commit = Assert.Single(CommitLog.Parse(Log("a@x.io", "a@x.io", "", "\n"))!);

        Assert.Equal(string.Empty, commit.Message);
        Assert.Equal("a@x.io", commit.AuthorEmail);
    }
}
