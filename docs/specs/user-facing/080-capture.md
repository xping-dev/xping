---
spec: "080"
status: in-progress
depends_on: ["001", "002", "005", "008", "020", "021", "022", "023", "024", "081"]
---

# Spec 080: `xping capture`

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-080-xping-capture) (Q3, Q29, Q30). This file says exactly what to build.
> Contract: the command and its exit codes (§3, §9), the capture folder and `summary.json` (§5, new `schema/capture.schema.json`), and how `check` and `record` read capture groups beside `--results`, config `results` and the store (§6). Code: `CaptureCommand` and `CapturePipeline` in `Xping.Cli/Capture`; pure selection and evidence in `Xping.Core/Capture`; group reading in `Xping.Evidence/Capture`.
> Two new exit codes, 126 and 127, used only by `capture`. Four new diagnostics: XPD067 `CaptureNoResults`, XPD068 `CaptureFailed` (warnings), XPD069 `TestsNotReRun`, XPD070 `ResultsFromCaptureOnly` (info). XPD034 and XPD035 widen to the capture folder. No new config key or package. One new producer name, `xping-capture`.

## 1. Summary

`xping capture -- <test command>` runs the team's test command, reads its result files, re-runs only the failed tests in the same job, and writes every attempt as session files. XP005 (Spec 032) reads them to tell flaky from real failures on the same commit and runner (Q3).

It is a **transparent wrapper**. Output, input, environment and working directory pass through. The exit code is the test command's, exactly (Q29). A pass on re-run never turns the step green (Q30). Nothing after the command ran can change the exit code: a broken config, a failed import, a re-run that can't start or a full disk is a warning.

Every hard part is specified elsewhere: re-run commands (081), importers (020–022), assembly (023), environment and run context (008, 024). This spec fixes what only the command can decide:

- the process contract: argv, signals, exit codes (§4.2, §9);
- which tests are re-run, how often and for how long (§4.4, §4.5);
- how re-run results become evidence (§4.6);
- the capture folder layout and `summary.json` (§5);
- how `check` and `record` combine capture groups with `--results`, config `results` and the SDK store (§6). Specs 039 and 043 left that here.

Rules of thumb: **the test command's exit code is the truth.** **Evidence only from result files.** **A capture problem is a warning, never a failure.**

## 2. Conventions

As Spec 038 §2. Also:

| Term | Meaning |
|---|---|
| The command | The argv after `--`. Never joined into a shell line. |
| First run | The one run of the command. Its exit code is `capture`'s. |
| Re-run attempt | One pass over the selected tests: every invocation of Spec 081's plan once. Attempt `k` counts from 1. |
| Capture folder | `<repo root>/.xping/capture/`. The repo root is `git rev-parse --show-toplevel`, else the current directory (Spec 005 §3). |
| Group | One `capture` call's folder inside the capture folder (§5). |
| Written during a run | A file whose last write time is at or after the run's start minus 2 seconds (coarse file system clocks), and that didn't exist with the same size and last write time when the run started. `capture` lists the result paths at `T0` for that, so a previous `capture` call's files written a second earlier don't count. |

## 3. Command

```
xping capture [--results <pattern>…] [--env <leg>] [--provider auto|github|gitlab|azure-devops|none]
              [--max-tests <n>] [--reruns <n>] [--rerun-timeout <seconds>] [--verbose] -- <command> [<arg>…]
```

| Option | Default | Meaning |
|---|---|---|
| `--results` | config `results` | First-run result files (Spec 005 §9, Spec 023 §4.2). |
| `--env` | — | Matrix leg (Spec 024 §7). The sessions carry it, so a fan-in job keeps legs apart (Spec 043 §7.7). |
| `--provider` | `auto` | Spec 008 §8. `capture` needs `None` from the provider: no API call, no token. |
| `--max-tests` | 10 | Most failed tests re-run, 0–1000. 0 means no re-runs. |
| `--reruns` | 2 | Re-run attempts, 0–10. |
| `--rerun-timeout` | the first run's wall time, at least 60 | Seconds for all re-run attempts together, 1–86400. |

- Everything after the first `--` is the command, options included (`-- dotnet test --logger trx`). Capture's options go before it.
- No command after `--`, a token before `--` that isn't a capture option, or a bad option value: exit 64, with the hint ``put the test command after --: xping capture -- dotnet test``.
- No `--format`. `capture` prints a few lines to stderr (§7).
- The three caps are command-line only. Config keys can be added later, additively (Spec 005 §5).

## 4. Pipeline

`CapturePipeline.RunAsync`, in this order.

### 4.1 Before the run

1. **Config.** The head `.xping.yml` from the working tree (Spec 005 §3, §10): `capture` and `results`. An invalid file or a git failure is **not** exit 2 here: one XPD068 with the first error's message, then the command runs and nothing is captured (no import, no group). A config error must not stop the tests (Q29). Spec 005 §15 notes the exception.
2. **Context.** `ProviderDetection.Detect` and `ReadContext` with needs `None` (Spec 008 §6). No context (local, `--provider none`, a container without the CI variables) is fine: sessions get no `run` and a host-only environment (Spec 024 §4.3). Detection errors are XPD068 too, and capture continues without a context.
3. **Start time.** `T0` from the clock, kept for "written during a run".

None of these stops the command from running.

### 4.2 The first run

