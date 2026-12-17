// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;

namespace FakeRunner;

/// <summary>
/// A stand-in test runner (Spec 080 §11). Reads a scenario: tests with an outcome per run, counted in
/// a file next to it. Writes JUnit with timestamps. No sleeps.
/// </summary>
/// <remarks>
/// <c>FakeRunner --scenario &lt;file&gt; [--only &lt;fqn&gt;] [--results &lt;dir&gt;] [--exit &lt;n&gt;] [--kill-self &lt;signal&gt;]</c>.
/// Without <c>--results</c> the file goes to <c>TestResults/results.xml</c> in the working directory.
/// Exit: <c>--exit</c>, else the scenario's <c>exit</c>, else 1 when a test failed and 0 otherwise.
/// </remarks>
internal static partial class Program
{
    private static int Main(string[] args)
    {
        string? scenarioPath = Value(args, "--scenario") ?? Environment.GetEnvironmentVariable("FAKE_RUNNER_SCENARIO");
        if (scenarioPath is null)
        {
            Console.Error.WriteLine("FakeRunner: --scenario is required");
            return 64;
        }

        Scenario scenario = JsonSerializer.Deserialize<Scenario>(File.ReadAllText(scenarioPath), Json)
            ?? throw new InvalidDataException("empty scenario");
        int run = NextRun(scenarioPath);
        string? only = Value(args, "--only");
        Test[] tests = [.. scenario.Tests.Where(t => only is null || t.Fqn == only)];

        Console.WriteLine($"FakeRunner run {run}: {tests.Length} tests");
        XElement suite = new("testsuite", new XAttribute("name", "FakeRunner"),
            new XAttribute("timestamp", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)));
        bool failed = false;
        foreach (Test test in tests)
        {
            string outcome = test.Outcomes[Math.Min(run, test.Outcomes.Count) - 1];
            int dot = test.Fqn.LastIndexOf('.');
            XElement testcase = new("testcase",
                new XAttribute("classname", test.Fqn[..dot]), new XAttribute("name", test.Fqn[(dot + 1)..]), new XAttribute("time", "0.010"));
            if (outcome == "failed")
            {
                failed = true;
                testcase.Add(new XElement("failure",
                    new XAttribute("type", "Xunit.Sdk.EqualException"),
                    new XAttribute("message", "Assert.Equal() Failure: Values differ"),
                    $"at {test.Fqn}() in Tests.cs:line 42"));
            }

            suite.Add(testcase);
            Console.WriteLine($"  {outcome} {test.Fqn}");
        }

        if (scenario.WritesResults)
        {
            string directory = Value(args, "--results") ?? Path.Combine(Directory.GetCurrentDirectory(), "TestResults");
            Directory.CreateDirectory(directory);
            new XDocument(new XElement("testsuites", suite)).Save(Path.Combine(directory, "results.xml"));
        }

        string? signal = Value(args, "--kill-self") ?? scenario.KillSelf?.ToString(CultureInfo.InvariantCulture);
        if (signal is not null && !OperatingSystem.IsWindows())
            _ = Kill(Environment.ProcessId, int.Parse(signal, CultureInfo.InvariantCulture));

        return Value(args, "--exit") is { } exit ? int.Parse(exit, CultureInfo.InvariantCulture)
            : scenario.Exit ?? (failed ? 1 : 0);
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static string? Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    // The run number, from 1: a counter file next to the scenario, so a re-run sees run 2.
    private static int NextRun(string scenarioPath)
    {
        string counter = scenarioPath + ".runs";
        int run = File.Exists(counter) ? int.Parse(File.ReadAllText(counter), CultureInfo.InvariantCulture) + 1 : 1;
        File.WriteAllText(counter, run.ToString(CultureInfo.InvariantCulture));
        return run;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "kill")]
    private static partial int Kill(int pid, int signal);

    // Built by the JSON deserializer.
#pragma warning disable CA1812
    private sealed record Scenario(IReadOnlyList<Test> Tests, int? Exit, int? KillSelf, bool WritesResults = true);

    private sealed record Test(string Fqn, IReadOnlyList<string> Outcomes);
#pragma warning restore CA1812
}
