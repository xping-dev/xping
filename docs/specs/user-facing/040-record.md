---
spec: "040"
status: done
depends_on: ["005", "006", "007", "008", "011", "012", "020", "021", "022", "023", "024", "026", "034", "036", "037", "038"]
---

# Spec 040: `xping record`

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-040-xping-record) (pre-spec §5; Q7, Q15, Q16, Q23, Q25). This file says exactly what to build.
> Contract: which runs may write (§5), the `record` pipeline (§4), its exit codes (§6), and where `record` must run so each run lands once (§7). Code: `RecordCommand` and `RecordPipeline` in `Xping.Cli/Record`; the provider and result stages move out of `CheckPipeline` so both commands share them (§8).
> Five new diagnostics: XPD056 `RecordRefused` (error; Spec 041 phase 1 renames it `HistoryWriteRefused` and shares it with `compact`), XPD057 `RunAlreadyRecorded`, XPD058 `NothingRecorded`, XPD059 `HistoryNotWritten`, XPD060 `OtherJobsNotRecorded` (warnings). No new exit code, config key or package. One option removed (`--no-push`), one added (`--fan-in`), one from Spec 037 (`--sarif`).

## 1. Summary

`xping record` is the only command that adds runs to history. It runs at the end of a default-branch CI job, reads that job's test results, projects them into run files (Spec 006 §5) and appends them to the history branch through Spec 026's git store.

Every part is specified elsewhere: provider context (008), config (005), result reading and assembly (020–023), environment keys (024), the projection (006), the store and its write guard (026), the empty base reports (036, 037). This spec wires them and fixes what only the command can decide:

- which runs may write, and what `record` says when it refuses (§5);
- the order of the stages (§4);
- which failures are exit 2, and which are only a warning (§6);
- where `record` runs so that a job's run lands once and under the right key (§7).

Rules of thumb: **refuse loudly, fail softly.** A setup that can never write (a PR job, no writer credential, a protected ref) is exit 2, so a team sees it the first day instead of finding an empty history a month later. A network failure on one run is a warning: history is a sample, and a red default branch for a lost push makes teams remove `record`. **Write nothing rather than something wrong.** Any doubt about a run's identity (run id, commit, start time) refuses that run file.

## 2. Conventions

As Spec 038 §2. "The context" is Spec 008's `ProviderContext`; "the store" is Spec 026's `GitHistoryStore` opened for writing.

## 3. Command

```
xping record [--results <pattern>…] [--env <leg>] [--history-ref <branch>] [--provider auto|github|gitlab|azure-devops|none]
             [--fan-in] [--sarif <file>] [--verbose]
```

`--fan-in` is this spec's (§7.1). Every other option is owned by another spec: `--results` (023 §4.2), `--env` (024 §7), `--history-ref` (005 §9), `--provider` (008 §8), `--sarif` (037 §10). Parse errors are exit 64 (a bad pattern, `--env` or `--history-ref`).

- `--no-push` is removed. The store builds commits in a temp repo and pushes them (Spec 026 §6); there is no local ref to write to, and a run that isn't pushed isn't history.
- No `--format`. `record` has no result document: a few lines on stdout (§4.9) and diagnostics on stderr. A JSON shape can be added later, additively (Spec 007 §16, out of scope).
- No `--strict`. The breakdown proposed it to turn a lost push into a failure. Setup errors already fail (§6.1); a transient loss is one run (§6.2). Added later if a team asks.

## 4. Pipeline

One `RecordPipeline.RunAsync` call, in this order. The first stage that ends in an exit-2 error stops it (§6.3). The verbose log gets one line per stage with its time, through Spec 038's `StageClock`. There is no time budget: `record` is not on the PR's critical path.

### 4.1 Provider

1. `ProviderDetection.Detect` (Spec 008 §8). XPD019 → exit 2. No context (none detected, or `--provider none`) → XPD056, exit 2 (§5).
2. `ReadContext` and `ReadSecrets`. Every secret goes to `Redaction.AddSecret` before anything is logged.
3. `ProviderContextLookups.CompleteAsync(context, DefaultBranch, api)` (Spec 008 §6): only what the gate needs. A failed lookup is XPD021 and the field stays `null`.

After the gate (§4.2), a second `CompleteAsync(completed, JobTimes, api)` on the context the first call returned fills the start times. So a PR job that runs `record` by mistake makes no job-times call before it is refused.

Both commands use the same `ProviderStage` (§8): detection and reads in one call, lookups in another, each with the caller's `needs`. Spec 038's capability notes stay in `CheckPipeline`.

### 4.2 Gate

`context.Capabilities.HistoryWrite` must be available: a default-branch run with `XPING_HISTORY_TOKEN` (Spec 008 §5). Otherwise XPD056 with the reason (§5), exit 2. Nothing else runs: no config read, no import, no side output.

### 4.3 Config and ref

1. The repo root: `git rev-parse --show-toplevel` from the current directory. Failure is XPD017, exit 2.
2. `.xping.yml` at `HEAD`, read with `GitChangeSource.ReadFile`, as `ConfigSides.Single` (Spec 005 §10: on default-branch runs both sides are the same file). Never the working tree: a build step may have changed it, and `check` reads commits too (Spec 038 §4.3). Invalid → XPD009, another major → XPD003, both exit 2. `ConfigLocation.IgnoredFiles` over `git ls-tree -r -z --name-only HEAD` gives XPD011.
3. `history.ref`: `--history-ref`, else the config's (`ConfigPrecedence`, Spec 005 §9).
4. `HistoryRefGuard.Check(ref, context.DefaultBranch, context.Branch)` (Spec 026 §3.2). XPD043 → exit 2.

