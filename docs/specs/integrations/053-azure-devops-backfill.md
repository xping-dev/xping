---
spec: "053"
status: ready
depends_on: ["020", "021", "023", "024", "048", "052"]
---

# Spec 053: Backfill Source — Azure DevOps Test Results API

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-053-backfill-source--azure-devops-test-results-api). This file says exactly what to build.
> Contract: `AzureDevOpsBackfillSource` (internal) behind Spec 052 §7's `IBackfillSource`, returned by `AzureDevOpsAdapter.CreateBackfillSource`. Recorded fixtures in `samples/providers/azure-devops/backfill/`. Projects: `Xping.Providers.AzureDevOps` and its tests.
> No new diagnostic, exit code, option, config key, package or public schema. Every failure is one of Spec 052's (XPD079, XPD080, XPD081, XPD083). Only `ApiUrl` (the collection URI) is called, and nothing needs a redirect (§7).

## 1. Summary

Spec 052 built `xping backfill` and left the provider calls to a source per provider. This is the Azure DevOps source. For each past default-branch build it finds the test runs the build published, attributes each to the job attempt that published it, and downloads the **original result files** (TRX, JUnit) the publish step attached to the test run. Core then imports them exactly as `record` would (Spec 052 §4.7).

The breakdown said "read test runs/results, map to sessions", and Spec 052 §7.2 expected this source to write session files from the results API. It doesn't (§14): the results API cuts stack traces at 1 000 characters and names the test binary without its path, so the failure signatures and the build target (Spec 021 §5.3) would differ from what `record` stores for the same tests. The attached files give the same identity keys and signatures as `record`'s import, through the same importers.

Rules of thumb, as Spec 048's: **only `ApiUrl` is called, no redirect is followed**; **only values the API or the context gave enter a URL**, shape-checked; **a job the source can't attribute exactly is left out, never guessed**.

## 2. Conventions

As Spec 048 §2: `ApiUrl` is `SYSTEM_COLLECTIONURI`, joined the same way; every request carries `api-version=7.1` (Azure DevOps Server 2022.1 or later); Microsoft documents every call here, the test attachment calls included, as released at 7.1, not preview (check 3 confirms it on a real run; if Azure DevOps refuses 7.1 there, those two calls send `7.1-preview.1` and this spec says so). Builds, timelines and test runs live in the **pipeline's** project, so every call uses `{runProject}` (`ProviderContext.RunProject`, escaped with `Uri.EscapeDataString`) except the repository call (§4.1), which uses the repo's `{project}` and `{repo}` (the second and third segments of `ProviderContext.Repository`). Timestamps are parsed as Spec 047 §4.2 (up to seven fraction digits, Spec 048 §4.2).

Terms: a **build** is Spec 052's run (Azure DevOps has no run attempt, Spec 008 §3.1); a **job** is one attempt of one job of it (`System.JobAttempt`); a **test run** is the Test Management object one publish step creates (one per `PublishTestResults` call, or per `VSTest` task), not to be confused with Xping's run.

## 3. Creating the source

`AzureDevOpsAdapter.CreateBackfillSource(context, secrets, http, time, options)` (Spec 052 §7.1) returns, in this order:

