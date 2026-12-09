// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Benchmarks.Check;
using Xping.History.Tests.Size;

// Spec 038 §12.3. Three commands, run in this order by .github/workflows/benchmark.yml:
//   history --scale <full|steady|small> --out <root>    Spec 006's size generator; keeps <root>/depth1.git
//   fixture --out <root> [--history <bare repo>] the C# repo, its PR, its JUnit results and the history ref
//   summarize --runs <dir>                       median per stage of the check results in <dir>, against the bar
const string Usage = """
    usage:
      check-benchmark history --scale <full|steady|small> --out <root>
      check-benchmark fixture --out <root> [--history <bare repo with branch xping-history>]
      check-benchmark summarize --runs <dir of check --format json results>
    """;

if (args.Length == 0 || !TryOptions(args[1..], out Dictionary<string, string> options))
    return Fail(Usage);

return args[0] switch
{
    "history" => await HistoryAsync(options),
    "fixture" => await FixtureAsync(options),
    "summarize" => await SummarizeAsync(options),
    _ => Fail(Usage),
};

static async Task<int> HistoryAsync(Dictionary<string, string> options)
{
    if (!options.TryGetValue("--scale", out string? scale) || scale is not ("full" or "steady" or "small") || !options.TryGetValue("--out", out string? root))
        return Fail(Usage);

    root = Path.GetFullPath(root);
    if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        return Fail($"{root} is not empty");

    HistorySizeScenario scenario = scale switch
    {
        "full" => HistorySizeScenario.Full,
        "steady" => HistorySizeScenario.Steady,
        _ => HistorySizeScenario.Small,
    };
    HistorySizeReport report = await HistorySizeGenerator.RunAsync(scenario, root, CancellationToken.None);
    string markdown = report.ToMarkdown();
    await File.WriteAllTextAsync(Path.Combine(root, "report.md"), markdown);
    await Console.Out.WriteLineAsync(markdown);
    return 0;
}

static async Task<int> FixtureAsync(Dictionary<string, string> options)
{
    if (!options.TryGetValue("--out", out string? root))
        return Fail(Usage);

    root = Path.GetFullPath(root);
    if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        return Fail($"{root} is not empty");

    string? history = options.TryGetValue("--history", out string? h) ? Path.GetFullPath(h) : null;
    FixtureInfo fixture = await FixtureRepo.CreateAsync(root, history, CancellationToken.None);
    await Console.Out.WriteLineAsync(fixture.Describe());
    return 0;
}

static async Task<int> SummarizeAsync(Dictionary<string, string> options)
{
    if (!options.TryGetValue("--runs", out string? runs))
        return Fail(Usage);

    StageReport report = StageReport.Read(Path.GetFullPath(runs));
    string markdown = report.ToMarkdown();
    await Console.Out.WriteLineAsync(markdown);
    if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
        await File.AppendAllTextAsync(summary, markdown);

    return report.Passed ? 0 : 1;
}

static bool TryOptions(string[] args, out Dictionary<string, string> options)
{
    options = new Dictionary<string, string>(StringComparer.Ordinal);
    for (int i = 0; i < args.Length; i += 2)
    {
        if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
            return false;

        options[args[i]] = args[i + 1];
    }

    return true;
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 64;
}
