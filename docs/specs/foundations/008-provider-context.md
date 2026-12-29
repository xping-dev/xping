---
spec: "008"
status: done
depends_on: ["001"]
---

# Spec 008: CI Provider Context Contract

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-008-ci-provider-context-contract) (Q4, Q7, Q8, Q18, Q28). This file says exactly what to build. Spec 059 (split CI detection into provider projects) is folded in as phase 2.
> Contract: `ProviderContext`, `ICiProviderAdapter` and `IProviderApi` in `Xping.Providers.Abstractions` (`IBackfillSource` is Spec 052's). The env and event-file readers in `Xping.Providers.GitHub`, `.GitLab` and `.AzureDevOps`. CLI wiring in `Xping.Cli`. No public schema: the context is in-process only. What leaves the process goes through the session `run` and `environment` blocks (Spec 001) and the check result `inputs` (Spec 007).

## 1. Summary

`check`, `record`, `capture`, `backfill`, `comment` and the reporters need to know where they run: which provider, which kind of run, which PR, which commits, which branch is the default, what tokens they have. Today that is spread over an old SDK detector that knows nine CI systems and fills a property bag. This spec replaces it with:

- one immutable `ProviderContext`, read from environment variables and, on GitHub, the event file, with no network and no git (§3, §4);
- the run kinds Xping acts on, including merge queues and GitHub's trusted `workflow_run` relay (§3.2);
- capabilities with a reason when they're off, so a missing token is a note, never an error (§5, Q8);
- a lazy, explicit API step for the few fields only the provider API knows (§6), the only outbound call Xping makes;
- how tokens are passed and kept out of logs (§7);
- adapter selection, auto-detected or forced with `--provider` (§8);
- how the context stamps the session `run` and `environment` (§9);
- what ties `IBackfillSource` (Spec 052) to the context (§10);
- the move of every provider's reader into its own project, deleting what the redesign dropped (§12, phase 2).

Rules of thumb: **unknown is `null`, never a guess** (a missing default branch means "don't write history", not "assume `main`"); **reading the context is a pure function of its inputs** (the API step is separate and opt-in per command); **a token never enters the context**.

## 2. Conventions

As Spec 004 §2: camelCase enum values where serialized, absent instead of placeholders, ordinal string compare, invariant culture. Timestamps are `DateTimeOffset` in UTC. SHAs are lowercase hex, 40 or 64 characters; any other value reads as `null`. Branch names are short names (`main`, not `refs/heads/main`); the readers strip `refs/heads/`. A tag ref is not a branch: `Branch` is `null` on a tag run.

## 3. `ProviderContext`

```
providerContext: provider, serverUrl, apiUrl?, repository?, repositoryOnProvider, runProject?, event, runId?, runAttempt?,
                 jobAttempt, jobId?, runStartedAt?, jobStartedAt?, commitSha?, branch?, defaultBranch?,
                 pullRequest?, triggeringRun?, diffBase?, job, runner, tokens, capabilities
pullRequest:     number, baseBranch?, headBranch?, headSha?, isFork?, title?, description?, author?
author:          login, isBot
triggeringRun:   headSha?, headRepository?, isFork?, isPullRequest
diffBase:        sha?, ref?
job:             name?, matrixLeg?
runner:          os?, arch?, image?, pool?, tags?, type?, name?
tokens:          api, historyWriter          (each: present | absent)
```

### 3.1 Fields

| Property | Type | Meaning |
|---|---|---|
| `Provider` | `CiProvider` | `GitHub`, `GitLab`, `AzureDevOps`. Session's enum (Spec 001 §3.2); the second `CiProvider` enum in `Xping.Providers` is deleted. |
| `ServerUrl` | `Uri?` | Web root (`https://github.com`, a self-managed GitLab, `https://dev.azure.com/org/`). Required for a usable context. When it is missing, the context is still read with the other fields, and XPD020 names the variable (§8). |
| `ApiUrl` | `Uri?` | API root. The only host `IProviderApi` may call (§6). |
| `Repository` | `string?` | As the provider names it (Spec 001 §3.2): `owner/name`, `group/sub/project`, `org/project/repo`. |
| `RepositoryOnProvider` | `bool` | `false` only on Azure DevOps building a repo outside Azure Repos (`BUILD_REPOSITORY_PROVIDER` other than `TfsGit`): no provider API, comment or history remote for it (§4 notes, §5, Spec 026 §3.1). `true` everywhere else. |
| `Event` | `RunEvent` | §3.2. |
| `RunId` | `string?` | Pipeline or workflow run id. |
| `RunAttempt` | `int?` | CI-level re-run number. GitHub only; `null` elsewhere (Spec 001 says absent). |
| `JobAttempt` | `string` | Spec 006 §5.1. Never empty: `"1"` when the provider has none. |
| `RunProject` | `string?` | Azure DevOps only: the pipeline's project, which may differ from the repo's in `Repository`. Not stamped. |
| `JobId` | `string?` | Azure DevOps `SYSTEM_JOBID`, the id of this job attempt, a GUID; `null` elsewhere. Spec 048 finds the job's timeline record by it. Not stamped into the session. |
| `RunStartedAt`, `JobStartedAt` | `DateTimeOffset?` | Spec 006 §5.1 order. From env where the provider has it, else from §6. |
| `CommitSha` | `string?` | The commit the provider says it checked out and tests. On GitHub and Azure DevOps PRs, the merge commit. `null` on `pull_request_target`, where the workflow picks what to check out. Spec 011 compares it with `git rev-parse HEAD` and warns on a mismatch; HEAD wins for the diff, this value is what `run.commitSha` records. |
| `Branch` | `string?` | The branch the run belongs to; for PRs the head branch. |
| `DefaultBranch` | `string?` | From env or the event file; else §6; else `null`. `record` and history writes need it (§5). |
| `PullRequest` | `PullRequestRef?` | Set when `Event` is `PullRequest` or `WorkflowRun` with a PR, and on a GitLab merge train (`MergeQueue` with `CI_MERGE_REQUEST_IID`), which belongs to one MR. A GitHub `merge_group` batches PRs, so it has none. |
| `PullRequest.Number` | `int` | GitHub PR number, GitLab MR iid, Azure DevOps PR id. |
| `PullRequest.HeadSha` | `string?` | The PR's own head commit (not the merge commit). Used by `comment`. |
| `PullRequest.IsFork` | `bool?` | `null`: unknown. Spec 038 treats unknown like a fork for commenting: summary only. |
| `TriggeringRun` | `TriggeringRunRef?` | Set only when `Event` is `WorkflowRun`: the triggering run's `HeadSha`, `HeadRepository`, `IsFork` and `IsPullRequest` (its `workflow_run.event` is `pull_request`; not `pull_request_target`, whose head is the base branch's) from the payload (§4). Kept even when `PullRequest` is `null`, so the lookup has something to match on (§6). |
| `PullRequest.Title`, `.Description` | `string?` | Untrusted (Q28, §4.4). Cut to 1 024 and 65 536 UTF-16 code units, never inside a surrogate pair. |
| `PullRequest.Author` | `PullRequestAuthor?` | `Login` and `IsBot`, for Spec 050's authorship only. GitHub only; never stamped, logged or written (Spec 050 §3.2). |
| `DiffBase` | `DiffBase?` | Where the provider says the PR or merge queue entry starts: a `Sha` (with the target branch as `Ref` when known), or only a `Ref` (`main`) when the provider gives no SHA. Spec 011 resolves it to a merge base. `null` on runs without a diff. `--base` overrides it (Spec 038). |
| `Job` | `JobIdentity` | Job name and matrix leg, read by Spec 024's `EnvironmentCapture.ReadJob` (`Xping.Session`, shared with the SDK): qualified by workflow or pipeline, shard suffixes dropped (Spec 024 §5). |
| `Runner` | `RunnerFacts` | Runner values (§4), read by `EnvironmentCapture.ReadRunner` (Spec 024 §4.2), including OS and architecture where the provider has variables for them; else they come from the process (§9). CPU count always comes from the process. |
| `Tokens` | `TokenPresence` | Whether each credential is set. Never the value (§7). |
| `Capabilities` | `ProviderCapabilities` | §5. Derived by `ProviderCapabilities.From(context, api)`; the readers don't set it, so a read context holds `ProviderCapabilities.NotDerived` (nothing available). `ProviderContextSource` derives it once `CreateApi` has run, and `CompleteAsync` derives it again after a lookup fills a field (§6). |