- **Program lookup.** `capture` resolves `argv[0]` itself, so it can tell 126 from 127 and see batch files. A name with a directory separator is a path from the working directory. Otherwise `PATH`, in order, preceded on Windows by the working directory (as `cmd.exe` and `CreateProcess` search it first); on Windows each directory is tried with the name as given when its extension is in `PATHEXT` (`npm.cmd`, `dotnet.exe`), then with each `PATHEXT` extension appended (`.COM;.EXE;.BAT;.CMD` when unset), as `cmd.exe` does. Not found: exit 127. Found but not a regular file, or not executable on Unix, or the start fails for any other reason: exit 126. The message names the program and the reason.
- **Start.** `ProcessStartInfo` with `ArgumentList` (no shell), `UseShellExecute = false`, no redirection: the child inherits stdin, stdout and stderr, so output reaches the log byte for byte and a terminal keeps its colours. Same working directory and environment. Nothing is added to the environment.
- **Signals (Unix).** From the first child's start until it exits, `capture` handles SIGINT, SIGTERM, SIGHUP and SIGQUIT itself (`PosixSignalRegistration`, `Cancel = true`), so it never dies before a child, nor between re-run invocations, and always exits with the first run's code. A signal after the first run is a cancel (§4.5). SIGTERM, SIGHUP and SIGQUIT are forwarded to the running child, the first run or a re-run invocation (`kill(2)` through P/Invoke), so a CI cancel stops a re-run at once instead of waiting out the budget. SIGINT is forwarded only when `capture` is not in the foreground process group of a controlling terminal (`tcgetpgrp` on `/dev/tty` differs from `getpgrp()`, or there is no `/dev/tty`): in the foreground, Ctrl+C already reached the whole group, child included, and a second SIGINT makes many runners abort hard. Whether stdin is a terminal says nothing about this (`< /dev/null` in a terminal). `capture` then waits for the child. *(measured, GitHub Actions, 2026-12-16, `samples/capture/README.md`)*: a cancel sends SIGINT to the step's process only, 2 s after the cancel. That process is the step's shell unless the step runs `exec xping capture -- …`: without `exec`, `capture` and the child get nothing, the shell ends 14 s later and the runner kills `capture` as an orphan at the end of the job (no cancelled group; a re-run leaves `state: rerunning`). With `exec`, `capture` forwards SIGINT and exits with the command's code. `docs/reference/ci.md` says to run `capture` with `exec`.
- **Signals (Windows).** Ctrl+C and Ctrl+Break go to every process on the console, child included. `capture` sets `Console.CancelKeyPress`'s `e.Cancel = true` over the same span and forwards nothing.
- **Exit.** Waits for the child. The code is mapped once (§9) and never changed after.

A signal that comes while a child is starting reaches it as soon as `capture` tracks it (on Windows the child's tree is killed: the console's Ctrl+C came before it), and no re-run invocation starts after one. A cancel (a forwarded signal, or Ctrl+C) during the first run skips §4.3–§4.6: `capture` writes a group with `state: cancelled` and no sessions (§5.2), and exits with the command's code.

### 4.3 Importing the first run

1. **Files.** `ResultReader.ListAsync` over `ConfigPrecedence.Results` (Spec 005 §9) **without capture groups** (`captureGroups: false`, §6.4): a second `capture` in the same job must read its own result files, not the first call's group. Then only files **written during the first run** are kept. Older files (earlier runs' TRX in `TestResults/`) are dropped silently. With no patterns, the SDK store `SessionStores.Find` gives is read the same way: its session files written during the run, without Spec 022 §7's selection, which the time filter replaces.
2. **Import.** `ImportAsync` with `ImportContext(ProviderStamping.Run(context), ProviderStamping.Environment(context, HostFacts.Current, --env), repoRoot, clock)` (Spec 008 §9). The identity scan runs as in Spec 038 §4.4 when a JUnit or TRX file is listed. Import errors (XPD001–XPD003) are printed and that file is skipped; they never change the exit code.
3. **Nothing read** (no file written during the run, or every file failed): XPD067, naming the patterns or the store. The group is written with `firstRun.files: 0` and no sessions; there is nothing to re-run.
4. **Assembly.** `RunAssembler.Assemble` over the first-run sessions gives `TestRun` R1 (Spec 023), for selection only. The sessions are written to the group unchanged (§5): same `sessionId`, same `producer`, same attempts. So a file read again by `check` (§6.3) is one session (Spec 023 §5.1), and SDK retries stay `sdkRetry` (Spec 032 §5).

### 4.4 Selecting failed tests (`RerunSelection`, pure)

From R1, per environment, the tests that **fail** by Spec 032 §4.1: the last step attempt failed (`failed` or `timeout`); a test with an `Indistinct` attempt fails when any step attempt failed. A test that passed on a framework retry is not selected: the step saw it pass.

- Each failed test gives a `RerunTest` (Spec 081 §3) from its failure attempt's execution, with `Indistinct` set when the identity says so **or** any of its attempts is `Indistinct` or `SharedKey` in R1 (Spec 023 §5.5). Spec 081 skips those (XPD049).
- **Cap**, on runnable tests only. `RerunPlanner.Plan` is pure, so `capture` plans once with every failed test, drops the keys the plan skipped (any `RerunSkipReason`, reported once as XPD049), takes the remaining keys in ordinal order up to `--max-tests`, and plans again with those. The rest are not re-run, reason `testCap`. So tests Spec 081 can't re-run never use up the cap.
- One key in several targets or assemblies is one `RerunTest` (Spec 081 dedupes by key) and several **selected tests** `(key, target, assembly)`: the filter re-runs the method in every target, and §4.6 keeps each target's execution.
- `--max-tests 0`, `--reruns 0`, or no failed test: no re-runs. The group holds the first run only.

### 4.5 Re-running (Spec 081)

Per attempt `k`, while the time budget lasts:

1. **Plan.** `RerunPlanner.Plan` with the command, the selected tests, `ResultsDirectory = <temp>/xping-capture-<captureId>/<k>`, the working directory repo-relative, `DotnetMode` from the nearest `global.json` from the working directory up (`DotnetTestModes.FromGlobalJson`), and `capture.rerunCommand`. The plan is the same for every attempt except the directory. On attempt 1: `Unavailable` gives XPD048 (one per template error for `InvalidTemplate`) and no re-runs; `Skipped` gives XPD049.
2. **Invocations**, in plan order, each started as §4.2 (lookup, no shell, inherited stdout and stderr; stdin is empty, so a re-run never waits for input). Each gets one state:

