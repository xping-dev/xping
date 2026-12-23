---
spec: "048"
status: done
depends_on: ["008", "011", "024", "026", "035", "036", "047"]
---

# Spec 048: Azure DevOps Provider Adapter

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-048-azure-devops-provider-adapter) (Q7, Q8, Q28). This file says exactly what to build.
> Contract: `AzureDevOpsProviderApi` (internal) behind Spec 008's `IProviderApi`, returned by `AzureDevOpsAdapter.CreateApi`. Recorded fixtures in `samples/providers/azure-devops/`. Projects: `Xping.Providers.AzureDevOps` and its tests; two fields and a capability rule in `Xping.Providers.Abstractions` (§9).
> No new diagnostic, exit code, option, config key or package. Lookup failures are Spec 008's XPD021. No public schema.

## 1. Summary

Spec 008 built the Azure Pipelines reader (env only) and left two things to this spec: proving the reader against what Azure Pipelines really sets, and the lookups it can't do from env. On Azure DevOps that is more than on GitHub: there is no event file, so the default branch and the PR text exist only in the API. Other specs own the rest of the adapter: the PR thread client (Spec 035), the summary upload (Spec 036), the history remote and its credentials (Spec 026). This spec:

- records env from real runs of every build reason Xping handles, scrubs it, and makes it the reader's fixtures (§3), settling the † fields of Spec 008 §4 and Spec 024 §4.2, §5.3;
- implements `IProviderApi` for Azure DevOps with `System.AccessToken`: job start (timeline), run start when the variable is missing (build), default branch (repository), PR title and description (pull request) (§4–§6);
- records real API responses for the lookups and for Spec 035's thread client (§8);
- runs the checks other specs left for a real Azure Pipelines run (§10) and writes the results into those specs.

It mirrors Spec 047 wherever Azure DevOps allows. Rules of thumb as there: **only runner-set values enter a URL**, shape-checked; **a lookup that can't be sure returns nothing**; **only `ApiUrl` is called, and redirects aren't followed**.

## 2. Conventions

As Spec 008 §2. `ApiUrl` is `SYSTEM_COLLECTIONURI` (`https://dev.azure.com/<org>/`, `https://<org>.visualstudio.com/`, or `https://<host>/<virtual dir>/<collection>/` on Server), joined as Spec 035 §10 does: trailing `/` trimmed, one added. Paths below are relative to it. `{project}` and `{repo}` are the second and third segments of `ProviderContext.Repository` (`org/project/repo`), each escaped with `Uri.EscapeDataString`; a `Repository` without exactly three segments makes the default-branch and PR-text lookups fail with XPD021 ("repository name has an unexpected shape") and no call. §4's build calls don't use it. Without `ApiUrl`, every lookup fails the same way with no call. Every request carries `api-version=7.1`, as Spec 035's client does.

Values that enter a URL: project and repository names (set by the organization's admins, not by a PR author), `RunId` (digits), `PullRequest.Number` (a positive integer). Nothing a PR author writes: Azure DevOps has no event payload, and branch names, title and description are never sent.

## 3. Recorded fixtures

### 3.1 What is recorded

Recorded on Azure DevOps Services in throwaway projects of the maintainer's test organization (one project with an Azure Repos repo and a fork of it in the same project, plus a second project for `cross-project`; their real names differ from §3.2's placeholders, so `scrub.sh --check` can look for them), with a throwaway "contributor" account. A new organization has one free Microsoft-hosted parallel job right away, within limits (1 800 minutes a month); no grant request is needed. **The two projects, the agent pool, and the GitHub repo and service connection of `github-repo-pr` are deleted after phase 3's real runs (§10)**, which need the same setup; until then the fixtures stay on the phase branches. The organization itself stays, since it holds other work: its name is scrubbed like the others. So kept ids and SHAs point nowhere once anything is public (§3.2).

