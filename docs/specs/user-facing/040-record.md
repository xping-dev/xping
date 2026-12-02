---
spec: "040"
status: ready
depends_on: ["005", "006", "007", "008", "011", "012", "020", "021", "022", "023", "024", "026", "034", "036", "037", "038"]
---

# Spec 040: `xping record`

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-040-xping-record) (pre-spec §5; Q7, Q15, Q16, Q23, Q25). This file says exactly what to build.
> Contract: which runs may write (§5), the `record` pipeline (§4), its exit codes (§6), and where `record` must run so each run lands once (§7). Code: `RecordCommand` and `RecordPipeline` in `Xping.Cli/Record`; the provider and result stages move out of `CheckPipeline` so both commands share them (§8).
> Four new diagnostics: XPD056 `RecordRefused` (error), XPD057 `RunAlreadyRecorded` (warning), XPD058 `NothingRecorded` (warning), XPD059 `HistoryNotWritten` (warning). No new exit code, config key or package. One option removed (`--no-push`), one added by Spec 037 (`--sarif`).

## 1. Summary

`xping record` is the only command that adds runs to history. It runs at the end of a default-branch CI job, reads that job's test results, projects them into run files (Spec 006 §5) and appends them to the history branch through Spec 026's git store.

Every part is specified elsewhere: provider context (008), config (005), result reading and assembly (020–023), environment keys (024), the projection (006), the store and its write guard (026), the empty base reports (036, 037). This spec wires them and fixes what only the command can decide:

- which runs may write, and what `record` says when it refuses (§5);
- the order of the stages (§4);
- which failures are exit 2, and which are only a warning (§6);
- where `record` runs so that a job's run lands once and under the right key (§7).

Rules of thumb: **refuse loudly, fail softly.** A setup that can never write (a PR job, no writer credential, a protected ref) is exit 2, so a team sees it the first day instead of finding an empty history a month later. A network failure on one run is a warning: history is a sample, and a red default branch for a lost push makes teams remove `record`. **Write nothing rather than something wrong.** Any doubt about the run's identity (run id, commit, start time) refuses the whole run.

## 2. Conventions

As Spec 038 §2. "The context" is Spec 008's `ProviderContext`; "the store" is Spec 026's `GitHistoryStore` opened for writing.

## 3. Command

```
xping record [--results <pattern>…] [--env <leg>] [--history-ref <branch>] [--provider auto|github|gitlab|azure-devops|none]
             [--sarif <file>] [--verbose]
```

Every option is owned by another spec: `--results` (023 §4.2), `--env` (024 §7), `--history-ref` (005 §9), `--provider` (008 §8), `--sarif` (037 §10). Parse errors are exit 64 (a bad pattern, `--env` or `--history-ref`).

- `--no-push` is removed. The store builds commits in a temp repo and pushes them (Spec 026 §6); there is no local ref to write to, and a run that isn't pushed isn't history.
- No `--format`. `record` has no result document: a few lines on stdout (§4.9) and diagnostics on stderr. A JSON shape can be added later, additively (Spec 007 §16, out of scope).
- No `--strict`. The breakdown proposed it to turn a lost push into a failure. Setup errors already fail (§6.1); a transient loss is one run (§6.2). Added later if a team asks.

## 4. Pipeline

One `RecordPipeline.RunAsync` call, in this order. The first stage that ends in an exit-2 error stops it (§6.3). The verbose log gets one line per stage with its time, through Spec 038's `StageClock`. There is no time budget: `record` is not on the PR's critical path.

### 4.1 Provider

1. `ProviderDetection.Detect` (Spec 008 §8). XPD019 → exit 2. No context (none detected, or `--provider none`) → XPD056, exit 2 (§5).
2. `ReadContext` and `ReadSecrets`. Every secret goes to `Redaction.AddSecret` before anything is logged.
3. `ProviderContextLookups.CompleteAsync(context, JobTimes | DefaultBranch, api)` (Spec 008 §6). A failed lookup is XPD021 and the field stays `null`.

