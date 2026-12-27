// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Testing.Providers;

namespace Xping.Providers.GitLab.Tests.Secrets;

/// <summary>Which token does what on GitLab (Spec 049 §6), over the recorded pipelines with the tokens added.</summary>
public sealed class SecretsTests
{
    private const string JobToken = "glcbt-job";

    private readonly GitLabAdapter _adapter = new();

    [Fact]
    public void TheJobTokenReadsHistory()
    {
        ProviderSecrets secrets = Secrets("mr");

        Assert.Equal(JobToken, secrets.HistoryReader!.Token);
        Assert.Empty(secrets.RedactOnly);
    }

    [Fact]
    public void AForkPipelineInTheForkHasNoReadCredentialAndRedactsTheToken()
    {
        ProviderSecrets secrets = Secrets("mr-fork");

        Assert.Null(secrets.HistoryReader);
        Assert.Equal([JobToken], secrets.RedactOnly);
        Assert.Contains(JobToken, secrets.All);
    }

    [Theory]
    [InlineData("push-default")]
    [InlineData("tag")]
    [InlineData("schedule")]
    public void APushPipelineReadsWithTheJobToken(string fixture) =>
        Assert.Equal(JobToken, Secrets(fixture).HistoryReader!.Token);

    [Fact]
    public void AForkPipelineRunInTheParentReadsWithTheJobToken()
    {
        ProviderSecrets secrets = Secrets("mr-fork-parent");

        Assert.Equal(JobToken, secrets.HistoryReader!.Token);
        Assert.Empty(secrets.RedactOnly);
    }

    [Fact]
    public void TheJobTokenIsNeverTheApiToken()
    {
        FakeEnvironment env = Env("mr");

        Assert.Null(_adapter.ReadSecrets(env).Api);
        Assert.Equal(TokenPresence.None, _adapter.ReadContext(env).Context.Tokens);
    }

    private static FakeEnvironment Env(string fixture) =>
        FakeEnvironment.Fixture("gitlab", fixture).With(("CI_JOB_TOKEN", JobToken));

    private ProviderSecrets Secrets(string fixture) => _adapter.ReadSecrets(Env(fixture));
}
