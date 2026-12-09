---
spec: "039"
status: in-progress
depends_on: ["005", "007", "011", "012", "019", "022", "023", "024", "026", "027", "029", "032", "033", "034", "038"]
---

# Spec 039: `xping check --local`

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-039-xping-check---local) (pre-spec §6, §8; Q18, Q21). This file says exactly what to build.
> Contract: what `check --local` reads (§4), what it never touches (§5), which options it takes (§3), the result fields it adds (§7), and its exit codes (§8). Code: `CheckPipeline` in `Xping.Cli/Check` gains a local path; `BaseFreshness` and `ResultFreshness` are new.
> Two new diagnostics: XPD054 `ResultsPredateChanges` (warning) and XPD055 `LocalHistoryMissing` (info). One new result field, `inputs.base.fetchedAt` (additive, Spec 007 §3.2). No new exit code, config key or package.

## 1. Summary

`check --local` gives a developer or an agent the verdict a PR would get, before anything is pushed. It is Spec 038's pipeline with four inputs swapped:

| Input | CI (Spec 038) | Local |
|---|---|---|
| Base | The provider's PR base, fetched when missing | The merge base of `HEAD` with `origin/<default>`, never fetched (§4.1) |
| Changes | Committed, `M..H` | Committed, staged, unstaged, plus untracked test files (§4.2) |
| Results | Config `results` and `--results`; the store's sessions of this CI run | `--results`, else the latest local test run (§4.4) |
| History | Fetched from the provider | The local copy `refs/remotes/origin/<history.ref>`, never fetched (§4.5) |

Everything else is Spec 038's, unchanged: `DiffPipeline` and `CheckEvaluation` (Spec 027), the identity scan, the result shape, the stage names, the exit-code precedence. Nothing is posted.

Rules of thumb: **no network, ever** (§5). **Local sessions are never history** (Q21, the Q7 poisoning risk). **Stale inputs are named, not guessed around**: the base's age is printed (§7.2) and old results get a warning (§6).

## 2. Conventions

As Spec 038 §2. "Local mode" is `check --local`. "B, M, H" are Spec 011 §2's; locally H is `HEAD` and the head side is the working tree.

## 3. Command

```
xping check --local [--base <rev>] [--results <pattern>…] [--agent]
            [--format text|json|sarif] [--output <file>] [--verbose]
```

| Option | Locally |
|---|---|
| `--base` | Overrides `origin/<default>` (Spec 011 §4.1 rule 1). Resolved locally, never fetched. |
| `--results` | Replaces the store (§4.4). |
| `--agent` | Authorship `agent`, one signal (§4.6). Only with `--local`. |
| `--format`, `--output` | As Spec 038. |
| `--provider`, `--env`, `--no-comment` | Not allowed with `--local`: parse error, exit 64. Local mode reads no provider, has no CI job to name and posts nothing, so each would do nothing silently. |

`--agent` without `--local` is a parse error too (exit 64). In CI, Spec 050 detects authorship from commits and the provider; a flag in the workflow file would add nothing a PR author couldn't remove.

The skills (Spec 044) run `xping check --local --agent --format json`.

## 4. Pipeline

`CheckPipeline.RunAsync` with `CheckOptions.Local` set. The steps and stage names are Spec 038 §4's; only what differs is listed.

### 4.1 Startup and provider

`startup` as Spec 038 §4.1. There is no `provider` stage: no `ProviderDetection`, no `ReadContext`, no `ReadSecrets`, no lookups, no capability notes. This holds in a CI job too: `check --local` in CI is a local check of that checkout.

### 4.2 Git and diff analysis (`git`, `analysis`)

`DiffPipeline.Analyze` with:

```
ChangeRequest(RepoRoot, Mode: WorkingTree, ExplicitBase: --base, DiffBaseSha: null, DiffBaseRef: null,
              Head: null, ProviderCommitSha: null, PullRequestHeadSha: null,
              DiffExpected: true, ProviderMergeCommitPossible: false, AllowFetch: false)
```