This is Spec 038 §4.2's stage with other `needs` and no capability notes. Both commands call the same `ProviderStage` (§8).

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
2. With `--sarif <file>`: `SarifLog.WriteEmpty(producer, stream)` to that file, with the `ProducerInfo` `check` builds (Spec 007 §3.1). Written as Spec 034 §3 writes `--output` (missing directories created, a temp file moved over). A failure is XPD052.

Neither changes the exit code. A refused run (§5) writes neither: a PR job must never produce the target branch's base report.

### 4.5 Results

Spec 038 §4.4, unchanged, through the shared `ResultStage` (§8):

1. `ResultReader.ListAsync` over the config's `results` and `--results` (`ConfigPrecedence.Results`).
2. Identity scan, only when the listing has a JUnit or TRX file: `TestFiles.List` with the `ClassificationOptions` of the `analysis` section from §4.3, the scanners, `FingerprintLookup.From` (Spec 012 §9). XPD027 when files were skipped.
3. `ResultReader.ImportAsync` with `ProviderStamping.Run(context)`, `ProviderStamping.Environment(context, HostFacts.Current, --env)` and the lookup. Store selection in CI mode (Spec 022 §7.1): only this run's sessions.
4. `ResultRead.HasErrors` → exit 2 with every diagnostic (FU-001-0003).
5. `RunAssembler.Assemble` → `TestRun`.

No result files at all, or a `TestRun` with no environment: XPD058 (§4.9), exit 0. The history is never opened.

### 4.6 History read

1. `HistoryStores.OpenForWrite(context, secrets, config, repoRoot)` (Spec 026 §7). The gate (§4.2) and the guard (§4.3) already passed, so a refusal here is a bug (exit 70).
2. `OpenAsync`. `null` (no ref yet) → no stored aliases; the first append creates the branch (Spec 026 §6.3).
3. One `ReadManyAsync(["meta.json", "stats/state.json"])`, then `HistoryJson.ReadMeta` and `ReadState`:
   - `NewerMajor` in either → XPD014 and XPD056 ("upgrade Xping"), exit 2. An older CLI never writes into a newer tree (Spec 006 §4).
   - `state.json` missing (nothing compacted) → no stored aliases.
   - `state.json` invalid → XPD013, no stored aliases: the run file lists every alias, which is harmless (Spec 006 §8.1).
   - `meta.json` missing on an existing ref → nothing here; the append refuses it as `NotHistory` (§6.1).
   - `meta.json` invalid → XPD013, and the append goes on: the store checks only that the file exists, and readers already treat the history as unavailable.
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

- **A refusal** (`NoRunId`, `InvalidCommitSha`, `InvalidJobAttempt`, `NoStartTime`) for any environment refuses the whole run: XPD056 naming the reason (§5), exit 2, nothing written. Every environment shares the run block and job, so one refusal means the inputs are wrong for all.
- **A run file with no tests** (every test skipped, indistinct, or from an earlier run attempt, Spec 006 §5.2) is dropped, with a verbose line. It would add a file that says nothing.
- **Partial environments** (XPD039, Spec 023 §5.7) are recorded. The tests that ran did run; a missing test means "not run" (Spec 006 §5).
- `HistoryJson.Write(RunFile)` serializes each file. A file over 64 MiB (`HistoryWriteException`) → XPD056 naming the path, exit 2 (Spec 006 §9.3).
- The path is `RunFileNames` (Spec 006 §5.4).

No run file left → XPD058, exit 0.

### 4.8 Append

One `AppendRunsAsync` call with every run file: one commit and one push for the job (Spec 026 §6.2). Per path:

- `Added` → a stdout line (§4.9).
- `AlreadyExists` → XPD057 (warning). The message names the path and the two causes: this job was recorded already (`record` ran twice, or a backfill wrote it), or two jobs share one run file name, usually GitHub matrix legs without `--env` (Spec 006 §5.4, Spec 024). Hint: ``pass --env with the matrix values on each leg``.

A `HistoryStoreException` is mapped by §6.

### 4.9 Output

Stdout, one line per added file, then nothing else:

```
Recorded runs/3f2b…e1-12345-1-a1b2c3d4.json (linux-x64/test): 812 tests, 3 flaky, 1 failed.
```

