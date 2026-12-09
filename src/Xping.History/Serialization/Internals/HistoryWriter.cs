// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.History.Serialization.Internals;

/// <summary>
/// Writes the model in Spec 006 §2's canonical form: properties in schema order, no null outside
/// window samples, no empty optional array or object, lists sorted as the spec says. The same model
/// gives the same text whatever order its lists came in, except windows, whose order is the fold's.
/// </summary>
internal static class HistoryWriter
{
    public static string Meta(HistoryMeta meta)
    {
        var w = new CanonicalJsonWriter();
        w.BeginObject();
        Header(w, HistoryKinds.Meta);
        w.Name("createdAt");
        w.Timestamp(meta.CreatedAt);
        Producer(w, meta.Producer);
        w.EndObject();
        return w.ToString();
    }

    public static string Run(RunFile run)
    {
        var w = new CanonicalJsonWriter();
        w.BeginObject();
        Header(w, HistoryKinds.Run);
        Producer(w, run.Producer);
        RunInfo(w, run.Run);
        if (run.Backfilled)
        {
            w.Name("backfilled");
            w.True();
        }

        Environment(w, run.Environment);

        if (run.Aliases.Count > 0)
        {
            w.Name("aliases");
            w.BeginArray(lines: true);
            foreach (RunAlias alias in run.Aliases.OrderBy(a => a.From, StringComparer.Ordinal).ThenBy(a => a.To, StringComparer.Ordinal))
                Alias(w, alias.From, alias.To);
            w.EndArray();
        }

        w.Name("tests");
        w.BeginArray(lines: true);
        foreach (RunTest test in run.Tests.OrderBy(t => t.Key, StringComparer.Ordinal).ThenBy(t => t.Target, StringComparer.Ordinal))
            Test(w, test);
        w.EndArray();

        w.EndObject();
        return w.ToString();
    }

    public static string State(StatsState state)
    {
        var w = new CanonicalJsonWriter();
        w.BeginObject();
        Header(w, HistoryKinds.State);
        Producer(w, state.Producer);
        w.Name("compactedAt");
        w.Timestamp(state.CompactedAt);
        w.Property("window", state.Window);
        w.Property("retainDays", state.RetainDays);
        w.TimestampProperty("prunedBefore", state.PrunedBefore);
        w.Property("prunedRuns", state.PrunedRuns);

        w.Name("folded");
        w.BeginArray(lines: true);
        foreach (FoldedRun run in state.Folded.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            w.BeginObject();
            w.Property("path", run.Path);
            w.TimestampProperty("startedAt", run.StartedAt);
            w.EndObject();
        }

        w.EndArray();

        w.Name("aliases");
        w.BeginArray(lines: true);
        foreach (AliasRecord alias in state.Aliases.OrderBy(a => a.From, StringComparer.Ordinal).ThenBy(a => a.To, StringComparer.Ordinal))
        {
            w.BeginObject();
            w.Property("from", alias.From);
            w.Property("to", alias.To);
            w.Property("firstSeen", alias.FirstSeen);
            w.TimestampProperty("firstSeenAt", alias.FirstSeenAt);
            w.Property("status", WireNames<AliasStatus>.Of(alias.Status));
            w.EndObject();
        }

        w.EndArray();

        if (state.ChangeTotals is { } totals)
        {
            w.Name("changeTotals");
            w.BeginObject();
            w.Property("analyzed", totals.Analyzed);
            w.Property("withFindings", totals.WithFindings);
            w.TimestampProperty("firstRecordedAt", totals.FirstRecordedAt);
            w.TimestampProperty("lastRecordedAt", totals.LastRecordedAt);
            Findings(w, totals.Findings);
            w.EndObject();
        }

        w.EndObject();
        return w.ToString();
    }

    public static string Change(ChangeFile change)
    {
        var w = new CanonicalJsonWriter();
        w.BeginObject();
        Header(w, HistoryKinds.Change);
        Producer(w, change.Producer);
        w.Property("commitSha", change.CommitSha);
        w.Property("parentSha", change.ParentSha);
        w.TimestampProperty("recordedAt", change.RecordedAt);
        Findings(w, change.Findings);
        w.EndObject();
        return w.ToString();
    }

