// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Runs;
using Xping.History.Stores;
using Xping.Providers;
using Xping.Providers.AzureDevOps;
using Xping.Providers.Comments;
using Xping.Providers.GitHub;
using Xping.Providers.GitLab;
using Xping.Testing;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Tests.History;

/// <summary>Who may read and write history, and with which credential (Spec 026 §4, §7, §12).</summary>
public sealed class HistoryStoresTests : IDisposable
{
    private const string Ref = "xping-history";
    private const string Jwt = "eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ4In0.c2lnbmF0dXJl";

    // An Entra access token: a JWT too, with another issuer and subject.
    private const string EntraJwt = "eyJ0eXAiOiJKV1QifQ.eyJpc3MiOiJlbnRyYSJ9.ZW50cmFTaWduYXR1cmU";

    private readonly HistoryStores _stores = new(new GitRunner(), TimeProvider.System);
    private readonly TempGitRepo _repo = TempGitRepo.Init();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _repo.Dispose();

    [Fact]
    public void APullRequestContextRefusesToWrite()
    {
        ProviderResolution provider = GitHub(Context(RunEvent.PullRequest, branch: "feature") with
        {
            PullRequest = new PullRequestRef { Number = 3, BaseBranch = "main", IsFork = false },
        });

        HistoryStoreOpening opening = _stores.OpenForWrite(provider, Ref, _repo.Root, Ct);

        Assert.Null(opening.Store);
        Assert.Equal(HistoryRefusalKind.WriteUnavailable, opening.Refusal!.Kind);
        Assert.Equal(CapabilityReason.NotDefaultBranch, opening.Refusal.Reason);
        Assert.Null(opening.Refusal.ExitCode);
    }

    [Fact]
    public void AnUnknownDefaultBranchRefusesToWrite()
    {
        HistoryStoreOpening opening = _stores.OpenForWrite(GitHub(Context(RunEvent.Push, branch: "main") with { DefaultBranch = null }), Ref, _repo.Root, Ct);

        Assert.Equal(CapabilityReason.DefaultBranchUnknown, opening.Refusal!.Reason);
    }

    [Fact]
    public void AWriteWithoutTheHistoryTokenIsRefused()
    {
        ProviderSecrets secrets = new(new VcsCredential("ghs_job"), null, new VcsCredential("ghs_job"), []);

        HistoryStoreOpening opening = _stores.OpenForWrite(Resolve(new GitHubAdapter(), Context(RunEvent.Push, "main"), secrets), Ref, _repo.Root, Ct);

        Assert.Equal(CapabilityReason.NoToken, opening.Refusal!.Reason);
        Assert.Contains("XPING_HISTORY_TOKEN", opening.Refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesNeverUseTheApiOrJobToken()
    {
        ProviderSecrets secrets = new(new VcsCredential("ghs_job"), new VcsCredential("ghp_writer"), new VcsCredential("ghs_job"), []);

        HistoryStoreOpening opening = _stores.OpenForWrite(Resolve(new GitHubAdapter(), Context(RunEvent.Push, "main"), secrets), Ref, _repo.Root, Ct);
        await using IAsyncDisposable? store = opening.Store as IAsyncDisposable;

        Assert.NotNull(opening.Store);
        Assert.Null(opening.Remote!.Read);
        Assert.Equal(GitCredential.Basic("x-access-token", "ghp_writer").Header, opening.Remote.Write!.Header);
    }

    [Fact]
    public async Task AReadNeverHoldsTheWriterToken()
    {
        ProviderSecrets secrets = new(new VcsCredential("ghs_job"), new VcsCredential("ghp_writer"), new VcsCredential("ghs_job"), []);

        HistoryStoreOpening opening = _stores.OpenForRead(Resolve(new GitHubAdapter(), Context(RunEvent.Push, "main"), secrets), Ref, _repo.Root, local: false, Ct);
        await using IAsyncDisposable? store = opening.Store as IAsyncDisposable;

        Assert.Equal(new Uri("https://github.com/acme/widgets.git"), opening.Remote!.Url);
        Assert.Equal(GitCredential.Basic("x-access-token", "ghs_job").Header, opening.Remote.Read!.Header);
        Assert.Null(opening.Remote.Write);
    }

    [Fact]
    public async Task TheHeaderFormOfTheTokenIsRedacted()
    {
        const string token = "ghs_redactedHeaderForm42";
        ProviderSecrets secrets = new(null, null, new VcsCredential(token), []);

        HistoryStoreOpening opening = _stores.OpenForRead(Resolve(new GitHubAdapter(), Context(RunEvent.Push, "main"), secrets), Ref, _repo.Root, local: false, Ct);
        await using IAsyncDisposable? store = opening.Store as IAsyncDisposable;
        string header = Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token));

        Assert.DoesNotContain(header, Redaction.Scrub("git said " + header), StringComparison.Ordinal);
    }

