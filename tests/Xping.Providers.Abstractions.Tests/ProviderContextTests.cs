// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections;
using System.Reflection;
using Xping.Core.Runs;
using Xping.Providers.AzureDevOps;
using Xping.Providers.GitHub;
using Xping.Providers.GitLab;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.Abstractions.Tests;

public sealed class ProviderContextTests
{
    private const string Token = "ghp_secretsecretsecretsecretsecretsecret";

    // Every variable any adapter reads a credential from, all set to the same token.
    private static readonly FakeEnvironment WithTokens = new(
        ("GITHUB_ACTIONS", "true"),
        ("GITLAB_CI", "true"),
        ("TF_BUILD", "True"),
        ("GITHUB_SERVER_URL", "https://github.com"),
        ("CI_SERVER_URL", "https://gitlab.example"),
        ("SYSTEM_COLLECTIONURI", "https://dev.azure.com/acme/"),
        ("GITHUB_TOKEN", Token),
        ("CI_JOB_TOKEN", Token),
        ("XPING_GITLAB_TOKEN", Token),
        ("SYSTEM_ACCESSTOKEN", Token),
        ("XPING_HISTORY_TOKEN", Token));

    public static TheoryData<string> Adapters => ["GitHub", "GitLab", "AzureDevOps"];

    [Theory]
    [InlineData("https://github.com", true)]
    [InlineData("http://gitlab.internal:8080/", true)]
    [InlineData("ftp://github.com", false)]
    [InlineData("github.com", false)]
    [InlineData("/relative", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void MalformedValuesReadAsNull(string? value, bool read)
    {
        // TODO(spec 008 phase 2): SHAs and PR numbers, which only the full readers parse.
        Assert.Equal(read, ProviderValues.HttpUrl(value) is not null);
        Assert.Equal(read, new GitHubAdapter().ReadContext(new FakeEnvironment(("GITHUB_SERVER_URL", value ?? string.Empty))).Context.ServerUrl is not null);
    }

    [Theory]
    [MemberData(nameof(Adapters))]
    public void TokensNeverAppearInTheContext(string provider)
    {
        ICiProviderAdapter adapter = Adapter(provider);
        ProviderSecrets secrets = adapter.ReadSecrets(WithTokens);
        ProviderContext context = adapter.ReadContext(WithTokens).Context with { Tokens = secrets.Presence };

        Assert.Contains(Token, secrets.All);
        Assert.DoesNotContain(Token, Strings(context), StringComparer.Ordinal);
        Assert.DoesNotContain(Token, context.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Token, secrets.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheJobAttemptIsNeverEmpty()
    {
        var context = new ProviderContext { Provider = SessionCiProvider.GitLab, Event = RunEvent.Push };

        Assert.Equal("1", context.JobAttempt);
        Assert.Throws<ArgumentException>(() => context with { JobAttempt = " " });
    }

    [Fact]
    public void APullRequestNumberIsPositive() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new PullRequestRef { Number = 0 });

    [Fact]
    public void ALongTitleIsCutAtACodePointBoundary()
    {
        // A surrogate pair straddling the limit is dropped whole, never split.
        string title = new string('a', PullRequestRef.MaxTitleLength - 1) + "\U0001F600" + "tail";
        string description = new('b', PullRequestRef.MaxDescriptionLength + 10);

        var pr = new PullRequestRef { Number = 1, Title = title, Description = description };

        Assert.Equal(new string('a', PullRequestRef.MaxTitleLength - 1), pr.Title);
        Assert.Equal(PullRequestRef.MaxDescriptionLength, pr.Description!.Length);
    }

    [Theory]
    [InlineData(RunEvent.Push, "main", "main", true)]
    [InlineData(RunEvent.Scheduled, "main", "main", true)]
    [InlineData(RunEvent.Manual, "main", "main", true)]
    [InlineData(RunEvent.Push, "feature", "main", false)]
    [InlineData(RunEvent.Push, null, "main", null)]
    [InlineData(RunEvent.Push, "main", null, null)]
    [InlineData(RunEvent.PullRequest, "main", "main", false)]
    [InlineData(RunEvent.MergeQueue, "main", "main", false)]
    [InlineData(RunEvent.WorkflowRun, "main", "main", false)]
    [InlineData(RunEvent.Other, null, null, false)]
    public void ADefaultBranchRunNeedsBothBranchesKnownAndEqual(RunEvent runEvent, string? branch, string? defaultBranch, bool? expected)
    {
        var context = new ProviderContext
        {
            Provider = SessionCiProvider.GitHub,
            Event = runEvent,
            Branch = branch,
            DefaultBranch = defaultBranch,
        };

        Assert.Equal(expected, context.IsDefaultBranchRun);
    }

    private static ICiProviderAdapter Adapter(string provider) => provider switch
    {
        "GitHub" => new GitHubAdapter(),
        "GitLab" => new GitLabAdapter(),
        "AzureDevOps" => new AzureDevOpsAdapter(),
        _ => throw new ArgumentOutOfRangeException(nameof(provider)),
    };

    // Every string reachable from the context's public properties.
    private static List<string> Strings(object? value)
    {
        List<string> found = [];
        Walk(value, found, depth: 0);
        return found;
    }

    private static void Walk(object? value, List<string> found, int depth)
    {
        if (value is null || depth > 8)
            return;

        switch (value)
        {
            case string text:
                found.Add(text);
                return;
            case Uri uri:
                found.Add(uri.ToString());
                return;
            case IEnumerable items:
                foreach (object? item in items)
                    Walk(item, found, depth + 1);
                return;
        }

        Type type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || value is DateTimeOffset)
            return;

        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length == 0)
                Walk(property.GetValue(value), found, depth + 1);
        }
    }
}