The full path (shortened here), the environment key, the test count and the `flaky` and `fail` counts when not zero. Values go through Spec 036 §8's printable-text rule, as diagnostics do. With nothing added, stdout is empty.

Diagnostics go to stderr through `DiagnosticPrinter`, once each, as they are raised (Spec 034 §3). XPD058's messages: ``Nothing recorded: no result files.`` / ``Nothing recorded: no test in the results has an outcome to record for this run attempt.``

## 5. Which runs write

| Case | Reason | XPD056 message |
|---|---|---|
| No CI context | — | ``record runs only in CI: no CI provider detected.`` With `--provider none`: ``… --provider none turns CI off.`` |
| PR, merge queue, `workflow_run`, tag, other event | `NotDefaultBranch` | ``History is written only from default-branch runs; this is a <event> run.`` (`RunEvent` camelCase) |
| Push, schedule or manual run on another branch | `NotDefaultBranch` | ``History is written only from the default branch `<default>`; this run is on `<branch>`.`` |
| Branch or default branch unknown | `DefaultBranchUnknown` | ``The default branch is unknown, so record can't tell whether this run may write history.`` + hint: Azure DevOps ``map SYSTEM_ACCESSTOKEN`` (needs Spec 048), GitHub ``map GITHUB_TOKEN`` (Spec 047); a missing `Branch` names XPD020's variable. |
| No writer credential | `NoToken` | ``XPING_HISTORY_TOKEN is not set. record writes history only with the writer credential, never the job token.`` |
| Projection refused (§4.7) | — | ``Run not recorded: the provider's run id is unknown.`` / ``… the commit SHA is missing or not a full SHA.`` / ``… the job attempt is empty.`` / ``… no start time is known: no job or run start from the provider, and no result file has one.`` |
| Run file too large (§4.7) | — | ``Run not recorded: runs/<name>.json would be over 64 MiB.`` |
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
| The store gave up on a transient failure: `Unreachable`, `Timeout`, `PushRetriesExhausted` (after Spec 026 §6.4's 10 tries) | XPD059: ``History not written: <the push timed out \| the remote was unreachable \| 10 pushes lost the race>; this run is not in history.`` |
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

### 7.1 Every environment it reads

`record` writes one run file per environment the result selection gives (Spec 006 §5.1), not only its own job's. That is what makes a fan-in job possible: matrix legs or shards that write sessions (`xping capture`, the SDK) upload `.xping/`, and one `record` job records them all, each leg under its own key (Spec 008 §9: a session's own environment wins).

The alternative, keeping only environments whose job equals `record`'s, was rejected: GitHub and Azure DevOps shards share job name, leg and attempt, so per-shard `record`s write the same path and every shard after the first is lost (XPD057). Only a fan-in job can record them as one run.

### 7.2 Layouts

| Setup | Where `record` runs |
|---|---|
| One test job | At the end of that job. |
| JUnit or TRX results | In the job that ran the tests. These formats carry no environment, so they get the importing job's key (Spec 008 §9). Imported in another job, they land under that job's name and runner and no PR check matches them. |
| Matrix legs (different OS, database, …) | In each leg, with `--env` set from the matrix values (Spec 024 §7); or once in a fan-in job over session files. |
| Shards of one test job | A fan-in job over session files. On GitLab, each shard job may record itself instead: a shard's `CI_JOB_ID` makes its own path. |

Spec 043's `init` writes these steps; `docs/reference/history.md` explains them.

The writer credential goes only into the `record` step's environment, after the tests: test code never sees it (Spec 010 §10).

### 7.3 Re-runs

- **GitHub "Re-run failed jobs".** `record` keeps only attempts of the current run attempt (Spec 006 §5.2 step 1). A leg not re-run keeps its attempt-1 sessions; they are dropped, and stay in the file attempt 1's `record` wrote.
- **Retrying only a fan-in `record` job on GitLab or Azure DevOps** gives it a new job attempt (`CI_JOB_ID`, `System.JobAttempt`), so it records the same legs again under new names, and the fold counts that run twice. Teams shouldn't retry it alone; a lost push is exit 0 (§6.2), so it rarely fails. Accepted (§13).
- **A shared self-hosted workspace** (Azure DevOps keeps `.xping/` between jobs by default) holds sibling jobs' sessions of the same run. On GitHub and Azure DevOps their paths match the sibling's own `record`, so they come back `AlreadyExists` (XPD057). Teams that see it pass `--results` with the job's own folder.

