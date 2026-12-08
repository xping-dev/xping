// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Git;
using Xping.History.Git;
using Xping.History.Stores;

namespace Xping.History.Tests.Git;

/// <summary>What reaches the server, against a loopback smart-HTTP server (Spec 026 §4.3, §12).</summary>
public sealed class GitHistoryStoreCredentialTests : IAsyncDisposable
{
    private const string Secret = "ghs_s3cretTokenValue0123456789";

    private static readonly string BasicValue = Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + Secret));

    private readonly GitFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public async Task TheServerSeesExactlyOneAuthorizationHeader()
    {
        HistoryRemote remote = _f.Remote();
        await using GitHttpServer server = new(remote);
        _f.Git.SetGlobal("http.extraHeader", "Authorization: Basic Z2xvYmFsOmdsb2JhbA==");
        GitHistoryStore store = _f.Store(remote, url: server.Url, write: GitCredential.Basic("x-access-token", Secret));

        await store.AppendRunAsync("runs/a.json", GitFixture.Bytes("a"), Ct);
        await (await store.OpenAsync(Ct))!.ReadAsync("runs/a.json", Ct);

        Assert.Equal("a", remote.Text("runs/a.json"));
        Assert.NotEmpty(server.Requests);
        Assert.All(server.Requests, r => Assert.Equal(["Basic " + BasicValue], GitHttpServer.Authorizations(r)));
    }

    [Fact]
    public async Task InheritedExtraHeadersAreCleared()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"));
        await using GitHttpServer server = new(remote);
        _f.Git.SetGlobal("http.extraHeader", "X-Global: unscoped");
        _f.Git.SetGlobal($"http.{server.Url.GetLeftPart(UriPartial.Authority)}/.extraHeader", "X-Scoped: url");
        GitHistoryStore reader = _f.Store(remote, writable: false, url: server.Url);
        GitHistoryStore writer = _f.Store(remote, url: server.Url, write: GitCredential.Bearer(Secret));

        await (await reader.OpenAsync(Ct))!.ReadAsync("runs/a.json", Ct);
        int anonymous = server.Requests.Count;
        await writer.AppendRunAsync("runs/b.json", GitFixture.Bytes("b"), Ct);

        Assert.All(server.Requests, r => Assert.False(GitHttpServer.Has(r, "X-Global") || GitHttpServer.Has(r, "X-Scoped")));
        Assert.All(server.Requests.Take(anonymous), r => Assert.Empty(GitHttpServer.Authorizations(r)));
        Assert.All(server.Requests.Skip(anonymous), r => Assert.Equal(["Bearer " + Secret], GitHttpServer.Authorizations(r)));
    }

    [Fact]
    public async Task TheTokenNeverAppearsInArgumentsUrlsOrMessages()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        await using GitHttpServer server = new(remote);
        GitHistoryStore store = _f.Store(remote, url: server.Url, write: GitCredential.Basic("x-access-token", Secret));
        await store.AppendRunAsync("runs/a.json", GitFixture.Bytes("a"), Ct);

        // A server that echoes the credential back, as a misbehaving proxy might.
        _f.Git.Intercept = (args, run) => args[0] == "push"
            ? new GitResult(128, ReadOnlyMemory<byte>.Empty, $"fatal: rejected header Authorization: Basic {BasicValue} for token {Secret}\n")
            : run();
        HistoryStoreException echoed = await Assert.ThrowsAsync<HistoryStoreException>(() => store.AppendRunAsync("runs/b.json", GitFixture.Bytes("b"), Ct));
        _f.Git.Intercept = null;
        server.Reject = true;
        HistoryStoreException rejected = await Assert.ThrowsAsync<HistoryStoreException>(() => store.AppendRunAsync("runs/c.json", GitFixture.Bytes("c"), Ct));

        Assert.Equal(HistoryStoreFailure.AuthenticationFailed, rejected.Failure);
        Assert.Contains("***", echoed.Message, StringComparison.Ordinal);
        foreach (string form in new[] { Secret, BasicValue })
        {
            Assert.DoesNotContain(form, echoed.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(form, rejected.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(_f.Git.Calls, c => c.Arguments.Any(a => a.Contains(form, StringComparison.Ordinal)));
            Assert.DoesNotContain(_f.Git.Calls, c => c.Options.Config.Any(p => p.Value.Contains(form, StringComparison.Ordinal)));
            Assert.DoesNotContain(form, server.Url.AbsoluteUri, StringComparison.Ordinal);
        }

        Assert.Contains(_f.Git.Calls, c => c.Options.ConfigEnvironment.Any(p => p.Value.Contains(BasicValue, StringComparison.Ordinal)));
        Assert.Equal("***", GitCredential.Basic("x-access-token", Secret).ToString());
        Assert.Equal([Secret, BasicValue], GitCredential.Basic("x-access-token", Secret).SecretForms);
    }
}