| State | When | Its keys |
|---|---|---|
| `ran` | It exited, whatever the code (Spec 081 §1: the code means nothing) | Read from results (step 3) |
| `notCmdSafe` | The resolved program is a `.cmd` or `.bat` file and the invocation isn't `CmdSafe` (Spec 081 §5.5). Never started. | Not re-run, reason `notCmdSafe` |
| `notStarted` | Lookup failed (126, 127 cases) | `notStarted` |
| `timedOut` | The budget ran out while it ran: its process tree is killed (`Process.Kill(entireProcessTree: true)`), its results are not read, and no later invocation starts | `timeCap` |
| `cancelled` | A signal or Ctrl+C while it ran, or between invocations (§4.2's handlers stay registered until `capture` exits): it is waited for, its results are not read, and no later invocation starts | `cancelled` |

The files of a `timedOut` or `cancelled` invocation are moved aside like any other in-place invocation's (step 3), without being imported, so a partial re-run file never stays where `results` looks.

3. **Results.** With a `ResultsDirectory`: every regular file under `<dir>/<n>` goes through the importers, as a walk (Spec 023 §4.2.1). Without one (a template with no `{results}`, Spec 081 §7.3): before the attempt's first invocation, the first run's result files (§4.3 step 1) move to `<temp>/xping-capture-<captureId>/first-run/`; after each invocation, the files of the first-run source (patterns or store, §4.3 step 1) written during it are imported and moved aside to `<temp>/…/<k>/<n>/`; after the last invocation of the last attempt (or the last one started), the first run's files move back; a file already at a target path is moved aside first, so the first run's file always ends up there. A move that fails is XPD068 naming the file; the first run's files are moved back even when a later step fails.
4. The temp folder is deleted when `capture` ends, except `first-run/` when a file in it couldn't be moved back: it stays, and the XPD068 names its path, so the only copy of a result file is never deleted. Raw re-run files never land in the repository, so no `results` glob can read them as first-run results.

**Budget.** It starts when attempt 1's first invocation starts. Each invocation runs with the time left as its timeout. An attempt that can't start (the budget is gone) is not run; its keys are `timeCap`.

Attempts never stop early on outcomes: attempt 2 runs even when attempt 1 failed every test. A second failure confirms a real failure; a later pass shows flakiness (Spec 032 §5).

### 4.6 Re-run evidence (`RerunEvidence`, pure)

Per attempt, for each selected test, the execution comes from the **first invocation, in plan order,** whose `Keys` hold the test's key and whose sessions hold a match (Spec 081 §1). Each invocation's sessions are assembled first (Spec 023), so a TRX and a JUnit report of one re-run are one test, not two attempts:

- **Match.** Same `identity.key`, and the same `target` when the selected test has one; the same `identity.assembly` when both have one. When the selected test has no target, the key alone (JunitXml.TestLogger writes none, Spec 020 §17).
- **Several matches of one test** (same key, target and assembly, as a framework or SDK retry inside the re-run writes) are that test's attempts: all are kept, in Spec 023's attempt order.
- **Matches in two targets or assemblies** for one selected test (the first run had no target and the re-run ran two): not re-run, reason `ambiguous`. Never a guess. An absent target or assembly is not a second one: when a report without them and one with them both match, the fuller one is kept.
- **No match** in any invocation that ran: not re-run, reason `noResult` (the filter missed it, or the project rejected the option, Spec 081 §6).

The kept execution is written as:

- `identity` and `target` **from the first run's execution**, so Spec 023 groups the re-run with it as one test (a different `target` or `assembly` would be another test, Spec 023 §5.2);
- `outcome`, `durationMs`, `startedAt`, `timeoutBudget`, `failure` (with its signature, built once at import, Spec 001 §1) **from the re-run**;
- `attempt`: `origin: xpingRerun` (a retry inside a re-run still ran apart from the rest), `number` continuing from the highest number the test has so far (first run, then earlier re-run attempts): 2, 3 after a first run with one execution and two re-runs; 3, 4, 5 for a re-run that retried twice after a first run with two.

Executions of tests that weren't selected (the other cases of a method, a same-name method in another class) are dropped (Spec 081 §1).

### 4.7 The attempt session

One session per re-run attempt and first-run environment that read at least one execution. First-run sessions can carry different environments (an SDK session keeps its own and never sees `--env`, Spec 008 §9), and Spec 023 pairs attempts only within one environment, so each re-run execution goes to the session of the environment its first-run execution had:

| Field | Value |
|---|---|
| `producer` | `{ name: "xping-capture", version: <CLI version> }` |
| `sessionId` | A new random UUID. `capture` is a producer, not an importer (Spec 001 §7 forbids random ids at import only). |
| `startedAt`, `endedAt` | The attempt's first invocation start and last invocation end, from the clock. |
| `state` | `partial` when an invocation was `timedOut` or `cancelled`, or a re-run session it read was `partial`; else `complete`. |
| `run` | The context's (§4.3 step 2). |
| `environment` | The first-run session's environment that the session's executions came from (above). |
| `executions` | §4.6, ordered by key, target, assembly (ordinal, absent first). |

The run order of Spec 023 §5.1 puts it after the first run: its start is later. Exception: JUnit without timestamps has no start, so its sessions sort last (Spec 023 §5.1 step 2) and the assembled numbers put re-runs first. XP005 doesn't depend on that order (re-runs are told apart by `origin`, Spec 032 §5).

### 4.8 Writing the group

0. **Pruning** (below), on every path that writes a group, the cancelled first run included.
1. After §4.3: create the group folder (§5.1), write the first-run sessions and `summary.json` with `state: rerunning`. So a `capture` killed during re-runs still leaves the first run.
2. After each attempt: its session.
3. At the end: `summary.json` again, with `state: complete` or `cancelled`.

Each file is written as `<name>.tmp`, then renamed. A write that fails is one XPD068; the exit code stays the command's.

**Pruning** runs before the group is written (step 0). Only folders whose names match §5.1's pattern are touched, and never a group of this run.

- **CI** (a context): every group that has a `run` not matching this run by §6.2's rules 1–3 is deleted, so a workspace kept between runs never uploads an earlier run's groups (Spec 043 §7.1 uploads the whole folder). Groups of this run are all kept, however many steps wrote them. Groups without a `run` (a containerized step, Spec 008 §15) can't be placed in a run: they are kept, up to the 10 newest.
- **Local** (no context): groups beyond the 10 newest (by folder name) are deleted.

## 5. The capture folder

### 5.1 Layout

```
.xping/capture/
  20261202T101500Z-3f2b9c1e/                          one group per capture call
    summary.json
    session-0638999…-8c1d…-1a2b3c4d.json.gz           first run, one per result file
    session-0638999…-55e0…-1a2b3c4d.json.gz           re-run attempt 1
    session-0638999…-91fa…-1a2b3c4d.json.gz           re-run attempt 2
```

- Group name: `T0` as `yyyyMMdd'T'HHmmss'Z'` (UTC), `-`, the first 8 hex digits of `captureId`. Names sort by time; two calls in one second differ.
- Session files: `SessionFileName.For(session, writtenAt)` (Spec 022), gzip JSON. `summary.json` lists which file is which.
- A group folder is never a store (Spec 022 §8): its parent isn't named `.xping` and it isn't named `sessions`.

### 5.2 `summary.json` (`schema/capture.schema.json`, v1.0)

```json
{
  "schemaVersion": "1.0",
  "captureId": "3f2b9c1e-…",
  "producer": { "name": "xping-capture", "version": "2.0.0" },
  "state": "complete",
  "startedAt": "2026-12-02T10:15:00.120Z",
  "endedAt": "2026-12-02T10:17:41.900Z",
  "run": { "provider": "gitHub", "runId": "12345", "runAttempt": 1 },
  "headCommit": "9fceb02d0ae598e95dc970b74767f19372d61af8",
  "environmentKey": "linux-x64/image:ubuntu24/job:ci.yml:test",
  "command": { "program": "dotnet", "exitCode": 1, "durationMs": 98000 },
  "firstRun": { "files": 3, "sessions": ["session-…json.gz"], "failedTests": 4 },
  "rerun": {
    "runner": "dotnetTestVSTest",
    "selectedTests": 3,
    "attempts": [
      { "number": 1, "sessions": ["session-…json.gz"], "durationMs": 21000,
        "invocations": [ { "scope": "method", "keys": 3, "state": "ran", "exitCode": 1, "durationMs": 21000 } ] }
    ],
    "notReRun": [ { "key": "fqn:Acme.Tests.CartTests.Total", "target": "net10.0", "assembly": "Acme.Tests", "reason": "testCap" } ]
  }
}
```

| Field | Meaning |
|---|---|
| `state` | `rerunning` (written after the first run, §4.8; still there means `capture` was killed), `complete`, `cancelled`. |
| `startedAt`, `endedAt` | `T0`, and the last write. Always both. |
| `run` | `provider`, `runId`, `runAttempt` from the context; absent without one. |
| `headCommit` | `git rev-parse HEAD` at `T0`; absent outside git or on an unborn branch. Local selection reads it (§6.2). |
| `environmentKey` | The first run's context key, after `--env`. |
| `command.program` | `argv[0]`'s file name only. Arguments are not recorded: they can hold secrets (`-p:Token=…`), and the artifact leaves the job. |
| `command.exitCode` | `capture`'s exit code (§9). A signaled child and one that called `exit(128 + n)` look the same through `Process.ExitCode`, so no kind is recorded. A command that never started writes no group. |
| `firstRun` | Files read, session file names, failed tests (§4.4). |
| `rerun` | Absent when no re-run was planned (no failed test, a cap of 0, a cancelled first run). |
| `rerun.runner` | Spec 081's `RerunRunner`, camelCase. |
| `rerun.unavailable` | Spec 081's `RerunUnavailableReason` (camelCase). Absent when something can be re-run: writers never write `null` (`schema/README.md`). |
| `rerun.attempts[].sessions` | The attempt's session files, one per first-run environment that read an execution (§4.7). |
| `rerun.attempts[].invocations[]` | Per invocation: `scope` (`method`, `test`), key count, state (§4.5), exit code when `ran`. No argv (secrets, as above). |
| `rerun.notReRun[]` | Failed tests (`key`, `target`, `assembly`) without a re-run execution in some attempt, with the first reason: `testCap`, `timeCap`, `cancelled`, `notCmdSafe`, `notStarted`, `noResult`, `ambiguous`, `unavailable`, or Spec 081's skip reasons (`indistinct`, `customName`, `tooLong`, `noValue`). |

`check` and `record` read only `schemaVersion`, `captureId`, `startedAt`, `endedAt`, `run`, `headCommit` and the session files (§6). The writer puts `schemaVersion` and `captureId` first. The rest is for people and for `--verbose`. A reader accepts major 1 and ignores unknown fields; a newer major makes the group unreadable (XPD033, §6.4). `capture.schema.json` follows Spec 001 §5's versioning.

## 6. Reading capture groups (`check`, `record`)

### 6.1 Recognizing a group

A directory is a **group** when it holds a `summary.json` whose head is a JSON object with top-level `schemaVersion` and `captureId` (`CaptureSummary.CanRead`, never throws; read as Spec 022 §4.1 reads sessions: `Utf8JsonReader` with `isFinalBlock: false` over the first 4 KiB, depth-1 names only, so a long `notReRun` list doesn't matter; a coverage tool's `Summary.json` has neither). A group's **sessions** are its `session-*.json.gz` files, read with the session importer (Spec 022 §4.2), no store selection. A group with no session file (cancelled, nothing read) is **empty**: never selected, never read.

### 6.2 Selecting groups in the capture folder (`CaptureGroups.Select`)

Used wherever the capture folder itself is read (§6.3), never for a group named directly.

- **CI** (the import context has a `Run`): Spec 022 §7.1's rules on `summary.json`'s `run`: (1) it has one; (2) `provider` and `runId` equal the context's; (3) `runAttempt` absent on both sides or at most the context's. (4) Rule 4 itself, on the selected groups' sessions: an execution of an earlier run attempt is dropped when a session of a later run attempt with the same `environment.key` covers the same `(identity.assembly, target)`. So GitHub matrix legs that share a key keep the attempt-1 evidence of legs "Re-run failed jobs" didn't repeat. Groups not selected: one XPD034 for the capture folder with counts per reason. When none matches (an empty group of this run counts as a match: its capture read nothing) but some have no `run`, the run-less groups go through the local chain below (in a re-run their sessions are dropped first, Spec 082 §5.1), with XPD035, and with one difference: an empty group can anchor the chain, so a containerized step that read nothing this run never brings in an older run's group.
- **Local** (no `Run`): only groups whose `headCommit` is HEAD or an ancestor of it (`git merge-base --is-ancestor`) count; a group from another branch, or one without `headCommit` while HEAD exists, is never current. Among them, Spec 022 §7.2's chain on groups: the newest non-empty group (by `startedAt`) anchors; a group joins when its `endedAt` is at or after `floor − 2 minutes`, moving `floor` to its `startedAt`. Within the chain, an execution of an older group's first-run session is dropped when a newer group's first run has an execution with the same `(identity.key, target)`, unless their assemblies, or their `environment.key`s, are both present and differ: those are two tests (Spec 023 §5.2). An absent assembly matches any (JUnit outside .NET has none, and Spec 022's absent-assembly rule would keep both), and that older group's re-run executions of the same tests go with it. So `capture` of unit tests then of integration tests reads both; running the same project twice reads the newer. Changes since are Spec 039 §6's (XPD054).

