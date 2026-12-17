---
spec: "054"
status: ready
depends_on: ["020", "023", "024", "049", "052"]
---

# Spec 054: Backfill Source — GitLab JUnit Reports

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-054-backfill-source--gitlab-junit-reports). This file says exactly what to build.
> Contract: `GitLabBackfillSource` (internal) behind Spec 052 §7's `IBackfillSource`, returned by `GitLabAdapter.CreateBackfillSource`; `GitLabReportDownload` (internal), which follows gitlab.com's one storage redirect (§7.1); `BackfillArchive.ExtractGzipAsync` (Spec 052 §7.3, added here). Recorded fixtures in `samples/providers/gitlab/backfill/`. Projects: `Xping.Providers.GitLab`, `Xping.Providers.Abstractions` and their tests.
> No new diagnostic, exit code, option, config key, package or public schema. Every failure is one of Spec 052's (XPD079, XPD080, XPD081, XPD083). Only `ApiUrl` is called, plus, on gitlab.com, the one redirect of a report download to GitLab's documented artifact storage, under AGENTS.md's backfill exception (§7.1; O1, decided by the user 2026-12-03). Any other redirect stops the walk (XPD081).

## 1. Summary

Spec 052 built `xping backfill` and left the provider calls to a source per provider. This is the GitLab source. For each past default-branch pipeline it lists the jobs that uploaded a JUnit report (`artifacts:reports:junit`), and downloads each job's **original report file** through the job artifacts API (`file_type=junit`, GitLab 19.4+). Core then imports the files exactly as `record` would (Spec 052 §4.7).

The breakdown offered "JUnit report artifacts or the test report API". The test report API (`GET /pipelines/:id/test_report`) is not used (§14): it merges the jobs of a pipeline into suites by job name, with no job id per test case, so a `parallel` or matrix job's legs can't be told apart and a retried job's attempts are folded; and it returns parsed fields only (no suite name, so no assembly or target, Spec 020 §5.3), so keys and signatures would differ from `record`'s. The report file gives the same keys as `record`'s import, through the same importer, and belongs to exactly one job attempt.

Rules of thumb, as Specs 049 and 053: **only `ApiUrl` is called, plus gitlab.com's one storage redirect of a report download (§7.1)**; **only values the API or the context gave enter a URL**, shape-checked; **a job the source can't attribute exactly is left out, never guessed**.

## 2. Conventions

As Spec 049 §2: `ApiUrl` is `CI_API_V4_URL` (self-managed relative URL root included), joined as Spec 035 §10 does. Timestamps are ISO 8601 with offset, parsed as Spec 047 §4.2. GitLab's docs as of 2026-12 (GitLab 19.x); cells marked *(expected)* are confirmed by §10's checks.

Terms: a **pipeline** is Spec 052's run (GitLab has no run attempt, Spec 008 §3.1); a **job** is one GitLab job, and a retry is a new job with a new id, so each job is one job attempt (Spec 052 §7.2: the job id is the job attempt); a **report** is the `junit` artifact of one job.

## 3. Creating the source

`GitLabAdapter.CreateBackfillSource(context, secrets, http, time, options)` (Spec 052 §7.1) returns, in this order:

