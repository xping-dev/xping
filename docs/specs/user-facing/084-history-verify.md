---
spec: "084"
status: in-progress
depends_on: ["005", "006", "008", "026", "040"]
---

# Spec 084: `xping history verify`

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-084-xping-history-verify) (pre-spec §5, §11 technical risk 7; Q7 part C, Q14). This file says exactly what to build.
> Contract: what verification checks (§4), the rollback that repairs a history (§4.5, §6), the two commands (§3, §5, §6) and their exit codes (§8). Code: the verifier in `Xping.History/Verification` (pure, over an `IHistoryLog`), its git log over Spec 026's full clone, `HistoryCommand` with `verify` and `repair` in `Xping.Cli/History`, and two store methods for the repair push (Spec 026).
> One new exit code: 4 `HistoryVerificationFailed`. Two new diagnostics: XPD073 `HistoryMismatch` (error) and XPD074 `HistoryNotRepaired` (error). XPD061 (Spec 041) is shared with both commands. A second command, `xping history repair` (§6). No new config key or package. `--provider` on both commands, `--dry-run` on `repair`.

## 1. Summary

History is untrusted (Spec 006 §9.3). Anyone with the writer credential, a repo admin, or a bug can change it. Branch protection keeps PR authors out (Spec 010, part A of Q7). Verification is part C: it finds edits after the fact. It walks every commit of the history ref and checks that:

- run and change files are only added, and removed only by a compaction (§4.2);
- every compaction is exactly what Spec 006's fold gives on its input: stats, `state.prunedRuns`, `state.changeTotals`, aliases, the cursor and the deleted files (§4.3);
- every file at the verified commit is valid (§4.4).

`compact` runs it first on every run, on the commit it compacts (Spec 041 §4.5), so this spec also owns its daily cost (§10). `xping history verify` runs it ad hoc.

A history that fails is never compacted (Spec 041). So this spec also fixes the repair: a **rollback** commit that restores the history to the last good commit and keeps every run added since (§4.5). The verifier accepts it, so the repair needs no force push and no change to branch protection. `xping history repair` writes and pushes it (§6).

Rules of thumb: **judge content, never messages** (Spec 026 §6.1). **Replay, don't trust**: a compaction passes only if the same code gives the same bytes. **Repair forward**: a fix is a new commit, never a rewrite.

## 2. Conventions

As Spec 041 §2. Also:

- **History paths**: `meta.json` and everything under `runs/`, `changes/` and `stats/` (Spec 006 §3). Other paths (a team's README, or Xping's own `badge/` output, Spec 087 §5.1) are ignored everywhere in this spec.
- **The chain**: the first-parent chain of the ref, from its root to the commit being verified, oldest first.
- **Tree**: the history paths of a commit, each with its blob ID.
- **Valid**: `HistoryJson`'s reader returns `Valid` for the file (Spec 006 §9.3), with the window of the `state.json` beside it for shards.
- A short SHA is 7 characters, as Spec 034 §2.

## 3. Commands

```
xping history verify [--history-ref <branch>] [--provider auto|github|gitlab|azure-devops|none] [--verbose]
xping history repair [--history-ref <branch>] [--provider …] [--dry-run] [--verbose]
```

`--history-ref` is Spec 005 §9's, `--provider` Spec 008 §8's. Parse errors are exit 64.

