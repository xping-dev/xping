---
spec: "052"
status: done
depends_on: ["001", "005", "006", "008", "022", "023", "024", "026", "040", "041"]
---

# Spec 052: Backfill Core (`xping backfill`)

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-052-backfill-core-xping-backfill) (pre-spec §3 value layers, §11.9). This file says exactly what to build.
> Contract: the command `xping backfill` (§3), its pipeline (§4), which runs it imports and why a second run adds nothing (§5), how a past job gets its environment key (§6), and the source contract Specs 053–055 implement (§7). Code: `BackfillPipeline` in `Xping.Cli/Backfill`; `IBackfillSource` and its records in `Xping.Providers.Abstractions/Backfill` (replaces Spec 008 §10's sketch); `ICiProviderAdapter.CreateBackfillSource`.
> Five new diagnostics: XPD079 `BackfillUnavailable` (error); XPD080 `RunsNotBackfilled`, XPD081 `BackfillStopped`, XPD083 `BackfillKeyApproximate` (warnings); XPD082 `BackfillIntoCompactedHistory` (info). No new exit code, config key, package or public schema change. Backfill writes no change files (§14). A source may follow its provider's one redirect to documented artifact storage, under AGENTS.md's backfill exception (O1, decided by the user 2026-12-03; Spec 055 §7.2, Spec 054 §7.1).

## 1. Summary

A new team's history is empty, so every history verdict starts at "no baseline" (Spec 025 §7). `xping backfill` fills it from the CI provider's own records of past default-branch runs: it lists them through a **source** (Specs 053–055, one per provider), fetches each job's test results, and writes run files (Spec 006 §5) with `backfilled: true`, through the same projection and store `record` uses (Spec 040 §4.7, §4.8).

This spec is the provider-neutral part: the command, the pipeline, idempotence and resume, the environment key of a past job, batching, rate limits and the contract a source implements. It fetches nothing itself.

Rules of thumb:

- **A run lands once, whoever writes it.** A run is skipped when any run file of it is already in history, by commit and run id, whatever its job attempt or environment key (§5.2). So a second backfill adds nothing, a backfill after `record` adds nothing for the runs `record` saw, and a GitLab or Azure DevOps fan-in (Spec 040 §7.1) is never doubled.
- **A run is written whole or not at all.** All its files go into one append (one commit). A run with one job that failed to fetch or import is left for the next backfill, which finds it missing and tries again.
- **Resume is "run it again".** No state file, no cursor: the history is the record of what was imported (§5.3). CI jobs have no disk that survives them.
- **Same history as `record`.** A past job is described by the same values a live run has (Spec 008 §10): run block, job attempt, job start, environment parts. Where a source can't rebuild a part, the file still lands and the run is counted as approximate (§6).
- **Deterministic.** The same provider data and the same history give the same paths and the same bytes, apart from `run.recordedAt` and `producer` (§5.4).

## 2. Conventions

As Spec 040 §2. A **run** is one provider run (GitHub workflow run, GitLab pipeline, Azure DevOps build) with all its attempts; a **job** is one job of one attempt of it (GitHub job of attempt n, GitLab job, Azure DevOps job attempt). "The source" is the `IBackfillSource` the adapter built (§7).

## 3. Command

```
xping backfill [--since <date>] [--max-runs <n>] [--history-ref <branch>] [--provider auto|github|gitlab|azure-devops|none]
               [--dry-run] [--verbose]
```

- `--since <date>`: import runs whose run started on or after it (ISO 8601; a date alone is midnight UTC). Default: now − `history.retainDays` (Spec 005, 90). Older runs are still allowed: they fold into the counters and are pruned by the next `compact` (Spec 006 §10).
- `--max-runs <n>`: add at most n runs (1 or more). Only added runs count, so a rerun never spends its budget on runs it can't add (already in history, without results, failed). Default: no limit. A later backfill continues where this one stopped (§5.3).
- `--dry-run`: every stage, nothing appended; the lines of §4.9 say `Would add`. It needs the same context and credentials as a real run, as `compact --dry-run` (Spec 041 §3).
- `--history-ref` (Spec 005 §9), `--provider` (Spec 008 §8).
- Parse errors are exit 64: a bad date, `--max-runs` below 1, a bad `--history-ref`.
- No `--format`, as `record` (Spec 040 §3). No `--env`: a past job's matrix leg is the source's to rebuild (§6). Source-specific options are added by Specs 053–055 and passed to their source only, in `BackfillSourceOptions` (§7.1): Spec 055's `--artifact` and `--workflow` (GitHub). Given with another provider, they are XPD079 `OptionNotSupported` (§4.4), exit 2: the provider is known only after detection.

## 4. Pipeline

One `BackfillPipeline.RunAsync` call, in this order. The first stage that ends in an exit-2 error stops it. The verbose log gets one line per stage with its time (Spec 038's `StageClock`), and one line per run (§4.7). No time budget.

### 4.1 Provider

As Spec 041 §4.1, through `ProviderStage`, with one lookup: `ContextNeeds.DefaultBranch`. XPD019 → exit 2. No context → XPD056, exit 2.

### 4.2 Gate

`WriteGate.Check(context, providerNone, "backfill")` (Spec 041 §8): a default-branch run with `XPING_HISTORY_TOKEN`. Otherwise XPD056 with Spec 040 §5's reason, exit 2. Nothing else runs.

### 4.3 Config and ref

As Spec 041 §4.3: repo root (XPD017), `.xping.yml` at `HEAD` as `ConfigSides.Single` (XPD009, XPD003, XPD011), `history.ref` from `--history-ref` or the config, `HistoryRefGuard.Check` (XPD043). `backfill` reads only the `history` section: `ref`, `retainDays` (the default `--since`), `failureMessages`. A depth-1 checkout is enough: nothing reads old commits.

### 4.4 Source

`adapter.CreateBackfillSource(context, secrets, http, time, options)` (§7.1), with the backfill HTTP client of §7.4 and the source options of §3. An unavailable source is XPD079 with its reason, exit 2:

| `BackfillUnavailableReason` | XPD079 message |
|---|---|
| `NotBuilt` | ``backfill isn't available for <provider> yet.`` (until Specs 053–055 land) |
| `NoToken` | ``backfill reads past runs with <variable>, which is not set.`` (Spec 008 §4's `Tokens.Api` variable: `GITHUB_TOKEN`, `XPING_GITLAB_TOKEN`, `SYSTEM_ACCESSTOKEN`) + the permission it needs, from the source spec |
| `UnsupportedRepository` | ``backfill can't read past runs of this repository: <reason>.`` (`RepositoryOnProvider` false, or `ApiUrl` unknown; Spec 008 §5) |
| `OptionNotSupported` | ``backfill option <option> applies to <provider> only.`` (a source option given with another provider, §3). `<option>` is `--artifact` when any artifact rule was given, else `--workflow`; `<provider>` is the option's provider (GitHub), not the detected one. |

The secrets are already registered with `Redaction` (Spec 040 §4.1). Spec 008 §5's `ApiLookups` capability is not used: it is `NotNeeded` on GitLab, where backfill still needs a token.

### 4.5 History read

As Spec 040 §4.6: `HistoryStores.OpenForWrite` (no remote → XPD056, exit 2), `OpenAsync` (`null`: empty history, the first append creates the branch), one `ReadManyAsync(["meta.json", "stats/state.json"])`. `NewerMajor` → XPD014 and XPD056, exit 2; invalid `meta.json` → XPD013 and XPD056, exit 2; `state.json` invalid → XPD013 and XPD056 (``History on `<ref>` has an invalid stats/state.json; backfill writes nothing into it.``), exit 2: without its `prunedBefore`, backfill could write runs that retention already folded and pruned, which would then count twice. (`record` goes on there, Spec 040 §4.6: its run is new, so that can't happen.) From what it read:

- `StoredAliases`, as `record`.
- `prunedBefore` (Spec 006 §10), when set.
- **Runs in history**: from `snapshot.List("runs/")`, the set of `(commitSha, runId)` taken from each path's first two parts (Spec 006 §5.4). Valid because `RunFileNames` writes `<commitSha>-<runId>-…` and every source's run id is digits only (§5.1), as every provider's live run id is, so the first `-` after the SHA ends the run id. A path that doesn't parse is ignored here.
- A branch without `meta.json` is refused here (`WriteRefusals.NotHistory`, XPD056, exit 2), as `compact` does (Spec 041 §4.4), not left to the first append: nothing is listed or fetched first. A transient store failure in this read is XPD081, exit 0, as a lost push (§5.3).
- **Compacted**: `state.json` lists at least one folded run → one XPD082 (info): ``History on `<ref>` is already compacted: backfilled runs fold as late runs, so "runs since last failure" can be a lower bound (Spec 006 §7.3).``

Before each append (§4.8) the listing is read again from a fresh `OpenAsync`, and runs that landed meanwhile are dropped from the batch and counted as already in history. That covers a `record` of an older run's re-run attempt (GitHub allows re-runs for 30 days) landing during a long backfill. Two backfills at once write the same paths (`AlreadyExists`). A `record` that lands between that re-read and the push can still double one run; rare, and accepted (§15).

### 4.6 Range

- `since` = `--since`, else now − `retainDays`; raised to `prunedBefore` when that is later. `compact` drops any pending run started before `prunedBefore` unfolded (Spec 006 §7.6 step 1), so importing it would only add a file to delete.
- `until` = now − `HistoryCompaction.SettleTime` (6 h, Spec 006 §7.6). A run that started within the settle time may still be running, or its `record` may not have landed; it is left to `record`.
- `since` ≥ `until` → stdout ``Nothing to backfill: no time between <since> and <until>.``, exit 0.

"Now" is the pipeline's `TimeProvider`, read once at the start.

### 4.7 Walk

`source.ListRunsAsync(new BackfillQuery(context.DefaultBranch, since, until), ct)` is read to the end first (one call per page of runs, no job calls), then walked **oldest first**: the reverse of the source's order, which is newest first. So a backfill stopped early and resumed after a `compact` (§9) mostly imports runs newer than the ones already folded. Runs the earlier walk skipped and the rerun retries (§5.3), and runs older than `record`'s folded runs, still fold late (XPD082). For each run:

1. **Check** (§5.1, `BackfillRuns.Check`). A run that fails a check is skipped with its reason; nothing is fetched.
2. **In history** (§5.2): `(commitSha, runId)` in the set from §4.5, or already written by this backfill → skipped, counted, no fetch.
3. **Budget**: `--max-runs` runs added (in batches, flushed or pending) → the walk ends (§4.9's last line says so). Runs the re-read before a mid-walk append drops (§4.5) give their budget back, and the walk goes on while runs remain. The final flush comes after the walk has ended, so runs it drops are not replaced: the summary then reports fewer than n added.
4. **Jobs**: `source.ListJobsAsync(run, ct)`, then `BackfillRuns.CheckJobs` (§5.1's job rows). Any job failing them skips the whole run with reason `invalid`.
5. **Fetch**, each job in the order listed: a new empty directory under the system temp folder; `source.FetchAsync(job, directory, ct)` (§7.2). `NoResults` and `Expired` leave the job out; `Failed` skips the whole run (XPD080).
6. **Import** each fetched directory, as Spec 040 §4.5 but with no patterns and no identity scan: `ResultReader.ListAsync` over the directory as a literal path (a walk, Spec 023 §4.2.1), `ImportAsync` with `ImportContext(run block, environment, repoRoot, clock, Fingerprints: null)`. The run block is `run.Run` with `RunAttempt = job.RunAttempt`; the environment is §6's. Any file `Failed`, `ResultRead.HasErrors`, or an XPD041 (a walked file that is empty or whose head can't be read, which the walk leaves out of `Files`), or an XPD033 (a damaged file in a session store or capture group the walk met) → the run is skipped (XPD080). A walk turns a broken file into a warning (Spec 023 §4.3); here it costs the run, so a truncated report never becomes a partial run. Import diagnostics go to the verbose log only: thousands of jobs would flood stderr.
7. **Assemble and project**: `RunAssembler.Assemble`, then `RunProjection.Project` for every `EnvironmentRun` (a job's results may hold several, as a fan-in's do, Spec 040 §7.1), with:

| Option | From |
|---|---|
| `RunAttempt` | `job.RunAttempt` |
| `Job` | `RunJob(job.JobAttempt, job.JobStartedAt, job.AttemptStartedAt ?? run.RunStartedAt)` (GitHub restarts the run clock per attempt, Spec 055 §5.4) |
| `RecordedAt` | The clock |
| `Producer` | This CLI's name and version |
| `Backfilled` | `true` |
| `FailureMessages` | `history.failureMessages` |
| `StoredAliases` | §4.5 |

   A refusal (`NoRunId`, `InvalidCommitSha`, `InvalidJobAttempt`, `NoStartTime`), or a file over 64 MiB (`HistoryWriteException`), skips the run (XPD080). A run file with no tests is dropped, as Spec 040 §4.7. Two files of one run with the same path (two jobs with one key and attempt: GitHub matrix legs without leg identity, Spec 006 §5.4) keep the first in job order; the others are counted and named in the verbose log.
8. **Done**: the run's files, sorted by path, join the batch (§4.8). A run with no file left (every job `NoResults` or `Expired`, or only empty files) is written nowhere, and the next backfill lists it again. It is counted "expired" when any of its jobs was `Expired` (the provider's retention deleted its results), else "without results".

Each job's directory is deleted when its import ends, and the whole temp folder when the pipeline ends, however it ends.

JUnit and TRX results get FQN keys (no fingerprint lookup): the lookup reads test sources at `HEAD`, not at the run's commit. Spec 006 §8.2 carries them over: an FQN-keyed run older than an alias's first-seen run folds into the fingerprint's entry, also when it arrives late. Session files (`capture`, the SDK) keep the keys they were written with.

### 4.8 Batches and append

A batch is flushed with one `AppendRunsAsync` (one commit, one push; Spec 026 §6.2) when it holds 100 runs (`BackfillLimits.BatchRuns`, §10), or when the next run's files would take it past the store's per-call limits (500 files, 256 MiB). A run's files are never split: a run alone over the limits is skipped (XPD080). The last batch is flushed when the walk ends, and also when it stops early (§5.3), before the stop is reported. With `--dry-run`, batches are counted and printed, never appended.

Per run, not per path: a run is added when any of its paths is `Added`, else counted as already in history; each `AlreadyExists` path (a concurrent backfill, or a file of another run with the same path) is named in the verbose log. Never XPD057: it is the expected result of a repeated backfill.

A `HistoryStoreException`:

- setup failures (`AuthenticationFailed`, `RefProtected`, `NotHistory`) → `WriteRefusals.For` with command `backfill` (XPD056), exit 2. Earlier batches stay.
- transient ones (`Unreachable`, `Timeout`, `PushRetriesExhausted`, `Unreadable`) → XPD081, the walk stops, exit 0 (§5.3).

### 4.9 Output

Stdout, one line per batch, then one summary line:

```
Added 100 runs (212 run files) started 2026-10-02 to 2026-11-29.
Backfill done: 412 runs added, 30 already in history, 12 without results, 40 expired, 2 in settle time, 5 not imported (XPD080).
```

- The summary leaves out zero counts, except the runs added, which it always names (`Backfill done: 0 runs added, 100 already in history.`). When the walk ended early: ``Backfill stopped (<--max-runs 50 reached | XPD081>): 50 runs added, …; run xping backfill again to continue.``
- With `--dry-run`: ``Would add …`` per batch, the summary with ``<n> runs would be added``, and a last line ``Dry run: nothing written.`` A dry run doesn't re-read the listing before a batch (§4.5): nothing is appended.
- After a refused token (§5.3) the summary is ``Backfill stopped (XPD079): …``, and the exit 2.
- A setup failure from a mid-walk append (§4.8) exits 2 at once, after its XPD056, without the summary line; the batches before it stay.
- Nothing listed at all: ``Nothing to backfill: the provider lists no default-branch run between <since> and <until>.``
- Values go through Spec 036 §8's printable-text rule; diagnostics go to stderr through `DiagnosticPrinter`.

## 5. Which runs are imported

### 5.1 Checks

The source is the provider's API and is trusted; the checks catch a source bug before it writes history that `record` would never write. Each failure skips the whole run (§1: whole or not at all) with XPD080's reason `invalid`, naming the field. The run rows are checked before any job call, the job rows after `ListJobsAsync` (§4.7 steps 1 and 4).

| Check | Why |
|---|---|
| `Run.Provider` and `Run.Repository` equal the context's (ordinal) | Only the repository the job runs for (AGENTS.md; Q7). |
| `Event` is `Push`, `Scheduled` or `Manual` (Spec 008 §3.2) | The events `record` may write from. `WorkflowRun` (Spec 051's relay), `PullRequest`, `MergeQueue` and `Other` (tags) never write history. |
| `Run.Branch` equals `context.DefaultBranch`; `Run.PullRequest` is `null` | History is default-branch only (Q7). A source filters PR runs and fork runs out; this catches a branch named like the default in a fork. |
| `Run.CommitSha` is valid (`RunFileNames.IsValidCommitSha`) | Spec 006 §5.4. |
| `Run.RunId` matches `^[0-9]{1,20}$` | §4.5's prefix parse. Every provider's ids are numbers (Spec 006 §5.1). |
| `RunStartedAt`, when set, is in `[since, until)` | The source pages by time; one off-by-one page must not write outside the range. |
| Jobs (after `ListJobsAsync`): every `JobAttempt` matches `^[0-9]{1,20}$`; `RunAttempt` is `null` or ≥ 1 | As the run id. |
| Jobs: when `RunStartedAt` is `null`, every `JobStartedAt` is set and in `[since, until)` | A run with no start of its own is placed by its jobs; one with no start at all can't be ordered or kept out of `prunedBefore` (Spec 006 §7.6 step 1). |
| Jobs: every `AttemptStartedAt`, when set, is at or after `since` and `RunStartedAt` | The run file's start comes from it (§4.7 step 7); one before the range could land under `prunedBefore`. A source bug, `invalid`. |
| Jobs: every `JobStartedAt` and `AttemptStartedAt`, when set, is before `until` | A job retried or queued into the settle time may not have its `record` yet (§4.6), and would land twice under two keys. Not a source bug: such a run is counted as **in settle time** (no XPD080, a summary count) and imported by a later backfill. |

Runs a source never lists (Specs 053–055 decide how, per provider): runs not on the default branch, PR and merge-queue runs, runs of forks, cancelled runs (`record` doesn't run when a run is cancelled, Spec 040 §7.2), runs still in progress. Where a run's attempts end differently, the rule is per attempt: a source may list a run whose latest attempt was cancelled when it returns no job of a cancelled attempt (Spec 055 §4.3, §5.2). Failed runs are listed: history needs their failures.

### 5.2 Idempotence

A run is **in history** when any path under `runs/` starts with `<commitSha>-<runId>-`. Whole runs are skipped, not jobs:

- **After `record`.** A job's backfilled path can differ from `record`'s (another environment key, §6; a fan-in's job attempt, Spec 040 §7.1). Skipping by job would then import the job a second time under another name. Skipping by run can't.
- **Cost.** A job of a recorded run that `record` missed (its push was lost, XPD059) is not backfilled. One sample, accepted; doubling a run is worse.
- **Interrupted runs.** A run's files are one commit (§4.8), so a run is in history whole or not at all.

Runs started before `prunedBefore` are outside the range (§4.6); their files may be gone, so the listing can't tell.

### 5.3 Resume and stopping early

The walk stops early, after flushing the batch:

| Cause | Diagnostic | Exit |
|---|---|---|
| `--max-runs` reached | none; the summary says so | 0 |
| The provider asks to wait longer than 60 s (`BackfillSourceException`, `RateLimited`) | XPD081 ``Backfill stopped: <provider> rate limit until <time>.`` | 0 |
| The provider can't be reached or keeps failing (`Unreachable`) | XPD081 with the HTTP status or error | 0 |
| The store gave up on a push (§4.8) | XPD081 with Spec 040 §6.2's wording | 0 |
| The provider refuses the token (`Denied`: 401, or 403 that isn't a rate limit) | XPD079 naming the permission | 2 |
| Cancelled (Ctrl+C, CI cancel) | none; the batch is **not** flushed, so a cancel stops at once | 130 |

Running `xping backfill` again continues: runs already added are skipped by §5.2 without a fetch, so a rerun costs the listing pages (GitHub lists 100 runs per page) plus the job and fetch calls of runs it can't add. Runs skipped for a failure are tried again.

### 5.4 Determinism

- No clock but the range (§4.6) and `recordedAt`. No randomness: temp folder names are not in any output, and session ids are derived (Spec 001 §3.1; §7.2 for sources that write session files).
- The order of the walk is the reverse of the source's listing (§4.7); batches depend only on it. Files in a batch are in path order.
- The same provider data into the same history gives the same run files byte for byte with a fixed clock. A test checks it (§12).

## 6. Environment keys

The key decides which baseline a run feeds (Spec 024), and it is part of the path (Spec 006 §5.4). A live job builds it from provider variables (Spec 024 §4.2, §5), which a past job no longer has. So:

- **Session files with a job** in their environment (`capture`, the SDK) keep it whole (Spec 008 §9): their writer ran in the job. Exact.
- **Session files without a job** (a host-only key such as `linux-x64`, written where the CI variables weren't visible) take the built environment below, as Spec 024 §7.1 does in CI: a host-only key never reaches history. `ImportContext`'s stamping already does this when the built environment has a job; when it has none either, the file keeps `default`-like coarseness and counts for XPD083.
- **Everything else** (JUnit, TRX, session files the source wrote from API data, §7.2) gets the environment core builds from the job: `EnvironmentCapture.Build(job.Job, job.Runner, new HostFacts(null, null, null))`. Never `HostFacts.Current`: the backfill machine's OS and CPU count say nothing about a past job. A part the source couldn't read stays absent, so the key is coarser, never wrong in another way.
- `BackfillJob.KeyIsExact` is the source's claim that `Job` and `Runner` hold every key part `record` would have read in that job (Spec 024 §4.2 table, §5). Each source spec says, per provider and part, what the API gives (for example GitHub's job display name versus `GITHUB_JOB`, and no `--env` leg).
- A run file "used the built environment" when its key is the built environment's key. It counts as approximate when `KeyIsExact` is `false`, or when the built environment has no job (the jobless session files above).
- Jobs whose results used the built environment and whose `KeyIsExact` is `false` are still written. One XPD083 per backfill: ``<n> run files have an environment key the provider's API couldn't fully rebuild; their baselines may not match runs recorded by record (Spec 052 §6).`` and the verbose log lists the keys. They still count where baselines are compared across environments (XP003, XP005; Spec 025 §6.2) and in `xping stats`. Open point O2.

## 7. Source contract

### 7.1 Interface

```csharp
// Xping.Providers.Abstractions/Backfill (replaces Spec 008 §10's sketch)
public interface IBackfillSource
{
    CiProvider Provider { get; }

    // Newest first, by run start. Only §5.1's runs; paged by the source; stops at query.Since.
    IAsyncEnumerable<BackfillRun> ListRunsAsync(BackfillQuery query, CancellationToken ct);

    // Every job of every attempt of the run that may hold test results, in start order.
    Task<IReadOnlyList<BackfillJob>> ListJobsAsync(BackfillRun run, CancellationToken ct);

    // Writes the job's result files into directory (empty, owned by the caller). Never throws for a
    // job without results or with expired results; throws BackfillSourceException for §5.3's causes.
    Task<BackfillFetch> FetchAsync(BackfillJob job, string directory, CancellationToken ct);
}

public sealed record BackfillQuery(string DefaultBranch, DateTimeOffset Since, DateTimeOffset Until);

// Run.RunAttempt is unused: each job carries its own.
public sealed record BackfillRun(RunContext Run, RunEvent Event, DateTimeOffset? RunStartedAt, string SourceId);   // RunEvent: Spec 008 §3.2

// AttemptStartedAt: the start of the job's run attempt where the provider restarts the run clock per
// attempt (GitHub, Spec 055 §5.4); null: run.RunStartedAt.
public sealed record BackfillJob(
    int? RunAttempt, string JobAttempt, DateTimeOffset? JobStartedAt,
    JobIdentity? Job, RunnerFacts? Runner, bool KeyIsExact, string SourceId,
    DateTimeOffset? AttemptStartedAt = null);

public sealed record BackfillFetch(BackfillFetchState State, string? Reason);   // Reason: for the verbose log
public enum BackfillFetchState { Fetched, NoResults, Expired, Failed }

public sealed class BackfillSourceException : Exception
{
    public BackfillSourceException(BackfillSourceFailure failure, string message, DateTimeOffset? retryAt = null);
    public BackfillSourceFailure Failure { get; }
    public DateTimeOffset? RetryAt { get; }   // RateLimited only: the provider's reset time, for XPD081
    // plus the standard constructors CA1032 asks for (Failure = Unreachable), as HistoryWriteException has
}
public enum BackfillSourceFailure { RateLimited, Unreachable, Denied }

// ICiProviderAdapter gains (Spec 008 §8: later specs add their members):
BackfillSourceResult CreateBackfillSource(ProviderContext context, ProviderSecrets secrets, HttpClient http, TimeProvider time,
    BackfillSourceOptions options);
public sealed record BackfillSourceResult(IBackfillSource? Source, BackfillUnavailableReason Reason);
public enum BackfillUnavailableReason { Available, NotBuilt, NoToken, UnsupportedRepository, OptionNotSupported }

// §3's source options, parsed by the CLI (Spec 055 §3.1). A source that has none returns OptionNotSupported
// unless options.IsEmpty.
public sealed record BackfillSourceOptions(IReadOnlyList<BackfillArtifactRule> Artifacts, IReadOnlyList<string> Workflows)
{
    public static BackfillSourceOptions None { get; }   // both lists empty
    public bool IsEmpty { get; }
}
public sealed record BackfillArtifactRule(string Name, string? WorkflowFile, string? JobId, string? Leg);
```

- `SourceId` is opaque to core and handed back to the source (`ListJobsAsync`, `FetchAsync`).
- `JobIdentity` and `RunnerFacts` are Spec 024's, so a source builds them with the same rules (`EnvironmentCapture.ReadJob` parses a GitLab job name; Spec 024 §5.2).
- The three adapters return `NotBuilt` until their source spec lands (`BackfillSourceResult.NotBuilt`; `Available(source)` and `Unavailable(reason)` build the others).
- The contract also gets `BackfillSourceContractTests` (each adapter's `NotBuilt`, `IsEmpty`, the exception's default `Unreachable`) and `BackfillHttpClientTests` (§7.4's log line and budget) beside §12.1's.

### 7.2 What a source must do

- **Values a live run has** (Spec 008 §10). `RunId`, `RunAttempt`, `JobAttempt`, `CommitSha`, `Branch` exactly as Spec 008 §4 reads them in a live job of that run: GitHub run id, run attempt, and the run attempt as job attempt; GitLab pipeline id, no run attempt, and the job id as job attempt; Azure DevOps build id, `System.JobAttempt`. `JobStartedAt` is the job's start, as Spec 047 §4, Spec 048 and Spec 049 (GitLab `CI_JOB_STARTED_AT`) read it live. Otherwise `record` and backfill name one job differently.
- **Files belong to one job.** Core gives every JUnit or TRX file the environment of the job it was fetched for (§6), so a source puts into a job's directory only files it knows that job wrote. Where the provider keeps results per run, not per job (GitHub artifacts), the source attributes each artifact by a name convention the job's upload step follows, or a mapping the user gives (Spec 055 §5.1: `xping-results.<job>[.<leg>]`, `--artifact <name>=<workflow>:<job>[:<leg>]`); reads only session files from the convention's and the user's artifacts that name no job (`xping-results`, `xping-results-*`, `--artifact <name>`; `init`'s templates upload `xping-results-*`, Spec 082 §4.1); ignores every other artifact; and names what it left out in a `Reason`. It never guesses: one leg's results under another leg's key would mix two baselines. Session files carry their own job and are exempt.
- **Files only.** Results reach core as files in the directory, in a format Spec 023's reader knows (session, TRX, JUnit), so one import path serves every source. A source whose API returns results only as data (none today: Spec 053 downloads the files Azure DevOps keeps with each test run) writes Xping session files with `Xping.Session`'s serializer: no `environment` block (core's, §6, is stamped), ids derived from the provider, repository, run id, job attempt and an index (SHA-256, never random), so a repeated backfill writes the same bytes.
- **Archives.** A zip (GitHub artifacts) is extracted with `BackfillArchive.ExtractAsync`, a gzip stream of one or more members (GitLab's JUnit report, Spec 054 §6) with `BackfillArchive.ExtractGzipAsync` (§7.3), never by hand.
- **HTTP.** Only the client core passes (§7.4), only `context.ApiUrl` (AGENTS.md). One request at a time. The exceptions are the artifact downloads of Spec 055 §7.2 and Spec 054 §7.1, which follow one redirect to the provider's documented artifact storage under AGENTS.md's backfill exception (O1).
- **Rate limits.** One retry on 429, 5xx or the provider's rate-limit response, waiting its reset (`Retry-After`, `X-RateLimit-Reset`, `RateLimit-Reset`) through `time` when it is 60 s or less, else 1 s when none is given. Longer → `BackfillSourceException(RateLimited, …, retryAt)`. A rate-limit response still there after the retry is `RateLimited`, on any call, so the walk stops (§5.3) instead of failing every remaining run. Any other failure after the retry → `Unreachable` for listing calls; `Failed` for one job's fetch, except a `3xx` on an attachment listing or download (Spec 053 §7), or a report download that shows the server can't serve reports (a redirect Spec 054 §7.1 doesn't follow, or a zip body; Spec 054 §6), which is `Unreachable`: every job would hit it, so the walk stops. A source may treat a listing failure that is permanent for one run (a 404, an oversized or unparseable body) as that run's failure, so one broken run doesn't block the rest (Spec 053 §5.3). 401, a 403 that isn't a rate limit, or the provider's other refusal forms its source spec names (Spec 053 §7) → `Denied`, except where a source spec shows the provider refuses one job's file while the token is valid (GitLab's `artifacts:access`, Spec 054 §6): that job's `Failed`.
- **Untrusted content.** The result files were written by default-branch jobs, the same trust as `record`'s input, and are read with the same hostile-input rules (Spec 020 §4.2, Spec 023). File names in an archive are untrusted (§7.3).
- **Fixtures.** Each source spec records scrubbed API responses (Spec 047 §8's format) and tests them through core's fake-HTTP harness (§12.2).

### 7.3 `BackfillArchive`

```csharp
// Xping.Providers.Abstractions/Backfill.
public static class BackfillArchive
{
    // false with a reason when a limit or rule is broken; the directory is then emptied.
    public static Task<ArchiveExtraction> ExtractAsync(Stream zip, string directory, CancellationToken ct);

    // Each gzip member to <directory>/<prefix>-<n>.xml (Spec 054 §6.1); same limits and result.
    public static Task<ArchiveExtraction> ExtractGzipAsync(Stream gzip, string directory, string prefix, CancellationToken ct);
}
public sealed record ArchiveExtraction(bool Extracted, int Files, long Bytes, ArchiveRefusal? Refusal, string? Reason);
public enum ArchiveRefusal { Limit, Corrupt }   // Limit: a size or count limit; Corrupt: anything else (bad entry, header, CRC, truncation, empty)
```

- At most 256 MiB read from the stream, 10 000 entries and 1 GiB extracted (public constants `MaxReadBytes`, `MaxEntries`, `MaxExtractedBytes`, `MaxMemberBytes`); the sizes are counted as bytes are written, not trusted from the headers. A zip is copied to a temp file outside `directory` (the zip reader needs a seekable stream), under the read limit. An entry whose written size or CRC-32 differs from its header is `Corrupt` (the runtime's zip reader stops a deflated entry at its header's size, so a header that understates is caught here, not by the total). The entry count is taken before the zip reader opens the archive (it makes an object per entry): the largest of the end-of-central-directory record's count, the zip64 record's count when there is one, and the central directory headers walked from each record's offset, each walk stopping past the limit. Both records count because the reader takes zip64 only when an EOCD field is saturated, so a zip64 record can disagree with what the reader walks. A saturated EOCD field (count 0xFFFF, offset 0xFFFFFFFF) is zip64's sentinel and is left out when there is a zip64 record.
- Regular files only: an entry with a Unix symlink or other non-file mode in its external attributes is refused; a directory entry (name ending in a separator) only creates its directory. Names: `/` and `\` as separators; no empty, `.` or `..` segment; not rooted; no drive letter; no `:` (a Windows alternate data stream); no segment ending in a dot or a space (Windows drops them); no character below U+0020 and no lone surrogate; each resolved path must be under `directory`. These hold on every OS, so an archive reads alike everywhere. A name that appears twice is refused, compared ignoring case and in Unicode NFC (on macOS and Windows names differing in case are one file, and APFS takes NFC and NFD as one too), and so is an entry under a name another entry writes as a file. Every name is checked before anything is written. A file or directory the filesystem still won't create beside the others (a folding the checks don't know) is `Corrupt`, not a disk failure. An archive with no file is `Corrupt`. Entry names in a `Reason` have control characters replaced and are cut at 200 characters.
- `ExtractGzipAsync`: the same stream and total limits, 10 000 members, 256 MiB per member; each member's CRC32 and length checked; member names ignored (Spec 054 §6.1). Members are split by reading the header and trailer around each member's deflate data (RFC 1952), so a stream with bytes after the last member, an empty stream or a reserved flag is `Corrupt`. `prefix` must be a plain file name (`ArgumentException` otherwise).
- Cancellation or a disk failure empties `directory` too, then rethrows.
- A refused archive is the job's `Failed` (the run is retried next time; a source spec may treat a refused archive as permanent and say why).

### 7.4 The backfill HTTP client

Built by the CLI for `CreateBackfillSource`, separate from `IProviderApi`'s (Spec 047 §7: its 30 s total budget fits a lookup, not a backfill):

- `AllowAutoRedirect = false`: the client never follows a `3xx` itself, so no host other than `ApiUrl` is called, except by the explicit second request of Spec 055 §7.2 (GitHub) and Spec 054 §7.1 (gitlab.com), under AGENTS.md's backfill exception (O1), which is why the client has no host guard: each of those classes checks its own host set. No client-wide download mode is added: each source follows its provider's one redirect in its own class, with this client, and a later source that needs the same specifies its own, under the same rule.
- 30 s per request; a download (a response read as a stream) 5 min. The client's own timeout is the 30 s (`HttpClient.Timeout`: the whole of a buffered request, the headers of a streamed one); a source reading a download's body cancels it after `BackfillHttp.DownloadTimeout`.
- JSON bodies over 8 MiB (`BackfillHttp.MaxJsonBytes`) are not parsed (`Failed` for a job, `Unreachable` for a listing, or the run's failure where §7.2 allows it), as Spec 047 §7.
- The verbose log gets one line per request: method, path without query, status (or `failed`), milliseconds. Never a header or a body. The storage requests of Spec 055 §7.2 and Spec 054 §7.1 log their host instead of their path: any request whose scheme and host aren't `ApiUrl`'s logs its host.
- Code: `BackfillHttpClient.Create(apiUrl, logger)` in `Xping.Cli/Hosting` (a `SocketsHttpHandler` under a logging `DelegatingHandler`); the budgets in `Xping.Providers.Abstractions/Backfill/BackfillHttp` (`RequestTimeout`, `DownloadTimeout`, `MaxJsonBytes`), so a source reads them from the contract. Built in phase 1; phase 2 creates it per backfill.

## 8. Exit codes

| Exit | When |
|---|---|
| 0 | Done, nothing to do, or stopped early (§5.3); runs skipped for a failure (XPD080). |
| 2 | XPD056 (gate, no remote, newer or invalid `meta.json`, invalid `state.json`, store setup failures), XPD079, XPD009, XPD003, XPD017, XPD019, XPD043. |
| 64 | Parse errors (§3). |
| 70 | XPD018: an unexpected exception (as Spec 040 §6.3). |
| 130 | Cancelled. |

Precedence as Spec 040 §6.4. `backfill` never exits 1. No new exit code: XPD079 is a setup failure, `InputError`'s meaning (Spec 040 §12).

Stopping early is exit 0, as a lost push is for `record`: the history is correct, only shorter, and the fix is to run the command again, which the summary says.

## 9. Where and when

**One manual default-branch job, once, at adoption.** GitHub `workflow_dispatch`, a GitLab pipeline run from the UI with a variable, an Azure DevOps manual run. It checks out `HEAD` (depth 1), maps `XPING_HISTORY_TOKEN` and the provider token (Spec 008 §7) into the `backfill` step, and **runs `xping compact` right after `backfill` in the same job**:

- `check` reads every pending run (Spec 006 §9.1); thousands of backfilled files would slow every PR check until the daily `compact` folds them. Backfilled runs are older than the settle time, so one `compact` folds them all.
- Before the first scheduled `compact` where possible (Spec 006 §16): runs folded first make backfilled ones late (XPD082). `init` (Spec 043) is the natural moment; the docs say so.
- GitLab: the job declares the environment that holds `XPING_HISTORY_TOKEN` (Spec 040 §7.2) and has `XPING_GITLAB_TOKEN`.
- Re-run the job after XPD081 or `--max-runs`. A provider's rate limit resets hourly (GitHub's `GITHUB_TOKEN`: 1 000 requests per hour per repository), so a large backfill may take a few runs. Each walks oldest first (§4.7), so most of what a rerun adds is newer than what the previous job's `compact` folded; retried runs fold late (XPD082).

`docs/reference/history.md` gets a "Backfill" section with this job per provider. `init` doesn't write it (§14).

## 10. C# API (`Xping.Cli/Backfill`)

```csharp
internal sealed record BackfillOptions(DateTimeOffset? Since, int? MaxRuns, string? HistoryRef, ProviderChoice Provider, bool DryRun,
    BackfillSourceOptions SourceOptions);   // §3's source options, passed to CreateBackfillSource (§4.4)

// §4.8's batch size and the store's per-call limits (Spec 026 §6.2's by default); tests lower them.
internal sealed record BackfillLimits(int BatchRuns = 100, int MaxFiles = AppendLimits.MaxFiles, long MaxBytes = AppendLimits.MaxBytes);

internal sealed class BackfillPipeline
{
    // backfillHttp: creates §7.4's client for context.ApiUrl once the provider is known (§4.4); the pipeline disposes it.
    public BackfillPipeline(CliContext cli, ProviderStage provider, GitRunner gitRunner, GitChangeSource git,
        ResultReader results, IHistoryStoreFactory history, Func<Uri?, HttpClient> backfillHttp, TimeProvider time,
        BackfillLimits? limits = null);

    // §4–§8. Returns the exit code. Never throws except OperationCanceledException.
    public Task<int> RunAsync(BackfillOptions options, CancellationToken cancellationToken);
}

// Pure parts, unit-tested without IO.
internal static class BackfillRuns
{
    public static IReadOnlySet<(string CommitSha, string RunId)> InHistory(IReadOnlyList<string> runPaths);   // §4.5
    public static string? Check(BackfillRun run, ProviderContext context, DateTimeOffset since, DateTimeOffset until);   // §5.1 run rows; null: ok
    public static string? CheckJobs(BackfillRun run, IReadOnlyList<BackfillJob> jobs, DateTimeOffset since);   // §5.1 job rows that catch a source bug
    public static bool InSettleTime(IReadOnlyList<BackfillJob> jobs, DateTimeOffset until);   // §5.1's last row: not a bug
    public static SessionEnvironment Environment(BackfillJob job);   // §6
}
```

- `CheckJobs` runs first, then `InSettleTime`. A job at or after `until` in a run with no start of its own is in the settle time, not `invalid`: the job rows overlap there, and it is the recent run the settle row is for.

- `BackfillCommand` builds `BackfillOptions` and calls the pipeline; it no longer calls `RepoConfig.TryLoad` (the gate runs first, §4.2).
- `ResultReader` is the one `check` and `record` use (session, TRX, JUnit importers).
- `IHistoryStoreFactory.OpenForWrite` (Spec 040 §8), so tests pass a store over a temp bare repo.

## 11. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD079 | `BackfillUnavailable` | error | No source for the provider, no provider token, an unsupported repository, a source option for another provider (§4.4), or the provider refused the token (§5.3). Exit 2. |
| XPD080 | `RunsNotBackfilled` | warning | Runs skipped for a reason: `invalid` (§5.1), `fetch failed`, `import failed`, `projection refused`, `too large` (§4.7, §4.8). One per backfill: counts per reason and the first 20 run ids with theirs. |
| XPD081 | `BackfillStopped` | warning | The walk stopped early on a rate limit, an unreachable provider or a lost push (§5.3). Names the cause and says to run again. |
| XPD082 | `BackfillIntoCompactedHistory` | info | The history is already compacted, so backfilled runs fold late (§4.5). |
| XPD083 | `BackfillKeyApproximate` | warning | Run files written with a key the source couldn't fully rebuild (§6). One per backfill, with the count. |

Reused: XPD056 (with command `backfill`), XPD013, XPD014, XPD018, XPD019, XPD043, XPD009, XPD003, XPD011, XPD017. Rows go to `DiagnosticCodes` and `docs/reference/diagnostics.md`; XPD078 is Spec 051's, so these are the next free codes.

## 12. Tests

### 12.1 Unit (`Xping.Cli.Tests/Backfill`, `Xping.Providers.Abstractions.Tests/Backfill`)

- `BackfillRuns`: `RunsInHistoryComeFromThePathPrefix` / `AnUnparsablePathIsIgnored` / theory `EachCheckSkipsTheRun` (§5.1's rows: a `workflowRun` or tag event, another repository, another branch, a PR, a short SHA, a run id with a letter, a start outside the range) / `AMissingSourcePartLeavesTheKeyCoarser` / `TheBackfillMachinesHostIsNeverUsed`.
- `BackfillArchive`: `AZipIsExtracted` / theory `AHostileEntryIsRefused` (`../x`, `/etc/x`, `C:\x`, a symlink entry, a duplicate name, a control character) / `TheSizeIsCountedNotTrusted` (an entry whose header lies) / `TheExtractedTotalIsCountedAcrossEntries` / `TooManyEntriesIsRefused` / `ARefusedArchiveLeavesTheDirectoryEmpty`; for `ExtractGzipAsync`, Spec 054 §12's `GzipMembersSplitExactly` / `AHostileGzipIsRefused` / `ARefusedGzipLeavesTheDirectoryEmpty` / `TheMemberNameIsIgnored`.

### 12.2 End to end (`Xping.Cli.IntegrationTests/Backfill`)

`TempGitRepo`, Spec 008's `FakeProviderAdapter` for a default-branch manual run whose `CreateBackfillSource` returns a `FakeBackfillSource` (runs and jobs in memory, results copied from `samples/`), a bare repo as the history remote, a fixed `TimeProvider`. No network, no sleeps.

- **Breakdown acceptance:** `AHundredRunsGiveAHundredRunFiles` / `ASecondBackfillAddsNothingAndFetchesNothing` (the fake counts `FetchAsync` calls: zero) / `AnInterruptedBackfillResumes` (the source throws `RateLimited` at the 60th run walked, with `BackfillLimits(25)`: the stopped run flushes 59 runs, XPD081, exit 0; a second run adds the other 41; 100 files, none twice).
- Idempotence: `ARunRecordedByRecordIsSkipped` (a `record`-written file of that run under another key and job attempt: nothing added) / `AFanInRunIsNotDoubled` (GitLab, `record --fan-in`'s job attempt) / `RunsBeforePrunedBeforeAreNotListed` / `TheLast24HoursAreLeftToRecord`.
- Whole runs: `AFailedFetchSkipsTheWholeRun` (XPD080; the next backfill writes it) / `ABrokenReportSkipsTheWholeRun` / `AJobWithoutResultsLeavesTheRestOfTheRun` / `AnExpiredJobLeavesTheRestOfTheRun` / `ARunWhoseResultsExpiredIsCountedExpired` / `ARunsFilesAreOneCommit`.
- Content: `FilesAreMarkedBackfilled` / `JobAttemptAndStartComeFromTheJob` / `EachAttemptOfARunGetsItsOwnFile` / `SessionFilesKeepTheirOwnKey` / `JUnitGetsTheJobsKeyAndFqnKeys` / `AnApproximateKeyIsXPD083` / `TwoJobsWithOnePathKeepTheFirst` / `TheSameDataGivesTheSameBytes` (two backfills into two empty remotes) / `TheRunFileHoldsNoSensitiveField`.
- Range and budget: `MaxRunsCountsOnlyAddedRuns` / `TheWalkIsOldestFirst` / `ARunWithoutAnyStartTimeIsInvalid` / `ABadJobAttemptSkipsTheWholeRun` / `ARunRecordedDuringTheBackfillIsDropped` (the re-read before an append) / `APersistentRateLimitStopsTheWalk` / `SinceDefaultsToRetainDays` / `NothingInRangeIsExit0`.
- Batches: `ABatchHoldsAHundredRuns` / `ABatchSplitsBeforeTheStoreLimit` / `ARunOverTheLimitIsXPD080`.
- Refusals: `APullRequestRefusesWithXPD056` / `NoWriterTokenRefuses` / `NoSourceIsXPD079` / `NoProviderTokenIsXPD079` / `ADeniedTokenFlushesThenExits2` / `ANewerHistoryRefuses` / `AnInvalidStateRefuses` / `AJobStartedInTheSettleTimeSkipsTheRun` / `AnAttemptStartedInTheSettleTimeSkipsTheRun` / `AnAttemptStartBeforeSinceIsInvalid` / `TheAttemptStartIsTheRunFilesStart` / `SourceOptionsReachTheSource` / `ARejectedPushIsXPD056AndExit2` / `ATransientPushFailureIsXPD081AndExit0`.
- `ACompactedHistoryIsXPD082` / `DryRunWritesNothing` / `ACancelDoesNotFlush` / `TempFoldersAreRemoved`.

Existing tests that change, since `backfill` now gates before reading config (§4.2), as `record` and `compact` do:

- `ConfigWiringTests`: the `backfill` row of `AnInvalidConfigExitsWithInputError` goes; `OutsideARepoTheCurrentDirectoryIsUsed` goes too: every built command then finds the repo root first (Specs 038 §4.1, 039 §4, 042 §4), and `ConfigLocationTests.OutsideARepoTheCurrentDirectoryIsUsed` already covers the fallback. The `backfill` rows of `ABadHistoryRefOrRetainDaysIsAUsageError` and `ThereIsNoConfigOption` stay: parse errors come first.
- `XpingAppTests`: `AGitFailureOtherThanNoRepoIsAnInputError` and `ConfigDiagnosticsAreNamedFromTheRepoRoot` call `RepoConfig.TryLoad` directly (the latter ran `backfill` to load config too); the `backfill` row of `EveryCommandParsesItsOptionsAndReportsNotImplemented` goes.
- `ProviderContextSourceTests` and `ProviderEnvironmentTests` ran `backfill` as the command that only detects the provider and reports "not implemented"; they now expect the gate's exit 2. `ProviderStep`, which only `backfill` still called, is deleted.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Providers.Abstractions/Backfill` | New: §7.1's types (with Spec 055's `BackfillSourceOptions` and `AttemptStartedAt`), `BackfillArchive`; `ICiProviderAdapter.CreateBackfillSource` (the three adapters return `NotBuilt`). Spec 008 §10's sketch was never built. |
| `Xping.Cli/Backfill` | New: `BackfillOptions`, `BackfillPipeline`, `BackfillRuns`. |
| `Xping.Cli/Commands/BackfillCommand.cs` | Calls the pipeline; `--provider` added; `--since` and `--max-runs` validated (§3); no `RepoConfig.TryLoad`. |
| `Xping.Cli/Hosting` | The backfill `HttpClient` (§7.4), `BackfillHttpClient` (phase 1; created by the pipeline in phase 2). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD079–XPD083. |
| `docs/reference/history.md` | "Backfill": §9's job per provider, the order with `compact`, resuming. |
| `docs/reference/commands.md` | Regenerated (Spec 046). |
| `tests/…` | §12's last list. |

No new exit code, config key or package (`System.IO.Compression` is in the BCL).

### Out of scope

- Every provider call: listing runs and jobs, downloads, the API's data shapes (Specs 053–055).
- Change files for imported commits (§14).
- Following a redirect anywhere but a provider's documented artifact storage (O1); a self-managed server's own storage hosts (Spec 054 §7.1, Spec 055 §15).
- `init` writing the backfill job (§14).

## 14. Decisions

| Question | Decision |
|---|---|
| Change files for imported commits (breakdown open point; Spec 083 §13) | Not written. Each would need the old commit's parent fetched and Spec 027's diff run per commit, on rules and config of that time; and `stats` measures what Xping saw since adoption, which a backfill would inflate with changes no one was warned about. `stats` counts from `record` on. |
| What makes a run already imported | Any run file with its commit and run id (§5.2), not the exact path, so no key or attempt difference can double it. Resolves Spec 040 §13's fan-in risk. |
| Unit of writing | A whole run, one commit (§4.8). |
| Resume | No state file; the history is the state (§5.3). |
| Batch size | 100 runs, or the store's limits (§4.8). Small enough that a killed job loses little, large enough that a year is tens of commits, not thousands (Spec 084 walks each). |
| Range | `[max(--since or now − retainDays, prunedBefore), now − 6 h)` (§4.6; the settle time, Spec 006 §7.6). |
| `--max-runs` | Counts added runs only, so a rerun isn't used up on runs it can't add. |
| Walk order | The listing is read whole, then walked oldest first (§4.7), so a resumed backfill after a `compact` mostly adds newer runs; retried ones fold late. |
| Stopping early | Exit 0 with XPD081; the summary says to run again (§8). |
| A run with a broken report | Skipped whole, retried next time (§4.7 step 6). |
| Fingerprints for JUnit and TRX | None: FQN keys, carried over by aliases (§4.7). Scanning each old commit's sources costs a checkout per run. |
| Keys the API can't rebuild | Written, counted, XPD083 (§6). Open point O2. |
| Where backfill runs | A manual default-branch CI job with the writer credential, then `compact` in the same job (§9). Not locally: the writer credential is only for default-branch pipelines (Q7). |
| `init` writes the backfill job | No. It is run once; the docs carry it (§9). Additive later. |
| Source results as data or files | Files only (§7.2), one import path. |
| Downloads by redirect | Not followed by the client (§7.4). A source may follow its provider's one redirect to documented artifact storage in its own class (Spec 055 §7.2, Spec 054 §7.1). Decided by the user 2026-12-03 (O1). |

## 15. Risks and open points

- ~~**O1. Downloads served by redirect**~~ **Decided by the user, 2026-12-03:** yes, as a narrow exception to AGENTS.md's outbound rule, now stated there. Exactly one redirect issued by the provider API's own download response, `https` only, to the provider's documented artifact storage host, without the `Authorization` or `PRIVATE-TOKEN` header, under the same caps, in the backfill download code only (Spec 055 §7.2's `GitHubArtifactDownload`, Spec 054 §7.1's `GitLabReportDownload`), never CLI-wide. Any other redirect stops the walk (XPD081). Spec 053 needs none. Spec 051 O1 and Spec 082 aren't covered: the exception is for backfill only. Original text: (Spec 051 O1, Spec 055; Spec 082 avoids it with GitHub's action). GitHub artifact zips are served from blob storage by redirect, and so are GitLab artifacts in object storage. AGENTS.md allows only the CI provider's own API and git. Recommended: the user decides whether a redirect from `ApiUrl` to the provider's own storage, followed once to an `https` host the provider documents, without the `Authorization` header, counts as the provider's API. Spec 055 §7.2 specifies it for GitHub and carries the decision as its O1; if refused, GitHub backfill imports nothing (Spec 055 §15). Not decided here; AGENTS.md is unchanged.
- **O2. Approximate keys** (§6). Recommended: write them (they feed cross-environment baselines and `stats`, and nothing better exists for those jobs). Alternative: skip such jobs, so history holds only exact keys but less of it.
- **O3. Results kept per run, not per job** (GitHub artifacts). Settled by Spec 055 §5.1: an artifact name convention with the job and leg in it (`xping-results.<job>[.<leg>]`) for JUnit and TRX, plus `--artifact` rules for artifacts that predate it; `xping-results` and `init`'s `xping-results-*` artifacts (per attempt, Spec 082 §4.1) give session files only, which carry their own job; every other artifact is ignored.
- **Short provider retention.** GitHub keeps artifacts 90 days by default, GitLab job artifacts 30 days by default, Azure DevOps runs per its retention policy. Backfill gives at most that.
- **No results to find.** A team that never uploaded results (GitHub) gets nothing; the summary says "without results".
- **API cost.** A few calls per run; GitHub's `GITHUB_TOKEN` allows 1 000 an hour per repository, so a large backfill needs several runs (§9). The stop is clean, so the cost is time, not data.
- **A run `record` missed in part** is not completed by backfill (§5.2). One sample.
- **Pending files after a backfill** slow `check` until `compact` (§9). The docs' job compacts right after.
- **Runs without results are fetched again on every rerun**, since nothing records that they had none (no state file, §5.3). A source keeps this cheap by deciding `NoResults` from its job or artifact listing, without a download. A repo with many such runs spends part of each rerun's rate limit on them.
- **A `record` landing in the moment between the re-read and the push** (§4.5) of an older run's re-run attempt can double that attempt. Needs a re-run of a days-old run during a backfill; accepted.
- **Late runs** when backfilling into a compacted history: "runs since last failure" can be a lower bound (Spec 006 §7.3); XPD082 says so.

## 16. Conflicts found while writing this spec

- **Spec 008 §10** sketched `IBackfillSource` with one listing method, a `MaxRuns` in the query and one job per `BackfillRun`. Reshaped (§7.1): runs, then jobs, then a fetch, so skipped runs cost no job listing; the budget is core's. §10 now points here; §8's list of later members gains `CreateBackfillSource`. §6's "Spec 052's sources use the same API" is wrong: they get their own client (§7.4). Updated.
- **Spec 040 §7.1 and §13, Spec 043 §17, Spec 006 §5.4** said a backfill doubles a GitLab or Azure DevOps fan-in run. Run-level skipping (§5.2) prevents it; updated. Spec 040 §7.2's list of GitLab jobs that declare the writer's environment gains `backfill`.
- **The breakdown's open point** on change files is decided (§14); Spec 083's out-of-scope line updated.
- **Spec 005 §10, §14 and §15** had `backfill` load the working-tree config before anything else. It gates first and reads `HEAD`, as `compact` (§4.2, §4.3). Updated, with the test rows of §12.2. Specs 040 §11.2 and 041 §11.2 had moved two tests onto `backfill`; no built command loads config before finding the repo, so §12.2 removes one (a unit test covers it) and makes the other a `RepoConfig` test. Both pointers updated.
- **Spec 040 §4.6** goes on with an invalid `state.json`; `backfill` refuses it (§4.5), since it can't place runs against `prunedBefore`.
- **Breakdown dependencies** missed 001, 005, 022, 040, 041. Updated.

## 17. Implementation phases

Built on `feat/spec-052-backfill-core` off `main`, one branch per phase (`phase/spec-052-backfill-core/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Contract | `1-contract` | §7 | §12.1 `BackfillArchive` | — (Spec 008) |
| 2. Command | `2-command` | §3–§6, §8–§11, the docs | §12.1 `BackfillRuns`, §12.2 | 1 (Specs 040, 041 phase 1 [`WriteGate`, `WriteRefusals`], 023, 024, 026) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