    private static void Findings(CanonicalJsonWriter w, IReadOnlyList<ChangeFindingCount> findings)
    {
        w.Name("findings");
        w.BeginArray(lines: true);
        foreach (ChangeFindingCount finding in findings.OrderBy(f => f.RuleId, StringComparer.Ordinal))
        {
            w.BeginObject();
            w.Property("ruleId", finding.RuleId);
            w.Property("count", finding.Count);
            w.Property("suppressed", finding.Suppressed);
            w.EndObject();
        }

        w.EndArray();
    }

    public static string Shard(StatsShard shard)
    {
        var w = new CanonicalJsonWriter();
        w.BeginObject();
        Header(w, HistoryKinds.Shard);
        w.Name("entries");
        w.BeginArray(lines: true);
        IEnumerable<StatsEntry> entries = shard.Entries
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .ThenBy(e => e.EnvironmentKey, StringComparer.Ordinal)
            .ThenBy(e => e.Target, StringComparer.Ordinal);
        foreach (StatsEntry entry in entries)
            Entry(w, entry);
        w.EndArray();
        w.EndObject();
        return w.ToString();
    }

    private static void Header(CanonicalJsonWriter w, string kind)
    {
        w.Property("schemaVersion", HistoryJson.CurrentVersion);
        w.Property("kind", kind);
    }

    private static void Producer(CanonicalJsonWriter w, HistoryProducer producer)
    {
        w.Name("producer");
        w.BeginObject();
        w.Property("name", producer.Name);
        w.Property("version", producer.Version);
        w.EndObject();
    }

    private static void RunInfo(CanonicalJsonWriter w, RunInfo run)
    {
        w.Name("run");
        w.BeginObject();
        w.Property("provider", WireNames<CiProvider>.Of(run.Provider));
        w.Property("repository", run.Repository);
        w.Property("runId", run.RunId);
        w.Property("runAttempt", run.RunAttempt);
        w.Property("jobAttempt", run.JobAttempt);
        w.Property("commitSha", run.CommitSha);
        w.Property("branch", run.Branch);
        w.TimestampProperty("startedAt", run.StartedAt);
        w.TimestampProperty("recordedAt", run.RecordedAt);
        w.EndObject();
    }

    // runner.name is sensitive (Spec 001 §3.9): never written, whatever the model holds.
    private static void Environment(CanonicalJsonWriter w, SessionEnvironment environment)
    {
        w.Name("environment");
        w.BeginObject();
        w.Property("key", environment.Key);
        w.Property("keySource", WireNames<EnvironmentKeySource>.Of(environment.KeySource));

        RunnerClass? runnerClass = environment.RunnerClass;
        if (runnerClass is not null
            && (runnerClass.Os is not null || runnerClass.Arch is not null || runnerClass.Image is not null
                || runnerClass.Pool is not null || runnerClass.Tags is { Count: > 0 }))
        {
            w.Name("runnerClass");
            w.BeginObject();
            w.Property("os", runnerClass.Os is { } os ? WireNames<RunnerOs>.Of(os) : null);
            w.Property("arch", runnerClass.Arch is { } arch ? WireNames<RunnerArch>.Of(arch) : null);
            w.Property("image", runnerClass.Image);
            w.Property("pool", runnerClass.Pool);
            if (runnerClass.Tags is { Count: > 0 } tags)
            {
                w.Name("tags");
                w.BeginArray();
                foreach (string tag in tags.Order(StringComparer.Ordinal))
                    w.String(tag);
                w.EndArray();
            }

            w.EndObject();
        }

        if (environment.Job is { } job && (job.Name is not null || job.MatrixLeg is not null))
        {
            w.Name("job");
            w.BeginObject();
            w.Property("name", job.Name);
            w.Property("matrixLeg", job.MatrixLeg);
            w.EndObject();
        }

        if (environment.Runner is { } runner && (runner.Type is not null || runner.CpuCount is not null))
        {
            w.Name("runner");
            w.BeginObject();
            w.Property("type", runner.Type is { } type ? WireNames<RunnerType>.Of(type) : null);
            w.Property("cpuCount", runner.CpuCount);
            w.EndObject();
        }

        w.EndObject();
    }