### 6.3 Where groups come from

| Input | Read |
|---|---|
| No `--results`, CI | The capture folder's selected groups. **When any is selected, config `results` and the store are not read:** `capture` already read them for this run, and reading them again would add files written outside the captured run (another step, an old file). When none is selected: config `results`, else the store, as before (Spec 023 §4.1). |
| No `--results`, `check --local` | Config `results` is never read locally (Spec 039 §4.4). The chained groups §6.2 selects locally, unless the store's latest run (Spec 022 §7.2) holds a session that started after the anchor's `endedAt`: then that run. One, never both. Store sessions that started within a selected group's `startedAt`–`endedAt` don't count and are not read: the capture wrote them, and they chain with a `dotnet test` started moments after it. |
| No `--results`, no run, not `--local` (`check --provider none`) | Config `results` when there are any, as before; else as `check --local`. |
| `--results` naming a group | That group, whole, without selection; only Spec 082 §5's attempt check applies, as to every session file. |
| `--results` naming a capture folder (a directory named `capture` whose parent is named `.xping`) | §6.2's selection. |
| A walk (Spec 023 §4.2.1) meeting a group | That group, whole; it is not entered as files. |
| A walk meeting `.xping/capture/` | §6.2's selection (replacing Spec 023's "`capture/` is skipped"). |
| `--results` naming `.xping` | Its `sessions/` through store selection and its `capture/` through §6.2, both (Spec 022 §8). Store sessions that started within a selected group's `startedAt`–`endedAt` are dropped: the group already holds the first run's (same ids, §4.3 step 4), and SDK sessions the re-runs wrote would read as a second `initial` run (Spec 032's `jobRerun`). |
| A glob matching files inside a group | Those files, as files (Spec 023 §4.2). `summary.json` is then an unrecognized file (XPD037). Pass the folder instead. |

When groups replace config `results` or the store, one XPD070 (info) names what was not read (the patterns, or the store), so a test step run outside `capture` doesn't vanish without a trace. `--results` alone decides when given; nothing is added to it. That is what `init` does: its fan-in jobs pass the downloaded folder (Spec 043 §7.1), whose subfolders are groups.

Reading a group and the result files it was built from in one call (`--results` with both) is safe: the first-run sessions keep their importer's `sessionId`, so each is read once (Spec 023 §5.1) when the context is the same. In another job the file gets that job's key and is another environment; don't pass both there.

### 6.4 Reader API (`Xping.Evidence`)

- `ResultReader.ListAsync` takes the context's `RunContext?` (it needs it for §6.2 before deciding whether config `results` is read) and `captureGroups` (default `true`; `capture` passes `false`, §4.3). `ResultListing` gains `Groups` (`CaptureSelection`s: each named or walked group, then each capture folder's selection, with its groups in path order) and `NewerOfGroupsAndStore` (locally, §6.3's one-or-the-other rule). The reader takes a `GitRunner` for §6.2's HEAD check. Local mode lists the chained groups §6.2 selects and the store; `ImportAsync` applies §6.3's rule after store selection.
- `ImportAsync` reads each group's sessions after the listed files, in group order, then the store. They are stamped as any session file (Spec 008 §9: their own environment wins, the context's `run` fills in).
- An unreadable `summary.json` or a newer major: the group is skipped with XPD033, which now names a store or a capture group. An unreadable session file in a group: XPD033, the rest of the group is read, and the file is `failed` in `inputs.results[]`. `backfill` skips the run, as for any file it can't read (Spec 052). Not errors, as for a store: `capture` wrote them, and one damaged file must not fail the check.
- `inputs.results[]` (Spec 007) lists each group's session files, as files.