    // The writers Spec 010 §11.2 chose (GitHub App installation token, GitLab project access token,
    // Azure DevOps Entra token) and the readers it ran (§11.4 P1–P3); a PAT still works on Azure DevOps.
    [Theory]
    [InlineData("github", "ghs_job", "ghs_appInstallation", "Basic x-access-token:ghs_job", "Basic x-access-token:ghs_appInstallation")]
    [InlineData("gitlab", "glcbt-job", "glpat-projectAccess", "Basic gitlab-ci-token:glcbt-job", "Basic oauth2:glpat-projectAccess")]
    [InlineData("azure-entra", Jwt, EntraJwt, "Bearer " + Jwt, "Bearer " + EntraJwt)]
    [InlineData("azure-pat", "pat0123456789", "pat9876543210", "Basic :pat0123456789", "Basic :pat9876543210")]
    public async Task TheCredentialFormFollowsTheProvider(string provider, string reader, string writer, string readForm, string writeForm)
    {
        (ICiProviderAdapter adapter, ProviderContext context) = provider switch
        {
            "github" => ((ICiProviderAdapter)new GitHubAdapter(), Context(RunEvent.Push, "main")),
            "gitlab" => (new GitLabAdapter(), Context(RunEvent.Push, "main") with { Provider = SessionCiProvider.GitLab, ServerUrl = new Uri("https://gitlab.com") }),
            _ => (new AzureDevOpsAdapter(), Context(RunEvent.Push, "main") with
            {
                Provider = SessionCiProvider.AzureDevOps,
                ServerUrl = new Uri("https://dev.azure.com/acme/"),
                Repository = "acme/Fabrikam/widgets",
            }),
        };
        ProviderResolution resolution = Resolve(adapter, context, new ProviderSecrets(null, new VcsCredential(writer), new VcsCredential(reader), []));

        HistoryStoreOpening read = _stores.OpenForRead(resolution, Ref, _repo.Root, local: false, Ct);
        HistoryStoreOpening write = _stores.OpenForWrite(resolution, Ref, _repo.Root, Ct);
        await using IAsyncDisposable? readStore = read.Store as IAsyncDisposable;
        await using IAsyncDisposable? writeStore = write.Store as IAsyncDisposable;

        Assert.Equal("Authorization: " + Encode(readForm), read.Remote!.Read!.Header);
        Assert.Equal("Authorization: " + Encode(writeForm), write.Remote!.Write!.Header);
    }

    [Theory]
    [InlineData("main", "feature")]
    [InlineData("release", "release")]
    public void AHistoryRefEqualToTheDefaultOrCurrentBranchIsXPD043InCi(string historyRef, string branch)
    {
        HistoryStoreOpening read = _stores.OpenForRead(GitHub(Context(RunEvent.Push, branch)), historyRef, _repo.Root, local: false, Ct);

        Assert.Equal(HistoryRefusalKind.RefRefused, read.Refusal!.Kind);
        Assert.Equal(ExitCodes.InputError, read.Refusal.ExitCode);
        Assert.Equal(DiagnosticCodes.HistoryRefRefused, Assert.Single(read.Diagnostics).Code);
    }

