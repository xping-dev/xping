---
spec: "049"
status: done
depends_on: ["008", "010", "011", "024", "026", "035", "036", "038", "040", "047"]
---

# Spec 049: GitLab Provider Adapter

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-049-gitlab-provider-adapter) (Q5, Q7, Q8, Q28). This file says exactly what to build.
> Contract: no `IProviderApi` for GitLab: `GitLabAdapter.CreateApi` keeps returning `NoProviderApi` (Spec 008 §6). Recorded fixtures in `samples/providers/gitlab/`. Projects: `Xping.Providers.GitLab` and its tests; the shared env-fixture loader in `tests/Shared` (§3.2).
> No new diagnostic, exit code, option, config key or package. No public schema.

## 1. Summary

Spec 008 built the GitLab reader (env only) and, unlike on GitHub and Azure DevOps, left it no API lookups: GitLab puts everything Xping reads into predefined variables, MR title and description included. Other specs own the rest of the adapter: the MR note client (Spec 035), the Code Quality report and log section (Spec 036), the history remote and its credentials (Spec 026). This spec:

- records env from real pipelines of every kind Xping handles (MR, merged results, merge train, fork MR run in the fork and in the parent, child pipelines, push, tag, schedule, manual), scrubs it, and makes it the reader's fixtures (§3), settling the † cells of Spec 008 §4 and Spec 024 §4.2, §5.2;
- fixes what the recordings and GitLab's docs show the reader gets wrong or leaves open: MR child pipelines, fork pipelines run in the parent project, the read credential (§4, §6, §9);
- confirms there is still nothing to look up (§5) and says which token does what (§6);
- records real API responses for Spec 035's note client (§8);
- runs the checks other specs left for a real GitLab pipeline (§10), including Spec 086's `pipefail` assumption (§4.5), and writes the results into those specs.

It mirrors Specs 047 and 048 wherever GitLab allows. Rules of thumb as there: **only runner-set values enter a URL**; **unknown is `null`, never a guess**; **only `ApiUrl` is called, and redirects aren't followed**.

## 2. Conventions