| Case | Result |
|---|---|
| `options` not empty (Spec 055's GitHub options) | `OptionNotSupported` |
| `ApiUrl` unknown, or `Repository` blank | `UnsupportedRepository` with that reason |
| `secrets.Api` (`XPING_GITLAB_TOKEN`) absent | `NoToken`; the permission text is §7's |
| Otherwise | `Available`, a `GitLabBackfillSource` |

`CI_JOB_TOKEN` is never used: its allowed endpoints (GitLab's job token docs) include artifact downloads but not the pipeline or job listings, and Spec 049 §6 keeps it off the API. No call is made here, and no source-specific option is added (Spec 052 §3): one `.gitlab-ci.yml` per project, so every job name is its own key (Spec 024 §5.2).

## 4. Runs (`ListRunsAsync`)

### 4.1 Project

Once, on the first page: `GET /projects/{path}` with `{path}` = `context.Repository` escaped as Spec 035 §10 does (`group%2Fsub%2Fproject`) → `id` (a positive integer; any other shape is `Unreachable`, "unexpected response"). Every later call uses the numeric id. A 404 is `Denied` (Reporter on the project): GitLab answers 404 for a project the token can't see. The response's `permissions` (`project_access` and `group_access`, each `null` or an `access_level`) give the token's role: on a project whose `visibility` is `private`, when either is present and the higher level is below 20 (Reporter), `Denied` at once, since a Guest can list a private project's pipelines and jobs but download none of its reports. On a public or internal project a Guest's downloads work, so the role isn't checked. When `permissions` is absent the role is **unchecked**, which §6's `403` rule uses.

### 4.2 Pipelines

```
GET /projects/{id}/pipelines?ref={defaultBranch}&created_after={since}&created_before={until}
    &order_by=id&sort=desc&per_page=100&page={n}
```

- `defaultBranch` is `query.DefaultBranch`, escaped; `since` and `until` written `yyyy-MM-ddTHH:mm:ss.fffZ` (UTC).
- Child pipelines (`source` `parent_pipeline`) are left out of this listing by default (GitLab's docs), as `record` never writes from them (Spec 049 §4.1).
- Paging by `page` (offset): the next page is the `X-Next-Page` response header; an empty header or an empty page ends the listing, and so does the first pipeline created before `since`. A page number that doesn't advance is `Unreachable` ("the pipeline listing doesn't advance"). No status filter is sent, so the set the pages cut depends on `ref` and creation time alone: `created_before` is in the past (Spec 052 §4.6's settle time), and a status that changes during the walk (a job retried in an old pipeline) can't move a pipeline in or out of the set and shift the offset pages. Status is filtered on the client (below). A pipeline deleted during the walk (by hand, or GitLab's pipeline cleanup) still shifts the later pages by one, so one pipeline can be missed; a rerun lists it, as Spec 052 §5.3's resume does for any skipped run. A pipeline id seen twice is read once.
- Newest first: ids are assigned at creation, so `id` descending is `created_at` descending *(expected; §10 check 6)*. The source never reorders.

Each pipeline is checked again on the client, since a filter the server ignores must not widen the import. A pipeline is **listed** only when all hold; otherwise it is dropped silently (runs Spec 052 §5.1 says a source never lists):

| Field | Rule |
|---|---|
| `status` | `success`, `failed` or `manual`. `manual` is a pipeline blocked on a manual job that isn't allowed to fail (a deploy gate on the default branch, often never clicked). It is imported only when nothing but manual jobs is left to run (§5.1), so a gate before a later test stage or `record` leaves the pipeline to `record` once someone clicks it. `canceled`, `canceling`, `skipped` and every running or pending status are dropped: `record` doesn't run in a cancelled pipeline (Spec 052 §5.1). |
| `source` | `push` → `Push`; `schedule` → `Scheduled`; `web`, `api`, `trigger` → `Manual` (Spec 008 §3.2's table). Anything else (`merge_request_event`, `parent_pipeline`, `pipeline`, `external`, `chat`, …) is a pipeline `record` never writes from. |
| `ref` | exactly `defaultBranch` (ordinal). A tag pipeline with a tag of the same name is caught later (§5.1). |
| `project_id` | equal to §4.1's id. |
| `id` | a positive integer. |
| `sha` | as given; Spec 052 §5.1 checks its shape. |
| `created_at` | present and in `[since, until)`. |

`BackfillRun` per listed pipeline:

| Field | From |
|---|---|
| `Run.Provider`, `Run.Repository` | `GitLab`, `context.Repository` |
| `Run.RunId` | `id`, invariant digits (Spec 008 §4: `CI_PIPELINE_ID`) |
| `Run.RunAttempt` | `null` |
| `Run.CommitSha` | `sha` (`CI_COMMIT_SHA`) |
| `Run.Branch` | `query.DefaultBranch`; `Run.PullRequest` `null` |
| `Event` | from `source`, above |
| `RunStartedAt` | `created_at`, as `record` reads `CI_PIPELINE_CREATED_AT` (Spec 049 §5) *(expected equal; check 4)* |
| `SourceId` | `id` |

## 5. Jobs (`ListJobsAsync`)

### 5.1 Listing

```
GET /projects/{id}/pipelines/{pipelineId}/jobs?include_retried=true&per_page=100&page={n}
```

Paged as §4.2 (`X-Next-Page`); a job id seen twice is read once. Retried jobs are included: each attempt is its own job, as it is to `record`, and a failed first attempt is the evidence history needs.

Before any job is kept, the whole listing is read and checked:

- every job's `pipeline.id` equals the pipeline's id (a guard, as §4.2); a mismatch is a listing failure permanent for this pipeline (§5.4);
- **no job has `tag: true`**. A tag pipeline whose tag has the default branch's name passes §4.2's `ref` filter; its jobs say it is a tag (Spec 008 §3.2: `Other`). Such a pipeline returns no jobs.
- for a `manual` pipeline (§4.2): **every job's status is `success`, `failed`, `canceled`, `skipped` or `manual`**. A job still `created`, `pending`, `running`, `scheduled`, `waiting_for_resource` or `preparing` waits behind the gate, so the pipeline hasn't finished (Spec 052 §5.1: no run still in progress); it returns no jobs and a later backfill or its own `record` takes it.

A job is **kept** when all hold:

- `status` is `success` or `failed` (a `failed` job with `allow_failure` too). A `canceled` job's report may be partial;
- `erased_at` is absent;
- `artifacts` has an entry with `file_type` `junit` and `file_format` `gzip`, whose `size` is a positive integer (`0` or absent: no report). The listing decides `NoResults` without a download (Spec 052 §15): a job without a report is not a test job here and is not returned.

No job kept → an empty list. Core counts the pipeline "without results" (Spec 052 §4.7 step 8).

### 5.2 Job identity

`EnvironmentCapture.ReadJob(CiProvider.GitLab, variables)` (Spec 024 §5.2), so the source applies the live rules exactly, over:

| Variable | Value |
|---|---|
| `CI_JOB_NAME` | the job's `name` |
| `CI_NODE_INDEX`, `CI_NODE_TOTAL` | `i` and `n` when the name ends with ` i/n` (`1 ≤ i ≤ n`, both invariant digits) and the pipeline's listing (every job, any status or attempt) holds a job named `<base> k/n` for every `k` from 1 to `n`, with the same `stage`; otherwise not set |

The API has no `CI_NODE_*`. A complete set of ` k/n` names is what `parallel: n` produces, so its suffix is dropped as it would be live. A team that named `n` jobs `build 1/2`, `build 2/2` by hand without `parallel` has them read as one job here, though `record` keeps them apart (Spec 024 §5.2); the key is then coarser, never another job's. An incomplete set keeps its names. Matrix names (`rspec: [2.7, mysql]`) need no variable.

`RunnerFacts(Os: null, Arch: null, Image: null, Pool: null, Tags: null, Type: null, Name: runner.description)`, `runner.description` blank or absent → `null`. The name is information only (Spec 001 §3.9); Spec 023 §5.1 uses it to keep two same-key legs apart. The job's `tag_list` is the job's requested tags, which Spec 024 §4.2 keeps out of the key; `runner_manager.platform` and `.architecture` are the runner manager's, which Spec 024 §4.2 rejects for the job's architecture (Kubernetes and autoscaling executors). Neither is read.

### 5.3 `BackfillJob`

| Field | From |
|---|---|
| `RunAttempt` | `null` |
| `JobAttempt` | `id`, invariant (Spec 008 §4: `CI_JOB_ID`) |
| `JobStartedAt` | `started_at` (`CI_JOB_STARTED_AT`, Spec 049 §5) *(expected equal; check 4)*; absent → `null` |
| `Job`, `Runner` | §5.2 |
| `KeyIsExact` | `false`, always (§8) |
| `SourceId` | `id`. The source keeps a table per `SourceId`: the report's listed `size`, or the broken reason (§5.4). `FetchAsync` reads only that table. |

Jobs are returned in start order (Spec 052 §7.1): `JobStartedAt` ascending, `null` last, then id ascending.

### 5.4 Listing failures

As Spec 053 §5.3. A transient failure (5xx, timeout, network after §7's retry; a rate limit) is thrown (`Unreachable`, `RateLimited`) and stops the walk; a refused token is `Denied`. A failure **permanent for this pipeline** (a 404 on its jobs, a body over 8 MiB, a body that doesn't parse or lacks the fields this spec reads) skips that pipeline alone: `ListJobsAsync` returns one job with `JobAttempt` `1`, no identity and `SourceId` `broken:<pipelineId>` (never a job id), marked broken, and `FetchAsync` returns `Failed` with the reason without a call, so core skips the run with XPD080 and the walk goes on. A rerun tries it again.

## 6. Fetch (`FetchAsync`)

1. `GET /projects/{id}/jobs/{jobId}/artifacts?file_type=junit`, read as a stream (Spec 052 §7.4's 5 min).
2. The body is written to a temporary file in the job's directory (the 5 min budget covers only this), then read back through a buffered stream. Its first two bytes must be the gzip magic (`1f 8b`); they are peeked, not consumed, so extraction starts at the first member's header. A body starting `PK` (a zip) means the server ignored `file_type` and sent the job's archive: GitLab older than 19.4 (§7).
3. `BackfillArchive.ExtractGzipAsync(stream, directory, $"{jobId}", ct)`, then the temporary file is deleted (§6.1) writes one file per gzip member, `<jobId>-<n>.xml`, `n` from 1 in member order. A member's own file name (the gzip `FNAME` header) is never a path: it is untrusted, and the index name is deterministic. The JUnit importer reads the suite name inside the file, not the file name (Spec 020 §5.3), and derives the session id from the bytes (Spec 001 §7), so a report written twice in one job is read once (Spec 023 §5.1).

The GitLab runner uploads a `junit` report as a gzip stream with one member per matched file *(expected; §10 check 2)*, and GitLab's own parser reads it member by member. Decompressing it as one stream would join the XML documents into one unreadable file.

Core's walk (Spec 023 §4.2.1, §4.3) then imports what it recognizes. A file that isn't JUnit (a team pointing `reports:junit` at another XML) is skipped by the walk with a warning, as `record` would skip it.

| Case | `BackfillFetch` |
|---|---|
| The members are written | `Fetched`. `Reason`: the member count. |
| The listed `size` is over 256 MiB (no download), or `ExtractGzipAsync` refuses with `ArchiveRefusal.Limit` (§6.1) | `NoResults` with that reason, the directory emptied: the limit won't change, so a retry would fail the same way. The rest of the pipeline is still imported. |
| `403` from `ApiUrl` on the download, the role unchecked (§4.1) and no download of this backfill has succeeded yet | Thrown `Denied` (§7's permission text): nothing shows the token can read any report. |
| `403` from `ApiUrl` on the download otherwise | `Failed`, "the job's `artifacts:access` keeps its report from this token (`developer` needs a Developer token; `none` can't be downloaded)". The token's role was checked at §4.1, or another report downloaded, so only this job's report is restricted. `Failed`, not `NoResults`: the run isn't written without this job, so a rerun with a Developer token still imports it whole (Spec 052 §5.2 would skip a run already written). |
| `404`, and `GET /projects/{id}/jobs/{jobId}` (one call) no longer lists a `junit` artifact, or answers `404` | `Expired`, the directory emptied: the report expired or was erased between the listing and the download. |
| `404`, and the job read again still lists its `junit` artifact | `Failed`, "GitLab answered 404 for a report the job lists (a file missing from storage, or GitLab older than 19.4)". One job's answer says nothing certain about the server, so the walk goes on; on an old server every such pipeline is in XPD080 with this reason. |
| The job read after a `404` fails | A `401`, `403` or HTML on a `2xx`: thrown `Denied` (§7). A rate limit: `RateLimited` (Spec 052 §7.2). Anything else (another status, a body that doesn't parse, after §7's retry): `Failed`. |
| `ArchiveRefusal.Corrupt` (bad header, CRC or length mismatch, truncated, empty), or a body that is neither gzip nor zip | `Failed`: the pipeline is retried next time (Spec 052 §4.7 step 5). |
| Any other failure after the retry (§7), a `400` included | `Failed` |

Thrown (`BackfillSourceException`, Spec 052 §5.3): `Denied` for a refused token (§7), `RateLimited` (§7), and `Unreachable` when the download shows the server can't serve reports, since every job would hit it and the walk should stop instead of failing each pipeline:

- a redirect §7.1 doesn't follow (§7.1, O1);
- a zip body (step 2): the server ignored `file_type` and sent the job's archive, which only a server older than 19.4 does (§7).

A job's files are complete or the job is not `Fetched`: any failure empties the directory before returning.

### 6.1 `BackfillArchive.ExtractGzipAsync`

Added to Spec 052 §7.3, beside `ExtractAsync`, with the same limits and result:

```csharp
// Each RFC 1952 member to <directory>/<prefix>-<n>.xml, n from 1. false with a reason when a limit or
// rule is broken; the directory is then emptied.
public static Task<ArchiveExtraction> ExtractGzipAsync(Stream gzip, string directory, string prefix, CancellationToken ct);
```

- At most 256 MiB read from the stream, 10 000 members, 256 MiB per member and 1 GiB in all, counted as bytes are written. `ISIZE` is checked after a member, never trusted before.
- Each member: header per RFC 1952 (`CM` 8; `FEXTRA`, `FNAME`, `FCOMMENT`, `FHCRC` skipped and their contents ignored; reserved flag bits set → refused), raw deflate body, trailer `CRC32` and `ISIZE` checked against the bytes written. A mismatch is a refusal, so a member boundary read wrong can't produce a file.
- `GZipStream` reads concatenated members as one stream and doesn't say where one ends, so the body is inflated with `DeflateStream` over a source that hands it one byte per read, served synchronously from a buffered file stream (§6 step 2): the inflater stops asking at the member's end, and the next byte is the trailer *(the unit tests prove the boundaries on runner-written fixtures, §12)*. Phase 2 measures it on a 256 MiB report; if it is unreliable on a .NET version, or takes more than a minute there, the fallback is a small RFC 1951 inflater in `Xping.Providers.Abstractions` that reads in blocks and knows where each member ends; no package.
- `prefix` is digits only (`ArgumentException` otherwise). Trailing bytes that aren't a member (not `1f 8b`) refuse the stream; an empty stream is a refusal ("no report").

## 7. Requests

Through Spec 052 §7.4's client (no redirects, 30 s per request, 5 min per download, 8 MiB per JSON body, one line per request in the verbose log) and Spec 049 §7's `GitLabApi.Request`: `Accept: application/json` (the download: `*/*`), `User-Agent: xping/<version>`, the token in `PRIVATE-TOKEN`. No `JOB-TOKEN` header. One request at a time.

- **Refused token.** `401`, a `403` on a listing (a download's `403` is §6's), a `404` on §4.1's project call, or a `text/html` body on a `2xx` of a call that should return JSON or bytes (a sign-in page from a proxy) → `BackfillSourceException(Denied)`. An HTML error page on a `5xx` (GitLab's own 502 page during a restart) is a server failure, retried as below, never `Denied`. XPD079's permission text: "set `XPING_GITLAB_TOKEN` in the backfill job to a project access token with the `read_api` scope and at least the Reporter role (Guests can't download artifacts of a private project)".
- **Redirects.** A `3xx` on a listing call is `Unreachable` ("unexpected redirect"). The report download follows one redirect under §7.1's rule, and only there. GitLab documents that downloads on gitlab.com "might redirect through a CDN" (its job artifacts API docs), and that self-managed instances with artifacts in object storage and `proxy_download` off answer a 302 to a pre-signed URL (its object storage docs). Instances with local artifact storage or `proxy_download: true` serve the bytes from `ApiUrl` *(check 1)*.
- **Rate limits.** GitLab answers `429` with `Retry-After` and `RateLimit-Reset` (epoch seconds). Spec 052 §7.2's rule: one retry on 429 or 5xx, waiting the reset when it is 60 s or less, else 1 s when none is given; a longer reset, or a 429 after the retry → `RateLimited` with the reset time. `RateLimit-Remaining` on a success is ignored.
- **Server versions.** `file_type` came in GitLab 19.4; every self-managed version still getting security fixes has it (Spec 049 §13: older ones are out of scope). An older server ignores the parameter (Grape drops unknown parameters) and sends the archive, `Unreachable` with "this GitLab doesn't support downloading JUnit reports (needs 19.4 or later)"; a rerun fails the same way, which the message makes plain. When the job has no archive (`reports:junit` without `artifacts:paths`) it answers `404`, which §6 makes that job's `Failed` with a reason naming 19.4.

**Calls.** One project call; one pipeline page per 100 pipelines; per pipeline one job page per 100 jobs; one download per job with a report (on gitlab.com, one API call and one storage request). A pipeline without reports costs one call; Spec 052 §15 notes that it is listed again by every rerun.

### 7.1 Report download (`GitLabReportDownload`, O1)

GitLab's counterpart of Spec 055 §7.2's `GitHubArtifactDownload`, under the same AGENTS.md exception (O1). It lives in `Xping.Providers.GitLab/Backfill`, is internal, and is used by this source only; the CLI's clients keep `AllowAutoRedirect = false` (Spec 047 §7, Spec 052 §7.4).

1. `GET /projects/{id}/jobs/{jobId}/artifacts?file_type=junit` on `ApiUrl` with §7's headers, through core's client (which doesn't follow the redirect itself).
2. A `200` is the body from `ApiUrl` (local storage, or `proxy_download: true`). A `302` or `307` with one absolute `Location` goes to step 3. Another `3xx` is `Unreachable`; every other status is §6's table.
3. The `Location` is followed **once**, when all hold, else `Unreachable` ("GitLab sent the report to `<host>`, which Xping doesn't download from (Spec 054 O1)"), so the walk stops with XPD081:
   - no user info, and scheme `https` with the default port; or, for `ApiUrl`'s own host, `ApiUrl`'s own scheme and port;
   - the host is `ApiUrl`'s own, which needs no exception; or, only when `ApiUrl`'s host is `gitlab.com`, exactly `cdn.artifacts.gitlab-static.net` (gitlab.com's artifacts CDN, which GitLab announced for artifact downloads in October 2022) or exactly `storage.googleapis.com` (the Cloud Storage host GitLab names for downloads requested from inside Google Cloud, where gitlab.com's hosted runners run) *(check 1)*. No wildcard, no subdomain. A self-managed instance's object storage host (S3, GCS, Azure, MinIO) is its admin's choice and no rule can know it, so a redirect there stops the walk; such an instance needs `proxy_download: true` (§13's docs), as Spec 055 §15 leaves GitHub Enterprise Server's storage.
4. The second request is a new `GET` to that URL with **no `PRIVATE-TOKEN` and no GitLab headers** but `User-Agent`, through the same client, so it follows nothing further: a `3xx` there is `Unreachable`, as above. The URL's query is a signed access token: as in Spec 055 §7.2 step 4, the verbose log line names the method, the host and the status, never the path or query, and the query never reaches a diagnostic or a `Reason`. The class writes that line itself and marks the request with the same `HttpRequestOptions` key, which the client's logging handler reads to skip its own line; `TheSignedQueryNeverReachesALog` covers both.
5. Its body is §6's download: the same temporary file, 256 MiB cap counted as bytes arrive, and 5 min budget.
6. Failures of the second request: on a storage host, `403` (an expired signed link) → steps 1–5 once more; a second `403`, a `404`, a `5xx` after one retry (§7's wait rule), a timeout or a network error → `Failed`. Never `Denied`: no token is sent there. On a redirect to `ApiUrl`'s own host, a `401` or `403` is `Unreachable` ("the server wants a token for report downloads, which Xping doesn't send after a redirect"): every download would hit it, so the walk stops once.

Same caps, timeouts and retry as every other call. Nothing else follows a redirect.

## 8. What the API can rebuild

| Part (Spec 024 §4.2, §5.2) | Live (`record`) | Backfill |
|---|---|---|
| `runnerClass.os`, `.arch` | the process | — (no API gives the job machine's; the runner manager's is not it, §5.2) |
| `runnerClass.image`, `.pool` | — | — |
| `job.name`, `job.matrixLeg` | `CI_JOB_NAME`, `CI_NODE_*` | the job's `name`; the shard suffix by §5.2's complete-set rule |
| `runner.name` (not in the key) | `CI_RUNNER_DESCRIPTION` | `runner.description` |

So `record` writes `linux-x64/job:test` and backfill writes `job:test` for the same job. `KeyIsExact` is always `false` and every GitLab backfill ends with one XPD083. These run files feed cross-environment comparisons (XP003, XP005) and `stats`, not the per-environment baseline a PR check reads: Spec 053 O1, which proposes the core follow-up that fixes it for every provider. Not a new open point here.

## 9. Recorded fixtures

`samples/providers/gitlab/backfill/<name>.json`, Spec 047 §8's format, recorded with `curl -sS -D` by a `record-backfill` job in Spec 049 §3.1's throwaway group (before it is deleted, or a new trial group). No self-managed instance is set up (Spec 049 §13), so self-managed storage setups are unverified; the dropped recording was a CE instance with object storage (MinIO) and `proxy_download: true` so the download is served there. A `read_api` project access token (Reporter) scoped to the environment only that job declares, as Spec 049 §8. Scrubbed by Spec 049 §3.2's `scrub.sh` in the same run. The recorded pipelines run the test project's sample tests (one failing, one skipped, one parameterized, one multi-targeted for `net8.0` and `net9.0`) with JUnit reports:

| Pipeline | Shape | Tests |
|---|---|---|
| `plain` | one test job, `reports: junit` over one file | basic mapping |
| `multi-file` | `reports: junit` over two files (`**/TestResults/*.xml`) | two gzip members, two files |
| `parallel` | a job with `parallel: 3` | the ` i/3` suffix dropped |
| `named-alike` | jobs `build 1/2`, `build 2/2` without `parallel` | §5.2's coarser key |
| `matrix` | `parallel: matrix` of two legs | legs |
| `retry` | a test job failed on purpose, then retried | two jobs, two job attempts |
| `no-report` | a test job without `reports: junit` | no jobs |
| `canceled` | a pipeline cancelled while running | not listed |
| `schedule`, `web`, `api` | a schedule, "Run pipeline", `POST /pipeline` | `Scheduled`, `Manual` |
| `mr`, `tag-main`, `child` | an MR pipeline, a tag named `main`, a `trigger: include:` child | never listed, or no jobs |

Recorded responses: the project, two pages of pipelines (with `X-Next-Page`), each pipeline's jobs, each report (stored as a file next to the JSON, the body's bytes as served), and the gitlab.com download's own answer (`redirect-gitlab-com`: the redirect, scrubbed, and the storage host's bytes as served, whatever check 1 finds). Hand-written and marked so: `redirect-elsewhere` (a `Location` on another host, one on `http`, and a storage host on a self-managed `ApiUrl`), `double-redirect` (a `302` from the storage host), `storage-expired` (a `403` from the storage host, then a fresh link), `rate-limited` (429), `sign-in` (HTML on a 200), `error-page` (HTML on a 502), `old-server-zip` (a zip body), `missing-report` (404 on a download while the job still lists its report), `expired` (404, and the job no longer lists it), `access-developer` (403 on a download), `guest-token` (a project whose `permissions` say Guest), `hostile-gzip` (a member over the limit, a bad CRC, reserved flags, a truncated trailer).

Each recorded job also uploads its own result files and its `CI_PIPELINE_ID`, `CI_PIPELINE_CREATED_AT`, `CI_JOB_ID`, `CI_JOB_NAME`, `CI_JOB_STARTED_AT`, `CI_NODE_INDEX`, `CI_NODE_TOTAL` and `CI_RUNNER_DESCRIPTION` to `<pipeline>/<job>.env`: the tests compare backfill's values with what `record` would read in that job (§12). Result files are scrubbed too: JUnit `hostname` and machine paths, by the names file and Spec 049 §3.2's runner rules. `TheFixturesAreScrubbed` (Spec 049 §3.4) covers this folder.

## 10. Real-run checks

Done once while recording (phase 1). Each result is written into this spec (§16) and, where it changes a rule, the rule is changed in the same PR.

| # | Check | If it fails |
|---|---|---|
| 1 | `jobs/:id/artifacts?file_type=junit`: on gitlab.com, the status and the host it redirects to; self-managed storage setups are not checked (Spec 049 §13) | A gitlab.com storage host outside §7.1's set: the set is changed to the documented host that serves, never widened to a wildcard; a storage host that needs the token: gitlab.com stays unsupported and §15 says so. A `200` from `ApiUrl`: §7.1's gitlab.com hosts are dropped |
| 2 | The report is a gzip stream with one member per file, byte-identical to the files the job wrote; `ExtractGzipAsync` splits it exactly | One member of joined files: split is impossible, so a job's report is imported only when it has one file, and multi-file jobs are `NoResults` with a reason |
| 3 | Importing the downloaded files gives the same identity keys, failure signatures and targets as `record` gets from the job's own files; and, for the template's setup (`xping capture` in the test job, `record --fan-in` in its own job, Spec 040 §7.2), backfilled JUnit tests reach the same history entries as the captured ones once Spec 006 §8.2's aliases carry FQN keys over | A difference in the first is a bug here, never accepted. In the second, run file paths and keys differ by design (Spec 052 §4.7, §5.2); a test that lands in another entry is recorded here and in Spec 052 §15 |
| 4 | `created_at` equals `CI_PIPELINE_CREATED_AT`; `started_at` equals `CI_JOB_STARTED_AT`; `id` equals `CI_JOB_ID`; `runner.description` equals `CI_RUNNER_DESCRIPTION` (same instants after parsing) | Backfilled and recorded files of one pipeline carry different starts; recorded here |
| 5 | `include_retried=true` lists both attempts; the `junit` entry is in `artifacts` while the report exists and gone once it expired or was erased; what `keep latest artifacts` keeps | §5.1 and §15 adjusted |
| 6 | `order_by=id&sort=desc` is newest-created first; `created_after`/`created_before` filter; `X-Next-Page` pages both listings at `per_page=100`; children are not listed | Filter on the client only, which §4.2 already does, and page until a pipeline is created before `since` |
| 7 | A `read_api` Reporter project access token makes every call on a private project; a Guest's download is refused; `CI_JOB_TOKEN` is refused on the listings | The permission text (§7) and the docs name what to grant |
| 8 | A `tag-main` pipeline's jobs have `tag: true`; `ref=main` lists it | If `tag` is absent, `GET /pipelines/:id` (its `tag` field) per listed pipeline, one call each |
| 9 | Rate-limit headers on a 429 from these endpoints on gitlab.com | §7's header list |

## 11. C# API

```csharp
// Xping.Providers.GitLab/Backfill
internal sealed class GitLabBackfillSource(ProviderContext context, VcsCredential token, HttpClient http, TimeProvider time)
    : IBackfillSource;   // §4–§7

internal sealed class GitLabReportDownload(ProviderContext context, VcsCredential token, HttpClient http, TimeProvider time)
{
    // §7.1. Writes at most maxBytes to destination; never logs the redirect URL's query.
    public Task<ReportDownloadResult> DownloadAsync(long projectId, long jobId, Stream destination, long maxBytes, CancellationToken ct);
}

// Pure parts, unit-tested without IO.
internal static class GitLabBackfillRules
{
    public static RunEvent? Event(string? pipelineSource);                                                      // §4.2
    public static bool IsListed(PipelineRow pipeline, long projectId, string defaultBranch, DateTimeOffset since, DateTimeOffset until);   // §4.2's rows
    public static bool IsKept(JobRow job);                                                                    // §5.1
    public static IReadOnlyDictionary<string, string> JobVariables(JobRow job, IReadOnlyList<JobRow> pipelineJobs);   // §5.2
}

public sealed class GitLabAdapter : ICiProviderAdapter
{
    public BackfillSourceResult CreateBackfillSource(ProviderContext context, ProviderSecrets secrets, HttpClient http, TimeProvider time, BackfillSourceOptions options);   // §3; no longer NotBuilt
}
```

`PipelineRow` and `JobRow` are internal records read with `System.Text.Json` from the fields this spec names; unknown fields are ignored. `GitLabAdapter.CreateApi` still returns `NoProviderApi` (Spec 049 §5): the source is not an `IProviderApi`.

## 12. Tests

`Xping.Providers.GitLab.Tests/Backfill`, over §9's recordings with Spec 049 §8's fake handler (fails on any request it has no file for) and a fake `TimeProvider`:

- Breakdown acceptance: `RecordedResponsesMapToTheExpectedSessions` (theory over §9's pipelines): the source's runs, jobs and fetched files, imported by core's `ResultReader` with Spec 052 §6's environment, equal `expected/<pipeline>.json` / `BackfillAndRecordGiveTheSameTestKeys` (the job's own files, imported with its `.env` values as `record` would, give the same identity keys, signatures and targets; only the environment key differs, §8).
- Runs: `OnlyFinishedDefaultBranchPipelinesOfThisProjectAreListed` / `APipelineBlockedOnAManualJobIsListed` / `AStatusChangeDuringTheWalkSkipsNoPipeline` / `AGuestTokenIsDeniedOnAPrivateProject` / `AGuestTokenReadsAPublicProject` / `AManualPipelineWithJobsLeftToRunHasNoJobs` / `CancelledMergeRequestAndChildPipelinesAreNotListed` / `SourcesMapToEvents` / `PipelinesArePagedByTheNextPageHeader` / `APageThatDoesNotAdvanceIsUnreachable` / `TheListingIsNewestFirst` / `APipelineBeforeSinceEndsPaging` / `RunValuesAreWhatALiveJobReads` (against the `.env` files) / `AProjectThatAnswers404IsDenied`.
- Jobs: `RetriedJobsAreTwoJobs` / `AnEmptyReportIsNotAJob` / `ATagPipelineNamedLikeTheDefaultBranchHasNoJobs` / `AJobWithoutAReportIsNotAJob` / `CanceledAndErasedJobsAreLeftOut` / `ACompleteShardSetDropsTheSuffix` / `AnIncompleteShardSetKeepsItsNames` / `JobsNamedAlikeByHandShareAKey` / `MatrixLegsFollowSpec024` / `JobsAreInStartOrder` / `ATransientJobListingFailureStopsTheWalk` / `APermanentJobListingFailureSkipsOnlyThatPipeline` / `KeyIsNeverExact`.
- Fetch: `EachGzipMemberIsOneFile` / `AHostileMemberNameIsNeverAPath` (`FNAME` `../../x.xml`) / `AnOversizedReportIsNoResultsWithoutADownload` / `ADeletedReportIsExpired` / `ACorruptReportFailsAndEmptiesTheDirectory` / `AZipBodyStopsTheWalk` / `A404ForAReportTheJobStillListsFailsOnlyThatRun` / `AFailedJobReadAfterA404Fails` / `ARestrictedReportFailsTheRun` / `AFirstDownload403WithAnUncheckedRoleIsDenied` / `ARevokedTokenOnTheJobReadIsDenied` / `AnEmptyDownloadFails` / `TheSameResponsesWriteTheSameBytes`.
- Download (`GitLabReportDownload`): `TheGitLabComRedirectIsFollowedOnceWithoutTheToken` (the handler records the second request's headers) / theory `ARedirectElsewhereStopsTheWalk` (`http`, another host, a subdomain of an allowed host, a storage host on a self-managed `ApiUrl`, a port, user info) / `ARedirectFromStorageStopsTheWalk` / `AnExpiredLinkIsFetchedAgainOnce` / `AStorage404Fails` / `TheSignedQueryNeverReachesALog` / `ARedirectToTheApiHostNeedsNoException` / `NoListingFollowsARedirect`.
- Requests: `OnlyTheApiUrlAndTheAllowedStorageHostsAreCalled` / `TheSignInPageIsDenied` / `AnHtmlErrorPageIsRetriedNotDenied` / `A429IsRetriedOnceThenRateLimited` / `ALongResetIsRateLimitedWithItsResetTime` / `AnOldServerIsUnreachableWithItsReason` / `TheTokenGoesInPrivateTokenAndNeverInAMessage` / `TheJobTokenIsNeverUsed`.
- Adapter: `GitHubOptionsAreOptionNotSupported` / `NoApiUrlIsUnsupported` / `NoTokenNamesTheVariableAndPermissions`.

`Xping.Providers.Abstractions.Tests/Backfill` (Spec 052 §12.1 gains): `GzipMembersSplitExactly` (runner-written fixtures from §9, and a member whose deflate body ends at a buffer boundary) / theory `AHostileGzipIsRefused` (bad CRC, wrong `ISIZE`, reserved flags, trailing junk, truncated trailer, a member over 256 MiB counted not trusted, too many members) / `ARefusedGzipLeavesTheDirectoryEmpty` / `TheMemberNameIsIgnored`.

`Xping.Cli.IntegrationTests/Backfill`: `AGitLabBackfillEndToEnd`: Spec 052 §12.2's harness with this source over the recordings, the `retry` and `parallel` pipelines: run files with `backfilled: true`, one per job, and one XPD083. No network.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Providers.GitLab/Backfill` | New: `GitLabBackfillSource`, `GitLabReportDownload`, `GitLabBackfillRules`, the row records. |
| `Xping.Providers.GitLab/GitLabAdapter.cs` | `CreateBackfillSource` returns the source (§3). |
| `Xping.Providers.Abstractions/Backfill/BackfillArchive.cs` | `ExtractGzipAsync` (§6.1). |
| `samples/providers/gitlab/backfill/` | §9's recordings, the recorder job, expected sessions; a row in `samples/README.md`. |
| `tests/Xping.Providers.GitLab.Tests/Backfill`, `tests/Xping.Providers.Abstractions.Tests/Backfill`, `tests/Xping.Cli.IntegrationTests/Backfill` | §12. |
| `docs/reference/verifying-releases.md` | "What Xping does at runtime" names the one exception: `xping backfill` follows the provider's redirect to its own artifact storage, without the token (AGENTS.md, O1). Whichever of this spec and Spec 055 ships first adds it. |
| `docs/reference/history.md` | The GitLab backfill job (Spec 052 §9): `environment: { name: xping-history, action: access }`; a `read_api` Reporter project access token as `XPING_GITLAB_TOKEN`, masked, protected and scoped to `xping-history` (a second entry of the variable: the comment token is scoped to `xping-comment`, Spec 043 §7.3, and a job declares one environment), with a short expiry, deleted after the backfill; the 19.4 minimum; the coarser keys (§8); on a self-managed instance with artifacts in object storage, that `proxy_download: true` is needed (§7.1). |

No new package: `System.IO.Compression` and `System.Text.Json` are in the BCL.

### Out of scope

- Reports in other formats (`reports:junit` is the only report Spec 023 reads), and result files kept only in `artifacts:paths` without `reports:junit`: the archive has no marker saying which of its files are results, and `record` would read them by `results` globs of today's config, not of that pipeline's.
- Child and multi-project downstream pipelines (§4.2), as `record` (Spec 049 §4.1).
- GitLab older than 19.4 (§7).
- Following any redirect but §7.1's: a self-managed instance's object storage, a second redirect, another host (O1).

## 14. Decisions

| Question | Decision |
|---|---|
| Report files or the test report API | The files (§6). Same importer, same keys and signatures as `record`; one job attempt per file. The API merges legs and attempts by job name and drops the suite name (§1). |
| Which file | The `junit` report through `file_type=junit` (19.4+), not the archive, which holds reports only when `artifacts:paths` lists them too. |
| Multi-file reports | Split by gzip member (§6.1); member names ignored. |
| Which pipelines | `success`/`failed`/`manual`, filtered on the client, `push`/`schedule`/`web`/`api`/`trigger`, on the default branch, of this project, no tag jobs (§4.2, §5.1), checked again on the client. |
| Which jobs | Every attempt that finished `success` or `failed`, not erased, with a `junit` report. |
| Shard suffix without `CI_NODE_*` | Dropped for a complete ` k/n` set in one stage (§5.2); a hand-named set merges (coarser key). |
| Job start, runner name | The job's `started_at` and `runner.description`, as `record` reads them live. |
| Runner class | Absent (§8). Every key is approximate; XPD083. Spec 053 O1's core follow-up. |
| Token | `XPING_GITLAB_TOKEN`, `read_api` and Reporter; never the job token, which can't list pipelines (§3). Spec 049 §6 updated. |
| Redirects | gitlab.com's one redirect of a report download to its documented storage host, without the token, `https` only, same caps, in one internal class (§7.1); any other redirect stops the walk (XPD081). Decided by the user 2026-12-03 (O1). |
| Oversized reports | `NoResults`, not `Failed`: a retry can't succeed (§6). |
| Restricted reports (`403`) | `Failed`, so the run waits whole for a token that can read it (§6). |
| Token role | Read once from the project's `permissions`; below Reporter is `Denied` (§4.1). |
| An old server | The walk stops on a zip body, the one server-wide sign; a `404` for a report the job still lists fails only that run (§6, §7). |
| New diagnostics | None. Spec 052's cover every outcome. |

## 15. Risks and open points

- ~~**O1. Nothing is imported on gitlab.com until Spec 052 O1 is decided.**~~ **Decided by the user, 2026-12-03:** a backfill download may follow the provider's own redirect to its documented artifact storage, a narrow exception to AGENTS.md's outbound rule (AGENTS.md updated; Spec 052 O1, Spec 055 O1). §7.1 follows gitlab.com's one redirect to `cdn.artifacts.gitlab-static.net` or `storage.googleapis.com`, once, `https`, without `PRIVATE-TOKEN`, same caps; any other redirect, a self-managed instance's object storage included, still stops the walk with XPD081. Original text: GitLab documents that artifact downloads on gitlab.com may redirect through a CDN, and object storage without `proxy_download` redirects to pre-signed URLs; Xping followed no redirect, so nothing would be imported on gitlab.com. The alternative, had the answer been no, was a second source mode over the test report API (§1), importing only suites with exactly one job, which splits those tests' history from `record`'s; not specified.
- **Storage host trust.** `storage.googleapis.com` serves every Google Cloud customer's buckets, not only GitLab's. As with Spec 055's blob host, the URL is taken only from gitlab.com's API response over TLS, and §6's size and gzip rules apply to the bytes. Narrowing to GitLab's bucket by path isn't done: the bucket name isn't documented.
- **Short retention.** GitLab expires job artifacts after the instance default (30 days unless changed) or the job's `expire_in`; reports of the latest successful pipeline per ref are kept. Backfill gives at most what is left. A pipeline whose reports expired reads as "without results" and costs one job listing on every rerun (Spec 052 §15); the docs suggest a `--since` matching the project's retention.
- **No report, no history.** Teams that never declared `reports:junit` (or used it only for MR widgets on MR pipelines) get nothing.
- **Hand-named ` k/n` jobs** merge into one key (§5.2). Coarser, not wrong; rare.
- **Approximate keys** (§8): backfilled runs don't feed the per-environment baseline until Spec 053 O1's core follow-up.
- **The backfill token.** A second `XPING_GITLAB_TOKEN` entry, masked, protected and scoped to `xping-history` (§13), reaches `record` and `compact` too while it exists. Protected, as `XPING_HISTORY_TOKEN` is (Spec 043 §7.3), because an environment scope alone doesn't stop an MR pipeline from declaring that environment. It is read-only; the docs say to give it a short expiry and delete it after the backfill.
- **Restricted reports.** A job with `artifacts:access: developer` or `none` keeps its report from a Reporter token (§6: the run is `Failed`, XPD080 with the reason). The docs say to use a Developer token when test jobs restrict their artifacts; a job with `none` keeps its pipelines out of backfill for good, and they show in XPD080 on every rerun.
- **API cost.** gitlab.com's authenticated API limits are per minute and generous next to Spec 052's call counts; a clean stop and rerun covers the rest.

## 16. Results

Filled in by phase 1 (§10). Until then every check is open.

## 17. Conflicts found while writing this spec

- **Spec 052 §7.2 and §7.3** said a GitLab source extracts a zip with `BackfillArchive.ExtractAsync`. GitLab's JUnit report is a multi-member gzip, not a zip (§6). §7.3 gains `ExtractGzipAsync` and `ArchiveRefusal` on `ArchiveExtraction` (a source tells a limit from corruption without reading the reason text), §7.2's "Archives" line names it, and §7.2's download exception names this source's signs of a server that can't serve reports.
- **Spec 052 §5.1** says a source never lists a run still in progress. A pipeline blocked on a manual job is `manual`, not finished; it is listed only when nothing but manual jobs is left (§5.1), which this spec treats as finished.
- **Spec 052 §7.2** made every non-rate-limit `403` `Denied`. A report download's `403` is that job's `Failed` here (§6): GitLab restricts artifacts per job. Exception added there. §12.1 gains the gzip tests.
- **Spec 053 §6 and §7** made any `text/html` body `Denied`, also on a 5xx error page. Now only on a `2xx`, as here (§7).
- **Spec 049 §5, §6 and §7** said GitLab has no API client but Spec 035's note client, and `XPING_GITLAB_TOKEN` is for MR notes only. The token now also reads pipelines, jobs and reports for backfill (§3), through the same `GitLabApi.Request`; `CreateApi` is unchanged. Updated.
- **AGENTS.md and Spec 052 §7.4** allowed no redirect for this source. The user's decision (O1) adds the backfill download exception to AGENTS.md; §7.1 builds it for gitlab.com as Spec 055 §7.2 does for GitHub. Spec 052 §7.4 and O1 updated.
- **The breakdown's scope** ("fetch JUnit report artifacts or the test report API") is settled on the report files, with this spec's link. Dependencies gain 020, 023 and 024.

## 18. Implementation phases

Built on `feat/spec-054-gitlab-backfill` off `main`, one branch per phase (`phase/spec-054-gitlab-backfill/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Recordings | `1-recordings` | §9, §10, §16; rule changes the checks force | `TheFixturesAreScrubbed` over the new folder | — (Spec 049 phase 1 [recorder, scrubber]) |
| 2. Gzip | `2-gzip` | §6.1 | the `Xping.Providers.Abstractions.Tests` rows | 1 (runner-written fixtures; Spec 052 phase 1) |
| 3. Source | `3-source` | §3–§8, §11, §13 | the rest of §12 | 2 (Spec 052 phase 2 [for the end-to-end test]; Spec 049 phase 2 [`GitLabApi.Request`]; Spec 024) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, and §16 has a result for every check in §10.
