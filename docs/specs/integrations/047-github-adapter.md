---
spec: "047"
status: done
depends_on: ["008", "026", "035", "036"]
---

# Spec 047: GitHub Provider Adapter

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-047-github-provider-adapter) (Q7, Q8, Q28). This file says exactly what to build.
> Contract: `GitHubProviderApi` (internal) behind Spec 008's `IProviderApi`, returned by `GitHubAdapter.CreateApi`. Recorded fixtures in `samples/providers/github/`. Projects: `Xping.Providers.GitHub` and its tests; two lines in `Xping.Cli` (the shared `HttpClient`).
> No new diagnostic, exit code, option, config key or package. Lookup failures are Spec 008's XPD021. No public schema.

## 1. Summary

Spec 008 built the GitHub reader (env and event file) and left two things to this spec: proving the reader against what GitHub really sends, and the four API lookups it can't do from env. Other specs already own the rest of the adapter: the comment client (Spec 035), the step summary (Spec 036), the history remote and its credentials (Spec 026). This spec:

- records env and event payloads from real runs of every event Xping handles, scrubs them, and makes them the reader's fixtures (§3);
- implements `IProviderApi` for GitHub: run and job start times, the default branch, PR text, and the PR of a fork `workflow_run` (§4–§6);
- records real API responses for the lookups and for Spec 035's comment client, so their fake-HTTP tests replay what GitHub sends (§7);
- runs the checks other specs left for a real GitHub run (§9) and writes the results into those specs.

Rules of thumb: **no value from the event payload enters a URL** (only `GITHUB_REPOSITORY`, run id, attempt, PR number and SHAs, all shape-checked); **a lookup that can't be sure returns nothing** (an ambiguous match is `null`, never the first hit); **only `ApiUrl` is called, and redirects aren't followed**.

## 2. Conventions

As Spec 008 §2. Request paths below are relative to `ApiUrl` (`GITHUB_API_URL`: `https://api.github.com`, or `https://<host>/api/v3` on GitHub Enterprise Server), joined as Spec 035 §10 does: trailing `/` trimmed, one added, so `/api/v3` is kept. `{repo}` is `ProviderContext.Repository` split at its one `/` into owner and name, each escaped with `GitHubApi.Segment`; a `Repository` without exactly one `/` makes every lookup fail with XPD021 ("repository name has an unexpected shape") and no call.

## 3. Recorded fixtures

### 3.1 What is recorded

One fixture per row, recorded on github.com hosted runners in a dedicated throwaway public repo, with a throwaway "contributor" account for forks. **The repo and the fork are deleted after recording**, so kept SHAs and ids point nowhere (§3.2):

| Fixture | Trigger | Checks |
|---|---|---|
| `pr-same-repo` | `pull_request` `opened` from a branch | PR number, merge `CommitSha`, head SHA, `DiffBase`, title and body, `IsFork: false` |
| `pr-same-repo-empty-body` | `pull_request` with no description | `body: null` reads as `Description: null` (§5.3) |
| `pr-fork` | `pull_request` from the contributor's fork | `IsFork: true`, fork branch name |
| `pr-fork-deleted` | fork deleted while its PR stays open, then a label added (the recorder listens to `pull_request` `types: [opened, synchronize, labeled]`) | `head.repo: null` → `IsFork: true`. Hand-written from `pr-fork` with `head.repo: null` (`samples/README.md` says so): the PR was closed when its fork was deleted, and a label added after that started no workflow (2026-12-10) |
| `pr-target` | `pull_request_target` from the fork | `CommitSha: null`. GitHub blocks this event in public repositories by default (a run ends in `startup_failure`); recorded under a temporary Actions policy that allowed it |
| `push-default` | `push` to `main` | default-branch run, `DefaultBranch` from `repository.default_branch` |
| `push-branch` | `push` to another branch | `IsDefaultBranchRun: false` |
| `push-tag` | `push` of a tag | `Other`, `Branch: null` |
| `schedule` | `schedule` | `Scheduled`, a default-branch run. The payload has `repository` after all (2026-12-16), so `DefaultBranch` comes from it; the reader's fallback to `Branch` stays for a payload without it |
| `dispatch` | `workflow_dispatch` | `Manual` |
| `merge-group` | `merge_group` (merge queue on `main`) | `MergeQueue`, `DiffBase` from `merge_group.base_sha`, no PR |
| `workflow-run-pr` | `workflow_run` after `pr-same-repo` | PR from `workflow_run.pull_requests[0]` |
| `workflow-run-fork` | `workflow_run` after `pr-fork` | empty `pull_requests`, `TriggeringRun` set |
| `workflow-run-push` | `workflow_run` after `push-default` | no PR; `TriggeringRun.IsPullRequest: false`, so no lookup |
| `reusable` | `push`; two caller jobs in `ci.yml` call one reusable workflow `test.yml` | what `GITHUB_WORKFLOW_REF` and `GITHUB_JOB` hold (Spec 024 §14) |
| `container` | `push`; a job with `container: mcr.microsoft.com/dotnet/sdk` | whether `ImageOS` and `RUNNER_*` reach the container (Spec 024 §14) |
| `pr-copilot` | `pull_request` of a PR by Copilot's coding agent, assigned to an issue (Spec 050 §7.3); `synchronize`, since the `opened` run wasn't approved | `PullRequest.Author` is the person who assigned it, `IsBot: false`: GitHub makes that person the PR's and the commits' author (2026-12-10). Copilot is only in the branch name and, in git, a co-author trailer. The Copilot account's login and id (`assignees`) are kept by the scrub |
| `rerun` | `push-default` re-run with "Re-run failed jobs" | `GITHUB_RUN_ATTEMPT=2`, the jobs API for attempt 2 (§4.1) |