## 8. C# API (`Xping.Cli/Record`)

```csharp
internal sealed record RecordOptions(
    IReadOnlyList<string> Results, string? Env, string? HistoryRef, ProviderChoice Provider, string? Sarif);

internal sealed class RecordPipeline
{
    public RecordPipeline(CliContext cli, ProviderStage provider, GitRunner gitRunner, GitChangeSource git,
        ResultStage results, IHistoryStoreFactory history, TimeProvider time);

    // §4–§6. Returns the exit code. Never throws except OperationCanceledException.
    public Task<int> RunAsync(RecordOptions options, CancellationToken cancellationToken);
}

internal static class RecordRefusals
{
    // §5: the XPD056 diagnostic for a capability reason, a projection refusal or a store failure.
    public static Diagnostic For(CapabilityReason reason, ProviderContext context);
    public static Diagnostic For(RunProjectionRefusal refusal);
    public static Diagnostic? For(HistoryStoreException exception, string historyRef);   // null: transient, §6.2
}
```

```csharp
// Xping.Cli/Pipeline: moved out of CheckPipeline (Spec 038 §4.2, §4.4), unchanged in behaviour.
internal sealed class ProviderStage
{
    public Task<ProviderStageResult> RunAsync(ProviderChoice choice, ContextNeeds needs, CancellationToken ct);
}
internal sealed record ProviderStageResult(ProviderContext? Context, ProviderSecrets? Secrets, ICiProviderAdapter? Adapter,
    IReadOnlyList<Diagnostic> Diagnostics, bool Failed);

internal sealed class ResultStage
{
    public Task<ResultStageResult> RunAsync(IReadOnlyList<string> patterns, ImportContext import,
        ClassificationOptions classification, StageClock clock, CancellationToken ct);
}
internal sealed record ResultStageResult(ResultRead Read, TestRun? Run, IReadOnlyList<Diagnostic> Diagnostics);
```

- `IHistoryStoreFactory` (Spec 038 §9) gains `OpenForWrite`, so tests pass a store over a temp bare repo.
- `RecordCommand` builds `RecordOptions` and calls `RecordPipeline`; it no longer calls `RepoConfig.TryLoad`.
- `RunProjection.Project` takes an `EnvironmentRun` and `RunAttempt` (Spec 023 §6.2, `FU-006-0002`). That change is Spec 023's; this spec only calls it.

## 9. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| Should a `record` failure fail the pipeline? | Setup failures yes (exit 2, §6.1); transient write failures no (XPD059, exit 0). No `--strict` (§3). |
| "Nothing to record" vs failure | Nothing to record is exit 0 with XPD058; refusals are exit 2 (§6). |
| Refuse outside default-branch runs | Exit 2 with XPD056, checked first (§4.2). A `record` step in a PR job is a wiring mistake to fix, not a no-op to hide. |
| Missing writer credential | Exit 2, never the job token (Q7). |
| Only its own job's environment? (Spec 022 §7.1 asked) | No: every selected environment, one file each, so fan-in works (§7.1). |
| Config source | `.xping.yml` at `HEAD`, as `check` (§4.3). |
| When the base reports are written | After the gate and the config, before the results, so an import error still leaves a base (§4.4). Never on a refused run. |
| Stored aliases | Read from `state.json` before projecting; unread → list them all (§4.6, Spec 006 §8.1). |
| Empty run files | Not written (§4.7). |
| Partial runs | Recorded (§4.7). |
| One commit per job | `AppendRunsAsync` with every file (§4.8). |
| `--no-push` | Removed (§3). |
| Output | Text lines on stdout, no `--format` (§3, §4.9). |
| Shared code with `check` | `ProviderStage` and `ResultStage` (§8). |

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD056 | `RecordRefused` | error | `record` can't write history from this run: §5's cases and the store's setup failures (§6.1). Exit 2. |
| XPD057 | `RunAlreadyRecorded` | warning | A run file's path already exists; nothing written for it (§4.8). Names the path; hints at `--env`. |
| XPD058 | `NothingRecorded` | warning | No result files, or no test with an outcome to record (§4.5, §4.7). Exit 0. |
| XPD059 | `HistoryNotWritten` | warning | The store gave up on a transient failure; this run is not in history (§6.2). Exit 0. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers them. XPD055 is Spec 039's; these are the next free codes. XPD014's row gains "`record` adds XPD056" next to "refuses to write".

