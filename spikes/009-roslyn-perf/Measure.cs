// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Xping.Spikes.RoslynPerf;

/// <summary>The census's per-file line, as much as the measurements need.</summary>
#pragma warning disable CA1812 // Instantiated by System.Text.Json.
internal sealed record CensusLine(string Path, int TestMethods, int DataRows, int UnionMethods);
#pragma warning restore CA1812

/// <summary>Phase 2's measurements: the synthetic PR (§4, §6) and the real-PR replay (§4).</summary>
internal static class Measure
{
    private const int TestFilesPerPr = 15;
    private const int ProductionFilesPerPr = 25;

    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public static readonly JsonSerializerOptions JsonIndented = new(Json) { WriteIndented = true };

    /// <summary>
    /// One synthetic-PR run, meant as one cold process (§5.2). Appends one JSON line to <paramref name="output"/>.
    /// <paramref name="scanTests"/> limits the identity scan to random test files holding about that many
    /// tests (B1's ~5 000-test repo); null scans every test file.
    /// </summary>
    public static void Synthetic(string repo, string name, string censusFile, int seed, int? scanTests, int parallel, int repeat, string output)
    {
        // Everything is read before the clock starts (§2): git and disk are Spec 011's stage.
        List<CensusLine> census = [.. File.ReadLines(censusFile).Select(l => JsonSerializer.Deserialize<CensusLine>(l, Json)!)];
        List<string> production = [.. Git.CSharpFiles(repo).Where(p => !TestPaths.IsTest(p))];
        Random random = new(seed);

        List<CensusLine> withTests = [.. census.Where(c => c.UnionMethods > 0)];
        List<string> prTests = [.. Shuffle(withTests, random).Take(TestFilesPerPr).Select(c => c.Path)];
        List<string> prProduction = [.. Shuffle(production, random).Take(ProductionFilesPerPr)];

        List<CensusLine> scan = census;
        if (scanTests is { } limit && census.Sum(c => c.TestMethods + c.DataRows) > limit)
        {
            scan = [];
            int tests = 0;
            foreach (CensusLine c in Shuffle(census, random))
            {
                if (tests >= limit)
                    break;
                scan.Add(c);
                tests += c.TestMethods + c.DataRows;
            }
        }

        string Read(string path) => File.ReadAllText(Path.Combine(repo, path));
        List<string> testSides = [.. prTests.SelectMany(p => { string t = Read(p); return new[] { t, t }; })];
        List<string> productionSides = [.. prProduction.SelectMany(p => { string t = Read(p); return new[] { t, t }; })];
        List<string> scanTexts = [.. scan.Select(c => Read(c.Path))];

        List<double> prMs = [];
        List<double> scanMs = [];
        long peakAfterFirst = 0;
        for (int i = 0; i < repeat; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            _ = Workload.Run(testSides, Workload.TestFile, parallel) + Workload.Run(productionSides, Workload.ProductionFile, parallel);
            prMs.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);

            long t1 = Stopwatch.GetTimestamp();
            _ = Workload.Run(scanTexts, Workload.IdentityScan, parallel);
            scanMs.Add(Stopwatch.GetElapsedTime(t1).TotalMilliseconds);

            if (i == 0)
                peakAfterFirst = Peak();
        }

