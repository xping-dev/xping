// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Xping.Providers;
using Xping.Providers.Backfill;
using Xping.Providers.Comments;
using Xping.Providers.Environment;
using Xping.Providers.Summary;
using Xping.Testing;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Check.Local;

/// <summary>
/// A developer's clone for <c>check --local</c> (Spec 039 §12.2): a <c>file://</c> <c>origin</c>
/// whose <c>remote.origin.uploadpack</c> writes a marker, so any fetch (a lazy blob fetch included)
/// is seen; <c>origin/HEAD</c> at <c>origin/main</c>; <c>feature</c> checked out. Remote-tracking
/// refs are logged under <see cref="TempGitRepo"/>'s fixed committer date, and no <c>FETCH_HEAD</c>
/// is written, so <c>fetchedAt</c> is <see cref="FetchedAt"/>.
/// </summary>
internal sealed class LocalRepo : IDisposable
{
    /// <summary>When <see cref="TempGitRepo"/> stamps reflog entries (its <c>GIT_COMMITTER_DATE</c>).</summary>
    public static readonly DateTimeOffset FetchedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();
    private TempGitRepo? _clone;
    private int _sessions;

    public LocalRepo()
    {
        Origin = TempGitRepo.Init();
        Marker = Path.Combine(_temp.Path, "fetched");
    }

    /// <summary>The remote: commit the default branch here, then <see cref="CloneOrigin"/>.</summary>
    public TempGitRepo Origin { get; }

    /// <summary>The developer's clone.</summary>
    public TempGitRepo Clone => _clone ?? throw new InvalidOperationException("Call CloneOrigin first.");

    public string Root => Clone.Root;

    /// <summary>Written by the upload-pack command: exists once anything fetched from origin.</summary>
    public string Marker { get; }

    /// <summary>The adapter every run registers; it fails on any call.</summary>
    public FailingProviderAdapter Adapter { get; } = new();

    /// <summary>A repo with <paramref name="files"/> on main, cloned, on <c>feature</c>.</summary>
    public static LocalRepo WithMain(params (string Path, string Text)[] files)
    {
        LocalRepo repo = new();
        repo.Origin.Commit("base", files);
        repo.CloneOrigin();
        return repo;
    }

