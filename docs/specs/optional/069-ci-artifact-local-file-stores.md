---
spec: "069"
status: on-hold
depends_on: ["005", "006", "008", "026", "038", "039", "040", "041", "043", "052", "083", "084"]
---

# Spec 069: CiArtifact & LocalFile History Stores

> **On hold (2026-12-03): optional.** It is optional (work-breakdown section 7) and waits on demand or a decision, not on build work (PR #138). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §5; Q7, Q14, Q15, Q24). This file says exactly what to build. Optional: built by demand after about 10 active teams (milestone M6).
> Contract: two new values of `history.store` and the key `history.path` in `.xping.yml` (§4), the history bundle file (§5), and what each command does with it (§8). Code: `BundleHistoryStore` in `Xping.History/Bundle` (an `IHistoryStore`, Spec 006 §11), the shared full-history interface `IFullHistoryStore` (§7.3), a checkpoint start for Spec 084's verifier (§7.2), and store selection in the CLI's `HistoryStores` (Spec 026 §7).
> One new diagnostic: XPD089 `HistoryFileMissing` (warning or info, §10). One new `HistoryStoreFailure` value, `Damaged` (§5.5). New messages for XPD042, XPD056 and XPD059. One new option, `--new-history`, on `record` and `backfill` (§8.2). No new exit code or package. Two additive config keys (Spec 005 §6.4) and their schema entries. **Xping downloads and uploads nothing**: the CI's own cache or artifact steps move the file, and Xping reads and writes a local path, so neither AGENTS.md's outbound rule nor Spec 055 O1 is touched.

## 1. Summary

The git store (Spec 026) needs a branch the job can push with a writer credential. Some teams can't have one: a policy forbids a non-human token that pushes, every branch is under a push rule the token can't pass. This spec gives them history without a pushed ref:

- **`ciArtifact`**: the history is one file in the job's workspace. The CI's own steps restore it before Xping runs and keep it after (GitHub's cache, an Azure DevOps pipeline artifact). Xping reads and replaces a local file.
- **`localFile`**: the history is one file on a disk that outlives the job (a self-hosted runner's persistent volume). Xping locks it while it writes.

Both keep the same thing in the same form: **a git bundle** of the Spec 006 tree as a short commit chain (§5). That choice keeps everything downstream unchanged. Readers, `record`, `compact`, `backfill`, `stats` and `history verify` and `repair` work on a local bare repo unpacked from the bundle with the git store's own plumbing, and Spec 084's replay still checks the latest compaction (§7). The chain is cut at each compaction to the one before it (§5.3), so the file stays bounded by `history.retainDays`, not by the history's age.

Rules of thumb: **the CI moves the file, Xping reads a path** (as Specs 051, 068, 082). **Only default-branch runs write** (Q7), whatever the store. **A missing file is said out loud** (XPD089): with these stores it can mean an expired artifact, not a first run. **One writer at a time**: Xping enforces it for `localFile`; for `ciArtifact` the CI must (§6).

## 2. Conventions

As Spec 006 §2 and Spec 026 §2. Also:

| Term | Meaning |
|---|---|
| File store | A `ciArtifact` or `localFile` store: a `BundleHistoryStore` over `history.path`. |
| History file | The file at `history.path`: a git bundle (§5). |
| Work repo | A bare repo in the temp folder (`xping-bundle-<random>`), unpacked from the history file, owned by one store instance and deleted on `DisposeAsync`, as Spec 026 §2's temp repo. |
| Checkpoint | The root commit of the chain in a history file: a commit without parent whose tree is a whole history state (§5.3). |
| Lock file | `<history.path>.lock`, beside the history file (§6.1). |

## 3. Who it is for, and what it costs

| | `git` (Spec 026) | `ciArtifact` | `localFile` |
|---|---|---|---|
| Needs | A branch the writer credential can push | The CI's cache or artifact steps | A disk every writing and reading runner mounts at one path |
| Writer credential | `XPING_HISTORY_TOKEN` | None | None |
| Who can change history | Holders of the writer credential (Spec 010 protects the ref) | Whoever can save that cache or artifact from the default branch (§9.1) | Whoever can write the disk (§9.1) |
| Concurrent writers | Retried pushes (Spec 026 §6.4) | Serialized by the CI, else a run can be lost (§6.2) | Lock file (§6.1) |
| Lifetime | Forever | The provider's cache or artifact retention (§9.3) | The disk's |
| `history verify` | Every compaction ever (Spec 084) | The latest compaction and every append since (§7.2) | Same as `ciArtifact` |
| Providers in `init` | All | GitHub, Azure DevOps (GitLab is O1) | All (self-hosted runners) |

`git` stays the default and the recommendation. These stores are for teams that can't use it.

## 4. Configuration (Spec 005 §6.4)

```yaml
history:
  store: ciArtifact                       # git (default) | ciArtifact | localFile
  path: .xping/history/xping-history.bundle
  retainDays: 14
```

| Key | Type | Default | Meaning |
|---|---|---|---|
| `store` | `git \| ciArtifact \| localFile` | `git` | Which `IHistoryStore` the commands open (§8). |
| `path` | string, 1–1024 characters | absent | The history file. Required for `ciArtifact` and `localFile`, an error with `git`. `ciArtifact`: relative to the repo root (`/`-separated, no `..` segment, no leading `/`), or fully qualified. `localFile`: fully qualified only (`Path.IsPathFullyQualified`), since a relative path would land in the per-job workspace. |

Load-time checks, each XPD009 at the key's position (Spec 005 §8): `path` missing or present against `store`; a `localFile` path that isn't fully qualified; a `ciArtifact` path with a `..` segment; and `ref` written explicitly with a file store (`history.ref 'x' applies only to store git`), since a file store keeps one fixed ref inside the bundle (§5.1). `--history-ref` on a command whose config names a file store is XPD009 too, exit 2, after the config is read (Spec 005 §9: options are checked like file values; this one can only be checked against the file).

`history` is read from the base side on PRs (Spec 005 §10), so a PR can't switch the store or its path for its own check. Adding the keys is additive (Spec 005 §5): written into `1.0` if built before the first release, else a minor bump of the config schema.

`init` writes `retainDays: 14` with a file store (§9.4): retained run files only serve verification and `stats`, and each one is in the file every job moves.

## 5. The history file

### 5.1 Format

A git bundle, version 2, SHA-1 objects (the work repo is created with `--object-format=sha1`, so a runner's `GIT_DEFAULT_HASH` or `init.defaultObjectFormat` can't change it), with:

- exactly one ref, `refs/heads/xping-history`;
- no prerequisites: every object of the chain is in the file (`git bundle create` from the work repo's ref, which has no shallow boundary);
- the Spec 006 files in its commits' trees, as on the history branch, with Spec 026 §6.1's commit identity and messages.

A bundle and not a folder: one file is what a cache or artifact step moves best, the pack keeps git's compression and deltas (Spec 006 §13), and git checks its integrity on read. Not a copy of a bare repo either: a repo folder carries `config` and `hooks/`, which git would honour when Xping runs in it; a bundle is data only.

### 5.2 Reading (`Open`)

1. **Copy.** Open the history file once (`FileShare.ReadWrite | FileShare.Delete`, so a writer can move over it, on Windows too), check its size on that handle (over 2 GiB → damaged, §5.5), and copy it into the work folder as `history.bundle`. Absent → "no history" (§8, XPD089). Every later step reads the copy, so the checks and the fetch see the same bytes whatever a writer does meanwhile.
2. `git init --bare --object-format=sha1` the work repo, with Spec 026 §5.1's config except the remote and partial-clone lines.
3. In the work repo: `git bundle list-heads history.bundle` must print exactly one line, for `refs/heads/xping-history`; `git bundle verify history.bundle` (which needs a repository) must pass and list no prerequisites. The copy's first line, read in .NET, must be `# v2 git bundle` (version 2 has no other object format than SHA-1), and every object ID `list-heads` prints must be 40 hex digits. Else damaged.
4. `git fetch --no-tags --no-write-fetch-head history.bundle +refs/heads/xping-history:refs/heads/xping-history` through `GitRunner` with Spec 026 §4.3's environment rules. The `+` because a refresh after another writer's cut (§5.3) is not a fast-forward. Then `git fsck --strict --no-dangling` over the work repo: run by Xping, not left to `fetch.fsckObjects`, which a fetch from a bundle doesn't honour on every git version since Spec 011's 2.30 floor. A failure is damaged. Every blob is now local: no lazy fetch, no batch fetch.
5. Snapshots, listing and reading as Spec 026 §5.2 step 4, §5.3 (the same tree caps and 64 MiB per blob, 512 MiB per `ReadManyAsync`) and §5.4, minus the fetches.

The file is read once per store instance; a snapshot is pinned to its commit.

### 5.3 Writing and the checkpoint

Every write, under the lock (§6.1):

1. **Refresh.** Copy the file again (§5.2 step 1); if its tip differs from the work repo's ref, check and fetch it (§5.2 steps 3–4, forced, so a cut chain replaces the old one). Another writer landed. The file now missing or damaged, after `Open` read it, → `HistoryStoreFailure.Damaged` (§5.5): the store never rewrites a file that vanished under it.
2. **Commit.** Build the commit with Spec 026 §6.1 steps 2–5 on the work repo's tip: the same `NotHistory` check, blob writes, `mktree`, `commit-tree`. No push. Append results as Spec 026 §6.2 (`AlreadyExists` against the refreshed tip). A compaction checks `stats` against `basedOn` as Spec 026 §6.5 step 2 (`Conflict`).
3. **Cut, after a compaction only.** Let S be `basedOn` and Δ the compaction's changes. The new chain is:
   - K, the checkpoint: `commit-tree <tree of S>` without parent, message `xping checkpoint [skip ci]`;
   - C′: the compaction, Δ applied to S's tree, parent K, message `xping compact [skip ci]`;
   - A′, only when appends landed after S: one commit adding every `runs/` and `changes/` file the tip has and S hadn't, and deleting the invalid ones those appends deleted, message `xping record: <n> run files [skip ci]`.
   The ref moves to the last of them. Spec 084's replay of C′ from K is then exact (its §4.3 step 3), and the commits before S are dropped.
4. **Write.** `git bundle create out.bundle refs/heads/xping-history` and `git bundle verify out.bundle` in the work folder, so git never names a path outside it. Over 2 GiB → this write throws `HistoryWriteException` (Spec 006 §9.3's size error; the file on disk is still good, so not `Damaged`), which every write command already maps to XPD056 ``History file would be over 2 GiB; lower history.retainDays.``, exit 2, and the file is left as it was. Else .NET copies it to `<dir>/.<name>.tmp-<random>` beside the history file (one file system, so the move is atomic), flushes it to disk (`FileStream.Flush(true)`), then replaces the history file: `File.Move(tmp, path, overwrite: true)`, atomic on one file system. `localFile` first copies the current file to `<path>.prev` (§9.2). Temp files of crashed writers older than a day are deleted in this step.
5. A failure before step 4's move leaves the history file as it was.

So a history file holds, at most: the checkpoint's tree, the latest compaction's changes and the appends since. Its size follows `retainDays` and the window, not the history's age (§11).

### 5.4 Writes per command

`AppendRunsAsync` is one write (one bundle) per call, including Spec 052's 500-file batches. `record` makes one; `backfill` one per batch. `CommitCompactionAsync` is one. Spec 084's repair push is one (§7.3).

**Output paths** (Spec 087 §6.3). Both stores implement the `AppendRunsAsync` overload with `outputs` and output writes in `CommitCompactionAsync`, as Spec 006 §11 requires, so the shared contract suite passes. Outputs go into the bundle like other files, replacing the tip's entry as Spec 026 §6.1 step 4 does. `record` and `compact` never pass outputs to these stores: Spec 087 §6 skips the badge stage for them, because a bundle has no URL a README could use.

### 5.5 Damaged files

A file that is too large, isn't a bundle, has prerequisites or another ref, or fails `fsck` is **damaged**. Readers treat it as history unavailable (XPD042, reason named). Writers refuse to replace it with a new failure value, `HistoryStoreFailure.Damaged`, mapped to XPD056 and exit 2 by every write command (§8). Not `Unreadable`: Specs 040 §6, 041 §6.3 and 052 §4.8 map that to a transient exit 0 ("the next run retries"), which would hide damage that never heals. Writing a fresh history over a damaged one would destroy the lifetime counters silently. The message says how to recover: restore an earlier artifact, or `<path>.prev` for `localFile`, or delete the file to start again.

## 6. Concurrency

### 6.1 `localFile`: the lock

Every write opens the lock file with `FileMode.OpenOrCreate`, `FileShare.None` and holds it from §5.3 step 1 to the end of step 4. .NET maps `FileShare.None` to `flock(LOCK_EX)` on Unix and a share-mode lock on Windows; both are released when the process dies, so a crashed writer leaves no stale lock. Busy → wait with Spec 026 §6.4's capped, jittered back-off through the injected delay, up to 10 minutes (each write holds it for seconds: a bundle of §11's size), then `HistoryStoreFailure.Timeout` (`record`: XPD059, exit 0).

Readers take no lock. The history file is only ever replaced whole by a move, so a reader opening it sees the old or the new file. Readers hold it only while copying it (§5.2 step 1), with share flags that let a writer move over it on Windows; git never opens the history file itself.

The disk must give `flock` and atomic replace across every runner that mounts it. A local disk does; NFS v4 and SMB usually do (*expected; check 4*). `docs/reference/history.md` says a network file system needs both and lists what phase 3 checked.

`ciArtifact` takes the same lock, which costs nothing and serializes two Xping processes in one job; it can't serialize jobs on other machines.

### 6.2 `ciArtifact`: the CI serializes

Two default-branch jobs that restore the same file and both write would each replace the other's work when the CI keeps "the latest" copy: one job's runs would be lost, and nothing in the file could show it. So the pipeline must let one writing job (`record`, `compact`, `backfill`, `history repair`) run at a time, from its restore step to its save step. `init` writes it (§9.4):

| Provider | How | What happens to a burst |
|---|---|---|
| GitHub | Job-level `concurrency: { group: xping-history-write, cancel-in-progress: false }` on every writing job (`record`, `compact`, `backfill`, `history repair`) | GitHub keeps one pending job per group and **cancels** an older pending one when a newer joins (Spec 043 §7.2). When a third writing job joins while one runs and one waits, the waiting one is cancelled: two pushes close together plus the daily `compact`, or three pushes, can lose a `record`. The cancelled job shows in the run; its session artifacts stay for Spec 055's backfill. O2. |
| Azure DevOps | `lockBehavior: sequential` on the pipeline and an Exclusive Lock check on the `xping-history` variable group, which only the write stages reference (*expected; check 2*) | Queued, none dropped. |
| GitLab | Not offered (O1) | |

A writer can't detect a lost update afterwards: the next file is a consistent history without it. This is why `ciArtifact` is second choice to `git` and `localFile`.

## 7. Integrity

### 7.1 What still holds

- **Never lowers a finding** (Q7 part D, Spec 004): unchanged. A forged history can only add evidence.
- **Only default-branch runs write** through Xping (§8.1). The CI decides who else can write the file (§9.1).
- **Append-only between compactions**, and **the latest compaction matches the fold**: `history verify` checks both on the file's chain (§7.2), and `compact` runs it before every compaction (Spec 041 §4.5), as for git.

### 7.2 Verification from a checkpoint

Spec 084 walks the first-parent chain from its root and requires the first commit to add `meta.json` as an append (§4.2 there). A file store's root is a checkpoint (§5.3), which also holds `stats/`. So `HistoryVerifier.VerifyAsync` gains a start mode:

```csharp
public enum HistoryChainStart { Root, Checkpoint }   // Root: Spec 084 as written (git store)
```

With `Checkpoint`, the root commit's tree is taken as given: it isn't classed (Spec 084 §4.2) and can't be a mismatch, except that it must hold a `meta.json` (`meta` mismatch otherwise). Every later commit is judged as Spec 084 says, so the latest compaction is replayed from the checkpoint, and every append since is checked. The format check at the verified commit (Spec 084 §4.4) covers the checkpoint's files that are still there. When the checkpoint holds a valid `meta.json`, `LastGood` is never `null`: the root is good, so a rollback (Spec 084 §4.5) can always target it. Without one, the root is a mismatch, `LastGood` is `null`, and `repair` refuses (reset), as Spec 084 §6 step 5.

Only `BundleHistoryStore` passes `Checkpoint`; the git store keeps `Root`, so a forged orphan commit on a history branch stays a mismatch.

**What this covers, and doesn't.** Each compaction is replayed once, by the next `compact`, before the chain is cut past it, so a forged compaction is caught the next morning, as with git. What no check can catch is a **whole new file** that is consistent in itself: the git store relies on branch protection against force pushes for that (Spec 010 T2), and a cache or artifact has no such protection. Spec 084 §16 already notes that a careful rewrite passes a full replay too; here it needs only write access to the cache or artifact. O3.

### 7.3 `IFullHistoryStore`

`compact`, `history verify` and `history repair` use the git store's full-history members (Spec 084 §11). They move into one interface, implemented by both stores:

```csharp
namespace Xping.History.Stores;

public interface IFullHistoryStore : IHistoryStore
{
    HistoryChainStart ChainStart { get; }
    Task<GitHistoryClone?> FetchFullAsync(CancellationToken cancellationToken);                       // null: no history
    Task<GitHistoryClone?> RefreshFullAsync(GitHistoryClone clone, CancellationToken cancellationToken);
    Task<bool> PushFromCloneAsync(GitHistoryClone clone, string commit, CancellationToken cancellationToken);
}
```

For `BundleHistoryStore`: `FetchFullAsync` returns the work repo itself (it already holds every object) and its tip; `RefreshFullAsync` copies, checks and force-fetches the file again (§5.2 steps 1, 3–4) into it, `null` when the file is gone; `PushFromCloneAsync` takes the lock, returns `false` when the file's tip is no longer `clone.Tip` (Spec 084 §6 step 8 then refreshes and rebuilds), else writes the bundle with `commit` as the tip, no cut (§5.3 step 4). A lock timeout throws `HistoryStoreException` (`Timeout`) and a missing or damaged file `Damaged`; Spec 084 §6 step 8 maps both to XPD074, exit 2, never to a retry. `GitHistoryClone` moves to `Xping.History.Stores` with the interface. `IHistoryLog` over the work repo is Spec 084's `GitHistoryLog` unchanged.

## 8. Commands

`HistoryStores` (Spec 026 §7) stays the one place that opens a store. It reads `history.store` and builds `GitHistoryStore` or `BundleHistoryStore.Open(git, kind, fullPath, options)`; `history.path` is resolved against the repo root.

### 8.1 The write gate

Spec 008 §5's `HistoryWrite` requires `XPING_HISTORY_TOKEN` and, before it, `RepositoryOnProvider`; both are the git store's needs. The gate runs before the config is read (Spec 040 §4.2), when the store isn't known yet. So it splits:

1. **Before config** (`WriteGate.Check`, Spec 041 §8): only the branch part: `IsDefaultBranchRun` must be `true` (`false` → `NotDefaultBranch`, `null` → `DefaultBranchUnknown`), with Spec 040 §5's messages. A PR job still exits 2 on the first line.
2. **After config**, in `OpenForWrite`: `git` → the rest of `HistoryWrite` (`UnsupportedRepository`, `NoToken`) as today. File stores need nothing more. (An Azure DevOps pipeline building a repo outside Azure Repos still gets no history: without API lookups its default branch is unknown, Spec 008 §6, so step 1 refuses it with `DefaultBranchUnknown`.)

No context → writes refused, every store (nothing outside CI writes history).

### 8.2 Per command

| Command | File store behaviour |
|---|---|
| `check` (Spec 038) | Reads the file. Missing → no history (`inputs.history.state: missing`) and XPD089 info. Damaged → XPD042, `unreadable`. The history stage's budget is unchanged (§11). |
| `check --local` (Spec 039) | Reads the file at `history.path` if it exists, never locked or written. Missing → XPD089 info, replacing XPD055 (whose fetch command is git's), hint: ``download the history artifact to `<path>` to use history locally``. |
| `record` (Spec 040) | Gate (§8.1), then write as §5.3. Missing file: `localFile` → XPD089 warning, then a new history (`meta.json` by the first append, Spec 006 §11). `ciArtifact` → a new history only with `--new-history`; without it, XPD089 as an error and XPD056 (``No history file at `<path>`; record writes a new history only with --new-history.``), exit 2 (§9.3, O5). `localFile` whose parent folder doesn't exist → XPD056 (``History folder `<dir>` doesn't exist; is the disk mounted on this runner?``), exit 2. `ciArtifact` creates the folder. Lock timeout → XPD059 (``…the history file stayed locked for 10 minutes…``), exit 0. |
| `compact` (Spec 041) | Gate, open, verify (§7.2) up to the snapshot, plan, commit with the cut. Missing → XPD089 (warning for `localFile`, error for `ciArtifact`) and ``No history at `<path>` yet; nothing to compact.``; exit 0 for `localFile`, exit 2 for `ciArtifact`: a scheduled compaction that finds nothing means the restore failed or the copy expired. `Conflict` as Spec 041 §4.7. |
| `backfill` (Spec 052) | As `record`, one write per batch, `--new-history` included. XPD089 is info for `localFile` (adoption usually starts with no file). |
| `history verify` (Spec 084) | Runs in CI **and outside it**: a file holds the whole chain, unlike a shallow local ref (Spec 084 §3's reason for refusing). Missing → ``No history at `<path>`; nothing to verify.``, exit 0, with XPD089 info. |
| `history repair` (Spec 084) | As for git, where `compact` may run; the push is §7.3's. |
| `stats` (Spec 083) | Reads the file at `history.path` (Spec 083 §4.2's local read). Missing → XPD071, exit 2, with the download hint. |

Run messages name the store instead of the ref: `<path>` where git messages say `` `<ref>` ``.

## 9. Trust, PR jobs, retention, setup

### 9.1 Who can write

- **`ciArtifact` on GitHub (cache).** A cache saved on the default branch can be restored by every branch and PR; a cache saved by a PR run is visible only to that PR (GitHub's cache scoping). So PRs can't change what default-branch jobs read, with one exception GitHub documents: `pull_request_target` and `workflow_run` workflows run in the default branch's cache scope, so one that runs PR code can save an `xping-history-*` entry that `record` restores. `history.md` says such workflows must not run PR code (GitHub's own advice) and names this path; O3 covers it. A PR's own workflow can save a cache for its own later runs and so feed its own `check` a forged history: the PR controls that workflow anyway, and history never lowers a finding.
- **`ciArtifact` on Azure DevOps (artifact).** The download takes the latest run of this pipeline **on the default branch**; PR runs (`refs/pull/…`) publish under other branches and are never picked.
- **`localFile`.** Any job on a runner that mounts the disk with write access can write it, Xping or not. A persistent self-hosted runner that runs PR code is already a hole (GitHub and GitLab say not to); `docs/reference/history.md` says to mount the folder read-only on runners that run PR jobs, and writable only on the runner pool of the default-branch jobs.

### 9.2 Read-only access for PR jobs

Xping never writes from a PR (§8.1). The templates also give PR jobs no way to save: on GitHub `check` uses `actions/cache/restore` only, never `save`; on Azure DevOps the `check` job downloads and publishes nothing. `localFile` readers take no lock (§6.1), so a read-only mount works.

`localFile` also keeps `<path>.prev`, the file before the last write: a damaged file (a full disk, a bad restore) can be put back by hand without losing more than one write.

### 9.3 Retention and expiry

The history is lost if the provider deletes the last copy. Xping can't see that happen; it sees only a missing file, and says so (XPD089, warning on writes).

| Provider | Store | Expiry | What keeps it alive |
|---|---|---|---|
| GitHub | `actions/cache` | Evicted after 7 days without access; 10 GB per repo, oldest-accessed first (*expected; check 1*) | `compact` restores it daily (Spec 041 §7) and every PR `check` restores it. Old entries (one per write) are never restored again, so they are the ones evicted. GitHub disables schedules in a repo idle for 60 days. |
| Azure DevOps | Pipeline artifact | The run's retention (default 30 days, project setting) | Every `record` and the daily `compact` publish a new one. A project retaining fewer days than its longest idle period loses it. |
| Any | `localFile` | The disk | Backups are the team's. |

A missing file is XPD089, with §8.2's severities. When a history is started (`localFile` `record` or `backfill`, or `--new-history`), its message is ``No history file at `<path>`; starting a new history. If history existed before, the CI's copy expired or the restore step failed.`` `history.md` lists the provider limits above and the fix: restore an older copy (GitHub keeps older cache entries until evicted; Azure DevOps older runs' artifacts) by hand.

### 9.4 Setup (`init`, Spec 043)

`init --history-store git|ciArtifact|localFile` (default `git`) and `--history-path <path>` (required for `localFile`; with `ciArtifact` refused, exit 64, so the templates' paths and `history.path` can't drift apart). With a file store, `init` writes the `history` section of §4 and changes only the history steps of Spec 043 §7's layout:

- **GitHub, `ciArtifact`.** `record` and `compact`: `actions/cache/restore` before `xping` with `path: .xping/history`, `key: xping-history-${{ github.run_id }}-${{ github.run_attempt }}`, `restore-keys: xping-history-` (the newest entry), then `actions/cache/save` with the same path and key, only when the file exists and its `hashFiles('.xping/history/*.bundle')` differs from the value a step took right after the restore (no new entry for a run that changed nothing: about 40 MB each, §11, against the repo's 10 GB). `record` passes `--new-history` only when a `workflow_dispatch` input `new-history` is `true`; the setup steps say to run it so once (§9.3). The job-level `concurrency` of §6.2. No `environment` and no `XPING_HISTORY_TOKEN`. `check`: `actions/cache/restore` only. `actions/checkout`'s default `clean: true` removes a stale `.xping/` on self-hosted runners first.
- **Azure DevOps, `ciArtifact`.** The compact schedule moves into `xping.yml` as a `Compact` stage (`dependsOn: []`, `condition: eq(variables['Build.Reason'], 'Schedule')`), because `latestFromBranch` reads one pipeline's runs. The `Test` and `Record` stages gain `ne(variables['Build.Reason'], 'Schedule')`, so the schedule runs no tests and records nothing. `Record` and `Compact`: `DownloadPipelineArtifact@2` with `source: specific`, this project and pipeline, `runVersion: latestFromBranch`, `runBranch: refs/heads/<default>`, `tags: xping-history` (only runs that published it: a run whose download or `xping` failed publishes nothing and so is skipped, instead of making every later run find nothing), `allowPartiallySucceededBuilds: true`, `allowFailedBuilds: true` (a red test run's record must count), `artifact: xping-history`, `path: $(Build.SourcesDirectory)/.xping/history` (`history.path` is resolved against the repo root, not `$(Pipeline.Workspace)`), `continueOnError: true` (none yet; a real failure then reaches Xping as a missing file, which is exit 2 without `--new-history`); `--new-history` from a `newHistory` runtime parameter, default `false`; then `xping`; then `PublishPipelineArtifact` of `.xping/history` as `xping-history` when the file exists, `condition: succeededOrFailed()`, and after it `##vso[build.addbuildtag]xping-history`. §6.2's lock. `check` downloads the same way and publishes nothing. `checkout: self` with `clean: true`.
- **`backfill` and `history repair` jobs** (Spec 052 §9, `history.md`): the same restore, save and concurrency as `record` on GitHub. On Azure DevOps they must be stages of `xping.yml`, as `Compact`, because `latestFromBranch` reads only that pipeline's runs: `Backfill` and `Repair` stages, `dependsOn: []`, each run only when its runtime parameter is set (manual runs), with `Record`'s download, publish, tag and lock. `Test` and `Record` are skipped when either parameter is set, so one run never has two writing stages (artifact names are unique per run). `history.md` shows both.
- **`localFile`, every provider.** No restore or save step. Write jobs and `check` run on the self-hosted pool that mounts the disk; the setup steps (Spec 043 §10) say how to mount it per §9.1.
- **GitLab `ciArtifact`**: refused by `init` (exit 64, ``ciArtifact isn't available on GitLab yet; use git or localFile``) until O1 is settled.

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| **XPD089** | `HistoryFileMissing` | error in `record`, `compact` and `backfill` with `ciArtifact` (warning in `record` and `backfill` with `--new-history`); warning in `record` and `compact` with `localFile`; info in `check`, `check --local`, `history verify`, and `backfill` with `localFile` | A file store's history file doesn't exist. Names the path and the store, with the hint of §9.3 (writes) or §8.2 (local reads). Not raised by `stats`, whose XPD071 already stops it. |

Existing codes with new messages: XPD042 (damaged file, §5.5), XPD056 (damaged file on a write, `HistoryStoreFailure.Damaged`; `localFile` folder missing), XPD059 (lock timeout), XPD009 (`path`, `ref`, `--history-ref` against the store, §4). All go to `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md` when built.

## 11. Size and time

Spec 006 §12's scenario (5 000 tests × 3 environments, 30 runs a weekday) with `retainDays: 14`: shards ~9 MB packed, retained runs ~1.2 MB packed per day, so the checkpoint tree is ~26 MB; the latest compaction adds its changed shards (~9 MB at most) and a day or two of appends (~3 MB). **A history file of about 40 MB** to move per job. A team ten times smaller moves a few MB. At the default `retainDays: 90`, ~120 MB: `init` writes 14 (§4).

`check` pays to unpack it (`git fetch` from the file, `index-pack` with `fsck`) before reading. Target: **≤ 3 s p95** for open plus Spec 006 §12's `check` read, inside Q24's 7 s history stage; the CI's restore step is outside the 30 s budget (Q24: download excluded). Phase 1 measures both with Spec 006's generator at `retainDays` 14 and 90 and records them here. If it misses, the fallback is the same as Spec 006 §12's: a shorter `retainDays`.

## 12. Tests

- Store (`Xping.History.Tests/Bundle`): `HistoryStoreContract` (Spec 006 §14) run against `BundleHistoryStore` for both kinds, `ConcurrentAppendsAllLand` included (processes simulated by separate instances over one path) / `AMissingFileIsNoHistory` / `TheFirstAppendWritesABundleWithMeta` / theory `ADamagedFileIsRefused` (not a bundle, two refs, another ref name, prerequisites, a corrupt object, over the size cap) / `AWriteNeverReplacesADamagedFile` / `AFailedWriteLeavesTheFileAsItWas` (failure injected before the move) / `AWriterRefreshesWhenTheFileMoved` / `ACompactionCutsTheChainToItsBase` (chain is K → C′) / `AppendsAfterTheBaseSurviveTheCut` (A′) / `ACompactionAfterAnotherConflicts` / `TheLockWaitsThenTimesOut` (injected delay) / `ACrashedWriterLeavesNoLock` (a child process killed while holding it) / `ReadersDontLock` / `PrevKeepsTheFormerFile` (`localFile`) / `OldTempFilesAreCleanedUp` / `NoGitCallLeavesTheTempFolder` (every `GitRunner` call's working directory and arguments; git never opens the history file itself) / `AWriterMovesOverAFileBeingRead` (Windows share flags) / `RefreshAfterACutReplacesTheChain` / `RefreshFullSeesAnotherWritersFile` / `ASha256DefaultDoesntChangeTheFormat` (`GIT_DEFAULT_HASH=sha256`) / `TheFileSizeFollowsRetentionNotAge` (a year of the small generator: size flat after the first `retainDays`). The contract suite includes Spec 087 §13.1's output-path tests; `AFileStoreWritesNoBadge` (Spec 087 §13.2) checks that `record` passes none.
- Verifier (`Xping.History.Tests/Verification`): `ACheckpointRootIsTrusted` / `ACheckpointWithoutMetaIsAMismatch` / `TheCompactionAfterACheckpointIsReplayed` / `AForgedCompactionAfterACheckpointFails` / `AnEditedRunAfterACheckpointFails` / `ARollbackToTheCheckpointRepairs` / `TheGitStoreStillRefusesARootWithStats` (`Root` mode).
- Config (`Xping.Core.Tests/Config`): theory `StoreAndPathMustAgree` / `ALocalFilePathMustBeFullyQualified` / `AnArtifactPathCantLeaveTheRepo` / `AnExplicitRefWithAFileStoreIsAnError` / `HistoryComesFromBaseOnAPullRequest`.
- CLI (`Xping.Cli.Tests`): `TheGateRefusesAPullRequestBeforeConfig` / `AFileStoreNeedsNoWriterToken` / `AGitStoreStillNeedsTheToken` / `UnsupportedRepositoryOnlyMattersForGit` / `HistoryRefOptionWithAFileStoreIsXPD009` / `CheckWithoutAFileIsXPD089Info` / `LocalFileRecordWithoutAFileIsXPD089Warning` / `CiArtifactRecordWithoutAFileIsExit2` / `NewHistoryStartsOne` / `ABundleOver2GiBIsNotWritten` / `RecordOnADamagedFileIsExit2` / `CompactAndBackfillOnADamagedFileAreExit2` / `AMissingLocalFolderIsExit2` / `LockTimeoutIsXPD059` / `VerifyRunsOutsideCiForAFileStore` / `StatsReadsTheFile`.
- End to end (`Xping.Cli.IntegrationTests/History`): a temp repo and history file through `record` ×3, `compact` (fixed clock past the settle time), `record`, `history verify`, `check --provider none` with history evidence; a hand-edited run file between them → `verify` exit 4, `repair` exit 0, `verify` exit 0.
- Templates (`Xping.Cli.Tests/Init`): golden files for GitHub and Azure DevOps `ciArtifact` and `localFile`; the Azure DevOps schedule runs only `Compact`; the Azure DevOps download path is the publish path; `--history-path` with `ciArtifact` refused; the GitHub restore and save steps on `record` and `compact` only, `check` restore only; the Azure DevOps `Compact` stage in `xping.yml`; GitLab `ciArtifact` refused.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.History/Bundle/` | New: `BundleHistoryStore` (`IFullHistoryStore`, `IAsyncDisposable`), `BundleHistoryStoreOptions` (kind, path, producer, clock, delay, jitter), `HistoryFileLock`, `BundleStoreKind` (`CiArtifact`, `LocalFile`). Not a revival of the `HistoryStoreKind` Spec 006 deleted: the git store has no kind value. Output paths in append and compaction (§5.4, Spec 087 §6.3). |
| `Xping.History/Git/` (Spec 026) | The commit builder of §6.1 steps 2–5 and the §6.5 `stats` check become an internal shared class used by both stores. `GitHistoryStore` implements `IFullHistoryStore` (`ChainStart = Root`). `HistoryStoreFailure` gains `Damaged` (§5.5); Specs 040 §6, 041 §6.3, 052 §4.8 and 084 §6 map it to XPD056, exit 2, updated in the same PR. |
| `Xping.History/Stores/` | `IFullHistoryStore`, `GitHistoryClone` moved here (§7.3). |
| `Xping.History/Verification/` (Spec 084) | `HistoryChainStart`; `VerifyAsync` and `HistoryRollback.PlanAsync` take it (§7.2). |
| `Xping.Core/Config` (Spec 005), `schema/config.schema.json` | `history.store`, `history.path`, their checks (§4); Spec 005 §6.4, §6 example and `ConfigPrecedence` (`--history-ref` against the store) updated in the same PR. |
| `Xping.Cli/History/HistoryStores`, `Xping.Cli/Pipeline/WriteGate` | Store selection (§8); the gate split (§8.1). Specs 008 §5, 026 §7, 040 §4.2 and §5, 041 §4.2, 084 §5 step 1 and §6 step 1 updated in the same PR. |
| `Xping.Cli` commands | §8.2's behaviours and messages; Specs 038, 039, 041, 052, 083, 084 updated where they say "ref" for a file store's path. |
| `Xping.Cli/Init` (Spec 043) | `--history-store`, `--history-path`, §9.4's templates; Spec 043 §3, §7, §8, §10 updated. |
| `Xping.Core/Diagnostics`, `docs/reference/diagnostics.md` | XPD089; the new messages of §10. |
| `docs/reference/history.md` | "Stores": §3's table, §9's trust, retention and recovery, the mount advice, phase 3's check results. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Xping downloading or uploading anything (§1). No object-storage store (S3, Azure Blob): that is an outbound call AGENTS.md doesn't allow.
- GitLab `ciArtifact` wiring (O1).
- Moving history between stores. A team switching keeps its old store's file or branch; a `migrate` command can come later if asked.
- Merging two divergent history files (lost updates, §6.2).

## 14. Decisions

| Question | Decision |
|---|---|
| Who moves the file | The CI's own cache or artifact steps. Xping reads and writes a path. No download, no redirect (AGENTS.md; Spec 055 O1 stays untouched), as Specs 051 and 082. |
| Format | A git bundle of the Spec 006 tree (§5.1). One file, git's packing, integrity checked by git, no hooks or config. It lets readers, writers, `verify` and `repair` reuse Spec 026's plumbing and Spec 084's verifier unchanged. A plain folder or tarball would need a second verifier with no chain to replay. |
| A bare repo on the persistent disk for `localFile` | Rejected: a push into it runs that repo's hooks and reads its config, which any job on the runner can plant (git clears `-c` overrides for the receiving side of a local push). The bundle is data only, and one implementation serves both kinds. |
| Unbounded chain or cut | Cut at each compaction to its base (§5.3). A full chain grows up to 2.75 GB a year in Spec 006's scenario, moved by every job. The cut keeps one compaction replayable, which with "compact verifies first" checks every compaction once. |
| Concurrency | `localFile`: an OS lock released on process death (§6.1). `ciArtifact`: the CI serializes; Xping can't (§6.2). |
| Who may write | Default-branch runs only, as Q7; no writer token, since there is nothing to push to (§8.1). |
| Missing file | Never silent: XPD089 (§10). With `ciArtifact` a write refuses it unless `--new-history` says this is a first run (O5), since a failed restore looks the same. Writing over a damaged file is refused (§5.5). |
| Store per provider in `init` | GitHub: cache, for its branch scoping and because the daily `compact` keeps it from expiring. Artifacts would need an API lookup of the latest default-branch run in the workflow and `actions: read`. Azure DevOps: pipeline artifacts, `latestFromBranch` including failed runs. GitLab: none yet (O1). |
| `history verify` outside CI | Allowed for file stores: the file is the whole chain (§8.2). |
| `retainDays` | 14 in `init` for file stores (§4, §11); the default stays 90. |
| Config | Two keys under `history`, read from base on PRs (Spec 005 §10). `ref` with a file store is an error, so a config never looks like it does something it doesn't. |

## 15. Risks

- **Lost runs on GitHub** in bursts (§6.2, O2). Visible as cancelled `record` jobs, not in history.
- **Lost updates when the CI isn't serialized** (a team edits the template). Undetectable (§6.2). `history.md` says so in bold.
- **Azure DevOps `latestFromBranch`** may pick an older run while the newest is finishing (*expected; check 2*: it picks completed runs only, and the `Record` stage's lock is held until the stage ends). If phase 3 finds a gap, the template makes `Record` the last stage and checks the downloaded tip against the previous run's published tip.
- **Cache eviction** on GitHub, both ways: a repo's large caches can evict history entries, and history entries (one per changing write) can evict the repo's build caches. Bounded by §11's size and saving only on change; the hint is a shorter `retainDays`.
- **Network file systems** without working `flock` or atomic replace break `localFile`'s lock (§6.1, check 4).
- **Consistent forgeries** pass verification (§7.2, O3).
- **Unpacking cost** on `check` (§11), measured in phase 1.

## 16. Conflicts found while writing this spec

- **Spec 006 §11 and §13** said this spec adds stores for "CI artifacts and local directory", implying a directory layout. It is one bundle file for both. Reworded.
- **The breakdown row** listed deps `006` only. The stores also change the gate (Specs 008, 040, 041, 084), config (005), `init` (043), `check --local` (039), `stats` (083), `backfill` (052) and Spec 084's verifier; deps and notes updated, with the link.
- **Spec 008 §5 `HistoryWrite`** requires `XPING_HISTORY_TOKEN` for every write, and Specs 040 §4.2 and 041 §4.2 check it before the config is read. A file store has no token. The split (§8.1) is applied to those specs when this spec is built (§13), since today every store is git.
- **Spec 084 §4.2** requires the root commit to be an append adding `meta.json`; a checkpoint root also adds `stats/`. `HistoryChainStart.Checkpoint` (§7.2) is added when built; git keeps `Root`, so Spec 084's text stays right for the git store.
- **Spec 006 §11** says Spec 084's rollback goes "through the git store only" and that the writer credential and ref checks are Spec 026's. Both hold while git is the only store; reworded now to name Spec 069's bundle store and its branch-only gate.
- **Specs 040 §6, 041 §6.3 and 052 §4.8** map `HistoryStoreFailure.Unreadable` to a transient exit 0. A damaged file is permanent, so it gets its own value, `Damaged` (§5.5), mapped to exit 2 when built.
- Spec 087 (README badge): both stores implement output paths (the `AppendRunsAsync` overload, output writes in a compaction) for the shared contract (§5.4); `record` and `compact` never pass outputs to them (Spec 087 §6).
- **Spec 084 §3 and Spec 026 §7** refuse `history verify` outside CI because a local copy is shallow. True for git; a file store's file is whole, so it is allowed there (§8.2), applied when built.

## 17. Open points

- **O1. `ciArtifact` on GitLab?** No GitLab mechanism found that gives an MR pipeline and the next default-branch job the newest history file without either losing failed pipelines' runs or letting MR pipelines write it. "Latest artifacts for a ref" (`jobs/artifacts/<ref>`, `needs:project`) take the latest *successful* pipeline, so a red default-branch pipeline's `record` would be dropped by the next writer, and history would hide exactly the failures (an XP003 "0 failures" claim could be false). Protected caches can't be read by MR pipelines on unprotected branches; `cache:unprotect` lets them write the same cache. Recommended: **not in v1**; GitLab teams use `git` or `localFile`. Revisit if GitLab adds "latest artifact of a ref, any status" or protected-branch-only package publishing.
- **O2. Accept lost runs on GitHub?** GitHub's concurrency drops pending jobs (§6.2), so two pushes close together plus a `compact`, or three pushes, can lose a `record`. Recommended: **accept and document**; GitHub teams who can create a protected branch should use `git`. The alternative is to not offer `ciArtifact` on GitHub at all.
- **O3. Is the weaker trust acceptable?** Q7 part A (a protected ref the job token can't write) doesn't hold for a cache, an artifact or a shared disk: anyone who can write those from the default branch can replace history with a consistent forgery that `verify` passes (§7.2). Recommended: **accept**, because history never lowers a finding (Q7 part D) and the people who can save a default-branch cache can usually push to the default branch already; `history.md` states the difference. The alternative is `localFile` only, with the mount rules of §9.1.
- **O5. Refuse a missing `ciArtifact` file without `--new-history`?** A failed restore (a cache-service error only warns on GitHub; the Azure DevOps download continues on error) looks to Xping like a first run, and a new one-run file then becomes the CI's newest copy, dropping the lifetime counters. Recommended: **refuse** (§8.2): exit 2 until someone runs `record` or `backfill` once with `--new-history` (the setup steps do it). The cost is one manual run at setup and after a real expiry. The alternative is a warning only (as `localFile`), accepting silent resets.
- **O4. Build earlier than M6?** Recommended: no, by demand. Earlier only if Spec 010's provider checks find a provider where the git store can't work for most teams.

## 18. Implementation phases

Built on `feat/spec-069-ci-artifact-local-file-stores` off `main`, one branch per phase (`phase/spec-069-ci-artifact-local-file-stores/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Store | `1-store` | §5, §6.1, §7: `BundleHistoryStore`, the shared commit builder, `IFullHistoryStore`, `HistoryChainStart`; §11's measurement recorded. | Store and verifier tests. | — (Specs 006, 026, 084 built) |
| 2. Commands | `2-commands` | §4, §8, §10: config keys, store selection, the gate split, every command's messages, XPD089; the other specs' updates of §13. | Config, CLI and end-to-end tests. | 1 (Specs 005, 038–041, 052, 083 built) |
| 3. Setup | `3-setup` | §9.4: `init` options and templates; checks 1–4 on real providers, results in `history.md`. | Template tests. | 2 (Spec 043 stage 4 built) |

Phase 3's checks:

| # | Check | If it fails |
|---|---|---|
| 1 | GitHub: `restore-keys` returns the newest default-branch entry to `record` and to a PR's `check`; a PR-saved entry is invisible to `record`; 7-day eviction counts restores as access | No GitHub `ciArtifact` in `init`; `history.md` says why |
| 2 | Azure DevOps: `latestFromBranch` with `allowFailedBuilds` returns the previous `Record`'s artifact under the exclusive lock, with `lockBehavior: sequential` queueing every run | The template change of §15, or no Azure DevOps `ciArtifact` in `init` |
| 3 | Both: a 40 MB file restores and saves within a minute | `history.md` notes the time; `retainDays` lower in `init` |
| 4 | `localFile` on NFS v4 and SMB: `flock` excludes across two hosts; `File.Move` over the file is atomic for a reader on another host | `history.md` lists the file system as unsupported |

## 19. Acceptance criteria

- Every test of §12 passes, `HistoryStoreContract` included for both store kinds.
- §11's measurement is recorded: open plus Spec 006 §12's `check` read within 3 s p95, or the miss and its fix recorded in §11.
- Phase 3's checks 1–4 have results in `history.md`, and `init` offers only the setups whose checks passed.
- A missing history file is XPD089, never a silent first run; only default-branch runs write, and no writer token is needed.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
