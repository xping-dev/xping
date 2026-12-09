# History

Xping keeps test execution history in your own repository, on the history branch (default `xping-history`). It holds keys, numbers and failure signatures, never text a test or a machine produced. Contract: [`history.schema.json`](https://docs.xping.io/schema/history.schema.json). Design: [Spec 006](https://github.com/xping-dev/xping/blob/main/docs/specs/foundations/006-history-format.md).

## Layout

```
meta.json                 marks the branch as Xping history
runs/<name>.json          one file per CI job on the default branch, never edited
changes/<xx>/<sha>.json   findings counts of one default-branch commit, never edited
stats/state.json          compaction state
stats/tests/<xx>.json     per-test stats, 256 shards
stats/folded/<name>.json  fold marker for runs/<name>.json, empty on purpose
```

`xping compact` writes a fold marker for each run file it has folded into the stats, and deletes the marker when it prunes that run. The markers are empty files, not JSON: their names let `xping check` skip folded runs without reading `stats/state.json` first. Don't delete them.

Other files on the branch are ignored.

## Run files

`xping record` writes one run file per job: `runs/<commitSha>-<runId>-<jobAttempt>-<hash>.json`, where `hash` comes from the environment key, job name and matrix leg. Recording the same job twice gives the same name, so it is never counted twice.

A run file lists only tests that ran. Per test (key and build target):

| Outcome | When |
|---|---|
| `pass` | Every attempt passed. |
| `flaky` | The last attempt passed, an earlier one failed or timed out. |
| `fail` | The last attempt failed or timed out. |

Skipped, not-executed and inconclusive results aren't recorded. Neither are executions whose key two tests share. Retries are listed as `attempts`, with their failure signature.

**Never written:** failure messages (unless the excerpt below is on), stack traces, display names, source files and lines, assemblies, the runner name, custom properties, session IDs.

## Change files

A change file holds how many findings each rule raised on one change merged to the default branch, for [`xping stats`](#sharing-totals): `changes/<xx>/<commitSha>.json`, where `xx` is the SHA's first two characters. Only rule IDs and counts (findings and suppressed findings), the commit and its first parent, and when it was written: never messages, paths, test names or levels. One file per commit, whichever job writes it first.

`record` writes it on push runs only, in the same commit as its run files: it diffs the commit against its first parent and runs the same rules, config and policy as a pull request check (the authorship is unknown on a push, so the agent policy never applies). A depth-1 checkout is enough: `record` fetches the parent once at depth 1 and never deepens. It prints `Counted change 3f2b9c1: 2 findings, 1 suppressed.` after the run lines. A push of several commits counts only its tip, so the counts are a lower bound. A change it can't analyze is XPD072, a warning: the run is still recorded and the exit code doesn't change.

`compact` adds change files older than `history.retainDays` to `stats/state.json`'s `changeTotals` and deletes them, so `changes/` holds about `retainDays` of commits.

`stats/state.json` also keeps `prunedRuns`, the number of run files retention has deleted, so the run count survives retention.

## Failure message excerpt

Off by default. Turn it on in `.xping.yml`:

```yaml
history:
  failureMessages: excerpt
```

Each failed attempt then keeps an excerpt of its message: secrets redacted, normalized like the failure signature (paths, URIs, GUIDs, numbers, hex and times replaced, lowercased), and cut to 200 characters including a trailing `…`.

Redaction is best effort. It can't know your CI's own masked values, which is why the excerpt is opt-in. Each match becomes `<secret>`; for `key=value` forms only the value. Patterns, in the order applied:

| Pattern | Catches |
|---|---|
| `-----BEGIN [A-Z ]*PRIVATE KEY-----` up to the matching `END` line or end of text | PEM keys |
| `://[^/\s:@]+:[^/\s@]+@` → `://<secret>@` | Credentials in URLs |
| `(?i)\b(Authorization\|X-API-Key)\s*:\s*` then the rest of the line | HTTP auth headers (only the value) |
| `(?i)\b(bearer\|basic)\s+[A-Za-z0-9._~+/=-]{8,}` | Authorization headers, also after a key (`token: Bearer …`) |
| `(?i)(password\|passwd\|pwd\|secret\|token\|api[_-]?key\|access[_-]?key\|accountkey\|client[_-]?secret\|sig\|sharedaccesskey)\s*[=:]\s*("[^"]*"\|'[^']*'\|[^\s;,&]+)` | `key=value` secrets, connection strings, prefixed and camelCase names (`DB_PASSWORD=`, `access_token=`, `dbPassword=`) |
| `(code\|refresh_token\|access_token\|id_token\|device_code\|code_verifier\|client_secret\|token\|state)=[^&\s]+`, not after a letter, digit or `_` | OAuth form fields (only the value) |
| `"(code\|refresh_token\|…\|clientSecret)"\s*:\s*"…"` | OAuth fields in a quoted JSON body (only the value) |
| `\bgh[pousr]_[A-Za-z0-9]{36,}\b`, `\bgithub_pat_[A-Za-z0-9_]{20,}` | GitHub tokens |
| `\bgl[a-z]{1,6}-[A-Za-z0-9_-]{20,}` | GitLab tokens |
| `\b(AKIA\|ASIA)[A-Z0-9]{16}\b` | AWS access keys |
| `eyJ[A-Za-z0-9_-]*\.eyJ[A-Za-z0-9_-]*\.[A-Za-z0-9_-]+`, `\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*` | JWTs |
| `\bxox[abprs]-[A-Za-z0-9-]{10,}` | Slack tokens |
| `[A-Za-z0-9+/_-]{40,}={0,2}` | Long base64-like runs (Azure keys, SAS signatures) |

The list is fixed in code (`Xping.Core.Diagnostics.SecretScrubber`), the same list that scrubs diagnostics in a check result and Xping's own error output, except the long-run row: there it would hide runner paths and commit SHAs, so it applies to excerpts only. New patterns may be added in a minor release.

## Where history lives

In CI, history is read from and written to the repository the pipeline runs for, never the checkout's `origin` (on a GitLab fork pipeline `origin` is the fork). The URL comes from the CI provider's own variables:

| Provider | URL |
|---|---|
| GitHub Actions | `<GITHUB_SERVER_URL>/<owner>/<repo>.git` |
| GitLab CI | `<CI_SERVER_URL>/<project path>.git`; on a merge request pipeline, the MR's target project |
| Azure Pipelines | `<collection URI>/<project>/_git/<repo>`, each name percent-encoded |

The URL never holds a user name or token. There is no history (the command goes on with warning XPD042 naming why) when the server URL or repository is unknown, or when an Azure pipeline builds a repository outside Azure Repos.

Outside CI, and with `check --local`, Xping reads only `refs/remotes/origin/<history.ref>` in your clone. It never fetches: run `git fetch origin xping-history` first. Nothing outside CI writes history.

`history.ref` must not be the default branch or the branch being built: that is error XPD043 (exit 2). A pull request whose head branch has the same name isn't refused.

## Credentials

| Job | Credential |
|---|---|
| Read (`check`) | GitHub `GITHUB_TOKEN`; GitLab `CI_JOB_TOKEN`, except in a fork's merge request pipeline, which reads anonymously; Azure `SYSTEM_ACCESSTOKEN`. Unset: anonymous. |
| Write (`record`, `compact`, `backfill`, `history repair`) | `XPING_HISTORY_TOKEN` only, for the fetch and the push. Never the job token or the API token. |

Writes happen only on a push, scheduled or manual run on the default branch with `XPING_HISTORY_TOKEN` set. A pull request, merge queue, `workflow_run`, tag or unknown branch never writes.

The token reaches git as an `Authorization` header through the environment, never in a URL or an argument, with credential helpers and askpass turned off:

| Provider | Header |
|---|---|
| GitHub | `Basic` with user `x-access-token` |
| GitLab | `Basic` with user `gitlab-ci-token` for the job token, `oauth2` for an access token |
| Azure Pipelines | `Bearer` for a JWT (`SYSTEM_ACCESSTOKEN`, an Entra token); `Basic` with an empty user for a PAT |

These forms were checked on GitHub.com, GitLab.com and Azure DevOps Services. What `XPING_HISTORY_TOKEN` holds per provider:

| Provider | Writer |
|---|---|
| GitHub | A GitHub App installation token the job mints, with Contents: Read and write only |
| GitLab | A project access token (role Maintainer, scope `write_repository`); needs Premium or Ultimate to keep other Maintainers off the branch |
| Azure Pipelines | An Entra token for a service principal, set inside `AzureCLI@2` with `az account get-access-token`; nothing stored |

`xping init` prints the setup steps.

## Recording

`xping record` adds runs to history. It runs at the end of a default-branch CI job, reads that job's test results, and appends one run file per environment in one commit. On anything else (a pull request, another branch, no `XPING_HISTORY_TOKEN`) it refuses with XPD056 and exit 2, before it reads `.xping.yml`: a `record` step in a PR job is a wiring mistake to fix. A lost push (the remote unreachable, a timeout, 10 lost races) is warning XPD059 and exit 0. Exit codes: [exit-codes.md](exit-codes.md#xping-record).

**Run `record` when the tests fail.** History that sees only green runs has no failures to count. Run the step or job unless the run was cancelled, and don't let a failing test step end the job before it:

| Provider | Condition |
|---|---|
| GitHub Actions | `if: ${{ !cancelled() }}`, on a fan-in job too, whose `needs` would otherwise skip it |
| GitLab CI | `when: always` on the `record` job |
| Azure Pipelines | `condition: succeededOrFailed()` |

**Where it runs.** A run file is named after the commit, the run id, the job attempt of the job `record` runs in, and the environment's key, job name and matrix leg. So a job's run lands once only when it is recorded once, under its own key:

| Setup | Where `record` runs |
|---|---|
| One test job | At the end of that job. |
| JUnit or TRX results | In the job that ran the tests: these formats carry no environment, so they get the importing job's key. |
| Matrix legs (OS, database, …) | In each leg, with `--env` set from the matrix values. Or one `record --fan-in` job over session files; on GitHub only when each leg wrote its sessions with `xping capture --env`. |
| Shards of one test job | One `record --fan-in` job over session files. On GitLab each shard job may record itself instead. |

**Its own job, or a fan-in.** By default `record` writes only the environments of its own job (same job name and matrix leg). Results of other jobs, such as leftovers on a self-hosted runner that keeps `.xping/` between jobs, are left out with warning XPD060. `--fan-in` records every environment it finds, one file each: for one `record` job over session files other jobs uploaded. Shards on GitHub and Azure DevOps need it: they share job name, leg and attempt, so per-shard `record`s write the same path and every shard after the first is lost (XPD057). In a fan-in, each leg's file carries the `record` job's attempt and start time. On GitLab and Azure DevOps, don't retry a fan-in `record` job alone: its new job attempt records the same legs again under new names.

The filter can't tell apart siblings that share a job name and leg (shards, or GitHub matrix legs without `--env`). On a runner that keeps its workspace, pass `--results` with the job's own folder.

**The writer credential goes only into the `record` step**, after the tests, so test code never sees it. GitHub and Azure DevOps map secrets per step. GitLab sets CI/CD variables for the whole job, so scope `XPING_HISTORY_TOKEN` to an environment only the `record` and `compact` jobs declare, and run `record` in its own job: tests write sessions with `xping capture`, and a `record --fan-in` job reads them.

`xping init` writes these steps.

## Compacting

`xping compact` is the only command that writes `stats/`. It runs once a day, in a scheduled job on the default branch, with `XPING_HISTORY_TOKEN` mapped into the `compact` step only. It may run wherever `record` may (a push, scheduled or manual default-branch run); anywhere else it refuses with XPD056 and exit 2, before it reads `.xping.yml` (from `HEAD`; a depth-1 checkout is enough).

Each run, in one commit (`xping compact [skip ci]`):

1. **Verifies** the history up to the commit it compacts, exactly as `xping history verify` does ([Verifying history](#verifying-history)). A history that fails is never compacted: XPD061, exit 4, nothing written, until it is [repaired](#repairing-history). This also runs when there is nothing to fold, so tampering shows up the next morning. No separate `history verify` step is needed.
2. **Folds** every run started more than 6 hours before the job into the stats, and applies the FQN → fingerprint aliases first seen in them. Younger runs stay pending; `check` reads them anyway.
3. **Deletes** folded runs older than `history.retainDays` (or `--retain-days`), and drops a pending run that retention already passed (one recorded late).

```
Folded 58 runs into 41 stats shards.
Deleted 61 runs started before 2026-09-03T03:00:00Z (retainDays 90).
```

`--dry-run` runs every stage, verification included, with the same credential, and prints the same lines with "Would", then `Dry run: nothing written.` Use it to see what a lower `--retain-days` would delete before you set it.

A `record` that lands meanwhile is kept and stays pending. Two `compact` runs at once: one commits, the other prints `Another compaction landed first; nothing written.` and exits 0. A transient store failure is warning XPD059 and exit 0: the next day's run folds two days. A failed full fetch for verification is exit 2, since it would fail the same way every day. Run it off-peak, at a fixed minute rather than `:00`. Exit codes: [exit-codes.md](exit-codes.md#xping-compact).

## Backfill

A new history is empty, so every history verdict starts at "no baseline". `xping backfill` fills it from the CI provider's own records of past default-branch runs: it lists them through the provider's API, downloads each job's test results, and writes run files marked `"backfilled": true`, through the same projection and store `record` uses. Until a provider's source is built (GitHub artifacts, GitLab JUnit reports, Azure DevOps test runs), `backfill` stops with XPD079 there.

**Run it once, at adoption, in a manual default-branch job, then `compact` in the same job.** Backfilled runs are pending run files, and `check` reads every pending run until `compact` folds them; they are older than the settle time, so one `compact` right after folds them all. Run it before the first scheduled `compact` where you can (`xping init` is the natural moment): runs backfilled into an already compacted history fold late (XPD082), and "runs since last failure" can then be a lower bound. The job checks out `HEAD` (depth 1 is enough) and maps two credentials into the `backfill` step: `XPING_HISTORY_TOKEN`, as for `record`, and the provider API token that reads past runs.

| Provider | Job | API token |
|---|---|---|
| GitHub Actions | `on: workflow_dispatch`, `environment: xping-history` for the writer token | `GITHUB_TOKEN` with `permissions: { actions: read, contents: read }` |
| GitLab CI | A pipeline run from the UI (`rules: - if: $CI_PIPELINE_SOURCE == "web"`); the job declares the environment that holds `XPING_HISTORY_TOKEN` | `XPING_GITLAB_TOKEN`: a project access token with `read_api` and at least the Reporter role |
| Azure Pipelines | A manual run (`trigger: none`) | `SYSTEM_ACCESSTOKEN` mapped into the step; the build service needs "View builds", "View test runs" and "Read" on the repository |

```yaml
# GitHub Actions
on: workflow_dispatch
jobs:
  backfill:
    runs-on: ubuntu-latest
    environment: xping-history
    permissions: { actions: read, contents: read }
    steps:
      - uses: actions/checkout@v4
      - run: xping backfill
        env:
          GITHUB_TOKEN: ${{ secrets.GITHUB_TOKEN }}
          XPING_HISTORY_TOKEN: ${{ secrets.XPING_HISTORY_TOKEN }}
      - run: xping compact
        env:
          XPING_HISTORY_TOKEN: ${{ secrets.XPING_HISTORY_TOKEN }}
```

**What it imports.** Runs started from `--since` (default: now minus `history.retainDays`, and never before the history's `prunedBefore`) up to 6 hours ago; younger runs are left to `record`. Push, scheduled and manual runs on the default branch only. The walk goes oldest first. Each run is written whole, all its files in one commit, or not at all: a run with a job whose results failed to download or import is skipped (XPD080) and tried again next time. Runs are appended in batches of 100, one commit each. A run already in history is skipped whatever wrote it, matched by commit and run id, so a second backfill adds nothing and a backfill after `record` never doubles a run.

**Environment keys.** A past job's CI variables are gone, so JUnit and TRX results get a key built from what the provider's API says about the job, never from the machine `backfill` runs on. Where the API can't give every part `record` would have read, the files are still written and XPD083 counts them; their baselines may not match runs `record` writes. Session files written by the SDK or `xping capture` keep their own key. JUnit and TRX tests get name keys; the fingerprint aliases `record` finds carry them over.

**Resuming.** There is no state file: the history is the record of what was imported. `--max-runs` stops after that many runs added; the provider's rate limit, an unreachable provider or a lost push stops the walk too (XPD081, exit 0). In each case the finished batches stay. Run the job again to continue: runs already added are skipped without a download. A refused API token is XPD079 and exit 2.

```
Added 100 runs (212 run files) started 2026-10-02 to 2026-11-29.
Backfill done: 412 runs added, 30 already in history, 12 without results, 40 expired, 2 in settle time, 5 not imported (XPD080).
```

`--dry-run` runs every stage, downloads included, with the same credentials, and prints `Would add …` per batch, then `Dry run: nothing written.` Exit codes: [exit-codes.md](exit-codes.md#xping-backfill).

## Commits

Xping builds each commit with git plumbing on the fetched tip, never in a working tree, and pushes without force. If another job pushed first, it rebuilds on the new tip and tries again (up to 10 times). It never edits a run file, except that `history repair` may restore one's earlier bytes, and refuses a branch whose tip has no `meta.json` (a rollback that restores a deleted `meta.json` is checked on the commit it pushes).

Author and committer are `xping <history@xping.invalid>`, unsigned. Every message ends in `[skip ci]`, so the push doesn't start a pipeline:

| Operation | Message |
|---|---|
| One run file | `xping record: runs/<name>.json [skip ci]` |
| Several | `xping record: <n> run files [skip ci]` |
| Compaction | `xping compact [skip ci]` |
| Rollback | `xping history repair: roll back to <short sha> [skip ci]` |

On GitLab the push also sends the push option `ci.skip`.

## Verifying history

History is untrusted: anyone with the writer credential, a repository admin or a bug can change it. `xping history verify` fetches every commit of the history branch and checks, commit by commit, oldest first:

- run and change files are only added; a commit may delete one only if it is invalid, or in a compaction;
- `meta.json` is added by the first commit and never changed;
- `stats/` changes only in a compaction (a commit that changes `stats/state.json`);
- every compaction is exactly what Xping's fold gives on the commit before it, with the time, window, retention and producer in its `state.json`: same shards, same state, same run files folded and pruned, byte for byte. A compaction dated more than an hour after the check is a mismatch;
- the branch is linear: a merge commit is a mismatch;
- every history file at the tip is valid.

Commit messages are never trusted. Files that aren't history (a README, `badge/`) are ignored.

```sh
xping history verify
```

It runs in any CI job that can read the history branch, pull requests included, and writes nothing. Outside CI it refuses: a developer's clone of the branch is often shallow or blobless, and the replay needs every object.

Output: one XPD073 per mismatch on stderr, naming the commit, the path and what is wrong (at most 10 per commit and 100 in total; `--verbose` lists them all), then XPD061 with the last good commit. The last stdout line sums it up:

```
Verified `xping-history` up to 3f2b9c1: 1204 commits, 365 compactions replayed, 2711 files checked. Passed.
```

Exit codes: `0` passed (or no history yet), `4` failed, `2` when it couldn't verify (no CI, no history remote, the fetch failed, or a newer Xping wrote the history). See [exit codes](exit-codes.md#xping-history-verify).

**Cost.** Verification fetches the whole branch (up to ~2.75 GB per year of history at the size below; the fetch may take up to 30 minutes) and replays every compaction since the branch began, so it grows with the history's age.

**Rollbacks.** A commit whose history files are exactly those of an earlier good commit, plus every valid run and change file added since, is a rollback: it clears the mismatches of the commits it undoes. `history repair` writes one; a revert made by hand counts too. Verify prints one line per rollback before the summary:

```
Commits 9a8b7c6..5d6e7f8 were rolled back to 1a2b3c4 by 0f1e2d3.
```

## Repairing history

A history that fails verification is never compacted. To repair it:

1. **Read the report.** `xping history verify` names each bad commit and file (XPD073) and the last good commit (XPD061).
2. **Find the cause first.** Who pushed the bad commit (the provider's audit log), and did the writer credential leak? If it may have, rotate it (`xping init` prints the setup steps).
3. **Roll back.** Run `xping history repair` on the default branch with the credential `compact` uses, as a manual job beside the scheduled one. Run it with `--dry-run` first (`--verbose` lists every file it would restore or remove). It pushes one commit, `xping history repair: roll back to <sha> [skip ci]`, that restores the last good commit's `meta.json`, `stats/` and run files, keeps every valid run and change file recorded since, and drops invalid ones. Nothing is force-pushed and branch protection stays on. It verifies its own commit before it pushes, and if `record` pushes meanwhile, it starts over on the new tip and keeps that run too.
4. **Compact.** The next scheduled `compact` verifies the branch and folds the restored runs. Run it by hand to unblock at once.
5. **When repair exits 4** there is no good commit to roll back to: the first commit is bad, or the last good one has no valid `meta.json`. Reset: delete the history branch (lift its force-push and deletion protection for a moment) and let the next `record` start it again, or backfill it. Baselines start over.

```
Rolled back `xping-history` to 1a2b3c4: undid 3 commits, kept 41 run files and 2 change files added since, removed 1 invalid file.
```

The job, per provider, with the writer credential set as in your `compact` job:

| Provider | Job |
|---|---|
| GitHub Actions | A workflow with `on: workflow_dispatch` on the default branch: check out, mint the writer token as the `compact` workflow does, then `xping history repair --dry-run` (and, once the output looks right, without `--dry-run`) with `XPING_HISTORY_TOKEN` set on that step only. |
| GitLab CI | A job with `when: manual` and `rules: - if: $CI_COMMIT_BRANCH == $CI_DEFAULT_BRANCH`, in the environment that holds `XPING_HISTORY_TOKEN` (the one `record` and `compact` declare), running `xping history repair`. |
| Azure Pipelines | A pipeline with `trigger: none`, run by hand on the default branch, with `xping history repair` inside the same `AzureCLI@2` step that sets `XPING_HISTORY_TOKEN` for `compact`. |

**What a rollback costs.** The undone compactions' work is redone by the next `compact`. A rollback far back restores every run pruned since, which the next `compact` must read, within a 512 MiB read limit; past that, reset instead.

Exit codes: `0` pushed, nothing to repair, no history yet, or a dry run; `4` no good commit (XPD074); `2` the run may not write history (XPD056), the fetch or push failed or 10 pushes lost the race (XPD074), or a newer Xping wrote the history (XPD061). See [exit codes](exit-codes.md#xping-history-repair).

## Sharing totals

`xping stats` prints totals from your history: how long Xping has recorded, how many runs, test results, tests and environments, and how many findings each rule raised on analyzed changes merged to the default branch. Use it to show what Xping does for your team. It reads only your local copy of the history branch and never fetches, so fetch it first:

```sh
git fetch origin +refs/heads/xping-history:refs/remotes/origin/xping-history
xping stats
```

```
History       2026-03-04 to 2026-12-01, last compacted 2026-12-01
Runs          7830 recorded
Test results  1204312: 412 flaky, 1033 failed (0.1 % failed first time)
Tests         5012 in 3 environments
Changes       412 analyzed, 9 with findings (2026-03-10 to 2026-12-01)

Findings on analyzed changes:
  XP001  Assertion removed or weakened       6, 1 suppressed
  XP003  Test skipped, disabled or deleted   4
  XP009  Expected value changed             11

xping 2.0.0. Totals only: no repository, branch, test, file or user names. Nothing was sent anywhere.
```

The output holds only numbers, dates, rule IDs and titles, and fixed words: never a repository, branch, commit, test, environment, job, path or user. Check it, then paste it wherever you want to share it; Xping never sends it anywhere. `--format json` writes the same totals as [`stats.schema.json`](https://docs.xping.io/schema/stats.schema.json), and `--output <file>` writes them to a file. Every number covers the whole history, beyond retention. Changes count only what `record` analyzed on default-branch pushes, so they are a lower bound. Exit codes: [exit-codes.md](exit-codes.md#xping-stats).

## Size

Measured for 5 000 tests × 3 environments, 10 default-branch runs per weekday per environment, window 100, 90-day retention ([measurements](https://github.com/xping-dev/xping/blob/main/docs/specs/foundations/006-history-format.md#121-measured)):

| What | Size |
|---|---|
| `check` in CI (blobless partial fetch) | ~2.6 MB downloaded |
| Shallow clone of the branch (`--depth=1`) | ~121 MB |
| A full clone of the branch, per year of history | up to ~2.75 GB |

The last number is an upper bound. Keep developer clones off the branch with the negative refspec `xping init` prints.

TODO(spec 006 phase 3): stats files, the fold, and how to query history.