## 11. Tests

### 11.1 Unit (`Xping.Cli.Tests/Record`)

- `EachCapabilityReasonHasItsMessage` (theory over §5's rows) / `EachProjectionRefusalHasItsMessage` / `StoreFailuresSplitIntoRefusalsAndWarnings` (theory over `HistoryStoreFailure`: auth, protected, not history → XPD056; the rest → XPD059)
- `TheRecordedLineHasPathKeyAndCounts` / `ZeroCountsAreLeftOut`
- `TheProjectionGetsTheContextJob` (`RunAttempt`, `JobAttempt`, both start times, the clock)

### 11.2 End to end (`Xping.Cli.IntegrationTests/Record`)

`TempGitRepo` (Spec 011), results from `samples/`, Spec 008's `FakeProviderAdapter` for a default-branch push, and a local bare repo as the history remote through a test `IHistoryStoreFactory` (Spec 038 §12.2). No network, no sleeps.

- **Breakdown acceptance:** `TwoParallelRecordsBothLand` (two processes, two jobs of one run, one bare remote: both files on the tip) / `APullRequestRefusesWithXPD056AndExit2`.
- Refusals, one per row of §5: `NoContextRefuses` / `ProviderNoneRefuses` / `APushToAnotherBranchRefuses` / `ATagRunRefuses` / `AnUnknownDefaultBranchRefuses` / `NoWriterTokenRefusesAndNeverUsesTheJobToken` / `ANewerHistoryRefuses` / `ARunWithoutAStartTimeRefuses` / `ABranchWithoutMetaIsNeverWritten`.
- `ARefusedRunReadsNoConfigAndWritesNoBaseReport` (an invalid `.xping.yml` and a PR context: XPD056, no XPD009, no Code Quality file).
- `ConfigComesFromHeadNotTheWorkingTree` (an uncommitted `.xping.yml` with `history.ref: other` is ignored).
- `TheFirstRecordCreatesTheBranch` / `ASecondRecordOfTheSameJobIsXPD057AndExit0` / `GitHubLegsWithoutEnvCollideWithAHint` / `LegsWithEnvGetTwoFiles`.
- `AFanInJobRecordsEachLegUnderItsOwnKey` (two legs' session files in one `.xping/`: two run files, each leg's key).
- `AReRunRecordsOnlyItsOwnAttempt` (GitHub attempt 2 with a leg's attempt-1 sessions: those tests aren't in the file).
- `NoResultsIsXPD058AndExit0AndOpensNoHistory` (the remote saw no request) / `OnlySkippedTestsIsXPD058`.
- `StoredAliasesAreLeftOut` / `AnInvalidStateListsEveryAlias`.
- `ATransientPushFailureIsXPD059AndExit0` / `ARejectedTokenIsXPD056AndExit2` / `AProtectedRefIsXPD056AndExit2`.
- `JUnitResultsGetFingerprintKeys` (the identity scan, with the `analysis` section at `HEAD`) / `TheIdentityScanRunsOnlyForJUnitOrTrx`.
- `GitLabWritesAnEmptyCodeQualityReport` / `ACodeQualityReportIsWrittenEvenWhenImportFails` / `SarifWritesAnEmptyLog` / `AnUnwritableSarifIsXPD052AndKeepsTheExitCode`.
- `MalformedJUnitExits2` / `AnExceptionInProjectionExits70`.
- `TheRunFileHoldsNoSensitiveField` (runner name, messages, stack traces from a session that has them; Spec 006 §14's check, end to end).

`ConfigWiringTests` (Spec 005): the `record` rows of `AnInvalidConfigExitsWithInputError` and `OutsideARepoTheCurrentDirectoryIsUsed` move to `compact`, since `record` now refuses outside CI before reading config.

## 12. Code changes

| Where | Change |
|---|---|
| `Xping.Cli/Commands/RecordCommand.cs` | Calls `RecordPipeline`; `--no-push` removed; `--env`, `--provider`, `--sarif` added. |
| `Xping.Cli/Record` | New: `RecordOptions`, `RecordPipeline`, `RecordRefusals`. |
| `Xping.Cli/Pipeline` | New: `ProviderStage`, `ResultStage`, moved out of `CheckPipeline` (Spec 038 §9 updated). |
| `Xping.Cli/Check` | `IHistoryStoreFactory.OpenForWrite`. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD056–XPD059; XPD014's row. |
| `docs/reference/exit-codes.md` | A short section on `record`: what is exit 2 (§6.1), what is only a warning (§6.2). |
| `docs/reference/history.md` | "Recording": §7's layouts and the writer credential in the `record` step only. |
| `tests/Xping.Cli.IntegrationTests/ConfigWiringTests.cs` | §11.2's last paragraph. |

No new exit code, config key or package.

### Out of scope

- The writer credential's setup and the CI templates (Specs 010, 043, 056, 057).
- Real provider API calls for job and run start times and the default branch (Specs 047, 048). Until then `record` uses the fallbacks of Spec 006 §5.1.
- Findings counts in run files for `xping stats` (Spec 083 proposes extending `record`).
- Earlier CI attempts' sessions (Spec 082).
- `compact`, `backfill` (Specs 041, 052).

## 13. Risks

- **Fan-in retries double a run on GitLab and Azure DevOps** (§7.3). The job attempt comes from the job `record` runs in, and sessions carry none of the leg's. A session field with the leg's job attempt (Spec 001, additive) would fix it; left until a team hits it.
- **No job start time on GitHub until Spec 047.** `startedAt` falls back to the earliest session start (Spec 006 §5.1). JUnit files without timestamps then give no start time and `record` refuses (§5). TRX and session files always have one.
- **Azure DevOps refuses until Spec 048** (no default branch without the API; Spec 008 §15). Refusing is the safe failure.
- **A lost push is silent apart from XPD059.** One missing run barely moves a baseline; a team whose pushes always fail sees XPD059 on every run. If that proves too quiet, `--strict` is additive.
- **History poisoning** by anyone with the writer credential (Q7). Out of reach here: Spec 010's protection, Spec 084's verification, and history never lowering a finding.

## 14. Conflicts found while writing this spec

- **Spec 022 §7.1 left open whether `record` keeps only its own job's environment.** It records every selected environment (§7.1). Spec 022 updated.
- **The `RecordCommand` stub had `--no-push`**, which Spec 026's store can't honour (no local ref). Removed (§3).
- **The stub loaded `.xping.yml` from the working tree** (`RepoConfig.TryLoad`). `record` reads it at `HEAD`, as `check` (§4.3). Spec 005 §15's table row updated.
- **Spec 006 §5 says "one file per `record` call: one job".** In a fan-in job one call writes one file per leg (Spec 006 §5.1 already says "one file per key"). Spec 006 §5 reworded.
- **The breakdown's `--strict`** is not added (§3, §9).
- **Spec 038 §4.2 and §4.4 were private to `CheckPipeline`.** They move to `Xping.Cli/Pipeline` so `record` runs the same code (§8). Spec 038 §9 and §13 updated.
- **Breakdown dependencies** missed 005, 007, 022, 034 and 038. Updated.

## 15. Implementation phases

Built on `feat/spec-040-record` off `main`, one branch per phase (`phase/spec-040-record/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Record | `1-record` | §3, §4 except §4.4, §5, §6, §7, §8, XPD056–XPD059, the shared stages, the docs. | All but the base-report tests. | Spec 008, Spec 023 (and `FU-006-0002`), Spec 024 phase 1, Spec 026 phase 2, Spec 038 phase 2 |
| 2. Base reports | `2-base-reports` | §4.4. | The base-report tests. | 1, Spec 036 phase 2, Spec 037 |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
