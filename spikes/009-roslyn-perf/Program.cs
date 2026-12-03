// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Xping.Spikes.RoslynPerf;

// Spec 009's harness. Usage:
//   roslyn-perf census --repo <dir> --name <name> --out <dir>
//     Writes <out>/<name>.json (the summary §11 is written from) and <out>/<name>.files.jsonl (raw, per file).
//   roslyn-perf replay-plan --repo <dir>
//     Prints the blobs the real-PR replay (§4) reads, one per line, for one batched prefetch.
//   roslyn-perf replay --repo <dir> --name <name> --out <dir>
//     The real-PR replay, warm: writes <out>/<name>.replay.json.
//   roslyn-perf synthetic --repo <dir> --name <name> --census <name.files.jsonl> --out <file.jsonl>
//                         [--seed N] [--scan-tests 5000] [--parallel 2] [--repeat 2]
//     One synthetic-PR run (§4, §6), one cold process each; appends a JSON line.
//   roslyn-perf summarize --name <name> --out <dir>
//     Folds <name>.synthetic.jsonl and <name>.replay.json into <name>.timings.json.

const int ReplayCount = 50;

Dictionary<string, string> options = [];
for (int i = 1; i + 1 < args.Length; i += 2)
    options[args[i].TrimStart('-')] = args[i + 1];

string? Option(string key) => options.TryGetValue(key, out string? v) ? v : null;
int IntOption(string key, int fallback) => Option(key) is { } v ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

switch (args.Length > 0 ? args[0] : null)
{
    case "synthetic" when Option("repo") is { } r && Option("name") is { } n && Option("census") is { } c && Option("out") is { } o:
        Measure.Synthetic(r, n, c, IntOption("seed", 1), Option("scan-tests") is null ? null : IntOption("scan-tests", 0), IntOption("parallel", 1), IntOption("repeat", 1), o);
        return 0;
    case "replay" when Option("repo") is { } r && Option("name") is { } n && Option("out") is { } o:
        Directory.CreateDirectory(o);
        Measure.RealPrs(r, n, o);
        return 0;
    case "summarize" when Option("name") is { } n && Option("out") is { } o:
        Measure.Summarize(n, o);
        return 0;
}

if (args.Length > 0 && args[0] == "replay-plan" && options.TryGetValue("repo", out string? planRepo))
{
    foreach (string blob in Replay.Blobs(Replay.Commits(planRepo, ReplayCount)))
        Console.WriteLine(blob);
    return 0;
}

if (args.Length == 0 || args[0] != "census"
    || !options.TryGetValue("repo", out string? repoOption)
    || !options.TryGetValue("name", out string? name)
    || !options.TryGetValue("out", out string? outOption))
{
    Console.Error.WriteLine("usage: roslyn-perf census --repo <dir> --name <name> --out <dir>");
    return 64;
}

string repo = Path.GetFullPath(repoOption);
string output = Path.GetFullPath(outOption);
Directory.CreateDirectory(output);

JsonSerializerOptions json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };
JsonSerializerOptions jsonLine = new(json) { WriteIndented = false };

// Everything is read before any clock starts (Spec 009 §2: git cost is Spec 011's).
string sha = Git.Run(repo, "rev-parse", "HEAD").Trim();
List<string> csFiles = Git.CSharpFiles(repo);
List<string> testPaths = [.. csFiles.Where(TestPaths.IsTest)];
Projects projects = Projects.Load(repo);
List<ReplayCommit> replay = Replay.Commits(repo, ReplayCount);
List<(string Path, string Text)> testFiles = [.. testPaths.Select(p => (p, File.ReadAllText(Path.Combine(repo, p))))];
Console.WriteLine($"{name} {sha}: {csFiles.Count} .cs files, {testFiles.Count} test files, {projects.Count} projects");