## 7. Output

The command's own output passes through untouched. `capture` writes to stderr only, after the first run, each line prefixed `xping capture: `:

```
xping capture: 4 tests failed; re-running 3 (--max-tests 10), up to 2 times
xping capture: attempt 1: 1 passed, 2 failed (21 s)
xping capture: attempt 2: 1 passed, 2 failed (19 s)
xping capture: wrote .xping/capture/20261202T101500Z-3f2b9c1e (5 sessions)
xping capture: exit code 1, the test command's; a pass on re-run never changes it
```

Diagnostics follow, one per line, as every command prints them. Re-run output passes through too, between those lines: hiding it would hide why a re-run failed, and writing it to a file would put test output, possibly secrets, into the artifact. `--verbose` adds each invocation's argv (redacted, as every verbose line, Spec 008 §7) and timings.

## 8. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| **XPD067** | `CaptureNoResults` | warning | The first run wrote no result file `capture` could read (§4.3). Names the patterns or the store, and says the command must write TRX, JUnit or SDK sessions where `results` looks. |
| **XPD068** | `CaptureFailed` | warning | Something `capture` does around the run failed: config or git (§4.1), context, moving result files, writing the group, an unexpected exception after the run. Names the step and the reason; says the exit code is the test command's. |
| **XPD069** | `TestsNotReRun` | info | Once per `capture`: selected tests without a re-run, counts by reason (§5.2 `notReRun`) and the first five keys. Spec 081's own skips stay XPD049. |
| **XPD070** | `ResultsFromCaptureOnly` | info | In CI with no `--results`, this run's capture groups were read and config `results` or the store was not (§6.3). Names them; says to wrap every test step in `capture` or pass `--results`. |
| XPD034, XPD035 | existing | warning | Now also for the capture folder (§6.2). Their messages name "the capture folder" instead of "the store". |
| XPD033 | existing | warning | Now also an unreadable group summary or group session (§6.4). |
| XPD048, XPD049 | Spec 081 | warning, info | §4.5 step 1. |