A run that waits for approval (a first-time contributor, Copilot) runs as attempt 2: attempt 1 is the one that ended in `action_required`. So `pr-fork` and `pr-copilot` have `GITHUB_RUN_ATTEMPT=2` without a re-run.

Each fixture is three files in `samples/providers/github/<fixture>/`: `env` (`KEY=value` lines, Spec 008 §12.2's format), `event.json` (the file at `GITHUB_EVENT_PATH`), and `expected.json`: the `ProviderContext` the reader must produce, written by a test-only serializer (camelCase, absent for `null`, `Tokens` as presence only, no `Capabilities`), rewritten by the explicit test `RegenerateRecordedContexts`. Some also have Spec 024 §10's `environment.json`. These replace Spec 008's hand-written GitHub fixtures. Hand-written ones stay only for what a real run can't produce: a missing, oversized or BOM-prefixed event file, a malformed SHA or PR number, a description over 65 536 code units, a self-hosted runner, an older GitHub Enterprise Server, a bot's PR. They keep Spec 008 §12.2's flat names (`<case>.env`).

### 3.2 The recorder

`samples/providers/github/recorder/record-context.yml`, a workflow copied into the test repo, triggered on every event in §3.1. `ci.yml` and `test.yml` beside it are the workflow the `workflow_run` fixtures follow and the reusable one it calls. One step per job:

```sh
env | grep -E '^(GITHUB_|RUNNER_|ImageOS=|ImageVersion=|CI=)' | grep -vE '^(GITHUB_TOKEN|ACTIONS_)' | sort > env
cp "$GITHUB_EVENT_PATH" event.json
```

then uploads both as an artifact named after the fixture. No token is mapped into that job, so none can be in `env`; the `grep -v` is a second guard. `ACTIONS_RUNTIME_TOKEN` and `ACTIONS_ID_TOKEN_REQUEST_*` are dropped by the same pattern.

A maintainer downloads the artifacts and runs `samples/providers/github/recorder/scrub.sh <dir> <names-file>` (the names file lists each real name, its kind and its id), which uses `jq` and `sed` only:

- the org, repo, maintainer and contributor names → `xping-fixtures`, `context-fixtures`, `maintainer`, `contributor`, in every string (URLs included, any case, also inside longer words such as `<login>-patch-1`) and in every recorded env value (`RUNNER_WORKSPACE` holds the repo name);
- every `email` → `<login>@example.com`; `name` of a person → the login; `avatar_url`, `gravatar_id` → empty strings;
- numeric ids of the two accounts (not of GitHub's own `Copilot` account), the org, the test repo and the fork → fixed values (`1` to `5`), in the payload and in env (`GITHUB_ACTOR_ID`, `GITHUB_TRIGGERING_ACTOR_ID` if present, `GITHUB_REPOSITORY_OWNER_ID`, `GITHUB_REPOSITORY_ID`), since the accounts and org outlive the repo; every `node_id` (and `*_node_id`) → `N_<n>` in order of appearance in its file (GraphQL `node(id:)` resolves them globally). Run, job and PR ids are kept: they belong to the deleted repo;
- `RUNNER_NAME` kept (a hosted runner name, not a person's), `RUNNER_TEMP`, `RUNNER_TOOL_CACHE` and paths under `/home/runner` kept.

SHAs are kept: they are commits of the deleted repo and its deleted fork, which commit search no longer finds. Before committing, `scrub.sh --check <dir> <names-file>` greps the fixtures for every name and id in a file the maintainer keeps outside the repo (case-insensitive, also inside longer words); a hit fails the scrub. The real names never enter the repo, not even hashed.

### 3.3 Tests

- `EveryRecordedFixtureReadsAsExpected` (theory over the folders): `ReadContext` on the fixture's `env` and `event.json` gives `expected.json` byte for byte, and no XPD020.
- `TheFixturesAreScrubbed`: no email outside `@example.com`; every `node_id` is `N_<n>`; account and owner ids are `1` to `5`; logins and owners are only the placeholders, or an account GitHub owns, with its id: `github` and `github-actions[bot]` (§8's comments), and `Copilot` in the `pr-copilot` fixture (Spec 050 §7.3); no `ghs_`/`ghp_`/`github_pat_` shape (Spec 008 §7). The check against real names is `scrub.sh --check` (§3.2), not a test: a test would need the names in the repo.

Spec 008 §13's GitHub reader tests stay; those whose case is now recorded read the recorded fixture.

## 4. Run and job start times (`GetRunTimesAsync`)

Needs `RunId` and `RunAttempt` (else XPD021 "run id or attempt unknown", no call) and `Runner.Name` for the job part. Permission: `actions: read`.

### 4.1 Calls

1. `GET /repos/{repo}/actions/runs/{runId}/attempts/{runAttempt}` → `run_started_at` = `RunStartedAt`. The attempt's own start: on a re-run, the re-run's start, not the first attempt's.
2. Whatever call 1 gave: `GET /repos/{repo}/actions/runs/{runId}/attempts/{runAttempt}/jobs?per_page=100&page=n`, n = 1, 2, … until a page has fewer than 100 jobs or 10 pages (1 000 jobs) are read. Paging doesn't stop at the first match, so a second match on a later page is seen.

The job is the one with `status: in_progress` and `runner_name` equal to `RUNNER_NAME` (ordinal). A runner runs one job at a time, so while this process runs, exactly one job holds it (Spec 008 §6). Its `started_at` is `JobStartedAt`.

### 4.2 Outcomes

| Case | `RunStartedAt` | `JobStartedAt` | XPD021 |
|---|---|---|---|
| Both found | set | set | — |
| Call 1 fails | `null` | (call 2 still runs) | the status, "`actions: read`" for 401/403 |
| Call 2 fails | (call 1's outcome) | `null` | as above |
| No in-progress job on this runner, or `Runner.Name` unknown | set | `null` | "no running job on this runner" |
| Two or more | set | `null` | "several running jobs on this runner" |
| 10 pages without a match | set | `null` | "job not found in the first 1 000 jobs" |
| 10 full pages with one match | set | `null` | "more than 1 000 jobs: the match can't be confirmed unique" |

A lookup can fill part of its record; each field it leaves `null` carries its reason, which `CompleteAsync` reports as one XPD021 per field (Spec 008 §6, updated). Spec 006 §5.1's fallbacks then apply.

Timestamps are parsed as ISO 8601 with offset, invariant culture, into UTC; anything else reads as `null` with XPD021 "unexpected response".

## 5. Default branch and PR text

### 5.1 `GetDefaultBranchAsync`

`GET /repos/{repo}` → `default_branch`, validated as a branch name (non-empty, no control characters, under 256 characters; `refs/heads/` stripped if present). No extra permission: every `GITHUB_TOKEN` can read its own repository's metadata, also with `permissions: {}`.

When it runs: only when the event file lacks `repository.default_branch` and the event is not `schedule` (Spec 008 §4). §3.1's recordings show which events those are; if none of the events `init` writes (Spec 043) lacks it, `check` and `record` make no default-branch call on GitHub (§9, item 5).

### 5.2 `GetPullRequestTextAsync`

`GET /repos/{repo}/pulls/{number}` → `title`, `body`, cut as Spec 008 §3.1. Permission: `pull-requests: read`. Needs `PullRequest.Number`.

### 5.3 When PR text counts as filled

A GitHub PR may have no description: the event's `body` is `null`. Spec 008 §6 calls a lookup only for a field "still `null`", which would call the API on every PR with an empty description. **PR text counts as filled when `Title` is set**; titles are required on all three providers, so a `null` description next to a title is an empty one (Spec 008 §6, updated). On GitHub the `pull_request`, `pull_request_target` events always have the title. A `workflow_run`'s PR never does: `workflow_run.pull_requests[]` holds number, head and base only, and a PR from §6 has none either. So the PR text lookup runs only on `workflow_run`, and only when a command asks for it. None does in v1: `comment` asks for `PullRequestOfRun` only (Spec 008 §6).

## 6. The PR of a fork `workflow_run` (`GetPullRequestOfRunAsync`)

GitHub leaves `workflow_run.pull_requests` empty when the PR comes from a fork, which is the case Spec 051's relay exists for (Spec 008 §3.2). Runs only when `PullRequest` is still `null` and `TriggeringRun.IsPullRequest` is `true` (`workflow_run.event` is `pull_request`; a field added to Spec 008 §3). Not `pull_request_target`: that run's `head_sha` and `head_repository` are the base branch's, so nothing could match. A push-triggered run has no PR to find, so it makes no call and no XPD021. A same-repo PR is usually in the payload already; when `pull_requests` lists several (one branch with PRs into `main` and `release`), the reader leaves `PullRequest` `null`, the lookup runs and finds them ambiguous, and XPD021 says so. Needs `TriggeringRun.HeadSha` and `TriggeringRun.HeadRepository`. Permission: `pull-requests: read`.

### 6.1 Calls

`GET /repos/{repo}/pulls?state=open&sort=updated&direction=desc&per_page=100&page=n`, n = 1 to 3.

Not `GET /repos/{repo}/commits/{headSha}/pulls`, which an earlier version called first: GitHub lists no fork's pull request there (§15, check 6), so it only cost a call and a permission.

Only `{repo}` enters a URL. The head SHA is only compared; the head branch and the head repository's name come from the fork author and are never sent (Spec 008 §4.4); they are only compared.

### 6.2 Match

A PR matches when all hold, compared on the response:

- `head.sha` equals `TriggeringRun.HeadSha` (ordinal, lowercase hex);
- `head.repo.full_name` equals `TriggeringRun.HeadRepository` (ordinal ignore case: GitHub names are case-insensitive); a `null` `head.repo` (deleted fork) never matches;
- `base.repo.full_name` equals `Repository` (ignore case);
- `state` is `open`;
- `number` is a positive integer.

Exactly one match → `PullRequestRef(Number, BaseBranch: base.ref, HeadBranch: head.ref, HeadSha: TriggeringRun.HeadSha, IsFork: TriggeringRun.IsFork)`. `HeadSha` and `IsFork` come from the trusted payload, not the response (Spec 008 §6). Title and description are left `null`.

| Case | Result | XPD021 |
|---|---|---|
| One match | the PR | — |
| None (the PR was closed, or got a new push after this run: its head moved on) | `null` | "no open pull request has this head" |
| None in the 3 pages, all full (more than 300 open PRs may exist) | `null` | "no pull request with this head in the 300 most recently updated open ones" |
| One match, with the 3 pages all full | the PR: an exception to "unsure returns nothing". A second one could only be another PR from the same commit, and without it a repo with that many open PRs would never get a fork comment | — |
| Several (two open PRs from one fork commit) | `null` | "several pull requests have this head" |
| The call fails | `null` | the status; for 401/403 "`pull-requests: read`" |

A stale head finds nothing on purpose: the run for the newer head comments instead.

## 7. Requests

`GitHubProviderApi(ProviderContext context, VcsCredential? token, HttpClient http, TimeProvider time)`, internal, built by `GitHubAdapter.CreateApi` from `ProviderSecrets.Api`. `IsSupported` is `true`. Without a token every lookup returns "no token" without a call or an XPD021; Spec 008 §5's `ApiLookups: NoToken` already says why.

- Every request goes through `GitHubApi.Request` (shared with Spec 035's comment client): `Accept: application/vnd.github+json`, `X-GitHub-Api-Version: 2022-11-28`, `Authorization: Bearer <token>`, and **`User-Agent: xping/<informational version>`**. GitHub refuses API requests without a `User-Agent`; the dashboard set it on its named client, which Spec 035 removes. The value names the product only.
- Spec 008 §6's `HttpClient`: 10 s per call. **Redirects are not followed**: the CLI builds the handler of the API client (the one `IProviderApi` and Spec 035's comment clients get) with `AllowAutoRedirect = false`, so a `3xx` is a failure ("unexpected redirect") and no other host is ever called (AGENTS.md hard rule; Spec 008 §6, updated). Artifact downloads (Spec 055) redirect to the provider's blob storage by design; they get their own client and decide their redirect rule there (§16): Spec 055 §7.2 and Spec 054 §7.1 follow one redirect to the provider's documented artifact storage, under AGENTS.md's backfill exception (Spec 052 O1, decided 2026-12-03). This client is unchanged. Spec 082 downloads nothing.
- **30 s for all lookups of one `GitHubProviderApi`**, counted from its first call on its `TimeProvider` (`time.CreateCancellationTokenSource`, linked to the caller's token). When it passes, the call in flight is cancelled and that lookup, and every later one, returns a `Failed` gap "lookup time limit" for each field it covers, without a call. Only the deadline's own cancellation is turned into a gap; the caller's cancellation propagates (Spec 035 §9.3). Gaps exist only for lookups a command asked for, so a command never warns about a field it doesn't use. A dead API costs a command 30 s, not 11 calls × 21 s. Spec 008's `CompleteAsync` is unchanged; Spec 048 decides its own limit.
- Retries as Spec 035 §9.3, which every lookup is safe for (all are `GET`s): one retry on 429, 5xx or GitHub's rate-limit 403 (`GitHubApi.RateLimitAsync`), after `Retry-After` or `X-RateLimit-Reset`, else 1 s; a wait over 10 s is not waited and is XPD021 "rate limited". The wait goes through `time`.
- A response body over 8 MiB is not parsed (XPD021 "response too large"). Bodies are parsed with `System.Text.Json`, unknown properties ignored, a wrong type read as absent.
- The verbose log gets one line per call: method, path without query, status, milliseconds. Never a header or a body.
- XPD021's message names the field, the status and, for 401/403, the permission (§4–§6). Never the token, never a response body; it goes through Spec 007's `MessageScrubber`.

## 8. Recorded API responses

`samples/providers/github/api/<name>.json`: `{ "request": "GET /repos/...", "status": 200, "headers": { … }, "body": … }`, recorded with `curl -sS -D` by a second workflow in the test repo, `record-api.yml` (with `record-api.sh`), and scrubbed by `scrub.sh`. Its jobs never dump env: the token is mapped into the `curl` step only (`env: GH_TOKEN: ${{ github.token }}`), and only response headers and bodies are saved. One job per permission set: `actions: read`, `contents: read` and `pull-requests: write` for the successful responses (it runs while a PR from §3.1 is open and while the run is in progress, for `jobs-page-1`); `permissions: {}` for `jobs-forbidden`; `pull-requests: read` only for `comment-forbidden`. `user-forbidden` comes from any of them. The test repo is public, so GitHub may answer a `permissions: {}` job's Actions read with 200: a forbidden response that comes back as a success is hand-written from GitHub's documented 403 and marked so in the file, as `rate-limited` is (`handWritten` in the file). It did (2026-12-10), so `jobs-forbidden` is hand-written. A fake `HttpMessageHandler` in `Xping.Providers.GitHub.Tests` serves them by method and path, and fails the test on any request it has no file for.

| Name | Used by |
|---|---|
| `run-attempt`, `run-attempt-2` | §4 |
| `jobs-page-1`, `jobs-attempt-2`, `jobs-forbidden` (403 without `actions: read`) | §4 |
| `repository` | §5.1 |
| `pull` | §5.2 |
| `pulls-open` | §6 |
| `user-forbidden` (`GET /user` with `GITHUB_TOKEN`: 403), `issue-comments-page-1` and `-page-2` (two pages, `Link` header; recorded with `per_page=2`), `comment-created`, `comment-updated`, `comment-forbidden` (read-only token) | `RecordedCommentTests`, beside Spec 035 §15's GitHub client tests, whose other cases stay hand-written |
| `rate-limited` (403 with `x-ratelimit-remaining: 0`) | §7. Recorded if it can be provoked cheaply; else hand-written from GitHub's documented headers and marked so in the file |

Response headers are kept except `set-cookie`, `x-github-request-id` and anything carrying a token.

## 9. Real-run checks

Done once in the test repo after Specs 035, 036 and 026 are built, with a pre-release `xping` binary. Each result is written into the spec named, in the same PR, and summarized in §15 here.

| # | Check | Result goes to |
|---|---|---|
| 1 | The step summary (Spec 036 §5) appends after another step's summary, with and without its final newline; `<details>` and `<sub>` render | Spec 036 §15 |
| 2 | A comment with a mention, an issue reference and an autolink behind U+2060 renders without linking or notifying (Spec 035 §17, word joiner) | Spec 035 §17 |
| 3 | `GET /user` with `GITHUB_TOKEN` gives 403 and Xping's comment has `user.type: "Bot"` (Spec 035 §9.2) | Spec 035 §9.2 |
| 4 | The job-start lookup (§4) finds the right job in a matrix of 4 legs and on a re-run of failed jobs | §4 |
| 5 | Which events in §3.1 lack `repository.default_branch`; how many API calls `check` makes on `pr-same-repo` and `record` on `push-default` (expected: 0 and 2) | Spec 038 §7.1 (`provider` stage target) |
| 6 | §6 on `workflow-run-fork`: whether call 1 finds a fork PR. If it never does, call 1 is dropped and the spec says so | §6 |
| 7 | `reusable` and `container` (§3.1) | Spec 024 §14 |
| 8 | A Dependabot PR: which permissions its `GITHUB_TOKEN` has with the `init` template, and what the comment step does | §14 |

Spec 026's history fetch and push are checked by Spec 010 and Spec 026, not here.

## 10. C# API

```csharp
// Xping.Providers.GitHub
internal sealed class GitHubProviderApi(ProviderContext context, VcsCredential? token, HttpClient http, TimeProvider time) : IProviderApi;

public sealed class GitHubAdapter(TimeProvider? time = null) : ICiProviderAdapter
{
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http);   // GitHubProviderApi; no more TODO(spec 047)
}
```

`CreateApi`'s signature is Spec 008 §8's, which has no clock, so `GitHubAdapter` takes a `TimeProvider` in its constructor (`TimeProvider.System` by default) for it. Spec 035's `CreateCommentClient(HttpClient, TimeProvider)` keeps its parameter; the CLI passes the same instance to both.

```csharp
// Xping.Providers.Abstractions (Spec 008 §6 names ApiLookup<T> without a shape; this is it)
public sealed record ApiLookup<T>(T? Value, ApiLookupStatus Status, IReadOnlyList<LookupGap> Gaps);
public enum ApiLookupStatus { Found, Partial, NotFound, Failed, NoToken, NotSupported }
public sealed record LookupGap(string Field, int? HttpStatus, string Reason, string? Permission);
public sealed record RunTimes(DateTimeOffset? RunStartedAt, DateTimeOffset? JobStartedAt);
```

`Gaps` has one entry per field the lookup covers and left `null`; `CompleteAsync` turns each into one XPD021 (field, status, reason, permission). `NoToken` and `NotSupported` have no gaps and give no diagnostic.

## 11. Tests

`Xping.Providers.GitHub.Tests/Api` (the fake handler of §8, a fake `TimeProvider`):

- Run times: `TheRunStartIsThisAttempts` / `TheJobIsTheRunningOneOnThisRunner` / `JobsArePagedUntilTheJobIsFound` / `PagingStopsAtTenPages` / `NoRunningJobOnThisRunnerLeavesTheJobStartNull` / `TwoRunningJobsOnOneRunnerAreAmbiguous` (also across pages) / `AForbiddenJobsCallNamesActionsRead` / `AFailedJobsCallKeepsTheRunStart` / `AFailedRunCallStillReadsTheJobStart` / `AnUnparseableTimestampReadsAsNull`
- Default branch and text: `TheDefaultBranchComesFromTheRepository` / `ARefsHeadsDefaultBranchIsStripped` / `PullRequestTextComesFromThePull`
- PR of run: `AForkWorkflowRunFindsItsPullRequest` / `AForbiddenPullListNamesPullRequestsRead` / `APullRequestFromAnotherRepositoryWithTheSameShaIsNotTaken` / `ADeletedForkNeverMatches` / `AClosedPullRequestIsNotTaken` / `AStaleHeadFindsNothing` / `TwoMatchingPullRequestsAreAmbiguous` / `TheOpenListStopsAtThreePages` / `OneMatchInACutOffListIsTaken` / `HeadShaAndForkComeFromThePayload` / `NoPayloadStringEntersAUrl` (a fork whose name and branch hold `/`, `?`, `#` and `..`: every request URI is `{repo}` and the fixed query)
- Requests: `EveryRequestCarriesTheGitHubHeaders` (incl. `User-Agent`) / `OnlyTheApiUrlIsCalled` (GHES `https://ghes.example/api/v3` keeps `/api/v3`) / `ARedirectIsAFailure` / `OneRetryOn5xxAndRateLimits` / `ALongRetryAfterIsNotWaited` / `WithoutATokenNothingIsCalled` / `AnOddRepositoryNameCallsNothing` / `AnOversizedResponseIsAFailure` / `LookupsStopAtTheDeadline` (a handler that never answers: after 30 s on the fake clock each requested field has a "lookup time limit" gap; a later lookup makes no call) / `TheCallersCancellationPropagates` / `TheTokenIsNeverInADiagnostic`

`Xping.Providers.GitHub.Tests/Context`: §3.3.

`Xping.Providers.Abstractions.Tests`:

- `ATitleMeansThePullRequestTextIsFilled` (a PR with a title and `null` description makes no lookup) / `APartialLookupWarnsOncePerMissingField` / `APushTriggeredWorkflowRunMakesNoPullRequestLookup`

`Xping.Cli.Tests`:

- `TheSharedHttpClientDoesNotFollowRedirects`

No test touches the network; recorded files only (AGENTS.md).

## 12. Code changes

| Where | Change |
|---|---|
| `Xping.Providers.GitHub` | `GitHubProviderApi` (its request handling moved to `LookupRequests` in `Xping.Providers.Abstractions` with Spec 048); `GitHubAdapter.CreateApi` returns it; `GitHubApi.Request` adds `User-Agent`. |
| `Xping.Providers.Abstractions` | Nothing left: Spec 008 phase 1 built the §10 shapes and `CompleteAsync` with these rules (PR text filled by a title, §5.3; XPD021 per gap, §4.2; `PullRequestOfRun` skipped unless `TriggeringRun.IsPullRequest`, §6), with their `Xping.Providers.Abstractions.Tests`. |
| `Xping.Cli/Hosting` | The API `HttpClient` (Spec 008 §6, Spec 035 §9.3) gets a `SocketsHttpHandler` with `AllowAutoRedirect = false`, under the handler that logs one line per call (§7). |
| `samples/providers/github/` | §3's fixtures and recorder, §8's responses; a row in `samples/README.md`. |
| `tests/Xping.Providers.GitHub.Tests` | §11; the fake handler. |

No new package: `jq` and `sed` run only on a maintainer's machine, not in tests or CI. No template change: Spec 043 §7 already grants `actions: read` to `record` and `pull-requests: write` (which includes read) to `check`; Spec 051 §7.2 grants the `comment` job's.

### Out of scope

- The comment client (Spec 035), step summary (Spec 036), history remote and credentials (Spec 026), the writer credential's form (Spec 010).
- `xping comment` and its workflows (Specs 051, 043); this spec only makes its PR lookup.
- Backfill from artifacts (Spec 055). The attempt store (Spec 082) calls no API: GitHub's action downloads its artifacts.
- GitHub Enterprise Server fixtures: the URL join is unit-tested, nothing is recorded.
- Check runs, annotations, SARIF upload (Spec 037).

## 13. Decisions

| Question | Decision |
|---|---|
| How to verify Spec 008's GitHub reader | Recorded env and payloads per event, scrubbed and committed, with an expected context each (§3). Hand-written only for what a real run can't produce. |
| Which job is this job | The running job on `RUNNER_NAME` in this attempt's job list, as Spec 008 §6 proposed; ambiguous → `null` (§4). |
| Run start | This attempt's `run_started_at`, not the first attempt's (§4.1). |
| A partial run-times answer | Keep what was found; one XPD021 per missing field (§4.2). |
| Finding a fork PR | Only for a PR-triggered `workflow_run` without a PR in the context. Commit's PRs (404/422 read as none), then open PRs, matched on head SHA, head repo and base repo; exactly one or nothing (§6). |
| Untrusted values in requests | None: only repository, ids and SHAs (§6.1). The fork's branch name is never a query parameter, though `?head=owner:branch` would be one call. |
| PR text with an empty description | Filled when the title is set; no call (§5.3). |
| Redirects | Not followed by the API and comment clients (§7). Artifact downloads are their specs' call. |
| `User-Agent` | `xping/<version>`, required by GitHub (§7). |
| History push credentials (breakdown) | Not here: Spec 026 builds `HistoryRemote`, Spec 010 picks the credential. |
| Comment client (breakdown, "exists") | Spec 035 reshapes it; this spec only records its responses (§8). |
| New diagnostics | None; XPD021 covers every lookup failure. |

## 14. Risks

- **Runner names on hosted runners** are assumed unique among a run's running jobs. Check 4 (§9) found them unique in a matrix; if two hosted jobs ever share a name, the job start is `null` and Spec 006 §5.1's fallback applies.
- **`commits/{sha}/pulls` and forks.** GitHub lists no fork PRs there (§15, check 6). The open list covers the 300 most recently updated PRs; in a busier repo, a fork relay whose PR isn't among them finds none (no comment, XPD021).
- **Dependabot PRs** get a read-only token unless the workflow's `permissions` raise it. Spec 043's `check` job grants `pull-requests: write` explicitly, which GitHub honours for Dependabot runs; check 8 confirmed it (§15).
- **Recorded payloads go stale.** GitHub adds fields (ignored) and rarely removes them. A removed field the reader needs reads as `null` with XPD020, the safe failure; re-recording is one workflow run.
- **Fixtures in a public repo.** The scrubber replaces names, emails, account ids and node ids; `scrub.sh --check` and `TheFixturesAreScrubbed` guard it. The repo and fork are deleted after recording, so SHAs and repo-scoped ids lead nowhere. The org and the maintainer's account outlive them, which is why their names and ids are scrubbed.
- **GitHub Enterprise Server** is not recorded. Its API is the same under `/api/v3`; older GHES versions may lack the attempts endpoints, which then fail with XPD021 and the fallbacks apply.

## 15. Results

Run on 2026-12-10 on GitHub-hosted `ubuntu-latest` runners, with an `xping` built from phase 2. Runs are named by ID: the test repo's name is kept out of this repo (§3.2).

| # | Result | Run |
|---|---|---|
| 1 | Pass. The report starts as its own heading after a summary written with and without a final newline, `<details>` folds the info findings, and no `<sub>` or other tag shows as text. | 48575747285 |
| 2 | Pass. Posted in Xping's own escaping, no mention, issue reference, URL, `www.` name, email or emoji shortcode linked or notified; the same text without it did. The backslash is needed too: `www.` with the joiner alone still links. | PR comment |
| 3 | Pass. `GET /user` gives 403 to `GITHUB_TOKEN`, and the comment's author is `github-actions[bot]`, `type: "Bot"`. | 48575747285 |
| 4 | Pass. The recorded `startedAt` is each job's own `started_at` for all 4 legs, and for the failed leg's re-run, whose attempt lists the other 3 legs as completed. | 48575720505, attempts 1 and 2 |
| 5 | Pass: `check` on a same-repo PR makes 0 lookups, `record` on a default-branch push makes 2 (both `actions: read`). Every recorded event has `repository.default_branch`, `schedule` included. | 48575747285, 48575720505, 49800992397 |
| 6 | Call 1 never finds a fork PR: `[]` for the test repo's, and for 19 open fork PRs in four public repos. Dropped (§6.1). | `record-api` |
| 7 | `reusable`: both callers see the inner job ID and the caller's workflow file, so they share a key; `--env` separates them. `container`: no `ImageOS` or `ImageVersion`, so the key has no image. | the §3 recordings |
| 8 | Pass. With `permissions` as Spec 043 §7.2's `check`, Dependabot's token has `pull-requests: write`, and the comment is posted. Its secrets are Dependabot's own, so `XPING_HISTORY_TOKEN` would be absent; `check` doesn't use it. | 48579882993 |

## 16. Conflicts found while writing this spec

- **The breakdown** listed "comment client (exists), history push credentials" and "check Spec 036's step summary". Spec 035 owns the client and Spec 026 `HistoryRemote`; the summary is a real-run check (§9). Scope line updated.
- **Spec 008 §6** called a lookup for any field "still `null`", which makes a PR-text call for every GitHub PR with an empty description, and had no way for one lookup to fill part of a record. PR text now counts as filled when the title is set (§5.3), and a partial lookup warns per missing field (§4.2). Spec 008 §6 updated.
- **Spec 008 §6** said `IProviderApi` calls only `ApiUrl` but not that redirects are refused; .NET's default handler follows them to any host. Added (§7); Spec 008 §6 updated.
- **One shared `HttpClient` without redirects** would break artifact downloads: GitHub's `actions/artifacts/{id}/zip` and GitLab's job artifacts answer with a redirect to blob storage (Spec 055; Spec 082 downloads nothing). The no-redirect rule covers only the API and comment clients; those specs choose their download client, and whether a blob-storage host counts as "the CI provider's own API" under AGENTS.md is theirs to settle. Settled for backfill only (Spec 052 O1, decided by the user 2026-12-03; AGENTS.md updated); the API and comment clients still refuse every redirect.
- **Spec 008 §6** ran `PullRequestOfRun` on any `workflow_run` with a triggering head, which makes calls and an XPD021 after every push-triggered run. `TriggeringRun.IsPullRequest` added (§3, §4) and the lookup gated on it. Its retry rule also lacked GitHub's rate-limit 403, and its list of GitHub lookups lacked PR text. Spec 008 updated.
- **Spec 035's `GitHubApi.Request`** had no `User-Agent`; the dashboard's named client set it. Added here, since both clients share the helper (§7), and to Spec 035 §9.3 with the no-redirect rule, since its phase 2 may be built first.

## 17. Implementation phases

Built on `feat/spec-047-github-adapter` off `main`, one branch per phase (`phase/spec-047-github-adapter/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Fixtures | `1-fixtures` | §3: recorder, scrubber, recorded context fixtures, `expected.json`; §8's API recordings made in the same runs. | §3.3. | — (Spec 008 phase 2 [the reader]) |
| 2. API | `2-api` | §4–§7, §10, §12 except the fixtures; Spec 008's changes. | `Api`, Abstractions, Cli. | 1 (Spec 008 phase 1; Spec 035 phase 2 [the reshaped `GitHubApi`, `ApiUrl` join, public `VcsCredential`]) |
| 3. Real runs | `3-real-runs` | §9 and §15; updates to Specs 024, 035, 036, 038 with the results. Doc and fixture changes only, unless a check fails. | — | 2 (Specs 026, 035, 036 built) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, every GitHub field in Spec 008 §4 is filled by a recorded fixture or has a hand-written one saying why, and §15 has a result for every check in §9.