    /// <summary>
    /// Fetches every branch of origin into <c>refs/remotes/origin/*</c>, points <c>origin/HEAD</c>
    /// at <c>origin/main</c> and checks out <c>feature</c> at <paramref name="startPoint"/>.
    /// </summary>
    public void CloneOrigin(int? depth = null, string startPoint = "origin/main")
    {
        _clone = TempGitRepo.EmptyCloneOf(Origin);
        string[] shallow = depth is { } d ? [string.Create(CultureInfo.InvariantCulture, $"--depth={d}")] : [];
        Clone.Run(["fetch", "-q", "--no-tags", "--no-write-fetch-head", .. shallow, "origin"]);
        Clone.Run("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        Clone.Run("checkout", "-q", "-b", "feature", startPoint);

        // After the clone's own fetch: from here on any contact with origin leaves the marker.
        string marker = Marker.Replace('\\', '/');
        Clone.Run("config", "remote.origin.uploadpack", $"touch '{marker}' && git upload-pack");
    }

    /// <summary>Writes a file in the working tree, uncommitted.</summary>
    public void Write(string path, string text) => Clone.Write(path, text);

    /// <summary>Commits in the clone; returns the commit.</summary>
    public string Commit(string message, params (string Path, string Text)[] files) => Clone.Commit(message, files);

    /// <summary>Copies the history branch into <c>refs/remotes/origin/xping-history</c>, without writing <c>FETCH_HEAD</c>.</summary>
    public void FetchHistory(HistoryBranch history) => Clone.Run(
        "fetch", "-q", "--no-write-fetch-head", history.Url.AbsoluteUri,
        $"+refs/heads/{CheckHarness.HistoryRef}:refs/remotes/origin/{CheckHarness.HistoryRef}");

    /// <summary>
    /// Writes a session into <c>.xping/sessions/</c>, as the SDK does, named by its start. The
    /// store's own <c>.gitignore</c> keeps it out of git.
    /// </summary>
    public void AddSession(DateTime startedAt, DateTime endedAt, params SessionTest[] tests)
    {
        string directory = Path.Combine(Root, ".xping", "sessions");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(Root, ".xping", ".gitignore"), "*\n");

        int n = ++_sessions;
        Guid id = Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"{n:x8}-0000-4000-8000-000000000039"));
        JsonArray executions = [];
        foreach (SessionTest test in tests)
        {
            JsonObject identity = new()
            {
                ["key"] = "fqn:" + test.Fqn,
                ["keyKind"] = "fqn",
                ["fullyQualifiedName"] = test.Fqn,
                ["assembly"] = test.Assembly,
            };
            if (test.File is not null)
                identity["source"] = new JsonObject { ["file"] = test.File };

            JsonObject execution = new()
            {
                ["identity"] = identity,
                ["attempt"] = new JsonObject { ["number"] = 1, ["origin"] = "initial" },
                ["outcome"] = test.Outcome,
                ["durationMs"] = test.DurationMs,
            };
            if (test.Outcome == "failed")
                execution["failure"] = new JsonObject { ["exceptionType"] = "System.InvalidOperationException", ["message"] = "Broke." };
            executions.Add(execution);
        }

        JsonObject session = new()
        {
            ["schemaVersion"] = "1.0",
            ["producer"] = new JsonObject { ["name"] = "xping-sdk-dotnet", ["version"] = "2.0.0-alpha.1" },
            ["sessionId"] = id.ToString(),
            ["startedAt"] = startedAt.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["endedAt"] = endedAt.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["state"] = "complete",
            ["environment"] = new JsonObject { ["key"] = "macos-arm64", ["keySource"] = "override" },
            ["executions"] = executions,
        };

        string name = string.Create(CultureInfo.InvariantCulture, $"session-{startedAt.Ticks:D19}-{id:N}")[..(8 + 19 + 1 + 8)] + ".json.gz";
        using FileStream file = File.Create(Path.Combine(directory, name));
        using GZipStream gzip = new(file, CompressionLevel.Optimal);
        gzip.Write(Encoding.UTF8.GetBytes(session.ToJsonString()));
    }

    /// <summary>Runs <c>check --local --format json</c> with <paramref name="args"/>; the marker is cleared first.</summary>
    public CheckRun Check(params string[] args) => Check(null, args);

    public CheckRun Check(IEnvironmentVariableProvider? environment, params string[] args)
    {
        File.Delete(Marker);
        return CheckHarness.Run(
            Root,
            ["--local", "--format", "json", .. args],
            [Adapter],
            configure: environment is null ? null : services => services.AddSingleton(environment));
    }

    /// <summary>Whether anything fetched from origin since the last <see cref="Check(string[])"/> started.</summary>
    public bool Fetched => File.Exists(Marker);

    public void Dispose()
    {
        _clone?.Dispose();
        Origin.Dispose();
        _temp.Dispose();
    }
}

/// <summary>One execution of a local session.</summary>
/// <param name="Fqn">The test's fully qualified name; its key is <c>fqn:</c> and this.</param>
/// <param name="Outcome"><c>passed</c> or <c>failed</c>.</param>
/// <param name="File">Its source file, when the producer recorded one.</param>
/// <param name="DurationMs">How long it took.</param>
/// <param name="Assembly">Its assembly: the project store selection groups by.</param>
internal sealed record SessionTest(string Fqn, string Outcome = "passed", string? File = null, double DurationMs = 10, string Assembly = "Acme.Tests");

/// <summary>A provider adapter that counts and refuses every call: local mode must never read a provider.</summary>
internal sealed class FailingProviderAdapter : ICiProviderAdapter
{
    public int Calls { get; private set; }

    public SessionCiProvider Provider
    {
        get
        {
            Calls++;
            return SessionCiProvider.GitHub;
        }
    }

    public bool IsActive(IEnvironmentVariableProvider env) => Fail<bool>();

    public ProviderContextRead ReadContext(IEnvironmentVariableProvider env) => Fail<ProviderContextRead>();

    public ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env) => Fail<ProviderSecrets>();

    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http) => Fail<IProviderApi>();

    public IVcsProvider CreateCommentClient(HttpClient http, TimeProvider time) => Fail<IVcsProvider>();

    public SummaryTarget ReadSummaryTarget(IEnvironmentVariableProvider env, int processId) => Fail<SummaryTarget>();

    public HistoryRemoteResult HistoryRemote(ProviderContext context, ProviderSecrets secrets) => Fail<HistoryRemoteResult>();

    public BackfillSourceResult CreateBackfillSource(
        ProviderContext context, ProviderSecrets secrets, HttpClient http, TimeProvider time, BackfillSourceOptions options) =>
        Fail<BackfillSourceResult>();

    private T Fail<T>()
    {
        Calls++;
        throw new InvalidOperationException("check --local must not call a provider adapter.");
    }
}