- `verify` runs in any CI job that can read the ref (Spec 026 §4.1's read credential), PRs included. It writes nothing.
- `repair` runs where `compact` runs: a default-branch run with `XPING_HISTORY_TOKEN` (Spec 041 §5). `--dry-run` runs every stage but the push and prints what it would do.
- No `--format`, as `record` and `compact`. A few lines on stdout, diagnostics on stderr.
- No `--local`. Spec 026 §7 refuses `verify` outside CI: a developer's copy is often shallow or blobless, and the replay needs every object (§15).

## 4. What is checked

### 4.1 The walk

`HistoryVerifier.VerifyAsync` (§11) walks the chain once, oldest first. Each commit C is judged against its first parent P, **as stored**, so one bad commit is reported once and later good commits still pass. A commit with more than one parent is a mismatch (`merge`): the store only writes single-parent commits (Spec 026 §6.1). It is still judged against its first parent.

Each commit falls in the first class of §4.2 that it fits. While an earlier mismatch is unresolved, a commit is tried as a rollback (§4.5) first, since a rollback that only restores a deleted file looks like an append. A commit that fits no class is a mismatch, named by what it changed (§7.2).

### 4.2 Commit classes

| Class | What C changes, history paths only | Check |
|---|---|---|
| Other | Nothing | None. |
| Append | Adds files under `runs/` and `changes/`, and deletes files there that are not valid. The first commit that touches a history path must also add `meta.json`. | None here. Validity is checked at the verified commit (§4.4). |
| Compaction | Adds, changes or deletes `stats/state.json` | The replay (§4.3). |
| Rollback | Its tree is the rollback tree of a good earlier commit (§4.5) | Clears the mismatches of the commits it undoes. |

A compaction whose replay fails, and any other change, is tried as a rollback before it is reported. So these are mismatches unless a rollback undoes them: a run or change file edited, a valid one deleted outside a compaction, `meta.json` added late, changed or deleted, anything under `stats/` changed without `state.json`, a file added in a compaction commit.

Deleting an invalid file is allowed in an append, because the fold never reads one (Spec 006 §7.6 step 3). It is how a team removes a file a broken tool wrote. Deleting a valid run before it is folded hides its result, so it is a mismatch.

### 4.3 Compaction replay

For a compaction commit C with parent P:

1. Read C's `stats/state.json`. Deleted (and not a rollback, §4.5) → `stats` mismatch: nothing to replay with. Invalid → mismatch. A newer major → stop, `NewerMajor` (§4.6).
2. `compactedAt` later than the verification's start plus one hour → mismatch (`future`). A forged future time would move `prunedBefore` ahead and make the fold drop every run recorded after it (Spec 006 §7.6 step 1). The hour allows for clock skew between runners.
3. Plan the compaction as `compact` did: `HistoryCompaction.Plan` (Spec 006 §7.6) over P's files, with `now = compactedAt`, and `Window`, `RetainDays` and `Producer` from C's `state.json`. Spec 006 §7.6 now truncates `now` to whole milliseconds before planning (§14), so the stored `compactedAt` is exactly the time the plan used.
4. Apply the plan's `Changes()` to P's tree. A `compactedAt` and `retainDays` the plan's date arithmetic can't take (`compactedAt` within `retainDays` or the settle time of the earliest representable time; the reader bounds neither), a refused or empty plan, or a `HistoryWriteException` from `Changes()` (a file over 64 MiB), is a `compaction` mismatch naming the file, never an exception. The result must equal C's tree, path for path and blob ID for blob ID. Blob IDs of the replay's bytes are computed in process (`blob <length>\0<bytes>`, SHA-1 or SHA-256 by the repo's object format), so stored shards are never read for the comparison.
   **Other minors.** That is the rule when C's `state.json` has this CLI's `schemaVersion`. When its minor differs, a stats file other than a fold marker whose blob ID differs is read with this CLI's reader and compared as a model with the replay's: properties of a minor newer than the stored file's are left out of the replay's side, and properties this CLI doesn't know are ignored on the stored side. So a newer minor's additions to `stats/` are not verified by an older CLI, and a mixed-minor setup (`record` and `compact` pinned apart) still verifies. Spec 006 §4 now says a minor may add to stats files only properties the fold can leave out for an older minor. Fold markers (`stats/folded/<name>.json`, Spec 006 §6.4) are empty files with no model: whatever the minor, they are compared by path and blob ID only, never read, so an added, missing or non-empty marker is a `compaction` mismatch.
5. No match from P: the plan may have been made on an earlier commit S and rebuilt on a newer tip (Spec 026 §6.5 step 4), with only appends between S and P. A run that landed in between changes the plan only if the plan from P folds, drops or deletes it, or reads aliases from it: it is eligible at `compactedAt` (Spec 006 §7.6 step 2), started before `prunedBefore` (step 1), or lists aliases (§8.2); or a change file with `recordedAt` before `compactedAt − retainDays` (step 6). So the candidates for S are the parents of appends that added such a file, back to the last commit that changed `stats/` (or the root), newest first; the changes are applied to P's tree each time. The first match passes. None → mismatch, reported against the replay from P. A normal race adds only fresh runs without aliases, so it has no candidate and costs no extra fold.

Everything a compaction writes is covered: shards, `state.folded` and its fold markers (Spec 006 §6.4), `aliases`, `prunedBefore`, `prunedRuns`, `changeTotals` (Spec 083 §6), the run files folded and pruned, the change files folded and deleted (Spec 083 §5.4). The replay is exact for the late-run lower bounds too (Spec 006 §7.3): it runs the same code on the same input.

Settings in `state.json` are inputs, not checked against `.xping.yml`. A compaction with other settings (say `window: 1`) that replays exactly passes; the writer credential allows it (§16).

### 4.4 Format at the verified commit

Every history file at the verified commit V must be valid: `meta.json`, `state.json`, every shard, run file and change file. An invalid file is a mismatch (`invalid`), with XPD013's reason. So `compact` never folds around one (Spec 041 §4.5). Files that are not at V are not judged: an invalid file removed before V costs nothing.

### 4.5 Rollback

A good commit is one where verification up to it would leave no commit mismatch (§4.2, §4.3) after rollbacks. Every good commit comes before the first mismatch left unresolved. The **rollback tree** of a good commit A, seen from a later commit C, is:

- `meta.json` and `stats/` exactly as at A;
- every run and change file at A, with A's bytes, except files that are not valid;
- every run and change file added by a commit after A and before C, with the bytes of its first add after A, if those are valid and its path is not at A. A later re-add of the same path doesn't count.

A must have a `meta.json`: a rollback to a commit without one is not a rollback.

C is a rollback to A when its tree equals that tree. The verifier tries the latest good commit whose `stats/` files and `meta.json` have the same blob IDs as C's, so the lookup is one map read. On a match, every mismatch of the commits after A is cleared, and they are listed as rolled back (§7.1). Commits after C are judged as usual.

This covers every repair:

- An edited run file or shard, and a forged compaction: the rollback restores A's bytes. A revert written by hand is also a rollback when A and the commits since hold no invalid file; `history repair` handles that case too.
- Runs recorded since A stay, as pending. The next `compact` folds them, with the runs the undone compactions had folded.
- A rollback that leaves out a run added since A is not a rollback: deleting a fresh run would hide its result.
- When only §4.4 fails (an invalid file at the tip), A is the tip itself: the rollback is an append that deletes the invalid files.

### 4.6 Result

- **Passed**: no mismatch left after rollbacks, and §4.4 passes.
- **Failed**: otherwise. `LastGood` is the parent of the first commit with a mismatch left, or V when only §4.4 failed. `null` when the first such commit is the root.
- **NewerMajor**: a file of a newer major anywhere the walk reads (Spec 006 §4). The walk stops; this is "upgrade", not tampering (Spec 041 §4.5).
- With `upTo` (Spec 041's snapshot), the chain ends at `upTo`. If `upTo` is not on the chain of the fetched tip, the ref was rewritten: one mismatch (`rewritten`), and nothing else is checked.

The report depends only on the history and the clock of step 2 of §4.3: the same history gives the same report.

## 5. `history verify` pipeline

1. **Provider.** Spec 040 §4.1's `ProviderStage`, no lookups. XPD019 → exit 2. No context, or `--provider none` → XPD061 (``History can't be verified outside CI: no CI provider detected.``), exit 2 (Spec 026 §7).
2. **Config and ref.** Repo root, `.xping.yml` from the working tree as Spec 005 §10 loads it for read commands (XPD017, XPD009, XPD003, XPD011 → exit 2), `history.ref` from `--history-ref` or the config, `HistoryRefGuard.Check` (XPD043, exit 2).
3. **Fetch.** `HistoryStores.OpenForVerify` (Spec 026 §7), then `FetchFullAsync` (Spec 026 §5.6). No remote → XPD042's reason in XPD061, exit 2. `null` → stdout ``No history on `<ref>` yet; nothing to verify.``, exit 0. A `HistoryStoreException` → XPD061 (``History on `<ref>` couldn't be verified: <reason>.``), exit 2.
4. **Verify** at the clone's tip (§4), with the clock's time.
5. **Report** (§7). Passed → exit 0. `NewerMajor` → XPD014 and XPD061 (``History on `<ref>` was written by a newer Xping; upgrade to verify.``), exit 2. Failed → XPD073 per mismatch and XPD061 (``History on `<ref>` failed verification; last good commit <short sha>.``, or with no `LastGood` ``History on `<ref>` failed verification and has no good commit; reset it.``, each with the hint ``see docs/reference/history.md#repairing-history``), exit 4.

## 6. `history repair` pipeline

1. **Provider and gate.** Spec 040's `ProviderStage` (`ContextNeeds.DefaultBranch`), then `context.Capabilities.HistoryWrite` must be available, before any config read. A refusal is XPD056 with Spec 040 §5's reasons naming `history repair` (no context, `--provider none`, not a default-branch run, default branch unknown, no writer credential), exit 2. Nothing else runs. This spec's phase 3 builds that check in `HistoryRepairPipeline`; Spec 041 phase 1, which lands after this spec, moves it onto the shared `WriteGate` with `record`'s (Spec 041 §8).
2. **Config and ref.** As Spec 041 §4.3: `.xping.yml` at `HEAD`, the ref guard.
3. **Fetch.** `HistoryStores.OpenForWrite`, then `FetchFullAsync` with the writer credential. No remote → XPD056, exit 2. `null` → ``No history on `<ref>` yet; nothing to repair.``, exit 0. `AuthenticationFailed` and `RefProtected` → XPD056 with Spec 040 §6.1's messages, exit 2, as in step 8: the writer credential fails here first. Any other `HistoryStoreException` → XPD074 with the reason, exit 2.
4. **Verify** at the tip. `NewerMajor` → as §5 step 5 with "upgrade to repair", exit 2. Passed → ``History on `<ref>` verifies; nothing to repair.``, exit 0.
5. **Plan.** `HistoryRollback.PlanAsync(log, verification, ct)` (§11): the rollback tree of `LastGood` as seen from a new commit on the tip. No `LastGood`, or no valid `meta.json` at it (the root commit added none, or an invalid one) → a refusal reason, XPD074 (``History on `<ref>` can't be rolled back: <reason>; reset it (see docs/reference/history.md#repairing-history).``), exit 4. The reasons: `its first commit is already bad, so no commit is good`, `the last good commit <short sha> has no meta.json`, `the last good commit <short sha> has an invalid meta.json`.
6. **Build.** `GitHistoryStore.CommitRollbackAsync` (§11), in the full clone: a temporary index (`GIT_INDEX_FILE`) read from the tip, the plan's paths updated, `write-tree`, `commit-tree -p <tip>` with Spec 026 §6.1's identity and the message `xping history repair: roll back to <short sha> [skip ci]`. Every blob is already in the clone.
7. **Check.** Verify with the new commit as the tip (§4). It must pass; otherwise it is a bug: XPD018, exit 70, nothing pushed. Every commit `repair` pushes passes this step first.
8. **Push.** `--dry-run`: print §7.3's lines with "Would", then `Dry run: nothing written.`, exit 0. Otherwise `PushFromCloneAsync` (§11). Rejected (the tip moved): wait with Spec 026 §6.4's capped, jittered back-off (`GitHistoryStore.BackOffAsync`), then `RefreshFullAsync`. `null` (the ref was deleted meanwhile) → XPD074 (``History on `<ref>` was deleted while repair ran.``), exit 2. Then start again at step 4 on the new tip, whatever landed: an append is kept by the new plan (its valid files are added since `LastGood`, its invalid ones are left out), a repair by someone else makes it "nothing to repair", and anything else is judged afresh. Each round verifies the whole chain again; a lost race is rare, so the simpler loop is worth the extra walk. Up to 10 pushes, as Spec 026 §6.4. Exhausted → XPD074 (``History on `<ref>` wasn't repaired: 10 pushes lost the race to other writers.``), exit 2; a `HistoryStoreException` → XPD074 with the reason, exit 2. `AuthenticationFailed` and `RefProtected` → XPD056 with Spec 040 §6.1's messages, exit 2.

After a repair, the next `compact` verifies and folds as usual. Repair never runs `compact` itself.

## 7. Output

### 7.1 `verify`

One stdout line, always last:

```
Verified `xping-history` up to 3f2b9c1: 1204 commits, 365 compactions replayed, 2711 files checked. Passed.
Verified `xping-history` up to 3f2b9c1: 1204 commits, 365 compactions replayed, 2711 files checked. Failed: 3 mismatches in 2 commits.
```

Before it, when a rollback cleared mismatches, one line per rollback: ``Commits 9a8b7c6..5d6e7f8 were rolled back to 1a2b3c4 by 0f1e2d3.``, or ``Commit 9a8b7c6 was rolled back to 1a2b3c4 by 0f1e2d3.`` when it undid one commit. Counts are singular for 1 (``1 compaction replayed``, ``1 mismatch in 1 commit``); an invalid file at the verified commit counts in that commit. No summary line for a newer major (§5 step 5) or before the walk. Values go through Spec 036 §8's printable-text rule.

### 7.2 Mismatches (XPD073)

One XPD073 per mismatch on stderr, in walk order, then by path. The message names the commit, the path and what is wrong:

| Kind | Message |
|---|---|
| `edited` | ``Commit 9a8b7c6 changed runs/3f2b…json; run and change files are never edited.`` |
| `deleted` | ``Commit 9a8b7c6 deleted runs/3f2b…json outside a compaction.`` |
| `meta` | ``Commit 9a8b7c6 changed meta.json.`` (also added late, or deleted) |
| `stats` | ``Commit 9a8b7c6 changed stats/tests/4e.json without a compaction.`` |
| `compaction` | ``Compaction 9a8b7c6 doesn't match its replay: stats/tests/4e.json, 12 entries differ; first fp:3f2b… on linux-x64/test: runs 1203, replay 1202.`` One per differing path: for a shard the first differing entry and field, for `state.json` the first differing property, for a run or change file "deleted but kept by the replay" or the reverse. A refused or empty plan says so. |
| `future` | ``Compaction 9a8b7c6 has compactedAt 2027-03-01T00:00:00.000Z, after this run.`` |
| `merge` | ``Commit 9a8b7c6 has 2 parents; history is linear.`` |
| `invalid` | ``runs/3f2b…json is invalid: <XPD013 reason>.`` |
| `rewritten` | ``Commit 1a2b3c4 is not on the history ref any more; the ref was rewritten.`` (the verifier doesn't know the ref's name; XPD061 names it) |

At most 10 per commit and 100 in total; then one XPD073 ``… and <n> more mismatches.`` `--verbose` prints them all. The cap keeps a tampered history from flooding a CI log.

### 7.3 `repair`

```
Rolled back `xping-history` to 1a2b3c4: undid 3 commits, kept 41 run files and 2 change files added since, removed 1 invalid file.
```

Parts with a zero count are left out. A dry run prints the same with "Would roll back", then one line per restored or removed path with `--verbose` (``Would restore <path>``, ``Would remove <path>``). `repair` prints no XPD073: listing mismatches is `verify`'s job, and the refusals and failures above are its only diagnostics.

## 8. Exit codes

| Code | `verify` | `repair` |
|---|---|---|
| 0 | Passed; no history yet | Pushed; nothing to repair; no history yet; dry run |
| 2 | No CI context, config, ref guard, fetch failure, newer major | Write refusals (XPD056), fetch or push failure (XPD074), newer major |
| 4 `HistoryVerificationFailed` | Verification failed | No rollback is possible (XPD074) |
| 64, 70, 130 | As every command | As every command |

**4 is new.** 1 means "blocked" by a finding; 2 is an unreadable input; 3 is Spec 042's `FingerprintCheckFailed`. A history that reads fine but fails verification is neither. `compact` exits 4 when its verification fails (Spec 041 §6.2). Precedence: 130 > 64 > 70 > 4 > 2 > 0, as Spec 041 §6.4.

`repair` exits 4 when it can't repair, so a job that asked for a repair stays red until someone resets the branch.

## 9. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD073 | `HistoryMismatch` | error | One per mismatch (§7.2). |
| XPD074 | `HistoryNotRepaired` | error | `repair` couldn't write the rollback: no good commit (exit 4), or the fetch or push failed (exit 2) (§6). |

Shared: XPD061 `HistoryNotVerified` (Spec 041 §10) is used by `compact`, `history verify` and `history repair`; messages name the command. Its failed-verification case exits 4. Spec 041 lands after this spec, so phase 2 adds XPD061 to `DiagnosticCodes` and `diagnostics.md` with Spec 041 §10's name and severity; Spec 041 then only adds its `compact` messages. `repair`'s refusals use XPD056 under the name it has on `main` (`RecordRefused` until Spec 041 phase 1 renames it), with messages naming `history repair`.

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers them. XPD072 is Spec 083's; XPD073 is the next free code.

## 10. Cost

Verification replays every compaction on every `compact` run. The cost grows with the history's age.

- **Fetch.** Spec 026 §5.6's full fetch, 30 min timeout. A year of Spec 006 §12's scenario is up to 2.75 GB (upper bound). Spec 010 M5 measures it per provider.
- **Parse.** Each blob is parsed at most once: the verifier caches parsed files by blob ID, keeps only those in the current tree, and seeds the cache with the replay's own output, which equals the stored files when they match. Every run file is parsed once in its life: about 4.6 GB a year in that scenario.
- **Replay.** One fold and one serialization of the changed shards per compaction (about 52 MB in that scenario, every shard changing daily), hashed in process. No shard is read back from git. Extra folds only for a compaction rebuilt over an eligible or aliased run, or a bad one (§4.3 step 5): one per candidate. Phase 4's generator includes rebuilt compactions with late runs so the measurement counts them.
- **Memory.** One tree's shards and pending runs, as `compact` already holds (Spec 006 §12).

**Target:** the one-year scenario verifies in at most 10 minutes on the measurement machine, fetch excluded, so fetch, verify and compact fit a 60-minute job (GitLab's default job timeout). Phase 4 measures it with Spec 006 §12's generator and records the result here.

**Measurement.** `TheFullVerificationCost` (§13.4) builds the year with Spec 006 §12's generator (`HistorySizeScenario.Full`), plus one late run every 7 days that lands between a compaction's plan and its commit, started before the settle time: 52 compactions are rebuilt over an eligible run, so each costs one extra fold (§4.3 step 5). It then verifies the tip through the real `GitHistoryLog` over the generated bare repo, with a fixed clock, and reports the verify time, the managed heap before and at its peak, the peak working set (both sampled every 50 ms; the runtime reports no peak on every platform) and the bytes allocated, to `artifacts/history-verify-cost.md`. Run it in Release: `dotnet test --project tests/Xping.History.Tests -c Release -- --filter-method "*TheFullVerificationCost" --explicit only` (generation alone took 1 h 34 min in Spec 006 §12.1). `TheVerificationCostRuns` runs the same at the small scale with every test run and checks that the rebuilt compactions pass.

**Result: not measured yet.** Phase 4 built the measurement, but the full-year run (about 1.5 h) wasn't run in the automated phase run, so no time or memory is recorded and the replay window isn't built. A person runs the command above and records the table here (tracked as FU-084-0001); the window is built only if the time is over the target.

**If it misses**, the fallback is a replay window: replay only the compactions of the last `retainDays`, and check older commits by class only (§4.2). This is sound only where the ref can't be force-pushed (Spec 010 T2): every compaction was then replayed by the `compact` after it, and an old commit can't change. Where T2 fails, a careful rewrite passes the full replay too (§16), so the window loses little. It is not built unless the measurement needs it.

## 11. C# API

```csharp
namespace Xping.History.Verification;

// A read-only view of a history ref's commits. The git one reads Spec 026's full clone through GitRunner;
// tests use an in-memory one.
public interface IHistoryLog
{
    string ObjectFormat { get; }                                                                  // "sha1" or "sha256"
    Task<IReadOnlyList<HistoryCommit>> ChainAsync(string upTo, CancellationToken ct);             // first-parent, oldest first
    Task<IReadOnlyDictionary<string, string>> TreeAsync(string commit, CancellationToken ct);     // history path → blob ID
    Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadBlobsAsync(IReadOnlyList<string> blobIds, CancellationToken ct);
}

public sealed record HistoryCommit(string Sha, int ParentCount);

public static class HistoryVerifier
{
    // §4. upTo null: the tip. Never throws for bad content; IO errors propagate.
    public static Task<HistoryVerification> VerifyAsync(
        IHistoryLog log, string tip, string? upTo, DateTimeOffset now, CancellationToken ct);
}

public sealed record HistoryVerification(
    bool Passed, bool NewerMajor, string Verified, string? LastGood,
    int Commits, int Compactions,
    int Rebuilt,                                    // of Compactions, those matched only by a §4.3 step 5 candidate
    int Files,
    IReadOnlyList<HistoryMismatch> Mismatches, IReadOnlyList<HistoryRollbackSeen> RolledBack,
    IReadOnlyList<Diagnostic> Diagnostics)                                                        // XPD014 only
{
    // XPD073s for the mismatches, in §7.2's order; all: false applies §7.2's cap. The CLI passes --verbose.
    public IReadOnlyList<Diagnostic> MismatchDiagnostics(bool all);
}

public sealed record HistoryMismatch(string? Commit, HistoryMismatchKind Kind, string? Path, string Detail)
{
    public string Message { get; }                 // §7.2's XPD073 text; Detail is it without the commit and the final period
    public static string ShortSha(string? sha);
}

public static class HistoryBlobId { public static string Compute(ReadOnlySpan<byte> content, string objectFormat); }   // §4.3 step 4

// Tests' log: Add(files, params parents) commits a full tree (history paths or not) and returns a content-derived ID.
public sealed class InMemoryHistoryLog : IHistoryLog { public InMemoryHistoryLog(string objectFormat = "sha1"); public string Add(IReadOnlyDictionary<string, byte[]> files, params string[] parents); }
public enum HistoryMismatchKind { Edited, Deleted, Meta, Stats, Compaction, Future, Merge, Invalid, Rewritten }
public sealed record HistoryRollbackSeen(string Commit, string Target, string FirstUndone, string LastUndone);

public static class HistoryRollback
{
    // §4.5 for LastGood, seen from a new commit on Verified. Plan null: no rollback is possible; Refusal says why.
    public static Task<HistoryRollbackResult> PlanAsync(IHistoryLog log, HistoryVerification verification, CancellationToken ct);
}

public sealed record HistoryRollbackResult(HistoryRollbackPlan? Plan, string? Refusal);

public sealed record HistoryRollbackPlan(
    string Target, IReadOnlyDictionary<string, string?> Paths,   // path → blob ID to write, null = delete
    int Undone, int KeptRuns, int KeptChanges, int Removed);
```

```csharp
namespace Xping.History.Git;   // Spec 026 additions

public sealed class GitHistoryLog : IHistoryLog { public GitHistoryLog(GitRunner git, GitHistoryClone clone); }

public sealed class GitHistoryStore
{
    // … Spec 026 §8 …
    public Task<GitHistoryClone?> RefreshFullAsync(GitHistoryClone clone, CancellationToken ct);   // fetch new commits into the same clone; null: ref gone
    public Task<bool> PushFromCloneAsync(GitHistoryClone clone, string commit, CancellationToken ct); // one fast-forward push from clone.Tip; false: rejected
    public Task<string> CommitRollbackAsync(GitHistoryClone clone, HistoryRollbackPlan plan, CancellationToken ct); // §6 step 6; nothing pushed
    public Task BackOffAsync(int attempt, CancellationToken ct);                                    // Spec 026 §6.4's delay before push `attempt`
}
```

- `GitHistoryLog` reads with `rev-list --first-parent --reverse`, the parent count from the commit objects (`cat-file --batch`: with `--first-parent`, `--parents` lists only the first parent, so a merge would read as linear; sizes are checked first with `--batch-check`, a commit over 1 MiB is `Unreadable`, and the reads are batched under the store's batch limit), one `ls-tree -r -z` per commit it needs (regular files under history paths only, with the store's tree limits), `cat-file --batch` for blobs (a blob over the store's 64 MiB per-file limit is returned empty, never read, as the store does), and `rev-parse --show-object-format`. Every call has `GIT_NO_LAZY_FETCH=1`. A git failure or a missing object is a `HistoryStoreException` (`Unreadable`), which `verify` reports as a failed fetch (§5 step 3).
- `CommitRollbackAsync` and `BackOffAsync` keep the commit identity and the back-off in the store, where `record` and `compact` get theirs.
- `PushFromCloneAsync` pushes as Spec 026 §6.4 (no force, push options, credential) but once, without its own retry: `repair` loops (§6 step 8). Writable stores only. Spec 026 §3.2's `NotHistory` check looks at the pushed commit, not the tip: a rollback restoring a deleted `meta.json` may push onto a tip without one.
- Spec 041's CLI `IHistoryVerifier` returns this `HistoryVerification`; its own record goes (Spec 041 §8 updated).
- `Xping.Cli/History`: `HistoryVerifyPipeline`, `HistoryRepairPipeline`; `IHistoryStoreFactory` gains `OpenForVerify`, whose no-remote refusal carries Spec 026 §3.1's bare reason for XPD061. `Xping.Cli/Commands/HistoryCommand` (the `history` group, beside the other commands). `XpingApp` adds the group.

## 12. Repairing history (`docs/reference/history.md`)

A new section, "Repairing history", that Spec 041's hint and XPD061 point at. It says:

1. **Read the report.** The XPD073 lines name each bad commit and file; XPD061 names the last good commit.
2. **Find the cause** before repairing: who pushed the bad commit (the provider's audit log), and whether the writer credential leaked. Rotate it if so (Spec 043's setup steps).
3. **Roll back.** Run `xping history repair` on the default branch with the credential `compact` uses: a manual job beside the scheduled one, `--dry-run` first. The page shows the job for each provider. It pushes one commit; nothing is force-pushed and branch protection stays on.
4. **Compact.** The next scheduled `compact` verifies and folds the restored runs. Run it by hand to unblock at once.
5. **When repair exits 4** (no good commit: the root commit is bad, or added an invalid `meta.json`), reset: delete the history ref (this needs Spec 010 T2's protection lifted for a moment) and let the next `record` start it again, or backfill (Spec 052). Baselines start over.

It also says what a rollback costs: the undone compactions' work is redone by the next `compact`, and a rollback far back restores every run pruned since, which the next `compact` must read (Spec 026 §5.3's 512 MiB read cap); past that, reset.

## 13. Tests

### 13.1 Verifier (`Xping.History.Tests/Verification`)

Over an in-memory `IHistoryLog` built by a `HistoryLogBuilder`: commits of appends and real compactions (`HistoryCompaction.Plan`), from `samples/history/` files and generated runs, with a fixed clock.

- **Breakdown acceptance:** `AnUntouchedHistoryPasses` (appends, compactions, retention, change files folded, an applied alias, a window change) / `ACommitEditingAnOldRunFileIsReported` / `AHandEditedWindowDurationInAShardIsReported` (shards hold no p99; Spec 025 derives it from the window, so the fixture edits a window duration) / `AMalformedFileIsReported` / `TheSameHistoryGivesTheSameReport`.
- `AForgedCompactionIsReported` (stats and `state.json` edited together) / `AWrongPrunedBeforeIsReported` / `AWrongPrunedRunsIsReported` / `AWrongChangeTotalsIsReported` / `AFoldedChangeFileKeptIsReported` / `ARunDeletedOutsideACompactionIsReported` / `AnEditedChangeFileIsReported` / `MetaChangedIsReported` / `StatsChangedWithoutStateIsReported` / `AFileAddedInACompactionIsReported`.
- `ACompactionRebuiltOnANewerTipPasses` (theory: landing between plan and commit, a run that is eligible, started before `prunedBefore`, or lists an alias, and a change file old enough to fold) / `ACompactionWithSubMillisecondNowReplays` / `ACompactedAtInTheFutureIsReported` / `ACompactionThatCantBeReplayedIsReported` / `AStateDifferenceTheDetailCantNameIsDescribedAsAWhole` / `AMergeCommitIsReported` / `NonHistoryFilesAreIgnored`.
- `DeletingAnInvalidFilePasses` / `AnInvalidFileRemovedBeforeTheTipPasses` / `AnInvalidFileAtTheTipFailsWithTheTipAsLastGood`.
- Rollback: `ARevertedEditPasses` / `ARollbackUndoesAForgedCompaction` / `ARollbackKeepsLaterRuns` / `ARollbackThatDropsANewRunIsReported` / `ARollbackToABadCommitIsReported` / `ARollbackKeepsTheFirstAddOfAReaddedPath` / `DeletingStateOutsideARollbackIsReported` / `AnOversizedReplayIsAMismatch` / `CommitsAfterARollbackAreJudgedAsUsual`.
- `AFileOfANewerMajorStopsWithNewerMajor` / `VerificationStopsAtUpTo` / `AnUpToNotOnTheChainIsRewritten` / `LastGoodIsTheParentOfTheFirstBadCommit` / `MismatchDiagnosticsAreCappedUnlessAll`.
- `RollbackPlanRestoresEditedAndDeletedFilesAndKeepsNewRuns` / `RollbackPlanRemovesInvalidFiles` / `NoRollbackFromABadRoot` (phase 3, with `HistoryRollback`).
- `EachBlobIsParsedOnce` (a counting log; also: no shard blob is read from the log).

**Change files wait for Spec 083.** This spec lands first, so change files, `state.prunedRuns` and `state.changeTotals` don't exist yet. Phase 1 treats `changes/` as history paths (adds allowed, edits and deletes are mismatches) but has no reader for them: every change file counts as valid, and none is a replay candidate (§4.3 step 5); both are `TODO(spec 083)`. `AWrongPrunedRunsIsReported`, `AWrongChangeTotalsIsReported`, `AFoldedChangeFileKeptIsReported`, the change-file case of `ACompactionRebuiltOnANewerTipPasses` and the folded change files of `AnUntouchedHistoryPasses` move to Spec 083 §12.1, which owns those files. `AWrongPrunedBeforeIsReported` covers a wrong `state.json` property meanwhile.

### 13.2 Git (`Xping.History.Tests/Git`)

`GitHistoryLog` against a local bare repo (Spec 011's `TempGitRepo`): `TheChainIsFirstParentOldestFirst` / `BlobIdsMatchGit` (SHA-1 and SHA-256 repos) / `TheVerifierPassesOnARealHistory` (Spec 026's store writes appends and compactions) / `RefreshFetchesOnlyNewCommits` / `APushFromTheCloneIsFastForwardOnly`.

### 13.3 End to end (`Xping.Cli.IntegrationTests/History`)

Spec 041 §11.2's setup: `TempGitRepo`, `FakeProviderAdapter`, a bare repo as the remote, a fixed `TimeProvider`.

- `verify`: `AnUntouchedHistoryExits0` / `AnEditedRunFileExits4WithXPD073AndXPD061` / `NoHistoryIsNothingToVerify` / `OutsideCIIsXPD061AndExit2` / `AFailedFullFetchIsExit2` / `ANewerHistorySaysUpgrade` / `APullRequestMayVerify`.
- `repair`: `RepairRollsBackAndTheNextCompactPasses` (edit a run file, repair, then `compact` with the real verifier folds; until Spec 041 builds `compact`, the test folds with the harness's compaction and runs `history verify` on the result, with a `TODO(spec 041)`) / `ADeletedMetaIsRepaired` (the push is allowed: the pushed commit has `meta.json`) / `NoRollbackToACommitWithoutMeta` (exit 4) / `ADryRunPushesNothing` / `NothingToRepairIsExit0` / `ARecordDuringRepairIsKept` (the test factory appends a run before the first push) / `AnUnrepairableHistoryIsExit4WithXPD074` / `APullRequestRefusesRepair` (XPD056) / `ARejectedTokenIsXPD056AndExit2`.
- `TheExitCodesPageListsCode4` is the existing sync test.

### 13.4 Cost (explicit)

`TheFullVerificationCost` (`Xping.History.Tests/Size/`, explicit, as Spec 006's `TheFullSizeEstimate`): build the one-year history with Spec 006's generator, with a compaction rebuilt over a late run every week, verify it, record the time and peak memory in §10. `TheVerificationCostRuns` (not explicit) runs it at the small scale: the verification passes, every commit is walked and every compaction replayed, rebuilt ones included, and the verifier's `Rebuilt` count equals the generator's: each late run took the step 5 candidate path.

## 14. Code changes

| Where | Change |
|---|---|
| `Xping.History/Verification` | New: §11's verifier, rollback plan, `IHistoryLog`, in-memory log for tests. |
| `Xping.History/Git` | `GitHistoryLog`; `GitHistoryStore.RefreshFullAsync`, `PushFromCloneAsync`, `CommitRollbackAsync`, `BackOffAsync`. |
| `Xping.Cli/Record/RecordRefusals.cs` | The gate's XPD056 messages name the command, so `history repair` reuses them (§6 step 1). |
| `Xping.History/Fold/HistoryCompaction.cs` | `Plan` truncates `now` to whole milliseconds, UTC, before anything else (Spec 006 §7.6). |
| `Xping.Cli/History` | New: `HistoryCommand`, `HistoryVerifyPipeline`, `HistoryRepairPipeline`. |
| `Xping.Cli/XpingApp.cs` | Adds the `history` group. |
| `Xping.Core/ExitCodes.cs`, `docs/reference/exit-codes.md` | 4 `HistoryVerificationFailed`, and a short section for `history verify` and `repair` (§8). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD061 (shared, §9), XPD073, XPD074. |
| `docs/reference/history.md` | "Verifying history" (what is checked, the cost) and "Repairing history" (§12). |
| `docs/reference/commands.md` | Regenerated (Spec 046). |

No new config key or package.

### Out of scope

- Preventing writes: provider setup (Specs 010, 043).
- Signatures: not planned (Q7).
- A local verify of a developer's copy (§3).
- `init`'s templates offering a manual `repair` run (Spec 043; Open points in the breakdown).

## 15. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| Exit code for "failed verification" | New 4 `HistoryVerificationFailed`. 1 is "blocked", 2 "unreadable input", 3 Spec 042's. `compact` uses it too (§8). |
| How compactions are recognised | By content: `state.json` changes. Messages are untrusted (Spec 026 §6.1). |
| How a compaction is checked | Replay `Plan` with the commit's own `compactedAt`, window, retention and producer, compare blob IDs (§4.3). Exact, and no stored shard is read. |
| Which commit a compaction was planned on | Its parent, or an earlier commit with only appends in between, before an eligible or aliased run, newest first (§4.3 step 5). No new field in `state.json`. |
| Stats files of another minor | Compared as models, not bytes (§4.3 step 4), so `record` and `compact` on different minors of one major verify. |
| `now` with sub-millisecond precision | `Plan` truncates it, so the stored `compactedAt` replays exactly (§14). |
| A forged `compactedAt` | Later than the run plus one hour is a mismatch (§4.3 step 2). Earlier is harmless: it only folds and prunes less. |
| After the first mismatch | Keep walking, judging each commit against its parent as stored, so the report lists every bad commit, not one (§4.1). |
| Invalid files | Fail only at the verified commit (§4.4). Deleting one is allowed, so a team can remove it with a plain commit. |
| How a team repairs | A rollback commit, accepted by the verifier (§4.5) and written by `history repair` (§6). No force push, branch protection stays on. The alternatives were a reset (loses every baseline, and needs force-push protection lifted) and an accept-list in `.xping.yml` (a config key that turns verification off for chosen commits). |
| Repair where | In CI with the writer credential, like `compact` (§6). A developer doesn't hold the credential, and the ref is protected against them. |
| Merge commits | A mismatch; judged against the first parent (§4.1). |
| Run file names checked against content | No. A misnamed file is a forged new file, which verification can't catch anyway (§16). |
| Report cap | 10 per commit, 100 in total; `--verbose` lifts it (§7.2). |
| `--format json` | None, as `record` and `compact`. Agents read the exit code and XPD codes. |
| `--local` (verify a developer's copy) | Not in v1 (§3). Spec 026 §7 refuses it, and a repair is checked by `repair` itself before it pushes (§6 step 7). |
| Daily full replay | Kept, with a measured target and a replay-window fallback (§10). |

## 16. Risks

- **A forged new run file passes.** Pushed with the writer credential, it is an append. Only part A (provider setup, Spec 010) prevents it. History never lowers a finding (Spec 004 §8), so it can add evidence, not remove a finding.
- **A careful rewrite passes.** Without Spec 010 T2 (no force push), someone can rewrite the ref into a history that replays. Verification has no memory of yesterday's tip. `compact` checks only that its snapshot is still on the chain (§4.6).
- **A compaction with other settings passes** (§4.3). A `window: 1` compaction loses evidence. It still replays exactly, so the counts stay true.
- **The fold must not change within a major.** The replay runs this CLI's fold on old compactions. A fix that changes the fold's output for the same input would fail every past compaction. Spec 006 §4 now says the fold's output is part of the format: a change needs a new major, or a fold revision in `state.json` that the verifier replays with. That spec decides when it happens. Nothing is released, so it costs nothing today.
- **Cost grows with age** (§10). Measurement built in phase 4, not run yet (FU-084-0001); the replay window is the fallback.
- **Repair races `record`.** Handled by rebuilding on the new tip (§6 step 8). Ten lost races fail the job with XPD074; a re-run starts over.
- **A rollback far back** restores many pruned runs; past Spec 026's read cap, the next `compact` can't read them (§12). Reset instead.

## 17. Conflicts found while writing this spec

- **Spec 041 §8 had its own `HistoryVerification` record.** It now uses this spec's (§11). Spec 041 updated.
- **Spec 041 §10 made XPD061 `compact`-only.** Shared with both commands here (§9). Spec 041 updated.
- **The breakdown's acceptance had "a hand-edited p99 in `stats/`".** Shards hold no p99 (Spec 006 §6.3); the fixture edits a window duration, which changes the p99 Spec 025 derives (§13.1).
- **Spec 006 §11 and Spec 026 §6.6: "no method edits a run file".** A rollback restores bytes a path held before, through `PushFromCloneAsync`. Both updated to name that one exception.
- **Spec 006 §7.6 planned with any `now`.** Sub-millisecond `now` made `compactedAt` differ from the time the plan used, so the replay could disagree on the retention cutoff. `Plan` truncates (§14). Spec 006 updated.
- **Spec 006 §4 didn't say the fold is part of the format.** It does now (§16).
- **Spec 026 had no push of a prebuilt commit.** `RefreshFullAsync` and `PushFromCloneAsync` added (§11). Spec 026 updated; the write credential row names `history repair`.
- **Specs 005 §9–§10 and 008 §5 listed only `record` and `compact` as writers.** `history repair` added: `--history-ref`, `.xping.yml` at `HEAD`, `HistoryWrite`.
- **Spec 041 §4.4 refused an invalid `meta.json` with XPD056, exit 2.** A later edit to `meta.json` is a `meta` mismatch here (exit 4) that `repair` rolls back. `compact` now lets an invalid `meta.json` through to verification, so both commands give exit 4 and the repair hint. Spec 041 updated.
- **Spec 006 §4 allows additive minors, but the replay compares bytes.** Stats files of another minor are compared as models (§4.3 step 4); a minor may add to stats files only what the fold can leave out. Spec 006 updated.
- **Spec 040 §7.2 scoped the GitLab writer credential to the `record` and `compact` jobs.** A manual repair job declares the same environment. Spec 040 updated.
- **A deleted `meta.json` read as "isn't Xping history"** in `record` and `compact` (Specs 040 §4.6, 041 §4.4). They still refuse with exit 2 before any full fetch, but on a ref with `runs/` or `stats/` the message now adds the hint to run `history verify`, which reports a `meta` mismatch, and `history repair`, which restores the file. Specs 040 and 041 updated. Spec 026's `NotHistory` check on push looks at the pushed commit for the rollback (§11), and §3.2 says so.
- **Spec 041 phase 1 owned the shared write gate**, but Spec 041 lands after this spec. `repair` checks `HistoryWrite` itself; Spec 041 phase 1 moves it onto `WriteGate` (Spec 041 §8 updated).
- **The breakdown said complexity S and one command.** The repair command and the rollback rule make it M.
- **The breakdown's dependencies** missed 005, 008 and 040 (`ProviderStage`). Updated.
- Spec 087 (README badge): no rule change. §2 names `badge/` as an ignored path; a badge-only commit is in the `Other` class (§4.2). Spec 087 §13.3's `ABadgeOnlyCommitVerifies` tests it.

## 18. Implementation phases

Built on `feat/spec-084-history-verify` off `main`, one branch per phase (`phase/spec-084-history-verify/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §13 | Depends on |
|---|---|---|---|---|
| 1. Verifier | `1-verifier` | §4, §11's `Xping.History/Verification` but `HistoryRollback`, the in-memory log, `Plan`'s truncation, XPD073 (`MismatchDiagnostics` needs it). | §13.1 but the `RollbackPlan…` tests and those that move to Spec 083 (§13.1). | — (Spec 006 [done]) |
| 2. Verify command | `2-verify` | `GitHistoryLog`, §5, §7.1, §7.2's output, §8 for `verify`, exit code 4, XPD061 shared, the docs' "Verifying history". | §13.2 except the store methods; §13.3 `verify`. | 1 (Spec 026 phase 2, Spec 040 merged [`ProviderStage`]) |
| 3. Repair | `3-repair` | §6, §7.3, `HistoryRollback`, the store methods and the `NotHistory` exemption, XPD074, "Repairing history". | §13.1's `RollbackPlan…` tests; the rest of §13.2 and §13.3. | 2 |
| 4. Cost | `4-cost` | §10's measurement, recorded here; the replay window only if the target is missed. | §13.4. | 2 |

Spec 041 builds on this spec once it is on `main` (its `depends_on` lists 084), so nothing here waits for Spec 041. The feature branch merges into `main` after phase 4.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
