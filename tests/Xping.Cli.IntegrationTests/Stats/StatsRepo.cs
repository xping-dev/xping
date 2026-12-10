// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Cli.IntegrationTests.Check.Local;
using Xping.Cli.Stats;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Providers;
using Xping.Reporters;
using Xping.Testing;
using Xping.Testing.Cli;
using Xping.Testing.Providers;

namespace Xping.Cli.IntegrationTests.Stats;

/// <summary>
/// A developer's clone for <c>xping stats</c> (Spec 083 §12.2): <c>origin/HEAD</c> at
/// <c>origin/main</c>, <c>zq7-work</c> checked out, and a history branch committed in a separate
/// repository and fetched into <c>refs/remotes/origin/zq7-history</c>. Every name carries the
/// marker <c>zq7</c>, as the fixture's do.
/// </summary>
internal sealed class StatsRepo : IDisposable
{
    public const string HistoryRef = "zq7-history";
    public const string WorkBranch = "zq7-work";

    private readonly List<TempGitRepo> _sources = [];

    public StatsRepo()
    {
        Origin = TempGitRepo.Init();
        Origin.Commit("base", ("src/Zq7Cart.cs", "namespace Zq7Shop;\n\npublic sealed class Zq7Cart;\n"));
        Clone = TempGitRepo.EmptyCloneOf(Origin);
        Clone.Run("fetch", "-q", "--no-tags", "--no-write-fetch-head", "origin");
        Clone.Run("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        Clone.Run("checkout", "-q", "-b", WorkBranch, "origin/main");
    }

    public TempGitRepo Origin { get; }

    public TempGitRepo Clone { get; }

    public string Root => Clone.Root;

    /// <summary>The adapter every run registers, the only one: it fails on any call.</summary>
    public FailingProviderAdapter Adapter { get; } = new();

    /// <summary>The history fixture's files, by path on the branch: change them, then <see cref="FetchHistory"/>.</summary>
    public static SortedDictionary<string, byte[]> Fixture()
    {
        string root = RepositoryPaths.Combine("samples", "stats", "history");
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            files[Path.GetRelativePath(root, file).Replace('\\', '/')] = File.ReadAllBytes(file);
        return files;
    }

    /// <summary>Commits <paramref name="files"/> in a repository of their own and returns it, with its commit.</summary>
    public (TempGitRepo Source, string Commit) CommitHistory(IReadOnlyDictionary<string, byte[]> files)
    {
        TempGitRepo source = TempGitRepo.Init();
        _sources.Add(source);
        source.Run("config", "uploadpack.allowFilter", "true");
        foreach (KeyValuePair<string, byte[]> file in files)
            source.WriteBytes(file.Key, file.Value);
        return (source, source.Commit("history"));
    }

    /// <summary>Copies <paramref name="files"/> into <c>refs/remotes/origin/zq7-history</c>, without writing <c>FETCH_HEAD</c>.</summary>
    public string FetchHistory(IReadOnlyDictionary<string, byte[]> files, string historyRef = HistoryRef)
    {
        (TempGitRepo source, string commit) = CommitHistory(files);
        Clone.Run("fetch", "-q", "--no-tags", "--no-write-fetch-head", source.Url, $"+refs/heads/main:refs/remotes/origin/{historyRef}");
        return commit;
    }

    /// <summary>Writes the working tree's <c>.xping.yml</c>.</summary>
    public void Config(string text) => Clone.Write(".xping.yml", text);

    /// <summary>Runs <c>stats</c> with <paramref name="args"/>; <paramref name="git"/> replaces the store's runner.</summary>
    public StatsRun Stats(string[] args, GitRunner? git = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(
            ["stats", .. args],
            output,
            error,
            configureServices: services =>
            {
                services.AddSingleton<IWorkspace>(new StubWorkspace(Root));

                // No provider may be read: the only adapter throws on every call.
                services.RemoveAll<ICiProviderAdapter>();
                services.AddSingleton<ICiProviderAdapter>(Adapter);
                if (git is not null)
                    services.AddSingleton(git);
            });
        return new StatsRun(exitCode, output.ToString(), error.ToString());
    }

    public StatsRun Stats(params string[] args) => Stats(args, null);

    /// <summary>Runs <see cref="StatsPipeline"/> itself, to see the diagnostics it raised (stderr prints no codes).</summary>
    public StatsRun Pipeline(
        string? historyRef = HistoryRef, ReportFormat format = ReportFormat.Text, string? outputPath = null, IHistoryStoreFactory? history = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var providers = new ProviderContextSource(new FakeEnvironment(), [Adapter], NullLogger<ProviderContextSource>.Instance);
        var io = new ConsoleIO(output, error, TextReader.Null, Terminals.All(false));
        var cli = new CliContext(output, error, new StubWorkspace(Root), new CliReporters(io), TimeProvider.System, providers)
        {
            History = history ?? new HistoryStores(new GitRunner(), TimeProvider.System),
            Log = new RecordingLogger(),
        };

        StatsPipeline pipeline = StatsPipeline.Create(cli);
        int exitCode = pipeline.RunAsync(new StatsOptions(historyRef, format, outputPath), TestContext.Current.CancellationToken)
            .GetAwaiter().GetResult();
        return new StatsRun(exitCode, output.ToString(), error.ToString(), pipeline.Diagnostics);
    }

    public void Dispose()
    {
        foreach (TempGitRepo source in _sources)
            source.Dispose();
        Clone.Dispose();
        Origin.Dispose();
    }
}

/// <summary>What one <c>stats</c> printed; the diagnostics when the pipeline was run directly.</summary>
internal sealed record StatsRun(int ExitCode, string Output, string Error, IReadOnlyList<Diagnostic>? Diagnostics = null)
{
    public string[] Codes => [.. (Diagnostics ?? throw new InvalidOperationException("Run through the CLI: no diagnostics kept.")).Select(d => d.Code)];
}
