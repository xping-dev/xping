---
spec: "026"
status: done
depends_on: ["005", "006", "008", "010", "011"]
---

# Spec 026: Git History Store

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-026-git-history-store) (R8; Q7, Q15, Q21, Q24, Q25). This file says exactly what to build.
> Contract: no schema (the files are Spec 006's). Code: `GitHistoryStore` in `Xping.History/Git`, the remote and credential types in `Xping.Core/Git`, one adapter member per provider, and the CLI's store factory. New diagnostics XPD042–XPD044. No new package, no new exit code.

## 1. Summary

The git store is the default `IHistoryStore` (Spec 006 §11). It keeps history on a branch of the customer's own repo (`history.ref`, default `xping-history`, Q15). This spec fixes:

- which repository and ref the store talks to, and when it refuses (§3);
- which credential each job uses and how it reaches git without being logged (§4);
- the read path: a depth-1 blobless fetch into a temp repo, then batched blob fetches (§5);
- the write path: commits built with plumbing on the fetched tip, pushed without force, rebuilt and retried on a race (§6);
- the guard that lets only default-branch runs with the writer credential write (§7);
- the local read for `--local` and runs outside CI (§5.5), and the full fetch `history verify` needs (§5.6).

Rules of thumb: **the store never touches the checkout** (no working tree, no refs, no config in the customer's repo); **every git call goes through `GitRunner`** (Spec 011 §9); **a token never appears in an argument, a URL or a message**; **only fast-forward pushes**, so the protections of Spec 010 hold for Xping too.

Every provider-dependent choice below (read credential, credential form, batch fetch, git floor, `[skip ci]` and push options) was checked on GitHub.com, GitLab.com and Azure DevOps Services by Spec 010 (§11 there, 2026-12-04 to 2026-12-07) and applied in phase 3 (§16). Self-managed GitLab, GitHub Enterprise Server and Azure DevOps Server were not tested.

## 2. Conventions

| Topic | Rule |
|---|---|
| Ref | `refs/heads/<history.ref>`. A branch, never another kind of ref (Spec 005 §6.4 checks the name at load). |
| Paths | As Spec 006 §11: relative, `/`-separated, no empty, `.` or `..` segment, no backslash. |
| File modes | Writers create regular files (`100644`) only. Readers list only regular files (`100644`, `100755`); symlinks, submodules and other entries in a forged tree are ignored. |
| Temp repo | One per store instance, under `Path.GetTempPath()` (`xping-history-<random>`), deleted on `DisposeAsync`. A failed delete is ignored. An instance runs one git operation at a time (a `SemaphoreSlim` around open, read, append and compaction), since parallel fetches into one shallow repo race on `shallow.lock` and the tip ref. Concurrent writers are separate instances, as separate CI jobs are. |
| Time | From an injected `TimeProvider` (`meta.json` `createdAt`, commit dates). |
| Delays | Retry back-off through an injected delay function, so tests never sleep (AGENTS.md). |

## 3. Where history lives

### 3.1 The remote

History is read from and written to the repository Spec 008 names, never the checkout's `origin` (Spec 010 §12). On a GitLab fork pipeline `origin` is the fork, whose history branch the fork controls.

Each adapter builds the clone URL from the context (`ICiProviderAdapter.HistoryRemote`, §8):

| Provider | URL |
|---|---|
| GitHub | `{ServerUrl}/{Repository}.git`, `ServerUrl` without its trailing `/` (a `Uri` prints one) |
| GitLab | As GitHub. `Repository` is the MR's target project on MR pipelines (Spec 008 §4), so a fork pipeline reads the target's history. |
| Azure DevOps | `{ServerUrl}/{project}/_git/{repo}`. `ServerUrl` is the collection URI without its trailing `/`; `project` and `repo` are the second and third of exactly three segments of `Repository`, each percent-encoded (RFC 3986 unreserved characters kept). |

On every provider each path segment is percent-encoded the same way (`HistoryRemotes.Build` in `Xping.Providers.Abstractions`, shared by the adapters); for a valid GitHub or GitLab path it changes nothing, and a stray `#` or `?` can't cut the URL.

No remote, and so no history, when `ServerUrl` or `Repository` is missing, when an Azure DevOps `Repository` isn't exactly `org/project/repo`, or when an Azure DevOps pipeline builds a repo outside Azure Repos (`ProviderContext.RepositoryOnProvider` is `false`; Spec 008 §3.1). Also when `ServerUrl` holds a user name, query or fragment, or `Repository` has an empty, `.` or `..` segment. The command goes on without history with XPD042 naming the reason.

The URL is `https` (or `http` when `ServerUrl` is `http`, for self-hosted servers). It never holds a user name or token.

### 3.2 Ref checks

At run time, before any read or write, `HistoryRefGuard` refuses a `history.ref` equal (ordinal) to:

- the default branch (`ProviderContext.DefaultBranch`; locally, `<name>` from the target `refs/remotes/origin/<name>` of `refs/remotes/origin/HEAD`);
- the current branch, only where it is the branch being built: `ProviderContext.Branch` on `Push`, `Scheduled` and `Manual` runs; locally, `git symbolic-ref --short HEAD`. This stops a pipeline that runs *on* the history branch (Spec 010 R3) from reading or writing it. On a PR or merge queue, `Branch` is the head branch, possibly in a fork and chosen by the author (Spec 008 §4.4), so it isn't checked: a PR from a branch named `xping-history` must not make `check` exit 2.

An unknown value isn't checked. A refusal is XPD043 (error, exit 2): the config is wrong, and reading a code branch as history would give nonsense.

On every write, the store also refuses a tip that exists and has no `meta.json` (`HistoryStoreFailure.NotHistory`, exit 2 in the command); `PushFromCloneAsync` checks the pushed commit instead, so Spec 084's rollback can restore a deleted `meta.json` (§6.6): the ref names a branch that isn't Xping history, and the store must never commit run files into it. Readers don't need this check: a code branch has no `runs/` or `stats/` and reads as empty history.

## 4. Credentials

### 4.1 Which credential

| Job | Credential | Source |
|---|---|---|
| Read (`check`, `history verify`; `stats` reads only the local ref, Spec 083 §4.2) | The job's read credential (Spec 010 §11.4 P1–P3: each reads the ref on its provider) | GitHub `GITHUB_TOKEN`; GitLab `CI_JOB_TOKEN`, none when the pipeline runs in the fork (`CI_PROJECT_ID` and `CI_MERGE_REQUEST_PROJECT_ID` both set and different; the token then stays in `RedactOnly`), where the fork's job token may not read the target and anonymous works for a public one (a fork MR pipeline a member runs in the parent project has the parent's token and uses it, Spec 049 §6; both checked on gitlab.com, Spec 049 §16 check 8: the fork read a public target anonymously and got XPD042 from a private one, and the parent run read the private one with the job token); Azure DevOps `SYSTEM_ACCESSTOKEN`. Absent → anonymous. |
| Write (`record`, `compact`, `backfill`, `history repair`) | The writer credential, for the fetch and the push | `XPING_HISTORY_TOKEN` (Spec 008 §7). Never `Tokens.Api` or the job token (Q7). What it holds is Spec 010 §11.2's choice: GitHub a GitHub App installation token the job mints; GitLab a project access token (Premium; Free has no protected writer); Azure DevOps an Entra token for a service principal, from `az account get-access-token` inside `AzureCLI@2`. |

`ProviderSecrets` gains `HistoryReader` (Spec 008 §7). On GitLab `CI_JOB_TOKEN` moves from `RedactOnly` to `HistoryReader`, except when the pipeline runs in the fork, where it stays in `RedactOnly` (§4.1): it reads, never pushes or comments.

A write job uses only the writer credential. If the writer can't read the ref, the job fails visibly instead of mixing identities.

### 4.2 Form

`GitCredential` is one of:

- `Basic(user, secret)`: GitHub `x-access-token`; GitLab `gitlab-ci-token` for the job token, `oauth2` for an access token; Azure DevOps a PAT with an empty user.
- `Bearer(secret)`: Azure DevOps when the value has JWT form (three base64url parts, the first starting `eyJ`): `SYSTEM_ACCESSTOKEN` (the form Azure Pipelines' own checkout sends) and an Entra token (Spec 010 candidate A2). A PAT has no JWT form, so it stays `Basic`.

Spec 010 §11.4 (P3) confirmed each form: GitHub takes the job token and the app token as Basic `x-access-token` and refuses Bearer; GitLab takes the job token only as Basic `gitlab-ci-token` and a project access token as Basic `oauth2`; Azure DevOps takes `SYSTEM_ACCESSTOKEN` as Basic or Bearer and an Entra token as Bearer. No provider chose a deploy key (Spec 010 §11.2: G1, L1, A2 are all tokens over HTTPS), so there is no `XPING_HISTORY_SSH_KEY` and no SSH path: the store speaks HTTPS only.

### 4.3 Passing it to git

- History calls drop the inherited environment config (`GIT_CONFIG_PARAMETERS`, `GIT_CONFIG_COUNT` and its `GIT_CONFIG_KEY_n`/`GIT_CONFIG_VALUE_n`), unlike Spec 011 §9, which keeps it for the checkout. Git applies `GIT_CONFIG_PARAMETERS` after `GIT_CONFIG_COUNT`, so an inherited `git -c http.extraHeader=…` or `credential.helper=…` would otherwise win over the store's entries. The temp repo is the store's own, so it needs no `safe.directory`; system and global config still apply (proxies, CAs).
- The header goes in through the environment, never the command line: the store's own `GIT_CONFIG_COUNT` entries. Both are scoped to the exact history URL, the most specific match, so a URL-scoped header in global config (`http.https://github.com/.extraHeader`) loses to them: first `http.<URL>.extraHeader` with an empty value, which clears the headers collected so far; then `http.<URL>.extraHeader=Authorization: Basic <base64(user:secret)>` or `…: Bearer <secret>`.
- `credential.helper` is set to empty, as the last entry git reads, so no helper from any config file is asked. `GIT_ASKPASS` is set to an empty string, which makes git skip `core.askPass` and `SSH_ASKPASS` too (a dev container or CI agent often exports one); with `GIT_TERMINAL_PROMPT=0` (Spec 011 §9) nothing can supply another credential. A rejected writer token fails; it never falls back to a credential a helper has stored, such as the checkout's job token.
- The temp repo is only ever pointed at the one history URL, so the header goes nowhere else. A `url.<base>.insteadOf` or `pushInsteadOf` rule in system or global config could still send the traffic elsewhere (another host, or SSH with the runner's own key). So after configuring the remote, the store compares `git ls-remote --get-url history` and `git remote get-url --push history`, which apply those rules, with the URL; a difference makes the history unavailable (XPD042) or the write fail (`Unreachable`), with the rewrite named.

### 4.4 Never logged

- `GitCredential.ToString()` prints `***`. `GitCredential.SecretForms` lists the raw secret and the base64 header value; the CLI registers both with `Redaction` when it builds the credential (Spec 008 §7 registers only the raw value).
- Every `HistoryStoreException` message has git's stderr with each secret form replaced by `***`, then cut to 2 000 characters. The URL in messages carries no secret (§3.1).

## 5. Reading

### 5.1 The temp repo

`git init --bare` in the temp folder, then config, set once with `git config` in that repo:

```
core.repositoryformatversion  = 1
remote.history.url            = <URL>
remote.history.promisor       = true
remote.history.partialclonefilter = blob:none
extensions.partialClone       = history
core.hooksPath                = <empty folder in the temp repo>
gc.auto                       = 0
maintenance.auto              = false
```

So git treats missing blobs as promised by the remote, no hook from global config runs, and no background gc starts. Every call adds `GIT_NO_LAZY_FETCH=1`: blobs arrive only through the batch fetch below, never one request per blob (git ≥ 2.44 honours it, and so do older releases that took the May 2024 security fixes, such as Ubuntu's 2.43.0; older git may still fetch lazily, which costs time, not correctness).

### 5.2 Opening a snapshot

`OpenAsync`:

1. `git fetch --no-tags --no-write-fetch-head --recurse-submodules=no --depth=1 --filter=blob:none history +refs/heads/<ref>:refs/xping/tip`. Same flags as Spec 011 §4.1.
2. Git's `couldn't find remote ref` → `null` ("no history"; Spec 038 words the note). Any other failure throws `HistoryStoreException` (§9).
3. `git rev-parse refs/xping/tip^{commit}` → the snapshot's `Version`.
4. `git ls-tree -r -z --full-tree <sha>` once: path → blob ID for every regular file. `List(prefix)` answers from this map. A tree of more than 200 000 entries, or an `ls-tree` output over 64 MiB (`GitRunOptions.MaxOutputBytes`: the process is killed when it is reached), makes the history unavailable (XPD042): history is untrusted (Spec 006 §9.3), and 7 800 run files a year is far below it.

If stderr says the server ignored the filter (`filtering not recognized by server`), every blob of the tip is already local. The store notes it (XPD044, once) and skips blob fetches. If a later batch fetch fails because the server refuses objects by ID (`not our ref`, `unadvertised object`), the store fetches the tip once more, depth 1 without `--filter`, into a fresh bare repo that is not a partial clone (as §5.6: in the partial repo the configured filter would apply again and, with the tip already local, nothing would arrive), notes XPD044, and reads from that; later opens of the same store fetch the tip into that repo directly. A snapshot stays pinned to its commit (§5.4): if that commit is not in this repo (the ref moved after the snapshot was opened), the store fetches the ref there once more without `--depth` (`--unshallow`) and `--filter`; history only fast-forwards, so the snapshot's commit arrives as an ancestor. If it still isn't there (the ref was rewritten), the read fails with `Unreadable` naming the moved tip. The read still works; it just downloads the whole tip (Spec 006 §12: ~120 MB at 90-day retention).

### 5.3 Reading files

- `ReadManyAsync(paths)`: blob IDs from the map; those not fetched yet in this snapshot go to one batch fetch, then one `git cat-file --batch` reads them all. Missing paths are left out (Spec 006 §11).
- Batch fetch (confirmed on every provider, Spec 010 §11.4 F3): `git -c fetch.negotiationAlgorithm=noop fetch --no-tags --no-write-fetch-head --recurse-submodules=no --filter=blob:none --stdin history`, one object ID per line on stdin. This is how git fills a partial clone itself; one request for all blobs. The noop negotiation matters: without it the client sends the tip as a "have" and the server leaves out every blob reachable from it.
- `ReadAsync(path)` is `ReadManyAsync([path])`.
- Presence: `git rev-list --objects --no-object-names --no-walk --missing=print <snapshot commit>` lists the blobs that aren't here (`?<id>`) without fetching them; only the others go to `cat-file`. With `GIT_NO_LAZY_FETCH`, some git versions answer `cat-file` on a promised blob with `missing`, others (Ubuntu's 2.43.0, the .NET SDK image's) die with exit 128, so `cat-file` never gets one (Spec 049 §16, 2026-12-28). A blob ID passed to `rev-list` itself dies the same way, so the walk starts at the commit.
- Size: `git cat-file --batch-check` gives each blob's size first; only blobs within 64 MiB go to `cat-file --batch`, in calls of at most 128 MiB of content each. One `ReadManyAsync` returns at most 512 MiB in total; more makes the history unavailable (XPD042). Real reads are far smaller (`check` ~22 MB, all shards and pending runs ~70 MB, Spec 006 §12). A larger blob is never read: it comes back as empty content, which `HistoryJson` rejects as invalid (XPD013, Spec 006 §9.3, naming the file). The store has no logger, so the size isn't logged. So the store never buffers more than the limit per file, though `GitRunner` drains output whole (Spec 011 §9).

`HistoryView` reads in one batch (Spec 006 §9.1; two before FU-006-0001's fold markers), so a `check` makes one tip fetch plus one blob fetch: two requests. A forged or hand-edited tree, or a pending alias whose FQN shard wasn't requested, costs one more each.

### 5.4 Snapshots

A snapshot is pinned to its commit: later appends don't change what it lists or reads. Blobs fetched into the temp repo stay there for later snapshots of the same store.

### 5.5 Local read

`GitHistoryStore.LocalRef(git, repoRoot, ref)` reads `refs/remotes/origin/<ref>` in the developer's own repo (Q21, Spec 039). No fetch, `GIT_NO_LAZY_FETCH=1` (git ≥ 2.44; on older git a partial clone may still fetch a missing blob lazily from `origin`, as Spec 011 §9 accepts), read-only (writes throw `InvalidOperationException`). Used by `check --local`, and by any read command outside CI (no context means no remote URL and no credential). The ref missing, for example kept out by the Q15 negative refspec, is "no history"; `check --local` adds info XPD055 with the fetch command (Spec 039 §4.5). A blob missing from a partial clone (`rev-list` marks it, §5.3) makes the history unavailable with XPD042 and the hint `git fetch --refetch --no-filter origin <ref>` (git ≥ 2.36; on older git, a fresh full clone): a plain fetch in a blobless clone applies the clone's filter and, with the commit already local, downloads nothing.

### 5.6 Full fetch

`FetchFullAsync` fetches the whole ref, all commits and blobs, into a second, fresh bare repo in the temp folder, not set up as a partial clone and never shallow, and returns its path and tip (`GitHistoryClone`). A fresh repo, because the snapshot repo is shallow and partial: a fetch into it would keep the shallow boundary and the default blob filter. Spec 084 replays it with `GitRunner`. Same remote, credential and flags as §5.2, without `--depth` and `--filter`. A `LocalRef` store has no remote: `FetchFullAsync` throws `InvalidOperationException`, and `HistoryStores` refuses `history verify` outside CI (§7).

## 6. Writing

### 6.1 Commits

Built with plumbing on the fetched tip, never in a working tree:

1. Fetch the tip as §5.2 (writer credential). Ref missing → first run (§6.3).
2. Tip without `meta.json` → refuse (§3.2).
3. For each new file and each output (Spec 087 §6.3): `git hash-object -w --stdin`.
4. New trees: list the folders that change (`git ls-tree -z <tip>:<folder>`), apply the change, `git mktree -z --missing` bottom-up. An output **replaces** the tip's entry instead of being refused: `badge/` may be absent in the tip (create the folder) or present (replace its blobs) (Spec 087 §6.3). `--missing` because the tip's blobs aren't local; without it git would check each one, and could fetch it. Every entry of a changed folder is written again with its name byte for byte as listed, so a name that isn't valid UTF-8 (history is untrusted) is never renamed (§6.6).
5. `git commit-tree --no-gpg-sign -p <tip> -m <message> <tree>`, with author and committer `xping <history@xping.invalid>` and dates from the clock (environment `GIT_AUTHOR_*`, `GIT_COMMITTER_*`).
6. Push (§6.4).

A blobless depth-1 repo can push this: the server has the parent, and git sends only the new blob, the changed trees and the commit.

Messages, each with `[skip ci]` (Spec 010 §11.3 R2: honoured on all three, including GitLab pipelines from a configuration file in another project and Azure DevOps classic pipelines, which an orphan branch without a pipeline file doesn't stop):

| Operation | Message |
|---|---|
| Append, one file | `xping record: runs/<name>.json [skip ci]` |
| Append, several | `xping record: <n> run files [skip ci]`. With a change file (Spec 083 §5.2) the run part keeps the one-file or `<n> run files` form and `, changes/<xx>/<sha>.json` is added before `[skip ci]` |
| Compaction | `xping compact [skip ci]` |

Outputs don't change the message (Spec 087 §6.3). A compaction commit with only outputs is `xping compact [skip ci]`.

Spec 084 must not trust messages: anyone with the writer credential can write any message. It tells operations apart by what a commit changes.

On GitLab the adapter also asks for push option `ci.skip` (`GitHistoryRemote.PushOptions`; `git push -o ci.skip`; Spec 010 R2 saw it skip on its own too). GitHub and Azure DevOps get none, since a server that doesn't support push options rejects the push.

### 6.2 Append

`AppendRunsAsync(files)` adds run files, and `record`'s change file (Spec 083 §5.4), in one commit; `AppendRunAsync` is a batch of one (Spec 006 §11). It returns one `AppendResult` per path:

- The same path twice in one call → `ArgumentException`: a tree can't hold it twice.
- A run path with a further `/` after `runs/` → `ArgumentException`, in both stores. Run files are flat (`runs/<name>.json`, Spec 006 §5.4); a nested path could cross an existing run file (`runs/a` and `runs/a/b.json`), and the new tree would replace that file with a folder, deleting a run (§6.6).
- A path in the tip → `AlreadyExists`, content not compared, file not written.
- Every path exists → no commit, and no outputs are written.
- `AppendRunsAsync(files, outputs, ct)` (Spec 087 §6.3) writes the outputs in the same commit, always: never `AlreadyExists`, no `AppendResult`. Outputs never commit alone (above).
- Limits: at most 500 files and 256 MiB per call, outputs included (`ArgumentException`), so one push stays far below provider limits (GitHub: 2 GB). Backfill (Spec 052) splits into batches; each batch is one commit and one push, not one per file.

### 6.3 First run

No ref → an orphan commit (no parent) with `meta.json` (`producer` from the store options, `createdAt` from the clock) and the run files. Two first runs at once: one push creates the branch, the other is rejected (the ref now exists) and retries on the new tip, which already has `meta.json`.

### 6.4 Push and retry

`git push --porcelain --no-verify --no-thin [-o <option>]… history <commit>:refs/heads/<ref>`. Never `--force`, never `+`, never a delete. `--no-thin` because a thin pack deltas a changed file against the server's copy, whose blob the blobless repo doesn't have: with `GIT_NO_LAZY_FETCH` the push dies on it (found by the compaction tests, which rewrite `stats/` files the store never fetched). The new blobs go whole; they are small.

The porcelain status of the ref decides:

| Status | Meaning | Action |
|---|---|---|
| `*` or ` ` | Created or updated | Done |
| `!` with `[rejected]` (`fetch first`, `non-fast-forward`), or `[remote rejected]` with a ref-update reason (`failed to update ref`, `cannot lock ref`, `incorrect old value`, `reference already exists`, and Azure DevOps' `TF401028` "has already been updated by another client", Spec 010 F4) | Another job pushed first, or won the server's ref lock, or created the branch meanwhile | Back off, then from §6.1 step 1 on the new tip |
| `!` with any other `[remote rejected]` | A server rule refused it (protected branch, ruleset, hook, permissions) | `HistoryStoreFailure.RefProtected`, no retry. The message names the ref and points at the Spec 043 setup steps. |
| No status, stderr matches an auth failure | The credential is wrong, expired or lacks rights | `AuthenticationFailed`, no retry |
| No status otherwise | Network error, HTTP 5xx, timeout | Retried like a rejection; after the last try `Unreachable` or `Timeout` (the call's timeout fired) |

At most 10 tries. Back-off before try *n* (n ≥ 2): min(4 s, 250 ms × 2^(n−2)) × a jitter factor in [0.5, 1] from the options' `Jitter` function (random by default; fixed in tests). Auth-failure patterns in stderr (`LC_ALL=C`, Spec 011 §9): `HTTP 401`, `HTTP 403`, `Authentication failed`, `could not read Username` and `could not read Password` (git asks for a credential and prompts are off), `terminal prompts disabled`, `HTTP Basic: Access denied` (GitLab), `Repository not found` and `HTTP 404` (GitHub hides a private repo from a token that can't read it), and curl's form of the three statuses, `The requested URL returned error: 401` (`403`, `404`). The same patterns classify a failed tip fetch and pick XPD042's auth hint.

A push whose status never came back (timeout, dropped connection) may have landed. So before rebuilding, the store checks the fetched tip: if it is our commit, or (for an append) every path we added **and every output** holds our blob ID, or (for a compaction) its `stats` tree is the one we built **and** every output holds our blob ID (Spec 087 §6.3), the operation is done and returns `Added` or `Committed`. Otherwise it rebuilds.

Each rejection means another push landed, so a writer fails only when ten others won during its tries. A failed tip fetch (§6.1 step 1) is retried the same way, except on 401/403. After the tenth → `PushRetriesExhausted`. The jitter changes timing only, never content.

A rejection means the tip moved, so the retry rebuilds on it: a run file another job added meanwhile is kept, and one that now has our path gives `AlreadyExists`. The outputs are written again, overwriting another writer's (Spec 087 §6.3).

### 6.5 Compaction commit

`CommitCompactionAsync(basedOn, changes)` (Spec 006 §11):

1. `basedOn` not opened from this store → `ArgumentException`. Changes are checked as Spec 006 §11 (only `stats/` writes and deletes, `runs/` and `changes/` deletes, and output-path writes, never deletes, Spec 087 §6.3). A compaction whose only changes are outputs still goes through step 2's `Conflict` check.
2. Fetch the tip. Compare the tree IDs of `stats` in the tip and in `basedOn` (absent in both counts as equal). Different → `Conflict`, nothing written: another compaction won. The comparison is exact: a changed, added or deleted file under `stats/` changes the tree ID.
3. Build the commit on the tip: write and delete under `stats/`, delete under `runs/` and `changes/` (missing is fine), write the outputs (replacing the tip's), drop folders that become empty.
4. Push as §6.4. A rejection repeats from step 2. A `record` that landed meanwhile only adds under `runs/` and `changes/`, so the rebuild keeps its files; it may also have written outputs, which the rebuild overwrites with ours (Spec 087 §6.3); another compaction makes step 2 return `Conflict`.

### 6.6 Append-only

No method edits a run file: appends add new paths only, and only `CommitCompactionAsync` deletes them. One exception: `PushFromCloneAsync` pushes Spec 084's rollback commit, which restores earlier bytes of `meta.json`, `stats/`, run and change files, deletes invalid run and change files, and is verified before every push (Spec 084 §4.5, §6). Its `NotHistory` check (§3.2) looks at the pushed commit, not the tip, so a rollback can restore a deleted `meta.json`. `history verify` (Spec 084) relies on this, and so does the branch protection that blocks force pushes (Spec 010 T2).

Second exception: output paths (`badge/`, Spec 087 §5.1) are overwritten by appends and compactions. They aren't history, and Spec 084 ignores them (Spec 084 §2).

## 7. Who may write

`Xping.Cli/History/HistoryStores` is the one place that opens a store. Commands never build `GitHistoryStore` themselves. Each method takes the command's `ProviderResolution` (adapter, context and secrets, from `ProviderContextSource`), the resolved `history.ref` (config and `--history-ref`, `ConfigPrecedence.HistoryRef`) and the repo root, and returns a `HistoryStoreOpening`: the store (the caller disposes it) and the remote with only the credential it uses, or no store with XPD042 (a read goes on without history), or a `HistoryRefusal` (`RefRefused` and `NotInCi`/`NoRemote` for verify are exit 2; `WriteUnavailable` carries the `CapabilityReason` for the write command to map).

- `OpenForRead(provider, historyRef, repoRoot, local)`: `local` (set by `check --local` and batch mode, Q21, whether or not a CI context exists) or no context → `LocalRef` (§5.5), never a fetch; else the adapter's remote with the read credential (the writer credential is dropped from it). Runs the ref checks (§3.2) first: with a context, against its branches; without one, against `origin/HEAD`'s target and the checked-out branch.
- `OpenForVerify(...)`: as `OpenForRead` with a remote, for `FetchFullAsync`; no context → refused with a message (exit 2), since a local ref can't be replayed against the server. A context without a remote is refused too (`NoRemote`, exit 2, with XPD042 naming why).
- `OpenForWrite(provider, historyRef, repoRoot)`: requires `Capabilities.HistoryWrite` available (Spec 008 §5: a default-branch run, `IsDefaultBranchRun == true`, with `XPING_HISTORY_TOKEN`). Otherwise it refuses with the capability's reason, which Specs 040 and 041 turn into their message and exit code. Never from a PR, merge queue, `workflow_run`, tag or unknown branch (Spec 008 §3.2). It never falls back to the job token or `Tokens.Api` (Q7). Then the ref checks, then the remote with the writer credential (the read credential is dropped from it). No remote → refused as `WriteUnavailable` with `UnsupportedRepository` and XPD042's reason.
- No context → writes refused: nothing outside CI writes history.

## 8. C# API

```csharp
namespace Xping.Core.Git;

public sealed record GitHistoryRemote(Uri Url, GitCredential? Read, GitCredential? Write, IReadOnlyList<string> PushOptions);

public sealed class GitCredential
{
    public static GitCredential Basic(string user, string secret);
    public static GitCredential Bearer(string secret);
    public IReadOnlyList<string> SecretForms { get; }   // raw secret and header value, for Redaction
    public override string ToString();                   // "***"
}

// GitRunner's per-call options (Spec 011 §9: Input, Timeout, NoLazyFetch, Config, Environment)
// gain three members:
public sealed record GitRunOptions
{
    // … Spec 011 §9 …
    public IReadOnlyList<KeyValuePair<string, string>> ConfigEnvironment { get; init; }   // GIT_CONFIG_KEY/VALUE pairs, after inherited ones
    public bool DropInheritedConfigEnvironment { get; init; }                            // history calls (§4.3)
    public long? MaxOutputBytes { get; init; }                                           // kill the process past it
}

public sealed record GitResult(int ExitCode, ReadOnlyMemory<byte> Output, string Error, bool OutputLimitReached = false);
public sealed class GitException : Exception { public bool TimedOut { get; init; } }   // a fired timeout is HistoryStoreFailure.Timeout
```

`GitCredential` also has `Header` (the `Authorization: …` line the store passes through `ConfigEnvironment`; it holds the secret).

```csharp
namespace Xping.History.Git;

public sealed class GitHistoryStore : IHistoryStore, IAsyncDisposable
{
    public static GitHistoryStore Remote(GitRunner git, GitHistoryStoreOptions options);
    public static GitHistoryStore LocalRef(GitRunner git, string repoRoot, string historyRef);
    public Task<GitHistoryClone?> FetchFullAsync(CancellationToken cancellationToken);   // null: no ref
    public Task<GitHistoryClone?> RefreshFullAsync(GitHistoryClone clone, CancellationToken cancellationToken);   // Spec 084 §11: new commits into the same clone; null: ref gone
    public Task<bool> PushFromCloneAsync(GitHistoryClone clone, string commit, CancellationToken cancellationToken); // Spec 084 §11: one fast-forward push from clone.Tip, writable stores only; false: rejected
    public IReadOnlyList<Diagnostic> Diagnostics { get; }                                // XPD044
}

public sealed record GitHistoryStoreOptions(
    GitHistoryRemote Remote, string HistoryRef, bool Writable, HistoryProducer Producer,   // HistoryProducer: Spec 006's model
    TimeProvider Time, Func<TimeSpan, CancellationToken, Task> Delay, Func<double> Jitter);

public sealed record GitHistoryClone(string Path, string Tip);

public sealed class HistoryStoreException : Exception
{
    public HistoryStoreFailure Failure { get; }
    public Diagnostic ToDiagnostic();   // XPD042 with the message, for a read the command goes on without
}
public enum HistoryStoreFailure { Unreachable, AuthenticationFailed, Timeout, RefProtected, PushRetriesExhausted, NotHistory, Unreadable }

public static class HistoryRefGuard
{
    public static Diagnostic? Check(string historyRef, string? defaultBranch, string? currentBranch);   // XPD043 or null
}
```

`Writable: false` makes writes throw `InvalidOperationException`; with `true` the store fetches and pushes with `Remote.Write`. `IHistoryStore` gains `AppendRunsAsync(IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>>, CancellationToken) → IReadOnlyList<AppendResult>` (§6.2), in the interface, the in-memory store and the contract suite (Spec 006 §11). Its limits are `Xping.History.Stores.AppendLimits.MaxFiles` and `MaxBytes`; both stores check paths and limits with the same code. Spec 087 §6.3 adds the overload `AppendRunsAsync(files, outputs, cancellationToken)`, whose `outputs` are output paths written in the same commit (§6.2).

```csharp
namespace Xping.Providers;   // Xping.Providers.Abstractions

public interface ICiProviderAdapter
{
    // … Spec 008 §8 …
    HistoryRemoteResult HistoryRemote(ProviderContext context, ProviderSecrets secrets);
}

public sealed record HistoryRemoteResult(GitHistoryRemote? Remote, string? UnavailableReason);
public sealed record ProviderSecrets(VcsCredential? Api, VcsCredential? HistoryWriter, VcsCredential? HistoryReader, IReadOnlyList<string> RedactOnly);
```

The adapter maps `VcsCredential` to `GitCredential` with its provider's user name (§4.2). `HistoryRemoteResult` has `Of(remote)` and `Unavailable(reason)`; the static `HistoryRemotes` in the same assembly builds the URL (§3.1) and the Basic credential for the adapters. The CLI's `HistoryStores` (§7) is internal to `Xping.Cli`, registered in its service collection.

## 9. Errors and diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD042 | `HistoryUnavailable` | warning | A read failed: no remote (§3.1), fetch failed (network, auth, timeout), tree too large, a local blob missing. Names the URL (no secret) and the reason, with a hint per case: GitHub `contents: read`; Azure DevOps map `SYSTEM_ACCESSTOKEN`; GitLab the job token allowlist; local, blob missing: §5.5's `--refetch --no-filter` command. The command goes on without history (Spec 038). |
| XPD043 | `HistoryRefRefused` | error | §3.2: `history.ref` equals the default or current branch. Exit 2. |
| XPD044 | `HistoryPartialCloneUnsupported` | info | §5.2: the server ignored `--filter=blob:none` or refused blobs by ID. The read downloads the whole tip; the hint is a shorter `history.retainDays` (Spec 006 §12: about 7–10 days stays under ~20 MB). |

"No history" (ref missing) is not a diagnostic, except in `check --local`, which adds info XPD055 with the fetch command (Spec 039 §4.5): it is the normal state before the first `record`, and Spec 038 notes it.

Writes throw `HistoryStoreException`; the write commands (Specs 040, 041, 052, 084) map `Failure` to their messages and exit codes. `NotHistory` is a config error (exit 2). Timeouts: 120 s per fetch (Spec 011 §9), except `FetchFullAsync`, which gets 30 min (it grows with the history and runs only in `compact`, `history verify` and `history repair`, Spec 041 §4.5; `RefreshFullAsync` too), and per push (set through `GitRunOptions.Timeout`, since Spec 011's default for other calls is 30 s and a 256 MiB batch can take longer), 30 s for local calls. A fired timeout is `Timeout`.

## 10. Performance

- `check`'s read: one tip fetch, then one blob fetch (§5.3; two or three before the fold markers). Spec 006's local measurement: 2.6 MB downloaded and 1.36 s to load 20 declarations with pending runs. Spec 010 S1 sets the bar on real providers: p95 ≤ 5 s and ≤ 20 MB, inside the 7 s history stage (Q24, Spec 038). **Measured (Spec 010 §11.5): it first missed the bar, then 3 s.** Three fetches download 4.3 MB, with p95 7.3 s on GitHub, 5.5 s on GitLab and 5.6 s on Azure DevOps (1.1 s when no outlier hits). GitHub serves the pending run files at about 1 MB/s; GitLab costs about 0.8 s per request. Phase 3 worked on both (the first steps of FU-006-0001): fold markers put `state.json`, the shards and the pending runs in one request, and a 6 h settle time halves the pending runs. **Remeasured 2026-12-10 (FU-006-0001):** 2.2–2.4 MB, p95 4.2 s on GitHub (4.6 s alone), 3.4 s on GitLab and 4.3 s on Azure DevOps. That is still over 3 s, so the bar is now 5 s and it meets it.
- `record`: one tip fetch, a few local plumbing calls, one push; more only on a race.
- Every process starts from the temp repo, so nothing scales with the size of the customer's checkout.

## 11. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| Worktree vs plumbing | Plumbing (`hash-object`, `mktree --missing`, `commit-tree`) on a blobless depth-1 fetch. A worktree would need every blob of the tip (~120 MB at 90 days), and `pull --rebase` would need a checkout. The breakdown's `pull --rebase` becomes "rebuild on the new tip and push again": the same loop (Spec 010 F4). |
| Retry bound | 10 tries with capped, jittered back-off (§6.4). A race (non-fast-forward or lost ref lock) and a transient failure (network, 5xx, timeout) retry; a server rule or auth failure doesn't. |
| Read source | The repository Spec 008 names, never `origin` (Spec 010 §12). |
| Read credential | Per provider (§4.1), confirmed by Spec 010 P1–P3. Writers use only the writer credential. |
| How the token reaches git | An `Authorization` header through `GIT_CONFIG_*` environment entries, helpers off. Not in the URL (it shows up in errors and `ps`), not on the command line. |
| Batch fetch | `fetch --stdin` of blob IDs with the noop negotiation, into a temp repo set up as a partial clone (§5.3); confirmed by Spec 010 F2–F3 on every provider. |
| Git floor | 2.30, as Spec 011; kept by Spec 010 F6 (hosted runners have 2.56.1; GitLab's job image supplies git, 2.47.3 on `debian:trixie-slim`; `fetch --stdin` needs 2.29). `GIT_NO_LAZY_FETCH` needs 2.44 and only guards speed. |
| `[skip ci]` | In every message, plus `ci.skip` push option on GitLab (§6.1); confirmed by Spec 010 R1–R3. |
| Credential form | Basic per provider, Bearer for a JWT on Azure DevOps (§4.2); confirmed by Spec 010 P3. |
| SSH transport | None: Spec 010 chose a token on every provider (G1, L1, A2), so no deploy key needs one. |
| Reading in two requests (FU-006-0001) | Tip fetch plus one blob batch: fold markers (Spec 006 §6.4) name the pending runs before `state.json` is read. GitLab costs ~0.8 s per request whatever its size (Spec 010 §11.5). |
| Batch append | `AppendRunsAsync` in `IHistoryStore`: backfill writes thousands of files, and one push each would take hours. |
| Writing to a branch that isn't history | Refused when the tip has no `meta.json` (§3.2). |
| Local and no-CI reads | `refs/remotes/origin/<ref>` only, never fetched (Q21). Writes need CI. |
| Full fetch for `history verify` | This spec fetches (§5.6); Spec 084 owns the replay. |
| Partial clone not supported | The read still works (whole tip); XPD044 says so. No hidden per-provider retention: retention stays `history.retainDays`, and `init` (Spec 043) writes a lower value for a provider Spec 010 finds without partial clone. Spec 006's size record proposed lowering it "for that provider only"; this is how. |
| Commit identity | Fixed `xping <history@xping.invalid>`, no signature. Deterministic, and no personal identity. |

## 12. Tests

`Xping.History.Tests/Git` with throwaway bare repos as remotes over `file://` (Spec 011's `TempGitRepo`), configured with `uploadpack.allowFilter=true` and `uploadpack.allowAnySHA1InWant=true`, and `receive.denyNonFastForwards=true` and `receive.denyDeletes=true`, so a force push or delete fails as on a protected branch. No network, no sleeps (zero delay injected).

- Contract: `GitHistoryStoreContract : HistoryStoreContract` runs every Spec 006 §14 store test against the git store, plus the new `ABatchAppendIsOneCommit`, `ABatchAppendReportsExistingPathsAsAlreadyExists` and `ADuplicatePathInOneBatchIsRefused` (also run against `InMemoryHistoryStore`).
- Reading:
  - `AMissingRefIsNoHistory` / `OpeningDownloadsNoBlobs` (object count after `OpenAsync`) / `ReadManyFetchesMissingBlobsInOneRequest` (fetch calls counted through `GitRunner`) / `ASecondReadOfTheSameBlobDoesNotFetch` / `AGitThatDiesOnAPromisedBlobStillReads` (`cat-file` answering as Ubuntu's git 2.43.0 does, §5.3)
  - `AServerWithoutFilterSupportStillReadsWithXPD044` (remote with `uploadpack.allowFilter=false`) / `AServerRefusingBlobsByIdFallsBackWithXPD044` (`uploadpack.allowAnySHA1InWant=false` over protocol v0) / `ASnapshotStaysPinnedWhenTheServerRefusesBlobsByIdAndTheRefMoved` (the same remote; a push between open and read rewrites a file the snapshot reads) / `AnOlderSnapshotReadsAfterANewerOneMadeTheWholeTipRepo` (a newer snapshot's read made the whole-tip repo at the new tip; git 2.43's `rev-list`, which dies on the absent older commit, faked)
  - `AReadOverTheTotalLimitIsXPD042` / `AnLsTreeOverTheOutputLimitIsXPD042`
  - `TheCheckoutIsNeverTouched` (status, refs and config of the customer repo unchanged)
  - `HistoryIsReadFromTheNamedRemoteNotOrigin` (`origin` points at a "fork" with a poisoned history branch; the store reads the target)
  - `ABlobOverTheLimitIsNeverReadAndIsInvalid` / `ATreeOverTheEntryLimitIsUnavailable` / `NonRegularEntriesAreNotListed`
  - `AnInsteadOfRewriteIsRefused` (global `url.<other>.insteadOf` for the history URL) / `OneInstanceRunsOneOperationAtATime`
  - `ALocalReadNeverFetches` (remote URL unreachable) / `CheckLocalInCiReadsTheLocalRef` / `ALocalReadWithoutTheRemoteTrackingRefIsNoHistory` / `AMissingLocalBlobIsXPD042` (a blobless developer clone; the hint's command then makes the read work) / `AMissingLocalBlobIsXPD042OnAGitThatDiesOnIt`
  - `AFullFetchHasEveryCommitAndBlob` (after an `OpenAsync` on the same store)
- Writing:
  - `TheFirstAppendCreatesAnOrphanWithMeta` / `TwoFirstAppendsBothLand`
  - `ConcurrentAppendsAllLand` (eight stores, each its own temp repo and git processes, appending different files at once; all land in one linear history)
  - `AnAppendAfterAnotherPushRebuildsOnTheNewTip` / `AnAppendOfAPathAddedMeanwhileIsAlreadyExists`
  - `AServerRuleRejectionIsNotRetried` (pre-receive hook refuses → `RefProtected`) / `ARefRaceReportedByTheServerIsRetried` (theory, fake runner: `[remote rejected] … (TF401028: …)`, `(failed to update ref)`, `(cannot lock ref …)` → rebuild on the new tip, not `RefProtected`) / `ATransientPushFailureIsRetried` (fake runner: one network error, then success) / `AnAuthFailureIsNotRetried` (theory over the stderr patterns) / `ATipFetchAuthFailureIsNotRetried` / `APushThatLandedWithoutAStatusIsAdded` / `ACompactionThatLandedWithoutAStatusIsCommitted` / `RetriesStopAtTheBound` (fake runner: every push rejected `fetch first`) / `TheBackOffGrowsAndIsCapped` (fixed jitter) / `APushTimeoutIsTimeout`
  - `EveryCommitMessageCarriesSkipCi` / `GitLabPushesCarryCiSkip` / `CommitsAreNeverForced` (first run, append, compaction and `PushFromCloneAsync`; the remote's deny settings never fire, each tip's parent is the one before) / `AppendNeverChangesAnExistingFile` / `AnAppendKeepsNamesThatAreNotUtf8ByteForByte` (a forged `runs/` with two names that decode alike; the rebuilt folder keeps both bytes as they were)
  - `ABranchWithoutMetaIsNeverWritten` (`NotHistory`)
  - `ACompactionAfterARecordKeepsTheRun` / `ACompactionAfterAnotherCompactionConflicts` / `ACompactionDropsFoldersThatBecomeEmpty` (also deletes a missing run; the contract's `DeletingAMissingRunIsFine` covers that alone) / `ARollbackIsPushedFromTheClone` (`PushFromCloneAsync`: restores a deleted `meta.json`, refuses a commit without one, `false` when stale)
  - Outputs (Spec 087 §6.3): `OutputsReplaceTheTipsBlobs` / `ALandedPushIsDetectedWithOutputs` (dropped status; outputs on the tip with our blob IDs) / `ARebuiltAppendRewritesOutputs` / `ABadgeOnlyCompactionPushes`
  - `NoHookFromGlobalConfigRuns` (`GIT_CONFIG_GLOBAL` with a `core.hooksPath` hook that writes a marker). It caught `git init` itself: the store passes `-c core.hooksPath=<empty folder>` on the `init` call too, since `init` updates `HEAD` before the repo's config exists.
- Credentials (against a loopback smart-HTTP server: `git http-backend` behind an in-process listener on `127.0.0.1` that records request headers and answers 401 on demand; `file://` sends no headers, so it can't test these):
  - `TheTokenNeverAppearsInArgumentsUrlsOrMessages` (arguments captured through `GitRunner`; a failing push's message scrubbed of both secret forms)
  - `CredentialHelpersAndAskpassAreNotAsked` (a global helper, `core.askPass` and `GIT_ASKPASS` that would answer each write a marker; after a 401 none is called)
  - `InheritedExtraHeadersAreCleared` (unscoped and URL-scoped in global config, and in `GIT_CONFIG_PARAMETERS`) / `InheritedEnvironmentConfigIsDropped`
  - `TheServerSeesExactlyOneAuthorizationHeader`
  - `TheCredentialFormFollowsTheProvider` (theory over Spec 010's readers and chosen writers: GitHub job and app installation tokens, GitLab job and project access tokens, Azure DevOps `SYSTEM_ACCESSTOKEN` and an Entra token; and an Azure DevOps PAT), in `Xping.Cli.Tests`: the real adapters through `HistoryStores`, comparing the read and write `Header`. That the header reaches the server exactly as built is `TheServerSeesExactlyOneAuthorizationHeader`'s job, so this one needs no server.
- Remote and guard (`Xping.Providers.*.Tests`, `Xping.Cli.Tests`):
  - `CloneUrlsPerProvider` (theory: GitHub, GitLab MR uses the target project, Azure DevOps with spaces and non-ASCII names; `ServerUrl` with and without a trailing `/`) / `AzureDevOpsBuildingAGitHubRepoHasNoRemote`
  - `APullRequestContextRefusesToWrite` / `AnUnknownDefaultBranchRefusesToWrite` / `WritesNeverUseTheApiOrJobToken` / `AGitLabForkPipelineReadsAnonymously` / `AGitLabForkPipelineRunInTheParentReadsWithTheJobToken`
  - `AHistoryRefEqualToTheDefaultOrCurrentBranchIsXPD043` (CI and local, where `origin/HEAD` → `origin/main` compares as `main`) / `APullRequestHeadBranchNamedLikeTheRefIsNotRefused` / `VerifyOutsideCiIsRefused` / `NoContextReadsOnlyTheLocalRef` / `NoContextNeverWrites` / `CheckLocalInCiReadsTheLocalRef` (moved from phase 1)

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Git` | `GitHistoryRemote`, `GitCredential`; `GitRunner` takes `GitRunOptions` (stdin, config entries through the environment, dropping inherited environment config, extra environment, timeout). |
| `Xping.History/Git` | New: `GitHistoryStore`, `GitHistoryStoreOptions`, `GitHistoryClone`, `HistoryStoreException`, `HistoryStoreFailure`, `HistoryRefGuard`; internal temp repo, tree builder, push loop. Spec 087 §6.3: `GitHistoryStore` writes outputs in append and compaction, in the rebuild and in the landed check. |
| `Xping.History/Stores` | `IHistoryStore.AppendRunsAsync`; `InMemoryHistoryStore` implements it; contract suite tests it. |
| `Xping.Providers.Abstractions` | `ICiProviderAdapter.HistoryRemote`, `HistoryRemoteResult`; `ProviderSecrets.HistoryReader`. |
| `Xping.Providers.GitHub` / `GitLab` / `AzureDevOps` | `HistoryRemote` per §3.1 and §4; GitLab reads `CI_JOB_TOKEN` as `HistoryReader` and sets `ci.skip`. |
| `Xping.Cli/History/HistoryStores.cs` | New: `OpenForRead`, `OpenForWrite`, `OpenForVerify` (§7); registers `GitCredential.SecretForms` with `Redaction`. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD042–XPD044. |
| `docs/reference/history.md` | Where history lives, which credential reads and writes, the commit shape, `[skip ci]`. |
| `tests/Xping.History.Tests/Git` and the provider and CLI test projects | §12. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- The `record`, `compact`, `backfill`, `history verify` and `stats` commands (Specs 040, 041, 052, 084, 083) and wiring into `check` (Specs 038, 039).
- Compaction policy (Spec 041); other stores (Spec 069).
- Provider setup: the writer credential, branch protection, permissions (Specs 010, 043).
- An SSH transport: Spec 010 picked no deploy key (§4.2).

## 14. Risks

- **Provider behaviour.** The read credential, batch fetch, credential form, push options and `[skip ci]` are as Spec 010 §11 found them on 2026-12-07, on the hosted services only. A provider that changes (or a self-managed server that differs) fails visibly (XPD042, or a write error), never silently.
- **History poisoning** by anyone with the writer credential (Q7). Out of reach here: Spec 010's protection, Spec 084's detection, and history never lowering a finding (Spec 004 §8).
- **A forged huge blob** is downloaded before the size check, within the 120 s fetch timeout. It is never read into memory (§5.3).
- **Commit rules on the server** (GitLab push rules on author email, GitHub rulesets on commit metadata) can refuse the fixed identity. That is `RefProtected` with the server's message; Spec 043 documents the exception to add.
- **Clone growth and `check`'s read time.** A repacked year added 1 002 MB to a full clone, on the 1 GB budget, and `check`'s read missed its 3 s share on latency (Spec 010 §11.5). Phase 3 took the first steps of follow-up FU-006-0001: it cut `check`'s read to two requests (fold markers) and the pending runs by half (a 6 h settle time, Spec 006 §7.6). FU-006-0001 then shrank the year to 863 MB (coarser durations), remeasured the read at up to 4.6 s p95, and raised its bar to 5 s (Spec 006 §12.1). The risk left: the year still grows by that much with no ceiling, and the stage targets leave 1 s of the 30.
- **Self-hosted runners** with proxies or private CAs need their git config. System and global config still apply; only extra headers, helpers and hooks are overridden. Settings passed only through environment config (`GIT_CONFIG_*`) don't reach history calls (§4.3).

## 15. Conflicts found while writing this spec

- **The breakdown said `pull --rebase`.** That needs a working tree. Replaced by rebuilding the commit on the new tip (§6.4), the loop Spec 010 F4 measures. The pre-spec §5 diagram keeps its wording as a sketch.
- **The read credential had no variable.** Spec 008 §7 listed `CI_JOB_TOKEN` as redact-only. It is now GitLab's `HistoryReader`; reads only.
- **Spec 008 §8 deferred "history push credentials (026)"** to this spec. Added as `ICiProviderAdapter.HistoryRemote`.
- **Backfill had no batch write.** One commit and push per run file makes adoption take hours. `IHistoryStore.AppendRunsAsync` added (Spec 006 §11).
- **`--local` (Q21, Spec 039) and runs outside CI** had no store. `LocalRef` (§5.5).
- **`history verify` needs the full ref** (Spec 084) and no spec fetched it. `FetchFullAsync` (§5.6).
- **Spec 006's size record** said this spec lowers retention for a provider without partial clone. Done through `init` and XPD044 (§11), not a hidden default.
- **`GitRunner` had no way to pass stdin or secret config** (Spec 011 §9). `GitRunOptions` added.
- Spec 087 (README badge): output paths (`badge/`) are written by appends and compactions and replace the tip's blobs (§6.1, §6.2, §6.5), the landed check covers them (§6.4), and they are the second exception to append-only (§6.6).

Done with this spec (doc only): work-breakdown Spec 026 scope and decisions, Specs 039, 052, 084 lines; Spec 006 §11 `AppendRunsAsync`; Spec 008 §7, §8 (`HistoryReader`, `HistoryRemote`); Spec 011 §9 (`GitRunOptions`).

## 16. Implementation phases

Built on `feat/spec-026-git-history-store` off `main`, one branch per phase (`phase/spec-026-git-history-store/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Needs Spec 006 (store contract) and Spec 011 phase 2 (`GitRunner`) in `main`; phase 2 needs Spec 008.

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Store | `1-store` | §2, §4.3, §4.4, §5, §6, §8 (`Xping.Core/Git`, `Xping.History/Git`), `AppendRunsAsync`, `GitRunOptions`, `HistoryRefGuard`, XPD042–XPD044: the read and write paths against `file://` and loopback HTTP remotes. | Contract, reading, writing, credentials except `TheCredentialFormFollowsTheProvider`. | — |
| | | Built in phase 1 without two parts that belong to specs not built yet: the outputs overload of `AppendRunsAsync` and output writes in compactions (Spec 087 §6.3, draft), and `record`'s change file and `changes/` deletes (Spec 083 §5.4). `IHistoryStore` had neither, so the store didn't either; the tree builder, rebuild and landed check take any path, and those specs add the checks and tests (`OutputsReplaceTheTipsBlobs`, `ALandedPushIsDetectedWithOutputs`, `ARebuiltAppendRewritesOutputs`, `ABadgeOnlyCompactionPushes`). Spec 083 phase 1 has since added the change file to appends and `changes/` deletes to compactions (`AChangeFileIsAppendedWithTheRuns`, `ACompactionCanDeleteAChangeFileItFolded`); the outputs part is still open. `CheckLocalInCiReadsTheLocalRef` is about `HistoryStores` and moves to phase 2. | | |
| 2. Remote and guard | `2-wiring` | §3.1, §4.1, §4.2, §7: adapters' `HistoryRemote`, `ProviderSecrets.HistoryReader`, `HistoryStores`, `docs/reference/history.md`. | Remote and guard; `TheCredentialFormFollowsTheProvider`. | 1 |
| 3. Provider record | `3-providers` | Apply Spec 010 §11: read credential, batch method, git floor, credential form, `[skip ci]` and push options, an SSH path if a deploy key won. Clear every *provisional* mark. Then the first steps of FU-006-0001 (the repacked year is 1 002 MB, Spec 010 §11.5): fold markers so `check` reads in two requests, and a 6 h settle time. The split, the shrink and the S1 remeasure were FU-006-0001's own (Spec 006 §12.1). | Updated theories; fold-marker and settle-time tests. | 2 (Spec 010 done) |