- **Base.** `--base`, else the target of `refs/remotes/origin/HEAD` (Spec 011 §4.1 rule 5). Not the branch's upstream, which would hide commits already pushed (Q21). No `origin/HEAD` → XPD024 with Spec 011's hint (`git remote set-head origin --auto`, or `--base`). A shallow clone without the merge base → XPD024 at once (no deepening).
- **Changes.** Spec 011 §5's `WorkingTree` extras: every tracked change since M (committed, staged, unstaged), plus untracked files whose role is `Test`. Gitignored files never count, so `.xping/` is never part of the change.
- **Config.** Base side from M (`GitChangeSource.ReadFile`), head side from the working tree (Spec 027 §5.3, Spec 005 §10). An invalid working-tree `.xping.yml` is XPD009, exit 2. XPD011 comes from `ConfigLocation.IgnoredFiles` over `git ls-files -z --cached --others --exclude-standard`, so an untracked nested `.xping.yml` is reported too.
- **Text.** `DiffRequest.Title` and `Description` are `null`. `PullRequestText` holds the commit messages of `M..HEAD` only (Spec 011 §8).
- **Fingerprint search.** `FingerprintSearches.Create` picks `ForWorkingTree` in `WorkingTree` mode (Spec 033 §4.4).
- **Repo root.** `git rev-parse --show-toplevel` from the current directory; failure is XPD017, exit 2.

`Analyze` never returns `null` here: `DiffExpected` is `true`, so no base is XPD024.

Still in `git`: `BaseFreshness.Read` (§7.1) for `inputs.base.fetchedAt`. A failure leaves the field out; it never stops the check.

### 4.3 Uncommitted changes

`inputs.head.workingTree` (Spec 007 §3.2) is `true` when an uncommitted change was analyzed: the change set holds an untracked test file, or a path that `git status --porcelain=v2 -z --untracked-files=no --ignore-submodules=all` lists as changed in the index or the working tree. A path the change set dropped (a mode-only change, a symlink, a gitlink) doesn't count, nor does a dirty submodule. Spec 011 computes it in `Load` as `ChangeSet.HasUncommitted` (a field added to Spec 011 §10). `git status` honours `GIT_OPTIONAL_LOCKS=0`, so it refreshes stat data in memory without rewriting the index.

### 4.4 Results (`import`, `analysis`)

**Which source.** Config `results` is not read locally: it names the CI pipeline's artifact paths (Spec 005 §10), and locally those globs match old report files from every earlier run. So:

1. `--results` given: those patterns, through `ResultReader` as Spec 023 §4 says. A literal file or glob match is read as is; a store directory goes through store selection.
2. Otherwise the store `SessionStores.Find` gives (Spec 022 §6).

Store selection runs in local mode (Spec 022 §7.2): `ImportContext.Run` is `null`, so only the latest run is read, newest session per project.

