---
spec: "041"
status: done
depends_on: ["005", "006", "008", "026", "038", "040", "084"]
---

# Spec 041: `xping compact`

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-041-xping-compact) (pre-spec §5, §11 technical risk 7; Q7, Q14, Q15). This file says exactly what to build.
> Contract: who may compact (§5), the `compact` pipeline (§4), its exit codes (§6), and where and how often it runs (§7). Code: `CompactCommand` and `CompactPipeline` in `Xping.Cli/Compact`; Spec 040's write gate and refusals move to `Xping.Cli/Pipeline` so both commands share them (§8).
> One new diagnostic: XPD061 `HistoryNotVerified` (error). XPD056 is renamed `HistoryWriteRefused` and covers `compact` too. No new config key or package. No new exit code of its own: a failed verification exits with Spec 084's code. One option added (`--provider`); the stub's `--dry-run` gets a defined meaning (§3).

## 1. Summary

`xping compact` is the only command that writes `stats/`. It runs once a day in a scheduled job on the default branch. It verifies the history, folds runs past the settle time into the stats, applies FQN → fingerprint aliases, deletes run files past retention, and commits all of it as one compaction through Spec 026's git store.

Every part is specified elsewhere: provider context (008), config (005), the fold, aliases, retention and the plan (006 §7, §8, §10), the store and its compaction commit (026 §6.5), verification (084), and the write gate and refusal messages (040). This spec wires them and fixes what only the command can decide:

- that verification runs inside `compact`, on the same commit it compacts (§4.5);
- the order of the stages (§4);
- which failures are exit 2, which are only a warning, and what a lost race means (§6);
- where and how often `compact` runs (§7).

Rules of thumb, as Spec 040: **refuse loudly, fail softly.** A setup that can never write is exit 2. A failed push is a warning: the next day's run retries, and `check` reads pending runs anyway (Spec 006 §9). And: **never bake unverified data into stats.** A history that fails verification is not compacted.

## 2. Conventions

As Spec 038 §2. "The context" is Spec 008's `ProviderContext`; "the store" is Spec 026's `GitHistoryStore` opened for writing; "the plan" is Spec 006's `CompactionPlan`.

## 3. Command

```
xping compact [--history-ref <branch>] [--retain-days <n>] [--provider auto|github|gitlab|azure-devops|none]
              [--dry-run] [--verbose]
```

Every option but `--dry-run` is owned by another spec: `--history-ref` (005 §9), `--retain-days` (005 §9), `--provider` (008 §8). Parse errors are exit 64 (a bad `--history-ref` or `--retain-days`).

- `--dry-run`: run every stage, print what the commit would do (§4.8), commit nothing. It needs the same context and credential as a real run (§5). It is for checking a lower `--retain-days` before setting it.
- No `--format`, as `record` (Spec 040 §3). A few lines on stdout, diagnostics on stderr.
- No `--no-verify`. Verification is the guard against baking tampered data into stats (Q7 part C). A team that must compact a history that fails it repairs the history first (§13).
- No `--window`. `history.window` comes from the config only (Spec 005 §9 gives it no option).

## 4. Pipeline

One `CompactPipeline.RunAsync` call, in this order. The first stage that ends in a stopping error stops it (§6). The verbose log gets one line per stage with its time, through Spec 038's `StageClock`, under Spec 007's stage names: `provider` (§4.1), `git` (§4.3), and `history` for §4.4–§4.7 together (`StageClock` knows no other names). There is no time budget: `compact` is a scheduled job, not on a PR's path. One `now` is read from the `TimeProvider` when the run starts and used for verification, the plan and §4.8's cutoff.

### 4.1 Provider

As Spec 040 §4.1, through the shared `ProviderStage`, with one lookup: `ContextNeeds.DefaultBranch`. `compact` needs no job times. XPD019 → exit 2. No context → XPD056, exit 2 (§5).

### 4.2 Gate

`WriteGate.Check(context, providerNone, "compact")` (§8): `context.Capabilities.HistoryWrite` must be available. Otherwise XPD056 with the reason (§5), exit 2. Nothing else runs: no config read, no fetch.

### 4.3 Config and ref

As Spec 040 §4.3: repo root (`git rev-parse --show-toplevel`, XPD017), `.xping.yml` at `HEAD` through `GitChangeSource.ReadFile` as `ConfigSides.Single` (XPD009, XPD003, XPD011), `history.ref` from `--history-ref` or the config, then `HistoryRefGuard.Check` (XPD043, exit 2).

`compact` reads only the `history` section (Spec 005 §10):

| `HistoryOptions` | From |
|---|---|
| `Producer` | This CLI's name and version |
| `Window` | `history.window` |
| `RetainDays` | `ConfigPrecedence.RetainDays(--retain-days, history)` |
| `FailureMessages` | `history.failureMessages` (unused by the fold; passed for completeness) |