| Fixture | Trigger | Checks |
|---|---|---|
| `pr` | PR from a branch, run by the build validation policy on `main` | `BUILD_REASON=PullRequest`, PR id, merge `CommitSha`, `SYSTEM_PULLREQUEST_SOURCECOMMITID` as head SHA, `DiffBase.Ref`, `IsFork: false`, `JobId` |
| `pr-fork` | PR from the contributor's fork into `main` | `SYSTEM_PULLREQUEST_ISFORK=True`; whether a mapped `System.AccessToken` is set (§10, item 6) |
| `ci-default` | `IndividualCI` push to `main` | `Push`, `Branch: main`, `SYSTEM_PIPELINESTARTTIME` present and its format |
| `ci-batched` | `BatchedCI` (`trigger: batch: true`, two quick pushes) | `Push` |
| `ci-branch` | push to another branch | `IsDefaultBranchRun` unknown until §5.1, then `false` |
| `tag` | push of a tag | `Other`, `Branch: null` |
| `schedule` | a `schedules` cron on `main` | `Scheduled` |
| `manual` | queued by hand | `Manual` |
| `cross-project` | a pipeline in the second project building the first project's repo | `Repository` names the repo's project, `RunProject` the pipeline's (§9) |
| `resource` | a pipeline-completion trigger (`resources.pipelines`) | `BUILD_REASON=ResourceTrigger` → `Other` |
| `no-stages` | `ci-default`'s pipeline without `stages:` | `SYSTEM_STAGENAME=__default`, left out of `Job.Name` (Spec 024 §5.3) |
| `matrix` | a job with `strategy: matrix` of two legs | `SYSTEM_JOBNAME` is the leg; `SYSTEM_PHASENAME` the job (Spec 024 §5.3) |
| `parallel` | a job with `strategy: parallel: 2` | `SYSTEM_JOBPOSITIONINPHASE`, `SYSTEM_TOTALJOBSINPHASE` (undocumented) and the slice's `SYSTEM_JOBNAME`; the slice is dropped from the key |
| `retry` | `ci-default` with its job retried after a forced failure | `SYSTEM_JOBATTEMPT=2`; whether `SYSTEM_JOBID` changes from attempt 1 (§10, item 3) |
| `windows`, `macos` | `ci-default` on `windows-latest` and `macOS-15` | `AGENT_OS`, `AGENT_OSARCHITECTURE` (the docs list `X86`, `X64`, `ARM`), `ImageOS`. `macOS-15` is an `X64` agent. `self-hosted` ran on Linux Arm64, which reports `ARM64`. What an Arm64 Mac reports is not recorded: Azure Pipelines offers those agents only in a pool billed by the minute |
| `self-hosted` | `ci-default` on a self-hosted agent in pool `fixture-pool` (a container agent on the maintainer's machine, removed once this is recorded) | candidates for `Runner.Pool` and `Runner.Type` (§3.3) |
| `github-repo-pr` | a pipeline in the organization building a throwaway GitHub repo through a GitHub service connection, PR trigger | `BUILD_REPOSITORY_PROVIDER=GitHub` (the same rule covers `GitHubEnterprise`, hand-written) → `RepositoryOnProvider: false`; PR number from `SYSTEM_PULLREQUEST_PULLREQUESTNUMBER` (§9) |

Each fixture is two files in `samples/providers/azure-devops/<fixture>/`: `env` (`KEY=value` lines, Spec 008 §12.2's format) and `expected.json`, the `ProviderContext` the reader must produce, written as Spec 047 §3.1 says (camelCase, absent for `null`, `Tokens` as presence only, no `Capabilities`). Matrix and parallel fixtures hold one folder per leg (`matrix-leg1`, …). These replace Spec 008's hand-written Azure DevOps fixtures. Hand-written ones stay only for what a real run can't produce: the visualstudio.com and Server collection URIs (Spec 008 §13's `TheOrgComesFromEveryCollectionUriShape`), a malformed SHA, PR id or job id.

### 3.2 The recorder and the scrubber

`samples/providers/azure-devops/recorder/record-*.yml`, copied to `/recorder` in the test repo, with one pipeline created for each file (Azure DevOps creates none from a file). A comment in each says which fixtures it records: `record-context` (branches, tags, pull requests, by hand), `record-schedule`, `record-jobs` (matrix, parallel, retry, Windows, macOS), `record-batched`, `record-no-stages`, `record-resource`, `record-self-hosted`. Each job runs the steps of `record-steps.yml`:

```sh
env | grep -E '^(SYSTEM_|BUILD_|AGENT_|PIPELINE_|RESOURCES_|TF_BUILD=|ImageOS=|ImageVersion=)' | grep -vE '^SYSTEM_ACCESSTOKEN=' | sort > env
```

The step is a `bash:` task (Git Bash on Windows agents), so one script runs on every image. Then `PublishPipelineArtifact` named `context-$(Build.Reason)-$(System.StageName)-$(System.PhaseName)-$(System.JobName)-$(System.JobAttempt)`: every job and attempt publishes under its own name, which Azure Pipelines requires (a plain job's `System.JobName` is `__default`, and an artifact name can't be reused in one run). `record-api.yml` names its artifacts the same way. `System.AccessToken` is mapped into no step of that pipeline, so it can't be in `env`; the `grep -v` is a second guard. Secret pipeline variables never reach env unless mapped.

A maintainer downloads the artifacts and runs `samples/providers/azure-devops/recorder/scrub.sh <dir> <names-file>` (`jq` only), shared in shape with Spec 047's:

- names, each to its own placeholder: organization → `xping-fixtures`, project → `ContextFixtures`, second project → `OpsFixtures`, repository → `context-fixtures`, fork → `context-fixtures-fork`, the GitHub owner and repo of `github-repo-pr` → `fixtures-owner` and `context-fixtures-gh`, maintainer → `maintainer`, contributor → `contributor` (all of them in the `--check` names file), in every value (URLs included, any case, also inside longer words);
- every email → `<login>@example.com` (`BUILD_REQUESTEDFOREMAIL`, `uniqueName` in responses); display names (every variable whose name contains `REQUESTEDFOR`, `QUEUEDBY` or `AUTHOR`, `RESOURCES_PIPELINE_*` included, and `displayName` in responses) → the login; `imageUrl` and avatar links → empty strings;
- **every GUID** → `00000000-0000-0000-0000-<n, 12 digits>` in order of first appearance, keyed on the lowercased GUID (Azure DevOps writes some upper case), **with one map across all env and response files of a run of the scrubber**, so `SYSTEM_JOBID` still equals its timeline record's `id` (§8). Identity ids outlive the projects; one rule for all GUIDs is simpler than sorting them. Identity descriptors (`aad.…`, `msa.…`, `vssgp.…`, `svc.…`) → `D_<n>` likewise. Placeholders already there are kept and the count goes on after them; the empty GUID stays;
- the self-hosted agent: `AGENT_MACHINENAME`, `AGENT_NAME` → `agent-1`, its home directory and paths under it → `/agent`. Microsoft-hosted agent names (`Azure Pipelines 3`) and paths are kept.

Build ids, PR ids and SHAs are kept: they belong to the deleted projects and the deleted GitHub repo (GitHub commit search no longer finds them). `scrub.sh --check <dir> <names-file>` is Spec 047 §3.2's check against names the maintainer keeps outside the repo.

### 3.3 Pool and runner type

**Result:** `Runner.Type` reads `AGENT_ISSELFHOSTED`, which the agent sets to `0` on a Microsoft-hosted agent and `1` on a self-hosted one. `Runner.Pool` stays `—`: no variable held the pool's name. `AGENT_CLOUDID` also differs (empty when self-hosted), but says less directly what is asked.

How it was decided: no documented variable gives the agent pool or whether the agent is Microsoft-hosted. Phase 1 compares `ci-default` and `self-hosted`: a variable whose value is the pool name (`fixture-pool`) becomes `Runner.Pool`'s source; a variable that differs between the two only by kind of agent (candidates seen in agent sources: `AGENT_ISSELFHOSTED`, `AGENT_CLOUDID`) becomes `Runner.Type`'s. A candidate is taken only when it is set by the agent on both kinds and isn't a name a team chose for the agent. If none qualifies, the field is `—` on Azure DevOps for good, and Spec 008 §4 and Spec 024 §4.2 drop the †. Never the API (Spec 024 §4.2).

### 3.4 Tests

- `EveryRecordedFixtureReadsAsExpected` (theory over the folders): `ReadContext` on the fixture's `env` gives `expected.json` byte for byte, and no XPD020.
- `TheFixturesAreScrubbed`: no email outside `@example.com`; every GUID is a placeholder; names are only the placeholders; no `SYSTEM_ACCESSTOKEN` key; no base64 JSON (`eyJ…`): neither a JWT nor the context in a sign-in redirect.

Spec 008 §13's Azure DevOps reader tests stay; those whose case is now recorded read the recorded fixture.

## 4. Run and job start times (`GetRunTimesAsync`)

Spec 008 §4 reads `RunStartedAt` from `SYSTEM_PIPELINESTARTTIME` †, a variable the agent sets but Microsoft doesn't document. **Despite its name it is not the run's start:** recorded, each job of a run has its own value, 2 to 15 seconds before that job's `startTime` in the timeline. It is kept as `RunStartedAt` all the same: history sorts by the job start and uses the run start only when that is unknown (Spec 006 §5.1), and there a value close to the job's start sorts a retry after the attempt it repeats. The exact job start is in no variable. Needs `RunId` (else XPD021 "run id unknown", no call). Permission: "View builds" on the pipeline, which the build service has by default.

### 4.1 Calls

Builds belong to the pipeline's project, which may not be the repo's (§9), so these two calls use `{runProject}` (`ProviderContext.RunProject`, escaped), not `{project}`; without it, XPD021 "pipeline project unknown" and no call. They need no `Repository`, only `ApiUrl` (else "API URL unknown") and the run id (else "run id unknown").

1. Only when `context.RunStartedAt` is `null`: `GET {runProject}/_apis/build/builds/{runId}` → `startTime` = `RunStartedAt`. A retry resets the build's `startTime` to the retry's (recorded; `queueTime` stays). Azure DevOps has no run attempt (Spec 008 §3.1).
2. Always: `GET {runProject}/_apis/build/builds/{runId}/timeline` → `records[]`.

The job is the record with `type: "Job"` and `id` equal to `ProviderContext.JobId` (`SYSTEM_JOBID`, "a unique identifier for a single attempt of a single job", §9; recorded, it is unique only within a run: the same job has the same id in every run, so it is looked up in this run's timeline only), compared ignoring case. It is taken only when its `attempt` (a JSON integer) equals `JobAttempt` parsed as a positive integer (invariant culture; a `JobAttempt` that doesn't parse leaves `JobStartedAt` `null` with "job attempt unknown"); another attempt's record would give a retried job the first attempt's start. Its `startTime` is `JobStartedAt`. No runner-name match is needed: unlike GitHub, the job id identifies the record, so a matrix or a reused agent name can't confuse it.

### 4.2 Outcomes

| Case | `RunStartedAt` | `JobStartedAt` | XPD021 |
|---|---|---|---|
| Both found (or the run start from env) | set | set | — |
| Call 1 fails | `null` | (call 2 still runs) | the status, "View builds" for 401/403/404: without that permission Azure DevOps answers `404`, "The requested build … could not be found" (recorded) |
| Call 2 fails | (env or call 1) | `null` | as above |
| `JobId` unknown | (env or call 1) | `null`, no call 2 | "job id unknown" |
| No record with this id and `type: "Job"` | as found | `null` | "job not found in the timeline" |
| Two records with this id | as found | `null` | "several timeline records have this job id" |
| The record's `attempt` ≠ `JobAttempt` | as found | `null` | "the timeline record is another attempt" |
| The record has no `startTime` | as found | `null` | "unexpected response" |

One XPD021 per field left `null` (Spec 047 §4.2, Spec 008 §6). Timestamps are parsed as Spec 047 §4.2 says; Azure DevOps writes up to seven fraction digits, which `DateTimeOffset.Parse` with `RoundtripKind` reads.

## 5. Default branch and PR text

### 5.1 `GetDefaultBranchAsync`

`GET {project}/_apis/git/repositories/{repo}` → `defaultBranch` (`refs/heads/main`), `refs/heads/` stripped, validated as Spec 047 §5.1 does. A repository without commits has no `defaultBranch`: `NotFound`, XPD021 "the repository has no default branch". Permission: "Read" on the repository, which the build service has by default. The call is the one Spec 035's `ResolveRepositoryAsync` makes; the two don't share a response (the comment runs later, in `posting`), so a PR `check` makes it twice. Accepted: one call, and sharing would tie the lookups to the comment client.

`check` asks for the default branch on every run (Spec 038 §4.2) and `record` on every run (Spec 040), so on Azure DevOps both always make this call.

### 5.2 `GetPullRequestTextAsync`

`GET {project}/_apis/git/repositories/{repo}/pullrequests/{number}` → `title`, `description`, cut as Spec 008 §3.1. A PR without a description has no `description` property: `Description: null` with the title set, which Spec 008 §6 counts as filled. Needs `PullRequest.Number`. Permission: "Read" on the repository.

Azure DevOps caps titles at 400 and descriptions at 4 000 characters, below Spec 008's cuts, so nothing is cut in practice.

The reader never has a title on Azure DevOps (no variable holds it, Spec 008 §4), so every PR `check` with a token makes this call.

### 5.3 Fork PRs

A fork PR build in Azure Repos runs in the base project. Its `System.AccessToken` is set when mapped, and both lookups succeed with it (check 6, §16). The lookups only read, so they run as on any PR; `Comment` stays unavailable (`ForkPullRequest`, Q8), and the summary carries the report (Spec 036). If the token is withheld on fork builds, `Tokens.Api` is absent and the lookups give no diagnostic, as Spec 008 §5's `NoToken` says; Spec 038's note names the missing token.

## 6. `GetPullRequestOfRunAsync`

`NotSupported`, no call, no diagnostic. Azure DevOps has no `workflow_run` relay (Q8): fork PRs get the summary only.

## 7. Requests

`AzureDevOpsProviderApi(ProviderContext context, VcsCredential? token, HttpClient http, TimeProvider time)`, internal, built by `AzureDevOpsAdapter.CreateApi` from `ProviderSecrets.Api` (`SYSTEM_ACCESSTOKEN`). `IsSupported` is `true`. `CreateApi` returns `NoProviderApi` when `context.RepositoryOnProvider` is `false` (a GitHub or Bitbucket repo, §9): the Azure DevOps API knows nothing about it, and calling the repo's own host is not this provider's API (AGENTS.md). Without a token every lookup returns `NoToken` without a call.

Spec 047 §7 holds, with these differences:

- Every request goes through `AzureDevOpsApi.Request`, shared with Spec 035's thread client: `Accept: application/json`, `User-Agent: xping/<informational version>` (not required by Azure DevOps; the same value as GitHub's, so an admin can tell Xping's calls apart in the audit log), and the credential in the form Spec 026 §4.2 picks: **`Bearer`** when the value has JWT form (`System.AccessToken`, an Entra token), else `Basic` with an empty user (a PAT a team mapped instead). Today's helper always sends `Basic`; the build token works that way too, but `Bearer` is the form Microsoft documents for it and the form git gets (Spec 026), so one rule covers both.
- **The sign-in page.** Azure DevOps answers a missing or wrong token with a `302` to its sign-in page (recorded), or with `203` and that page's HTML. Both are failures: a `203` or a `text/html` body is "the token was refused", a `3xx` is "unexpected redirect" (redirects aren't followed, Spec 047 §7). Both name the permission as 401/403 do. Spec 035's client already reads `203` this way.
- **Retries**: one on 429 or 5xx, after `Retry-After`, else 1 s; over 10 s is not waited ("rate limited"). Azure DevOps has no rate-limit 403. Its `X-RateLimit-Remaining: 0` on a successful call is ignored here: the call went through.
- **30 s for all lookups of one `AzureDevOpsProviderApi`**, as Spec 047 §7: at most four calls (eight requests with retries), each request with the 10 s timeout; whatever the deadline cuts off is a "lookup time limit" gap. The same limit as GitHub keeps one rule for both.
- A response over 8 MiB is not parsed (XPD021 "response too large"). A timeline of a large pipeline (hundreds of jobs and tasks) is well under it.
- The verbose log line is Spec 047 §7's: method, path without query, status, milliseconds.
- XPD021 permission texts: "it needs the build service's "View builds" permission" (§4) and "… the build service's repository "Read" permission" (§5), on 401, 403, a `3xx`, the sign-in page and 404: every address is made of ids and names the agent sets, so a 404 means the token may not see the thing (recorded for builds, §4.2). Never the token, never a response body; through `MessageScrubber`.

