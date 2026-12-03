---
spec: "055"
status: ready
depends_on: ["020", "021", "022", "023", "024", "043", "047", "052"]
---

# Spec 055: Backfill Source — GitHub Artifacts

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-055-backfill-source--github-artifacts). This file says exactly what to build.
> Contract: `GitHubBackfillSource` (internal) behind Spec 052 §7's `IBackfillSource`, returned by `GitHubAdapter.CreateBackfillSource`; `GitHubArtifactDownload` (internal), which follows the artifact download's one redirect (§7.2; Spec 054 §7.1's `GitLabReportDownload` is the only other code that does). Two `backfill` options, `--artifact` and `--workflow` (§3). Recorded fixtures in `samples/providers/github/backfill/`. Projects: `Xping.Providers.GitHub`, `Xping.Providers.Abstractions`, `Xping.Cli` and their tests.
> No new diagnostic, exit code, config key, package or public schema. Every failure is one of Spec 052's (XPD079, XPD080, XPD081, XPD083).
>
> **O1 decided by the user, 2026-12-03.** GitHub serves every artifact download by a `302` redirect from `ApiUrl` to Azure Blob Storage. This spec follows that one redirect under a narrowly scoped exception to AGENTS.md's outbound rule (§7.2), which AGENTS.md now states (§15, O1).

## 1. Summary

Spec 052 built `xping backfill` and left the provider calls to a source per provider. This is the GitHub source. GitHub keeps no test results of its own: a team's test job uploads them as a workflow **artifact**, a zip kept for the repository's retention period (90 days by default). For each past default-branch workflow run, the source lists the run's artifacts, picks the ones it knows how to attribute (§5.1), binds each to the job attempt that uploaded it (§5.2), downloads and unzips them (§6), and core imports the files exactly as `record` would (Spec 052 §4.7).

Unlike GitLab and Azure DevOps, an artifact belongs to a **run**, not to a job: its API record has no job and no attempt. So:

- **The attempt** comes from time: a run's attempts never overlap (GitHub starts a re-run only after the run completed), so the attempt whose window holds the artifact's `created_at` is the one that uploaded it. Deterministic and exact, from API data only (§5.2).
- **The job**, for JUnit and TRX, comes from the artifact's name: a convention `init`'s templates follow (`xping-results.<job id>[.<leg>]`), or a mapping the user gives with `--artifact` (§3, §5.1). Session files carry their own job (Spec 008 §9) and need no name. An artifact whose job the source can't name contributes session files only; its JUnit and TRX are left out, never guessed (Spec 052 §7.2, O3).

Rules of thumb, as Specs 047, 053 and 054: **only values the API or the context gave, and the user's option values, enter a URL**, shape-checked; **a file the source can't attribute exactly is left out**; **only `ApiUrl` is called, plus the one blob-storage redirect of an artifact download (§7.2, O1)**.

## 2. Conventions

As Spec 047 §2: `ApiUrl` is `GITHUB_API_URL`, joined as Spec 035 §10 does; `{repo}` is `ProviderContext.Repository` split into owner and name, each escaped with `GitHubApi.Segment`. Timestamps are parsed as Spec 047 §4 (ISO 8601 with offset, into UTC); GitHub gives whole seconds. GitHub's REST API version `2022-11-28` and its docs as of 2026-12; cells marked *(expected)* are confirmed by §10's checks.

Terms: a **run** is a GitHub workflow run, Spec 052's run; an **attempt** is one of its attempts (`run_attempt`); a **job** is a job record of the jobs API (one job of one attempt); an **artifact** is one uploaded zip. Spec 052 §7.2: the run attempt is also the job attempt on GitHub.

## 3. Options and creating the source

### 3.1 Options

Two options, GitHub only, passed to the source in `BackfillSourceOptions` (Spec 052 §7.1, added there):

```
xping backfill … [--artifact <name>[=<workflow file>:<job id>[:<leg>]]]… [--workflow <workflow file>]…
```

- `--artifact` (repeatable, at most 50): an artifact name the source reads besides §5.1's convention. With `=<workflow>:<job>[:<leg>]`, every JUnit and TRX file in that artifact, in runs of that workflow, is attributed to that job and leg: the user's statement, never Xping's guess. Without it, only session files are read from the artifact. For teams whose existing test artifacts (`test-results`, `trx-ubuntu`) predate Xping: those are the artifacts that exist at adoption, when history is empty (§14).
  - `<name>`: 1 to 256 characters, none of the characters GitHub refuses in artifact names (`"` `:` `<` `>` `|` `*` `?` `\` `/`, CR, LF), and no `=` (the first `=` ends the name). Matched to artifact names ordinal ignoring case *(expected: GitHub compares names that way; check 7)*.
  - `<workflow file>`: the file name under `.github/workflows/` (`ci.yml`), `^[A-Za-z0-9._-]+\.ya?ml$`. The job identity then reads as Spec 024 §5.1 builds it (`ci.yml:test`).
  - `<job id>`: the job's key in the workflow (`GITHUB_JOB`), `^[A-Za-z_][A-Za-z0-9_-]*$` (GitHub's rule for job ids).
  - `<leg>`: the value the job's `capture` or `record` would pass as `--env` (Spec 043 §7.7), validated as `--env` is (Spec 024 §7). Everything after the second `:`.
  - Two rules with one name (ignoring case) and one workflow, or one name twice without a job, are a parse error. One name in two workflows is two rules (`test-results=ci.yml:test`, `test-results=nightly.yml:test`); a name with a job in one workflow and without one is a parse error too, since a run of that workflow would match both.
- `--workflow` (repeatable, at most 20): list runs of these workflow files only (§4.2), `^[A-Za-z0-9._-]+\.ya?ml$`. Default: every workflow. A repository with a deploy, a CodeQL and a docs workflow on the default branch spends one artifact listing per run of each (§7, Calls); naming the test workflow cuts that.

Malformed values are parse errors (exit 64, Spec 052 §3). Either option with a provider other than GitHub is XPD079 with the new reason `OptionNotSupported` (Spec 052 §4.4, added there): ``backfill option --artifact applies to GitHub only.``, exit 2. The provider is known only after detection, so it can't be a parse error.

### 3.2 Creating the source

`GitHubAdapter.CreateBackfillSource(context, secrets, http, time, options)` (Spec 052 §7.1) returns, in this order:

| Case | Result |
|---|---|
| `ApiUrl` unknown, or `Repository` without exactly one `/` | `UnsupportedRepository` with that reason |
| `secrets.Api` (`GITHUB_TOKEN`) absent | `NoToken`; the permission text is §7's |
| Otherwise | `Available`, a `GitHubBackfillSource` |

No call is made here.

## 4. Runs (`ListRunsAsync`)

### 4.1 Artifact index

Before any run is listed, the repository's artifacts are read once:

```
GET /repos/{repo}/actions/artifacts?per_page=100&page={n}
```

Each artifact whose name matches a §5.1 rule's name shape (the convention, or any `--artifact` name; the workflow part is checked later against the run) and has a positive `id`, a `name`, `size_in_bytes` ≥ 0, `expired`, `created_at` and a positive `workflow_run.id`, is put in an index by `workflow_run.id`. Every other artifact, including a matching name without those fields, is ignored without a mention. Pages run until a page holds fewer than 100 artifacts, or until every artifact of a page was created before `since`: an artifact is created during its run, so after the run's `created_at` *(expected: newest first; check 6. If the order isn't, every page is read; retention bounds them)*. An artifact id seen twice is read once.

Runs whose id isn't in the index are **not listed**: they have nothing to import, and finding that out per run would cost one call per run on every rerun (Spec 052 §15), the bulk of the hourly budget in a repository with deploy and scan workflows. A run whose artifacts were uploaded after the index was read (impossible for runs older than the settle time, Spec 052 §4.6) is listed by the next backfill.

### 4.2 Run listing

```
GET /repos/{repo}/actions/runs?branch={defaultBranch}&status=completed&exclude_pull_requests=true
    &created={from}..{to}&per_page=100&page={n}
GET /repos/{repo}/actions/workflows/{file}/runs?…same…            (with --workflow, once per file)
```

- `defaultBranch` is `query.DefaultBranch`, escaped; `{file}` is the `--workflow` value, escaped; `from` and `to` are written `yyyy-MM-ddTHH:mm:ssZ` (UTC, whole seconds: `from` rounded down, `to` rounded up). GitHub's `created` range is inclusive at both ends; the client filter below keeps `[since, until)`.
- **The 1 000 cap.** GitHub returns at most 1 000 runs for a query with `branch`, `status` or `created` (its docs). So the range is cut into **windows**: the first request of a window reads `total_count`; over 1 000, the window is halved at its midpoint (whole seconds) and the newer half is read first, recursively. A window of one second still over 1 000 is `Unreachable` ("more than 1 000 runs started in one second"). Within a window, pages run until a page holds fewer than 100 runs or 10 pages are read. The split depends only on `total_count`, so the same data gives the same requests.
- **Newest first.** Windows are read newest first; within a window GitHub sorts by `created_at` descending *(expected; check 6)*. With `--workflow`, the per-file listings are merged by `created_at` descending, then `id` descending. A run id seen twice (a window boundary) is read once. Pages are offsets: a run that leaves `status=completed` while its window is paged (someone re-runs it) shifts the later pages by one, so one run can be missed; a rerun lists it, as Spec 052 §5.3's resume does for any skipped run. Accepted, as Spec 054 §4.2.
- The listing ends at `since`: the oldest window's lower edge.

`status=completed` is the run's latest attempt; a run being re-run is not listed (Spec 052 §5.1: no run still in progress), and a later backfill takes it. Then §4.3 and §4.1's index filter each run.

### 4.3 Client check

Each run is checked again on the client, since a filter the server ignores must not widen the import. A run is **listed** only when all hold; otherwise it is dropped silently:

| Field | Rule |
|---|---|
| `event` | `push` → `Push`; `schedule` → `Scheduled`; `workflow_dispatch` → `Manual` (Spec 008 §3.2). Anything else (`pull_request`, `merge_group`, `workflow_run`, `repository_dispatch`, `dynamic`, …) is a run `record` never writes from. |
| `status` | `completed`. |
| `conclusion` | The latest attempt's. With `run_attempt` 1: `success`, `failure` or `timed_out`. `cancelled` is dropped (`record` runs `if: !cancelled()`, Spec 040 §7.2); `skipped`, `neutral`, `action_required`, `stale` and `startup_failure` ran no tests. With `run_attempt` > 1 any conclusion is listed, and §5.2 applies the same rule to each attempt, so a cancelled re-run doesn't hide attempt 1's failure. |
| `head_branch` | exactly `defaultBranch` (ordinal). |
| `repository.full_name`, `head_repository.full_name` | both equal `context.Repository` (ordinal ignoring case: GitHub names are case-insensitive). A push run is never from a fork; this guards the listing. |
| `id`, `run_attempt` | positive integers. |
| `path` | present, and starting `.github/workflows/`. The **workflow file** is `path` with anything from the first `@` cut and that prefix removed (`ci.yml`), as Spec 024 §5.1 cuts `GITHUB_WORKFLOW_REF`; §5.1 and §5.4 use it. With `--workflow`, equal to one of them (ordinal). |
| `created_at`, `run_started_at` | present; `created_at` in `[since, until)`. |
| `head_sha` | as given; Spec 052 §5.1 checks its shape. |

`BackfillRun` per listed run:

| Field | From |
|---|---|
| `Run.Provider`, `Run.Repository` | `GitHub`, `context.Repository` |
| `Run.RunId` | `id`, invariant digits (`GITHUB_RUN_ID`) |
| `Run.RunAttempt` | `null` (each job carries its own, Spec 052 §7.1) |
| `Run.CommitSha` | `head_sha` (`GITHUB_SHA` of a push, schedule or dispatch run) |
| `Run.Branch` | `query.DefaultBranch`; `Run.PullRequest` `null` |
| `Event` | from `event`, above |
| `RunStartedAt` | `created_at`: the run's first instant, the field the listing pages by. Each job's own attempt start is `AttemptStartedAt` (§5.4), which is what the run file gets. |
| `SourceId` | `id`; the source also keeps the run's `path`, `run_attempt`, `run_started_at` and `conclusion` by id. |

A tag pushed under the default branch's name has `head_branch` equal to it, and the run object has no ref to tell (§15).

## 5. Jobs (`ListJobsAsync`)

### 5.1 Artifacts

The run's artifacts come from §4.1's index; no call.

An artifact is **read** when its name matches one of these rules, first match wins:

| Name | Job | What is imported |
|---|---|---|
| a `--artifact` name with a job, and the run's workflow file (§4.3) is its workflow | that workflow, job and leg | every file |
| a `--artifact` name without a job | none | session files only |
| `xping-results`, or `xping-results-<anything>` (`init`'s per-job, leg and attempt names, Spec 043 §7.2, §7.7, Spec 082 §4.1) | none | session files only |
| `xping-results.<job id>` | the run's workflow, `<job id>` | every file |
| `xping-results.<job id>.<leg>` | the run's workflow, `<job id>`, `<leg>` (everything after the second `.`) | every file |

The last four are the **convention** `init`'s templates follow (Spec 043 §7.2, updated) and `docs/reference/history.md` documents for teams that upload results by hand. Names are matched ordinal ignoring case; `<job id>` and `<leg>` are validated as in §3.1. A job id has no `.`, so the split is exact; a leg may hold `.` (`net8.0`). Any other artifact (a build output, Spec 051's `xping-check-result`, which only fork PR runs upload) is not Xping's and is ignored without a mention. A name that starts `xping-results.` but breaks the rules goes to the unattributed job's reason.

**Session files only** means: after extraction, every file whose name ends in neither `.json` nor `.json.gz` (ignoring case) is deleted before core reads the directory, and counted in the job's `Reason`. Session files are one or the other (`capture` and the SDK's store write `session-*.json.gz`, Spec 080 §5.1, Spec 022), and a `capture` group's `summary.json` is `.json`; a JUnit or TRX file without a job would take a coarse key that matches no job's (Spec 052 O3). A `.json` that isn't a session is skipped by core's walk, as `record` would skip it.

**Every read artifact `expired`** → one job (attempt `n`, `AttemptStartedAt` the listing's `run_started_at`, no identity, `SourceId` `<runId>:expired`) whose `FetchAsync` returns `Expired` without a call; no attempt, job or download call. Retention deletes a run's artifacts together, and such runs are listed again by every rerun (Spec 052 §4.7 step 8), so they cost one call each.

No artifact read (every indexed artifact's `--artifact` rule names another workflow) → an empty list and no call. Core counts the run "without results" (Spec 052 §4.7 step 8).

### 5.2 Attempt binding

Every read artifact is bound to exactly one attempt:

1. The **attempt starts**: the run's latest attempt `n` started at the listing's `run_started_at`. For each `k` from 1 to `n − 1`: `GET /repos/{repo}/actions/runs/{runId}/attempts/{k}` → `run_started_at` and `conclusion`. Made only for runs with `run_attempt` > 1 and at least one artifact read, so a run never re-run costs nothing here.
2. An artifact belongs to attempt `k` when `start(k) < created_at < start(k + 1)` (`start(n + 1)` is unbounded). An artifact with `created_at` equal to an attempt's start, or before `start(1)`, is unattributed: GitHub's whole seconds can't order it.

This is exact, not a heuristic: a re-run starts only after the run completed, and an artifact can only be uploaded by a running job (the upload uses the job's runtime token), so attempts' windows never overlap and an artifact's creation lies in its uploader's attempt *(expected; check 2: earlier attempts' artifacts keep their `created_at`, and a per-attempt artifact's lies in its attempt)*.

An artifact bound to an attempt whose `conclusion` is not `success`, `failure` or `timed_out` (a cancelled attempt) is left out, as §4.3 leaves a cancelled run out; its name goes to the unattributed job's reason.

Then, for the job start and runner name only:

```
GET /repos/{repo}/actions/runs/{runId}/jobs?filter=all&per_page=100&page={n}
```

paged as above (`filter=all` lists the jobs of every attempt, each with its `run_attempt`). The **uploader** of an artifact is the one job of its attempt whose `[started_at, completed_at]` holds `created_at` (both inclusive). Exactly one such job → its `started_at` and `runner_name`. None or several (parallel jobs) → unknown: `JobStartedAt` and the runner name stay `null`, and the run file's job start falls back to the attempt's start (Spec 006 §5.1). Never the nearest job. In `init`'s layout the test job runs alone while it uploads, so it is found. Only jobs whose `run_attempt` equals the artifact's attempt are compared *(check 3: how a job not re-run appears in a later attempt)*. A failure of this listing is a listing failure (§5.5); without it the job starts stay unknown, and the build is not written with guessed ones.

### 5.3 Grouping

A job that runs `capture` uploads its sessions only (`xping-results-*`), never also its JUnit or TRX under `xping-results.<job>`: the sessions already hold those results, and the second artifact would import them again under a coarse key. `docs/reference/history.md` says so; the source can't tell, since it doesn't read file contents (§15).

Read and bound artifacts are grouped by `(attempt, job identity)`, the identity of §5.1's rule (`null` for session-only artifacts). One group is one `BackfillJob`, and its files share one directory (§6): a job that uploads both `xping-results.test` and a mapped `test-results` imports once under one key, where two jobs of one key and attempt would lose one to Spec 052 §4.7's same-path rule.

### 5.4 `BackfillJob`

| Field | From |
|---|---|
| `RunAttempt` | the attempt (§5.2) |
| `JobAttempt` | the attempt, invariant (Spec 052 §7.2: the run attempt on GitHub) |
| `AttemptStartedAt` | the attempt's `run_started_at` (§5.2), as `record` reads it live (Spec 047 §4.1). New in Spec 052 §7.1 for this source: core uses it for the run file's run start. |
| `JobStartedAt` | the uploader's `started_at` when every artifact of the group has the same known uploader; else `null`. In `init`'s layout that is the test job's start, where a live `record --fan-in` writes its own job's (Spec 040 §7.1): the run file's job start differs by the test's duration, its path and key don't. Accepted (§15). |
| `Job` | `null` for a session-only group. Otherwise `EnvironmentCapture.ReadJob(CiProvider.GitHub, variables)` (Spec 024 §5.1) over `GITHUB_WORKFLOW_REF` = `<repository>/.github/workflows/<workflow file>@refs/heads/<defaultBranch>` (§4.3's cut file) and `GITHUB_JOB` = the job id, so the live rule builds `ci.yml:test`; then `MatrixLeg` = the leg, as `--env` sets it (Spec 024 §7). |
| `Runner` | `RunnerFacts` with only `Name` = the uploader's `runner_name` (blank → `null`), under the same condition as `JobStartedAt`; `null` when unknown |
| `KeyIsExact` | `false`, always (§8) |
| `SourceId` | `<runId>:<n>`, `n` the group's index in this run's list. The source keeps a table per run in memory: each group's artifacts (id, name, size, digest, expired, whether session-only), or a broken or unattributed reason. `FetchAsync` reads only that table. |

When any artifact was unattributed (a cancelled attempt, an unorderable `created_at`, a malformed `xping-results.` name, a missing field), one more job is returned: attempt `n`, `AttemptStartedAt` the latest start, no identity, `SourceId` `<runId>:unattributed`, whose `FetchAsync` returns `NoResults` with every such name and why, without a call. Its contents can never be attributed, so the rest of the run is written without it (as an oversized report is, Spec 054 §6), and the reason reaches the verbose log.

Jobs are returned in start order (Spec 052 §7.1): `AttemptStartedAt`, then `JobStartedAt` (`null` last), then the group's lowest artifact id; the unattributed job last.

### 5.5 Listing failures

As Spec 053 §5.3 and Spec 054 §5.4. A transient failure (5xx, timeout, network after §7's retry; a rate limit) of the artifact, attempt or job listing is thrown (`Unreachable`, `RateLimited`) and stops the walk; a refused token is `Denied`. A failure **permanent for this run** (a 404, a body over 8 MiB, a body that doesn't parse or lacks the fields this spec reads) skips that run alone: `ListJobsAsync` returns one job with `JobAttempt` `1`, no identity and `SourceId` `<runId>:broken`, and `FetchAsync` returns `Failed` with the reason without a call, so core skips the run with XPD080 and the walk goes on. A rerun tries it again.

## 6. Fetch (`FetchAsync`)

Decided from the table before any download:

| Case | `BackfillFetch` |
|---|---|
| Any artifact of the group `expired` | `Expired`, no download. A job is imported whole or not at all. Expired artifacts are what the breakdown's "skipped with a count" means: core counts them (Spec 052 §4.9, updated). |
| Any artifact over 256 MiB (`size_in_bytes`), or the group over 1 GiB | `NoResults` with that reason, no download: the limit won't change. |

Then each artifact, ids ascending:

1. **Download** it with `GitHubArtifactDownload` (§7.2) into a temporary file in the job's directory, counting bytes and hashing them (SHA-256) as they are written, at most 256 MiB.
2. **Check** the bytes: when the artifact lists a `digest` (`sha256:<64 hex>`), the hash must equal it; else the byte count must equal `size_in_bytes` *(expected: both describe the zip as served; check 4)*. A mismatch is `Failed`.
3. **Extract** with `BackfillArchive.ExtractAsync` (Spec 052 §7.3) into `<directory>/<artifactId>/`, then delete the temporary file. The artifact's own name is never a path; the id is. For a session-only artifact, §5.1's `.json` rule runs on that folder.

| Case | `BackfillFetch` |
|---|---|
| Every artifact extracted | `Fetched`. `Reason`: artifact names, file counts, other files dropped by the session-only rule. |
| `ExtractAsync` refuses with `ArchiveRefusal.Limit` | `NoResults` with that reason, the directory emptied. The rest of the run is still imported. |
| `ArchiveRefusal.Corrupt`, a digest or size mismatch, an empty body | `Failed`: the run is retried next time (Spec 052 §4.7 step 5). |
| `410` on the API call, or `404` and `GET /repos/{repo}/actions/artifacts/{id}` (one call) answers `404` or `expired: true` | `Expired`, the directory emptied: retention deleted the artifact between the listing and the download. |
| `404`, and the artifact read again is still there and not expired | `Failed`, "GitHub answered 404 for an artifact it lists". |
| A blob-storage failure (§7.2) | `Failed` |
| Any other failure after the retry (§7), a `400` included | `Failed` |

Thrown (`BackfillSourceException`, Spec 052 §5.3): `Denied` for a refused token on an API call (§7), `RateLimited` (§7), and `Unreachable` when the download shows no artifact can be fetched, since every job would hit it and the walk should stop instead of failing each run: a redirect Xping doesn't follow (§7.2: a non-`https` target, a host outside the allowed set, a second redirect), with the message saying so.

A job's files are complete or the job is not `Fetched`: any failure empties the directory before returning.

Core's walk (Spec 023 §4.2.1, §4.3) then imports what it recognizes; `capture` groups (`summary.json` and its sessions) read as `record` reads the folder `actions/download-artifact` gives it (Spec 043 §7.1).

## 7. Requests

### 7.1 API calls

Through Spec 052 §7.4's client (no automatic redirects, 30 s per request, 5 min per download, 8 MiB per JSON body, one line per request in the verbose log) and Spec 047 §7's `GitHubApi.Request`: `Accept: application/vnd.github+json`, `X-GitHub-Api-Version: 2022-11-28`, `Authorization: Bearer <token>`, `User-Agent: xping/<version>`. Not Spec 047's 30 s lookup budget (Spec 052 §7.4). One request at a time.

- **Refused token.** `401`; a `403` that isn't a rate limit; a `404` on any run listing (GitHub answers 404 for a repository or workflow the token can't see, or a `--workflow` file that doesn't exist: the message names the repository or the file and both causes); a `text/html` body on a `2xx`. An HTML error page on a `5xx` is a server failure, retried, never `Denied`. XPD079's permission text: "map `GITHUB_TOKEN` into the backfill step with `actions: read` and `contents: read`".
- **Redirects.** A `3xx` on any call but the artifact download is `Unreachable` ("unexpected redirect").
- **Rate limits.** As Spec 047 §7 and Spec 035 §9.3: a `429`, or a `403` with `x-ratelimit-remaining: 0` or `retry-after` (GitHub's primary and secondary limits), is a rate limit; its reset is `retry-after` (seconds) or `x-ratelimit-reset` (epoch seconds). Spec 052 §7.2's rule: one retry, waiting the reset when it is 60 s or less, else 1 s when none is given; a longer reset, or a rate limit after the retry → `RateLimited` with the reset time. `x-ratelimit-remaining` on a success is ignored.

### 7.2 Artifact download (`GitHubArtifactDownload`, O1)

GitHub documents `GET /repos/{repo}/actions/artifacts/{id}/zip` as a `302` whose `Location` is the download, valid for one minute. This class and Spec 054 §7.1's `GitLabReportDownload` are the only places Xping follows a redirect, both under AGENTS.md's backfill exception (O1). It lives in `Xping.Providers.GitHub/Backfill`, is internal, and is used by this source only; the CLI's clients keep `AllowAutoRedirect = false` (Spec 047 §7, Spec 052 §7.4). Spec 082 doesn't use it: GitHub's own action downloads its artifacts (Spec 082 §3).

1. `GET …/artifacts/{id}/zip` on `ApiUrl` with §7.1's headers, through core's client (which doesn't follow the redirect itself).
2. The answer must be a `302` with one absolute `Location`. Anything else: `200` (a server that serves the zip itself, as GitHub Enterprise Server may) is read as the body from `ApiUrl`; `410`, `404` and the rest are §6's table; another `3xx` code is `Unreachable`.
3. The `Location` is followed **once**, when all hold, else `Unreachable` ("GitHub sent the artifact to `<host>`, which Xping doesn't download from (Spec 055 O1)"):
   - no user info, and scheme `https` with the default port; or, for `ApiUrl`'s own host, `ApiUrl`'s own scheme and port;
   - the host is `<account>.blob.core.windows.net` (exactly one label before `blob.core.windows.net`), the storage host GitHub documents for "uploading/downloading … workflow artifacts" (its self-hosted runner network docs); or the host of `ApiUrl` itself, which needs no exception. GitHub's other documented artifact host, `results-receiver.actions.githubusercontent.com`, receives uploads and is not allowed; if check 1 shows downloads served from it, it is added only as the documented download host, which is what O1's decision covers.
4. The second request is a new `GET` to that URL with **no `Authorization` header and no GitHub headers** but `User-Agent`, through the same client, so it follows nothing further: a `3xx` there is `Unreachable`, as above. The URL's query is a signed access token: it never reaches a log, a diagnostic or a `Reason`; the verbose log line names the method, the host and the status, never the path or query (an exception to Spec 052 §7.4's line format, which logs the path). The class writes that line itself and marks the request with an `HttpRequestOptions` key that the client's logging handler reads to skip its own line; `TheSignedQueryNeverReachesALog` covers both.
5. Its body is read as a stream (Spec 052 §7.4's 5 min) into §6's temporary file, with §6's 256 MiB cap counted as bytes arrive.
6. Failures of the second request: on the blob host, `403` (the one-minute link expired, for example after a slow first request) → steps 1–5 once more; a second `403`, a `404`, a `5xx` after one retry (§7.1's wait rule), a timeout or a network error → `Failed`. Never `Denied`: no token is sent there. On a redirect to `ApiUrl`'s own host, a `401` or `403` is `Unreachable` ("the server wants a token for artifact downloads, which Xping doesn't send after a redirect"): every download would hit it, so the walk stops once.

Same caps, timeouts and retry as every other call. Under O1's exception nothing else changes: no other host and no other call follows a redirect; GitLab's report download has its own class under the same rule (Spec 054 §7.1).

**Calls.** One index page per 100 artifacts in the range (§4.1); per run window, one listing page per 100 runs. Per listed run (one with Xping artifacts): one job page per 100 jobs, one attempt call per earlier attempt of a re-run run, and per artifact one API call and one blob download. A run without Xping artifacts costs nothing, one with only expired ones nothing either. `GITHUB_TOKEN` allows 1 000 API calls an hour per repository (Spec 052 §9); blob downloads don't count against it *(expected; check 8)*. A 90-day backfill of a workflow that runs 20 times a day is about 1 800 runs and, with one artifact each, some 3 700 calls (jobs and download per run, plus the listings): about four hourly reruns of the job (Spec 052 §5.3). Runs of other workflows cost only their share of listing pages; `--workflow` removes even that.

## 8. What the API can rebuild

| Part (Spec 024 §4.2, §5.1) | Live (`record`) | Backfill |
|---|---|---|
| `runnerClass.os`, `.arch` | the process | — (no API gives a past job's machine; `labels` are what the job asked for, which Spec 024 §4.2 keeps out of the key) |
| `runnerClass.image` | `ImageOS` | — |
| `job.name` | `GITHUB_WORKFLOW_REF`'s file, `GITHUB_JOB` | the run's `path` and the job id from the artifact's name or `--artifact` |
| `job.matrixLeg` | `--env` | the leg from the name or `--artifact` |
| `runner.name` (not in the key) | `RUNNER_NAME` | the uploader's `runner_name`, when known (§5.2) |

**Session files** (`capture`, the SDK) carry the environment their writer built in the job, so their keys are exact (Spec 052 §6) and they never count for XPD083. That is every artifact `init`'s template uploads. **JUnit and TRX** get the job and leg, not the runner class: `record` writes `linux-x64/image:ubuntu24/job:ci.yml:test` and backfill writes `job:ci.yml:test`, counted in XPD083, feeding cross-environment comparisons and `stats` (Spec 053 O1's core follow-up). So `KeyIsExact` is always `false`; core counts only files that used the built environment.

## 9. Recorded fixtures

`samples/providers/github/backfill/<name>.json`, Spec 047 §8's format, recorded with `curl -sS -D` by a `record-backfill.yml` workflow (`workflow_dispatch`, `permissions: { actions: read, contents: read }`) in Spec 047 §3.1's throwaway repository before it is deleted (or a new one), the token mapped into the `curl` step only. Scrubbed by Spec 047 §3.2's `scrub.sh`, which gains one rule for this folder: in a `Location` header, the storage account label becomes `fixtures` and the whole query string `REDACTED`; `TheFixturesAreScrubbed` checks no `sig=`, `se=` or `sv=` survives. The recorded workflow `tests.yml` runs Spec 047's sample tests (one failing, one skipped, one parameterized, one multi-targeted) on `push`:

| Run | Shape | Tests |
|---|---|---|
| `init-layout` | `init`'s test job: `capture`, upload `.xping/capture/` as `xping-results-test-0-1` (Spec 043 §7.2) | session-only, exact keys |
| `junit-named` | a job uploading JUnit as `xping-results.test` | job from the name |
| `matrix` | two legs uploading JUnit as `xping-results.test.ubuntu-net8.0`, `…windows-net8.0`; two capture legs as `xping-results-test-0-1`, `xping-results-test-1-1` | legs, a `.` in a leg; session-only names |
| `mapped` | a job uploading TRX as `test-results` | read only with `--artifact test-results=tests.yml:test` |
| `rerun` | `init-layout` with a test failing on attempt 1, "Re-run failed jobs" | two attempts, each with its own artifact (`…-1`, `…-2`, Spec 082 §4.1), each bound to its attempt |
| `parallel` | two jobs uploading at overlapping times | uploader unknown, `JobStartedAt` `null` |
| `expired` | an artifact with `retention-days: 1`, recorded after it expired | `Expired` without a download |
| `schedule`, `dispatch` | a schedule and a manual run | `Scheduled`, `Manual` |
| `pr`, `cancelled`, `tag` | a PR run, a cancelled run, a tag push | never listed |

Recorded responses: two windows of run listings (one with `total_count` over a lowered threshold the tests set), each run's artifacts, jobs (`filter=all`) and attempts, each download's `302` (scrubbed) and the blob's bytes as served (stored as a file next to the JSON), and an expired artifact's download answer. Hand-written and marked so: `rate-limited` (403, `x-ratelimit-remaining: 0`), `secondary-limit` (403 with `retry-after`), `sign-in` (HTML on a 200), `redirect-elsewhere` (a `Location` on another host, and one on `http`), `double-redirect` (a `302` from the blob), `blob-expired` (a `403` from the blob, then a fresh link), `digest-mismatch`, `hostile-zip` (Spec 052 §7.3's entries), `over-1000` (a window whose `total_count` is 1 001).

Each recorded job also uploads its `GITHUB_RUN_ID`, `GITHUB_RUN_ATTEMPT`, `GITHUB_JOB`, `GITHUB_WORKFLOW_REF`, `RUNNER_NAME` and its own result files to `<run>/<job>.env` and `<run>/<job>/`, so the tests compare backfill's values and imports with what `record` would read in that job (§12).

## 10. Real-run checks

Done once while recording (phase 1). Each result is written into §16 and, where it changes a rule, the rule is changed in the same PR.

| # | Check | If it fails |
|---|---|---|
| 1 | The download's `302`: its host (expected `<account>.blob.core.windows.net`), `https`, that it works without `Authorization`, that it expires after a minute (`403`) | A host outside §7.2's set: the set is changed to the documented host that serves, never widened to a wildcard beyond one label; no download without a token: the spec stops (O1 can't be met) |
| 2 | Attempt 1's artifacts stay listed after a re-run with their own `created_at`, and attempt 2's per-attempt artifact has a `created_at` inside attempt 2 (Spec 082 §4.1) | §5.2's binding is revisited in the same PR |
| 3 | `jobs?filter=all` lists each attempt's jobs with `run_attempt`; how a job that wasn't re-run appears in the later attempt (copied, with which times) | §5.2 compares only jobs that ran in the attempt; a copied job with the old times is skipped by its `run_attempt` |
| 4 | `digest` is present for `upload-artifact` v4 uploads and equals the SHA-256 of the downloaded zip; `size_in_bytes` equals its length | Without a digest the size is checked; a size that differs is dropped from §6 step 2 |
| 5 | The downloaded zip of `init-layout` extracts to the folder `actions/download-artifact` gives `record`, and importing it gives the same sessions, keys and signatures as `record` | A difference is a bug here, never accepted |
| 6 | `created` filters, `total_count` and the 1 000 cap, and `created_at` descending order on `actions/runs`, `workflows/{file}/runs` and `actions/artifacts` | Order on the client within a window; read every index page; §4.1 and §4.2 say so |
| 7 | Artifact names are unique per run ignoring case (`Test-Results` vs `test-results` refused) | Match names ordinally, and §3.1 says so |
| 8 | Blob downloads leave `x-ratelimit-remaining` unchanged | §7's call count includes them |
| 9 | A `GITHUB_TOKEN` with `actions: read` and `contents: read` makes every call on a private repository; without `actions: read`, the listing answers `403` or `404` | XPD079's permission text names what's needed |
| 10 | `path` of a run whose test job is a reusable workflow call, next to Spec 047's check 7 (`GITHUB_WORKFLOW_REF` there) | If they differ, `--artifact`'s workflow names the file `GITHUB_WORKFLOW_REF` holds and §5.4 builds the ref from it |

## 11. C# API

```csharp
// Xping.Providers.GitHub/Backfill
internal sealed class GitHubBackfillSource(ProviderContext context, VcsCredential token, HttpClient http, TimeProvider time,
    BackfillSourceOptions options) : IBackfillSource;   // §4–§7

internal sealed class GitHubArtifactDownload(ProviderContext context, VcsCredential token, HttpClient http, TimeProvider time)
{
    // §7.2. Writes at most maxBytes to destination; never logs the redirect URL's query.
    public Task<ArtifactDownloadResult> DownloadAsync(long artifactId, Stream destination, long maxBytes, CancellationToken ct);
}

// Pure parts, unit-tested without IO.
internal static class GitHubBackfillRules
{
    public static RunEvent? Event(string? githubEvent);                                                     // §4.3
    public static bool IsListed(RunRow run, string repository, string defaultBranch, IReadOnlyList<string> workflows,
        DateTimeOffset since, DateTimeOffset until);                                                         // §4.3
    public static ArtifactRule? Match(string artifactName, string runPath, BackfillSourceOptions options);   // §5.1
    public static int? Attempt(DateTimeOffset createdAt, IReadOnlyList<DateTimeOffset> attemptStarts);       // §5.2
    public static JobRow? Uploader(DateTimeOffset createdAt, int attempt, IReadOnlyList<JobRow> jobs);       // §5.2
    public static bool IsAllowedDownloadHost(Uri location, Uri apiUrl);                                      // §7.2
    public static IReadOnlyList<(DateTimeOffset From, DateTimeOffset To)> Split((DateTimeOffset From, DateTimeOffset To) window);   // §4.2
}

// Xping.Providers.Abstractions/Backfill (Spec 052 §7.1 gains it)
public sealed record BackfillSourceOptions(IReadOnlyList<BackfillArtifactRule> Artifacts, IReadOnlyList<string> Workflows)
{
    public static BackfillSourceOptions None { get; }
    public bool IsEmpty { get; }
}
public sealed record BackfillArtifactRule(string Name, string? WorkflowFile, string? JobId, string? Leg);
```

`RunRow`, `ArtifactRow`, `JobRow` and `AttemptRow` are internal records read with `System.Text.Json` from the fields this spec names; unknown fields are ignored. `GitHubAdapter.CreateApi` is unchanged: the source is not an `IProviderApi`. `--artifact` and `--workflow` are parsed by `BackfillCommand` into `BackfillSourceOptions` (exit 64 on a malformed value, §3.1).

## 12. Tests

`Xping.Providers.GitHub.Tests/Backfill`, over §9's recordings with Spec 047 §8's fake handler (fails on any request it has no file for; it also serves the scrubbed blob host) and a fake `TimeProvider`:

- Breakdown acceptance: `RecordedResponsesMapToTheExpectedSessions` (theory over §9's runs): the source's runs, jobs and fetched files, imported by core's `ResultReader` with Spec 052 §6's environment, equal `expected/<run>.json` / `ExpiredArtifactsAreSkippedWithoutADownload` (and core counts them, Spec 052 §12.2) / `BackfillAndRecordGiveTheSameTestKeys` (the job's own files imported with its `.env` values as `record` would: same keys, signatures, targets; session environments identical; JUnit differs only by the runner class, §8).
- Runs: `OnlyFinishedDefaultBranchPushScheduleAndDispatchRunsAreListed` / `RunsWithoutXpingArtifactsAreNotListed` / `TheIndexStopsBeforeSince` / `ACancelledReRunKeepsTheFirstAttempt` / `CancelledAndSkippedRunsAreNotListed` / `ARunOfAnotherRepositoryIsNotListed` / `AWindowOverAThousandRunsIsSplit` / `TheSplitIsDeterministic` / `AOneSecondWindowOverTheCapIsUnreachable` / `WindowBoundariesReadARunOnce` / `TheListingIsNewestFirst` / `WorkflowListingsMergeNewestFirst` / `AnUnknownWorkflowIsDenied` / `RunValuesAreWhatALiveJobReads` (against the `.env` files).
- Artifacts: `TheConventionNamesTheJob` / `AllExpiredMakesNoFurtherCall` / `OneNameMapsInTwoWorkflows` / `ADashSuffixIsSessionOnly` / `ALegMayHoldADot` / `AnArtifactRuleNamesTheJobOnlyInItsWorkflow` / `ANameWithoutAJobKeepsOnlySessionFiles` (`.json.gz` sessions and `summary.json` kept, `.xml` and `.trx` dropped) / `OtherArtifactsAreIgnored` / `AMalformedConventionNameIsUnattributed` / `NoXpingArtifactIsAnEmptyListWithOneCall` / `ArtifactsOfOneJobShareADirectory`.
- Attempts: `AnArtifactBelongsToTheAttemptWhoseWindowHoldsIt` / `ARunNeverReRunMakesNoAttemptCall` / `AnArtifactAtAnAttemptStartIsUnattributed` / `ACancelledAttemptsArtifactIsLeftOut` / `TheAttemptStartIsTheAttemptsOwn` / `TheUploaderIsTheOneJobRunningAtUpload` / `OverlappingJobsLeaveTheUploaderUnknown` / `OnlyJobsOfTheAttemptAreCompared` / `KeyIsNeverExact`.
- Fetch: `ADigestMismatchFails` / `ASizeMismatchFailsWithoutADigest` / `AnOversizedArtifactIsNoResultsWithoutADownload` / `AnArtifactDeletedAfterTheListingIsExpired` / `A404ForAListedArtifactFails` / `ACorruptZipFailsAndEmptiesTheDirectory` / `AnArtifactNameIsNeverAPath` / `TheSameResponsesWriteTheSameBytes`.
- Download (`GitHubArtifactDownload`): `TheRedirectIsFollowedOnceWithoutAuthorization` (the handler records the second request's headers) / theory `ARedirectElsewhereStopsTheWalk` (`http`, another host, two labels before `blob.core.windows.net`, a port, user info) / `ARedirectFromTheBlobStopsTheWalk` / `AnExpiredLinkIsFetchedAgainOnce` / `ABlob404Fails` / `TheSignedQueryNeverReachesALog` (verbose log, `Reason`, exception messages) / `ARedirectToTheApiHostNeedsNoException` / `NoOtherCallFollowsARedirect`.
- Requests: `OnlyTheApiUrlAndTheBlobHostAreCalled` / `TheSignInPageIsDenied` / `AnHtmlErrorPageIsRetriedNotDenied` / `PrimaryAndSecondaryRateLimitsAreRetriedOnceThenRateLimited` / `ALongResetIsRateLimitedWithItsResetTime` / `AForbiddenListingIsDenied` / `ATransientListingFailureStopsTheWalk` / `APermanentListingFailureSkipsOnlyThatRun` / `TheTokenNeverReachesAMessage`.
- Adapter: `NoApiUrlIsUnsupported` / `AnOddRepositoryNameIsUnsupported` / `NoTokenNamesTheVariableAndPermissions`.

`Xping.Cli.Tests/Backfill`: `ArtifactAndWorkflowOptionsParse` / theory `AMalformedArtifactOptionIsAUsageError` (a `:` in the name, a bad job id, a workflow without `.yml`, two rules with one name and one workflow, one name with and without a job, 51 rules) / `ArtifactOptionsOnAnotherProviderAreXPD079`.

`Xping.Cli.IntegrationTests/Backfill`: `AGitHubBackfillEndToEnd`: Spec 052 §12.2's harness with this source over the recordings, the `rerun` and `matrix` runs: run files with `backfilled: true`, one per attempt and leg, session keys exact, no XPD083 for them. No network.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Providers.GitHub/Backfill` | New: `GitHubBackfillSource`, `GitHubArtifactDownload`, `GitHubBackfillRules`, the row records. |
| `Xping.Providers.GitHub/GitHubAdapter.cs` | `CreateBackfillSource` returns the source (§3.2). |
| `Xping.Providers.Abstractions/Backfill` | `BackfillSourceOptions`, `BackfillArtifactRule`, `BackfillJob.AttemptStartedAt`, `BackfillUnavailableReason.OptionNotSupported`, the `options` parameter (Spec 052 §7.1, updated). |
| `Xping.Cli/Backfill`, `Xping.Cli/Commands/BackfillCommand.cs` | `--artifact`, `--workflow` (§3.1); `AttemptStartedAt` in the run start and the settle check; the expired count (Spec 052 §4.7, §4.9, §5.1, updated). |
| `Xping.Cli/Init` templates | The test job's upload is named per job, leg and attempt, and `check` and `record` download every attempt (Spec 043 §7.2, Spec 082 §4; built by Spec 082 phase 2). |
| `samples/providers/github/backfill/` | §9's recordings, the recorder workflow, expected sessions; `scrub.sh`'s `Location` rule; a row in `samples/README.md`. |
| `tests/…` | §12. |
| `docs/reference/history.md` | The GitHub backfill job (Spec 052 §9): `workflow_dispatch`, `permissions: { actions: read, contents: read }`, `environment: xping-history` for the writer token, `GITHUB_TOKEN` and `XPING_HISTORY_TOKEN` on the `backfill` step, then `compact`; the artifact convention (`xping-results-<suffix>` for session files, as Spec 043 §7.7's matrix legs; `xping-results.<job>[.<leg>]` for JUnit and TRX uploaded by hand; session artifacts named per attempt, Spec 082 §4.1); `--artifact` for artifacts that predate it; that keys of JUnit and TRX are coarser (§8); that the artifact retention bounds the backfill. |
| `docs/reference/commands.md` | Regenerated (Spec 046). |
| `docs/reference/verifying-releases.md` | "What Xping does at runtime" names the one exception: `xping backfill` follows the provider's redirect to its own artifact storage, without the token (AGENTS.md, O1). |

No new package: `System.IO.Compression`, `System.Security.Cryptography` and `System.Text.Json` are in the BCL.

### Out of scope

- Following any redirect but §7.2's (O1); GitLab's is Spec 054 §7.1's.
- Job logs (also served by redirect to blob storage; their format isn't a contract), check-run annotations (50 per run, cut messages), and any API's parsed test data: GitHub has none.
- Artifacts whose JUnit or TRX can't be attributed by name or `--artifact` (§5.1). A glob for `--artifact` names: one rule per leg keeps each attribution an explicit statement.
- GitHub Enterprise Server storage hosts other than `ApiUrl`'s (§15).
- Runs of `pull_request`, `merge_group` and other events (Spec 052 §5.1).

## 14. Decisions

| Question | Decision |
|---|---|
| Downloading artifacts | Follow GitHub's one `302` to its documented blob host, without the token, `https` only, same caps; in one internal class of this source (§7.2). Decided by the user 2026-12-03 (O1). |
| Attempt of an artifact | The attempt whose start window holds its `created_at` (§5.2). Exact, since attempts never overlap; an unorderable one is left out. |
| Job of an artifact | By name: the `xping-results` convention or the user's `--artifact` rule (§5.1). Never by time or by guessing from contents. Session files need no name. |
| Job start and runner name | From the one job running at upload; unknown otherwise (§5.2). They don't change the key. |
| Run start | `created_at` for the listing and range; each job's attempt start for the run file (`AttemptStartedAt`, Spec 052 §7.1 updated), as `record` reads it per attempt. |
| Artifacts that predate the convention | Read with `--artifact` (§3.1): at adoption, the artifacts that exist are the team's own, and the convention alone would import only what `record` already wrote. |
| Which runs cost a call | Only runs with Xping artifacts, from one repository-level artifact index (§4.1); runs of other workflows and runs without results cost nothing on every rerun. |
| The 1 000-run cap | Time windows halved on `total_count` (§4.2); deterministic. |
| Integrity | `digest` when listed, else the size (§6). |
| Expired artifacts | `Expired` from the listing, no download; counted by core (§6). |
| `init`'s artifact | `xping-results-<job>-<leg index>-<attempt>` (Spec 043 §7.2, Spec 082 §4.1): every attempt keeps its own, so backfill reads each attempt, and a re-run of the test job doesn't fail with 409. |
| Spec 082 | Uses `init`'s session artifacts, downloaded by GitHub's action; not §7.2's class. |
| New diagnostics | None. Spec 052's cover every outcome; `--artifact` on another provider is XPD079's new reason. |

## 15. Risks and open points

- ~~**O1. Following GitHub's artifact redirect (blocks this spec).**~~ **Decided by the user, 2026-12-03: accepted as recommended.** AGENTS.md's hard rule now carries the exception, in this PR rather than phase 2's: a backfill download may follow exactly one redirect issued by the provider API's own download response, `https` only, to the provider's documented artifact storage host, without the token, under the same caps, in the backfill download code only (§7.2 here, Spec 054 §7.1 for gitlab.com), never CLI-wide. It downloads only the customer's own artifacts from their provider's storage, so no customer data leaves the environment. Original text: AGENTS.md allows outbound calls only to "the CI provider's own API" and git. Every GitHub artifact download is a `302` from `api.github.com` to Azure Blob Storage (`<account>.blob.core.windows.net`), the host GitHub documents for artifact traffic. Recommended: accept a narrowly scoped exception, as §7.2 builds it: only a redirect issued by the API's own artifact download response, followed once, only to the documented host (or `ApiUrl`'s own), `https` only, without the `Authorization` header or any GitHub header, under the same caps, in one internal class of this source, with no other client changed. The bytes are GitHub's own storage of the customer's own artifacts; nothing about the customer leaves except the request for its own file. If accepted, AGENTS.md's hard rule gains that sentence in the PR that builds phase 2, and Specs 054 (GitLab's CDN) and 082 may ask for the same, each in its own spec. **If refused, this source imports nothing**: no GitHub API returns test results, and artifacts and job logs are both served by redirect. What then remains possible is a different design, not specified here: the backfill job's own steps download artifacts with GitHub's CLI (`gh run download`, preinstalled on hosted runners, the same kind of step as Spec 051's `actions/download-artifact`) into a folder, and a new `xping backfill --from <folder>` mode reads them, with §4–§5's listing and binding unchanged. Its cost: Xping can't drive the download per run, so the job's script needs the list of runs from Xping first (`--plan`), or downloads every run's Xping artifacts blindly, and the 256 MiB caps move to the folder read. Until O1 was decided, `GitHubAdapter.CreateBackfillSource` kept returning `NotBuilt` and phase 2 couldn't start (§18).
- ~~**O2. The `init` template's artifact.**~~ **Settled by Spec 082 §4:** per-attempt names, and the fan-in downloads every attempt with `pattern` and `merge-multiple`; `record` still writes only its own attempt (Spec 023 §6.2), and `check` reads earlier attempts as XP005 evidence. Original text: this spec named it `xping-results` with `overwrite: true` (Spec 043 §7.2). The cost: "Re-run all jobs" or a re-run of a failed test job replaces attempt 1's artifact, so a run whose `record` never landed is backfilled from its last attempt only, and attempt 1's failure is lost (a run with a `record` is skipped anyway, Spec 052 §5.2). Recommended: accept; such runs are rare, and per-attempt names (`xping-results-${{ github.run_attempt }}`) break `check` and `record` in a re-run that doesn't re-run the test job. Alternative: name per attempt and let the fan-in download every attempt (`pattern`, `merge-multiple`), which changes what `record --fan-in` reads; that belongs with Spec 082's attempt store, which faces the same choice.
- **A tag named like the default branch.** A tag push's run has that name as `head_branch`, and the run object has no ref (§4.3). Its run would be imported as a default-branch run. Rare (git warns on the ambiguity); a fix needs one commit lookup per run. Accepted.
- **Short retention.** 90 days by default, 1 to 400 by repository setting, `retention-days` per upload; `init`'s template keeps the default. Backfill gives at most that. Expired artifacts are counted (§6).
- **Coarse keys for JUnit and TRX** (§8). Teams that use `capture` (every `init` setup) get exact keys.
- **Blob host trust.** `*.blob.core.windows.net` holds every Azure customer's storage, not only GitHub's. The URL is taken only from GitHub's API response over TLS, so the host is GitHub's choice, and the checks in §6 (digest, size, archive rules) apply to the bytes. Narrowing to GitHub's own account names isn't possible: they aren't documented and change.
- **GitHub Enterprise Server** stores artifacts in storage its admin configures (Azure, S3, GCS, MinIO), on hosts no rule can know. A redirect there is refused (§7.2), so GHES backfill imports nothing unless the server serves artifacts from its own host. Not recorded; a later spec can add an admin-declared host under O1's rule.
- **A `capture` job that also uploads its JUnit as `xping-results.<job>`** imports its tests twice, under the sessions' exact key and the coarse one (§5.3). The docs forbid it; the source doesn't read contents to catch it.
- **Session files from another job.** A session-only artifact's sessions keep their own environment and are written under the attempt they were uploaded in. A job that uploads another job's `.xping/` (a self-hosted runner's leftovers) is imported as `record --fan-in` would import it (Spec 040 §7.1). Accepted.
- **Job start in `init`'s layout** is the test job's, not the `record` job's (§5.4). Information only; Spec 006 §5.1 uses it for ordering within a run.
- **API cost** (§7). A clean stop and rerun covers it (Spec 052 §5.3).

## 16. Results

Filled in by phase 1 (§10). Until then every check is open.

## 17. Conflicts found while writing this spec

- **Spec 052 §7.1** gave a job no attempt start of its own and `CreateBackfillSource` no options. GitHub restarts the run clock per attempt (`run_started_at`, which `record` reads per attempt, Spec 047 §4.1), and this source needs `--artifact` and `--workflow`. `BackfillJob` gains `AttemptStartedAt` (core uses it, when set, for the run file's run start in §4.7 and in §5.1's settle check), `CreateBackfillSource` gains `BackfillSourceOptions` (the other adapters ignore empty options and refuse others with `OptionNotSupported`), §3's option list names these two, and §10's `BackfillOptions` carries them to the pipeline. §5.1 gains an `AttemptStartedAt` check and the per-attempt cancel rule. Updated.
- **Spec 052 §7.2 and §7.4** allowed only `ApiUrl` and no redirect, and §15 O1 proposed a client-wide "download mode". This source's single redirect is its own class (§7.2), under O1 (decided 2026-12-03); §7.4 and O1 point here, and no client-wide mode is added. Spec 054 §15 O1 pointed at that mode: it now follows this spec's pattern for gitlab.com (Spec 054 §7.1). Updated.
- **Spec 052 §4.9 and the breakdown** ("expired artifacts skipped with a count"): core's summary counted a run whose jobs all expired as "without results". It now counts runs with an expired job and nothing written as "expired". Updated, with §12.2's test.
- **Spec 052 O3** (results per run, not per job) is settled here: the `xping-results` convention and `--artifact`, session files without a name (§5.1). Updated.
- **Spec 043 §7.2** named no artifact and set no `overwrite`: a re-run of the test job then fails with 409 (artifact names are unique per run, as Spec 051 §7.1 found for its own). The upload is now `name: xping-results`, `overwrite: true`; `check` and `record` download `name: xping-results`. §7.7 gains the matrix naming rule (`xping-results-<job>-<job-index>`, unique per leg and shard), and §14's template tests a row. Updated.
- **The breakdown's scope** ("download result artifacts matching a name pattern") is settled on the convention plus `--artifact`, with this spec's link. Dependencies gain 020, 021, 022, 023, 024 and 043.

## 18. Implementation phases

Built on `feat/spec-055-github-artifacts-backfill` off `main`, one branch per phase (`phase/spec-055-github-artifacts-backfill/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). O1 was accepted on 2026-12-03, so phase 2 is unblocked; phase 1 settles check 1.

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Recordings | `1-recordings` | §9, §10, §16; rule changes the checks force; Spec 043's template change | `TheFixturesAreScrubbed` over the new folder; Spec 043's template rows | — (Spec 047 phase 1 [recorder, scrubber]; Spec 043 stage 3) |
| 2. Source | `2-source` | §3–§8, §11, §13; Spec 052's contract changes | the rest of §12 | 1 (Spec 052 phases 1–2; Spec 047 phase 2 [`GitHubApi.Request`]; Spec 024) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, and §16 has a result for every check in §10.