`record` reads `results`, `history` and `analysis` from this file (Spec 005 §10).

### 4.4 Base reports

The run is now **accepted**: it may write history. Before anything that can fail on the results, `record` writes the empty base reports, so a later import error still leaves the PR widgets a base (Spec 036 §6.4):

1. GitLab only: `CodeQualityReport.WriteEmpty` to the adapter's `CodeQualityFile` target (`$CI_PROJECT_DIR/xping-code-quality.json`). A failure is XPD051, with Spec 036 §9's message.
2. With `--sarif <file>`: `SarifLog.WriteEmpty(producer, stream)` to that file, with the `ProducerInfo` `check` builds (Spec 007 §3.1). Written as Spec 034 §3 writes `--output` (a relative path from the current directory, missing directories created, a temp file moved over). A failure is XPD052.

Neither changes the exit code. A refused run (§5) writes neither: a PR job must never produce the target branch's base report.

### 4.5 Results

Spec 038 §4.4, unchanged, through the shared `ResultStage` (§8):

1. `ResultReader.ListAsync` over the config's `results` and `--results` (`ConfigPrecedence.Results`).
2. Identity scan, only when the listing has a JUnit or TRX file: `TestFiles.List` with the `ClassificationOptions` of the `analysis` section from §4.3, the scanners, `FingerprintLookup.From` (Spec 012 §9). XPD027 when files were skipped.
3. `ResultReader.ImportAsync` with `ProviderStamping.Run(context)`, `ProviderStamping.Environment(context, HostFacts.Current, --env)` and the lookup. Store selection in CI mode (Spec 022 §7.1): only this run's sessions.
4. `ResultRead.HasErrors` → exit 2 with every diagnostic (FU-001-0003).
5. `RunAssembler.Assemble` → `TestRun`.

Then the job filter (§7.1). Without `--fan-in`, only environments of this job are kept: `job.name` and `job.matrixLeg` equal those of `ProviderStamping.Environment(context, HostFacts.Current, --env)`. The others are dropped with one XPD060 (warning) giving their count and job names, and the hint ``pass --fan-in if this job records other jobs' results, or --results with this job's own folder``. With `--fan-in`, every environment is kept.

No result files at all, or no environment left: XPD058 (§4.9), exit 0. The history is never opened.

### 4.6 History read

1. `HistoryStores.OpenForWrite(provider, historyRef, repoRoot)` (Spec 026 §7). No history remote (`HistoryRemoteResult.UnavailableReason`, Spec 026 §3.1: `ServerUrl` or `Repository` missing, or an Azure DevOps pipeline building a repo outside Azure Repos) → XPD056 with that reason, exit 2. The gate (§4.2) and the guard (§4.3) already passed, so any other refusal here is a bug (exit 70).
2. `OpenAsync`. `null` (no ref yet) → no stored aliases; the first append creates the branch (Spec 026 §6.3).
3. One `ReadManyAsync(["meta.json", "stats/state.json"])`, then `HistoryJson.ReadMeta` and `ReadState`:
   - `NewerMajor` in either → XPD014 and XPD056 ("upgrade Xping"), exit 2. An older CLI never writes into a newer tree (Spec 006 §4).
   - `state.json` missing (nothing compacted) → no stored aliases.
   - `state.json` invalid → XPD013, no stored aliases: the run file lists every alias, which is harmless (Spec 006 §8.1).
   - `meta.json` missing on an existing ref → nothing here; the append refuses it as `NotHistory` (§6.1). When the tip has `runs/` or `stats/`, the `NotHistory` message adds Spec 041 §4.4's hint (`history verify`, `history repair`).
   - `meta.json` invalid → XPD013 and XPD056 (``History on `<ref>` has an invalid meta.json; record writes nothing into it.``), exit 2. Readers see no history there, and `record` can't rule out a newer major; `compact` writes nothing either: its verification fails on it (Spec 041 §4.4; Spec 084 §4.2 for a later edit, §4.4 for one the root commit wrote).
4. `StoredAliases` = every `(from, to)` pair of `state.aliases`, whatever its status.

A `HistoryStoreException` here is mapped as in §6 (the tip fetch uses the writer credential, so a bad token fails here first).

### 4.7 Projection

For each `EnvironmentRun` of the `TestRun`, in order, `RunProjection.Project(environment, options)` (Spec 006 §5, as changed by Spec 023 §6.2) with:

| Option | From |
|---|---|
| `RunAttempt` | `context.RunAttempt` |
| `Job` | `RunJob(context.JobAttempt, context.JobStartedAt, context.RunStartedAt)` (Spec 008 §9) |
| `RecordedAt` | The clock |
| `Producer` | This CLI's name and version |
| `FailureMessages` | `history.failureMessages` from §4.3 |
| `StoredAliases` | §4.6 |

- **A refusal** (`NoRunId`, `InvalidCommitSha`, `InvalidJobAttempt`, `NoStartTime`) skips that environment: XPD056 naming the reason and the environment key (§5). The other environments are still recorded: each is projected from its own sessions (Spec 006 §5.1 picks the run block and the start-time fallback per environment), so one leg without timestamps says nothing about another. The run still exits 2: the refused environment's setup needs fixing. Without `--fan-in` there is usually one environment, so a refusal writes nothing.
- **A run file with no tests** (every test skipped, indistinct, or from an earlier run attempt, Spec 006 §5.2) is dropped, with a verbose line. It would add a file that says nothing.
- **Partial environments** (XPD039, Spec 023 §5.7) are recorded. The tests that ran did run; a missing test means "not run" (Spec 006 §5).
- `HistoryJson.Write(RunFile)` serializes each file. A file over 64 MiB (`HistoryWriteException`) → XPD056 naming the path, exit 2 (Spec 006 §9.3).
- The path is `RunFileNames` (Spec 006 §5.4).