## 8. Recorded API responses

`samples/providers/azure-devops/api/<name>.json`, Spec 047 §8's format, recorded with `curl -sS -D` by `record-api.yml` in the test project and scrubbed by `scrub.sh` in the same run as the env fixtures (one GUID map, §3.2). `System.AccessToken` is mapped into the `curl` steps only, and only headers and bodies are saved. The timeline job also saves its own `SYSTEM_JOBID` and `SYSTEM_JOBATTEMPT` to `api/timeline.job.env`, so the test knows which record is "this job". A fake `HttpMessageHandler` in `Xping.Providers.AzureDevOps.Tests` serves them by method and path and fails the test on any request it has no file for.

| Name | Used by |
|---|---|
| `build`, `timeline` (recorded while its job runs), `timeline-retry` (attempt 2 of a retried job) | §4 |
| `timeline-forbidden` (a `404`: the build service denied "View builds" by the maintainer on another pipeline, whose build is read, because a job without it can't publish its own artifact) | §4, §7 |
| `repository`, `repository-empty` (a repository with no commits; its response has no `defaultBranch`. Recorded with the maintainer's token: Azure Pipelines refuses a pipeline that declares such a repository, and a job's token reads no undeclared one) | §5.1 |
| `pull-request`, `pull-request-no-description` | §5.2 |
| `sign-in-redirect` (`curl` with no token: `302` to the sign-in page; a wrong token gets the same), `unauthenticated` (the `203` sign-in page; hand-written and marked so, because `curl` never got one) | §7 |
| `connection-data`, `threads` (a PR with Xping's thread and another), `thread-created`, `comment-updated`, `threads-forbidden` (the build service denied "Contribute to pull requests") | Spec 035 §15's Azure DevOps client tests, replacing hand-written responses |
| `rate-limited` (429 with `Retry-After`) | §7. Hand-written from Microsoft's documented headers and marked so |

Response headers are kept except `set-cookie`, `activityid`, `x-tfs-session`, `x-tfs-processid`, `x-vss-e2eid`, `x-vss-senderdeploymentid`, `x-msedge-ref`, `request-context` and **`x-vss-userdata`** (it holds the caller's id and name).

## 9. Context changes (Spec 008)

The recordings and this spec's lookups need these changes Spec 008's reader doesn't give:

| Change | Why |
|---|---|
| `ProviderContext.JobId` (`string?`): `SYSTEM_JOBID` on Azure DevOps, a GUID (any other shape reads as `null` with XPD020); `null` on GitHub and GitLab | §4.1 finds the job by it. Not stamped into the session or history: it names one attempt, and the key and paths already use `JobAttempt`. |
| `ProviderContext.RepositoryOnProvider` (`bool`): `false` only on Azure DevOps when `BUILD_REPOSITORY_PROVIDER` is set and isn't `TfsGit` (ignoring case). Missing or blank: `true` with XPD020 naming the variable, so a container that passes only some variables (Spec 008 §8) keeps its lookups and says what is missing | Spec 008 §4's note gave such builds `UnsupportedRepository` and Spec 026 §3.1 no history remote, but the context had nothing to derive them from. When it is `false`, `ApiLookups` and `HistoryWrite` are `UnsupportedRepository` before every other reason and `Comment` right after `NotAPullRequest`; `HistoryRemote` reads it. |
| `Repository`'s project: on Azure Repos, from `BUILD_REPOSITORY_URI` when it starts with the collection URI (same scheme and host, ignoring case; on Azure DevOps Services `dev.azure.com/<org>`, `<org>.visualstudio.com` and `<org>.visualstudio.com/DefaultCollection` are one collection) and the rest of its path is `<project>/_git/<repo>` (the project URL-decoded) or `_git/<repo>` (Azure DevOps drops the project when the repo has the project's name: the project is the repo's name); any other shape or a missing URI: `SYSTEM_TEAMPROJECT`. And `ProviderContext.RunProject` (`string?`): `SYSTEM_TEAMPROJECT`, Azure DevOps only | A YAML pipeline may build a repo of another project in its organization; `SYSTEM_TEAMPROJECT` is the pipeline's. Every lookup, the thread client and Spec 026's remote address the repo by `org/project/repo`, so the project must be the repo's. The build and timeline lookups need the pipeline's project, `RunProject` (§4.1). |
| `PullRequest.Number`: `SYSTEM_PULLREQUEST_PULLREQUESTNUMBER` when the repository is on GitHub, else `SYSTEM_PULLREQUEST_PULLREQUESTID` | On a GitHub repo `PULLREQUESTID` is GitHub's internal id, not the number users see (Microsoft's docs; today's detector already does this). `run.pullRequest.number` would otherwise hold a number no one can find. |

"On GitHub" means `BUILD_REPOSITORY_PROVIDER` is `GitHub` or `GitHubEnterprise` (ignoring case), as today's detector reads it. Spec 008 §3, §4, §5 updated in this PR. `Repository` on such a build stays `org/project/<BUILD_REPOSITORY_NAME>` (`…/owner/name` for GitHub) and is stamped into `run.repository` as is; nothing splits it into project and repo, since the lookups, comments and history remote check `RepositoryOnProvider` first. `Comment` checks `NotAPullRequest` before `UnsupportedRepository`, so a push build of such a repo gets no note (Spec 038 §5.2).

## 10. Real-run checks

Done once in the test project after Specs 026, 035, 036 and 011 are built, with a pre-release `xping` binary and Spec 058's task (or the binary on `PATH` if the task isn't built). Each result is written into the spec named, in the same PR, and summarized in §16 here.

| # | Check | Result goes to |
|---|---|---|
| 1 | `##vso[task.uploadsummary]` on stdout (`--format text`) and on stderr (`--format json`): both attach the file; the section is named "Xping"; two `check` steps in one job give two sections; `<details>`, `<summary>` and `<sub>` render | Spec 036 §15 (the fallback: drop the HTML in the Azure DevOps dialect) |
| 2 | A PR build with `fetchDepth: 1`: `check` deepens to the merge base by SHA from Azure Repos, and the merge commit's first parent is found (Spec 011 §4.2, §4.3) | Spec 011 §16 |
| 3 | The job-start lookup (§4) finds the right record on a plain job, each leg of `matrix` and `parallel`, and a retried job; `SYSTEM_PIPELINESTARTTIME` and the build's `startTime` on the retry | §4 |
| 4 | Lookup calls only (Spec 035's thread client counted apart, in `posting`): `check` on `pr` (expected 2: repository, pull request) and `record` on `ci-default` (expected 2: timeline, repository; 3 without `SYSTEM_PIPELINESTARTTIME`), and their time | Spec 038 §7.1 (`provider` stage target) |
| 5 | Spec 024 † names from the recordings: job name, matrix leg, parallel slice, `ImageOS`, `AGENT_OSARCHITECTURE` on Arm64, pool and runner type (§3.3); whether hosted agents of one run share one `AGENT_NAME` | Spec 024 §4.2, §5.3, §14 and Spec 008 §4 |
| 6 | `pr-fork`: whether a mapped `System.AccessToken` is set, whether the lookups succeed with it, and that no thread is posted | §5.3 |
| 7 | The PR thread: created closed, written by the build service, found and updated on a re-run; the 403 text with "Contribute to pull requests" denied | Spec 035 §9.2, §9.4 |
| 8 | "Protect access to repositories in YAML pipelines" and "Limit job authorization scope to current project" both on: the lookups and the thread still work with `checkout: self` | §15 |

Spec 026's history fetch and push are checked by Spec 010 and Spec 026, not here.

## 11. C# API

```csharp
// Xping.Providers.AzureDevOps
internal sealed class AzureDevOpsProviderApi(ProviderContext context, VcsCredential? token, HttpClient http, TimeProvider time) : IProviderApi;

public sealed class AzureDevOpsAdapter : ICiProviderAdapter
{
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http);   // AzureDevOpsProviderApi, or NoProviderApi off Azure Repos
}

// Xping.Providers (Abstractions)
internal sealed class LookupRequests;   // one GET with Spec 047 §7's retry, time limit, size cap and failure texts; GitHubProviderApi uses it too
```

`AzureDevOpsAdapter` takes a `TimeProvider` in its constructor, as Spec 047 §10's `GitHubAdapter` does. `ApiLookup<T>`, `LookupGap` and `RunTimes` are Spec 047 §10's; whichever of 047 and 048 is built first adds them.

## 12. Tests

`Xping.Providers.AzureDevOps.Tests/Api` (the fake handler of §8, a fake `TimeProvider`):

- Run times: `TheJobIsTheTimelineRecordWithThisJobId` / `ARetriedJobTakesItsOwnAttempt` / `AnotherAttemptsRecordIsNotTaken` / `TheRunStartFromEnvMakesNoBuildCall` / `WithoutTheVariableTheRunStartComesFromTheBuild` / `AnUnknownJobIdMakesNoTimelineCall` / `AMissingRecordLeavesTheJobStartNull` / `ACrossProjectPipelineReadsBuildsInItsOwnProject` / `TwoRecordsWithThisIdLeaveTheJobStartNull` / `ARecordWithoutAStartTimeIsUnexpected` / `AForbiddenTimelineNamesViewBuilds` / `AFailedTimelineKeepsTheRunStart` / `AnUnparseableTimestampReadsAsNull`
- Default branch and text: `TheDefaultBranchComesFromTheRepository` / `AnEmptyRepositoryHasNoDefaultBranch` / `PullRequestTextComesFromThePullRequest` / `NoDescriptionIsAnEmptyDescription`
- Requests: `ABuildTokenIsSentAsBearer` / `APatIsSentAsBasicWithAnEmptyUser` / `EveryRequestCarriesTheApiVersionAndUserAgent` / `OnlyTheCollectionUriIsCalled` (dev.azure.com, visualstudio.com, a Server URI with a virtual directory; a project and repository with spaces and non-ASCII escaped once) / `TheSignInPageIsARefusedToken` (203 and `text/html`) / `ARedirectIsAFailure` / `OneRetryOn429And5xx` / `ALongRetryAfterIsNotWaited` / `WithoutATokenNothingIsCalled` / `AnOddRepositoryNameCallsNothing` / `AnOversizedResponseIsAFailure` / `LookupsStopAtTheDeadline` / `TheCallersCancellationPropagates` / `TheTokenIsNeverInADiagnostic` / `ThePullRequestOfARunIsNotSupported`

`Xping.Providers.AzureDevOps.Tests/Context`: §3.4, and `TheJobIdIsReadAndShapeChecked` / `AGitHubRepoTakesThePullRequestNumber` (`GitHub` and `GitHubEnterprise`) / `AGitHubRepoIsNotOnTheProvider` / `AGitHubRepoGetsNoProviderApi` / `ACrossProjectRepoNamesItsOwnProject` / `EveryAddressOfTheOrganizationNamesTheProject` (hand-written: the older addresses, and another organization or host) / `ARepoNamedLikeItsProjectHasAShortUri` (hand-written: `https://dev.azure.com/org/_git/Shop`, the visualstudio.com and Server forms) / `AMissingRepositoryProviderIsXPD020AndStaysOnTheProvider`.

`Xping.Providers.Abstractions.Tests`: the "not on provider" rows of `ProviderCapabilitiesTests`' table (`ApiLookups` says `UnsupportedRepository` even without a token; `Comment` says it on a PR without a token, and `NotAPullRequest` on a push).

No test touches the network; recorded files only (AGENTS.md).

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Providers.AzureDevOps` | `AzureDevOpsProviderApi`; `AzureDevOpsAdapter.CreateApi` returns it (§7); `AzureDevOpsApi.Request`: credential form, `User-Agent` (§7); the reader: `JobId`, `RepositoryOnProvider`, PR number by repository provider (§9). |
| `Xping.Providers.Abstractions` | `ProviderContext.JobId`, `.RepositoryOnProvider`; `ProviderCapabilities.From`: `UnsupportedRepository` first (§9); `LookupRequests`, moved out of `GitHubProviderApi` (§11). |
| `samples/providers/azure-devops/` | §3's fixtures, recorder and scrubber, §8's responses; a row in `samples/README.md`. |
| `tests/Xping.Providers.AzureDevOps.Tests` | §12; `RecordedThreadTests`, the thread client on §8's responses. The fake handler (`RecordedApi`) is in `tests/Shared`, for GitHub's tests too. |

No CLI change: Spec 047 §7's no-redirect handler covers this client (whichever of 047 and 048 is built first adds it). No template change: Spec 043 §7.4 already maps `SYSTEM_ACCESSTOKEN` on `check` and `record` and checks out with `checkout: self`.

### Out of scope

- The thread client (Spec 035), summary upload (Spec 036), history remote and credentials (Spec 026), the writer credential's form (Spec 010).
- Azure DevOps Server: the URL join is unit-tested, nothing is recorded (Spec 010 §4). `api-version=7.1` needs Server 2022.1 or later; an older server answers 400 and the lookup fails with XPD021.
- Builds of GitHub, Bitbucket or other external repos beyond reading their context: no lookups, comments or history (§9).
- Classic (designer) build pipelines and classic release pipelines: not recorded. Spec 043 writes YAML pipelines only.
- The Test Results API for backfill (Spec 053). The attempt store (Spec 082) is GitHub-only for now (its O1).

## 14. Decisions

| Question | Decision |
|---|---|
| How to verify Spec 008's Azure DevOps reader | Recorded env per build reason and job shape, scrubbed, with an expected context each (§3). Hand-written only for what a real run can't produce. |
| Which job is this job | The timeline record whose `id` is `SYSTEM_JOBID` and whose `attempt` is `JobAttempt` (§4.1). Needs `ProviderContext.JobId` (§9). |
| Run start | `SYSTEM_PIPELINESTARTTIME` from env, although it is close to the job's start, not the run's (§4); the build's `startTime` only when the variable is missing (§4.1). |
| PR text and default branch | One call each, every run that asks (§5); no event file exists to save them. |
| Builds of repos outside Azure Repos | `RepositoryOnProvider: false`; `NoProviderApi`, `UnsupportedRepository` (§7, §9). The repo's own host is not this provider's API. |
| PR number of a GitHub repo built on Azure DevOps | `SYSTEM_PULLREQUEST_PULLREQUESTNUMBER` (§9). |
| Credential form on the API | `Bearer` for JWT form, `Basic` with an empty user for a PAT, as Spec 026 §4.2 (§7). |
| Redirects, size cap, retries, time limit | As Spec 047 §7: no redirects, 8 MiB, one retry on 429/5xx, 30 s per API instance (§7). |
| `User-Agent` | `xping/<version>`, as on GitHub (§7). |
| Fork PRs | Lookups run if the token is there; no thread (Q8, §5.3). |
| History push (breakdown) | Not here: Spec 026 builds `HistoryRemote`, Spec 010 picks the credential. |
| PR threads (breakdown, "exists") | Spec 035 reshapes the client; this spec records its responses (§8) and checks it on a real run (§10). |
| New diagnostics | None; XPD021 covers every lookup failure. |

## 15. Risks

- **`SYSTEM_JOBID` ≠ the timeline record id.** Microsoft documents the variable as the job attempt's id, not as the record's. Check 3 found them equal on every job shape (§16), so no fallback is built. If Microsoft changes it, the lookup finds no record and the job start is `null` with XPD021, never a wrong one.
- **`SYSTEM_PIPELINESTARTTIME` is undocumented.** It may go away or change format; then the run start comes from the build (§4.1), one more call on every `record`.
- **Every PR `check` makes two calls and every `record` two or three** (check 4: 0.3–0.75 s for the `provider` stage). Each has a 10 s timeout and all share 30 s; a slow Azure DevOps shows in the `provider` stage.
- **Repository protection settings.** "Protect access to repositories in YAML pipelines" limits the token to repos the job checks out. Spec 043's `check` and `record` check out `self`, and with it the lookups and the thread work (check 8); a team that adds `checkout: none` loses the lookups (XPD021, 401/403).
- **Fork builds.** Azure Repos gave the fork build the token (check 6). Should it ever withhold it, those PRs get no PR text: XP003's PR-description claims (Q28) see only commit messages. The finding's level doesn't depend on a claim, so nothing is blocked wrongly.
- **Recorded env goes stale.** A renamed variable reads as `null` with XPD020, the safe failure; re-recording is a few pipeline runs.
- **Fixtures in a public repo.** Names, emails, GUIDs and descriptors are scrubbed, `x-vss-userdata` dropped, `scrub.sh --check` and `TheFixturesAreScrubbed` guard it, and the projects are deleted.

## 16. Results

Run on 2026-12-18 (run 60 on 2026-12-22) on Microsoft-hosted `ubuntu-latest` agents in the test project, with an `xping` built for `linux-x64` from phase 3 and put on `PATH` (Spec 058's task isn't built). Runs are named by build ID: the organization's and project's names stay out of this repo (§3.2). The pipelines are in `samples/providers/azure-devops/recorder/real-runs/`. The project had "Limit job authorization scope to current project" and "Protect access to repositories in YAML pipelines" on for every run.

| # | Result | Run |
|---|---|---|
| 1 | Pass. `##vso[task.uploadsummary]` attaches the file from stdout (`--format text`) and from stderr (`--format json`); two `check` steps in one job give two sections, each named "Xping" from `Xping.md`. `<details>`, `<summary>` and `<sub>` render; no tag shows as text. No fallback needed. Run 54 attached only the text step's file: its JSON step wrote stdout and stderr to files, so the agent never read that command; run 60 tees both. | 54, 60 |
| 2 | **Failed, fixed.** Azure Repos refuses `git fetch --deepen` ("Server does not support --deepen") and `--shallow-exclude`, so a `fetchDepth: 1` PR build stopped with XPD024. Fetching by SHA works, and so does `--depth=<n>` by SHA. Spec 011 §4.3 now deepens with `--depth` on every provider. After the change a depth-1 checkout deepened to 21 commits, the merge base was found and the merge commit's first parent was the base. | 37 (failed), 40 |
| 3 | Pass. `SYSTEM_JOBID` is the job's timeline record id. The recorded job start equals the record's `startTime` for a plain job, both `matrix` legs, a `parallel` slice, a job without `SYSTEM_PIPELINESTARTTIME` and both attempts of a retried job. The retry's attempt 1 record is gone from the timeline its attempt 2 reads. On the retry `SYSTEM_PIPELINESTARTTIME` and the build's `startTime` both move to the retry. The second slice shares the first slice's environment key, so its run file wasn't written (`record --fan-in` is the shard layout, Spec 024). | 41, attempts 1 and 2 |
| 4 | Pass. `check` on a PR: 2 calls (repository, pull request). `record` on `main`: 2 (timeline, repository); 3 without `SYSTEM_PIPELINESTARTTIME` (build, timeline, repository). The `provider` stage took 0.34–0.75 s, each call 22–520 ms, the first one slowest. Spec 038 keeps no target. | 40, 41 |
| 5 | Settled from the §3 recordings in phase 1 (Spec 024 §4.2, §5.3, §14; Spec 008 §4). With one hosted parallel job, every hosted job of a run reports `AGENT_NAME=Azure Pipelines 1`. Arm64 isn't recorded: Microsoft-hosted Arm64 agents need a paid pool. | phase 1 |
| 6 | Pass. On `pr-fork` a mapped `System.AccessToken` is set, both lookups return 200, and no thread is posted (XPD053); the summary has the report. | 43 |
| 7 | Pass. The thread is created `closed`, written by "<project> Build Service"; a re-run finds it and updates its comment when the report changed, and writes nothing when it didn't. With "Contribute to pull requests" denied, the update gets 403 and XPD050 names that permission. | 49, 54, 57 |
| 8 | Pass. Both settings on (runs 37–57): the lookups and the thread work with `checkout: self`. | 37–57 |

## 17. Conflicts found while writing this spec

- **The breakdown** listed "PR threads (exists)" and "history push with the writer credential (Q7)". Spec 035 owns the client and Spec 026 `HistoryRemote`; the thread is a real-run check (§10). Scope line updated.
- **Spec 008 §4** read the Azure DevOps PR number from `SYSTEM_PULLREQUEST_PULLREQUESTID` for every repository; on a GitHub repo that is GitHub's internal id. Updated (§9).
- **Spec 008 §4 and §5** gave builds of external repos `UnsupportedRepository`, and **Spec 026 §3.1** gave them no history remote, from `BUILD_REPOSITORY_PROVIDER`, which the context didn't carry. `RepositoryOnProvider` added; Specs 008 and 026 updated.
- **Spec 008 §4** had the job start as API but nothing in the context to find the job by. `JobId` added; Spec 008 §3, §4 updated. Its run start had no fallback when the undocumented variable is missing: the build's `startTime` (§4.1), added to Spec 008 §4 and §6.
- **Spec 008 §4** built `Repository` from `SYSTEM_TEAMPROJECT`, the pipeline's project, so a pipeline building another project's repo addressed the wrong repo in every lookup, the thread client and Spec 026's remote. The project now comes from `BUILD_REPOSITORY_URI` (§9); Spec 008 updated.
- **Spec 035's `AzureDevOpsApi.Request`** always sent `Basic`; Spec 026 §4.2 sends `System.AccessToken` to git as `Bearer`. One rule now (§7); Spec 035 §9.3 updated with it and `User-Agent`.

## 18. Implementation phases

Built on `feat/spec-048-azure-devops-adapter` off `main`, one branch per phase (`phase/spec-048-azure-devops-adapter/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Fixtures | `1-fixtures` | §3: recorder, scrubber, recorded env, `expected.json`; §9's reader changes; the † rows of Spec 008 §4 and Spec 024 §4.2, §5.3 settled; §8's API recordings made in the same runs. | §3.4, `Context`, Abstractions. | — (Spec 008 phase 2 [the reader], Spec 024 [`EnvironmentCapture`]) |
| 2. API | `2-api` | §4–§7, §11, §13 except the fixtures. | `Api`. | 1 (Spec 008 phase 1; Spec 035 phase 2 [the reshaped `AzureDevOpsApi`, `ApiUrl` join, public `VcsCredential`]; Spec 047 phase 2's shapes and handler, or this phase adds them) |
| 3. Real runs | `3-real-runs` | §10 and §16; updates to Specs 011, 024, 035, 036, 038 with the results. Doc and fixture changes only, unless a check fails. | — | 2 (Specs 011, 026, 035, 036 built) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, every Azure DevOps field in Spec 008 §4 is filled by a recorded fixture or has a hand-written one saying why, no † is left on an Azure DevOps cell, and §16 has a result for every check in §10.