// Identity scan (L1 over every test file, no trees kept), timed in this process. The first pass includes
// JIT; the second is warm. Cold one-shot numbers come from the synthetic PR runs (§5.2), not from here.
double[] Scan()
{
    double[] perFile = new double[testFiles.Count];
    for (int i = 0; i < testFiles.Count; i++)
    {
        long t0 = Stopwatch.GetTimestamp();
        _ = Walkers.FindTests(Walkers.Parse(testFiles[i].Text)).Count;
        perFile[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }

    return perFile;
}

double[] firstScan = Scan();
double[] warmScan = Scan();

// Census (§7) and the preprocessor policies (§8).
List<FileCensus> census = [.. testFiles.Select(f => Census.Run(f.Path, f.Text, projects.Of(f.Path)))];

using (StreamWriter raw = new(Path.Combine(output, name + ".files.jsonl")))
{
    foreach (FileCensus c in census)
        raw.WriteLine(JsonSerializer.Serialize(c, jsonLine));
}

int methods = census.Sum(c => c.TestMethods);
int unionMethods = census.Sum(c => c.UnionMethods);
int lostP4 = census.Sum(c => c.LostP4.Values.Sum());
int totalMethods = unionMethods + lostP4;
int inactiveP1 = census.Sum(c => c.InactiveP1.Values.Sum());
int underOther = census.Sum(c => c.UnderOtherSymbol);
double Share(int count, int of) => of == 0 ? 0 : Math.Round(100.0 * count / of, 2);
Dictionary<string, int> Sum(Func<FileCensus, IReadOnlyDictionary<string, int>> pick) =>
    census.SelectMany(c => pick(c)).GroupBy(p => p.Key, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.Sum(p => p.Value), StringComparer.Ordinal);
Dictionary<string, int> ByKind(Func<FileCensus, Dictionary<ConditionKind, int>> pick) =>
    census.SelectMany(c => pick(c)).GroupBy(p => p.Key)
        .ToDictionary(g => g.Key.ToString(), g => g.Sum(p => p.Value), StringComparer.Ordinal);

List<FileCensus> noTests = [.. census.Where(c => c.UnionMethods == 0)];
var summary = new
{
    repo = name,
    sha,
    roslyn = typeof(SyntaxTree).Assembly.GetName().Version?.ToString(),
    runtime = Environment.Version.ToString(),
    processors = Environment.ProcessorCount,
    csFiles = csFiles.Count,
    testFiles = testFiles.Count,
    testFilesWithIf = census.Count(c => c.HasIf),
    testFilesWithParseErrors = census.Count(c => c.Errors > 0),
    testFilesWithoutTests = new
    {
        count = noTests.Count,
        share = Share(noTests.Count, testFiles.Count),
        topFolders = noTests.GroupBy(c => string.Join('/', c.Path.Split('/').Take(2)), StringComparer.Ordinal)
            .OrderByDescending(g => g.Count()).Take(15).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal),
    },
    testMethods = methods,
    testMethodsBySuffix = census.Sum(c => c.TestMethodsBySuffix),
    dataRows = census.Sum(c => c.DataRows),
    tests = methods + census.Sum(c => c.DataRows),
    fingerprinted = census.Sum(c => c.Fingerprinted),
    frameworks = Sum(c => c.Frameworks),
    librariesByFile = census.SelectMany(c => c.Libraries).GroupBy(l => l, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal),
    otherMethodAttributes = Sum(c => c.OtherMethodAttributes).OrderByDescending(p => p.Value).Take(30)
        .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
    projects = new { count = projects.Count, withGlobalUsingsInCs = projects.WithGlobalUsings, withMsBuildUsings = projects.WithMsBuildUsings },
    replay = new
    {
        commits = replay.Count,
        oldest = replay.Count == 0 ? null : replay[^1].Sha,
        changedCsFiles = Stats.Percentiles([.. replay.Select(c => (double)c.Files.Count)]),
        changedTestFiles = Stats.Percentiles([.. replay.Select(c => (double)c.Files.Count(f => f.IsTest))]),
    },
    identityScan = new
    {
        files = testFiles.Count,
        firstPassMs = Math.Round(firstScan.Sum(), 1),
        warmMs = Math.Round(warmScan.Sum(), 1),
        warmPerFileMs = Stats.Percentiles(warmScan),
    },
    census = new
    {
        c1 = new
        {
            methods = census.Sum(c => c.C1Resolvable + c.C1MsBuild + c.C1Unresolved),
            share = Share(census.Sum(c => c.C1Resolvable + c.C1MsBuild + c.C1Unresolved), methods),
            resolvedByCsUsings = census.Sum(c => c.C1Resolvable),
            resolvedByMsBuildUsings = census.Sum(c => c.C1MsBuild),
            unresolved = census.Sum(c => c.C1Unresolved),
            unresolvedShare = Share(census.Sum(c => c.C1Unresolved), methods),
        },
        c2 = new
        {
            methods = census.Sum(c => c.C2Alias + c.C2Global + c.C2MsBuild + c.C2Invisible),
            share = Share(census.Sum(c => c.C2Alias + c.C2Global + c.C2MsBuild + c.C2Invisible), methods),
            alias = census.Sum(c => c.C2Alias),
            globalUsingInCs = census.Sum(c => c.C2Global),
            msBuildUsing = census.Sum(c => c.C2MsBuild),
            msBuildUsingShare = Share(census.Sum(c => c.C2MsBuild), methods),
            msBuildUsingByLibrary = Sum(c => c.C2MsBuildByLibrary),
            invisible = census.Sum(c => c.C2Invisible),
            invisibleShare = Share(census.Sum(c => c.C2Invisible), methods),
            invisibleByLibrary = Sum(c => c.C2InvisibleByLibrary),
            frameworkAssertNotInFile = Sum(c => c.C2Framework),
        },
        c4 = new
        {
            sites = census.Sum(c => c.TimeoutSites),
            literal = census.Sum(c => c.TimeoutLiteral),
            sameFileConstant = census.Sum(c => c.TimeoutSameFile),
            unresolved = census.Sum(c => c.TimeoutUnresolved),
            implicitDefault = census.Sum(c => c.TimeoutImplicitDefault),
            methods = census.Sum(c => c.C4Methods),
            share = Share(census.Sum(c => c.C4Methods), methods),
            methodsExcludingImplicitDefault = census.Sum(c => c.C4MethodsExplicit),
            shareExcludingImplicitDefault = Share(census.Sum(c => c.C4MethodsExplicit), methods),
        },
        c6 = new
        {
            testFilesWithIfShare = Share(census.Count(c => c.HasIf), testFiles.Count),
            inactiveWithNoDefines = inactiveP1 + lostP4,
            share = Share(inactiveP1 + lostP4, totalMethods),
            byKind = ByKind(c => c.InactiveP1).Concat(ByKind(c => c.LostP4)).GroupBy(p => p.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Sum(p => p.Value), StringComparer.Ordinal),
        },
    },
    preprocessor = new
    {
        totalMethods,
        p1 = new
        {
            lost = inactiveP1 + lostP4,
            share = Share(inactiveP1 + lostP4, totalMethods),
            byKind = ByKind(c => c.InactiveP1).Concat(ByKind(c => c.LostP4)).GroupBy(p => p.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Sum(p => p.Value), StringComparer.Ordinal),
            ms = Math.Round(census.Sum(c => c.P1Ms), 1),
        },
        p4 = new
        {
            lost = lostP4,
            share = Share(lostP4, totalMethods),
            byKind = ByKind(c => c.LostP4),
            extraParses = census.Count(c => c.HasIf),
            allSymbolsTreeFails = census.Count(c => c.AllSymbolsTreeFails),
            extraMs = Math.Round(census.Sum(c => c.P4ExtraMs), 1),
        },
        underOtherSymbol = underOther,
        underOtherSymbolShare = Share(underOther, totalMethods),
        p2Triggered = Share(lostP4, totalMethods) > 1 || Share(underOther, totalMethods) > 1,
    },
};

string summaryPath = Path.Combine(output, name + ".json");
File.WriteAllText(summaryPath, JsonSerializer.Serialize(summary, json));
Console.WriteLine(File.ReadAllText(summaryPath));
return 0;