`.xping/capture/` (Spec 080) is a second local source. Step 2 reads one of the two, never both (Spec 080 §6.3): the capture groups Spec 080 §6.2 selects locally (chained, on HEAD's line of history) when the newest ended at or after the store's latest run started (it wrapped that run, or came later) or the store has no run, else the store's latest run.

**Import.** As Spec 038 §4.4: `ListAsync`, the identity scan only for JUnit or TRX (`TestFiles.List` reads the working tree, Spec 012 §9.2), `ImportAsync`, `RunAssembler.Assemble`. The `ImportContext`:

- `Run`: `null`.
- `Environment`: `EnvironmentCapture.Build(null, null, HostFacts.Current)` (Spec 024 §3), a host-only key such as `macos-arm64` (Spec 024 §4.3). A session keeps its own environment (Spec 022 §5).

An import error (XPD001, XPD002, XPD003 on a literal file) is exit 2, as in CI. No results at all is not an error: rules that need results skip with XPD029, and the report says "Results: none."

Then the freshness check (§6), timed in `import`.

### 4.5 History (`history`)

The `history` section comes from the base side (M), as in CI.

1. `HistoryRefGuard` (Spec 026 §3.2): the default branch is the target of `origin/HEAD`, the current branch `git symbolic-ref --short HEAD`. XPD043 → exit 2.
2. The read is skipped when there are no baselines to look up (no diff tests and no failing executions), as Spec 038 §4.5.
3. `HistoryStores.OpenForRead(context: null, secrets: null, config, repoRoot, local: true)` → `GitHistoryStore.LocalRef` (Spec 026 §5.5): reads `refs/remotes/origin/<history.ref>`, never fetches, `GIT_NO_LAZY_FETCH=1`.
4. `HistoryView.LoadAsync` and `HistoryBaselines` as Spec 038 §4.5. The branch name for messages is the target of `origin/HEAD` (`main`), else the words `default branch`.

| State | Result | Diagnostic |
|---|---|---|
| The ref is there | `history.state: available` | — |
| The ref is missing | `missing`; diff-only verdicts | XPD055 (info), with the fetch command (§9) |
| A blob is missing (blobless clone), or the read fails | `unreadable`; diff-only verdicts | XPD042 with Spec 026 §5.5's `--refetch` hint |

**Refreshing the copy.** The fetch command in XPD055 and in the docs is

```
git fetch origin +refs/heads/<ref>:refs/remotes/origin/<ref>
```

not `git fetch origin <ref>`. The short form updates `refs/remotes/origin/<ref>` only when the remote's configured fetch refspec maps that branch, which a `--single-branch` or narrowed clone doesn't. The full refspec names the destination, so it works whatever the configuration, Q15's negative refspec included. The `+` allows the update after compaction rewrites the tip (Spec 041).

**Which CI environment.** A laptop key never equals a CI key (Spec 024 §4.3). XP002 compares with every environment (Spec 029 §7.1); XP005 cites the one Spec 032 §6.1 picks, `ownEnvironment: false`. The slowdown factor is never computed: the laptop key has no baselines (Spec 024 §9.3).

**Local sessions are never history.** Nothing in local mode writes history, and history is read only from the history ref. The local store is read only as current results (§4.4).

### 4.6 Rules and policy (`rules`, `policy`)

`CheckEvaluation.Evaluate(diff, null, run, baselines, fingerprints, authorship, time, ct)`. `hasDiffBase` is always `true`.

Authorship:

- `--agent`: `agent`, one signal, kind `agentFlag`, text `Marked as agent-authored by the caller.` The same signal as `analyze --agent` (Spec 027 §5.4, Spec 019 §7). The agent overlay then applies when either config side has `policy.agents` (Q18).
- Otherwise Spec 050's detection over the commits of `M..HEAD` (git signals only: there is no provider). Uncommitted changes have no commit, so they carry no signal. `AuthorshipVerdict.Unknown` until Spec 050 ships.

### 4.7 Result and report

`CheckResults.Build(CheckMode.Local, …)` (Spec 007 §12), diagnostics in Spec 038 §4.7's order: `check`'s own (XPD011, scan, import, XPD054, history), then the evaluation's.

| Field | Locally |
|---|---|
| `provider`, `repository`, `event`, `run`, `pullRequest` | Absent. |
| `base { sha, ref, fetchedAt? }` | `sha`: M. `ref`: `--base` as given, else `origin/<default>` (`ChangeRange.BaseRef`). `fetchedAt`: §7.1. |
| `head { sha, ref?, workingTree? }` | `sha`: `HEAD`. `ref`: `git symbolic-ref --short HEAD`, absent when detached. `workingTree`: §4.3, written only when `true`. |
| `changes` | The change set (Spec 027 §6.1). |
| `results[]` | `ResultRead.Files`. |
| `history { state, ref, runs }` | §4.5. Absent when history was skipped. |

Then the `--format` reporter, as Spec 038 §4.9. No posting stage, no comment, no summary, no log section (Specs 035, 036 already say so).

## 5. What local mode never touches

- **No network.** No provider adapter is created, so no HTTP client exists in the process. Git runs with `AllowFetch: false` and `GIT_NO_LAZY_FETCH=1` (Spec 011 §9), so no `fetch` and no lazy blob fetch (git ≥ 2.44; on older git a partial clone may still fetch a missing blob from `origin`, as Spec 011 §9 accepts). The history read is local (§4.5).
- **No writes to the repository.** No ref, index, config or working-tree file changes. `git status` honours `GIT_OPTIONAL_LOCKS=0`, but porcelain `git diff` refreshes and writes the index when it finds stat-only changes. So the working-tree diff runs with `-c diff.autoRefreshIndex=false` (Spec 011 §5), and a stat-dirty file then listed as modified whose decoded text equals its base side is dropped from the change set.
- **No files**, except the one `--output` names. Nothing is written to `.xping/` either: local mode only reads it.
- **No CI variables.** None are read, so the same checkout gives the same result on a laptop and inside a CI job.

## 6. Results that predate the changes (XPD054)

An agent edits a test, then runs `check --local` without re-running the tests. The results then describe code that no longer exists. `ResultFreshness.Check` warns:

1. **Edits** (gathered by the pipeline, §10): each file in the change set with a head side, role `Test` or `Production`, in an analyzed language (Spec 011 §6.2), with its modification time on disk (`lstat`). A symlink, or a file missing on disk (a sparse checkout, deleted but not staged), is skipped, as in Spec 012 §9.2. A stat that fails for another reason skips the file with a verbose log line; it never stops the check. Production code counts too: a fix to the class under test after the run also makes XP005's failures stale. Other files (docs, config) don't.
2. **The time each edit is compared with.** A session's end is its `endedAt`, else `startedAt`; sessions without either are left out.
   - A `Test` file that some session ran tests from (an execution whose `identity.source.file` is the path): the **oldest** end among those sessions. A re-run of that file's project makes it fresh; a re-run of one target only (`dotnet test -f net9.0`) doesn't, since Spec 022 §7.2 keeps the other target's older session.
   - Any other edited file (production code, a test file no session names, results without source paths such as most JUnit): the **oldest** end among the sessions. Every project may depend on it, and Spec 022 §7.2 keeps older sessions for projects a re-run didn't cover.
   - No session has a time (a JUnit file without timestamps): no check, and one verbose log line says so.
3. An edit later than its compared time is **stale**. Any stale edit → one XPD054 (warning), naming the stale file with the newest modification time, the count of other stale files, and that file's own compared time:

   ``Results predate your changes: `tests/CartTests.cs` (and 2 other files) changed after the test run that covers it ended (2026-12-02T13:55:10Z). Re-run the tests, then check again.``

A warning, never an exit code: the diff rules don't use results, and XP005 is `info`. No results at all gives no XPD054; "Results: none." already says it.

Modification times, not commit times, because uncommitted edits have no commit. A `git checkout` or `git pull` that rewrites a changed file sets its time too, which is right: results from before a branch switch are from another branch. Ends, not starts, are compared: a file saved while its tests ran is most likely already built into them, and comparing with starts would warn on every edit-and-run loop.

## 7. The base's age

### 7.1 `inputs.base.fetchedAt`

A stale `origin/<default>` widens the diff with commits other people have since merged. The output says how old the local copy is, so the user knows to fetch. `BaseFreshness.Read(git, repoRoot, baseInput)`:

1. The base input's full ref name: `git rev-parse --verify --symbolic-full-name --end-of-options <input>` (without `--verify`, git echoes `--end-of-options` as a line of its own). Only a remote-tracking ref (`refs/remotes/<remote>/<branch>`) has an age; a SHA, a tag or a local branch gives none.
2. **Reflog**: the time of the ref's newest reflog entry (`git reflog show -n 1 --date=unix --format=%gd <ref>`). Git writes one whenever a fetch, pull or push moves the ref (`core.logAllRefUpdates`, on by default in non-bare repos). `git clone` logs only `refs/remotes/<remote>/HEAD`, so when that points to the ref, its reflog is scanned (`git reflog show --date=unix --format=%gd%x00%gs <ref>`) for the newest entry whose subject starts with `clone:`, which counts too. Its other entries don't: `git remote set-head` (XPD024's own hint) logs one each time it runs, even when nothing moved.
3. **`FETCH_HEAD`**: a fetch that found nothing new writes no reflog entry, but it rewrites `FETCH_HEAD` (`git rev-parse --git-path FETCH_HEAD`). Its modification time counts when one of its lines ends `branch '<branch>' of <url>`, where `<branch>` is the ref's branch and `<url>` matches the remote's URL as git writes it: `git ls-remote --get-url <remote>` (local: it applies `url.*.insteadOf` and contacts nothing), with the user part removed (`user@` before the host in a URL with a scheme or in the scp-like form `git@github.com:acme/shop`, and a password with it), then a trailing `/` and `.git` dropped on both sides. So a fork workflow's daily `git fetch upstream` doesn't make a stale `origin/main` look fresh, and a later `git fetch origin xping-history` lists only that branch. `<remote>` and `<branch>` come from the default mapping only: `<remote>` is the longest configured remote name (`git remote`) that, with a `/`, prefixes the part after `refs/remotes/`, and `refs/heads/*:refs/remotes/<remote>/*` must be among its fetch refspecs, a leading `+` ignored (`git clone` writes `+refs/heads/*:refs/remotes/origin/*`). Otherwise `FETCH_HEAD` isn't used.
4. `fetchedAt` is the later of the two, UTC, ISO 8601 with `Z`, second precision. Neither → absent.

### 7.2 Text

Spec 034 §6.1's local line 1 gains the age, measured from `timing.startedAt`:

``Local check: base origin/main 1a2b3c4 (fetched 3 days ago), head 5d6e7f8 plus uncommitted changes.``

| Age | Words |
|---|---|
| under 1 hour (or `fetchedAt` after `startedAt`) | `fetched under an hour ago` |
| 1 to 47 hours | `fetched 1 hour ago`, `fetched 5 hours ago` (whole hours, rounded down) |
| 48 hours or more | `fetched 3 days ago` (whole days, rounded down) |

No `fetchedAt` or no `timing`: the parenthesis is left out. The age never adds a diagnostic and never changes the exit code. The verbose log gets the line `base origin/main 1a2b3c4, fetched 2026-11-29T08:14:03Z`.

### 7.3 Determinism

`fetchedAt` is a fact of the repository, like M, so it stays in the result and in `CheckResultJson.ForComparison`. It is the one `inputs` field a fetch that brings nothing new can change; Spec 007 §3.1 names it beside `timing`. End-to-end tests pin it: `TempGitRepo` creates remote-tracking refs with a fixed `GIT_COMMITTER_DATE` (git stamps reflog entries with the committer date) and no `FETCH_HEAD`.

## 8. Exit codes

The precedence is Spec 038 §6.3's. Exit 2 locally:

| Code | Cause |
|---|---|
| XPD009, XPD003 | The working-tree `.xping.yml` is invalid, or of another major `schemaVersion`. |
| XPD017 | Not a git repository. |
| XPD024 | No `origin/HEAD` and no `--base`; `--base` not a commit; no merge base (shallow or unrelated); the base commit missing for the config read; a blob of a changed file missing from a partial clone (no lazy fetch, Spec 011 §9), with Spec 026 §5.5's `git fetch --refetch --no-filter origin` hint. |
| XPD043 | `history.ref` is the default or current branch. |
| An `error` from `ResultReader` | A `--results` file that can't be read or imported (Spec 023 §4.3). |
| XPD046 | The `--format` output can't be written. |

64: a parse error, including the option combinations of §3. Exceptions are contained as Spec 038 §6.2 says, without its `provider` and `posting` rows: in `history` XPD042, elsewhere XPD018 and exit 70.

`1` for a `block` finding, else `0`: the same verdict as CI. The skills read `exitCode` from the JSON (Spec 044).

## 9. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD054 | `ResultsPredateChanges` | warning | §6: a changed test or production file was modified after the results it is compared with ended. Names the newest stale file, the count of other stale files, and that file's compared time. |
| XPD055 | `LocalHistoryMissing` | info | §4.5: local mode found no `refs/remotes/origin/<history.ref>`. ``No local copy of the history branch `origin/xping-history`; verdicts use the diff only. To compare with CI history: `git fetch origin +refs/heads/xping-history:refs/remotes/origin/xping-history`.`` |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the existing sync test covers them. XPD053 is Spec 038's; these are the next free codes. XPD055 is info, not warning: a repo that never ran `record`, or a developer who doesn't want the branch, is a normal state.

## 10. C# API

```csharp
// Xping.Cli/Check
internal sealed record CheckOptions(
    string? Base, IReadOnlyList<string> Results, string? Env, ProviderChoice Provider,
    ReportFormat Format, string? Output, bool NoComment,
    bool Local, bool Agent);                                  // new: §3

internal static class BaseFreshness
{
    // §7.1. Null when the input isn't a remote-tracking ref or git records no time. Never throws
    // except OperationCanceledException.
    public static DateTimeOffset? Read(GitRunner git, string repoRoot, string baseInput, CancellationToken ct);
}

internal static class ResultFreshness
{
    // §6. Pure: modification times are passed in.
    public static FreshnessResult Check(TestRun run, IReadOnlyList<ChangedFileTime> edits);
}

// Fresh; NoTimes (no session has a time: the pipeline logs the verbose line); Stale (XPD054).
internal abstract record FreshnessResult { /* Fresh | NoTimes | Stale(Diagnostic Diagnostic) */ }

internal sealed record ChangedFileTime(string Path, bool IsTest, DateTimeOffset Modified);  // IsTest: role Test (§6 step 2)
```

```csharp
// Xping.Core/Results (Spec 007 §12): the base part of CheckInputs gains
DateTimeOffset? FetchedAt;                                // §7.1; null: absent

// Xping.Core/Changes (Spec 011 §10)
public sealed record ChangeSet(…, bool HasUncommitted);   // new: §4.3; false in Commits mode
```

- `CheckPipeline` keeps one `RunAsync`. `Local` swaps the steps of §4.2–§4.5, skips `provider` and `posting`, and builds the result with `CheckMode.Local`.
- The edit times for `ResultFreshness` are read by the pipeline, so the check stays pure and testable without a file system.
- `CheckCommand` validates the option combinations of §3 with System.CommandLine validators, so they exit 64 before anything runs.

## 11. Decisions

| Question | Decision |
|---|---|
| Separate pipeline or a mode | A mode of `CheckPipeline` (§10). Local and CI share every stage after the inputs. |
| Provider in a CI job | Never read with `--local` (§4.1). A local check of a CI checkout gives what a laptop would. |
| Config `results` locally | Not read (§4.4). Its globs name CI artifacts and would mix every earlier run's report files. `--results` or the store. |
| Store vs capture group | One of them, the newer by the rule in §4.4 (Spec 080 §6.3). |
| History refresh command | The full refspec (§4.5), which works with Q15's negative refspec. |
| Missing local history | Info XPD055 with the fetch command (§9), not a warning. |
| Staleness reference times | File modification times (§6). A test file against the oldest end of the sessions that ran it; anything else against the oldest end of all. Tests and production code in analyzed languages count. |
| Base age source | The ref's newest reflog entry or a `FETCH_HEAD` that lists its branch, whichever is later (§7.1). A new optional field `inputs.base.fetchedAt`, so agents see it too. |
| CI-only options with `--local` | Parse errors (§3), not ignored. |
| `--agent` in CI | Not allowed (§3): CI authorship is Spec 050's. |
| Budget | Spec 038's stages and 30 s; locally no `provider` and no `posting`. Over budget prints timings only. |

## 12. Tests

### 12.1 Unit (`Xping.Cli.Tests/Check`)

- `ResultFreshness`: `AnEditAfterTheOldestEndWarns` / `AnEditBeforeTheOldestEndIsFresh` / `AnEditBetweenTheOldestAndNewestEndIsStale` / `ARerunOfAnotherProjectDoesNotHideAStaleTest` / `ARerunOfTheTestsOwnProjectMakesItFresh` / `ARerunOfOneTargetDoesNotHideTheOther` / `AProductionEditIsComparedWithTheOldestEnd` / `NoSessionTimeIsNoTimes` / `NoResultsMeansNoWarning` / `TheMessageNamesTheNewestStaleFile` (a fresh newer test edit isn't named or counted)
- In `Xping.Cli.IntegrationTests/Check/Local`: `OnlyTestAndProductionFilesInAnalyzedLanguagesAreTimed` / `AFileMissingOnDiskIsSkipped`
- `CliCombinations`: `ProviderEnvAndNoCommentWithLocalExit64` / `AgentWithoutLocalExits64`
- In `Xping.Reporters.Tests/Text`: `TheLocalLineShowsTheBaseAge` (each row of §7.2) / `NoFetchedAtLeavesTheAgeOut`

### 12.2 End to end (`Xping.Cli.IntegrationTests/Check/Local`)

`TempGitRepo` (Spec 011) with a `file://` `origin` whose `remote.origin.uploadpack` is a script that writes a marker file, so any fetch, lazy blob fetch included, is seen. Remote-tracking refs and `origin/HEAD` are set with `git update-ref` and `git symbolic-ref` under a fixed `GIT_COMMITTER_DATE`. Sessions from `samples/sessions/` copied into `.xping/sessions/` with chosen names and times. History built with Spec 006's writer under `refs/remotes/origin/xping-history`. Every test passes a `FakeProviderAdapter` that fails on any call.

Breakdown acceptance:

- `UncommittedTestWeakeningIsAFinding`: an unstaged edit that removes an assertion → XP001 in the JSON, `head.workingTree: true`; the marker file is absent and the fake adapter was never called (`LocalModeNeverTouchesTheNetwork`).
- `PushedAndUncommittedChangesAreBothChecked`: a branch with 2 commits pushed (its own upstream at the second) plus uncommitted edits → findings from all three, `base.sha` the merge base with `origin/main`.
- `LocalSessionsAreNeverHistory`: a history branch with a duration baseline and 15 local sessions with a loosened timeout → the same XP002 verdict as with the history branch alone.
- `NoHistoryBranchIsDiffOnlyWithANote`: `history.state: missing`, XPD055 with the full refspec command.
- `ResultsOlderThanTheNewestEditWarn`: XPD054.

Then:

- `UntrackedTestFilesCountAndIgnoredFilesDont` / `AStagedOnlyChangeCounts`
- `NoOriginHeadExits2WithAHint` / `AnExplicitBaseOverridesOriginHead` / `AShallowCloneWithoutTheMergeBaseExits2` / `AnInvalidWorkingTreeConfigExits2` / `AHistoryRefOnTheDefaultBranchExits2` / `AnUnreadableResultsFileExits2`
- `TheWorkingTreeConfigIsTheHeadSide` (an uncommitted `.xping.yml` that lowers XP001 doesn't lower it: the base side still applies; one that raises it does)
- `ConfigResultsAreNotReadLocally` (a config `results` glob matching an old JUnit file is ignored)
- `OnlyTheLatestRunIsRead` (two runs 10 minutes apart; the older one's failures don't appear)
- `AgentAppliesTheOverlay` (`policy.applied: agent`, signal `agentFlag`)
- `Problem3Locally`: Spec 032 §13.2's fixture through the command → the shape of Spec 007's `problem3-triage.json`: `mode: local`, outcome `pass`, two XP005 `info` verdicts (`rerun`/`flakyOnMain`, `investigate`/`neverFailsOnMain` with a `changeLink`) from history of another environment, `base.fetchedAt`, `head.workingTree: true`. Not byte for byte: that sample is hand-written (fixed SHAs, other test names and counts), so no real repository reproduces it. The fixture leaves `src/Billing/FeeCalculator.cs` uncommitted and sets its modification time before the sessions' ends (`File.SetLastWriteTimeUtc`), so no XPD054.
- `ABlobMissingFromAPartialCloneIsXPD042`
- `FetchedAtComesFromTheReflogOrFetchHead` (a clone's default `+refs/heads/*` refspec, an scp-like `git@host:path` URL and an `insteadOf` rewrite, each through `remote.origin.url` with `FETCH_HEAD` written in git's form; no reflog, reflog only, a fresh clone with only the `origin/HEAD` entry, `remote set-head` after it doesn't count, a newer `FETCH_HEAD` for `main`, a newer `FETCH_HEAD` for another branch or another remote's URL only)
- `ADirtySubmoduleIsNotAnUncommittedChange`
- `CheckLocalInACiJobReadsNoProvider` (GitHub variables set; the result has no `provider` and the fake adapter was never called)
- `NothingIsWritten` (with a stat-dirty tracked file: the repo's refs, index and `.xping/` are byte-for-byte the same after the run, and the file is not in the change set)
- `TheSameInputsGiveTheSameBytes`

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Cli/Commands/CheckCommand.cs` | `--local` calls `CheckPipeline`; `--agent` added; the §3 combinations are parse errors. `NotImplemented` goes from `check`. |
| `Xping.Cli/Check` | `CheckOptions.Local`, `Agent`; the local steps (§4); `BaseFreshness`, `ResultFreshness`, `FreshnessResult`, `ChangedFileTime`. |
| `Xping.Core/Changes` | `ChangeSet.HasUncommitted` (§4.3). |
| `Xping.Core/Results`, `Xping.Reporters/Json` | `FetchedAt` on the base part of `CheckInputs`; the writer and reader (Spec 007). |
| `schema/check-result.schema.json` | `inputs.base.fetchedAt` (string, `date-time`). |
| `samples/check-results/problem3-triage.json`, `problem3-triage.txt` | The JSON gains `base.fetchedAt` and `head.workingTree: true`, so both are in a golden; its text twin (Spec 034 §9) gains line 1's age and `plus uncommitted changes`. |
| `Xping.Reporters/Text` | Line 1's age (§7.2). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD054, XPD055. |
| `docs/reference/exit-codes.md` | The local rows of §8 beside Spec 038's section. |
| `docs/specs/followups/gitlab-component/.gitlab-ci.yml` | Its smoke test passed `--local` and expected 69 (not implemented). Dropped: Spec 057's component installs only and runs no command, as Spec 056's action. |

No new package or exit code.

### Out of scope

- The skills and the AGENTS.md text that call `check --local` (Spec 044, Spec 043).
- Writing `.xping/capture/` groups and reading them in CI (Spec 080).
- Authorship detection from commits (Spec 050).
- An MCP server around `check --local` (Spec 078).

## 14. Risks

- **A stale `origin/<default>`** widens the diff with others' merged commits, which can add findings that aren't the developer's. The age is printed (§7) so they can fetch. A diagnostic past a threshold was left out: any threshold is arbitrary, and the age is in the JSON for agents.
- **A stale local history copy** gives older baselines. Same trade-off: it is the developer's copy, refreshed by the command in XPD055. The text reports the runs it covers.
- **Modification times can lie.** A tool that touches files (a formatter on save, a branch switch) makes results look stale; a restored backup can make them look fresh. The warning is a hint, never a verdict.
- **Git without `GIT_NO_LAZY_FETCH`** (before 2.44) in a partial clone may fetch a missing blob from `origin`. The same accepted gap as Spec 011 §9 and Spec 026 §5.5.
- **A developer runs tests on another branch, then switches.** Results from the other branch are read if they are the latest run. The branch switch rewrites changed files' times, so XPD054 usually shows.

## 15. Conflicts found while writing this spec

- **Spec 034 §15 left the base's age to this spec.** `inputs.base.fetchedAt` (§7.1) and line 1's parenthesis (§7.2). Spec 007 §3.2 and Spec 034 §6.1 updated.
- **The breakdown's refresh command `git fetch origin xping-history`** updates `refs/remotes/origin/xping-history` only when the remote's fetch refspec maps the branch (not in a single-branch clone). The full refspec instead (§4.5), in XPD055. Breakdown updated.
- **Spec 026 §5.5 makes a missing local ref "no history" with no diagnostic, while its §9 gave XPD042 a "local, ref missing" hint.** The breakdown asks for a note. A missing local ref is XPD055 (info); XPD042 keeps only real read failures. Spec 026 §5.5 and §9 updated.
- **Spec 022's `StoreSelection.LatestEnd`** was meant for this spec's warning, but `ResultReader` hides the selection, and `--results` files need the same check. The check reads session ends from `TestRun.Sessions` (§6): per test file the oldest end of the sessions that ran it, else the oldest end of all. `LatestEnd` removed from Spec 022 §3.
- **Spec 038 §4.4 reads config `results`.** Locally it isn't read (§4.4). Spec 005 §10's `results` row notes it.
- **Spec 007 §3.2's `head.workingTree`** had no rule for when it is set. §4.3 gives one; Spec 011 §10 gains `ChangeSet.HasUncommitted`.
- **The breakdown says "never writes anywhere outside `.xping/`".** Local mode writes nothing at all except `--output` (§5). Breakdown updated.
- **The GitLab component's smoke test** relied on `--local` exiting 69 (§13). It went with Spec 057, as the action's went with Spec 056.
- **Breakdown dependencies** listed 038, 011, 022. Also 005, 007, 012, 019, 023, 024, 026, 027, 029, 032, 033, 034. Updated.

## 16. Implementation phases

One phase on `feat/spec-039-check-local` off `main` (AGENTS.md, Workflow). It starts when Spec 038 phases 1–3 and Spec 011 phase 3 (local mode) are in `main`.

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Local mode | `1-check-local` | §3–§10 and §13 | All of §12; `dotnet build` clean, `dotnet test` and `dotnet format --verify-no-changes` pass | — (Spec 038 phases 1–3 and Spec 011 phase 3 in `main`) |