| Case | Result |
|---|---|
| `options` not empty (Spec 055's GitHub options) | `OptionNotSupported` |
| `context.RepositoryOnProvider` is `false` (a GitHub or Bitbucket repo built on Azure Pipelines, Spec 048 §9) | `UnsupportedRepository`: "the repository isn't in Azure Repos" |
| `ApiUrl` unknown, `Repository` without exactly three segments, or `RunProject` unknown | `UnsupportedRepository` with that reason |
| `secrets.Api` (`SYSTEM_ACCESSTOKEN`) absent | `NoToken`; the permission text is §7's |
| Otherwise | `Available`, an `AzureDevOpsBackfillSource` |

No call is made here. No source-specific option (Spec 052 §3): every pipeline of the run's project that builds this repository is read (§4.2), and each pipeline's jobs get their own key (Spec 024 §5.3), so pipelines never mix.

## 4. Runs (`ListRunsAsync`)

### 4.1 Repository id

Once, on the first page: `GET {project}/_apis/git/repositories/{repo}` → `id` (a GUID; any other shape is `Unreachable`, "unexpected response"). The build listing filters by it. A 404 is `Denied` ("Read" on the repository): Azure DevOps answers 404 for a repository the token can't see.

### 4.2 Builds

```
GET {runProject}/_apis/build/builds?repositoryId={id}&repositoryType=TfsGit
    &branchName=refs/heads/{defaultBranch}&statusFilter=completed&deletedFilter=excludeDeleted
    &queryOrder=startTimeDescending&minTime={since}&maxTime={until}&$top=100[&continuationToken={token}]
```

- `defaultBranch` is `query.DefaultBranch` (Spec 048 §5.1 read and validated it), escaped. `since` and `until` are written `yyyy-MM-ddTHH:mm:ss.fffZ` (UTC). With `startTimeDescending`, `minTime` and `maxTime` filter by start time *(expected; §10 check 6)*.
- Paging: the next page's token is the `x-ms-continuationtoken` response header, sent back escaped; no header ends the listing, and so does the first build that started before `since` (the order is by start, so nothing older can follow). A token equal to the previous one is `Unreachable` ("the build listing doesn't advance"), so a server bug can't loop.
- Newest first, as Spec 052 §7.1 asks; the source never reorders.

Each build is checked again on the client, since a filter the server ignores must not widen the import. A build is **listed** only when all hold; otherwise it is dropped silently (these are runs Spec 052 §5.1 says a source never lists):

| Field | Rule |
|---|---|
| `status` | `completed` (ignoring case). |
| `result` | not `canceled`: `record` doesn't run in a cancelled build (Spec 052 §5.1). `failed` and `partiallySucceeded` are listed. |
| `reason` (ignoring case) | `individualCI`, `batchedCI` → `Push`; `schedule` → `Scheduled`; `manual` → `Manual` (Spec 008 §4's `BUILD_REASON` table). Anything else (`pullRequest`, `resourceTrigger`, `buildCompletion`, …) is a build `record` never writes from. |
| `sourceBranch` | exactly `refs/heads/<defaultBranch>` (ordinal). |
| `repository.id` | equal to §4.1's id (ignoring case), `repository.type` `TfsGit` (ignoring case). |
| `id` | a positive integer. |
| `startTime` | absent, or in `[since, until)`. The server's `minTime` and `maxTime` are a saving, not the rule: a build outside the range never reaches core, where Spec 052 §5.1 would count it as `invalid`. |

`BackfillRun` per listed build:

| Field | From |
|---|---|
| `Run.Provider`, `Run.Repository` | `AzureDevOps`, `context.Repository` (the filter guarantees it is this repository) |
| `Run.RunId` | `id`, invariant digits (Spec 008 §4: `BUILD_BUILDID`) |
| `Run.RunAttempt` | `null` (unused, Spec 052 §7.1) |
| `Run.CommitSha` | `sourceVersion`, as given (Spec 008 §4: `BUILD_SOURCEVERSION`); Spec 052 §5.1 checks its shape |
| `Run.Branch` | `query.DefaultBranch`; `Run.PullRequest` `null` |
| `Event` | from `reason`, above |
| `RunStartedAt` | `startTime`; absent → `null`. Live, `record` reads `SYSTEM_PIPELINESTARTTIME` first and this field only without it (Spec 048 §4.1). The two differ: the variable is close to each job's start, and a retry resets this field; check 8 (§10) records by how much |
| `SourceId` | `id` |

The source keeps `definition.name` per build id from the listing (§5.4 needs it); core reads the listing whole before asking for jobs (Spec 052 §4.7).

## 5. Jobs (`ListJobsAsync`)

### 5.1 Test runs

```
GET {runProject}/_apis/test/runs?buildUri=vstfs:///Build/Build/{buildId}&includeRunDetails=true&$top=100&$skip={n}
```

`$skip` grows by the number of entries the page returned until a page is empty (a server that caps `$top` lower still pages fully); a test run id seen twice is read once. Check 9 (§10) confirms that the order is stable across pages. `buildUri` is escaped. A test run is **kept** when all hold:

- `isAutomated` is `true`;
- `build.id` equals the build's id (a guard, as §4.2);
- `state` is `Completed` or `NeedsInvestigation` (ignoring case). `InProgress`, `NotStarted`, `Waiting` and `Aborted` runs were cut short; their files may be missing or partial;
- `pipelineReference` has a non-blank `stageReference.stageName`, `phaseReference.phaseName` and `jobReference.jobName`, and `jobReference.attempt` ≥ 1 *(expected on YAML pipelines; §10 check 1)*.

A test run without a `pipelineReference` (classic pipelines, Spec 048 §13) can't be attributed to a job, so it is left out (Spec 052 §7.2: never guessed) and counted in the `Reason` of each job of the build. Its results would otherwise land under another job's key.

No test run kept → the build has no job: an empty list, and no timeline call. Core counts it "without results" (Spec 052 §4.7 step 8), so a rerun spends one call on it.

### 5.2 Grouping

Kept test runs are grouped by `(stageName, phaseName, jobName, attempt)` (names ordinal). One group is one `BackfillJob`. A test run is published by the job that ran the publish step, so a pipeline that publishes in another job than the one that ran the tests gets that job's key; `record` in the test job would key them by the test job. Accepted (§15).

### 5.3 Timeline

`GET {runProject}/_apis/build/builds/{buildId}/timeline` (Spec 048 §4.1's call). For each group, the **job record** is the record with `type` `Job` whose `identifier` is `<stageName>.<phaseName>.<jobName>` (ordinal) *(expected: the form "consistent across attempts" Microsoft documents; §10 check 2)*:

- its `attempt` equals the group's → that record;
- else an entry of its `previousAttempts` with that `attempt` → `GET {runProject}/_apis/build/builds/{buildId}/timeline/{timelineId}` (once per `timelineId`, a GUID), and the record there whose `id` is the entry's `recordId`;
- none, or two records with that identifier → no job record: the build is skipped as **permanent** (below), "job not found in the timeline". Without the record the job start and the slice position (§5.4) are unknown, and a guessed key would land for good.

From the job record: `startTime` → `JobStartedAt` (Spec 048 §4: the live job start comes from the same record); `workerName` → `Runner.Name`. A record without `startTime` gives `JobStartedAt` `null`, and the run file's start falls back to the build's start (Spec 006 §5.1).

The build is never written without its timeline: the slice count (§5.4) and the job starts would then be wrong, and a run lands only once (Spec 052 §5.2), so nothing would correct it. A failure of the test-run listing, the timeline or an earlier attempt's timeline is handled by kind:

- **Transient** (a 5xx, timeout or network error after §7's retry, a rate limit): thrown as Spec 052 §7.2 says for a listing call (`Unreachable`, `RateLimited`), so the walk stops and a rerun continues.
- **Refused token** (§7): `Denied`, XPD079 and exit 2 (Spec 052 §5.3); no rerun fixes it.
- **Permanent for this build** (a 404, a body over 8 MiB, a body that doesn't parse or lacks the fields this spec reads): the build alone is skipped with XPD080 (an exception to Spec 052 §7.2 and §7.4's `Unreachable` for listings, added there). `ListJobsAsync` returns the test-run groups it has (or, when the test-run listing itself failed, one job with `JobAttempt` `1` and no identity) marked broken (§5.5), and `FetchAsync` returns `Failed` with the reason for them without a call. Core then skips the whole run (Spec 052 §4.7 step 5) and the walk goes on, so one broken old build never blocks the newer ones. A rerun tries it again.

### 5.4 Job identity

`EnvironmentCapture.ReadJob(CiProvider.AzureDevOps, variables)` (Spec 024 §5.3) over this map, so the source applies the live rules exactly:

| Variable | Value |
|---|---|
| `BUILD_DEFINITIONNAME` | the build's `definition.name` (§4.2) |
| `SYSTEM_STAGENAME`, `SYSTEM_PHASENAME`, `SYSTEM_JOBNAME` | `stageName`, `phaseName`, `jobName` |
| `SYSTEM_JOBPOSITIONINPHASE`, `SYSTEM_TOTALJOBSINPHASE` | from the timeline (always loaded here, §5.3): the job's 1-based position among the distinct `identifier`s of `Job` records under `<stageName>.<phaseName>.`, sorted by their `order`, and their count *(expected to equal the variables; check 2)*. Never parsed from the job name, so a matrix leg someone named `Job2` keeps its leg exactly when it would live. |

`RunnerFacts(Os: null, Arch: null, Image: null, Pool: null, Tags: null, Type: null, Name: workerName)`. The name is information only and never reaches history (Spec 001 §3.9); Spec 023 §5.1 uses it to keep two same-key legs apart.

### 5.5 `BackfillJob`

| Field | From |
|---|---|
| `RunAttempt` | `null` |
| `JobAttempt` | `jobReference.attempt`, invariant (Spec 008 §4: `SYSTEM_JOBATTEMPT`) |
| `JobStartedAt` | §5.3 |
| `Job`, `Runner` | §5.4 |
| `KeyIsExact` | `false`, always (§8) |
| `SourceId` | `<buildId>:<n>`, `n` the job's index in this build's list. The source keeps a table per build in memory: each job's test run ids (ascending), the test runs §5.1 left out, and a broken reason when §5.3 skipped the build. `FetchAsync` reads only that table; core keeps the source for the whole walk. |

Jobs are returned in start order (Spec 052 §7.1): `JobStartedAt` ascending, `null` last, then stage, phase and job name (ordinal), then attempt.

## 6. Fetch (`FetchAsync`)

For each test run of the job, ids ascending:

1. `GET {runProject}/_apis/test/Runs/{testRunId}/attachments` → the **result attachments**: `attachmentType` anything but `codeCoverage` and `consoleLog` (ignoring case; the agent may upload a TRX as `tmiTestRunSummary` or `generalAttachment`, check 3), `fileName` ending `.trx` or `.xml` (ignoring case), `id` a positive integer. Sorted by `id`.
2. Each one: `GET {runProject}/_apis/test/Runs/{testRunId}/attachments/{attachmentId}`, read as a stream (Spec 052 §7.4's 5 min) into `<directory>/<testRunId>-<attachmentId>.trx` or `.xml`. The attachment's own `fileName` is never a path: it is untrusted, and the id-based name is deterministic. Bytes are counted and hashed (SHA-256) as they are written.
3. **One file once.** A file whose bytes equal a file already in the job's directory is deleted. A job that publishes one TRX twice (`DotNetCoreCLI@2 test` publishes its own, and a `PublishTestResults@2` over `**/*.trx` publishes it again) creates two test runs with the same attachment; `record`, reading the disk, sees the file once. The first in test run and attachment id order is kept.

Core's walk (Spec 023 §4.2.1, §4.3) then imports what it recognizes; a `.xml` that isn't JUnit (an NUnit or xUnit report) is skipped by the walk, as `record` would skip it.

Returned states:

| Case | `BackfillFetch` |
|---|---|
| Every test run has a result attachment, and the files are written | `Fetched`. `Reason` names duplicates removed and test runs §5.1 left out. |
| A test run of the job has no result attachment | `NoResults`, "test run <id> has no TRX or JUnit file attached (`publishRunAttachments: false`?)", the directory emptied. Decided from the attachment listings before any download. A job is imported whole or not at all: its other files would make it look as if the missing tests didn't run, and a run lands only once. |
| A result attachment over 256 MiB (`size` in the listing, or counted) or the job's files over 1 GiB | `NoResults` with that reason, and the directory emptied: the limit won't change, so a retry would fail the same way. The rest of the build is still imported. |
| A test run's listing or one of its attachments answers 404 | `Expired`, the directory emptied: retention deleted part of the job between the listing and the download, and a job is imported whole or not at all, so it never lands with part of its tests missing. The rest of the build is still imported. |
| Any other failure after the retry (§7) | `Failed`: the build is retried next time (Spec 052 §4.7 step 5). |

Thrown (`BackfillSourceException`, Spec 052 §5.3): `Denied` for a refused token (a `401`, `403`, `203`, or a `text/html` body on a `2xx`), `RateLimited` (§7), and `Unreachable` for a redirect on an attachment listing or download, and for an API version the server refuses (§7).

A job's files are complete or the job is not `Fetched`: a failed download empties the directory before returning `Failed`.

## 7. Requests

Through Spec 052 §7.4's client (no redirects, 30 s per request, 5 min per download, 8 MiB per JSON body, one line per request in the verbose log) and Spec 048 §7's `AzureDevOpsApi.Request`: `Accept: application/json` (downloads: `application/octet-stream`), `User-Agent`, and the credential as `Bearer` (JWT form) or `Basic` with an empty user (a PAT). One request at a time.

- **Refused token.** `401`, `403`, `203`, or a `text/html` body on a `2xx` of a call that should return JSON or bytes → `BackfillSourceException(Denied)`. An HTML error page on a `5xx` (a proxy or server error) is a server failure, retried as below, never `Denied`. XPD079's permission text: "map `SYSTEM_ACCESSTOKEN` into the backfill step; the build service needs \"View builds\" and \"View test runs\" on the project and \"Read\" on the repository".
- **Redirects.** A `3xx` on a listing call is `Unreachable` ("unexpected redirect"). A `3xx` on a test attachment listing or download stops the walk too (`Unreachable`, "Azure DevOps served a test attachment by redirect, which Xping doesn't follow for Azure DevOps (Spec 052 O1)"), instead of failing every remaining build one by one (an exception to Spec 052 §7.2's `Failed`, added there). Microsoft documents both attachment calls as `200` with the body on the collection URI, so none is expected (§10 check 3).
- **Rate limits.** Azure DevOps throttles by delaying responses and, past its limit, answers `429` with `Retry-After` (and `X-RateLimit-Reset`, epoch seconds). Spec 052 §7.2's rule: one retry on 429 or 5xx, waiting the reset when one is given and it is 60 s or less, or 1 s when none is given; a reset over 60 s, or a 429 after the retry → `RateLimited` with the reset time. `X-RateLimit-Remaining: 0` on a success is ignored.
- **Server versions.** A `400` naming the API version (Azure DevOps Server older than 2022.1, or a call this server serves only as preview) on any call is `Unreachable` with "this Azure DevOps Server doesn't support API version 7.1". It stops the walk (XPD081); a rerun fails the same way, which the message makes plain.

**Calls.** One repository call; one build page per 100 builds; per build with results: one test-run page per 100 test runs, one timeline (plus one per earlier attempt of a retried job), and per test run one attachment listing and one download per result file. A build without automated test runs costs one call.

## 8. What the API can rebuild

Spec 052 §6 asks each source which key parts it can read. On Azure DevOps the job's identity comes back exactly; the runner class doesn't:

| Part (Spec 024 §4.2, §5.3) | Live (`record`) | Backfill |
|---|---|---|
| `runnerClass.os`, `.arch` | `AGENT_OS`, `AGENT_OSARCHITECTURE` | — (no API gives a past job's agent OS or architecture) |
| `runnerClass.image` | `ImageOS` | — |
| `runnerClass.pool` | † (Spec 048 §3.3) | — (see below) |
| `job.name` | `BUILD_DEFINITIONNAME:SYSTEM_STAGENAME:SYSTEM_PHASENAME` | `definition.name` (today's, §15) and the test run's `pipelineReference` |
| `job.matrixLeg` | `SYSTEM_JOBNAME` and the parallel-slice rule | `jobName`, the slice count from the timeline (§5.4) |
| `runner.name` (not in the key) | `AGENT_NAME` | `workerName` |

So `record` writes `windows-x64/image:win22/job:CI:Test/leg:windows_net8` and backfill writes `job:CI:Test/leg:windows_net8` for the same job. `KeyIsExact` is always `false`, and every Azure DevOps backfill ends with one XPD083. These run files feed cross-environment comparisons and `stats` (Spec 052 §6), not the per-environment baseline a PR check looks up. Open point O1.

If Spec 048 §3.3 makes the pool a key part, this source can't match it either: a timeline record carries a `queueId`, but reading the queue needs project-level agent-queue permission the build service may not have, and the queue's pool today may not be the pool then. It stays absent.

## 9. Recorded fixtures

`samples/providers/azure-devops/backfill/<name>.json`, Spec 047 §8's format, recorded with `curl -sS -D` by a `record-backfill.yml` pipeline in a throwaway organization set up as Spec 048 §3.1 says (that organization, before it is deleted, or a new one), and scrubbed by Spec 048 §3.2's `scrub.sh` with one GUID map per scrubber run. The recorded builds run the test project's sample tests (one failing, one skipped, one parameterized, one multi-targeted for `net8.0` and `net9.0`) with:

| Build | Publishes through | Tests |
|---|---|---|
| `plain` | `DotNetCoreCLI@2 test` (TRX attached) | basic mapping |
| `junit` | `PublishTestResults@2`, `testResultsFormat: JUnit`, `mergeTestResults: true` over two files | two attachments, one test run |
| `vstest` | `VSTest@2` on a Windows agent | the task's own publish |
| `no-attachments` | `PublishTestResults@2` with `publishRunAttachments: false` | `NoResults` |
| `double-publish` | `DotNetCoreCLI@2 test` and a `PublishTestResults@2` over the same TRX | one file kept |
| `matrix`, `parallel` | a two-leg matrix and `parallel: 2` | legs, slices dropped |
| `retry` | a job failed on purpose, then retried | `previousAttempts`, two jobs |
| `no-stages` | the `plain` pipeline without `stages:` | `__default` |
| `manual`, `schedule`, `pr` | queued by hand, a cron, a PR build | `Manual`, `Scheduled`; the PR build is never listed |

Recorded responses: the repository, two pages of builds (with a continuation header), each build's test runs, timelines (and the retried job's earlier timeline), attachment listings and attachment bodies (stored as files next to the JSON, the body's bytes as served). Hand-written and marked so: `rate-limited` (429), `sign-in` (`203` HTML), `redirect` (a `302` on an attachment), `test-run-without-pipeline` (a test run with no `pipelineReference`), `server-2020` (`400` on API version).

Each recorded build's job also uploads the result files it produced as a pipeline artifact, and its own `SYSTEM_STAGENAME`, `SYSTEM_PHASENAME`, `SYSTEM_JOBNAME`, `SYSTEM_JOBATTEMPT`, `SYSTEM_JOBID`, `SYSTEM_JOBPOSITIONINPHASE`, `SYSTEM_TOTALJOBSINPHASE` and `SYSTEM_PIPELINESTARTTIME` to `<build>/<job>.env`: the tests compare backfill's values with what `record` would read in that job (§12).

Result files are scrubbed too: TRX `computerName`, `runUser`, `TestRun name` and machine paths, JUnit `hostname`, by the names file and Spec 048 §3.2's agent rules. `TheFixturesAreScrubbed` (Spec 048 §3.4) covers this folder.

## 10. Real-run checks

Done once while recording (phase 1). Each result is written into this spec (§16) and, where it changes a rule, the rule is changed in the same PR.

| # | Check | If it fails |
|---|---|---|
| 1 | `test/runs?buildUri=…&includeRunDetails=true` returns `pipelineReference` whose names and attempt equal the job's `SYSTEM_STAGENAME`, `SYSTEM_PHASENAME`, `SYSTEM_JOBNAME`, `SYSTEM_JOBATTEMPT`, for every build of §9 | Without `pipelineReference` in the listing: `GET test/runs/{id}` per test run. Names that differ from the variables: map them, or the key is wrong and the source is not built |
| 2 | The job record's `identifier` is `<stage>.<phase>.<job>`, the same on every attempt; `previousAttempts` lists the retried job's first attempt; the position by `order` and the count of §5.4 equal `SYSTEM_JOBPOSITIONINPHASE` and `SYSTEM_TOTALJOBSINPHASE` on the `matrix` and `parallel` builds | Match by the parent chain (`Job` → `Phase` → `Stage`) with whatever field holds the YAML name |
| 3 | Attachment listing and download answer `200` at `api-version=7.1` with the file's bytes, no redirect, byte-identical to the file the job wrote; which tasks attach which files, with which `attachmentType` | A redirect: §7 stops; a follow-up spec names Azure DevOps' documented storage host under Spec 052 O1's rule (decided 2026-12-03), as Spec 054 §7.1 does for gitlab.com. Files not attached by a task: listed in the docs as unsupported |
| 4 | Importing the downloaded files gives the same identity keys, failure signatures and targets as `record` gets from the job's own files | A difference is a bug here, never accepted |
| 5 | The default build service token, with "Limit job authorization scope to current project" on, can make every call | The permission text (§7) and the docs name what to grant |
| 6 | `minTime` and `maxTime` filter by start with `startTimeDescending`; the continuation header pages | Filter on the client only, which §4.2 already does, and page until a build starts before `since` |
| 7 | Default retention of builds and of automated test results on a new project | §15's numbers |
| 8 | How far `SYSTEM_PIPELINESTARTTIME` is from the build's `startTime` on a build with several jobs and on a retried one (they differ, Spec 048 §4) | Backfilled and recorded files of one build carry different run starts; recorded here, and Spec 048 §4.1's fallback gets the same note |
| 9 | Test-run paging with `$top=100`: the cap the server applies, and that `$skip` pages are in a stable order | Page by `$top` the server returns; a run whose listing changes order between pages is read twice and compared |

## 11. C# API

```csharp
// Xping.Providers.AzureDevOps/Backfill
internal sealed class AzureDevOpsBackfillSource(ProviderContext context, VcsCredential token, HttpClient http, TimeProvider time)
    : IBackfillSource;   // §4–§7

// Pure parts, unit-tested without IO.
internal static class AzureDevOpsBackfillRules
{
    public static RunEvent? Event(string? buildReason);                                   // §4.2
    public static bool IsListed(BuildRow build, string repositoryId, string defaultBranch, DateTimeOffset since, DateTimeOffset until);   // §4.2's rows
    public static bool IsKept(TestRunRow testRun, int buildId);                           // §5.1
    public static IReadOnlyDictionary<string, string> JobVariables(string definitionName, PipelineReferenceRow reference, int positionInPhase, int jobsInPhase);   // §5.4
    public static bool IsResultAttachment(AttachmentRow attachment);                      // §6
}

public sealed class AzureDevOpsAdapter : ICiProviderAdapter
{
    public BackfillSourceResult CreateBackfillSource(ProviderContext context, ProviderSecrets secrets, HttpClient http, TimeProvider time, BackfillSourceOptions options);   // §3; no longer NotBuilt
}
```

`BuildRow`, `TestRunRow`, `PipelineReferenceRow` and `AttachmentRow` are internal records read with `System.Text.Json` from the fields this spec names; unknown fields are ignored.

## 12. Tests

`Xping.Providers.AzureDevOps.Tests/Backfill`, over §9's recordings with Spec 048 §8's fake handler (fails on any request it has no file for) and a fake `TimeProvider`:

- Breakdown acceptance: `RecordedResponsesMapToTheExpectedSessions` (theory over §9's builds): the source's runs, jobs and fetched files, imported by core's `ResultReader` with Spec 052 §6's environment, equal `expected/<build>.json` / `BackfillAndRecordGiveTheSameTestKeys` (the files the job wrote, imported with the job's `.env` values as `record` would, give the same identity keys, signatures and targets; only the environment key differs, §8).
- Runs: `OnlyCompletedDefaultBranchBuildsOfThisRepositoryAreListed` / `CancelledAndPullRequestBuildsAreNotListed` / `ReasonsMapToEvents` / `BuildsArePagedByTheContinuationHeader` / `AContinuationThatDoesNotAdvanceIsUnreachable` / `TheListingIsNewestFirst` / `ABuildInTheSettleTimeIsDroppedAndPagingGoesOn` / `ABuildBeforeSinceEndsPaging` / `RunValuesAreWhatALiveJobReads` (against the `.env` files) / `ABuildWithoutAStartHasNoRunStart`.
- Jobs: `TestRunsAreGroupedByJobAttempt` / `ARetriedJobGivesTwoJobsWithTheirOwnStarts` (previous-attempt timeline) / `MatrixLegsAndParallelSlicesFollowSpec024` / `ANoStagesPipelineDropsDefault` / `ATestRunWithoutAPipelineReferenceIsLeftOut` / `AnAbortedTestRunIsLeftOut` / `ABuildWithoutTestRunsHasNoJobsAndNoTimelineCall` / `AJobMissingFromTheTimelineSkipsOnlyThatBuild` / `ATransientTimelineFailureStopsTheWalk` / `APermanentTimelineFailureSkipsOnlyThatBuild` / `AMatrixLegNamedJob2KeepsItsLeg` / `TestRunsArePagedUntilAnEmptyPage` / `KeyIsNeverExact`.
- Fetch: `ResultAttachmentsAreDownloadedUnderIdNames` / `AFilePublishedTwiceIsImportedOnce` / `ADeletedTestRunExpiresTheWholeJob` / `CoverageAndConsoleLogsAreNotDownloaded` / `ATrxOfAnyOtherAttachmentTypeIsDownloaded` / `AHostileAttachmentNameIsNeverAPath` (`../../x.trx`) / `NoResultAttachmentIsNoResultsWithoutADownload` / `ATestRunWithoutFilesMakesTheWholeJobNoResults` / `AnOversizedAttachmentIsNoResults` / `ATruncatedDownloadEmptiesTheDirectoryAndFails` / `AJobWhoseOnlyTestRunWasDeletedIsExpired` / `TheSameResponsesWriteTheSameBytes`.
- Requests: `OnlyTheCollectionUriIsCalled` / `ARedirectOnADownloadStopsTheWalk` / `TheSignInPageIsDenied` / `A429IsRetriedOnceThenRateLimited` / `ALongRetryAfterIsRateLimitedWithItsResetTime` / `AnOldServerIsUnreachableWithItsReason` / `ARepositoryThatAnswers404IsDenied` / `TheTokenIsNeverInAMessage`.
- Adapter: `GitHubOptionsAreOptionNotSupported` / `ARepoOffAzureReposIsUnsupported` / `NoTokenNamesTheVariableAndPermissions` / `AnOddRepositoryNameIsUnsupported`.

`Xping.Cli.IntegrationTests/Backfill`: `AnAzureDevOpsBackfillEndToEnd`: Spec 052 §12.2's harness with this source over the recordings (not the fake source), the `retry` and `matrix` builds: run files with `backfilled: true`, one per job attempt, and one XPD083. No network.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Providers.AzureDevOps/Backfill` | New: `AzureDevOpsBackfillSource`, `AzureDevOpsBackfillRules`, the row records. |
| `Xping.Providers.AzureDevOps/AzureDevOpsAdapter.cs` | `CreateBackfillSource` returns the source (§3). |
| `samples/providers/azure-devops/backfill/` | §9's recordings, the recorder pipeline, expected sessions; a row in `samples/README.md`. |
| `tests/Xping.Providers.AzureDevOps.Tests/Backfill`, `tests/Xping.Cli.IntegrationTests/Backfill` | §12. |
| `docs/reference/history.md` | The Azure DevOps backfill job (Spec 052 §9): `SYSTEM_ACCESSTOKEN` mapped, the permissions of §7, `publishRunAttachments` left on, the coarser keys (§8). |

No new package: `System.Text.Json` is in the BCL.

### Out of scope

- Builds of repositories outside Azure Repos (§3), classic (designer) pipelines (§5.1), release pipelines.
- Builds of this repository by pipelines in other projects: the build listing is per project, and "Limit job authorization scope to current project" hides them. The docs say to run backfill in the project of the pipelines that run `record`.
- Results published without their files (§14, open point O2), and formats Spec 023 doesn't read (NUnit XML, xUnit XML, CTest).
- A pipeline filter option. Every pipeline is its own key, so mixing is impossible; add `--pipeline` later if teams ask.

## 14. Decisions

| Question | Decision |
|---|---|
| Results from the results API or from the attached files | The files (§6). Same importers, same identity keys, signatures and targets as `record`; the API's stack trace is cut at 1 000 characters and its test storage has no path. Spec 052 §7.2 updated. |
| Results published without files | Not imported (`NoResults`, with a hint). Open point O2. |
| Which job a test run belongs to | Its `pipelineReference` (§5.1). Without one it is left out, never guessed. |
| Job start | The timeline record of that attempt (§5.3), as Spec 048 reads it live. |
| Job identity | Spec 024's own `ReadJob` over the API's names (§5.4), so the rules can't drift. |
| Runner class | Absent: no API gives it for a past job (§8). Every key is approximate; XPD083. Open point O1. |
| Which builds | Completed, not cancelled, `individualCI`/`batchedCI`/`schedule`/`manual`, on the default branch, of this repository, in the pipeline's project (§4.2), checked again on the client. |
| Redirects | None needed: every call is on the collection URI (§7). A redirect on a download stops the walk. Spec 052 O1 (decided 2026-12-03) isn't needed here. |
| Oversized attachments | The job is `NoResults`, not `Failed`: the limit won't change, so a retry can't succeed. |
| New diagnostics | None. Spec 052's cover every outcome. |

## 15. Risks and open points

- **O1. No backfilled Azure DevOps run shares a baseline with `record`'s.** The API gives no past job's OS, architecture or image (§8), so the keys lack the platform and image `record` always has. Backfill then feeds cross-environment comparisons (XP003, XP005) and `stats`, but not the per-environment baselines a PR check reads, which is most of the cold-start value. This is Spec 052 O2 at its sharpest. Recommended: build the source as specified (the data are right, just coarser), and decide in core, in a follow-up to Spec 025, whether a baseline for a key may also count backfilled runs whose key has the same job and leg and no runner class. That fixes it for every provider at once. Alternatives: a user-declared runner class per pipeline as a source option (right only while the pipeline never changed image); reading the OS and image from each job's "Initialize job" log (no architecture, and the log format isn't a contract). Rejected both here.
- **O2. Test runs without attached files.** A team that turned `publishRunAttachments` off gets nothing. Recommended: accept; the hint says how to turn it on, and the default is on. Alternative: write session files from the results API for those test runs, with keys and signatures that may differ from `record`'s (§14), which splits a test's history in two.
- **Redirect question (Spec 051/052 O1).** Not needed by this design (§7); check 3 confirms it.
- **Retention.** Builds and automated test results are deleted by the project's retention settings (check 7 records the defaults); backfill gives at most what is left. A build whose test runs were deleted reads as "without results".
- **Pipeline renamed.** `definition.name` is today's name; a job recorded under the old name has another key. Same as a rename after adoption (Spec 024 §5.3).
- **Classic pipelines look empty.** Their test runs have no `pipelineReference`, so their builds have no jobs and read as "without results", with no reason in the summary: the source contract has no per-build message. The docs' backfill section says classic pipelines aren't supported.
- **Publish in another job.** Results get the key of the job that published them (§5.2). `record` runs in the test job, so the keys differ; rare in practice (publishing goes with the test step).
- **API cost.** Azure DevOps throttles by load, not by a fixed count. A year of a busy pipeline is thousands of calls; Spec 052's clean stop and rerun covers it.
- **Undocumented shapes.** `identifier`'s form and `pipelineReference` in the listing are checks 1 and 2. If either fails, the fallback in §10 applies before this spec is built.

## 16. Results

Filled in by phase 1 (§10). Until then every check is open.

## 17. Conflicts found while writing this spec

- **Spec 052 §7.2** said this source writes session files from the API's result data. It downloads the published files instead (§14). Updated, with the exception that a redirect on an attachment call stops the walk (§7) instead of failing one job. §7.2 and §7.4 also gain: a source may skip one run for a listing failure that is permanent for that run (Spec 053 §5.3), and `Denied` covers a provider's other refusal forms (Azure DevOps' `203` sign-in page, a `text/html` body, a 404 that hides a resource).
- **The breakdown's scope** ("read test runs/results, map to sessions") is updated to the same, with this spec's link.
- **Breakdown dependencies** missed 020, 021, 023 and 024. Updated.

## 18. Implementation phases

Built on `feat/spec-053-azure-devops-backfill` off `main`, one branch per phase (`phase/spec-053-azure-devops-backfill/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Recordings | `1-recordings` | §9, §10, §16; rule changes the checks force | `TheFixturesAreScrubbed` over the new folder | — (Spec 048 phase 1 [recorder, scrubber]) |
| 2. Source | `2-source` | §3–§8, §11, §13 | the rest of §12 | 1 (Spec 052 phase 1 [contract] and 2 [for the end-to-end test]; Spec 048 phase 2 [`AzureDevOpsApi.Request`]; Spec 024) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, and §16 has a result for every check in §10.