/// <summary>
/// Tests that change the process environment, which every git call inherits: run alone, after the
/// parallel ones.
/// </summary>
[CollectionDefinition(DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection;

[Collection(typeof(ProcessEnvironmentCollection))]
public sealed class GitHistoryStoreEnvironmentTests : IAsyncDisposable
{
    private const string Secret = "ghs_s3cretTokenValue0123456789";

    private readonly GitFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public async Task InheritedEnvironmentConfigIsDropped()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"));
        await using GitHttpServer server = new(remote);
        GitHistoryStore store = _f.Store(remote, url: server.Url, write: GitCredential.Bearer(Secret));

        using (new EnvironmentScope(
            ("GIT_CONFIG_PARAMETERS", "'http.extraheader=Authorization: Basic cGFyYW1ldGVyczpwYXJhbWV0ZXJz' 'http.extraheader=X-Parameters: 1'"),
            ("GIT_CONFIG_COUNT", "1"),
            ("GIT_CONFIG_KEY_0", "http.extraHeader"),
            ("GIT_CONFIG_VALUE_0", "X-Count: 1")))
        {
            await store.AppendRunAsync("runs/b.json", GitFixture.Bytes("b"), Ct);
            await (await store.OpenAsync(Ct))!.ReadAsync("runs/a.json", Ct);
        }

        Assert.NotEmpty(server.Requests);
        Assert.All(server.Requests, r => Assert.False(GitHttpServer.Has(r, "X-Parameters") || GitHttpServer.Has(r, "X-Count")));
        Assert.All(server.Requests, r => Assert.Equal(["Bearer " + Secret], GitHttpServer.Authorizations(r)));
    }

    [Fact]
    public async Task CredentialHelpersAndAskpassAreNotAsked()
    {
        // Helpers and askpass programs are shell scripts here; Git for Windows runs them differently.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses POSIX shell scripts as askpass programs.");
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        await using GitHttpServer server = new(remote);
        string marker = Path.Combine(_f.Folder, "asked.txt");
        string askpass = Path.Combine(_f.Folder, "askpass.sh");
        await File.WriteAllTextAsync(askpass, $"#!/bin/sh\necho askpass >> '{marker}'\necho stolen\n", Ct);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(askpass, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _f.Git.SetGlobal("credential.helper", $"!f() {{ echo helper >> '{marker}'; echo username=job; echo password=job-token; }}; f");
        _f.Git.SetGlobal("core.askPass", askpass);
        GitHistoryStore store = _f.Store(remote, url: server.Url, write: GitCredential.Basic("x-access-token", Secret));
        server.Reject = true;

        HistoryStoreException ex;
        using (new EnvironmentScope(("GIT_ASKPASS", askpass), ("SSH_ASKPASS", askpass)))
            ex = await Assert.ThrowsAsync<HistoryStoreException>(() => store.AppendRunAsync("runs/a.json", GitFixture.Bytes("a"), Ct));

        Assert.Equal(HistoryStoreFailure.AuthenticationFailed, ex.Failure);
        Assert.False(File.Exists(marker), File.Exists(marker) ? await File.ReadAllTextAsync(marker, Ct) : null);
        Assert.Equal(1, _f.Git.Count("fetch"));
    }

    private sealed class EnvironmentScope : IDisposable
    {
        private readonly (string Name, string? Value)[] _saved;

        public EnvironmentScope(params (string Name, string Value)[] variables)
        {
            _saved = [.. variables.Select(v => (v.Name, Environment.GetEnvironmentVariable(v.Name)))];
            foreach ((string name, string value) in variables)
                Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose()
        {
            foreach ((string name, string? value) in _saved)
                Environment.SetEnvironmentVariable(name, value);
        }
    }
}