No run file left → XPD058, exit 0.

### 4.7.1 Change counts

Then Spec 083 §5.2's change stage: when the commit's change file isn't on the history yet, `record` analyzes H's first-parent change with Spec 027's diff pipeline and adds `changes/<xx>/<H>.json` (per-rule findings counts, for `xping stats`) to the append below. A failure is XPD072 (warning) and never changes the exit code. Its stdout line follows the run lines (§4.9).

### 4.7.2 Badge

Then Spec 087 §6.1's badge stage, only when at least one run file is left to append. `BadgeStage` computes the README badge from the snapshot of §4.6 (null on the first run) plus this run's change file, if §4.7.1 produced one, and returns the badge files whose bytes changed (Spec 087 §6). A failure is XPD105 (warning) and never changes the exit code (Spec 087 §6.4). It is skipped when `badge.mode` is `off` (Spec 087 §7), and for stores other than the git store (Spec 069's file stores).

### 4.8 Append

`AppendRunsAsync(files, outputs)` with every run file, and the change file if any (it is never XPD057: `AlreadyExists` there means a sibling job counted the change, Spec 083 §5.2), as `files`, and the changed badge files of §4.7.2 as `outputs` (Spec 087 §6.3): one commit and one push for the job (Spec 026 §6.2). Outputs get no `AppendResult`, so they are never XPD057. When the files exceed one call's limits (500 files or 256 MiB, Spec 026 §6.2; only a large fan-in does), they are split, in path order, into the fewest calls within the limits, each its own commit; the outputs go with the last call. A call that fails stops the rest: earlier calls stay added (append-only, Spec 026 §6.6), and the failure is mapped by §6 for the files not written. Per path:

- `Added` → a stdout line (§4.9).
- `AlreadyExists` → XPD057 (warning). The message names the path and the causes: this job was recorded already (`record` ran twice, or a backfill wrote it), or two jobs share one run file name. The hint ``pass --env with the matrix values on each leg`` (Spec 006 §5.4, Spec 024) is added only when the environment is this job's own and its `keySource` isn't `override`: only then can `--env` change the name.

A `HistoryStoreException` is mapped by §6.

### 4.9 Output

Stdout, one line per added run file, then the change line if a change file was added (Spec 083 §5.2: ``Counted change 3f2b9c1: 2 findings, 1 suppressed.``), then the badge line if the badge changed and the append landed (Spec 087 §6.1: ``Updated badge: intact · 412 changes.``), then nothing else:

```
Recorded runs/3f2b…e1-12345-1-a1b2c3d4.json (linux-x64/test): 812 tests, 3 flaky, 1 failed.
```

The full path (shortened here), the environment key, the test count and the `flaky` and `fail` counts when not zero. Values go through Spec 036 §8's printable-text rule, as diagnostics do. With nothing added, stdout is empty.

Diagnostics go to stderr through `DiagnosticPrinter`, once each, as they are raised (Spec 034 §3). XPD058's messages: ``Nothing recorded: no result files.`` / ``Nothing recorded: every result belongs to another job (XPD060).`` / ``Nothing recorded: no test in the results has an outcome to record for this run attempt.``

## 5. Which runs write

| Case | Reason | XPD056 message |
|---|---|---|
| No CI context | — | ``record runs only in CI: no CI provider detected.`` With `--provider none`: ``… --provider none turns CI off.`` |
| PR, merge queue, `workflow_run`, tag, other event | `NotDefaultBranch` | ``History is written only from default-branch runs; this is a <event> run.`` (`RunEvent` camelCase) |
| Push, schedule or manual run on another branch | `NotDefaultBranch` | ``History is written only from the default branch `<default>`; this run is on `<branch>`.`` |
| Branch or default branch unknown | `DefaultBranchUnknown` | ``The default branch is unknown, so record can't tell whether this run may write history.`` + hint: Azure DevOps ``map SYSTEM_ACCESSTOKEN`` (needs Spec 048), GitHub ``map GITHUB_TOKEN`` (Spec 047); a missing `Branch` names XPD020's variable. |
| No writer credential | `NoToken` | ``XPING_HISTORY_TOKEN is not set. record writes history only with the writer credential, never the job token.`` |
| Projection refused (§4.7) | — | ``Run not recorded (`<key>`): the provider's run id is unknown.`` / ``… the commit SHA is missing or not a full SHA.`` / ``… the job attempt is empty.`` / ``… no start time is known: no job or run start from the provider, and no result file has one.`` |
| Run file too large (§4.7) | — | ``Run not recorded: runs/<name>.json would be over 64 MiB.`` |
| No history remote (§4.6) | — | ``History can't be written: <reason>.`` with Spec 026 §3.1's reason |
| Invalid `meta.json` (§4.6) | — | ``History on `<ref>` has an invalid meta.json; record writes nothing into it.`` |
| Newer history (§4.6) | — | ``History on `<ref>` was written by a newer Xping; upgrade to record.`` |
| Setup failures from the store (§6.1) | — | §6.1 |

- Branch names are code spans through `DiagnosticPrinter`. On a push run they are set by whoever pushed, so they are quoted, never trusted (Spec 008 §4.4).
- `record` never falls back to the job token or `Tokens.Api` (Q7, Spec 008 §5). On GitLab `CI_JOB_TOKEN` is always set and still refused.
- The gate (§4.2) runs before the config read. A PR job that runs `record` by mistake exits 2 on the first line of the log, whatever its config.
- Refused runs write no base report (§4.4).

## 6. Exit codes

### 6.1 Exit 2

| Code | Cause | Owner |
|---|---|---|
| XPD056 | §5's refusals; and the store's setup failures: `AuthenticationFailed` (``The writer credential was rejected: <git message>.``), `RefProtected` (``The server refused the push to `<ref>`: <git message>.``, with Spec 043's setup steps), `NotHistory` (``Branch `<ref>` exists and isn't Xping history (no meta.json); record never writes into it.``) | this spec, 026 |
| XPD009, XPD003 | `.xping.yml` at `HEAD` invalid, or of another major | 005 |
| XPD017 | Not a git repository | 007 |
| XPD019 | Several CI providers with `auto` | 008 |
| XPD043 | `history.ref` is the default or current branch | 026 |
| An `error` from `ResultReader` | As Spec 038 §6.1 | 023 |

Setup failures don't fix themselves. Each is exit 2, so the default branch goes red until someone fixes the setup.

The git messages are scrubbed by the store (Spec 026 §4.4) and again by `MessageScrubber`.

### 6.2 Not failures (exit 0)

| Case | Shown as |
|---|---|
| Nothing to record (§4.5, §4.7) | XPD058 |
| A run file already exists (§4.8) | XPD057 |
| Other jobs' results left out (§4.5) | XPD060 |
| The change couldn't be analyzed (§4.7.1, Spec 083 §5.2) | XPD072 |
| The badge couldn't be updated (§4.7.2, Spec 087 §6.4) | XPD105 |
| The store gave up on a transient failure: `Unreachable`, `Timeout`, `PushRetriesExhausted` (after Spec 026 §6.4's 10 tries) | XPD059: ``History not written: <the push timed out \| the remote was unreachable \| 10 pushes lost the race \| the history couldn't be read>; this run is not in history.`` After a split append (§4.8) whose earlier calls landed: ``…; <n> of <m> run files are not in history: <paths>.`` (the change file is never counted or listed here) |
| A base report not written (§4.4) | XPD051, XPD052 |
| Indistinct tests, partial runs, skipped scan files | XPD038, XPD039, XPD027 |

`record` never exits 1: it has no findings.

### 6.3 Stopping and exceptions

The first stage that ends with an exit-2 error stops the pipeline. An unexpected exception:

| Stage | Becomes |
|---|---|
| Base reports (§4.4) | XPD051 or XPD052 naming the exception type. The pipeline goes on. |
| Any other | XPD018, exit 70. Message and stack trace to the verbose log. |

`HistoryStoreException` is not unexpected: §6.1 and §6.2 map every `HistoryStoreFailure`. A `HistoryStoreFailure.Unreadable` (reserved for reads) is XPD059 too.

### 6.4 Precedence

130 (cancelled) > 64 (before the pipeline) > 70 > 2 > 0. A cancel during the push may have landed (Spec 026 §6.4); the next run's `AlreadyExists` says so if the same job is recorded again.

## 7. Where `record` runs

A run file is named per job (Spec 006 §5.4): commit, run id, the job attempt of the job `record` runs in, and a hash of the environment key, job name and matrix leg of each environment. So a job's run lands once only when it is recorded once, under its own key.

### 7.1 Its own job, or a fan-in

By default `record` writes only its own job's environments (§4.5): one file per key, usually one. Sessions of other jobs of the same run with another job name (a self-hosted workspace that keeps `.xping/` between jobs, Spec 022 §7.1) are left out with XPD060. Recording them here would write a sibling's file from whatever is on disk, maybe before the sibling's own `record` and from partial files, and on GitLab under this job's `CI_JOB_ID`, so a second time.

The filter can't tell apart siblings that share the job name and leg: GitHub matrix legs without `--env`, shards on every provider (Spec 024 §5 drops the shard index), and with `--env` a sibling leg on the same runner (Spec 024 §7 relabels by job name and runner). Their leftover sessions pass it. Sessions carry no job id to do better. Hosted runners start clean, and GitHub and GitLab clean ignored files by default (`actions/checkout` `clean`, GitLab `GIT_CLEAN_FLAGS`); on a kept workspace, pass `--results` with the job's own folder (§13).

`--fan-in` keeps every selected environment, one file each (Spec 006 §5.1). That is for one `record` job over sessions uploaded by other jobs (`xping capture`, the SDK; Spec 008 §9: a session's own environment wins). It is needed for shards on GitHub and Azure DevOps: shards share job name, leg and attempt, so per-shard `record`s write the same path and every shard after the first is lost (XPD057).

What a fan-in gives up: each leg's file carries the `record` job's attempt and start time (Spec 006 §5.1 takes them from the context), not the leg's. On GitHub the job attempt is the run attempt, the same for every job, so paths still match the leg's own. On GitLab and Azure DevOps they don't: a backfill of that run would name the legs' files after the legs' jobs. Backfill skips every run that already has a file in history, whatever its name (Spec 052 §5.2), so the run isn't doubled.

### 7.2 Layouts

| Setup | Where `record` runs |
|---|---|
| One test job | At the end of that job. |
| JUnit or TRX results | In the job that ran the tests. These formats carry no environment, so they get the importing job's key (Spec 008 §9). Imported in another job, they land under that job's name and runner and no PR check matches them. `init`'s stage 2 does this on purpose until `capture` ships: its `record` job imports the test job's TRX, and `check` compares with every environment (Spec 043 §7.1). |
| Matrix legs (different OS, database, …) | In each leg, with `--env` set from the matrix values (Spec 024 §7). Or one `record --fan-in` job over session files, but on GitHub only when each leg wrote its sessions with `xping capture --env` (Spec 080): GitHub gives no leg name and the SDK can't see `--env`, so SDK sessions of all legs share one key, their tests are indistinct (Spec 023 §5.5) and nothing is recorded (XPD038, XPD058). |
| Shards of one test job | One `record --fan-in` job over session files. On GitLab, each shard job may record itself instead: a shard's `CI_JOB_ID` makes its own path. |

**`record` must run when the tests fail.** History that sees only green runs has no failures to count. The step or job runs unless the run was cancelled: GitHub `if: ${{ !cancelled() }}` (also on a fan-in job, whose `needs` would otherwise skip it), GitLab `when: always` on the `record` job, Azure DevOps `condition: succeededOrFailed()`. A test step that fails the job must not end the job before `record`.

Spec 043's `init` writes these steps; `docs/reference/history.md` explains them.

The writer credential goes only into the `record` step's environment, after the tests: test code never sees it (Spec 010 §10). GitHub and Azure DevOps map secrets per step. GitLab sets CI/CD variables for the whole job, so there the variable is scoped to an environment only the `record` and `compact` jobs, and manual `history repair` and `backfill` jobs, declare (Specs 041 §7, 084 §12, 052 §9), and `record` runs in its own job: tests write sessions with `xping capture` (Spec 080), and a `record --fan-in` job reads them. JUnit or TRX imported in that job would get its key (above), so GitLab teams use `capture`, or accept the credential in the test job.

### 7.3 Re-runs

- **GitHub "Re-run failed jobs".** `record` keeps only attempts of the current run attempt (Spec 006 §5.2 step 1). A leg not re-run keeps its attempt-1 sessions; they are dropped. They are in history only if attempt 1's `record` ran, which §7.2's "runs when the tests fail" makes the normal case. If it didn't (cancelled, or set up without it), they are never recorded: recording them under attempt 2 would double them whenever attempt 1 did (Spec 023 §12).
- **Retrying only a fan-in `record` job on GitLab or Azure DevOps** gives it a new job attempt (`CI_JOB_ID`, `System.JobAttempt`), so it records the same legs again under new names, and the fold counts that run twice. Teams shouldn't retry it alone; a lost push is exit 0 (§6.2), so it rarely fails. Accepted (§13).
- **A shared self-hosted workspace** (Azure DevOps keeps `.xping/` between jobs by default) holds sibling jobs' sessions of the same run. Without `--fan-in` they are left out (XPD060, §7.1). A fan-in job on such an agent should read the downloaded folder with `--results`.

## 8. C# API (`Xping.Cli/Record`)

```csharp
internal sealed record RecordOptions(
    IReadOnlyList<string> Results, string? Env, string? HistoryRef, ProviderChoice Provider, bool FanIn, string? Sarif);

internal sealed class RecordPipeline
{
    public RecordPipeline(CliContext cli, ProviderStage provider, GitRunner gitRunner, GitChangeSource git,
        ResultStage results, BadgeStage badge, IHistoryStoreFactory history, TimeProvider time);   // BadgeStage: Spec 087 §10

    // §4–§6. Returns the exit code. Never throws except OperationCanceledException.
    public Task<int> RunAsync(RecordOptions options, CancellationToken cancellationToken);
}

// As built by this spec. Spec 041 phase 1 moves the members shared with compact to Xping.Cli/Pipeline's
// WriteRefusals, and the §4.2 gate to WriteGate (Spec 041 §8 has their final signatures); the rest stays here.
internal static class RecordRefusals
{
    // §5: the XPD056 diagnostic for a capability reason, a projection refusal or a store failure.
    public static Diagnostic NoContext(bool providerNone);
    public static Diagnostic For(CapabilityReason reason, ProviderContext context);
    public static Diagnostic For(RunProjectionRefusal refusal, string environmentKey);
    public static Diagnostic TooLarge(string path);
    public static Diagnostic NoRemote(string reason);
    public static Diagnostic NewerHistory(string historyRef);
    public static Diagnostic InvalidMeta(string historyRef);
    public static Diagnostic? For(HistoryStoreException exception, string historyRef);   // null: transient, §6.2
}
```

```csharp
// Xping.Cli/Pipeline: moved out of CheckPipeline (Spec 038 §4.2 steps 1–3, §4.4), unchanged in behaviour.
internal sealed class ProviderStage
{
    // Detection, ReadContext, ReadSecrets, Redaction. No lookups. Spec 008's ProviderResolution carries the
    // context, secrets, adapter, API and diagnostics; IsAmbiguous is the failure (XPD019).
    public ProviderResolution Read(ProviderChoice choice);
    // CompleteAsync for the needs the caller picks from the context it has (check: PullRequestText only on a PR).
    // Takes the context as it stands (the result of an earlier call), so a second call keeps what the first filled.
    public Task<(ProviderContext Context, IReadOnlyList<Diagnostic> Diagnostics)> CompleteAsync(
        ProviderContext context, IProviderApi api, ContextNeeds needs, CancellationToken ct);
}
internal sealed class ResultStage
{
    // Builds the ImportContext after the scan, with its lookup. Each diagnostic goes to `diagnostics` as it is
    // found, so an exception later still leaves the earlier ones with the caller (check's error result).
    public Task<ResultStageResult> RunAsync(ResultRequest request, StageClock clock,
        ICollection<Diagnostic> diagnostics, CancellationToken ct);
}
// Patterns from ConfigPrecedence.Results (config globs from the repo root, --results from the current
// directory, Spec 005 §9); the start directory and explicit store as ResultReader.ListAsync takes them.
internal sealed record ResultRequest(ResultPatterns Patterns, string StartDirectory, string? ExplicitStore,
    RunContext? Run, SessionEnvironment Environment, string? EnvOverride, string RepoRoot, ClassificationOptions Classification);
internal sealed record ResultStageResult(ResultRead Read, TestRun? Run, bool Failed);
```

- `IHistoryStoreFactory` (Spec 038 §9) gains `OpenForWrite`, so tests pass a store over a temp bare repo. A write with no history remote is refused as `HistoryRefusalKind.NoRemote` with Spec 026 §3.1's bare reason as the message, which `RecordRefusals.NoRemote` wraps (`WriteRefusals.NoRemote` since Spec 041 phase 1).
- `RecordPipeline` also takes an optional `RecordLimits` (one append's file and byte limits, the store's by default), so a test can split a small fan-in (§4.8), and exposes the diagnostics it raised, since stderr carries no codes.
- `HeadConfig` (`Xping.Cli/Pipeline`) holds `HEAD`'s resolution, the `.xping.yml` read and the XPD011 listing, shared with `CheckPipeline`.
- `RecordCommand` builds `RecordOptions` and calls `RecordPipeline`; it no longer calls `RepoConfig.TryLoad`.
- Spec 038's capability notes (§5.2 there) stay in `CheckPipeline`; `record` raises none.
- `RunProjection.Project` takes an `EnvironmentRun` and `RunAttempt` (Spec 023 §6.2, `FU-006-0002`). That change is Spec 023's; this spec only calls it.

## 9. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| Should a `record` failure fail the pipeline? | Setup failures yes (exit 2, §6.1); transient write failures no (XPD059, exit 0). No `--strict` (§3). |
| "Nothing to record" vs failure | Nothing to record is exit 0 with XPD058; refusals are exit 2 (§6). |
| Refuse outside default-branch runs | Exit 2 with XPD056, checked first (§4.2). A `record` step in a PR job is a wiring mistake to fix, not a no-op to hide. |
| Missing writer credential | Exit 2, never the job token (Q7). |
| Only its own job's environment? (Spec 022 §7.1 asked) | Yes by default, so a sibling's leftover sessions are never written as this job's (XPD060). `--fan-in` records every selected environment, for shards and session fan-in (§7.1). |
| Failing runs | `record` must run when the tests fail (§7.2), or history counts no failures. |
| Batch limits | Split into Spec 026's per-call limits (§4.8). |
| Config source | `.xping.yml` at `HEAD`, as `check` (§4.3). |
| When the base reports are written | After the gate and the config, before the results, so an import error still leaves a base (§4.4). Never on a refused run. |
| Stored aliases | Read from `state.json` before projecting; unread → list them all (§4.6, Spec 006 §8.1). |
| Empty run files | Not written (§4.7). |
| Partial runs | Recorded (§4.7). |
| One commit per job | `AppendRunsAsync` with every file, split only past the store's limits (§4.8). |
| `--no-push` | Removed (§3). |
| Output | Text lines on stdout, no `--format` (§3, §4.9). |
| Shared code with `check` | `ProviderStage` and `ResultStage` (§8), moved by this spec's phase 1. |
| Writer credential on GitLab | Scoped to an environment only the `record`, `compact` and manual `history repair` jobs declare; tests write sessions with `capture` (§7.2). |

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD056 | `RecordRefused` (Spec 041: `HistoryWriteRefused`) | error | `record` (or `compact`, Spec 041) can't write history from this run: §5's cases and the store's setup failures (§6.1). Messages name the command. Exit 2. |
| XPD057 | `RunAlreadyRecorded` | warning | A run file's path already exists; nothing written for it (§4.8). Names the path; hints at `--env`. |
| XPD058 | `NothingRecorded` | warning | No result files, or no test with an outcome to record (§4.5, §4.7). Exit 0. |
| XPD059 | `HistoryNotWritten` | warning | The store gave up on a transient failure; this run (or the files of the failed call) is not in history (§6.2). Exit 0. |
| XPD060 | `OtherJobsNotRecorded` | warning | Without `--fan-in`, results of other jobs were left out (§4.5, §7.1). Count and job names; hints at `--fan-in` and `--results`. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers them. XPD055 is Spec 039's; these are the next free codes. XPD014's row gains "`record` adds XPD056" next to "refuses to write".

## 11. Tests

### 11.1 Unit (`Xping.Cli.Tests/Record`)

- `EachCapabilityReasonHasItsMessage` (theory over §5's rows) / `EachProjectionRefusalHasItsMessage` / `StoreFailuresSplitIntoRefusalsAndWarnings` (theory over `HistoryStoreFailure`: auth, protected, not history → XPD056; the rest → XPD059)
- `TheRecordedLineHasPathKeyAndCounts` / `ZeroCountsAreLeftOut`
- `TheProjectionGetsTheContextJob` (`RunAttempt`, `JobAttempt`, both start times, the clock)

### 11.2 End to end (`Xping.Cli.IntegrationTests/Record`)

`TempGitRepo` (Spec 011), results from `samples/`, Spec 008's `FakeProviderAdapter` for a default-branch push, and a local bare repo as the history remote through a test `IHistoryStoreFactory` (Spec 038 §12.2). No network, no sleeps.

- **Breakdown acceptance:** `TwoParallelRecordsBothLand` (two concurrent `RecordPipeline.RunAsync` calls in-process, two jobs of one run through two `FakeProviderAdapter` contexts, each with its own store instance over one bare remote, as Spec 026 §2 says concurrent writers are: both files on the tip) / `APullRequestRefusesWithXPD056AndExit2`.
- Refusals, one per row of §5: `NoContextRefuses` / `ProviderNoneRefuses` / `APushToAnotherBranchRefuses` / `ATagRunRefuses` / `AnUnknownDefaultBranchRefuses` / `NoWriterTokenRefusesAndNeverUsesTheJobToken` / `ANewerHistoryRefuses` / `ARunWithoutAStartTimeRefuses` / `ABranchWithoutMetaIsNeverWritten`.
- `ARefusedRunReadsNoConfigAndWritesNoBaseReport` (an invalid `.xping.yml` and a GitLab MR context with `--sarif`: XPD056, no XPD009, no Code Quality file, no SARIF file). Phase 1 builds it as `ARefusedRunReadsNoConfig`; phase 2 adds the base-report checks.
- `ConfigComesFromHeadNotTheWorkingTree` (an uncommitted `.xping.yml` with `history.ref: other` is ignored).
- `TheFirstRecordCreatesTheBranch` / `ASecondRecordOfTheSameJobIsXPD057AndExit0` / `GitHubLegsWithoutEnvCollideWithAHint` / `LegsWithEnvGetTwoFiles`.
- `AFanInJobRecordsEachLegUnderItsOwnKey` (two legs' session files in one `.xping/`, `--fan-in`: two run files, each leg's key) / `WithoutFanInOtherJobsAreXPD060` (the same files without the option: none written, XPD058 and XPD060) / `ASiblingsSessionsAreNotWritten` (this job's and a sibling's sessions: only this job's file).
- `AFanInOverTheBatchLimitIsSplit` (a store with a small limit: two commits, every file added) / `AFailedSecondBatchKeepsTheFirst`.
- `TheEnvHintOnlyForThisJobsOwnFile` (XPD057 with and without the hint).
- `APullRequestMakesNoJobTimesLookup` (the fake API sees only the default-branch call).
- `AReRunRecordsOnlyItsOwnAttempt` (GitHub attempt 2 with a leg's attempt-1 sessions: those tests aren't in the file).
- `NoResultsIsXPD058AndExit0AndOpensNoHistory` (the remote saw no request) / `OnlySkippedTestsIsXPD058`.
- `StoredAliasesAreLeftOut` / `AnInvalidStateListsEveryAlias`.
- `ATransientPushFailureIsXPD059AndExit0` / `ARejectedTokenIsXPD056AndExit2` / `AProtectedRefIsXPD056AndExit2`.
- `JUnitResultsGetFingerprintKeys` (the identity scan, with the `analysis` section at `HEAD`) / `TheIdentityScanRunsOnlyForJUnitOrTrx`.
- `GitLabWritesAnEmptyCodeQualityReport` / `OnlyGitLabGetsACodeQualityReport` / `ACodeQualityReportIsWrittenEvenWhenImportFails` / `AMissingProjectDirIsXPD051AndKeepsTheExitCode` / `AnUnwritableCodeQualityReportIsXPD051AndKeepsTheExitCode` / `SarifWritesAnEmptyLog` / `AnUnwritableSarifIsXPD052AndKeepsTheExitCode`.
- `MalformedJUnitExits2` / `AnUnexpectedExceptionExits70` (the history stage throws; the projection is a pure function with no seam to make it throw).
- `TheRunFileHoldsNoSensitiveField` (runner name, messages, stack traces from a session that has them; Spec 006 §14's check, end to end).
- The badge stage's tests (§4.7.2) are Spec 087 §13.2.

Existing tests that change, since `record` now refuses outside CI before reading config and `--no-push` is gone:

- `ConfigWiringTests` (Spec 005): the `record` row of `AnInvalidConfigExitsWithInputError` is removed (`backfill`'s row stays until Spec 052 §12.2 removes it), and `OutsideARepoTheCurrentDirectoryIsUsed` switches to `backfill` (`compact` gates first too, Spec 041 §11.2; Spec 052 §12.2 then removes it).
- `XpingAppTests`: `AGitFailureOtherThanNoRepoIsAnInputError` runs `backfill` instead of `record` (Spec 041 §11.2; Spec 052 §12.2 then makes it a `RepoConfig` test); the `record` row of `EveryCommandParsesItsOptionsAndReportsNotImplemented` is removed (`record` is built).

## 12. Code changes

| Where | Change |
|---|---|
| `Xping.Cli/Commands/RecordCommand.cs` | Calls `RecordPipeline`; `--no-push` removed; `--env`, `--provider`, `--fan-in`, `--sarif` added. |
| `Xping.Cli/Record` | New: `RecordOptions`, `RecordPipeline`, `RecordRefusals`. Spec 087 §6.1: `RecordPipeline` calls `BadgeStage` after the change stage and passes the badge files to the append as outputs. |
| `Xping.Cli/Pipeline` | New: `ProviderStage`, `ResultStage`, moved out of `CheckPipeline` (Spec 038 §9 updated). Spec 041 phase 1 later moves the shared refusals and the gate here (Spec 041 §8). |
| `Xping.Cli/Check` | `IHistoryStoreFactory.OpenForWrite`. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD056–XPD060; XPD014's row. |
| `docs/reference/exit-codes.md`, `Xping.Core/ExitCodes.cs` | A short section on `record`: what is exit 2 (§6.1), what is only a warning (§6.2). `InputError`'s meaning widens to "an input or the setup (results, history, configuration, CI environment) is missing, unreadable or refused": `check`'s XPD019 and XPD043 already use it that way. Same failure class, so not a new meaning. |
| `docs/reference/history.md` | "Recording": §7's layouts, running when tests fail, `--fan-in`, the writer credential in the `record` step only. |
| `tests/Xping.Cli.IntegrationTests/ConfigWiringTests.cs`, `tests/Xping.Cli.Tests/XpingAppTests.cs` | §11.2's last list. |

No new exit code, config key or package.

### Out of scope

- The writer credential's setup and the CI templates (Specs 010, 043, 056, 057).
- Real provider API calls for job and run start times and the default branch (Specs 047, 048). Until then `record` uses the fallbacks of Spec 006 §5.1.
- The change stage itself (Spec 083 §5.2, §4.7.1 here).
- Earlier CI attempts' sessions (Spec 082).
- `compact`, `backfill` (Specs 041, 052).

## 13. Risks

- **A fan-in on GitLab or Azure DevOps doubles a run** when the `record` job is retried alone (§7.3). The job attempt and start time come from the job `record` runs in, and sessions carry none of the leg's. A session field with the leg's job attempt and start (Spec 001, additive) would fix it; left until a team hits it. A later backfill doesn't double it: it skips runs already in history (Spec 052 §5.2).
- **Same-name siblings pass the own-job filter** (§7.1): on a self-hosted runner that keeps `.xping/`, a shard's or leg's leftover sessions are recorded by the next one, and counted twice. `--results` with the job's own folder avoids it; a job id in sessions (Spec 001, additive) would fix it.
- **A `record` skipped on failure** leaves history all green (§7.2). `init` writes the conditions; hand-written pipelines may miss them.
- **No job start time on GitHub until Spec 047.** `startedAt` falls back to the earliest session start (Spec 006 §5.1). JUnit files without timestamps then give no start time and `record` refuses (§5). TRX and session files always have one.
- **Azure DevOps refuses until Spec 048** (no default branch without the API; Spec 008 §15). Refusing is the safe failure.
- **A lost push is silent apart from XPD059.** One missing run barely moves a baseline; a team whose pushes always fail sees XPD059 on every run. If that proves too quiet, `--strict` is additive.
- **History poisoning** by anyone with the writer credential (Q7). Out of reach here: Spec 010's protection, Spec 084's verification, and history never lowering a finding.

## 14. Conflicts found while writing this spec

- **Spec 022 §7.1 left open whether `record` keeps only its own job's environment.** Yes by default; `--fan-in` keeps all (§7.1). Spec 022 updated.
- **Spec 006 §5.4 promises that `record` and a backfill of one job give the same path.** Not for a fan-in on GitLab or Azure DevOps (§7.1). Recorded as a risk (§13); Spec 052 §5.2 later made backfill skip whole runs already in history, so it can't double one.
- **The `RecordCommand` stub had `--no-push`**, which Spec 026's store can't honour (no local ref). Removed (§3).
- **The stub loaded `.xping.yml` from the working tree** (`RepoConfig.TryLoad`). `record` reads it at `HEAD`, as `check` (§4.3). Spec 005 §15's table row updated.
- **Spec 006 §5 says "one file per `record` call: one job".** With `--fan-in` one call writes one file per leg (Spec 006 §5.1 already says "one file per key"). Spec 006 §5 reworded.
- **Spec 005 §10, §14 and §15 had `record` load the working-tree config first.** Updated (§4.3).
- **Spec 006 §5.1 and §5.4 promise the same `startedAt` and path for `record` and backfill.** The fan-in exception is noted in both (§7.1).
- **Spec 038 §13 listed `Xping.Cli/Pipeline` as its own.** This spec owns it: phase 1 moves the stages out of `CheckPipeline`. Spec 038 updated.
- **The breakdown's `--strict`** is not added (§3, §9).
- **Spec 038 §4.2 and §4.4 were private to `CheckPipeline`.** They move to `Xping.Cli/Pipeline` so `record` runs the same code (§8). Spec 038 §9 and §13 updated.
- **Breakdown dependencies** missed 005, 007, 022, 034 and 038. Updated.
- Spec 087 (README badge): a badge stage after the change stage (§4.7.2), its files passed to the append as outputs (§4.8), the ``Updated badge`` line (§4.9), XPD105 (§6.2), `BadgeStage` in the constructor (§8).

## 15. Implementation phases

Built on `feat/spec-040-record` off `main`, one branch per phase (`phase/spec-040-record/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Record | `1-record` | §3, §4 except §4.4, §5, §6, §7, §8, XPD056–XPD060, the shared stages, the docs. | All but the base-report tests. | — (Spec 008, Spec 023 [and `FU-006-0002`], Spec 024 phase 1, Spec 026 phase 2, Spec 038 phase 2) |
| 2. Base reports | `2-base-reports` | §4.4. | The base-report tests. | 1 (Spec 036 phase 2, Spec 037) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