Commit messages are **not** here. They come from git over the diff range, also with `--local`, so Spec 011's change set owns them. The CLI builds Spec 004's `PullRequestText` from `PullRequest.Title`, `.Description` and 011's messages.

### 3.2 `RunEvent`

`Xping.Core.Runs.RunEvent` (Spec 007 §3.2), serialized camelCase. Whichever of 007 and 008 is built first adds the type.

| Value | GitHub `GITHUB_EVENT_NAME` | GitLab `CI_PIPELINE_SOURCE` | Azure DevOps `BUILD_REASON` | Diff base | History write |
|---|---|---|---|---|---|
| `PullRequest` | `pull_request`, `pull_request_target` | `merge_request_event`, except a merge train | `PullRequest` | yes | never |
| `MergeQueue` | `merge_group` | `merge_request_event` with `CI_MERGE_REQUEST_EVENT_TYPE=merge_train` | — | yes (target branch) | never |
| `Push` | `push` to a branch | `push`, without `CI_COMMIT_TAG` | `IndividualCI`, `BatchedCI`, when `BUILD_SOURCEBRANCH` isn't `refs/tags/…` | no | if default branch |
| `Scheduled` | `schedule` | `schedule` | `Schedule` | no | if default branch |
| `Manual` | `workflow_dispatch` | `web`, `api`, `trigger` | `Manual` | no | if default branch |
| `WorkflowRun` | `workflow_run` | — | — | no | never |
| `Other` | anything else, incl. a tag push | anything else, incl. a tag pipeline (`CI_COMMIT_TAG` set) | anything else, incl. a tag build | no | never |

A GitLab child pipeline (`CI_PIPELINE_SOURCE=parent_pipeline`) with the MR variables GitLab passes down reads as its MR (Spec 049 §4.1): `CI_MERGE_REQUEST_IID` set → `PullRequest`, or `MergeQueue` with `CI_MERGE_REQUEST_EVENT_TYPE=merge_train`; any other child is `Other` and never writes history, since its variables can't say what its parent was.

There is no `Local` value: outside a supported CI there is no context (`null`), and commands run their local path. `WorkflowRun` exists for `xping comment` (Spec 051). `CommitSha` is `null`, because that run tests nothing. The PR comes only from the trusted event payload: `workflow_run.pull_requests[0]` when it has exactly one entry, with `HeadSha` from `workflow_run.head_sha`. GitHub leaves that array empty for PRs from forks, the case the relay is for; then `PullRequest` is `null` here, `TriggeringRun` still holds the head SHA, head repository and fork flag, and Spec 047 finds the PR by them through the API (§6, `PullRequestOfRun`), which fills `PullRequest` with that same head SHA. Never from the uploaded artifact (Q8). `xping comment` doesn't take the payload's entry on its own: GitHub fills `pull_requests` by branch name, so it may name a base-repository PR on a branch of the same name; the relay clears `PullRequest` and always runs the lookup (Spec 051 §4.2).

`ProviderContext.IsDefaultBranchRun` is a `bool?`: `false` when `Event` never writes (§3.2); otherwise `true` when `Branch` and `DefaultBranch` are both known and equal, `false` when both are known and differ, and `null` when either is unknown. Spec 026, Spec 040 and Spec 041 write only on `true`.

## 4. Where each field comes from

The readers are pure: `IEnvironmentVariableProvider` plus, on GitHub, the event file at `GITHUB_EVENT_PATH` (read once, at most 16 MiB; a larger or unreadable file leaves its fields `null` with XPD020). No git, no network. Variable names are the ones the runner exports.

Marks: **API** means only §6 fills it. **—** means always `null` on that provider. **†** means unverified here: the provider spec (047–049) confirms it with recorded fixtures and updates this table.