As Spec 008 §2. `ApiUrl` is `CI_API_V4_URL` (`https://gitlab.com/api/v4`, or a self-managed instance's, relative URL root included), joined as Spec 035 §10 does. `ServerUrl` is `CI_SERVER_URL`. "In the fork" means the pipeline runs in the MR's source project: `CI_PROJECT_ID` and `CI_MERGE_REQUEST_PROJECT_ID` both set and different (on push, tag and schedule pipelines the second is unset: not in the fork). "Run in the parent" means a fork MR's pipeline a member of the target project started there: `CI_PROJECT_ID` = `CI_MERGE_REQUEST_PROJECT_ID` while `CI_MERGE_REQUEST_SOURCE_PROJECT_ID` differs.

Version notes below are GitLab's docs as of 2026-12 (GitLab 19.x).

## 3. Recorded fixtures

### 3.1 What is recorded

Merged results pipelines, merge trains and project access tokens on gitlab.com need Premium, so the recordings run in a throwaway gitlab.com group on a free 30-day Ultimate trial, with a public project, a fork of it by a throwaway "contributor" account, and a second, private project for §10 item 8. No self-managed instance is set up (§13): at this stage it costs more than it tells, so nothing on self-managed GitLab is verified, as in Spec 010 (§11.1 there). Free-tier behaviour comes from GitLab's docs. **The group and the contributor's fork are deleted after phase 3's real runs (§10)**, which need the same setup; until then the fixtures stay on the phase branches. So kept ids and SHAs point nowhere once anything is public (§3.2).

| Fixture | Trigger | Checks |
|---|---|---|
| `mr` | MR pipeline (`detached`) from a branch | `merge_request_event`, `CI_MERGE_REQUEST_EVENT_TYPE=detached`, IID, title, description, `CI_MERGE_REQUEST_SOURCE_BRANCH_SHA` empty so `HeadSha` = `CI_COMMIT_SHA`, `DiffBase`, `IsFork: false` |
| `mr-no-description` | MR with an empty description | `CI_MERGE_REQUEST_DESCRIPTION` is set and empty (recorded); reads as `Description: null` (§4.2) |
| `mr-long-description` | description of 3 000 characters over several lines | cut at 2 700, `CI_MERGE_REQUEST_DESCRIPTION_IS_TRUNCATED=true`; a multi-line value in the fixture format (§3.2) |
| `mr-merged-results` | merged results pipeline (merge commit method) | `merged_result`; `CommitSha` the merge commit, `HeadSha` from `CI_MERGE_REQUEST_SOURCE_BRANCH_SHA`, `CI_MERGE_REQUEST_TARGET_BRANCH_SHA` set |
| `merge-train` | merge train, merge commit method | `merge_train` → `MergeQueue` with its MR |
| `merge-train-ff` | merge train, fast-forward merge method | the parents of `CI_COMMIT_SHA` (Spec 011 §16; §10 item 6) |
| `mr-fork` | MR from the contributor's fork, pipeline in the fork | `Repository` the target, `DefaultBranch: null`, `IsFork: true`; no `XPING_GITLAB_TOKEN` |
| `mr-fork-parent` | the same MR, run in the parent by the maintainer | `IsFork: true`, `DefaultBranch` set (§4.3) |
| `push-default` | push to `main` | `Push`, `IsDefaultBranchRun: true` |
| `push-branch` | push to a branch with an open MR (branch pipeline) | `Push`, `IsDefaultBranchRun: false`, no `PullRequest` (`CI_OPEN_MERGE_REQUESTS` isn't read) |
| `tag` | push of a tag | `Other`, `Branch: null` |
| `schedule` | pipeline schedule on `main` | `Scheduled` |
| `web` | "Run pipeline" in the UI on `main` | `Manual` |
| `child-mr`, `child-push` | a `trigger: include:` child of `mr` and of `push-default` | `CI_PIPELINE_SOURCE=parent_pipeline`; whether the MR variables reach the child (§4.1) |
| `parallel` | a job with `parallel: 2` | `CI_NODE_INDEX`, `CI_NODE_TOTAL`, the ` 1/2` suffix dropped from `Job.Name` |
| `matrix` | a job with `parallel: matrix` of two legs | the name form (`rspec: [2.7, mysql]` †), the leg; `CI_JOB_GROUP_NAME` (GitLab 17.10+) as a cross-check (§4.4) |
| `retry` | `push-default`'s `record` job retried (GitLab retries a passed job too, so no forced failure) | a new `CI_JOB_ID` (the job attempt), `CI_JOB_STARTED_AT` and `CI_JOB_RETRY_COUNT=1`, the same `CI_PIPELINE_ID` |

Each fixture is two files in `samples/providers/gitlab/<fixture>/`: `env` (§3.2's format) and `expected.json`, written as Spec 047 §3.1 says. Fixtures with several jobs hold one folder per job (`parallel-1`, `parallel-2`, `matrix-1`, `matrix-2`). Recorded 2026-12-27 on gitlab.com 19.8 hosted runners (`saas-linux-small-amd64`, image `alpine:3.21`). These replace Spec 008's hand-written GitLab fixtures. Hand-written ones stay only for what a real run can't produce: a malformed SHA or IID, a non-JSON `CI_RUNNER_TAGS`, a relative URL root (§10 item 12 decides its `ServerUrl`).

### 3.2 The recorder and the scrubber

`samples/providers/gitlab/recorder/record-context.yml`, included from the test project's `.gitlab-ci.yml` (`include: local:`), with one job per fixture shape and `rules` per pipeline source. One script line per job, in an image with `jq`:

```sh
jq -rn 'env | to_entries[] | select(.key | test("^(CI_|GITLAB_)")) | select(.key | test("^(CI_JOB_TOKEN|CI_BUILD_TOKEN|CI_REGISTRY_PASSWORD|CI_DEPENDENCY_PROXY_PASSWORD|CI_DEPLOY_PASSWORD|CI_REPOSITORY_URL|CI_JOB_JWT.*)$") | not) | "\(.key)=\(if (.value | test("[\n\r]|^\"")) then (.value | @json) else .value end)"' | sort > env
```

then uploads `env` as an artifact named `<kind>-$CI_JOB_NAME_SLUG-$CI_JOB_ID` (the pipeline kind from the job's `rules`; MR fixtures that differ only in the MR are told apart on download), with `artifacts:access: developer` and `expire_in: 1 day`: the project is public, and the file holds real names and emails until it is scrubbed. The job token and its copies (`CI_REGISTRY_PASSWORD`, `CI_DEPENDENCY_PROXY_PASSWORD`, and `CI_REPOSITORY_URL`, which holds `gitlab-ci-token:<token>@`) and a deploy token's `CI_DEPLOY_PASSWORD` never reach the file. The project's own CI/CD variables (§8's token, §10's `XPING_GITLAB_TOKEN` and `XPING_HISTORY_TOKEN`) are environment-scoped to jobs the recorder doesn't declare, none is named `CI_*` or `GITLAB_*`, and no job defines `id_tokens`; the prefix filter and the deny-list are the guards.

**Multi-line values.** GitLab puts the MR description into env, and it may span lines. `KEY=value` lines (Spec 008 §12.2) can't hold that, so a value with a line break, or one that starts with `"`, is written as a JSON string (`CI_MERGE_REQUEST_DESCRIPTION="Fixes the cart.\n\nSkip: flaky"`). The shared fixture loader in `tests/Shared` gets an option, on only for GitLab fixtures, that reads a value starting with `"` as JSON; GitHub and Azure DevOps fixtures are read as before, since their recorders write raw values (Azure's `BUILD_SOURCEVERSIONMESSAGE` may start with `"`).

A maintainer downloads the artifacts and runs `samples/providers/gitlab/recorder/scrub.sh <dir>` (`jq` and `sed` only), shared in shape with Spec 047's:

- names, each to its own placeholder (never in a value of a key ending `_SHA`, which stay as recorded; `--check` fails if such a value is neither empty, 40 or 64 hex characters, nor, for `CI_COMMIT_SHORT_SHA`, 8 or more): group → `xping-fixtures`, project → `context-fixtures`, private project → `private-fixtures`, the contributor's namespace and fork → `contributor` and `context-fixtures`, maintainer → `maintainer`, the project access tokens' bot users (`project_<id>_bot_<hash>`) → `xping-bot` and `xping-read-bot`, the self-managed host → `gitlab.example.com` (all of them in the `--check` names file), in every value (URLs included, any case, also inside longer words);
- `GITLAB_USER_EMAIL`, `CI_COMMIT_AUTHOR`'s address and every `email` or `public_email` in responses → `<login>@example.com`; `GITLAB_USER_NAME`, `CI_COMMIT_AUTHOR`'s name and a person's `name` in responses → the login; `avatar_url` → empty string;
- user ids (`GITLAB_USER_ID`, `id` of any user object (`author`, `/user`, `owner`), `creator_id`, and any other number equal to a listed account's id) → fixed values per account: maintainer `1`, contributor `2`, the `api` and `read_api` tokens' bot users `3` and `4`, the history writers' `5` (phase 3); accounts GitLab runs and no line lists (Duo's `GitLabDuo`, whose login is kept) get `6` to `9` in order of first appearance in one scrub run. The accounts outlive the group, and every login is in the names file. The fork's namespace id (`CI_PROJECT_NAMESPACE_ID`, the contributor's personal namespace) → `10`. Project, group, pipeline, job, MR and note ids are kept: they belong to the deleted group;
- `CI_RUNNER_SHORT_TOKEN` (the start of the runner's authentication token, 9 characters on gitlab.com) → `xxxxxxxx`. gitlab.com hosted runner descriptions and ids are kept;
- display names: `GITLAB_USER_NAME` → `GITLAB_USER_LOGIN`'s placeholder, and `CI_COMMIT_AUTHOR`'s name → its email's account, not by name: two accounts may share a display name (the recording's did). `git@gitlab.com` in SSH clone URLs is not an email.

SHAs are kept. `scrub.sh --check <dir> <names-file>` is Spec 047 §3.2's check.

### 3.3 Runner type

GitLab documents no variable that says whether a runner is GitLab-hosted, and finding one needs a runner of each kind side by side, as Spec 048 §3.3 does. Only gitlab.com hosted runners are recorded (§3.1), so `Runner.Type` is `—` on GitLab, and Spec 008 §4 and Spec 024 §4.2 drop the †. Runner tags and descriptions don't qualify either way: a team chooses them.

### 3.4 Tests

- `EveryRecordedFixtureReadsAsExpected` (theory over the folders): `ReadContext` on the fixture's `env` gives `expected.json` byte for byte, and no XPD020.
- `TheFixturesAreScrubbed`: no email outside `@example.com`; user ids are `1` to `9`; names are only the placeholders; no `CI_JOB_TOKEN`, `CI_BUILD_TOKEN`, `CI_JOB_JWT*`, `CI_REPOSITORY_URL`, `CI_REGISTRY_PASSWORD`, `CI_DEPENDENCY_PROXY_PASSWORD` or `CI_DEPLOY_PASSWORD` key; no `gitlab-ci-token:`, `glpat-`, `glcbt-`, `glrt-`, `glptt-` or `gldt-` anywhere; no JWT shape (Spec 048 §3.4); `CI_RUNNER_SHORT_TOKEN`, where present, is `xxxxxxxx` (also in `scrub.sh --check`); every `*_SHA` value is empty, 40 or 64 hex characters, or (`CI_COMMIT_SHORT_SHA`) 8 or more.
- `AMultiLineValueRoundTrips` (`tests/Shared`): with the GitLab option, a JSON-string value reads back with its line breaks and a plain value with `=` and spaces reads as is; without it, a value starting with `"` reads as is.

Spec 008 §13's GitLab reader tests stay; those whose case is now recorded read the recorded fixture.

## 4. What the reader reads

### 4.1 Pipeline kinds

Spec 008 §3.2 holds, with one change. GitLab child pipelines (`trigger: include:`) have `CI_PIPELINE_SOURCE=parent_pipeline`, which Spec 008 read as `Other`: a monorepo that runs its tests in a child pipeline of an MR would get no PR and no diff. GitLab passes the parent's `CI_MERGE_REQUEST_*` variables to the child (its docs; `child-mr` confirms). So a `parent_pipeline` is read by them:

| `parent_pipeline` with | `Event` |
|---|---|
| `CI_MERGE_REQUEST_IID` and `CI_MERGE_REQUEST_EVENT_TYPE=merge_train` | `MergeQueue` |
| `CI_MERGE_REQUEST_IID` otherwise | `PullRequest` |
| anything else | `Other` |

Both MR kinds never write history, so the change can only add a diff, never a write. A child without MR variables stays `Other` and never writes: its variables can't say what its parent was (a push, a schedule, a multi-project downstream, an external GitHub PR whose branch may be named `main`), and reading it as `Push` would let some of those write default-branch history. So a team whose default-branch tests run only in child pipelines records no history today; open point in §15. A branch pipeline of a branch with an open MR stays `Push`: `CI_OPEN_MERGE_REQUESTS` may list several MRs and isn't read.

### 4.2 MR title and description

`CI_MERGE_REQUEST_TITLE` is set on every MR pipeline, child pipelines included, and so is `CI_MERGE_REQUEST_DESCRIPTION` unless the MR has none (`mr-no-description` shows whether it is then empty or unset). GitLab cuts the description at 2 700 characters and says so in `CI_MERGE_REQUEST_DESCRIPTION_IS_TRUNCATED`. The cut text is used as is (Q28: a claim adds evidence, never changes a level; a claim in the cut-off part is missed). The flag isn't read. An empty or unset description variable is `Description: null`, never XPD020: an MR without a description is not an error. A missing title on an MR pipeline is XPD020, as for every required MR variable.

### 4.3 Forks

GitLab runs a fork MR's pipeline in the fork by default, with the fork's configuration, variables and job token. A member of the target project may run it in the parent instead, and GitLab does so itself when the MR's author can push to the target (§16, check 8); it then gets the parent's job token and unprotected variables (protected ones never reach an MR pipeline). Both read as `IsFork: true`, so `Comment` is `ForkPullRequest` either way (Q8): Code Quality and the log section carry the report.

| | In the fork | Run in the parent |
|---|---|---|
| `Repository` | `CI_MERGE_REQUEST_PROJECT_PATH` (the target) | the same |
| `DefaultBranch` | `null` (the fork's `CI_DEFAULT_BRANCH` isn't the target's) | `CI_DEFAULT_BRANCH` |
| `XPING_GITLAB_TOKEN` | absent (the fork's variables) | present when the fork's configuration declares the `xping-comment` environment (§15); never used: `ForkPullRequest` |
| History read credential | none: anonymous, which reads a public target; a private target gives XPD042 (Spec 026) | `CI_JOB_TOKEN` (§6, changed) |
| `origin` (Spec 011 fetches) | the fork | the target project |

### 4.4 Job names

Spec 024 §5.2 parses `CI_JOB_NAME`. GitLab's docs give the matrix form (`rspec:test: [ruby, ubuntu]`), which §5.2's rule reads as job `rspec:test`, leg `ruby, ubuntu`; `matrix` confirms it and drops the †. `CI_JOB_GROUP_NAME` (17.10+) is not read: GitLab also groups jobs named alike without `parallel` (`build 1/2`, `build 2/2` → `build`), which Spec 024 keeps apart on purpose, and older versions lack it. `TheJobNameParseAgreesWithTheGroupName` checks the two agree on `parallel` and `matrix`.

There is no variable with the tags a job asked for, only `CI_RUNNER_TAGS` (the runner's). Spec 024 §4.2's runner tags stay out of the key for good.

### 4.5 Shells and `pipefail` (Spec 086)

Spec 086 §5.5 leaves GitLab steps out of `piped`, assuming GitLab runs scripts with `pipefail`. From the runner's source (`shells/bash.go`, `BashWriter.Finish`), every bash or sh script, on every executor, starts with

```sh
case "$(set -o)" in *"pipefail"*) set -o pipefail;; esac; set -o errexit
```

so `pipefail` is on whenever the shell supports it: bash (any image that has it; the runner prefers bash over sh) and BusyBox ash (Alpine). It is off only in an image whose `/bin/sh` lacks the option and has no bash (older `dash`). `FF_ENABLE_BASH_EXIT_CODE_CHECK` adds an explicit `$?` check after each line; it doesn't change pipes. PowerShell (`pwsh`, `powershell`; the shell of Windows runners) has no `pipefail`: the runner checks `$?` after each script line (`if(!$?) { Exit … }`), and a native command's failure before `|` makes `$?` false: on gitlab.com's Windows runners, whose shell is Windows PowerShell 5.1, `dotnet test … | Tee-Object …` fails the job (§16, check 7). `pwsh` 7, a runner setting, is unchecked.

Verdict: the assumption holds for the shell `init`'s templates use (bash, Spec 043 §7.3) and for most Linux images, and for gitlab.com's Windows runners, but not for dash-only images or runners set to `pwsh`, which are unchecked. The job's shell is runner configuration, not in the YAML, so XP010 can't tell; GitLab stays out of `piped`, and Spec 086 §5.5 and §15 now say why and what it misses.

### 4.6 Diff base

Spec 008 §4's `CI_MERGE_REQUEST_DIFF_BASE_SHA` stays the diff base. It is an ancestor of the MR's head, so a shallow clone only deepens the head's side, and it is in a fork's history (Spec 011 §4.3).

GitLab 19.7 added `CI_MERGE_REQUEST_PIPELINE_BASE_SHA` (an experiment, behind a feature flag off by default, which gitlab.com customers can't turn on): "the SHA of the target branch commit that the pipeline is based on". It is not read. On detached pipelines it is the target tip, which a shallow clone must deepen back to the fork point (Spec 011 §4.3 gives up after about 2 100 commits), and a fork may not have it at all. It would help only on a fast-forward merge train (no merge commit, Spec 011 §16), and only if it names the previous car rather than the target tip. Checking that needs a self-managed EE instance (gitlab.com customers can't turn the flag on), which this spec doesn't set up (§10 item 6, §13), so it stays unread and Spec 011 §16's risk stands.

## 5. No provider API

Spec 008 §6 decided GitLab needs no lookups; the recordings confirm it field by field:

| Field | From |
|---|---|
| Run and job start | `CI_PIPELINE_CREATED_AT`, `CI_JOB_STARTED_AT` |
| Default branch | `CI_DEFAULT_BRANCH`; `null` in the fork on purpose (§4.3) |
| MR title and description | `CI_MERGE_REQUEST_TITLE`, `CI_MERGE_REQUEST_DESCRIPTION`, cut at 2 700 (§4.2) |
| PR of a run | not applicable: no relay on GitLab (Q8) |

So `GitLabAdapter.CreateApi` returns `NoProviderApi`, `ApiLookups` is `NotNeeded` (Spec 008 §5), there is no XPD021 on GitLab, and `check` and `record` make no call in Spec 038's `provider` stage (§10 item 11). Backfill reads pipelines, jobs and reports through its own source (Spec 054), which is not an `IProviderApi` and runs only in `xping backfill`. The job token could read the whole description (`GET /projects/:id/merge_requests/:iid` is among its allowed endpoints) but isn't used for it (§14; open point in §15).

## 6. Tokens

| Variable | Used for | Never for |
|---|---|---|
| `XPING_GITLAB_TOKEN` (`Tokens.Api`) | MR notes (Spec 035), only when set (Q5). A project access token, `api` scope, Reporter or higher. In the backfill job, a separate `read_api` token under the same name reads pipelines, jobs and reports (Spec 054 §3, §13). | history (Q7) |
| `XPING_HISTORY_TOKEN` (`Tokens.HistoryWriter`) | history pushes (Spec 026, Spec 010) | anything else |
| `CI_JOB_TOKEN` (`ProviderSecrets.HistoryReader`) | reading the history branch (Spec 026 §4.1) | notes, pushes, API calls |

**The read credential changes.** Spec 026 §4.1 gave no read credential to any fork MR pipeline (`IsFork == true`), because in the fork the job token is the fork's and may not read the target. A fork MR pipeline run in the parent has the parent's job token, which reads the target like any MR pipeline; leaving it out makes a private project's history unreadable there. So `GitLabAdapter.ReadSecrets` gives `CI_JOB_TOKEN` as `HistoryReader` unless the pipeline runs in the fork (`CI_PROJECT_ID` and `CI_MERGE_REQUEST_PROJECT_ID` both set and different; on push, tag and schedule pipelines the second is unset, so they read with the token). In the fork the token goes into `RedactOnly` instead, so it is still registered with `Redaction` (Spec 008 §7) and never printed. Reading is harmless: the token reads only, and history is data. Spec 008 §4 and Spec 026 §4.1 updated.

**The job token posts no notes.** GitLab's docs list only `GET` notes endpoints for `CI_JOB_TOKEN`, so it can't post an MR note on any version. Spec 010 T9 confirmed it on gitlab.com: the `POST` answers HTTP 401. Phase 3 records the response as a fixture (§8, `job-token-note`). Without `XPING_GITLAB_TOKEN`, `Comment` is `NoToken` and Spec 038's note names the variable.

**Job token push.** GitLab 18.4 made "Allow Git push requests to the repository" generally available for the job token (off by default; pushes it makes trigger no pipeline). Xping never pushes with it (Q7). Spec 010 T3, with it on: the history branch protected for the project access token's bot user only (Premium) refuses it; protected for Maintainers (all Free allows) a Maintainer's MR job token appends, so on Free history writes are unprotected and Spec 043 warns (Spec 010 §11.2).

## 7. Requests

No lookups (§5), so the GitLab API clients are Spec 035's note client, with Spec 035 §9.3's timeouts, retries (never a create on a transient failure) and no redirects, and Spec 054's backfill source, with Spec 052 §7.2 and §7.4's timeouts, retries and no redirects. This spec adds to `GitLabApi.Request`, whose headers both share:

- **`User-Agent: xping/<informational version>`**, as on GitHub and Azure DevOps, so an admin can tell Xping's calls apart in the instance's logs. GitLab doesn't require it.
- **The token stays in `PRIVATE-TOKEN`.** GitLab documents it for personal, project and group access tokens on every supported version, and it is what the client sends today. `Authorization: Bearer` works too, but an authenticating proxy in front of a self-managed instance may own that header. Git gets the token as `Basic oauth2:<token>` (Spec 026 §4.2); the API and git forms differ by GitLab's design, not by choice.
- **No `JOB-TOKEN` header anywhere**: the job token never reaches the API (§6).

## 8. Recorded API responses

`samples/providers/gitlab/api/<name>.json`, Spec 047 §8's format, recorded with `curl -sS -D` by a `record-api` job in the test project (`record-api.sh`, started through the API with `RECORD_API=1` and `MR_IID`, which needs the project's "Minimum role to use pipeline variables" at Maintainer) and scrubbed by `scrub.sh` in the same run as the env fixtures. A gitlab.com trial allows one active project access token in the whole group, so the `api` token recorded first, was revoked, and the `read_api` token recorded `notes-forbidden` in a second run (2026-12-27). The two project access tokens (`api` scope, and `read_api` only for `notes-forbidden`) are CI/CD variables scoped to the environment `record-api`, which only that job declares; the job runs `curl` and nothing else, and saves only response headers and bodies, as artifacts with §3.2's `access: developer` and expiry. The job-token call uses `CI_JOB_TOKEN` in the same job. Each file's `request` is the path the client sends, `/api/v4` included, so the shared `RecordedApi` handler (`tests/Shared`) serves it by method, path and query and fails the test on any request it has no file for.

| Name | Used by |
|---|---|
| `project` (`GET /projects/:path`) | Spec 035 `ResolveRepositoryAsync` |
| `user` (`GET /user` with the project access token: its bot user) | Spec 035 §9.2 |
| `notes` (the client's query, `order_by=created_at&sort=desc`: Xping's note, the maintainer's note holding the marker, two system notes and two by `GitLabDuo`, which reviewed the MR before Duo was turned off), `note-created`, `note-updated` | Spec 035 §9.2, §15 |
| `notes-forbidden` (a project access token with `read_api` only: `POST` refused with 403 `insufficient_scope`) | Spec 035 §9.4 |
| `unauthenticated` (no token on the private project: `GET /projects/:path` answers 404 `Project Not Found`, not 401) | Spec 035 §9.4 |
| `job-token-note` (`POST …/notes` with `JOB-TOKEN: $CI_JOB_TOKEN`: 401, as Spec 010 T9 found) | §6, Spec 010 T9 |
| `rate-limited` (429 with `Retry-After` and `RateLimit-*`) | Spec 035 §9.3. Hand-written from GitLab's documented headers and marked so |
| `redirect` (301 from `http://` to `https://`: gitlab.com's Cloudflare answers it before GitLab does) | Spec 047 §7. Hand-written, marked so |

These replace Spec 035's hand-written GitLab responses. Response headers are kept except `set-cookie`, `x-request-id`, `x-gitlab-meta` (it holds the correlation id), `cf-ray`, `gitlab-lb` and `gitlab-sv`.

## 9. Context changes (Spec 008)

| Change | Why |
|---|---|
| A `parent_pipeline` with MR variables reads as its MR (§4.1) | A child pipeline of an MR read as `Other`: no PR or diff. |
| `Description`: an empty or unset variable is `null` without XPD020; the truncation flag isn't read (§4.2) | Older versions lack it; Spec 008's † on the flag is settled. |
| `ProviderSecrets.HistoryReader`: `CI_JOB_TOKEN` unless the pipeline runs in the fork (§6) | A fork MR pipeline run in the parent reads history like any MR pipeline. |

Spec 008 §3.2, §4 and §13 updated in this PR; Spec 026 §4.1 and its tests too.

## 10. Real-run checks

Done once in the test group (§3.1) after Specs 011, 026, 035, 036, 038 and 040 are built, with a pre-release `xping` binary and Spec 057's component (or the binary on `PATH` if it isn't built). Each result is written into the spec named, in the same PR, and summarized in §16 here.

| # | Check | Result goes to |
|---|---|---|
| 1 | Code Quality on an MR on the gitlab.com trial: the MR's report, the pipeline's Code Quality tab and the markers in the diff, as GitLab's docs say (Free's MR report stays from the docs); the base report from `record`'s `[]` on `main`; a fork MR's report (pipeline in the fork) shows on the target MR | Spec 036 §15 |
| 2 | The log section (`section_start` with `[collapsed=true]`) collapses on gitlab.com | Spec 036 §15 |
| 3 | The MR note: written by the token's bot user, found and updated on a re-run (`sort=desc`); the 403 text with a `read_api` token; the job token's answer to a note `POST` | Spec 035 §9.2, §9.4; Spec 010 T9 |
| 4 | A note and a Code Quality description holding `@user`, `!12`, `#1`, `~label`, `%m`, `$12`, `&12` and a URL, each behind U+2060: nothing links or notifies | Spec 035 §17, Spec 036 §15 |
| 5 | Shallow MR pipelines (`GIT_DEPTH` 20, the default, and 1), detached, merged results and merge train: Spec 011's fetch by SHA and deepening from `origin`, with the runner's default credential setup and with `FF_GIT_URLS_WITHOUT_TOKENS` on | Spec 011 §16 |
| 6 | `merge-train-ff`: whether `CI_COMMIT_SHA` has one parent; what `CI_MERGE_REQUEST_DIFF_BASE_SHA` and `CI_MERGE_REQUEST_TARGET_BRANCH_SHA` hold for the second car; `CI_MERGE_REQUEST_PIPELINE_BASE_SHA` with its flag on. **Dropped (2026-12-17):** the flag needs a self-managed EE instance at 19.7 or later, which this spec doesn't set up (§13). The fast-forward train itself is still recorded (`merge-train-ff`, §3.1) and its parents noted in §16; §4.6 stays as is | Spec 011 §4.2, §16; §4.6 |
| 7 | `dotnet test \| tee log` with a failing test: the job fails under bash (the .NET SDK image), BusyBox sh (an Alpine image without bash) and `pwsh` (a gitlab.com Windows runner) | Spec 086 §5.5, §15; §4.5 |
| 8 | Fork MR pipelines in the fork and run in the parent: no note in either; Code Quality in both; history read anonymously from the public project and refused (XPD042) from the private one in the fork; read with the job token when run in the parent | Spec 026 §4.1; §4.3 |
| 9 | `child-mr`: the MR variables reach the child, and `check` there finds the MR; whether the child's Code Quality report shows on the MR (if not, `docs/reference/ci.md` says to run `check` in the parent pipeline) | §4.1, Spec 036 §15 |
| 10 | Spec 024 † names: the matrix form, shard suffix, `CI_RUNNER_TAGS` format, runner type candidates (§3.3) | Spec 024 §4.2, §5.2 and Spec 008 §4 |
| 11 | `check` on `mr` and `record` on `push-default` make no call in the `provider` stage | Spec 038 §7.1 |
| 12 | **Dropped (2026-12-17):** whether a self-managed instance under a relative URL root puts `/gitlab` in `CI_SERVER_URL`. It needs a self-managed instance (§13); Spec 026's clone URL stays `ServerUrl` + path, unverified for such servers | Spec 026 §3.1 (unchanged) |

Spec 026's history fetch and push are checked by Spec 010 and Spec 026, not here.

## 11. C# API

No new type. `GitLabAdapter.CreateApi` keeps returning `NoProviderApi` (Spec 008 §8); `GitLabAdapter.ReadSecrets` follows §6; `GitLabApi.Request` adds `User-Agent` (§7). The shared fixture loader in `tests/Shared` reads JSON-string values (§3.2).

## 12. Tests

`Xping.Providers.GitLab.Tests/Context`: §3.4, and

- `AChildPipelineOfAnMrIsAPullRequest` / `AChildPipelineOfAMergeTrainIsAMergeQueue` / `AChildPipelineOfABranchIsOther` / `AMultiProjectDownstreamIsOther`
- `ThePipelineBaseShaIsNotRead`
- `AnEmptyDescriptionIsNullWithoutXPD020` / `AMissingDescriptionIsNullWithoutXPD020` / `ATruncatedDescriptionIsUsedAsIs` / `AMissingTitleOnAnMrIsXPD020`
- `AForkPipelineRunInTheParentKnowsTheDefaultBranch` / `TheJobNameParseAgreesWithTheGroupName`

`Xping.Providers.GitLab.Tests/Secrets`: `TheJobTokenReadsHistory` / `AForkPipelineInTheForkHasNoReadCredentialAndRedactsTheToken` / `APushPipelineReadsWithTheJobToken` / `AForkPipelineRunInTheParentReadsWithTheJobToken` / `TheJobTokenIsNeverTheApiToken`.

`Xping.Providers.GitLab.Tests/Api` (Spec 035's client over §8's files): `EveryRequestCarriesTheUserAgent` / `TheTokenGoesInPrivateToken` / `NoRequestCarriesAJobToken`. Spec 035 §15's GitLab client tests read §8's files.

No test touches the network; recorded files only (AGENTS.md).

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Providers.GitLab` | The reader: `parent_pipeline` (§4.1), the description rules (§4.2); `ReadSecrets` (§6); `GitLabApi.Request`: `User-Agent` (§7). |
| `tests/Shared` | The env-fixture loader reads JSON-string values (§3.2). |
| `samples/providers/gitlab/` | §3's fixtures, recorder and scrubber, §8's responses; a row in `samples/README.md`. |
| `tests/Xping.Providers.GitLab.Tests` | §12; the fake handler. |

No CLI change: Spec 047 §7's no-redirect handler covers the note client. No template change: Spec 043 §7.3 already scopes `XPING_GITLAB_TOKEN` to `xping-comment` and uses bash.

### Out of scope

- The note client (Spec 035), Code Quality and the log section (Spec 036), the history remote and the writer credential (Spec 026), the writer credential's form (Spec 010), the component (Spec 057). The read credential's GitLab rule is this spec's (§6).
- Backfill from pipeline test reports (Spec 054). The attempt store (Spec 082) is GitHub-only for now (its O1).
- `external_pull_request_event` pipelines (GitLab CI for a GitHub repo): `Other`, no recording.
- Self-managed GitLab: no instance is set up or tested (decided 2026-12-17: not worth it before there are self-managed users). The reader treats `CI_SERVER_URL` and `CI_API_V4_URL` as on gitlab.com. Versions older than the oldest one still getting security fixes are out of scope for good.

## 14. Decisions

| Question | Decision |
|---|---|
| How to verify Spec 008's GitLab reader | Recorded env per pipeline kind and job shape, scrubbed, with an expected context each (§3). Hand-written only for what a real run can't produce. |
| Where to record | A throwaway gitlab.com group on an Ultimate trial (merged results, merge trains, project access tokens) only. No self-managed instance (§13): Free comes from GitLab's docs, and checks 6 and 12 are dropped (§10). |
| Provider API | None: everything is in env (§5). No XPD021 on GitLab. |
| A truncated description | Used as is; no call to read the rest (§4.2). |
| Child pipelines | With MR variables, as their MR; otherwise `Other`, never writing history (§4.1). |
| Fork pipelines run in the parent | Still a fork: no note (Q8); they read history with the job token (§6). |
| Diff base | `CI_MERGE_REQUEST_DIFF_BASE_SHA`, unchanged; `CI_MERGE_REQUEST_PIPELINE_BASE_SHA` not read unless §10 item 6 shows it names the previous car on a fast-forward train (§4.6). |
| `CI_JOB_GROUP_NAME` | Not read; Spec 024's parse stays (§4.4). |
| Credential form on the API | `PRIVATE-TOKEN`; `User-Agent` added (§7). |
| Redirects, retries, time limits | Spec 035 §9.3 and Spec 047 §7 for the note client; no lookups, so no lookup budget or size cap (§7). |
| Job token | Reads history only. Never notes, pushes or API calls (§6). |
| `pipefail` (Spec 086) | On for bash and BusyBox sh, off for PowerShell and dash-only images; GitLab stays out of `piped` (§4.5). |
| Code Quality tiers (breakdown) | From GitLab's docs: the MR's report on every tier, the pipeline tab on Premium, the diff markers on Ultimate; confirmed by §10 item 1 (Spec 036 §15 updated). |
| New diagnostics | None. |

## 15. Risks

- **A long description loses its tail.** A claim (Q28) after 2 700 characters is missed; the finding's level never depends on a claim. Open point: read the full text with the job token (`GET /projects/:id/merge_requests/:iid`, allowed for it) when the flag says it was cut. One call, only then; it would make the job token an API credential, which §6 keeps it from today.
- **Fast-forward merge trains** keep Spec 011 §16's risk (earlier cars' changes in a car's diff): §10 item 6, which could have found a base that excludes them, is dropped.
- **Self-managed GitLab is untested** (§13). Older versions may lack a variable (read as `null` with XPD020, the safe failure), a relative URL root may break Spec 026's clone URL, and Free-tier Code Quality is as GitLab documents it. Revisit when a self-managed team asks.
- **Default-branch child pipelines record no history** (§4.1): a team whose default-branch tests run only in children has no history (`check` still runs on MRs, without baselines). Open point: read such children as `Push` when the parent's source can be proven (no variable says it today).
- **Children share keys.** A child and its parent (or two children) with a job of the same name share an environment key (Spec 024 §5.2); `--env` separates them. MR children only read baselines, so nothing is written under the shared key by this spec.
- **The comment token in parent-run fork pipelines.** `XPING_GITLAB_TOKEN` is unprotected (MR pipelines run on unprotected refs), so a fork author whose pipeline a member runs in the parent can declare `xping-comment` in their configuration and read it. GitLab warns the member before it runs. It also runs one there itself when the MR's author can push to the target (§16, check 8), who can read the variable anyway. Spec 043 §17 says so.
- **Dash-only jobs and runners set to `pwsh` can mask a test failure with a pipe** unseen by XP010 (§4.5). Windows PowerShell on gitlab.com's Windows runners doesn't: the job fails (§16, check 7).
- **Recorded env goes stale.** A renamed variable reads as `null` with XPD020, the safe failure; re-recording is a few pipeline runs.
- **The trial ends** after 30 days. Recordings and the paid-tier checks fit in it; a re-recording after that needs a new trial or a Premium month.
- **Fixtures in a public repo.** Names, emails, user ids and runner tokens are scrubbed, the job token and its copies never reach the file, `scrub.sh --check` and `TheFixturesAreScrubbed` guard it, and the group is deleted.

## 16. Results

Run on 2026-12-28 and 2026-12-29 on gitlab.com's shared runners (Linux small, and `saas-windows-medium-amd64` for check 7) in the trial group (§3.1), with an `xping` built for `linux-x64` at phase 3's head (2.0.0-alpha.2) and put on `PATH`. Jobs clone the binary from a branch of the private project with the job token, through its allowlist; it was published nowhere else. Pipelines are named by ID: the group's and projects' names stay out of this repo (§3.2). The pipeline and its content are in `samples/providers/gitlab/recorder/real-runs/`. "The public project" and "the private project" are §3.1's two; their forks belong to the contributor.

| # | Result | Pipeline |
|---|---|---|
| 1 | Pass. Every MR pipeline and MR child pipeline has the report: 5 findings (2 critical, 1 minor, 2 info). On the trial (Ultimate) the MR's report, the pipeline's Code Quality tab and the markers in the diff all show. `record` on `main` uploaded `[]` as the base, and the MR's comparison then listed 5 new, 0 resolved. A fork MR's pipeline in the fork: the target MR shows the fork pipeline's 5 findings as new, from both forks. | 3256174758 (base), 3256177702; forks 3261219717, 3261221661 |
| 2 | Pass. The log has `section_start:…:xping_report[collapsed=true]`; the section starts collapsed and opens on click. | 3256095569 |
| 3 | Pass. The note's author is the project access token's bot user (`POST …/notes` 201). A re-run lists with `sort=desc` and finds it; the MR keeps one Xping note. **Failed, fixed:** GitLab stores a note without its trailing newline, so Spec 035's same-body check never matched and an unchanged re-run `PUT` the note again (200). After 5c6af3a (Spec 035 §9.1 ignores trailing newlines) the re-run makes no write. With a `read_api` token, the reads answer 200 and the `POST` 403, and XPD050 says the token "needs the `api` scope and the Reporter role or higher". The job token's `POST` answers 401 `{"message":"401 Unauthorized"}` (phase 1's `job-token-note`, from a real job; Spec 010 T9). | 3256594221, 3256597639 (the `PUT`); 3261270425, 3261273928 (fixed, MR !6); 3256081706 (`read_api`) |
| 4 | Pass. The test file's assertion holds `@user !1 #1 ~label %m $12 &12 https://…`, with the contributor as the user. In the note it sits in a code span; in the Code Quality description each sigil is behind U+2060. GitLab's `POST /markdown` (GFM, the project's context) renders the note and the description with no reference and no link but Xping's own; the same text without U+2060 renders a user and an MR reference and the URL as links. The contributor got no to-do and no mention; their one email was an ordinary new-note notification ("because of your account"), not a mention. | 3256594221, 3256597639 |
| 5 | Pass. With `GIT_DEPTH` 1 and 20, `FF_GIT_URLS_WITHOUT_TOKENS` off and on: merged results (MR !5) deepened 1 → 9 commits and unshallowed; detached (MR !6, forced by a conflict) 1 → 8; merge train (MR !5 on a fast-forward train) 1 → 10. Every job found the merge base and blocked with the 5 findings. `origin` carries the job token in its URL with the flag off and on; with it on the runner also sets a credential helper for its internal gateway host. The train merged !5 as a one-parent commit (check 6's part, below). | 3256081706, 3256092880, 3261255520 |
| 7 | Pass, with one change. `dotnet test tee-check \| tee …` with a failing test failed the job, and the next line didn't run, under bash (`sdk:10.0`, `pipefail` on) and under BusyBox sh (`sdk:10.0-alpine`, no bash, `pipefail` on). The gitlab.com Windows runner runs scripts in **Windows PowerShell 5.1** (Desktop), not `pwsh`; there `dotnet test … \| Tee-Object …` also failed the job (exit status 1) before the next line. So the runner's `$?` check sees a native command's failure before `\|`. `pwsh` 7 is a runner setting gitlab.com's Windows runners don't use, so it stays unchecked (§4.5). | 3261228315 |
| 8 | Pass. In the fork (MRs opened by the contributor): no note (`ForkPullRequest`, no API token), Code Quality as in check 1, history read anonymously from the public project (`available`) and refused from the private one (XPD042: "could not read Username"). Run in the parent (MRs opened by a parent member, which GitLab runs there itself): no note though the public project's run had the API token, Code Quality as in check 1, history read with the job token from both, the private project included (`available`). `origin` is the fork in the fork and the target in the parent. **Failed, fixed:** before 144e2ef every MR job's history read was `unreadable` (XPD042, `cat-file` 128 on a promised blob): the `sdk:10.0` image's git 2.43.0 dies where newer git answers `missing`. Spec 026 §5.3 now lists missing blobs with `rev-list --missing=print`. | forks 3261219717, 3261221661; parent 3256604626, 3256604669; 3256177702 (failed), 3256223642 |
| 9 | Pass. In an MR's child pipeline (`parent_pipeline`) the MR variables are set, and `check` finds the MR and blocks. A child job needs a rule matching `$CI_PIPELINE_SOURCE == "parent_pipeline"`, or GitLab refuses the child as empty. With `check` only in the child (MR !9: the parent has just the trigger job), the MR shows the child's report: the parent pipeline's summary counts it, and the MR's comparison lists 5 new. `docs/reference/ci.md` needs no warning. | 3256099119, 3256096601; 3261228844, 3261228883 |
| 10 | Settled from the §3 recordings in phase 1 (§3.3, Spec 024 §4.2, §5.2, Spec 008 §4). | phase 1 |
| 11 | Pass. `check` on an MR without an API token made no call; the `provider` stage took 100–118 ms. With the API token the four calls (project, user, notes list, note) all fall in `posting` (1.2 s), and `provider` stays at 109 ms. `record` on `main` made none, the stage at 101 ms. Spec 038 keeps no target. | 3256095569, 3256594221, 3256174758 |

Checks 6 and 12 were dropped (§10, §13).


Check 6's surviving part, from phase 1's recordings (2026-12-27): on a fast-forward merge train with one car (`merge-train-ff`), `CI_COMMIT_SHA` is the MR's head rebased onto the target, with **one parent**, the target tip, which is `CI_MERGE_REQUEST_TARGET_BRANCH_SHA`. `CI_MERGE_REQUEST_SOURCE_BRANCH_SHA` is the head before the rebase, and `CI_MERGE_REQUEST_DIFF_BASE_SHA` stays the old fork point, so a diff from it also holds what the target gained since (here MR !2's merge): Spec 011 §16's risk applies to the first car too, not only to later ones. Rule 2 of Spec 011 §4.2 never applies (one parent). On the merge-commit train (`merge-train`) both SHAs are set as on a merged results pipeline.

## 17. Conflicts found while writing this spec

- **Spec 008 §3.2** read `parent_pipeline` as `Other`, so MR child pipelines had no PR. Children with MR variables now read as their MR (§4.1); Spec 008 updated.
- **Spec 008 §4 and Spec 026 §4.1** gave fork MR pipelines run in the parent no read credential, though they have the parent's job token. Changed (§6); both updated.
- **Spec 011 §16** proposed `CI_MERGE_REQUEST_TARGET_BRANCH_SHA` for fast-forward trains; GitLab's docs now point to `CI_MERGE_REQUEST_PIPELINE_BASE_SHA` for MR changes, which nothing reads, since checking it needs a self-managed EE instance (§4.6, §10 item 6). Spec 011 §16 updated.
- **Self-managed GitLab dropped (2026-12-17).** The spec set up a self-managed CE instance (and EE for check 6) for the Free tier, the oldest version, runner type and a relative URL root. At this stage that costs more than it tells: the `self-managed` fixture and checks 6 and 12 are dropped, check 1 and 2 run on gitlab.com only, `Runner.Type` is `—` on GitLab (§3.3), and the gap is a risk (§15). Specs 011 §16, 036 §15 and 054 (§9, §10 check 1) updated.
- **Spec 086 §5.5** said GitLab's "shell executor runs with `pipefail`". It is every executor, and only where the shell supports it; PowerShell has none. Wording and a risk added to Spec 086 (§4.5).
- **Spec 024 §4.2** waited for a variable with the job's requested tags. GitLab has none (§4.4); updated.
- **Spec 036 §15** left Code Quality tiers to this spec. Filled from GitLab's docs (§14); updated.
- **Spec 043 §17** named only same-project MR authors as able to reach the comment token. Fork pipelines run in the parent added (§15).
- **Front matter** listed Spec 043, whose stage 4 needs this spec: a cycle. Phase 3's real runs (§10) need no built `init`; removed.
- **Spec 035 §9.3** gave `User-Agent` to GitHub and Azure DevOps only. GitLab added (§7).
- **Spec 008 §4** never listed a missing PR text in XPD020; §4.2 makes a missing GitLab MR title one (every MR has a title). Spec 008 §4 updated.
- **Spec 010 §11.2** said a fork MR's pipeline runs in the parent "when its author is a parent member". The recording ran it in the parent for an author who isn't one, started by the maintainer (`mr-fork-parent`, 2026-12-27); Spec 010 §11.2 updated.
- **§3.1's `retry`** needed no forced failure: GitLab retries a passed job. **§8** assumed both project access tokens at once; a trial allows one, so they were used in turn (§8).
- **Spec 026 §5.3** asked `cat-file` about blobs a partial clone only promises. The `sdk:10.0` image's git 2.43.0 dies on that (128) with `GIT_NO_LAZY_FETCH`, so every MR job's history was `unreadable` (§16, check 8). Spec 026 now finds missing blobs with `rev-list --missing=print`; changed in phase 3 with a test that fails on the old code.
- **Spec 035 §9.1** skipped an update only on an exact body match. GitLab trims a note's trailing newline, so every unchanged re-run wrote again (§16, check 3). Trailing newlines are now ignored; changed in phase 3 with a test that fails on the old code.
- **§4.3 and Spec 010 §11.2** said a fork MR runs in the parent when a member starts it. GitLab also runs it there itself when the MR's author can push to the target (§16, check 8); §4.3 updated.
- **§4.5** left open whether PowerShell's `$?` sees a failure before `|`. It does on gitlab.com's Windows runners, which run Windows PowerShell 5.1, not `pwsh` (§16, check 7); §4.5 and Spec 086 §15 updated.
- **The breakdown** listed "MR notes (exists)" and "token: job token vs project access token" as in scope and depended on 008 and 010 only. Spec 035 owns the client, Spec 026 the read credential; this spec records the client's responses and settles the token roles (§6). Scope line and dependencies updated.

## 18. Implementation phases

Built on `feat/spec-049-gitlab-adapter` off `main`, one branch per phase (`phase/spec-049-gitlab-adapter/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Fixtures | `1-fixtures` | §3: recorder, scrubber, recorded env, `expected.json`, the loader change; §4 and §9's reader and secrets changes; the † cells of Spec 008 §4 and Spec 024 §4.2, §5.2 settled; §8's API recordings made in the same runs. | §3.4, `Context`, `Secrets`. | — (Spec 008 phase 2 [the reader], Spec 024 [`EnvironmentCapture`]) |
| 2. Client | `2-client` | §7, §11, §13 except the fixtures. | `Api`. | 1 (Spec 035 phase 2 [the reshaped `GitLabApi`, `ApiUrl` join]) |
| 3. Real runs | `3-real-runs` | §10 and §16; updates to Specs 010 (T9), 011, 024, 026, 035, 036, 038, 086 with the results. Doc and fixture changes only, unless a check fails: check 8's history read did, fixed in Spec 026, and check 3's re-run write, fixed in Spec 035 (§16). | — | 2 (Specs 011, 026, 035, 036, 038, 040 built) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, every GitLab field in Spec 008 §4 is filled by a recorded fixture or has a hand-written one saying why, no † is left on a GitLab cell, and §16 has a result for every check in §10.
