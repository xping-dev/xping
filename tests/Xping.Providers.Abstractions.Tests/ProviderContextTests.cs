// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections;
using System.Reflection;
using Xping.Core.Diagnostics;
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
    public void MalformedUrlsReadAsNull(string? value, bool read)
    {
        ProviderContextRead context = new GitHubAdapter().ReadContext(new FakeEnvironment(("GITHUB_SERVER_URL", value ?? string.Empty)));

        Assert.Equal(read, ProviderEnvironment.HttpUrl(value) is not null);
        Assert.Equal(read, context.Context.ServerUrl is not null);
        Assert.Equal(read, !context.Diagnostics.Single().Message.Contains("GITHUB_SERVER_URL", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef01234567", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF01234567", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("0123456789abcdef", null)]
    [InlineData("g123456789abcdef0123456789abcdef01234567", null)]
    [InlineData("", null)]
    public void MalformedShasReadAsNull(string value, string? expected)
    {
        ProviderContextRead read = new GitLabAdapter().ReadContext(new FakeEnvironment(("CI_COMMIT_SHA", value)));

        Assert.Equal(expected, ProviderEnvironment.ShaOf(value));
        Assert.Equal(expected, read.Context.CommitSha);
        Assert.Equal(expected is null, read.Diagnostics.Single().Message.Contains("CI_COMMIT_SHA", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("42", 42)]
    [InlineData(" 7 ", 7)]
    [InlineData("0", null)]
    [InlineData("-3", null)]
    [InlineData("+3", null)]
    [InlineData("4.0", null)]
    [InlineData("99999999999", null)]
    [InlineData("12abc", null)]
    public void MalformedPullRequestNumbersReadAsNull(string value, int? expected)
    {
        ProviderContextRead read = new GitLabAdapter().ReadContext(new FakeEnvironment(
            ("CI_PIPELINE_SOURCE", "merge_request_event"),
            ("CI_MERGE_REQUEST_IID", value)));

        Assert.Equal(expected, ProviderEnvironment.PositiveNumber(value));
        Assert.Equal(expected, read.Context.PullRequest?.Number);
        Assert.Equal(expected is null, read.Diagnostics.Single().Message.Contains("CI_MERGE_REQUEST_IID", StringComparison.Ordinal));
    }

    [Fact]
    public void XPD020ListsTheVariablesNeverTheirValues()
    {
        ProviderContextRead read = new GitHubAdapter().ReadContext(new FakeEnvironment(
            ("GITHUB_SHA", "not-a-sha-value"),
            ("GITHUB_SERVER_URL", "ftp://example")));

        Diagnostic diagnostic = Assert.Single(read.Diagnostics);
        Assert.Equal(DiagnosticCodes.ProviderContextIncomplete, diagnostic.Code);
        Assert.Contains("GITHUB_SHA", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("GITHUB_SERVER_URL", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("not-a-sha-value", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ftp://example", diagnostic.Message, StringComparison.Ordinal);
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