        using Process self = Process.GetCurrentProcess();
        var line = new
        {
            repo = name,
            seed,
            parallel,
            scanSubset = scan.Count < census.Count,
            scanFiles = scan.Count,
            scanTests = scan.Sum(c => c.TestMethods + c.DataRows),
            prMs = Math.Round(prMs[0], 1),
            scanMs = Math.Round(scanMs[0], 1),
            totalMs = Math.Round(prMs[0] + scanMs[0], 1),
            warmTotalMs = repeat > 1 ? Math.Round(prMs[^1] + scanMs[^1], 1) : (double?)null,
            peakWorkingSetMb = Math.Round(peakAfterFirst / 1048576.0, 1),
            processUptimeMs = Math.Round((DateTime.Now - self.StartTime).TotalMilliseconds, 1),
        };
        File.AppendAllText(output, JsonSerializer.Serialize(line, Json) + "\n");
        Console.WriteLine(JsonSerializer.Serialize(line, Json));
    }

    /// <summary>The real-PR replay (§4): both sides of every changed file, warm, per level and per PR.</summary>
    public static void RealPrs(string repo, string name, string output)
    {
        List<ReplayCommit> commits = Replay.Commits(repo, 50);
        Dictionary<string, string> blobs = ReadBlobs(repo, Replay.Blobs(commits));
        List<(string Text, bool IsTest)> sides = [.. commits.SelectMany(c => c.Files)
            .SelectMany(f => new[] { f.BaseBlob, f.HeadBlob }.OfType<string>().Select(b => (blobs[b], f.IsTest)))];

        // Warm-up: one untimed pass of everything, so JIT is out of the numbers.
        foreach ((string text, bool isTest) in sides)
            _ = isTest ? Workload.TestFile(text) : Workload.ProductionFile(text);

        static double Time(Func<int> work)
        {
            long t0 = Stopwatch.GetTimestamp();
            _ = work();
            return Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }

        List<double> l0 = [], l1 = [], l2 = [], productionWork = [];
        List<double> perPr = [];
        foreach (ReplayCommit commit in commits)
        {
            double pr = 0;
            foreach (ChangedFile f in commit.Files)
            {
                foreach (string blob in new[] { f.BaseBlob, f.HeadBlob }.OfType<string>())
                {
                    string text = blobs[blob];
                    l0.Add(Time(() => Walkers.Parse(text).Length));
                    if (f.IsTest)
                    {
                        l1.Add(Time(() => Walkers.FindTests(Walkers.Parse(text)).Count));
                        double full = Time(() => Workload.TestFile(text));
                        l2.Add(full);
                        pr += full;
                    }
                    else
                    {
                        double full = Time(() => Workload.ProductionFile(text));
                        productionWork.Add(full);
                        pr += full;
                    }
                }
            }

            perPr.Add(pr);
        }

        var summary = new
        {
            repo = name,
            commits = commits.Count,
            newest = commits.FirstOrDefault()?.Sha,
            oldest = commits.LastOrDefault()?.Sha,
            fileSides = sides.Count,
            testFileSides = sides.Count(s => s.IsTest),
            changedFilesPerPr = Stats.Percentiles([.. commits.Select(c => (double)c.Files.Count)]),
            changedTestFilesPerPr = Stats.Percentiles([.. commits.Select(c => (double)c.Files.Count(f => f.IsTest))]),
            fileSizeKb = Stats.Percentiles([.. sides.Select(s => Encoding.UTF8.GetByteCount(s.Text) / 1024.0)]),
            perFileMs = new
            {
                l0 = Stats.Percentiles(l0),
                l1 = Stats.Percentiles(l1),
                l2 = Stats.Percentiles(l2),
                productionTypes = Stats.Percentiles(productionWork),
            },
            perPrMs = Stats.Percentiles(perPr),
        };
        File.WriteAllText(Path.Combine(output, name + ".replay.json"), JsonSerializer.Serialize(summary, JsonIndented));
        Console.WriteLine(JsonSerializer.Serialize(summary, JsonIndented));
    }

    /// <summary>Folds the synthetic runs into <c>&lt;name&gt;.timings.json</c> with the replay summary.</summary>
    public static void Summarize(string name, string output)
    {
        List<JsonElement> runs = [.. File.ReadLines(Path.Combine(output, name + ".synthetic.jsonl")).Select(l => JsonSerializer.Deserialize<JsonElement>(l))];
        object Group(IEnumerable<JsonElement> group)
        {
            List<JsonElement> g = [.. group];
            List<double> warm = [.. g.Where(r => r.GetProperty("warmTotalMs").ValueKind == JsonValueKind.Number).Select(r => r.GetProperty("warmTotalMs").GetDouble())];
            return new
            {
                runs = g.Count,
                scanSubset = g[0].GetProperty("scanSubset").GetBoolean(),
                parallel = g[0].GetProperty("parallel").GetInt32(),
                scanTests = Stats.Percentiles([.. g.Select(r => (double)r.GetProperty("scanTests").GetInt32())]),
                totalMs = Stats.Percentiles([.. g.Select(r => r.GetProperty("totalMs").GetDouble())]),
                prMs = Stats.Percentiles([.. g.Select(r => r.GetProperty("prMs").GetDouble())]),
                scanMs = Stats.Percentiles([.. g.Select(r => r.GetProperty("scanMs").GetDouble())]),
                warmTotalMs = warm.Count == 0 ? null : Stats.Percentiles(warm),
                peakWorkingSetMb = Stats.Percentiles([.. g.Select(r => r.GetProperty("peakWorkingSetMb").GetDouble())]),
                processUptimeMs = Stats.Percentiles([.. g.Select(r => r.GetProperty("processUptimeMs").GetDouble())]),
            };
        }

        string Key(JsonElement r) => string.Create(CultureInfo.InvariantCulture,
            $"{(r.GetProperty("scanSubset").GetBoolean() ? "subset5000" : "fullScan")}-parallel{r.GetProperty("parallel").GetInt32()}{(r.GetProperty("warmTotalMs").ValueKind == JsonValueKind.Number ? "-warm" : string.Empty)}");

        string replayPath = Path.Combine(output, name + ".replay.json");
        var timings = new
        {
            repo = name,
            synthetic = runs.GroupBy(Key, StringComparer.Ordinal).ToDictionary(g => g.Key, Group, StringComparer.Ordinal),
            replay = File.Exists(replayPath) ? JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(replayPath)) : (JsonElement?)null,
        };
        File.WriteAllText(Path.Combine(output, name + ".timings.json"), JsonSerializer.Serialize(timings, JsonIndented));
        Console.WriteLine(JsonSerializer.Serialize(timings, JsonIndented));
    }

    /// <summary>Peak resident set: VmHWM on Linux (B3's measure), the runtime's figure elsewhere.</summary>
    private static long Peak()
    {
        const string status = "/proc/self/status";
        if (File.Exists(status))
        {
            string? line = File.ReadLines(status).FirstOrDefault(l => l.StartsWith("VmHWM:", StringComparison.Ordinal));
            if (line is not null)
                return long.Parse(line["VmHWM:".Length..].Trim().Split(' ')[0], CultureInfo.InvariantCulture) * 1024;
        }

        using Process self = Process.GetCurrentProcess();
        self.Refresh();
        return Math.Max(self.PeakWorkingSet64, self.WorkingSet64);
    }

    private static List<T> Shuffle<T>(IEnumerable<T> items, Random random)
    {
        List<T> list = [.. items];
        for (int i = list.Count - 1; i > 0; i--)
        {
#pragma warning disable CA5394 // Seeded on purpose: a run's file pick must be reproducible, not secret.
            int j = random.Next(i + 1);
#pragma warning restore CA5394
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }

    /// <summary>Reads blobs with one <c>git cat-file --batch</c>, decoded as UTF-8 (BOM dropped).</summary>
    private static Dictionary<string, string> ReadBlobs(string repo, IEnumerable<string> oids)
    {
        ProcessStartInfo info = new("git") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (string a in new[] { "-C", repo, "cat-file", "--batch" })
            info.ArgumentList.Add(a);
        using Process process = Process.Start(info) ?? throw new InvalidOperationException("git did not start");

        List<string> list = [.. oids];
        Task writer = Task.Run(() =>
        {
            foreach (string oid in list)
                process.StandardInput.Write(oid + "\n");
            process.StandardInput.Close();
        });

        Dictionary<string, string> blobs = new(StringComparer.Ordinal);
        Stream stdout = process.StandardOutput.BaseStream;
        UTF8Encoding utf8 = new(false);
        foreach (string oid in list)
        {
            string header = ReadLine(stdout);
            string[] parts = header.Split(' ');
            if (parts.Length < 3 || parts[1] != "blob")
                throw new InvalidOperationException($"blob {oid}: {header}");
            byte[] content = new byte[int.Parse(parts[2], CultureInfo.InvariantCulture)];
            stdout.ReadExactly(content);
            _ = stdout.ReadByte(); // the newline after the content
            blobs[oid] = utf8.GetString(content).TrimStart('﻿');
        }

        writer.Wait();
        process.WaitForExit();
        return blobs;
    }

    private static string ReadLine(Stream stream)
    {
        List<byte> bytes = [];
        for (int b = stream.ReadByte(); b is not ('\n' or -1); b = stream.ReadByte())
            bytes.Add((byte)b);
        return Encoding.ASCII.GetString([.. bytes]);
    }
}