    [Fact]
    public void AWriteToTheDefaultBranchIsXPD043()
    {
        HistoryStoreOpening write = _stores.OpenForWrite(GitHub(Context(RunEvent.Push, "main")), "main", _repo.Root, Ct);

        Assert.Equal(HistoryRefusalKind.RefRefused, write.Refusal!.Kind);
        Assert.Equal(DiagnosticCodes.HistoryRefRefused, Assert.Single(write.Diagnostics).Code);
    }

    [Fact]
    public void AHistoryRefEqualToTheDefaultOrCurrentBranchIsXPD043Locally()
    {
        _repo.Commit("first", ("a.txt", "a"));
        _repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");
        _repo.Run("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        _repo.Run("checkout", "-q", "-b", "work");

        HistoryStoreOpening asDefault = _stores.OpenForRead(Local(), "main", _repo.Root, local: true, Ct);
        HistoryStoreOpening asCurrent = _stores.OpenForRead(Local(), "work", _repo.Root, local: true, Ct);

        Assert.Equal(DiagnosticCodes.HistoryRefRefused, Assert.Single(asDefault.Diagnostics).Code);
        Assert.Contains("default branch", asDefault.Refusal!.Message, StringComparison.Ordinal);
        Assert.Equal(DiagnosticCodes.HistoryRefRefused, Assert.Single(asCurrent.Diagnostics).Code);
        Assert.Contains("being built", asCurrent.Refusal!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APullRequestHeadBranchNamedLikeTheRefIsNotRefused()
    {
        ProviderContext context = Context(RunEvent.PullRequest, branch: Ref) with
        {
            PullRequest = new PullRequestRef { Number = 3, BaseBranch = "main", HeadBranch = Ref, IsFork = true },
        };

        HistoryStoreOpening opening = _stores.OpenForRead(GitHub(context), Ref, _repo.Root, local: false, Ct);
        await using IAsyncDisposable? store = opening.Store as IAsyncDisposable;

        Assert.Null(opening.Refusal);
        Assert.NotNull(opening.Store);
    }

    [Fact]
    public void VerifyOutsideCiIsRefused()
    {
        HistoryStoreOpening opening = _stores.OpenForVerify(Local(), Ref, _repo.Root, Ct);

        Assert.Equal(HistoryRefusalKind.NotInCi, opening.Refusal!.Kind);
        Assert.Equal(ExitCodes.InputError, opening.Refusal.ExitCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkOrSameRepoPullRequestMayVerifyWithTheJobToken(bool fork)
    {
        ProviderContext context = Context(RunEvent.PullRequest, branch: "feature") with
        {
            PullRequest = new PullRequestRef { Number = 3, BaseBranch = "main", IsFork = fork },
        };
        ProviderSecrets jobTokenOnly = new(new VcsCredential("ghs_job"), null, new VcsCredential("ghs_job"), []);

        HistoryStoreOpening opening = _stores.OpenForVerify(Resolve(new GitHubAdapter(), context, jobTokenOnly), Ref, _repo.Root, Ct);
        await using IAsyncDisposable? store = opening.Store as IAsyncDisposable;

        Assert.Null(opening.Refusal);
        Assert.NotNull(opening.Store);
        Assert.Equal(GitCredential.Basic("x-access-token", "ghs_job").Header, opening.Remote!.Read!.Header);
        Assert.Null(opening.Remote.Write);
    }

    [Fact]
    public void VerifyWithoutARemoteIsRefused()
    {
        ProviderContext context = Context(RunEvent.Push, "main") with { Repository = null };

        HistoryStoreOpening opening = _stores.OpenForVerify(GitHub(context), Ref, _repo.Root, Ct);

        Assert.Equal(HistoryRefusalKind.NoRemote, opening.Refusal!.Kind);
        Assert.Equal(DiagnosticCodes.HistoryUnavailable, Assert.Single(opening.Diagnostics).Code);
    }

    [Fact]
    public void AReadWithoutARemoteGoesOnWithXPD042()
    {
        ProviderContext context = Context(RunEvent.Push, "main") with { ServerUrl = null };

        HistoryStoreOpening opening = _stores.OpenForRead(GitHub(context), Ref, _repo.Root, local: false, Ct);

        Assert.Null(opening.Store);
        Assert.Null(opening.Refusal);
        Diagnostic unavailable = Assert.Single(opening.Diagnostics);
        Assert.Equal(DiagnosticCodes.HistoryUnavailable, unavailable.Code);
        Assert.Contains("server URL", unavailable.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoContextReadsOnlyTheLocalRef()
    {
        SeedLocalHistory();

        HistoryStoreOpening opening = _stores.OpenForRead(Local(), Ref, _repo.Root, local: false, Ct);
        await using IAsyncDisposable? store = opening.Store as IAsyncDisposable;

        Assert.Null(opening.Remote);
        IHistorySnapshot snapshot = (await opening.Store!.OpenAsync(Ct))!;
        Assert.Equal(["runs/a.json"], snapshot.List("runs/"));
    }

    [Fact]
    public async Task CheckLocalInCiReadsTheLocalRef()
    {
        SeedLocalHistory();

        // The adapter's remote is unreachable: a fetch would fail the read.
        ProviderContext context = Context(RunEvent.Push, "main") with { ServerUrl = new Uri("https://unreachable.invalid") };
        HistoryStoreOpening opening = _stores.OpenForRead(GitHub(context), Ref, _repo.Root, local: true, Ct);
        await using IAsyncDisposable? store = opening.Store as IAsyncDisposable;

        Assert.Null(opening.Remote);
        IHistorySnapshot snapshot = (await opening.Store!.OpenAsync(Ct))!;
        Assert.Equal(["runs/a.json"], snapshot.List("runs/"));
    }

    [Fact]
    public void NoContextNeverWrites()
    {
        HistoryStoreOpening opening = _stores.OpenForWrite(Local(), Ref, _repo.Root, Ct);

        Assert.Null(opening.Store);
        Assert.Equal(HistoryRefusalKind.NotInCi, opening.Refusal!.Kind);
    }

    private void SeedLocalHistory()
    {
        _repo.Commit("first", ("a.txt", "a"));
        _repo.Run("checkout", "-q", "--orphan", "seed");
        _repo.Run("rm", "-q", "-rf", ".");
        string sha = _repo.Commit("history", ("meta.json", "{}"), ("runs/a.json", "{}"));
        _repo.Run("update-ref", "refs/remotes/origin/" + Ref, sha);
        _repo.Run("checkout", "-q", "-f", "main");
    }

    private static string Encode(string? form)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (!form.StartsWith("Basic ", StringComparison.Ordinal))
            return form;

        return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(form["Basic ".Length..]));
    }

    private static ProviderContext Context(RunEvent runEvent, string branch) => new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = runEvent,
        ServerUrl = new Uri("https://github.com"),
        ApiUrl = new Uri("https://api.github.com"),
        Repository = "acme/widgets",
        Branch = branch,
        DefaultBranch = "main",
    };

    private static ProviderResolution GitHub(ProviderContext context) =>
        Resolve(new GitHubAdapter(), context, new ProviderSecrets(new VcsCredential("ghs_job"), new VcsCredential("ghp_writer"), new VcsCredential("ghs_job"), []));

    private static ProviderResolution Resolve(ICiProviderAdapter adapter, ProviderContext context, ProviderSecrets secrets)
    {
        ProviderContext withTokens = context with { Tokens = secrets.Presence };
        return new ProviderResolution(
            adapter,
            withTokens with { Capabilities = ProviderCapabilities.From(withTokens, NoProviderApi.Instance) },
            secrets,
            NoProviderApi.Instance,
            []);
    }

    private static ProviderResolution Local() => new(null, null, ProviderSecrets.None, NoProviderApi.Instance, []);
}