Diagnostics of the first-run import (XPD001–XPD005, XPD036–XPD041) are printed with their own severity. In `capture`, no diagnostic changes the exit code.

## 9. Exit codes

`capture` is the documented exception in `exit-codes.md`: it exits with the test command's code (Q29).

| Situation | Exit |
|---|---|
| The command ran and exited with `n` | `n`, exactly (`dotnet test` 1, `pytest` 5 "no tests collected", 0). Never mapped. |
| The command was killed by signal `n` (Unix) | 128 + `n` (Ctrl+C 130, SIGTERM 143, SIGKILL 137). .NET's `Process.ExitCode` reports a signaled child this way *(expected)*. |
| Bad `capture` arguments | 64 (`UsageError`) |
| The program was not found | **127** (`CommandNotFound`, new) |
| The program was found but couldn't be started | **126** (`CommandNotExecutable`, new) |
| Anything after the command started fails | The command's code, with XPD068 |
| `capture` itself fails before starting the command, unexpectedly | 70 (`InternalError`). Config, git and context failures are not this: they are XPD068 and the command still runs (§4.1). |

126 and 127 follow `env`, `timeout`, `nice` and POSIX shells. They are used only by `capture`; `ExitCodes.cs` says so, and the sync test covers them. A test command that itself exits 126, 127, 64 or 70 passes through as is: the codes say "capture or the command", which is what a wrapper can promise.

## 10. Decisions