The job checks out the default branch, so `HEAD` is its tip. A shallow checkout (depth 1) is enough.

### 4.4 Open

1. `HistoryStores.OpenForWrite(provider, historyRef, repoRoot)` (Spec 026 §7). No history remote → XPD056 with the reason, exit 2. Any other refusal here is a bug (exit 70), as Spec 040 §4.6.
2. `OpenAsync` → the **snapshot**. `null` (no ref) → stdout ``No history on `<ref>` yet; nothing to compact.``, exit 0. Nothing else runs.
3. One `ReadManyAsync(["meta.json", "stats/state.json"])`, then `HistoryJson.ReadMeta` and `ReadState`, as Spec 040 §4.6:
   - `NewerMajor` in either → XPD014 and XPD056 (``History on `<ref>` was written by a newer Xping; upgrade to compact.``), exit 2.
   - `meta.json` missing → XPD056 (``Branch `<ref>` exists and isn't Xping history (no meta.json); compact never writes into it.``), exit 2. When the tip has `runs/` or `stats/`, the message adds ``If meta.json was deleted, `xping history verify` reports it and `xping history repair` restores it.`` (Spec 084 §4.2). The store would refuse the commit anyway (`NotHistory`, Spec 026 §3.2); checking here refuses before the full fetch.
   - `meta.json` invalid → left to verification (§4.5), which fails on it: exit 4 with XPD061, as any other tampering. `history repair` rolls back a later change to it; one the root commit wrote can only be reset (Spec 084 §12).
   - `state.json` missing → fine: nothing compacted yet.
   - `state.json` invalid → left to verification (§4.5), which fails on it.

This check runs before verification so that a newer history gets "upgrade Xping", not a list of format mismatches. The stored `prunedBefore` read here is the one §4.8's dropped-run lines name.

### 4.5 Verify

`IHistoryVerifier.VerifyAsync(store, snapshot, now, ct)` (§8), with `now` from the pipeline's `TimeProvider`:

1. `FetchFullAsync` on the store (Spec 026 §5.6): every commit and blob of the ref, into a fresh bare repo, with the writer credential.
2. Spec 084's checks (append-only, stats match runs, format) over the history **up to the snapshot's commit** (`snapshot.Version`), not the clone's tip.
3. Every diagnostic of the report goes to stderr. A failed report → XPD061 (§10) and Spec 084's mismatch exit code. Nothing is written.

The ref gone at step 1 (`null`), after §4.4 saw it, is a deletion during the run, not "no history": XPD061 (``History on `<ref>` was deleted while compact ran.``) and Spec 084's code.

The full fetch has its own 30 min timeout (Spec 026 §9, changed by this spec), not the 120 s of other fetches: a year of history is up to a few GB (Spec 006 §12). A `HistoryStoreException` in the full fetch (any failure, timeouts included) is XPD061 (``History on `<ref>` couldn't be verified: <reason>; compact writes nothing.``), **exit 2**, not a transient warning. The full fetch grows with the history; once it can't finish, it fails the same way every day, and a green job would hide that compaction stopped.

A file of a **newer major** (a run file or shard written by a newer Xping under a current `meta.json`) is not tampering. The verifier reports it apart (`HistoryVerification.NewerMajor`, §8); `compact` gives XPD014 and §4.4's "upgrade to compact" XPD056, exit 2, not XPD061.

**Every invalid file fails verification**, as Spec 084's format check: a run file, a shard, `state.json`. Writers validate before writing (Spec 006 §9.3), so an invalid file on the branch was written by something else. Readers skip it (Spec 006 §9.3), but `compact` doesn't fold around it: the team repairs it (§13).

Why up to the snapshot: records land while verification runs (it fetches and replays the whole ref, Spec 084). The plan (§4.6) folds only what the snapshot holds, so that is exactly what must be verified. Commits after the snapshot are verified by the next run, before they are folded. The snapshot's commit must be an ancestor of (or equal to) the clone's tip; if it isn't, the ref was rewritten, which Spec 084 reports as a mismatch.

Verification runs on every `compact`, even when the plan will be empty. It is also the scheduled detection of tampering (Q7 part C): a team learns of it the next morning, not on the next day with runs to fold.

### 4.6 Plan

`HistoryCompaction.PlanAsync(snapshot, options, now, ct)` (Spec 006 §7.6), with `now` from the clock.

Verification (§4.5) has already failed on every case below; they are the guard if it doesn't, so a bug there can't fold over damage.

- `Refused` → the plan's diagnostics (XPD013 or XPD014 naming the file) and XPD056, exit 2. `DamagedHistory`: ``History on `<ref>` is damaged (<the plan's reason: an invalid file, or shards without state.json>); compact writes nothing into it.`` `NewerMajor` (a shard of a newer major): the "upgrade to compact" message of §4.4.
- The plan's other diagnostics (invalid run files, XPD013, Spec 006 §7.6 step 3) go to stderr as warnings. Those files are never folded or deleted.
- `IsEmpty` no longer ends the run: the badge stage (§4.6.1) runs first. Only an empty plan **and** an unchanged badge print ``Nothing to compact.`` and exit 0, with no commit (Spec 087 §6.2).
- A `HistoryStoreException` from the plan's blob reads (the snapshot is blobless, so shards and pending runs are fetched here) is mapped as the snapshot fetch: §6.3's XPD059, exit 0. These reads are small (Spec 006 §12: ~70 MB at most).
- `Changes()` throws `HistoryWriteException` (a shard or `state.json` over 64 MiB, Spec 006 §9.3) → XPD056 (``Compaction not written: <path> would be over 64 MiB.``), exit 2.

The plan folds the eligible runs (6 h settle time from the job start, Spec 006 §7.6 step 2), applies the aliases first seen in them (Spec 006 §8.2, the FQN → fingerprint merge of Spec 002 §8), deletes folded runs older than `retainDays` (Spec 006 §10) and drops pending runs started before `prunedBefore` (Spec 006 §7.6 step 1). `compact` adds no rule of its own.

### 4.6.1 Badge

Spec 087 §6.2's badge stage, after the plan and before the commit, also when the plan is empty:

- `BadgeStage` on the compaction's snapshot, with no pending change file. The counts don't depend on the plan: folding keeps the lifetime total and touches no change in the window (Spec 087 §3.3).
- The changed badge files go into `changes` as writes (Spec 087 §6.3).
- With an empty plan and a changed badge, the commit holds only the badge files (Spec 087 §6.2).
- A failure is XPD105 (warning, Spec 087 §6.4), and the compaction is still written. Skipped when `badge.mode` is `off` (Spec 087 §7).

### 4.7 Commit

With `--dry-run`: skip to §4.8.

`CommitCompactionAsync(snapshot, changes, ct)` (Spec 026 §6.5): one commit, `xping compact [skip ci]`, pushed with up to 10 tries.

- `Committed` → §4.8.
- `Conflict` → stdout ``Another compaction landed first; nothing written.``, exit 0. The other one folded the same runs. Nothing is written, the badge included (Spec 087 §6.2).

A `record` that lands between the snapshot and the push is kept: the store rebuilds the commit on the new tip, and the run stays pending (Spec 026 §6.5 step 4). A `HistoryStoreException` is mapped by §6.

### 4.8 Output

Stdout, after a commit (or for a dry run, the same lines with `Would fold`, `Would delete`, `Would drop`, and a last line `Dry run: nothing written.`):

```
Folded 58 runs into 41 stats shards.
Deleted 61 runs started before 2026-09-03T03:00:00Z (retainDays 90).
Dropped runs/3f2b…e1-12345-1-a1b2c3d4.json: started before 2026-08-01T03:00:00Z, which retention already passed.
```

- After line 2 (§4.8 order kept): ``Folded 12 change files into the change totals.`` from `FoldedChanges.Count` (Spec 083 §5.4), left out when none.
- Line 1: `FoldedRuns.Count` and the number of shard files written. Shards deleted (emptied by an alias merge or a window cut) add `; removed <n> empty shards`. Left out when nothing was folded.
- Line 2: `DeletedRuns` minus `DroppedRuns`, with the cutoff (`now − retainDays`, ISO 8601 UTC). Left out when none.
- One line per dropped run, with the `prunedBefore` read in §4.4 (Spec 006 §10: a pending run that retention already passed is deleted unfolded and listed).
- Last line, when the badge changed (§4.6.1, Spec 087 §6.2): ``Updated badge: <message>.`` With an empty plan it replaces ``Nothing to compact.`` Dry run: ``Would update badge: <message>.``, before ``Dry run: nothing written.``

Values go through Spec 036 §8's printable-text rule. Diagnostics go to stderr through `DiagnosticPrinter`, once each, as they are raised.

## 5. Who may compact

The same runs that may `record` (Spec 040 §5): a default-branch run of any event (push, schedule, manual) with `XPING_HISTORY_TOKEN`. Every refusal there is a refusal here, with the same XPD056 messages and `compact` as the command name: no CI context, `--provider none`, not a default-branch run, default branch unknown, no writer credential, no history remote. `--dry-run` is not exempt: it reads the whole ref with the writer credential, as a real run does, and a dry run that works where the real one can't would mislead.

- `compact` never falls back to the job token or `Tokens.Api` (Q7).
- The gate runs before the config read, so a `compact` step in a PR job exits 2 on the first line of the log.

## 6. Exit codes

### 6.1 Exit 2

| Code | Cause | Owner |
|---|---|---|
| XPD056 | §5's refusals; a newer or missing `meta.json` (§4.4); any file of a newer major (§4.5, §4.6); a damaged history the plan refuses (§4.6, only if verification missed it); a file over 64 MiB (§4.6); the store's setup failures `AuthenticationFailed`, `RefProtected`, `NotHistory`, with Spec 040 §6.1's messages | 040, this spec |
| XPD009, XPD003 | `.xping.yml` at `HEAD` invalid, or of another major | 005 |
| XPD017 | Not a git repository | 007 |
| XPD019 | Several CI providers with `auto` | 008 |
| XPD043 | `history.ref` is the default or current branch | 026 |
| XPD061 | The full fetch for verification failed (§4.5) | this spec |

### 6.2 Verification failed

XPD061 with Spec 084's report, or for a ref deleted during the run (§4.5): exit 4 `HistoryVerificationFailed` (Spec 084 §8), the same one `xping history verify` gives. One code for "history failed verification", whichever command found it, so a scheduled job and an ad-hoc `history verify` read the same.

### 6.3 Not failures (exit 0)

| Case | Shown as |
|---|---|
| No history ref yet (§4.4) | stdout line |
| Nothing to compact (§4.6): an empty plan and an unchanged badge (Spec 087 §6.2) | stdout line |
| The badge couldn't be updated (§4.6.1, Spec 087 §6.4) | XPD105 |
| Another compaction won (§4.7) | stdout line |
| The store gave up on a transient failure: `Unreachable`, `Timeout`, `PushRetriesExhausted`, `Unreadable`, in the snapshot fetch (§4.4), the plan's reads (§4.6) or the push (§4.7). Not the full fetch (§4.5): that is exit 2. | XPD059: ``Compaction not written: <the push timed out \| the remote was unreachable \| 10 pushes lost the race \| the history couldn't be read>; the next compact retries.`` |
| The server ignored the blob filter | XPD044 (info, Spec 026) |

A transient failure is a warning, as for `record`: one missed day costs nothing, since `check` folds pending runs itself (Spec 006 §9) and the next run folds two days. These fetches and pushes are small and don't grow with the history; a failure on every run is the risk (§13).

`compact` never exits 1: it has no findings.

### 6.4 Stopping, exceptions and precedence

As Spec 040 §6.3 and §6.4. An unexpected exception is XPD018, exit 70. 130 (cancelled) > 64 > 70 > Spec 084's code > 2 > 0. A cancel during the push may have landed; the next run's plan is then empty or smaller.

## 7. Where and how often

**One scheduled job, once a day, on the default branch.** It checks out `HEAD` (depth 1 is enough), maps `XPING_HISTORY_TOKEN` into the `compact` step only, and runs `xping compact`. No separate `history verify` step: `compact` verifies first (§4.5). Spec 043's `init` writes it; `docs/reference/history.md` explains it.

- **Daily.** Runs fold only after the 6 h settle time (Spec 006 §7.6), so pending runs reach about a day just before each compaction (two days while the settle time was 24 h); Spec 006 §12 and Spec 010 M4 measure `check` at that point. Compacting more often folds little more. Less often lets pending runs grow, and `check` reads every pending run.
- **Off-peak.** Fewer `record` pushes race the compaction (each lost race rebuilds, Spec 026 §6.4). `init` picks a fixed minute, not `:00`, since provider schedulers are busiest on the hour.
- **Manual runs** on the default branch are allowed (GitHub `workflow_dispatch`, a GitLab pipeline run, an Azure DevOps manual run). Two at once: one wins, the other is `Conflict`, exit 0.
- **GitLab:** the writer credential is scoped to an environment that only the `record` and `compact` jobs declare, never a test job (Spec 040 §7.2); `compact` runs in its own job. The component skeleton's `compact.yml` ran only on `schedule` (not manual runs), declared no environment and exported the token as `GITLAB_TOKEN`; Spec 057 deletes it (install only), and `init`'s `xping-compact` job (Spec 043 §7.3) has the fixes.
- **No partial clone** on the provider: XPD044, and `init` writes a lower `history.retainDays` (Spec 026 §11). `compact` honours whatever the config says.

## 8. C# API (`Xping.Cli/Compact`)

```csharp
// Verbose: --verbose, every mismatch of a failed verification (Spec 084 §7.2), as history verify.
internal sealed record CompactOptions(string? HistoryRef, int? RetainDays, ProviderChoice Provider, bool DryRun, bool Verbose = false);

internal sealed class CompactPipeline
{
    // BadgeStage (Spec 087 §10) joins between git and history when Spec 087 is built; until then a TODO(spec 087).
    public CompactPipeline(CliContext cli, ProviderStage provider, GitRunner gitRunner, GitChangeSource git,
        IHistoryStoreFactory history, IHistoryVerifier verifier, TimeProvider time);

    // §4–§6. Returns the exit code. Never throws except OperationCanceledException.
    public Task<int> RunAsync(CompactOptions options, CancellationToken cancellationToken);
}

// The seam to Spec 084, so tests can fail a verification without building a tampered history.
internal interface IHistoryVerifier
{
    // FetchFullAsync on the store, then Spec 084's HistoryVerifier up to upTo.Version. null: the ref is gone (§4.5).
    // The real one needs a GitHistoryStore (anything else is InvalidOperationException); test fakes skip the fetch,
    // so tests can wrap the store.
    // now: the pipeline's TimeProvider, so a fixed test clock reaches Spec 084 §4.3 step 2.
    Task<HistoryVerification?> VerifyAsync(IHistoryStore store, IHistorySnapshot upTo, DateTimeOffset now, CancellationToken ct);
}
```

`HistoryVerification` is Spec 084 §11's (`Xping.History/Verification`): `Passed`, `NewerMajor` (a file of a newer major; `compact` then says "upgrade", §4.5), `Diagnostics` and the report. The real `IHistoryVerifier`, `FullFetchHistoryVerifier(GitRunner)`, runs `HistoryVerifier.VerifyAsync(new GitHistoryLog(git, clone), clone.Tip, upTo.Version, now, ct)`; exit 4 is `ExitCodes.HistoryVerificationFailed`.

```csharp
// Xping.Cli/Pipeline: Spec 040's shared parts, moved out of RecordRefusals and RecordPipeline §4.2.
internal static class WriteGate
{
    // Capabilities.HistoryWrite, else the XPD056 diagnostic for the reason. null: may write.
    public static Diagnostic? Check(ProviderContext? context, bool providerNone, string command);
}

internal static class WriteRefusals
{
    // XPD056 messages of Spec 040 §5 and §6.1, naming the command.
    public static Diagnostic NoContext(bool providerNone, string command);
    public static Diagnostic For(CapabilityReason reason, ProviderContext context, string command);
    public static Diagnostic NoRemote(string reason);
    public static Diagnostic NewerHistory(string historyRef, string command);
    public static Diagnostic InvalidMeta(string historyRef, string command);   // record only; compact leaves it to verification
    // looksLikeHistory: the tip has runs/ or stats/, so the message adds §4.4's repair hint.
    public static Diagnostic NotHistory(string historyRef, string command, bool looksLikeHistory = false);
    public static Diagnostic? For(HistoryStoreException exception, string historyRef, string command, bool looksLikeHistory = false);   // null: transient
    public static string TransientCause(HistoryStoreFailure failure);   // the cause in either command's XPD059
    public static Diagnostic Refused(string message);                    // an XPD056 a command words itself
    public static string Code(string? value);                            // a ref or branch as a code span
}
```

- `RecordRefusals` keeps only the projection refusals and `TooLarge` (Spec 040 §8), and `record`'s XPD059 message (`NotWritten`, Spec 040 §6.2), which isn't an XPD056.
- `compact` uses `ProviderStage` and `IHistoryStoreFactory.OpenForWrite` as `record` does; `OpenForWrite` keeps returning `IHistoryStore`, so tests can wrap it. It doesn't use `ResultStage`.
- Spec 041 phase 1 does the move and the rename, after Spec 040 is on `main` (§15): `record` is built with `RecordRefusals` and `RecordRefused`. One owner, so no two copies. It also moves `history repair`'s own `HistoryWrite` check (Spec 084 §6 step 1) onto `WriteGate`.
- `CompactionPlan` already has what §4.6 and §4.8 read (Spec 006 §11): `IsEmpty`, `Refusal`, `Shards` (`null` value = delete), `FoldedRuns`, `DeletedRuns` (pruned **and** dropped runs), `DroppedRuns`, `FoldedChanges` (Spec 083 §5.4), `Diagnostics`.
- `CompactCommand` builds `CompactOptions` and calls `CompactPipeline`; it no longer calls `RepoConfig.TryLoad`.

## 9. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| `history verify` before `compact`: a separate step or inside? | Inside, on the snapshot's commit (§4.5). A separate step verifies one tip and compacts a later one, and records landing in between would be folded unverified. One step can't be left out of a hand-written pipeline either. The pre-spec says "runs before every `compact`". |
| Verify when there's nothing to fold? | Yes (§4.5). It is also the daily tamper detection. |
| Which verification findings block? | Exactly the ones that make `history verify` fail. Every invalid file is one (§4.5). Spec 084 returns no other warning. |
| Bypass for a history that fails verification? | None (§3). Repair first (§13). |
| The ref deleted during the run | A verification failure, not "no history" (§4.5). |
| Lost race with another `compact` | `Conflict`, exit 0 (§4.7). No retry: the winner folded the same runs. |
| Transient push or snapshot-fetch failure | XPD059, exit 0, as `record` (§6.3). A failed full fetch is exit 2 (§4.5): it grows with history and would fail silently every day. |
| A file of a newer major | "Upgrade", exit 2, never XPD061 (§4.5). |
| Who may compact | The same runs that may `record` (§5), through one shared gate (§8). |
| Config source | `.xping.yml` at `HEAD`, after the gate, as `record` (§4.3). The stub loaded the working tree. |
| `--dry-run` | Kept; same gate and verification, no commit (§3). |
| Diagnostic for setup refusals | XPD056, renamed `HistoryWriteRefused`, shared with `record` (§10). |
| How often | Daily, off-peak, written by `init` (§7). |
| `check` when compaction stops | Works from pending runs, slower (Spec 006 §9). No warning in `check`: a PR author can't fix the scheduled job (§13). |

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD061 | `HistoryNotVerified` | error | Shared with `history verify` and `history repair` (Spec 084 §9); messages name the command. `compact` couldn't verify the history up to the snapshot and wrote nothing (§4.5). Failed verification: ``History on `<ref>` failed verification; compact writes nothing until it is repaired.`` with the hint ``see docs/reference/history.md#repairing-history``, or the ref deleted during the run; both exit with Spec 084's code. The full fetch failed: §4.5's message, exit 2. |

Changed:

| Code | Change |
|---|---|
| XPD056 | Renamed from `RecordRefused` to `HistoryWriteRefused`: "`record` or `compact` can't write history from this run". Messages name the command. |
| XPD059 | "this run is not in history" becomes per command; `compact`'s message is §6.3's. |
| XPD014 | Its row says "`record` and `compact` add XPD056". |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers them. XPD060 is Spec 040's; XPD061 is the next free code.

## 11. Tests

### 11.1 Unit (`Xping.Cli.Tests/Compact`)

- `TheOutputLinesFollowThePlan` (folded, deleted with the cutoff, dropped; lines left out when zero) / `ADryRunSaysWould`
- `TheRetainDaysOptionWinsOverTheFile` / `TheWindowComesFromTheConfig`
- `WriteRefusalsNameTheCommand` (theory over Spec 040 §5's rows for `record` and `compact`)

### 11.2 End to end (`Xping.Cli.IntegrationTests/Compact`)

`TempGitRepo` (Spec 011), Spec 008's `FakeProviderAdapter` for a scheduled default-branch run, a local bare repo as the history remote through a test `IHistoryStoreFactory` (Spec 038 §12.2), a fixed `TimeProvider`, and a passing fake verifier unless a test is marked **(real verifier)**. Phase 1 runs every unmarked test; phase 2 adds the marked ones. No network, no sleeps.

- **Breakdown acceptance:**
  - `AFixtureHistoryCompactsToTheExpectedStats`: `samples/compact/before/` (a `meta.json`, runs over 120 days in two environments, a stored `state.json` and shards from an earlier compaction) is pushed to the bare repo; after `compact` at a fixed `now`, the tip's tree equals `samples/compact/after/` byte for byte.
  - `ASecondRunIsANoOp`: the same `now` again → ``Nothing to compact.``, no new commit.
  - `ARecordDuringCompactLosesNothing`: the test factory wraps the store, and its `CommitCompactionAsync` first appends a run file through a second store over the same remote, then delegates (fake verifier passing); the run is on the tip after the compaction, pending (not in `state.folded`).
- `TheIdentityFixtureCompactsIntoOneBaseline` (`samples/identity/history/`, as Spec 006 §14, end to end: one `fp:` entry with six runs).
- `OldChangeFilesAreFoldedEvenWithNoRunToFold` (Spec 083: a plan with only change files to fold is not empty) / `RunsInsideTheSettleTimeStayPending` / `RetentionDeletesOnlyFoldedRuns` / `ARunAlreadyPassedByRetentionIsDropped` (the stdout line names it).
- `TwoCompactsRaceAndOneConflicts` (two in-process pipelines over one bare remote, each with its own store; a fake verifier that waits until both have opened their snapshots forces the race: one commit, both exit 0, the loser prints the conflict line).
- `ADryRunWritesNothing` (same stdout as a real run with "Would", the remote's tip unchanged).
- `NoRefIsNothingToCompact` (the verifier isn't called) / `ABranchWithoutMetaIsRefused` / `ANewerHistorySaysUpgrade` (XPD014, XPD056, no verification run) / `AnInvalidMetaFailsVerification` **(real verifier)** (XPD061, exit 4).
- **Verification (real verifier):** `AnEditedRunFileBlocksTheCompaction` and `AHandEditedShardBlocksTheCompaction` ( XPD061, Spec 084's code, the tip unchanged) / `AVerifiedHistoryCompacts` (an untampered history with an earlier compaction passes and folds).
- `VerificationStopsAtTheSnapshot` (a recording fake verifier gets the snapshot; a run appended after it is outside it) / `VerificationRunsWhenThePlanIsEmpty`.
- `AnInvalidRunFileBlocksTheCompaction` **(real verifier)** (XPD061, the tip unchanged) / `ThePlanGuardsAnInvalidRunFile` (fake verifier passing: the plan's XPD013 warning, the file still on the tip, the rest folded) / `ThePlanGuardsADamagedState` (fake verifier passing, invalid `state.json`: XPD056, exit 2).
- `ARefDeletedDuringTheRunIsXPD061` (fake verifier returns `null`) / `AFailedFullFetchIsXPD061AndExit2` / `ANewerRunFileSaysUpgrade` **(real verifier)** (a run file of major 2: XPD014, XPD056, exit 2, no XPD061).
- `APullRequestRefusesBeforeReadingConfig` (invalid `.xping.yml`, PR context: XPD056, no XPD009) / `NoWriterTokenRefuses` / `ConfigComesFromHead`.
- `ATransientPushFailureIsXPD059AndExit0` / `ARejectedTokenIsXPD056AndExit2` / `AProtectedRefIsXPD056AndExit2`.
- The badge stage's tests (§4.6.1) are Spec 087 §13.3.

Existing tests that change, since `compact` now refuses outside CI before reading config, as `record` does (Spec 040 §11.2):

- `ConfigWiringTests`: the `compact` row of `AnInvalidConfigExitsWithInputError` is removed (`backfill`'s row stays until Spec 052 removes it); `OutsideARepoTheCurrentDirectoryIsUsed` runs `backfill` (Spec 052 §12.2 then removes it); `AGoodHistoryRefAndRetainDaysAreAccepted` expects XPD056 and exit 2 (parsed, then refused outside CI), not exit 69. `ABadHistoryRefOrRetainDaysIsAUsageError` is unchanged (parse errors come first).
- `XpingAppTests`: `AGitFailureOtherThanNoRepoIsAnInputError` runs `backfill` (then a `RepoConfig` test, Spec 052 §12.2); the `compact` row of `EveryCommandParsesItsOptionsAndReportsNotImplemented` is removed.
- `ProviderContextSourceTests.ProviderAcceptsItsFiveValues`: its `compact` rows move to `backfill` (`auto` added there), which still reports "not implemented".
- `AGoodHistoryRefAndRetainDaysAreAccepted` passes `--provider none`, so the refusal doesn't depend on the CI variables of the machine running the tests.

Also in phase 1: `TheIdentityFixtureCompactsIntoOneBaseline` and the fixture's breakdown tests use the fake verifier; `AFailedVerificationIsXPD061AndExit4` and `ANewerFileFoundByVerificationSaysUpgrade` drive §4.5's mapping with a fake verifier's failing and newer-major reports. `samples/compact/` is written by the explicit test `RegenerateCompactFixture`; `state.json`'s producer version is `0.0.0` there and the test writes this CLI's version as `0.0.0` before comparing.

## 12. Code changes

| Where | Change |
|---|---|
| `Xping.Cli/Commands/CompactCommand.cs` | Calls `CompactPipeline`; `--provider` added; `--history-ref`, `--retain-days`, `--dry-run` kept. |
| `Xping.Cli/Compact` | New: `CompactOptions`, `CompactPipeline`, `IHistoryVerifier` and its Spec 084 implementation. Spec 087 §6.2: `CompactPipeline` calls `BadgeStage` after the plan; an empty plan with a changed badge commits. |
| `Xping.Cli/Pipeline` | New: `WriteGate`, `WriteRefusals` (moved from Spec 040's `Xping.Cli/Record`). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD061; XPD056 renamed; XPD059 and XPD014 rows. |
| `docs/reference/exit-codes.md` | A short section on `compact`: exit 2 (§6.1), Spec 084's code (§6.2), warnings (§6.3). |
| `docs/reference/history.md` | "Compacting": the daily job, verification inside it, what a dry run shows, and a "Repairing history" section pointing at Spec 084's steps. |
| `samples/compact/` | `before/` and `after/` trees (§11.2). |
| `tests/Xping.Cli.IntegrationTests/ConfigWiringTests.cs`, `tests/Xping.Cli.Tests/XpingAppTests.cs` | §11.2's last list. |

No new config key, package or exit code of its own.

### Out of scope

- The verification checks themselves, the full-ref replay, its cost and the full fetch's timeout, and how a team repairs a history that fails it (Spec 084).
- The scheduled job's templates and permission steps (Specs 043, 056, 057).
- `xping stats` showing when history was last compacted (Spec 083). The plan's new `state.prunedRuns` counter is Spec 006 §6.1's and Spec 083 §6's; `samples/compact/after/` carries it.

## 13. Risks

- **Verification cost grows with history.** `compact` replays the whole ref every day (Spec 084), with Spec 010 M5's full fetch. If that outgrows a scheduled job's time limit, compaction stops. Spec 084 owns the cost; this spec only fixes that `compact` waits for it.
- **A history that fails verification is never compacted** until repaired. Pending runs grow, `check` reads more of them each day, and the repo grows. That is intended (tampered data must not reach stats), but the repair must be quick: Spec 084 documents it.
- **Deleting the whole ref before a run** reads as "no history yet", exit 0: `compact` can't tell a deleted ref from one never written. Spec 010's branch protection blocks deletion; without it (plans that lack protection, Spec 010 §11) this goes unseen until `check` shows no baselines.
- **The full fetch outgrows its 30 min timeout.** `compact` then fails every day with XPD061, exit 2 (§4.5): visible, and the limit is one constant in Spec 026. Spec 010 M5 measures the real fetch per provider.
- **Compaction that silently stops.** A failing scheduled job notifies its owner, but transient failures are only XPD059 (§6.3), and GitHub disables schedules in repos with no activity for 60 days (no new runs then, so nothing is lost). If every run loses its push, nobody sees it. `check` still works from pending runs (Spec 006 §9), slower as they grow. `xping stats` (Spec 083) can show the last `compactedAt`.
- **The writer credential in the scheduled job.** Same exposure as `record`, mapped into the `compact` step only (§7).
- **Server commit rules** may refuse the fixed commit identity: `RefProtected`, exit 2, as Spec 026 §14.

## 14. Conflicts found while writing this spec

- **Spec 084 depended on 041 and 041 on 084.** 084 needs Spec 006's fold, not this command; its breakdown dependency on 041 is dropped.
- **Spec 043's breakdown entry had the scheduled job run `history verify` then `compact` as two steps.** One `compact` step, which verifies first (§4.5, §9); this still meets the pre-spec's "runs before every `compact`". Spec 043's entry and Spec 084's purpose updated.
- **XPD056 was `record`-only** (`RecordRefused`). Renamed `HistoryWriteRefused` and shared (§10); Spec 040's §8 refusals move to `Xping.Cli/Pipeline`. Spec 040 updated.
- **Spec 040 §11.2 moved `record`'s config-wiring test rows to `compact`.** `compact` now gates first too, so they move to `backfill` (§11.2). Specs 040 and 005 updated.
- **Spec 005 §10 had `compact` load the working-tree config.** It reads `HEAD`, as `record` (§4.3). Spec 005 updated.
- **Spec 040 §7.2 scoped the GitLab writer credential to the `record` job only.** `compact` needs it too; both jobs declare the environment. Spec 040 updated.
- **Spec 006 §7.6 step 3 folds around invalid run files; Spec 084 fails on them.** Inside `compact`, verification wins (§4.5); the plan's rule stays as a guard. Spec 084's breakdown entry says invalid files fail verification.
- **Specs 008 §3.1, §5 and 026 §7 named only `record` as `HistoryWrite`'s user.** `compact` added.
- **Spec 026 §9 gave every fetch 120 s.** The full fetch gets 30 min (§4.5). Spec 026 updated.
- **The stub's `--dry-run`** is kept with a defined meaning (§3).
- **Breakdown dependencies** missed 005, 008, 038 and 040. Updated.
- Spec 087 (README badge): an empty plan no longer ends the run (§4.6); a badge stage after the plan (§4.6.1), a badge-only commit, the ``Updated badge`` / ``Would update badge`` lines (§4.8), XPD105 (§6.3), `BadgeStage` in the constructor (§8).

## 15. Implementation phases

Built on `feat/spec-041-compact` off `main`, one branch per phase (`phase/spec-041-compact/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Compact | `1-compact` | §3, §4 with a passing `IHistoryVerifier`, §5–§8 except the Spec 084 verifier, `WriteGate` and `WriteRefusals`, XPD056 rename, the docs, `samples/compact/`. | All but the real-verifier tests. | — (Spec 026 phase 2, Spec 040 merged into `main`) |
| 2. Verify | `2-verify` | §4.5 with Spec 084's verifier, XPD061, §6.2. | The real-verifier tests. | 1 (Spec 084) |

The feature branch merges into `main` only after phase 2: `compact` never ships without verification. Phase 1's `CompactPipeline.Create` wires `UnverifiedHistoryVerifier`, a stand-in that passes without fetching (a `TODO(spec 041)`); phase 2 replaces it with `FullFetchHistoryVerifier` (§8) and deletes the stand-in.

Waiting for other specs, as `TODO(spec)` markers (Specs 083 and 087 are not built when phase 1 is):

- §4.6.1's badge stage, `BadgeStage` in the constructor, the badge-only commit and the `Updated badge` / `Would update badge` lines: Spec 087. Until then an empty plan prints ``Nothing to compact.``.
- §4.8's ``Folded <n> change files into the change totals.`` line: built with Spec 083 phase 1 (`CompactSummary`, unit-tested in `CompactPipelineTests`). `OldChangeFilesAreFoldedEvenWithNoRunToFold` end to end follows with Spec 083 phase 3, which first writes change files through `record`; the fold itself is covered by `Xping.History.Tests` (`OldChangeFilesFoldIntoChangeTotalsAndAreDeleted`).

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
