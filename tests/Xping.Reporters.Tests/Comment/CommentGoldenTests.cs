// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Results;
using Xping.Reporters.Comment;
using Xping.Reporters.Tests.Json;
using Xping.Session.Models.Runs;

namespace Xping.Reporters.Tests.Comment;

/// <summary>Every check result golden has a comment twin (Spec 035 §13).</summary>
public sealed class CommentGoldenTests
{
    private const string AzureDevOps = "azure-devops";

    private static readonly string[] AzureDevOpsTwins = ["problem2-hollowed", "hostile-claim"];

    public static TheoryData<string> Goldens() => [.. CheckResultSamples.All.Keys.Order(StringComparer.Ordinal)];

    public static TheoryData<string> AzureDevOpsGoldens() => [.. AzureDevOpsTwins];

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EachGoldenHasItsCommentTwin(string name)
    {
        string expected = File.ReadAllText(TwinPathOf(name, null), Encoding.UTF8);

        Assert.Equal(expected, Render(name, CiProvider.GitHub));
    }

    [Theory]
    [MemberData(nameof(AzureDevOpsGoldens))]
    public void EachAzureDevOpsTwinMatches(string name)
    {
        string expected = File.ReadAllText(TwinPathOf(name, AzureDevOps), Encoding.UTF8);

        Assert.Equal(expected, Render(name, CiProvider.AzureDevOps));
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void GitLabRendersGitHubsBytes(string name) =>
        Assert.Equal(Render(name, CiProvider.GitHub), Render(name, CiProvider.GitLab));

    [Fact]
    public void EveryCommentTwinHasAGolden()
    {
        string[] twins =
        [
            .. Directory.GetFiles(CheckResultSamples.Directory, "*.comment.md")
                .Select(path => Path.GetFileName(path)[..^".comment.md".Length])
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(
            CheckResultSamples.All.Keys.Concat(AzureDevOpsTwins.Select(name => name + "." + AzureDevOps)).Order(StringComparer.Ordinal),
            twins);
    }

    // Run by hand after a change to the layout or a golden; review the diff line by line.
    [Fact(Explicit = true)]
    public void RegenerateCommentGoldens()
    {
        foreach (string name in CheckResultSamples.All.Keys)
            File.WriteAllBytes(TwinPathOf(name, null), Utf8(Render(name, CiProvider.GitHub)));
        foreach (string name in AzureDevOpsTwins)
            File.WriteAllBytes(TwinPathOf(name, AzureDevOps), Utf8(Render(name, CiProvider.AzureDevOps)));
    }

    private static string Render(string name, CiProvider provider)
    {
        CheckResult result = CheckResultSamples.All[name];
        return CommentReport.Render(result, provider).Markdown;
    }

    private static byte[] Utf8(string text) => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);

    private static string TwinPathOf(string name, string? provider) =>
        Path.Combine(CheckResultSamples.Directory, name + (provider is null ? string.Empty : "." + provider) + ".comment.md");
}
