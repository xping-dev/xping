// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using Xping.Core.Results;

namespace Xping.Benchmarks.Check;

/// <summary>
/// Spec 038 §12.3's bar over the runs' <c>--format json</c> results: the median of each stage and of
/// the total, the total under <see cref="CheckBudget.Total"/>, and every targeted stage under 1.5× its
/// <see cref="CheckBudget.Targets"/> entry. The budget is read from the CLI's own constants.
/// </summary>
internal sealed class StageReport
{
    public const double Slack = 1.5;

    // The stages a run over the fixture must list: everything but provider and posting (no provider
    // without network, §12.3). Without them the benchmark would pass by measuring less.
    private static readonly string[] Required =
        [CheckStages.Startup, CheckStages.Git, CheckStages.Analysis, CheckStages.Import, CheckStages.History, CheckStages.Rules, CheckStages.Policy];

    private readonly List<string> _problems = [];
    private readonly List<Run> _runs = [];

    private StageReport()
    {
    }

    public bool Passed => _problems.Count == 0;

    public static StageReport Read(string directory)
    {
        var report = new StageReport();
        string[] files = Directory.Exists(directory)
            ? [.. Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal)]
            : [];
        if (files.Length == 0)
            report._problems.Add($"No results in {directory}.");

        foreach (string file in files)
        {
            try
            {
                report._runs.Add(Run.Parse(Path.GetFileNameWithoutExtension(file), File.ReadAllBytes(file)));
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                report._problems.Add($"{Path.GetFileName(file)} is not a check result: {e.Message}");
            }
        }

        foreach (Run run in report._runs)
            report._problems.AddRange(run.Problems());

        return report;
    }

    public string ToMarkdown()
    {
        var text = new StringBuilder();
        text.Append("## `xping check` benchmark (Spec 038 §12.3)\n\n");
        if (_runs.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"Median of {_runs.Count} runs. Limit: {Slack}× the stage's target; the total's is the budget.\n\n");
            text.Append("| Stage | Median | Target | Limit | Runs | |\n|---|---:|---:|---:|---|---|\n");
            foreach (string stage in CheckStages.Order)
            {
                long[] times = [.. _runs.Select(r => r.Stages.GetValueOrDefault(stage, -1)).Where(t => t >= 0)];
                if (times.Length == 0)
                    continue;

                long median = Median(times);
                string target = "—", limit = "—", verdict = string.Empty;
                if (CheckBudget.Targets.TryGetValue(stage, out TimeSpan budget))
                {
                    double max = budget.TotalMilliseconds * Slack;
                    target = Ms(budget.TotalMilliseconds);
                    limit = Ms(max);
                    verdict = median < max ? "ok" : "**over**";
                    if (median >= max)
                        _problems.Add(string.Create(CultureInfo.InvariantCulture, $"{stage}: median {Ms(median)}, over its limit of {limit} ({Slack}× {target})."));
                }

                text.Append(CultureInfo.InvariantCulture, $"| `{stage}` | {Ms(median)} | {target} | {limit} | {string.Join(", ", times.Select(t => Ms(t)))} | {verdict} |\n");
            }

            long total = Median([.. _runs.Select(r => r.TotalMs)]);
            double totalLimit = CheckBudget.Total.TotalMilliseconds;
            if (total >= totalLimit)
                _problems.Add($"total: median {Ms(total)}, over the {Ms(totalLimit)} budget.");

            text.Append(CultureInfo.InvariantCulture, $"| **total** | {Ms(total)} | {Ms(totalLimit)} | {Ms(totalLimit)} | {string.Join(", ", _runs.Select(r => Ms(r.TotalMs)))} | {(total < totalLimit ? "ok" : "**over**")} |\n\n");

            Run first = _runs[0];
            text.Append(CultureInfo.InvariantCulture, $"Exit codes: {string.Join(", ", _runs.Select(r => r.ExitCode))}. History: {first.History}. Findings: {first.Findings}. Diagnostics: {(first.Diagnostics.Count == 0 ? "none" : string.Join(", ", first.Diagnostics))}.\n\n");
        }

        text.Append(_problems.Count == 0 ? "**Passed.**\n" : "**Failed:**\n\n" + string.Concat(_problems.Distinct(StringComparer.Ordinal).Select(p => $"- {p}\n")));
        return text.ToString();
    }

    private static long Median(long[] values)
    {
        Array.Sort(values);
        int middle = values.Length / 2;
        return values.Length % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }

    private static string Ms(double ms) => string.Create(CultureInfo.InvariantCulture, $"{ms:#,0} ms");

    private sealed record Run(string Name, int ExitCode, long TotalMs, Dictionary<string, long> Stages, string History, int Findings, IReadOnlyList<string> Diagnostics)
    {
        public static Run Parse(string name, byte[] json)
        {
            using var document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            JsonElement timing = root.GetProperty("timing");
            var stages = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (JsonElement stage in timing.GetProperty("stages").EnumerateArray())
                stages[stage.GetProperty("name").GetString()!] = stage.GetProperty("durationMs").GetInt64();

            JsonElement inputs = root.GetProperty("inputs");
            string history = inputs.TryGetProperty("history", out JsonElement h) ? h.GetProperty("state").GetString()! : "skipped";
            string[] diagnostics = [.. root.GetProperty("diagnostics").EnumerateArray().Select(d => d.GetProperty("code").GetString()!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            return new Run(
                name,
                root.GetProperty("exitCode").GetInt32(),
                timing.GetProperty("durationMs").GetInt64(),
                stages,
                history,
                root.GetProperty("findings").GetArrayLength(),
                diagnostics);
        }

        // The run must be the check §12.3 describes, or its times say nothing.
        public IEnumerable<string> Problems()
        {
            if (ExitCode is not (0 or 1))
                yield return $"{Name}: exit code {ExitCode}; the check failed rather than ran.";
            if (History != "available")
                yield return $"{Name}: history is {History}, not available; the history stage measured nothing.";

            foreach (string stage in Required.Where(s => !Stages.ContainsKey(s)))
                yield return $"{Name}: no `{stage}` stage.";
        }
    }
}
