// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xping.Cli.Capture;
using Xping.Cli.Hosting;
using Xping.Cli.Tests.Hosting;
using Xping.Evidence.Capture;
using Xping.Providers;
using Xping.Session.Models;
using Xping.Session.Serialization;
using Xping.Testing.Cli;
using Xping.Testing.Providers;

namespace Xping.Cli.Tests.Capture;

/// <summary>
/// Runs <c>capture</c> in process (Spec 080 §12): a fake process starter, fake signals and a fake
/// clock; no real process. The test command is <c>runner</c>; re-runs go through a template.
/// </summary>
internal sealed class CaptureHarness : IDisposable
{
    public const string Template = "runner --only {fqn} --results {results}";
    public const string InPlaceTemplate = "runner --only {fqn}";

    private int _ids;

    public CaptureHarness(string? template = Template, string results = "TestResults/*.xml")
    {
        Root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "xping-capture-" + Guid.NewGuid().ToString("N"))).FullName;
        TempRoot = Directory.CreateDirectory(Path.Combine(Root, "..", Path.GetFileName(Root) + "-tmp")).FullName;
        StringBuilder config = new("schemaVersion: \"1.0\"\n");
        if (results.Length > 0)
            config.Append("results:\n  - \"").Append(results).Append("\"\n");
        if (template is not null)
            config.Append("capture:\n  rerunCommand: \"").Append(template).Append("\"\n");
        Write(".xping.yml", config.ToString());
    }

    public string Root { get; }

    public string TempRoot { get; }

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 2, 10, 15, 0, TimeSpan.Zero));

    public FakeProcesses Processes { get; } = new();

    public FakeSignals Signals { get; } = new();

    /// <summary>The CI context; null runs locally.</summary>
    public ProviderContext? Context { get; set; }

    /// <summary>Overrides the program lookup; the default finds every name as given.</summary>
    public Func<string, string, ProgramLookupResult> Lookup { get; set; } = (name, _) => ProgramLookupResult.Found(name);

    /// <summary>A git failure the workspace throws on every call.</summary>
    public string? GitFailure { get; set; }

    public string CaptureFolder => Path.Combine(Root, ".xping", "capture");

    public void Write(string path, string text)
    {
        string full = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    public string Read(string path) => File.ReadAllText(Path.Combine(Root, path));

    /// <summary>Runs <c>xping capture</c> with <paramref name="args"/>.</summary>
    public CaptureRun Run(params string[] args)
    {
        using StringWriter output = new();
        using StringWriter error = new();
        int exit = TestCli.Run(["capture", .. args], output, error, configureServices: services =>
        {
            services.AddSingleton<IWorkspace>(new FakeWorkspace(Root, Root) { GitFailure = GitFailure });
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton(new CaptureServices(
                Processes, Signals, (name, directory) => Lookup(name, directory), NextId, TempRoot, () => DateTime.UtcNow));
            if (Context is { } context)
            {
                services.AddSingleton<ICiProviderAdapter>(new FakeProviderAdapter(context.Provider) { Active = true, Context = context });
            }
        });
        return new CaptureRun(exit, error.ToString(), this);
    }

    private Guid NextId() => Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"{++_ids:x8}-0000-4000-8000-000000000080"));

    /// <summary>The groups written, by name.</summary>
    public string[] Groups() =>
        Directory.Exists(CaptureFolder) ? [.. Directory.GetDirectories(CaptureFolder).Select(Path.GetFileName).Order(StringComparer.Ordinal)!] : [];

    public static string JUnit(params (string Fqn, string Outcome)[] tests)
    {
        XElement suite = new("testsuite", new XAttribute("name", "Fake"),
            new XAttribute("timestamp", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)));
        foreach ((string fqn, string outcome) in tests)
        {
            int dot = fqn.LastIndexOf('.');
            XElement testcase = new("testcase", new XAttribute("classname", fqn[..dot]), new XAttribute("name", fqn[(dot + 1)..]), new XAttribute("time", "0.01"));
            if (outcome == "failed")
                testcase.Add(new XElement("failure", new XAttribute("type", "Xunit.Sdk.EqualException"), new XAttribute("message", "differ"), "at " + fqn + "()"));
            suite.Add(testcase);
        }

        return new XDocument(new XElement("testsuites", suite)).ToString();
    }

    /// <summary>A first run that writes <c>TestResults/results.xml</c> and exits with <paramref name="exit"/>.</summary>
    public Func<ChildStart, FakeChild> FirstRun(int exit, params (string Fqn, string Outcome)[] tests) => _ =>
    {
        Write("TestResults/results.xml", JUnit(tests));
        return FakeChild.Exits(exit);
    };

    /// <summary>A re-run that writes its results where the template says, and exits 0.</summary>
    public static Func<ChildStart, FakeChild> Rerun(params (string Fqn, string Outcome)[] tests) => start =>
    {
        WriteRerun(start, tests);
        return FakeChild.Exits(0);
    };

    public static void WriteRerun(ChildStart start, params (string Fqn, string Outcome)[] tests)
    {
        string only = Arg(start, "--only")!;
        string directory = Arg(start, "--results") ?? Path.Combine(start.WorkingDirectory, "TestResults");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "results.xml"), JUnit([.. tests.Where(t => t.Fqn == only)]));
    }

    public static string? Arg(ChildStart start, string name)
    {
        int i = start.Arguments.ToList().IndexOf(name);
        return i >= 0 ? start.Arguments[i + 1] : null;
    }

    public void Dispose()
    {
        foreach (string directory in new[] { Root, TempRoot })
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>One <c>capture</c> run.</summary>
internal sealed record CaptureRun(int ExitCode, string Error, CaptureHarness Harness)
{
    public string Group => Assert.Single(Harness.Groups());

    public string GroupPath => Path.Combine(Harness.CaptureFolder, Group);

    public string SummaryText => File.ReadAllText(Path.Combine(GroupPath, CaptureGroups.SummaryFileName));

    public System.Text.Json.Nodes.JsonNode Summary => System.Text.Json.Nodes.JsonNode.Parse(SummaryText)!;

    public bool Has(string code) => Error.Contains(code, StringComparison.Ordinal);

    public TestSession[] Sessions() =>
    [
        .. Directory.GetFiles(GroupPath, "session-*.json.gz").Order(StringComparer.Ordinal).Select(path =>
        {
            using FileStream file = File.OpenRead(path);
            using GZipStream gzip = new(file, CompressionMode.Decompress);
            using StreamReader reader = new(gzip);
            return SessionDocument.Read(reader.ReadToEnd()).Session;
        }),
    ];
}

/// <summary>Starts fake children, one handler per start, in order.</summary>
internal sealed class FakeProcesses : IChildProcessStarter
{
    private readonly Queue<Func<ChildStart, FakeChild>> _handlers = new();

    public List<ChildStart> Starts { get; } = [];

    public List<FakeChild> Children { get; } = [];

    public FakeProcesses Then(Func<ChildStart, FakeChild> handler)
    {
        _handlers.Enqueue(handler);
        return this;
    }

    public IChildProcess Start(ChildStart start)
    {
        Starts.Add(start);
        if (!_handlers.TryDequeue(out Func<ChildStart, FakeChild>? handler))
            throw new InvalidOperationException($"No handler for start {Starts.Count}: {start.Program} {string.Join(' ', start.Arguments)}");
        FakeChild child = handler(start);
        Children.Add(child);
        return child;
    }
}

/// <summary>A fake child: exits at once, or waits for a signal or a kill.</summary>
internal sealed class FakeChild : IChildProcess
{
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public List<int> SignalsReceived { get; } = [];

    public bool Killed { get; private set; }

    /// <summary>Exits with 128 + n on a signal; null ignores signals.</summary>
    public bool ExitsOnSignal { get; init; }

    /// <summary>Runs when the pipeline waits with a timeout (a re-run): moves the clock, raises a signal.</summary>
    public Action? OnTimedWait { get; init; }

    /// <summary>Runs when the pipeline waits without one (the first run).</summary>
    public Action? OnWait { get; init; }

    public static FakeChild Exits(int code, Action? onDispose = null)
    {
        FakeChild child = new() { OnDispose = onDispose };
        child._exit.SetResult(code);
        return child;
    }

    /// <summary>The exit code of a child nothing stopped: a broken signal or timeout path fails the test instead of hanging it.</summary>
    public const int Hung = 99;

    public static FakeChild Hangs(Action? onTimedWait = null, Action? onWait = null)
    {
        FakeChild child = new() { ExitsOnSignal = true, OnTimedWait = onTimedWait, OnWait = onWait };

        // A guard, not a sleep: nothing waits on it when the child is stopped as it should be.
        _ = child._exit.Task.WaitAsync(TimeSpan.FromSeconds(10)).ContinueWith(
            _ => child._exit.TrySetResult(Hung), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return child;
    }

    public Task<int> WaitAsync(CancellationToken cancellationToken)
    {
        Task<int> wait = _exit.Task.WaitAsync(cancellationToken);
        if (cancellationToken.CanBeCanceled)
            OnTimedWait?.Invoke();
        else
            OnWait?.Invoke();
        return wait;
    }

    /// <summary>Runs when the pipeline disposes the child, after it stopped tracking it.</summary>
    public Action? OnDispose { get; init; }

    public bool Disposed { get; private set; }

    public void Signal(int signal)
    {
        // As a disposed Process would.
        ObjectDisposedException.ThrowIf(Disposed, this);
        SignalsReceived.Add(signal);
        if (ExitsOnSignal)
            _exit.TrySetResult(128 + signal);
    }

    public void ExitNow(int code) => _exit.TrySetResult(code);

    public void KillTree()
    {
        Killed = true;
        _exit.TrySetResult(137);
    }

    public void Dispose()
    {
        Disposed = true;
        OnDispose?.Invoke();
    }
}

/// <summary>Signals a test raises.</summary>
internal sealed class FakeSignals : ICaptureSignals
{
    private Action<int>? _handler;

    public bool Foreground { get; set; }

    public bool Listening => _handler is not null;

    public IDisposable Listen(Action<int> onSignal)
    {
        _handler = onSignal;
        return new Stop(this);
    }

    public bool InForeground() => Foreground;

    public void Raise(int signal) => (_handler ?? throw new InvalidOperationException("Nothing listens."))(signal);

    private sealed class Stop(FakeSignals owner) : IDisposable
    {
        public void Dispose() => owner._handler = null;
    }
}