| Field | GitHub Actions | GitLab CI | Azure Pipelines |
|---|---|---|---|
| active when | `GITHUB_ACTIONS=true` | `GITLAB_CI=true` | `TF_BUILD=True` |
| `ServerUrl` / `ApiUrl` | `GITHUB_SERVER_URL` / `GITHUB_API_URL` | `CI_SERVER_URL` / `CI_API_V4_URL` | `SYSTEM_COLLECTIONURI` / same |
| `Repository` | `GITHUB_REPOSITORY` | `CI_MERGE_REQUEST_PROJECT_PATH` on MRs (the target; a fork MR's pipeline runs in the fork, where `CI_PROJECT_PATH` is the fork), else `CI_PROJECT_PATH` | org from `SYSTEM_COLLECTIONURI` + the repo's project (on Azure Repos the segment before `/_git/` in `BUILD_REPOSITORY_URI`, URL-decoded, since a pipeline may build another project's repo; else `SYSTEM_TEAMPROJECT`; the short form `<collection>/_git/<repo>` means the project has the repo's name; Spec 048 §9) + `BUILD_REPOSITORY_NAME`. The org is the first path segment of `https://dev.azure.com/<org>/`, the subdomain of `https://<org>.visualstudio.com/`, or the last path segment on Azure DevOps Server (`https://host/tfs/<collection>/`), URL-decoded (`Default%20Collection` → `Default Collection`); any other shape gives `null` and XPD020 |
| `RepositoryOnProvider` | `true` | `true` | `false` when `BUILD_REPOSITORY_PROVIDER` is set and isn't `TfsGit` (ignoring case); missing: `true` and XPD020 |
| `RunId` | `GITHUB_RUN_ID` | `CI_PIPELINE_ID` | `BUILD_BUILDID` |
| `RunAttempt` | `GITHUB_RUN_ATTEMPT` | — | — |
| `JobAttempt` | `GITHUB_RUN_ATTEMPT` | `CI_JOB_ID` | `SYSTEM_JOBATTEMPT` |
| `JobId` | — | — | `SYSTEM_JOBID` (GUID) |
| `RunProject` | — | — | `SYSTEM_TEAMPROJECT`: the pipeline's project, for build lookups (Spec 048 §4) |
| `RunStartedAt` | API | `CI_PIPELINE_CREATED_AT` | `SYSTEM_PIPELINESTARTTIME` (undocumented; each job's own, seconds before the job starts), else API (Spec 048 §4) |
| `JobStartedAt` | API | `CI_JOB_STARTED_AT` | API |
| `CommitSha` | `GITHUB_SHA` (`null` on `pull_request_target`, `workflow_run`) | `CI_COMMIT_SHA` | `BUILD_SOURCEVERSION` |
| `Branch` | `GITHUB_HEAD_REF` on PRs, else `GITHUB_REF_NAME` when `GITHUB_REF_TYPE=branch` | `CI_MERGE_REQUEST_SOURCE_BRANCH_NAME` on MRs, else `CI_COMMIT_BRANCH` | `SYSTEM_PULLREQUEST_SOURCEBRANCH` on PRs, else `BUILD_SOURCEBRANCH` (stripped; a `refs/tags/` value gives `null`) |
| `DefaultBranch` | event `repository.default_branch` when the payload has it; on `schedule`, `Branch` (scheduled workflows run only on the default branch); else API | `CI_DEFAULT_BRANCH`, except `null` when `CI_PROJECT_ID` and `CI_MERGE_REQUEST_PROJECT_ID` are both set and different (a pipeline in the fork, where it is the fork's) | API |
| `PullRequest.Number` | event `pull_request.number`; on `workflow_run`, `workflow_run.pull_requests[0].number` when the array has one entry, else API | `CI_MERGE_REQUEST_IID` | `SYSTEM_PULLREQUEST_PULLREQUESTID`; on a GitHub repo (`BUILD_REPOSITORY_PROVIDER` `GitHub` or `GitHubEnterprise`) `SYSTEM_PULLREQUEST_PULLREQUESTNUMBER` (there `PULLREQUESTID` is GitHub's internal id, Spec 048 §9) |
| `PullRequest.BaseBranch` / `HeadBranch` | `GITHUB_BASE_REF` / `GITHUB_HEAD_REF`; on `workflow_run` (empty there), `workflow_run.pull_requests[0].base.ref` / `.head.ref` | `CI_MERGE_REQUEST_TARGET_BRANCH_NAME` / `…_SOURCE_BRANCH_NAME` | `SYSTEM_PULLREQUEST_TARGETBRANCH` / `…_SOURCEBRANCH` (stripped) |
| `PullRequest.HeadSha` | event `pull_request.head.sha`; on `workflow_run`, `workflow_run.head_sha` | `CI_MERGE_REQUEST_SOURCE_BRANCH_SHA`, else `CI_COMMIT_SHA` | `SYSTEM_PULLREQUEST_SOURCECOMMITID` |
| `PullRequest.IsFork` | event `pull_request.head.repo.full_name` ≠ `base.repo.full_name` (`head.repo` `null`: deleted fork, `true`); on `workflow_run`, `workflow_run.head_repository.full_name` ≠ `repository.full_name` | `CI_MERGE_REQUEST_SOURCE_PROJECT_ID` ≠ `CI_MERGE_REQUEST_PROJECT_ID` | `SYSTEM_PULLREQUEST_ISFORK` |
| `TriggeringRun` | `workflow_run`: `.head_sha`, `.head_repository.full_name`, fork as in `PullRequest.IsFork`, `IsPullRequest` from `.event`; else unset | — | — |
| `PullRequest.Title` / `Description` | event `pull_request.title` / `.body` | `CI_MERGE_REQUEST_TITLE` / `CI_MERGE_REQUEST_DESCRIPTION` (GitLab cuts it at 2 700 characters; used as is. Empty or unset: `null`, no XPD020; Spec 049 §4.2) | API |
| `PullRequest.Author` | event `pull_request.user.login`, `IsBot` when `.user.type` is `Bot`, on `pull_request` and `pull_request_target`; a login not matching Spec 050 §3.2's shape, or no `user`, is `null` without XPD020; `null` on `workflow_run` | — | — |
| `DiffBase` | PR: event `pull_request.base.sha`; merge queue: event `merge_group.base_sha` | `CI_MERGE_REQUEST_DIFF_BASE_SHA` (Spec 049 §4.6) | `Ref` only: the target branch. Spec 011 uses the merge commit's first parent when `CommitSha` is the provider's merge, else the merge base with `origin/<target>` (Spec 011 §4). |
| `Job.Name` | `<workflow file>:<GITHUB_JOB>`, the file from `GITHUB_WORKFLOW_REF` (Spec 024 §5.1) | `CI_JOB_NAME` without its shard and matrix suffixes (Spec 024 §5.2) | `BUILD_DEFINITIONNAME:SYSTEM_STAGENAME:SYSTEM_PHASENAME` (Spec 024 §5.3) |
| `Job.MatrixLeg` | — (`init` passes `--env`, Spec 024 §7) | the `[…]` suffix of `CI_JOB_NAME` (Spec 024 §5.2) | `SYSTEM_JOBNAME` unless a plain job or a `parallel` slice (Spec 024 §5.3) |
| `Runner.Image` | `ImageOS` | — | `ImageOS` on Microsoft-hosted agents |
| `Runner.Pool` | — | — | — (no variable holds it, Spec 048 §3.3; never the API, since key parts must not depend on a token, Spec 024 §4.2) |
| `Runner.Os`, `Runner.Arch` | `RUNNER_OS`, `RUNNER_ARCH` | — (process) | `AGENT_OS`, `AGENT_OSARCHITECTURE` |
| `Runner.Tags` | — | `CI_RUNNER_TAGS` (JSON array, sorted ordinal, duplicates and blanks dropped) | — |
| `Runner.Type` | `RUNNER_ENVIRONMENT` (`github-hosted` → `Hosted`, `self-hosted` → `SelfHosted`) | — (no variable says it, Spec 049 §3.3) | `AGENT_ISSELFHOSTED` (`0` → `Hosted`, `1` → `SelfHosted`; undocumented) |
| `Runner.Name` | `RUNNER_NAME` | `CI_RUNNER_DESCRIPTION` | `AGENT_NAME` |
| `Tokens.Api` | `GITHUB_TOKEN` | `XPING_GITLAB_TOKEN` | `SYSTEM_ACCESSTOKEN` |
| `Tokens.HistoryWriter` | `XPING_HISTORY_TOKEN` | `XPING_HISTORY_TOKEN` | `XPING_HISTORY_TOKEN` |
| `ProviderSecrets.HistoryReader` (Spec 026 §4.1; not in the context) | `GITHUB_TOKEN` | `CI_JOB_TOKEN`, none when the pipeline runs in the fork (`CI_PROJECT_ID` and `CI_MERGE_REQUEST_PROJECT_ID` both set and different; then the token stays in `RedactOnly`; a fork MR pipeline run in the parent has the parent's token, Spec 049 §6) | `SYSTEM_ACCESSTOKEN` |

`RunId` and `RunAttempt` are read by `RunCapture.Capture` in `Xping.Session` (Spec 061 §5), which the SDK calls too, so an SDK session's `run` selects in Spec 022 §7.1 by construction. Like `Job`, the rule lives where the SDK can reach it. Phase 2 adds `RunCapture` (Spec 061 hadn't). `Job` and `Runner` come from Spec 024's `EnvironmentCapture.ReadJob` and `ReadRunner`, in `Xping.Session` for the same reason; the GitLab reader still reports a malformed `CI_RUNNER_TAGS` as XPD020.

Which values XPD020 lists: a value of the wrong shape (§4.4), always; a missing one only when the runner always sets it for that run kind (`GITHUB_HEAD_REF` on a PR, not on a push; `CI_COMMIT_BRANCH` never, since tag pipelines lack it; † variables never). Event file fields are named `GITHUB_EVENT_PATH (pull_request.number)`. A missing PR text, `Job` or `Runner` value is never listed, except a GitLab MR's title: every MR has one, so its absence on an MR pipeline is a broken run (Spec 049 §4.2).

Notes:

- **GitHub `DiffBase` is the base branch tip when the event fired**, not the merge base. Spec 011 diffs from the merge base, so a later tip doesn't widen the diff; on a PR's merge checkout it uses the merge commit's first parent (Spec 011 §4.2).
- **Azure DevOps pipelines that build a GitHub or Bitbucket repo** (`BUILD_REPOSITORY_PROVIDER` other than `TfsGit`) get `Repository` (`org/project/<BUILD_REPOSITORY_NAME>`, unparsed) and the PR number, but no PR text, comments, default branch or history from the Azure DevOps API. The reader sets `RepositoryOnProvider: false`; their capabilities say `UnsupportedRepository` (§5) and `CreateApi` returns `NoProviderApi` (Spec 048 §7).
- **`Runner.Name` is sensitive** (Spec 001). It goes into the session only, never into history or the check result.

### 4.4 Untrusted values

PR title and description are written by the PR author, and on fork PRs so are branch names. They are data: matched and quoted (Spec 004 §4.3), never used in a path, a command or a URL. Every other value is set by the runner. The readers still validate shape: a PR number must be a positive integer, a SHA hex, a URL absolute `http(s)`; anything else reads as `null` and is listed in XPD020.

## 5. Capabilities

```csharp
public sealed record ProviderCapabilities(Capability Comment, Capability Summary, Capability HistoryWrite, Capability ApiLookups);
public sealed record Capability(bool IsAvailable, CapabilityReason Reason);
public enum CapabilityReason { Available, NoToken, ForkPullRequest, ForkUnknown, NotAPullRequest, NotDefaultBranch, DefaultBranchUnknown, UnsupportedRepository, NotNeeded, NotSupported }
```

| Capability | Available when | Otherwise |
|---|---|---|
| `Comment` | `PullRequest` set, `IsFork == false` (not checked on `WorkflowRun`, below), `Tokens.Api` present, `ServerUrl` and `ApiUrl` known, `RepositoryOnProvider` | `NotAPullRequest`; then `UnsupportedRepository` when `RepositoryOnProvider` is `false`; then `ForkPullRequest`, `ForkUnknown`, `NoToken`, `UnsupportedRepository` (first that applies, in this order; a missing URL is `UnsupportedRepository`) |
| `Summary` | always in CI (GitHub step summary, Azure DevOps summary upload, GitLab Code Quality on MR pipelines; the job-log section with `--output`; Spec 036) | — |
| `HistoryWrite` | `IsDefaultBranchRun == true`, `Tokens.HistoryWriter` present and `RepositoryOnProvider` | `UnsupportedRepository` first when `RepositoryOnProvider` is `false`; else `NotDefaultBranch`, `DefaultBranchUnknown`, `NoToken` |
| `ApiLookups` | `Tokens.Api` present, `ApiUrl` known and `RepositoryOnProvider` | `UnsupportedRepository` first when `RepositoryOnProvider` is `false` (Spec 048 §9); else `NotNeeded` on GitLab (everything is in env, §6), else `NotSupported` (the adapter's API is still `NoProviderApi`: `IProviderApi.IsSupported` is `false`), `NoToken`, `UnsupportedRepository` |

`WorkflowRun` is the exception to the fork rule: that job runs the workflow from the default branch with the base repository's token and never runs PR code, so a fork PR is what it is for (Spec 051). Its `PullRequest` may come only from the lookup, so its `Comment` capability is final only after `CompleteAsync`.

A capability says what Xping will try, not what the token's scopes allow: scopes can't be read without a call. A call that fails with 401 or 403 is a warning naming the missing permission (§6, Spec 035), never an error. Spec 038 turns an unavailable capability that `check` uses into one note in the result (XPD053, Spec 038 §5.2): `Comment`, and `ApiLookups` when a needed field is still unknown; the reason picks the wording. `NotNeeded`, `NotSupported` and `NotAPullRequest` give no note: none is something the user can fix or needs to know. `HistoryWrite` is `record`'s, `compact`'s, `backfill`'s and `history repair`'s (Specs 040, 041, 052, 084).

`HistoryWrite` never falls back to `Tokens.Api` (Q7). On GitLab `CI_JOB_TOKEN` is always set, and it is never used for comments or pushes: the job token can't post MR notes (Spec 010 T9: HTTP 401 on gitlab.com) and must not write history.

## 6. API lookups

```csharp
[Flags] public enum ContextNeeds { None = 0, JobTimes = 1, DefaultBranch = 2, PullRequestText = 4, PullRequestOfRun = 8 }

public interface IProviderApi
{
    bool IsSupported { get; }   // false for NoProviderApi
    Task<ApiLookup<RunTimes>> GetRunTimesAsync(CancellationToken ct);
    Task<ApiLookup<string>> GetDefaultBranchAsync(CancellationToken ct);
    Task<ApiLookup<PullRequestDetails>> GetPullRequestTextAsync(CancellationToken ct);
    Task<ApiLookup<PullRequestRef>> GetPullRequestOfRunAsync(CancellationToken ct);   // GitHub workflow_run from a fork
}
// ApiLookup<T>, LookupGap, RunTimes: shapes in Spec 047 §10

public sealed record PullRequestDetails(string? Title, string? Description);

public static class ProviderContextLookups
{
    public static Task<(ProviderContext Context, IReadOnlyList<Diagnostic> Diagnostics)> CompleteAsync(
        ProviderContext context, ContextNeeds needs, IProviderApi api, CancellationToken ct);
}
```

- A command asks only for what it uses. `record`: `JobTimes | DefaultBranch`. `check`: `DefaultBranch | PullRequestText`. `comment`: `PullRequestOfRun`. `capture`: `None`. Spec 052's backfill sources don't use `IProviderApi`: they get their own client without the 30 s lookup budget, under the same no-redirect rule (Spec 052 §7.4).
- `CompleteAsync` calls only for needs whose field is still `null`, then derives `Capabilities` again from the completed context. PR text counts as filled when `PullRequest.Title` is set: titles are required on every provider, so a `null` description next to a title is an empty one, not an unread one (Spec 047 §5.3). A lookup may fill part of its record (GitHub's run start without the job start); each field it leaves `null` carries its reason, reported as one XPD021 per field (Spec 047 §4.2). `PullRequestOfRun` runs only when `TriggeringRun.HeadSha` and `.HeadRepository` are known and `TriggeringRun.IsPullRequest` is `true` (a push-triggered run has no PR to find, Spec 047 §6); the API returns the PR whose head SHA and head repository match them, and `CompleteAsync` sets its `HeadSha` and `IsFork` from `TriggeringRun`, not from the response. `CreateApi` gets the whole context, so the lookup reads `TriggeringRun` from there. A failed lookup leaves the field `null` with one XPD021 warning (HTTP status, the field, the permission it needs; never a token or a response body). Spec 006 §5.1's start-time fallbacks then apply.
- `IProviderApi` calls only `ApiUrl`, with the provider's own token, over `https` (`http` only when `ApiUrl` is `http`, for self-hosted servers). That is the one outbound call AGENTS.md allows. One `HttpClient`, a 10-second timeout per call, no retry beyond one on 429, 5xx or a provider's rate-limit 403 (GitHub's, Spec 047 §7). Redirects are not followed (`AllowAutoRedirect = false` on the CLI's handler): a `3xx` is a failed lookup, so no other host is ever called (Spec 047 §7).
- `PullRequestDetails` is title and description only; commit messages are Spec 011's (§3.1).
- `ApiLookup<T>`, `ApiLookupStatus`, `LookupGap` and `RunTimes` are built here with Spec 047 §10's shapes, since `CompleteAsync` needs them. `LookupGap.Field` is the context property path (`JobStartedAt`, `PullRequest.Title`). `CompleteAsync` reports a gap only for a field that was still `null` before the call; a `Failed` lookup with no gap still gives one XPD021, so a failure is never silent. `NoToken` and `NotSupported` give none. Lookup order: job times, default branch, `PullRequestOfRun`, then PR text, so a PR found by the lookup can get its text.
- This spec builds the contract, `CompleteAsync` and a fake. The real calls are the provider specs': GitHub job and run start time (`actions: read`), the default branch when the event file lacks it, PR text on a `workflow_run` (`pull-requests: read`), and the PR of a fork `workflow_run` (`pull-requests: read`, matched on head SHA and head repository; a fork PR's head commit is in the base repo's `refs/pull/N/head`) in Spec 047; Azure DevOps job start (timeline, by `JobId`), run start when `SYSTEM_PIPELINESTARTTIME` is missing, default branch and PR text (`System.AccessToken`) in Spec 048. Until then the CLI uses `NoProviderApi`, which returns "not supported" for every lookup, without a diagnostic. GitLab's `CreateApi` returns `NoProviderApi` for good: everything Xping reads on GitLab is in env, and a fork pipeline's default branch stays `null` on purpose (§4), so there is nothing to look up.

GitHub job start: the jobs of `GITHUB_RUN_ID` attempt `GITHUB_RUN_ATTEMPT`, the one with `runner_name == RUNNER_NAME` and status `in_progress`. A runner runs one job at a time, so that one is this job. Spec 047 confirms it.

## 7. Tokens

- **Env only.** No command-line option takes a token. No config key does either (Spec 005).
- The names are in §4's table. `GITHUB_TOKEN` and `SYSTEM_ACCESSTOKEN` are not exported by default; the workflow maps them (`env: GITHUB_TOKEN: ${{ github.token }}`, `env: SYSTEM_ACCESSTOKEN: $(System.AccessToken)`). `init` (Spec 043) writes that mapping.
- The names are decided, incl. `XPING_HISTORY_TOKEN` and `XPING_GITLAB_TOKEN` (2026-12-01). The writer credential is a token on every provider, never a deploy key (Spec 010 §11.2), so there is no SSH variable. What `XPING_HISTORY_TOKEN` holds:
  - GitHub: a GitHub App installation token, minted in the job by `actions/create-github-app-token` from the app ID (variable) and private key (environment secret) and mapped into the Xping step. It lasts one hour.
  - GitLab: a project access token (Premium or higher on gitlab.com), from a protected, masked CI/CD variable.
  - Azure DevOps: an Entra token for the service principal behind a workload-identity service connection. Nothing is stored: the Xping step runs inside `AzureCLI@2` and sets the variable from `az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798`.
  Spec 026 §4 passes it to git as an `Authorization` header through `GIT_CONFIG_*` environment entries, never in a URL or argument.
- `ICiProviderAdapter.ReadSecrets` returns `ProviderSecrets(VcsCredential? Api, VcsCredential? HistoryWriter, VcsCredential? HistoryReader, IReadOnlyList<string> RedactOnly)`. `HistoryReader` reads the history branch (Spec 026 §4.1): GitHub `GITHUB_TOKEN`, GitLab `CI_JOB_TOKEN` (reads only; never pushes or comments), Azure DevOps `SYSTEM_ACCESSTOKEN`. `RedactOnly` holds values Xping never uses but that are set in the job and could reach a log or failure excerpt. `ProviderContext` holds only `TokenPresence`. The CLI registers every secret with `Redaction.AddSecret` the moment it reads them, before anything is logged.
- `Redaction` scrubs the token shapes `ghp_`, `gho_`, `ghs_`, `ghu_`, `ghr_`, `github_pat_`, `glpat-`, `glcbt-` (Spec 007 had already put them into `SecretScrubber`'s GitHub and GitLab patterns; phase 3 only adds the test). Azure DevOps tokens have no prefix and are scrubbed by value only.
- `ProviderContextSource` runs as the first step of every command with `--provider`, before the config is loaded, so the secrets are registered before the command writes anything. XPD019 exits 2 (on `check`, as an error result).

## 8. Adapter selection

```csharp
public interface ICiProviderAdapter
{
    CiProvider Provider { get; }
    bool IsActive(IEnvironmentVariableProvider env);                     // the marker variable only (§4, "active when")
    ProviderContextRead ReadContext(IEnvironmentVariableProvider env);   // context + XPD020 diagnostics
    ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env);
    IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http);
}

public static class ProviderDetection
{
    public static ProviderDetectionResult Detect(IEnvironmentVariableProvider env, IReadOnlyList<ICiProviderAdapter> adapters, ProviderChoice choice);
}

public enum ProviderChoice { Auto, None, GitHub, GitLab, AzureDevOps }
// Adapter and Context null: local, or ambiguous (XPD019 in Diagnostics). Context is as read, without capabilities.
public sealed record ProviderDetectionResult(ICiProviderAdapter? Adapter, ProviderContext? Context, IReadOnlyList<Diagnostic> Diagnostics);
```

- `--provider auto|github|gitlab|azure-devops|none` on `check`, `record`, `backfill`, `compact` (shared in `CommonOptions`; `init` keeps its own `--provider` without `auto`/`none`; `capture` adds it in Spec 080, `comment` in Spec 051 when those commands are built). Default `auto`.
- `auto`: exactly one active adapter → its context. None → no context (local). More than one → XPD019 error, exit 2: "several CI providers detected (GitHub, Azure DevOps); pass --provider".
- A named provider skips `IsActive`, for containers that pass only some variables.
- `IsActive` looks at the marker variable only. A missing `ServerUrl` or any other value never makes an adapter inactive; it is XPD020 on the context.
- `none` forces no context: the command's local path.
- An active adapter whose values are missing still gives a context with those fields `null` and XPD020. It doesn't fall back to local: a CI run must never look like a laptop run. A context without `ServerUrl` has no API and no comment capability (§5).

Members owned by later specs are added by them: comment client (035), `ReadSummaryTarget` (036), history remote and credentials (026: `HistoryRemote`), `CreateBackfillSource` (052). The attempt store (082) needs none: GitHub's action downloads its artifacts. This spec doesn't declare them, so no member exists that throws.

## 9. Stamping sessions

```csharp
public static class ProviderStamping
{
    public static RunContext Run(ProviderContext context);
    public static SessionEnvironment Environment(ProviderContext? context, HostFacts host, string? envOverride);
}
// HostFacts and RunnerFacts live in Xping.Session (Spec 024 §3); HostFacts.Current from RuntimeInformation.
```

- `Run` maps §3 onto Spec 001 §3.2: `provider`, `repository`, `runId`, `runAttempt`, `commitSha`, `branch`, `pullRequest { number, baseBranch, headBranch }`. Nothing else goes into the session.
- `Environment` is Spec 024's `EnvironmentCapture.Build(context.Job, context.Runner, host)` (job, runner, host facts and the key) plus `EnvironmentKey.WithOverride` for `--env` (`keySource: override`). With no context (local) only `HostFacts` and the override are used. Nothing rebuilds a stored key: `SessionStamping` applies `--env` only through `WithOverride` (Spec 024 §7).
- The CLI passes `Run` and the environment *as captured* into Spec 001's `ImportContext`: `ImportContext.Environment` is `Environment(context, host, null)` (`EnvironmentCapture.Build`, without `--env`), and the `--env` value goes separately in `ImportContext.EnvOverride` (Spec 024 §7). Stamping compares a file's leg with the captured leg, so passing `Environment(context, host, env)` there would match no file of a matrix job. `ImportContext.JobEnvironment` is the two combined. Stamping (Spec 001 §7, changed by this spec):
  - `run`: the context wins, field by field, as today. Except: a session file's own `runAttempt` is kept when its `provider` and `runId` equal the context's (Spec 022 §5), since Spec 022 §7.1 may select an earlier attempt's sessions for legs a re-run didn't repeat, and Spec 082 reads earlier attempts as evidence. Before stamping, Spec 082 §5 admits such a session when its attempt is this one or lower and it names no other commit or repository; one naming another commit or repository, a later attempt, and in a re-run a session naming no attempt are dropped (XPD084).
  - `environment`: **the file's wins whole when the file has one.** A session written by `capture` or the SDK was written in the job that ran the tests, and its runner and job are the truth. `record` or `check` may run in another job (matrix legs uploading to one job), and stamping its runner and job would put every leg under one wrong key. The context's environment is used only for formats that carry none (JUnit, TRX), for sessions without one, and in CI for sessions whose environment has no job (Spec 024 §7.1). `--env` sets only the matrix leg, and so the key (`keySource: override`, Spec 024 §7), on the context's environment and on files written in the context's job (their `job.name`, captured `job.matrixLeg` and `runner.name` all equal the captured context's, absent equal to absent; Spec 024 §7): it is explicit, and the runner class and job name stay those of the job that ran the tests.
  - So JUnit and TRX must be imported in the job that ran the tests to get the right key. `init` (Spec 043) writes the steps that way; Spec 040 documents it.
- `RunJob` for Spec 006 §5.1 is built by Spec 040 from `JobAttempt`, `JobStartedAt`, `RunStartedAt`. `Xping.Providers.Abstractions` can't reference `Xping.History`, so there is no helper here.

The check result's `inputs` (Spec 007 §3.2) is filled by Spec 038 from the same context, including `inputs.event`: the context's `RunEvent` as is (the type lives in `Xping.Core`, Spec 007 §3.2).

## 10. `IBackfillSource`

Spec 052 §7 owns the contract (runs, then jobs, then a fetch into a folder) and Specs 053–055 implement it. The part that ties backfill to this spec: a past run is described by the same values a live run has (§4: run id, run attempt, job attempt, commit, branch, job start, job identity and runner facts), so `record` and backfill of one job produce the same history (Spec 006 §5.1).

## 11. Diagnostics

XPD013–XPD014 are Spec 006's and XPD015–XPD018 Spec 007's (§16), so this spec takes the next free codes.

| Code | Name | Severity | When |
|---|---|---|---|
| XPD019 | `ProviderAmbiguous` | error | §8: several providers active with `auto`. Exit 2. |
| XPD020 | `ProviderContextIncomplete` | warning | A provider value was missing or malformed (including `ServerUrl`), or the event file unreadable. Lists the variables, not their values. One per command. |
| XPD021 | `ProviderLookupFailed` | warning | §6: an API lookup failed. |

## 12. Code changes

### 12.1 Delete

The redesign dropped all of these (Q4, Q18, Q23; R3 names three providers):

| What | Why |
|---|---|
| `Environment/IEnvironmentDetector`, `EnvironmentDetector`, `NoOpEnvironmentDetector`, `EnvironmentInfo`, `EnvironmentInfoBuilder`, `EnvironmentDetectorOptions` | Machine name, runtime version, time zone and custom properties are no longer stored; six other CI systems are out of scope. The useful env parsing moves into the readers. |
| `PullRequest/*` (`PullRequestContext`, `PullRequestPlatform`, `IPullRequestContextDetector`, composite, no-op, the three detectors, `IGitRepositoryReader`, `GitRepositoryReader`) | Replaced by `ProviderContext`. `Author` goes (Q18: authorship is Spec 050's, which reads GitHub's PR author into `PullRequest.Author`). Git reads belong to Spec 011, which shells out to git instead of reading `.git` files. |
| `Xping.Providers.CiProvider` | Duplicate of the session's enum. Phase 2 moves the comment types (`IVcsProvider`, `IMarkdownDialect`, `GfmMarkdownDialect`, `VcsRepositoryRef`, the three `*VcsProvider` and `*MarkdownDialect`) to the session's enum; `PlainTextDialect.Provider` becomes `null` (`IMarkdownDialect.Provider` is `CiProvider?`), since the session enum has no `None`. `CiProviderTests` goes. |
| Their tests in `Xping.Providers.Abstractions.Tests` | Replaced by §13. Cases worth keeping (malformed server URL, BOM in the event file, missing event file) are ported. |
| What only they used (Spec 062 §4.1) | Moq: the package reference in `Xping.Providers.Abstractions.Tests`, its pin in `Directory.Packages.props` and `Moq` in dependabot's `test` group (the new tests use fakes or NSubstitute). `InternalsVisibleTo DynamicProxyGenAssembly2` in `Xping.Providers.Abstractions.csproj` and its Moq comment, unless the new tests mock internal types with NSubstitute (which needs it too; then the comment says so). `Xping.Session`'s `InternalsVisibleTo` for `Xping.Providers.Abstractions` and `Xping.Providers.Abstractions.Tests`, each one whose removal still builds (the deleted code reached `ArgumentValidation` and the tests `XpingJsonSerializer` through them; check that the moved `GitHubEventPayload` doesn't need an internal serializer, which `IXpingSerializer` becomes in Spec 061). Test helpers only the deleted tests use, such as `Helpers/LevelRecordingLogger.cs`. Any file-level `#pragma` Spec 062 put in a deleted file goes with it. |

### 12.2 Add or change

| Where | Change |
|---|---|
| `Xping.Providers.Abstractions` | `ProviderContext` and parts (`Event` is `Xping.Core.Runs.RunEvent`, owned by Spec 007 §3.2, so the check result can use it), `ProviderCapabilities`, `ICiProviderAdapter`, `ProviderDetection`, `IProviderApi`, `ProviderContextLookups`, `NoProviderApi`, `ProviderSecrets`, `ProviderStamping` (`HostFacts`, `RunnerFacts` and the job and runner reading are Spec 024's `EnvironmentCapture` in `Xping.Session`; `IBackfillSource` and its records are Spec 052 §7's). `ProviderEnvironment` (today's `PullRequestEnvironment` helpers, renamed; internal, visible to the three provider projects through `InternalsVisibleTo`). `IEnvironmentVariableProvider` stays. |
| `Xping.Providers.GitHub` | `GitHubAdapter` implements §8; `GitHubContextReader`; `GitHubEventPayload` moved here and extended (number, base/head SHA and repo, title, body, `merge_group`, `workflow_run`). `CreateApi` returns `NoProviderApi` (`TODO(spec 047)`). |
| `Xping.Providers.GitLab` | `GitLabAdapter`, `GitLabContextReader`. `CreateApi` returns `NoProviderApi` (§6). |
| `Xping.Providers.AzureDevOps` | `AzureDevOpsAdapter`, `AzureDevOpsContextReader`. `CreateApi` returns Spec 048's lookups. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD019–XPD021. |
| `Xping.Cli/Hosting` | Register the three adapters; `ProviderContextSource` runs detection once per command, registers secrets with `Redaction`, and exposes the context and `IProviderApi`. |
| `Xping.Core/Runs/RunEvent.cs` | §3.2, if Spec 007 hasn't added it yet (Spec 007 §3.2 owns the type). |
| `Xping.Session/Models/Runs/RunCapture.cs` | Spec 061 §5, if Spec 061 hasn't added it yet. The three readers fill `RunId` and `RunAttempt` from it, never from their own variable reads. |
| Secret patterns | §7's token shapes go into `Xping.Core/Diagnostics/SecretScrubber` (Spec 007 §12), or into today's `Redaction` patterns if 007 isn't in `main` yet, and 007 moves them. |
| `tests/Shared/CiVariables.cs`, `tests/Xping.Cli.Tests`, `tests/Xping.Cli.IntegrationTests/XpingProcess.cs` | Empty fake environment by default; strip provider variables from child processes (§13). |
| `Xping.Session/Models/Builders` or `Xping.Evidence/SessionStamping.cs`, `IEvidenceImporter.cs` docs | §9: a file's `environment` wins whole; `--env` sets only the leg and the key. Spec 001's stamping tests updated. |
| `Xping.Cli/Commands/CommonOptions.cs` + the commands in §8 | `--provider`. The commands stay `NotImplemented`; they parse the option. |
| `samples/providers/<provider>/` | Env fixtures (`<case>.env`, `KEY=value` lines) and GitHub event files (`<case>.event.json`, which the test loader points `GITHUB_EVENT_PATH` at) for every row of §13; `FakeEnvironment.Fixture` in `tests/Shared/Providers` loads them. |

No new package. No new exit code.

## 13. Tests

Per provider test project (`Xping.Providers.GitHub.Tests` and so on), each over `samples/providers/<provider>/`, with a fake `IEnvironmentVariableProvider` (no real CI variables, AGENTS.md):

- All: `TheRunIdAndAttemptAreRunCaptures` (Spec 061 §12): the context's run id and attempt are `RunCapture`'s on every fixture.
- GitHub: `APullRequestGivesTheMergeCommitAndThePrHead` / `AForkPullRequestIsAFork` / `ADeletedForkIsAFork` / `PullRequestTargetHasNoCommitSha` / `AMergeGroupIsAMergeQueueWithItsBase` / `APushToTheDefaultBranchIsADefaultBranchRun` / `ATagPushIsOther` / the PR author tests of Spec 050 §9 (`ThePrAuthorComesFromTheEvent` and four more) / `AScheduleRunsOnTheDefaultBranch` (recorded: the payload has `repository.default_branch`) / `AScheduleWithoutRepositoryTakesItsBranch` (`DefaultBranch` from `GITHUB_REF_NAME`) / `AWorkflowRunTakesThePrAndHeadShaFromThePayload` / `AForkWorkflowRunHasNoPrInTheContext` / `AWorkflowRunKnowsWhetherItIsAFork` / `AForkWorkflowRunKeepsItsTriggeringRun` / `AWorkflowRunTakesPrBranchesFromThePayload` / `AMissingEventFileGivesXPD020` / `AnOversizedEventFileIsNotRead` / `AnEventFileWithABomReads` / `ALongDescriptionIsCutAtACodePointBoundary`.
- GitLab: `AMergeRequestPipeline` / `AForkMergeRequest` / `AForkPipelineNamesTheTargetProject` (pipeline in the fork: `Repository` is the target, `DefaultBranch` `null`) / `AChildPipelineOfAnMrIsAPullRequest` / `AChildPipelineOfABranchIsOther` (§3.2) / `AMergeTrainIsAMergeQueueWithItsMergeRequest` / `ADefaultBranchPush` / `AScheduledPipeline` / `RunnerTagsAreSorted` / `TheJobIdIsTheJobAttempt` / `StartTimesComeFromEnv` / `ATagPipelineIsOther`.
- Azure DevOps: `APullRequestBuildHasARefOnlyDiffBase` / `AForkBuild` / `AnIndividualCiBuild` / `ATagBuildIsOtherWithNoBranch` / `TheOrgComesFromEveryCollectionUriShape` (`dev.azure.com`, `visualstudio.com`, Server incl. a percent-encoded collection; anything else XPD020) / `AGitHubRepoBuildIsUnsupportedForComments` / `TheDefaultBranchIsUnknownWithoutTheApi`.

`Xping.Providers.Abstractions.Tests`:

- `ExactlyOneActiveAdapterIsChosen` / `NoActiveAdapterMeansLocal` / `TwoActiveAdaptersAreXPD019` / `AForcedProviderSkipsTheMarker` / `NoneForcesLocal` / `AMissingServerUrlIsXPD020NotLocal`
- `CapabilitiesFollowTheTable` (theory over every row of §5) / `HistoryWriteNeverUsesTheApiToken` / `AnUnknownDefaultBranchNeverAllowsAWrite` / `AWorkflowRunCanCommentOnAForkPullRequest`
- `LookupsRunOnlyForNullFields` / `ALookupRecomputesCapabilities` (a fork `workflow_run` gains `Comment` once `PullRequestOfRun` fills the PR) / `AFailedLookupIsXPD021AndLeavesTheFieldNull` / `NoProviderApiAddsNoDiagnostic` / `NoProviderApiMakesLookupsNotSupported`
- `RunMapsOntoTheSessionRunBlock` / `EnvironmentUsesHostFactsAndTheOverride` / `RunnerNameStaysOutOfTheKey`
- `MalformedUrlsReadAsNull` / `MalformedShasReadAsNull` / `MalformedPullRequestNumbersReadAsNull` / `TokensNeverAppearInTheContext` (reflection over every property of a context read from a fixture with tokens set)

`Xping.Cli.Tests` / `Xping.Cli.IntegrationTests`:

- **The real environment never reaches a test.** Xping's own CI is GitHub Actions, so a test that reads process variables would detect GitHub there and nothing on a laptop. In-process tests: `XpingApp.Run` callers go through `TestCli.Run` (`tests/Shared/Cli`), which registers an empty `FakeEnvironment` unless the test registers its own. Process tests: `XpingProcess` removes every inherited variable whose name starts with one of the prefixes in `tests/Shared/CiVariables.cs` (`GITHUB_`, `RUNNER_`, `GITLAB_`, `CI_`, `TF_BUILD`, `SYSTEM_`, `BUILD_`, `AGENT_`, `XPING_`, plus `ImageOS`); a test then sets only what it needs. The list is in tests, not in `Xping.Providers.Abstractions`, which holds no provider variable names. `TheTestHostSeesNoCiEnvironment` / `XpingProcessStripsProviderVariables` (`GITHUB_ACTIONS=true` in the parent; the child's `--verbose` log says no CI provider was detected, which `ProviderContextSource` writes).

- `ProviderAcceptsItsFiveValues` / `AnUnknownProviderIsAUsageError` (exit 64)
- `SecretsAreRedactedFromVerboseLogs` / `RedactionKnowsCiTokenShapes` / `TheGitLabJobTokenIsTheHistoryReaderAndIsRedacted`
- `TheFakeAdapterIsWhatCommandsSee`: `FakeProviderAdapter` (in `tests/Shared/Providers`, with `FakeEnvironment`; a subfolder, so only projects that reference the provider abstractions link it) drives `ProviderContextSource` through the real host. Spec 038 uses it for `check` tests.
- `ModuleBoundaryTests` unchanged and passing; a new `NoProviderSpecificCodeInAbstractions` in `Xping.Cli.IntegrationTests` (no `GITHUB_`, `CI_`, `SYSTEM_`, `BUILD_`, `TF_BUILD` string literal in `Xping.Providers.Abstractions`; built in phase 2).
- XPD019–XPD021 kept in sync with the reference page by the existing diagnostics test.

## 14. Decisions

| Question (breakdown) | Decision |
|---|---|
| Adapter selection | Auto-detect from env; `--provider` forces one or `none`. Several active is an error, never a silent pick (§8). |
| How tokens are passed | Env only, fixed names per provider (`XPING_HISTORY_TOKEN`, `XPING_GITLAB_TOKEN` decided 2026-12-01), never in the context, registered with `Redaction` on read (§7). |
| Environment on stamping | The file's wins whole when it has one with a job; the context's for formats without one and for files without a job (Spec 024 §7.1); `--env` sets only the leg and the key, on the context's and on files written in this job (§9, Spec 024 §7). |
| Event kinds | Seven values incl. merge queue and `workflow_run`; local is "no context" (§3.2). |
| Fields only the API knows | Separate, opt-in per command, failures are warnings (§6). Reading the context stays pure and testable. |
| Missing `ServerUrl` | Still a CI context, with XPD020; never local (§8). |
| PR of a fork `workflow_run` | API lookup by head SHA and repository (§6), never the artifact. |
| Comment on `workflow_run` | Allowed on fork PRs: the trusted relay is the fork case (§5, Spec 051). Capabilities are derived again after lookups. |
| Comment on `pull_request_target` | Fork PRs stay summary-only, though the token can write (Q8). Checking out and running PR code with a write token is the hazard the `workflow_run` relay avoids; Spec 051 doesn't reopen this. |
| Commit messages | Spec 011 (git), not the provider. |
| "Final" adapter shape | Only what this spec builds. Later specs add their members (§8). |
| Token scopes | Not probed. A capability says what will be tried; a 401/403 is a warning (§5). |
| OS, architecture, CPUs | OS and architecture from provider variables where they exist, else the process; CPUs from the process (changed by Spec 024 §4.1, so the SDK in an emulated test host and the CLI agree). |
| Spec 059 | Folded in as phase 2. Moving the old detectors and then rewriting them would touch the same code twice. |

## 15. Risks

- **† fields are unverified.** Provider variables change between versions (Azure DevOps Server, self-managed GitLab). Each provider spec verifies with recorded fixtures; until then a wrong name reads as `null`, which is safe.
- **No default branch on Azure DevOps without the API.** `record` refuses there until Spec 048 lands and the token is mapped. Accepted: refusing is the safe failure.
- **The GitHub job-start lookup needs `actions: read`.** Without it, `record` falls back to the run start or the earliest session (Spec 006 §5.1), which can misorder a retried job. `init` grants the permission.
- **A containerized test step may lack the variables.** Then `capture` sees no context and writes a session without `run` and with only host facts in `environment`; `record` and `check` on the host stamp `run`, but the session's environment stays (§9). Its key then lacks the job name. Spec 080 doesn't work around it: CI selection falls back to the newest group without `run` (XPD035, Spec 080 §6.2), and the docs say to pass the CI variables into the container or use `--env`.
- **JUnit or TRX recorded in a different job** gets that job's environment key (§9). Only `init`'s step layout prevents it.

## 16. Conflicts found while writing this spec

- **XPD013 and XPD014 were claimed twice**, by Spec 006 (`HistoryFileInvalid`, `HistoryVersionUnsupported`) and Spec 007. Resolved here: Spec 006 keeps them, Spec 007 moves to XPD015–XPD018, and this spec starts at XPD019.

Done with this spec (doc only): work-breakdown Spec 008 scope and size, Spec 059 folded, 047–049 depend on 008 only and own the API lookups, 011 owns commit messages and resolving `DiffBase`; Spec 004 §7.5 owners; Spec 007 §3.2 `inputs.event` and its diagnostics renumbered to XPD015–XPD018.

## 17. Implementation phases

Built on `feat/spec-008-provider-context` off `main`, one branch per phase (`phase/spec-008-provider-context/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Spec 001 is in `main`.

| Phase | Branch suffix | Covers | Tests from §13 | Depends on |
|---|---|---|---|---|
| 1. Contract | `1-contract` | §3 (with `RunEvent` if not in `main`), §5, §6 contract, §8 interface and detection, §9 incl. the stamping change, §10, §11; `NoProviderApi`; `FakeProviderAdapter`. The three existing adapters move to the new interface and the session's `CiProvider` (the old enum stays for the comment types until phase 2), with their final `IsActive`, `ReadSecrets` and `CreateApi` (`NoProviderApi`), and a `ReadContext` that fills only `Provider`, `ServerUrl` and `ApiUrl` (`Event` `Other`, `JobAttempt` `"1"`, the rest `null`, no XPD020); phase 2 replaces it. The old detectors stay untouched. XPD019–XPD021 go into `DiagnosticCodes` and the reference page here, since a test keeps the two in sync. `VcsCredential` becomes public (`ProviderSecrets` exposes it). | `Xping.Providers.Abstractions.Tests` list. | — |
| 2. Readers (former Spec 059) | `2-readers` | §4 readers in each provider project (full `ReadContext`), `GitHubEventPayload` moved, `ProviderEnvironment`, samples; §12.1 deletions. | Per-provider lists; `NoProviderSpecificCodeInAbstractions`. | 1 |
| 3. CLI | `3-cli` | §7 secrets and `Redaction`, `ProviderContextSource`, `--provider`, test environment isolation. | `Xping.Cli.*` list. | 1 |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, and every field in §4 has a fixture that fills it or a mark saying why not.