| Question | Decision |
|---|---|
| One session per capture attempt (breakdown) | The first run keeps one session per result file, as imported (§4.3 step 4). Each re-run attempt is one session (§4.7). Copying the importer's sessions keeps their ids (read once when a file is read twice), their producer (Spec 023 §5.4's specificity, Spec 032's `sdkRetry`) and needs no merge of several files into one. Spec 001 and the breakdown updated. |
| `summary.json` location (Q29: `.xping/capture/summary.json`) | One per group (§5.1). A job can run `capture` twice (unit and integration tests); one file would keep only the last. |
| How config `results` and the capture folder combine | §6.3: in CI, selected groups replace config `results` and the store; `--results` always replaces everything. Locally, group or store, the newer. |
| Re-run raw files | In the system temp folder, deleted at the end (§4.5). In the repo, a `**/*.trx` glob would read them as first-run results. |
| Stale first-run files | Only files written during the first run (§2) are imported. An earlier run's TRX in `TestResults/` is not this run. |
| Which tests | Spec 032 §4.1's "fails" on the first run. Indistinct ones go to Spec 081, which skips them visibly. Cap by key order. |
| Caps | 10 tests, 2 attempts, the first run's wall time (at least 60 s) for all re-runs: re-runs at most double the step. Measured in phase 3 and kept (below). |
| Early stop | None: both attempts run (§4.5). |
| Identity of a re-run execution | The first run's identity and target (§4.6). A re-run read from TRX when the first run was JUnit would otherwise be another test. |
| Config errors | XPD068, the command still runs, nothing is captured (§4.1). Q29 allows no exit 2. |
| Cancel | Wait for the child, keep its code, write what is done (§4.2, §4.5). |
| Command arguments in `summary.json` | Not recorded: they may hold secrets and the artifact leaves the job (§5.2). |
| Re-run output | Passed through (§7). |
| Ctrl+C forwarding | Not in a terminal, where the process group already delivers it (§4.2). |
- **Caps, measured** (phase 3, 2026-12-17; macOS arm64, .NET SDK 10.0.404, xUnit v3 on MTP, `capture -- dotnet test --project … --report-xunit-junit`; times from `summary.json`). An attempt costs a fixed start-up plus the selected tests' own time, not the size of the suite: Spec 081 batches every selected test into one filter, and the build is skipped.

  | Project | First run | Re-run | Attempt 1 | Attempt 2 | Re-runs add |
  |---|---|---|---|---|---|
  | `samples/rerun/xunit-v3` (4 tests, 3 fail) | 1.9 s | 3 tests | 1.1 s | 1.0 s | 2.1 s |
  | Same, plus 10 failing tests of 200 ms and 300 passing of 20 ms (two runs) | 9.5–9.9 s | 10 of 13 (3 `testCap`) | 2.4–2.5 s | 2.4–2.5 s | 4.9–5.0 s |

  Each attempt is two invocations (Spec 081 §6): `--filter`, which xUnit v3 rejects (exit 5) in about 0.3 s, then `--filter-method` (0.7 s for 3 trivial tests; 2.15 s for 10 tests of 200 ms). So two attempts add about 2 × (1 s + the selected tests' time): half the first run on a 10-second suite, less on a real one. The 60 s floor is never reached here; it bounds slow or hanging tests, where a re-run costs what the test does. The defaults stay: 10 tests cover a usual failing PR, the second attempt costs as little as the first, and the time cap keeps the worst case at double the step.
- **Demoted theory cases share one key** (settled before phase 2). Spec 002 §7 step 3 gives every case of a demoted method the method key without `identity.indistinct`, so §4.4 would re-run it and §4.6 would read its cases' executions as one test's attempts: one case that fails beside two that pass reads as flaky, or the failure is missed. It happened without `capture` too (`check` on a truncated-name theory). Fixed in run assembly: one session with several executions of a test in one slot sets `SharedKey` on its attempts (Spec 023 §5.5); XP005 and §4.4 treat it as `Indistinct`. History keeps one method-level run: failed when any case failed, never flaky (Spec 006 §5.2). Cost: demoted theories get no re-run evidence. Not `Indistinct` itself: Spec 006's projection drops those.

## 11. Fixtures

| Path | Content |
|---|---|
| `samples/capture/fake-runner/` | A small console app, `FakeRunner`, built by `Xping.Cli.IntegrationTests` (a project reference that doesn't reference the assembly) and listed in `Xping.slnx`, so a solution build gives it the tests' configuration. Reads a scenario file: tests with an outcome per run number (a counter file next to it, no sleeps), `--only <fqn>` to run one, `--results <dir>`, `--exit <n>`, `--kill-self <signal>` (Unix). Writes JUnit (Spec 020's generic shape) with timestamps. |
| `samples/capture/scenarios/*.json` | `fail-first-run-only`, `fail-always`, `exit-5`, `no-results`, `twelve-failures`, `sigterm`. |
| `samples/capture/groups/` | Hand-built groups for the reader tests: complete, `rerunning`, cancelled (empty), a coverage `Summary.json` (not a group), a newer major, other runs and attempts for §6.2. |

Integration tests run the fake runner through a template, `capture.rerunCommand: "dotnet <FakeRunner.dll> --only {fqn} --results {results}"`, in a temporary repo: the `dotnet` builder can't rewrite an argv that isn't `dotnet test`, and the template path is the one every non-.NET team uses.

## 12. Tests

`Xping.Core.Tests/Capture` (pure):

- `TestsThatFailedLastAreSelected` / `SkippedTestsDontUseUpTheCap` / `RetriesInsideAReRunAreKeptInOrder` / `AFrameworkRescueIsNotSelected` / `TimeoutsAreSelected` / `IndistinctTestsGoToThePlanFlagged` / `TheCapTakesKeysInOrdinalOrder` / `OneKeyInTwoTargetsIsOneRerunTestAndTwoSelections`
- `TheFirstInvocationThatRanATestWins` / `ATestOutsideTheInvocationsKeysIsDropped` / `UnselectedCasesAreDropped` / `KeyAloneMatchesWhenTheFirstRunHadNoTarget` / `TwoMatchesAreAmbiguous` / `NoMatchIsNoResult`
- `ReRunExecutionsKeepTheFirstRunsIdentityAndTarget` / `AttemptNumbersFollowTheFirstRunsHighest` / `ASessionIsPartialWhenAnInvocationWasCut` / `ReRunsFollowTheirFirstRunsEnvironment`

`Xping.Evidence.Tests/Capture`:

- `AGroupIsRecognizedByItsSummary` / `ALongSummaryIsStillAGroup` / `ACoverageSummaryIsNotAGroup` / `AnEmptyGroupIsNeverSelected` / `ANewerMajorSkipsTheGroupWithXPD033`
- `CiSelectsThisRunsGroups` / `ALaterAttemptReplacesOnlyTheProjectsItReRan` / `ALocalGroupFromAnotherBranchIsNotRead` / `LocallyChainedGroupsAreReadTogether` / `OneNameInTwoProjectsIsTwoTests` / `AnEmptyRunlessGroupAnchorsTheFallback` / `StoreSessionsInsideAGroupsSpanAreDropped` / `ReplacingConfigResultsIsXPD070` / `NamingXpingReadsTheStoreAndTheGroups` / `GroupsWithoutARunAreTheFallback` / `OtherRunsAreXPD034`
- `SelectedGroupsReplaceConfigResultsAndTheStore` / `WithoutAGroupConfigResultsAreRead` / `ResultsOptionReplacesEverything` / `ANamedGroupIsReadWhole` / `AWalkReadsGroupsNotTheirFiles` / `AWalkOfXpingSelectsCaptureGroups`
- `LocallyTheNewerOfGroupAndStoreIsRead` / `ARunRightAfterACaptureIsNewerThanIt` / `AFileAndItsGroupAreReadOnce`

`Xping.Cli.Tests/Capture` (a fake process starter and a fake clock; no real processes):

- `NoCommandIsAUsageError` / `CaptureOptionsAfterTheSeparatorGoToTheCommand` / `BadCapValuesAreUsageErrors`
- `AnInvalidConfigWarnsAndStillRunsTheCommand` / `NoResultsIsXPD067`
- `OnlyFilesWrittenDuringTheRunAreRead` / `TheTimeBudgetKillsTheRunningInvocation` / `NoInvocationStartsAfterTheBudget` / `ANonCmdSafeBatchFileIsNeverStarted` / `AnInPlaceTemplateRestoresTheFirstRunsFiles` / `RestoringHappensWhenAReRunFails` / `AFailedRestoreKeepsTheTempCopy`
- `ARerunPhaseFailureKeepsTheExitCode` / `ACancelDuringReRunsKeepsTheExitCode` / `TheGroupIsWrittenBeforeReRuns` / `OtherRunsGroupsArePrunedInCi` / `ThisRunsGroupsAreNeverPruned` / `RunlessGroupsAreNotPrunedInCi` / `LocallyTenGroupsAreKept`
- `PathExtIsTriedOnWindows` / `ANameWithAnExtensionIsFoundAsGiven` / `ASignalBetweenInvocationsKeepsTheExitCode` / `ACutInvocationsFilesAreMovedAside` / `ASecondCaptureReadsItsOwnFiles` / `SignalsReachReRunChildren` / `TheWorkingDirectoryIsSearchedFirstOnWindows` / `CaptureOutlivesCtrlC` / `SigintIsNotForwardedInTheForeground` (Unix) / `AFileWithoutTheExecuteBitIs126` (Unix)

`Xping.Cli.IntegrationTests/Capture` (real processes; CI variables removed from the child's environment, as Spec 081 §13):

- `AFirstRunOnlyFailureGivesTwoAttemptSessions`: `fail-first-run-only`; the group has the first-run session and one session per attempt that passed; the exit code equals the first run's (breakdown acceptance).
- `AnAlwaysFailingTestGivesThreeFailuresWithOneSignature` (breakdown acceptance).
- `AnUnknownRunnerRunsOnceWithXPD048`: no template, `FakeRunner` directly; one run, XPD048, the original exit code.
- `CapsAreRespected`: `twelve-failures` with `--max-tests 10`: ten re-run, two `testCap` in `summary.json`, XPD069.
- `OutputPassesThroughUnchanged`: the child's stdout bytes equal the runner's alone.
- `ExitCodesPassThrough` (theory): `exit-5` → 5; a missing program → 127; a non-executable file → 126 (Unix); `sigterm` → 143 (Unix); `capture` without `--` → 64.
- `CheckReadsTheCaptureGroup`: `capture`, then `check --local` in the same repo reads the group (XP005 `orderDependent` on `fail-first-run-only`).

`Xping.Cli.Tests`: the exit-code sync test lists 126 and 127; the diagnostics sync test XPD067–XPD070.

## 13. Risks

- **Extra CI time** (breakdown). Bounded by the three caps; measured in phase 3 on the .NET sample: two attempts add about 2 × (1 s + the selected tests' time), and the defaults stay (§10).
- **Side effects of re-runs** (shared databases, files). A re-run is the same test the team already runs; it runs alone, after the others, so it may see state they left. That is the "order-dependent" evidence (Spec 032 §8), not noise.
- **Read as a retry tool** (breakdown). The exit-code rule (§9), the closing line of §7 and the docs say "evidence only".
- **Re-run format differs from the first run's.** Spec 081's VSTest builder writes TRX; a first run read from JUnit signs the same failure differently (Spec 021 §17). XP005's verdict doesn't depend on it, but its message loses "the same way". Spec 081 could match the first run's format from the argv later.
- **SDK sessions written during re-runs** land in the store. `check --local` prefers the group (§6.3), whose end is later. A plain `check --local` after a later SDK-only run reads the store, as it should.
- **An in-place template and a killed `capture`.** The first run's files sit in the temp folder until restored (§4.5). Use `{results}` to avoid moving files.
- **Two `capture` calls at once in one workspace** may read each other's result files (written during both runs). Rare in CI; locally, run them one after the other.
- **Containers without CI variables** write groups without `run`; CI selection falls back to the newest such group (XPD035). Passing the variables into the container, or `--env`, fixes the key (Spec 008 §15).
- **Signal forwarding** (§4.2) is documented behaviour, not yet captured on each provider. Phase 2 checks a cancelled GitHub run.

## 14. Conflicts found while writing this spec

- **Breakdown and Spec 001: "one session per capture attempt".** The first run keeps its importer's sessions (§10). Spec 001 §1, §3.1 (`xping-capture` producer), §7 and the breakdown's Spec 001 decision updated; Spec 023 §1 too.
- **Q29's `.xping/capture/summary.json`** is per group (§5.1). Breakdown updated.
- **Spec 005 §10, §15:** an invalid head file is exit 2 for every command that reads config. Not for `capture` (§4.1). Spec 005 updated.
- **Spec 023 §4.1, §4.2.1:** capture groups were "not a source" and `capture/` was skipped in walks. Now §6.3. Spec 023 updated. `ResultReader.ListAsync` takes the run context (§6.4); Specs 038 and 040 call it with theirs.
- **Spec 022 §7, §8:** "Spec 039 decides between the newest group and the store". Settled here (§6.3), Spec 039's rule confirmed with one addition: an empty group is never "newest". Specs 022 and 039 updated, Spec 039's `TODO(spec)` removed.
- **Spec 043 §7.1:** `<sessions>` was a glob (`$RUNNER_TEMP/xping-sessions/**`, `.xping/capture/**`), which reads `summary.json` as an unrecognized file. Now the folder itself: `$RUNNER_TEMP/xping-sessions`, `$(Agent.TempDirectory)/xping-sessions`, `.xping/capture`. Spec 043's `TODO(spec)` removed.
- **Spec 044 §15:** waited for this spec to settle `.xping/capture/` as a local source. Settled; Spec 044 updated.
- **Breakdown dependencies** listed 001, 002, 005, 020–023, 081. Also 008 (context, signals of the provider) and 024 (environment). Updated.

## 15. Code changes

| Where | Change |
|---|---|
| `Xping.Core/ExitCodes.cs`, `docs/reference/exit-codes.md` | `CommandNotExecutable = 126`, `CommandNotFound = 127`, both "`capture` only"; the page gets a "`capture`" section: the command's code passes through. |
| `Xping.Core/Capture/` (new) | `RerunSelection` (§4.4; `CaptureSelection` is §6.4's group selection), `RerunEvidence` (§4.6), `CaptureAttemptSession` (§4.7). Pure. |
| `Xping.Evidence/Capture/` (new) | `CaptureSummary` model, reader and writer (§5.2), `CaptureGroups` (§6.1, §6.2). |
| `Xping.Evidence/Results/ResultReader.cs` | §6.3, §6.4. |
| `Xping.Cli/Capture/` (new) | `CaptureCommand`, `CapturePipeline`, `ProgramLookup`, `ChildProcess` (start, wait, kill tree, signal forwarding through `PosixSignalRegistration` and `kill(2)`), `ResultFileMover`. |
| `Xping.Cli/XpingApp.cs` | Registers `capture`. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD067–XPD070; XPD033–XPD035 wording. |
| `schema/capture.schema.json` (new), `schema/session.schema.json` | §5.2; `xping-capture` in `producer.name`'s description. |
| `samples/capture/`, `samples/README.md` | §11. |
| `docs/reference/ci.md` | Wrapping the test step, `--env` in matrix jobs, reading the group in fan-in jobs. |

### Out of scope

- CI-level re-runs (Spec 082).
- Letting proven-flaky tests pass (Q30). Permanently.
- Re-run builders for runners other than .NET (Specs 072–074 through Spec 081).
- Config keys for the caps.
- `check` using `summary.json`'s exit code (a non-zero exit with no failing test: a build or crash). Additive later.

## 16. Implementation phases

Built on `feat/spec-080-capture` off `main`, one branch per phase (`phase/spec-080-capture/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Groups | `1-groups` | §5, §6, §8's reader codes; `capture.schema.json`; `samples/capture/groups/`. `check` and `record` read groups. | `Xping.Evidence.Tests/Capture` | — (Specs 022, 023 [in `main`]) |
| 2. Command | `2-command` | §3, §4, §7, §9; `Xping.Core/Capture`; the fake runner; exit codes 126, 127; XPD067–XPD070. Checks signal forwarding on a cancelled GitHub run and records it in `samples/capture/README.md`. | `Xping.Core.Tests/Capture`, `Xping.Cli.Tests/Capture`, `Xping.Cli.IntegrationTests/Capture` | 1 (Spec 081 phase 1; Spec 008) |
| 3. .NET end to end | `3-dotnet` | `capture -- dotnet test` on Spec 081's `samples/rerun/xunit-v3`; measures the time the caps add and adjusts the defaults (§10) in the same PR. | `ADotnetTestFailureIsReRunByMethod` | 2 (Spec 081 phase 2) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