    private static void Alias(CanonicalJsonWriter w, string from, string to)
    {
        w.BeginObject();
        w.Property("from", from);
        w.Property("to", to);
        w.EndObject();
    }

    private static void Test(CanonicalJsonWriter w, RunTest test)
    {
        w.BeginObject();
        w.Property("key", test.Key);
        w.Property("target", test.Target);
        w.Property("outcome", WireNames<RunOutcome>.Of(test.Outcome));
        w.DurationProperty("durationMs", test.DurationMs);

        if (test.TimeoutBudget is { } budget)
        {
            w.Name("timeoutBudget");
            w.BeginObject();
            w.Property("kind", WireNames<TimeoutBudgetKind>.Of(budget.Kind));
            if (budget.Kind == TimeoutBudgetKind.Declared && budget.Budget is { } ms)
            {
                w.Name("ms");
                w.Duration((decimal)ms.Ticks / TimeSpan.TicksPerMillisecond);
            }

            w.EndObject();
        }

        if (test.Attempts.Count > 0)
        {
            w.Name("attempts");
            w.BeginArray();
            foreach (RunAttempt attempt in test.Attempts.OrderBy(a => a.Origin).ThenBy(a => a.Number))
            {
                w.BeginObject();
                w.Property("number", attempt.Number);
                w.Property("origin", WireNames<AttemptOrigin>.Of(attempt.Origin));
                w.Property("outcome", WireNames<AttemptOutcome>.Of(attempt.Outcome));
                w.DurationProperty("durationMs", attempt.DurationMs);
                if (attempt.Signature is { } signature)
                {
                    w.Name("signature");
                    Signature(w, signature);
                }

                w.Property("excerpt", attempt.Excerpt);
                w.EndObject();
            }

            w.EndArray();
        }

        w.EndObject();
    }

    private static void Entry(CanonicalJsonWriter w, StatsEntry entry)
    {
        w.BeginObject();
        w.Property("key", entry.Key);
        w.Property("environmentKey", entry.EnvironmentKey);
        w.Property("target", entry.Target);
        w.Property("runs", entry.Runs);
        w.Property("flakyRuns", entry.FlakyRuns);
        w.Property("finalFailures", entry.FinalFailures);
        w.Property("runsSinceLastFailure", entry.RunsSinceLastFailure);
        w.TimestampProperty("firstSeen", entry.FirstSeen);
        w.TimestampProperty("lastFailure", entry.LastFailure);

        w.Name("window");
        w.BeginArray(lines: true);
        foreach (WindowSample sample in entry.Window)
        {
            w.BeginArray();
            w.Integer(sample.StartedAt.ToUnixTimeMilliseconds());
            w.String(WireNames<RunOutcome>.Of(sample.Outcome));

            // The one null in history (§6.3): it keeps the sample positional.
            if (sample.DurationMs is { } duration)
                w.Duration(duration);
            else
                w.Null();

            w.Integer(sample.Attempts);
            if (sample.Signature is { } signature)
                Signature(w, signature);
            w.EndArray();
        }

        w.EndArray();
        w.EndObject();
    }

    /// <summary>A signature's canonical JSON, as a window sample holds it. Orders samples (Spec 006 §7.1).</summary>
    public static string Signature(FailureSignature signature)
    {
        var w = new CanonicalJsonWriter();
        Signature(w, signature);
        return w.ToString();
    }

    private static void Signature(CanonicalJsonWriter w, FailureSignature signature)
    {
        w.BeginObject();
        w.Property("version", signature.Version);
        w.Property("hash", signature.Hash);
        w.Property("dialect", WireNames<SignatureDialect>.Of(signature.Dialect));
        w.Property("quality", WireNames<SignatureQuality>.Of(signature.Quality));
        w.Property("exceptionType", signature.ExceptionType);
        w.Property("site", signature.Site is { } site ? WireNames<FailureSite>.Of(site) : null);
        w.EndObject();
    }
}
