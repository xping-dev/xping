---
spec: "006"
status: done
depends_on: ["001", "002", "004"]
---

# Spec 006: History Format v1 & Store Contract

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-006-history-format-v1--store-contract) (Q2, Q4, Q7, Q14, Q15, Q16, Q23, Q24, Q25). This file says exactly what to build.
> Contract: `schema/history.schema.json` (public, `urn:xping:schema:history:v1`) and the C# model in `Xping.History`. Project: `Xping.History` (references Core and Session).

## 1. Summary

History is a tree of files on the history branch (default `xping-history`, Q15) in the customer's repo. This spec fixes:

- the files on the branch and what each holds (§3), and versioning (§4);
- the run file: a slim projection of one job's sessions, written by `record` (§5);
- the stats files: per test, environment and target, lifetime counters and a rolling window, written only by `compact` (§6);
- the fold that turns runs into stats, the same code for `compact`, readers and `history verify` (§7);
- FQN → fingerprint aliases (§8);
- how readers combine stats with runs not folded yet, and the `IBaselineSource` built from them (§9);
- retention (§10);
- the `IHistoryStore` contract and what each method guarantees under concurrency (§11);
- the size estimate (§12).

Rules of thumb behind every choice: **history holds no text a test or a machine produced**, only keys, numbers and signatures (Q23). **One deterministic fold** produces every number, so `compact`, `check` and `verify` can't disagree. And **`record` only adds files; only `compact` writes `stats/`**, so concurrent jobs never conflict on a file.

## 2. Conventions

| Topic | Rule |
|---|---|
| Names | camelCase properties, as the other contracts. |
| Encoding | UTF-8 without BOM, `\n` line ends. Plain JSON, **not gzip** (§13). |
| Canonical form | Writers emit properties in schema order, no `null`, no empty arrays except `entries`, `tests`, `state.folded`, `state.aliases`, a change file's `findings` and `state.changeTotals.findings` (always written, possibly empty), and one array element per line for `tests`, `entries`, `window`, `folded`, `aliases` and `findings` (a `\n` before each element and before the closing `]`; an empty one is `[]`); no other whitespace; a final `\n`. Writers sort the lists themselves, so the same input gives the same bytes whatever order its lists came in; only `window` keeps the fold's order. |
| Timestamps | ISO 8601 UTC with milliseconds (`2026-11-30T10:00:00.000Z`), except window samples, which use Unix milliseconds (§6.3) for size. |
| Durations | Milliseconds, rounded half away from zero. A measured duration (a test's or attempt's `durationMs`, a window sample's) keeps 0.1 ms below 10 ms and whole milliseconds from there, decided on the value rounded to 0.1 ms (9.94 → 9.9, 9.95 → 10, 236.46 → 236): the precision Spec 025 §8.4's text shows, and finer digits are noise that git can't compress away (FU-006-0001, §12.1). A declared timeout budget (`timeoutBudget.ms`) keeps 0.01 ms: it is configuration, the same in every run. At most 1e14 (about 3 170 years, the schema's `maximum`), so a reader never accepts a duration the writer can't hold as a decimal or a `TimeSpan` (§9.3). |
| Keys | Identity keys (`identity.key`, Spec 002 §3) and environment keys (`environment.key`, Spec 001 §3.3; Spec 024) are opaque strings, compared ordinal. This spec never parses an environment key. |
| Order | Lists are sorted ordinal unless a section says otherwise. |

## 3. Files on the history branch

```
meta.json                                   written once, by the first append
runs/<name>.json                            one immutable file per job (§5)
stats/state.json                            compaction state (§6.1)
stats/tests/<xx>.json                       stats shards, xx = 00…ff (§6.2)
stats/folded/<name>.json                    empty fold markers, one per run file in state.folded (§6.4)
changes/<xx>/<commitSha>.json               findings counts of one default-branch commit, xx = the SHA's first two characters, written by `record` (Spec 083 §5)
badge/xping.svg                             the README badge, written by `record` and `compact` (Spec 087 §5)
badge/xping.json                            the same badge in shields.io's endpoint format (Spec 087 §5.3)
```

- `meta.json`: `{ schemaVersion, kind: "meta", createdAt, producer: { name, version } }`. Marks the branch as Xping history. No settings: retention and window come from `.xping.yml` (Spec 005 §6.4) and the values used are recorded in `stats/state.json`.
- Nothing else is read for content. `changes/` is read by `stats`, `record` (existence only), `compact` (to fold it) and `history verify`, never by `check` (Spec 083 §5.4). Other files on the branch (a README a team adds) are ignored, never deleted.
- `badge/` holds **output, not history** (Spec 087 §5.1): no command reads it for content (`record` and `compact` read it only to compare bytes before writing, Spec 087 §6), `history verify` ignores it (Spec 084 §2), and it is the only place the stores overwrite (§11, Spec 087 §6.3).
- No `stats/` yet (nothing compacted) is valid: readers fold every run (§9).

One history branch per repo, monorepos included (Q25). Test keys are unique across projects and environment keys include the job identity (Q4), so projects don't mix.

## 4. Versioning

- Every file carries `schemaVersion: "major.minor"`, now `"1.0"`, and `kind` (`meta`, `run`, `state`, `shard`, `change`; the last is Spec 083 §5.3's).
- Same rules as `schema/README.md`: additions only within a major; readers ignore unknown properties and read an unknown optional enum value as absent. An unknown value in a required enum makes that file invalid (§9.3). The blocks shared with sessions keep Spec 001 §5's rules for their own required values: an unknown `environment.keySource` reads as `auto`, an unknown `timeoutBudget.kind` drops the budget, an unknown signature `dialect` drops the signature and an unknown `quality` reads as `degraded`. The schema's objects are open (no `additionalProperties: false`), since readers validate every file against it and a newer minor must still pass.
- A file of a newer major: readers treat the **whole history** as unavailable and report `XPD014 HistoryVersionUnsupported` (warning) once; `check` goes on without history. `compact` and `record` refuse to write (exit 2), so an older CLI never rewrites a newer tree.
- Writers emit the current version only.
- The fold's output (§7) is part of the format: the same files give the same bytes within a major. `history verify` replays old compactions with the current fold (Spec 084 §4.3), so a change to its output needs a new major or a fold revision in `state.json` that the verifier replays with. A minor may add to `state.json` and shards only properties the fold can leave out when it writes for an older minor; Spec 084 compares stats files of another minor as models (§4.3 there).

## 5. Run file

One file per job and environment key on the default branch (Q25): `record` writes one per environment of its job, and with `--fan-in` one per leg it reads (Spec 040 §7.1). It holds only tests that ran. A missing test means "not run", never "skipped" or "deleted".

### 5.1 Content

```json
{
  "schemaVersion": "1.0",
  "kind": "run",
  "producer": { "name": "xping", "version": "0.3.0" },
  "run": { "provider": "gitHub", "repository": "acme/shop", "runId": "12345", "runAttempt": 1, "jobAttempt": "1",
           "commitSha": "3f2b…", "branch": "main", "startedAt": "2026-11-30T10:00:00.000Z",
           "recordedAt": "2026-11-30T10:07:12.000Z" },
  "environment": { "key": "linux-x64/test", "keySource": "auto",
                   "runnerClass": { "os": "linux", "arch": "x64", "image": "ubuntu24" },
                   "job": { "name": "test" }, "runner": { "type": "hosted", "cpuCount": 4 } },
  "aliases": [
    { "from": "fqn:Acme.Shop.Tests.CartTests.AddsItem", "to": "fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93" }
  ],
  "tests": [
    { "key": "fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93", "outcome": "pass", "durationMs": 8.5 },
    { "key": "fqn:Acme.Shop.Tests.CartTests.RemovesItem", "target": "net8.0", "outcome": "flaky", "durationMs": 40,
      "timeoutBudget": { "kind": "declared", "ms": 5000 },
      "attempts": [
        { "number": 1, "origin": "initial", "outcome": "fail", "durationMs": 5001,
          "signature": { "version": 1, "hash": "9c1e8d4a4f6b9a0c", "dialect": "dotnet", "quality": "full",
                         "exceptionType": "System.TimeoutException", "site": "testBody" } },
        { "number": 2, "origin": "frameworkRetry", "outcome": "pass", "durationMs": 40 }
      ] }
  ]
}
```

| Property | Req. | Source and rule |
|---|---|---|
| `producer` | yes | The Xping CLI that wrote the file. Not the session producers. |
| `run.provider`, `repository`, `commitSha`, `branch` | `provider`, `commitSha` yes | From the session `run` block (Spec 001 §3.2), stamped by Spec 008. |
| `run.runAttempt` | | `RunProjectionOptions.RunAttempt`: the current job's, from Spec 008's context (Spec 040), never read from a session, since one environment can hold sessions of earlier attempts (Spec 023 §6.2). Absent when the provider has none. |
| `run.jobAttempt` | yes | `RunProjectionOptions.Job.JobAttempt` (below). The job-level attempt, as a string, from Spec 008: GitHub `GITHUB_RUN_ATTEMPT`, Azure DevOps `System.JobAttempt`, GitLab `CI_JOB_ID` (GitLab has no retry counter; a retried job gets a new id). Backfill sources read the same value from the provider API. When the provider has none, the caller (Spec 008) passes `"1"`; the projection never defaults it. |
| `run.runId` | yes | Provider run id. `record` without one refuses (Spec 040); backfill always has one. |
| `run.startedAt` | yes | From `RunProjectionOptions.Job` (below). The **job's** start time from the provider (Spec 008: GitLab `CI_JOB_STARTED_AT`; GitHub and Azure DevOps through the provider API, the only outbound call allowed). Backfill sources read the same value from the API. Fallbacks in order: the provider's run start time, then the earliest `startedAt` among the job's sessions of `RunProjectionOptions.RunAttempt`. So `record` and backfill of one job give the same value (not for `record --fan-in`, which takes the start of the job it runs in, Spec 040 §7.1), and a job retried inside a run, or held behind an approval gate, gets a later time than its first attempt. Never the time `record` or `backfill` ran (Spec 001 §3.1): the value decides the run's order (§7.1). With none of these, `record` refuses (Spec 040). |
| `run.recordedAt` | yes | `RunProjectionOptions.RecordedAt`: when `record` wrote the file. Information only. |
| `backfilled` | | `true` when written by `xping backfill` (Spec 052). Absent otherwise. |
| `environment` | yes | The session `environment` block (Spec 001 §3.3) **without** `runner.name`, which is sensitive. All sessions in a job share one environment key; if they don't, `record` writes one file per key. |
| `aliases` | | §8.1. |
| `tests` | yes | §5.2, sorted by `key`, then `target` (absent first). May be empty. |

**Job input.** Sessions carry no job fields (Spec 001 §3.2), so the caller passes them: `RunProjectionOptions.Job` is a `RunJob(string JobAttempt, DateTimeOffset? JobStartedAt, DateTimeOffset? RunStartedAt)`. Spec 040 fills it from Spec 008's `ProviderContext`, Spec 052 from the provider API. The projection applies the `startedAt` fallbacks above (job start, run start, earliest session `startedAt`). The `run` block is the first session's that has one with a `runId`. It refuses, writing nothing, when no session has a `run` block with a `runId`, when `commitSha` isn't valid hex (§5.4), when `JobAttempt` is empty or whitespace, or when no start time is set; see `RunProjectionResult` (§15). `RunProjectionOptions` also carries `RunAttempt` (§5.1, §5.2 step 1), `Producer`, `RecordedAt`, `Backfilled`, `FailureMessages` and `StoredAliases` (the pairs already in `state.aliases`, left out of `aliases`, §8.1; empty when the history couldn't be read). Sessions without an `environment` block key as `default`. The session schema is unchanged.

**Input.** `RunProjection.Project(EnvironmentRun, RunProjectionOptions)` projects one environment of the assembled run (Spec 023 phase 1 switched it from the job's sessions, `FU-006-0002`) and returns `RunProjectionResult` with that environment's one `RunFile`, or the refusal. The caller projects each `EnvironmentRun` in turn (Specs 040, 052). The run block and the session start-time fallback read the environment's sessions; the fallback only those of `RunProjectionOptions.RunAttempt`. Assembly keys sessions without an `environment` block as `""`; their file keys as `default`.

Never written: failure message, stack trace, display name, source file and line, assembly, runner name, custom properties, session IDs. A test checks the projection against the sensitive list of Spec 001 §3.9 (§14).

### 5.2 Tests and outcomes

The projection takes one environment of the assembled run (Spec 023's `EnvironmentRun`, §6.2 there) and:

1. Keeps only attempts whose session's `run.runAttempt` equals `RunProjectionOptions.RunAttempt`, absent equal to absent. Earlier attempts' runs (legs a re-run didn't repeat, Spec 022 §7.1; Spec 082) belong to the file their own job wrote.
2. Drops tests with an `Indistinct` attempt left: an execution marked `identity.indistinct` (Spec 002 §7), or one Spec 023 §5.5 couldn't tell apart across sessions. A test with a `SharedKey` attempt left (cases Spec 002 §7 step 3 demoted to one key, Spec 023 §5.5) is written as one method-level run instead of steps 5–9: `fail` when any counted attempt is `fail` or `timeout`, else `pass`, never `flaky`; no `durationMs` or `timeoutBudget`; for `fail`, one attempt (number 1, `initial`) with the first failing case's outcome, signature and excerpt, and no duration.
3. Keeps **counted attempts** only: outcome `passed` → `pass`; `failed` → `fail`; `timeout` → `timeout`. `skipped`, `notExecuted` and `inconclusive` aren't counted. A test with no counted attempt isn't written.
4. Groups the tests left by `(key, target)`. When two share it (two assemblies with one FQN), the first in Spec 023's order is written.
5. Keeps Spec 023's attempt order (session, origin, number) and writes its assembled `Number` as `number`. Duplicates across files are already removed there.
6. Sets the test `outcome` (Q16): the last attempt is `fail` or `timeout` → `fail`; otherwise any earlier attempt failed → `flaky`; otherwise `pass`.
7. Sets `durationMs` to the last attempt's duration when the outcome is `pass` or `flaky`, absent for `fail` (duration baselines use passing attempts only, Spec 025).
8. Copies `timeoutBudget` from the last attempt.
9. Writes `attempts` **unless** the test ran exactly once, as `initial` number 1, and passed. Each attempt keeps `number`, `origin`, `outcome`, `durationMs`, the failure `signature` (Spec 001 §3.8, as stored, never recomputed) and, if enabled, `excerpt` (§5.3). Durations are rounded as §2 says (0.1 ms below 10 ms, whole milliseconds from there); a negative one, or one over the 1e14 bound, is left out as unknown.

### 5.3 Failure message excerpt

Off by default. With `history.failureMessages: excerpt` (Spec 005 §6.4), each attempt with outcome `fail` or `timeout` and a non-empty raw message gets `excerpt`:

1. **Redact** the raw message with the built-in patterns below, each match replaced by `<secret>` (for `key=value` forms only the value).
2. **Normalize** it with Spec 001 §4 step 2 (paths, URIs, GUIDs, numbers, hex, times replaced; lowercased).
3. **Cut** to at most 200 UTF-16 code units **including** a trailing `…` added to any cut text (so 199 units of text plus `…`, one fewer if that would split a surrogate pair).

Patterns, case-insensitive where it says so, applied in this order:

| Pattern | Catches |
|---|---|
| `-----BEGIN [A-Z ]*PRIVATE KEY-----` up to the matching `END` line or end of text | PEM keys |
| `://[^/\s:@]+:[^/\s@]+@` → `://<secret>@` | Credentials in URLs |
| `(?i)\b(Authorization\|X-API-Key)\s*:\s*` then the rest of the line | HTTP auth headers (only the value; Spec 007 §12) |
| `(?i)\b(bearer\|basic)\s+[A-Za-z0-9._~+/=-]{8,}` | Authorization headers, also after a key (`token: Bearer …`); runs before the `key=value` row, which would otherwise mask only the word `Bearer` |
| `(?i)(password\|passwd\|pwd\|secret\|token\|api[_-]?key\|access[_-]?key\|accountkey\|client[_-]?secret\|sig\|sharedaccesskey)\s*[=:]\s*("[^"]*"\|'[^']*'\|[^\s;,&]+)` | `key=value` secrets, connection strings, prefixed and camelCase names (`DB_PASSWORD=`, `access_token=`, `dbPassword=`, `accessToken:`) |
| `(refresh_token\|access_token\|id_token\|client_secret\|token)=[^&\s]+`, not after a letter, digit or `_` | Token form fields (only the value; Spec 007 §12, Spec 062 §3.4) |
| `"(refresh_token\|…\|clientSecret)"\s*:\s*"…"` | Token fields in a quoted JSON body (only the value; Spec 007 §12, Spec 062 §3.4) |
| `\bgh[pousr]_[A-Za-z0-9]{36,}\b`, `\bgithub_pat_[A-Za-z0-9_]{20,}` | GitHub tokens |
| `\bgl[a-z]{1,6}-[A-Za-z0-9_-]{20,}` | GitLab tokens |
| `\b(AKIA\|ASIA)[A-Z0-9]{16}\b` | AWS access keys |
| `eyJ[A-Za-z0-9_-]*\.eyJ[A-Za-z0-9_-]*\.[A-Za-z0-9_-]+` (Spec 007 §12), `\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*` | JWTs |
| `\bxox[abprs]-[A-Za-z0-9-]{10,}` | Slack tokens |
| `[A-Za-z0-9+/_-]{40,}={0,2}` | Long base64-like runs (Azure keys, SAS signatures) |

Redaction is best effort: it can't know the CI's own masked values. That is why the excerpt is opt-in. The list is fixed in code and documented in `docs/reference/history.md`; adding a pattern is a minor change. It is `SecretScrubber` in `Xping.Core/Diagnostics`, the one pattern list in the repository (Spec 007 §12): check result diagnostics and the CLI's stderr use it too, which is where the header, form-field and JSON-member rows come from.

### 5.4 Name

`runs/<commitSha>-<runId>-<jobAttempt>-<hash>.json`

- Flat: no date folders. The path depends only on the job, never on times or session IDs, so `record` and a later backfill of the same job produce the same path.
- `commitSha` must be 40 or 64 lowercase hex characters; otherwise the run is invalid and `record` refuses (it comes from session files, which may be untrusted).
- `runId` with every character outside `[A-Za-z0-9._-]` replaced by `_`, cut to 64 characters.
- `jobAttempt` (§5.1) with the same character rule as `runId`. Job-level, so a job retried inside one run (GitLab, Azure DevOps) gets a new name, as does a GitHub re-run.
- `hash`: the first 8 lowercase hex characters of SHA-256 over the UTF-8 text `<environment key>\n<job.name>\n<job.matrixLeg>` (an absent part is empty). Nothing else: session IDs differ between `record` (SDK IDs) and backfill (derived IDs, Spec 001).

So a CI re-run or a job retry (new `jobAttempt`) and two jobs of one run get different names. Exception: `record --fan-in` takes `jobAttempt` and the start time from the job it runs in, not the leg's, so on GitLab and Azure DevOps its files don't match a backfill of the legs (Spec 040 §7.1); backfill skips any run that already has a file in history, whatever its name, so the run isn't doubled (Spec 052 §5.2). Recording a job twice, by `record` or by backfill, gives the same name, so the second append is `AlreadyExists` (§11) and is never folded twice. Two matrix legs with no leg identity and one environment key (GitHub without `--env`, Spec 024) collide: the second leg gets `AlreadyExists`, and Spec 040 reports it with a hint to pass `--env`. Such legs already share one baseline, so the setup is wrong either way.

A run file is never edited. Its path, once written, holds the same bytes until retention deletes it.

## 6. Stats

Written only by `compact` (§7.6). `record` never touches `stats/`.

### 6.1 `stats/state.json`

```json
{
  "schemaVersion": "1.0",
  "kind": "state",
  "producer": { "name": "xping", "version": "0.3.0" },
  "compactedAt": "2026-12-01T03:00:00.000Z",
  "window": 100,
  "retainDays": 90,
  "prunedBefore": "2026-09-02T03:00:00.000Z",
  "prunedRuns": 5880,
  "folded": [
    { "path": "runs/3f2b…-12345-1-a1b2c3d4.json", "startedAt": "2026-11-30T10:00:00.000Z" }
  ],
  "aliases": [
    { "from": "fqn:Acme.Shop.Tests.CartTests.AddsItem", "to": "fp:3f2b…",
      "firstSeen": "runs/3f2b…-12345-1-a1b2c3d4.json", "firstSeenAt": "2026-11-30T10:00:00.000Z",
      "status": "applied" }
  ]
}
```

- `window`, `retainDays`: the values this compaction used. `history verify` (Spec 084) replays with them.
- `folded`: every run file folded into the stats and still on the branch, sorted by path. It is the **compaction cursor**: a run file not listed is pending (§9). Retention removes entries with their files (§10).
- `prunedBefore`: the latest retention cutoff that deleted a file (§10). Absent until retention first deletes one.
- `prunedRuns`: how many folded run files retention has deleted over the history's life (§10), so `xping stats` can count runs after pruning (Spec 083 §6). Required, `0` until retention first deletes a file.
- `changeTotals`: the per-rule findings counts of change files folded after `retainDays` (Spec 083 §5.4, §6). Absent until one is folded.
- `aliases`: every alias whose first-seen run has been folded (§8.2), sorted by `from`, then `to`. `firstSeen` and `firstSeenAt` are that run's path and `startedAt`, kept after retention deletes the run, so the pair keeps its place in run order. `status`: `applied`, `ambiguous`, `superseded` or `late`.

### 6.2 Shards

`stats/tests/<xx>.json`, where `xx` is the first two lowercase hex characters of SHA-256 over the UTF-8 **declaration key** of the entry's test key (`IdentityKeys.DeclarationKey`, Spec 004 §7.4). Every case, environment and target of one declaration is in one shard, so `ForDeclaration` reads one file per key. An empty shard isn't written; a shard that becomes empty is deleted.

```json
{ "schemaVersion": "1.0", "kind": "shard", "entries": [ … ] }
```

`entries` sorted by `key`, then `environmentKey`, then `target` (absent first).

### 6.3 Entry

One per `(key, environmentKey, target)`. The fields are Spec 004's `TestBaseline` (§7.4 there).

| Property | Req. | Meaning |
|---|---|---|
| `key`, `environmentKey` | yes | |
| `target` | | Absent when the executions had none. |
| `runs` | yes | Lifetime run count. |
| `flakyRuns` | yes | Runs with outcome `flaky`. |
| `finalFailures` | yes | Runs with outcome `fail`. |
| `runsSinceLastFailure` | yes | Runs after the last `fail` or `flaky` run, or all runs when there was none (§7.3). |
| `firstSeen` | yes | `startedAt` of the earliest run. |
| `lastFailure` | | `startedAt` of the latest `fail` or `flaky` run. |
| `window` | yes | The last `window` samples, oldest first. Never empty. |

A window sample is an array, so 1.5 M of them stay small:

```
[<startedAt as Unix ms>, "<pass|fail|flaky>", <durationMs or null>, <counted attempts>]
[<startedAt as Unix ms>, "<fail|flaky>", <durationMs or null>, <counted attempts>, <signature>]
```

The fifth element is the **first failing attempt's** signature (Spec 001 §3.8 object), present when the outcome is `fail` or `flaky` and that attempt had one. `durationMs` is `null` for `fail` (§5.2 step 7). The `null` here is the one exception to "no `null`" (§2): it keeps the array positional.

### 6.4 Fold markers

`stats/folded/<name>.json`: an empty file for each `runs/<name>.json` listed in `state.folded`, written and deleted by the compaction that adds or removes the `folded` entry (§7.6 step 7). They let a reader name the pending runs from the tree listing alone, before it has read `state.json`, so `check` reads `state.json`, its shards and the pending runs in one batch (§9.1; FU-006-0001, Spec 010 §11.5: on GitLab each request costs ~0.8 s).

The markers are a hint, never the truth: `state.folded` decides what is pending (§7.6 step 1). A marker without a `folded` entry costs the reader one more batch; a `folded` entry without a marker one wasted file read. While few are missing, neither changes a result, so a forged marker can't hide a run. Losing many markers (a hand-deleted `stats/folded/`, a commit made with a writer credential) puts every unmarked run in the first batch: on a large history that can pass the store's read limit, and the history is unavailable (XPD042). Their content is never read; `history verify` (Spec 084) replays them with the rest of `stats/`.

## 7. The fold

Pure functions in `Xping.History/Fold`, no IO, no clock (the caller passes `now`). `compact`, the reader (§9) and `history verify` all use them.

### 7.1 Order

- A **run** is ordered by `run.startedAt`, then path.
- A **sample** is ordered by `t`, then outcome (`pass` < `flaky` < `fail`), then duration (`null` first), then attempts, then signature (absent first; otherwise its canonical JSON, ordinal, since `site` and `exceptionType` aren't in the hash). This is a total order on sample content, so the result doesn't depend on which file was read first.

### 7.2 Folding one sample into an entry

A new entry starts from zero counters with `firstSeen = t`. Then, for a sample `s`:

- `runs += 1`; `flakyRuns` or `finalFailures` by the sample's outcome; `firstSeen = min`.
- **Window**: insert `s` at its place by sample order and keep the `window` newest.
- **Last failure**, below.

### 7.3 Last failure, in order and late

A sample is **in order** when it comes after the entry's newest window sample in the §7.1 sample order, **late** otherwise. "After" and "before" below also mean sample order; for `lastFailure`, which is a timestamp only, a sample is after it when its `t` is greater.

| Sample | In order | Late |
|---|---|---|
| `pass` | `runsSinceLastFailure += 1` | `+= 1` only if `t` is after `lastFailure` (or there is none) |
| `fail`/`flaky` | `lastFailure = t`, `runsSinceLastFailure = 0` | if `t` is after `lastFailure` (or there is none): `lastFailure = t`, `runsSinceLastFailure` = window samples newer than `s`; otherwise unchanged |

For in-order samples every field is exact, and `fold(fold(S, A), B) = fold(S, A ∪ B)` when every run in B is newer than every run in A. A late failure older than the whole window gives `runsSinceLastFailure = window`, a lower bound. Late runs come only from backfill into a compacted history or from runs that land after `compact` passed them, which §7.6's settle time (from the job start) keeps rare. `history verify` stays exact because it replays the same code.

### 7.4 Merging two entries

Used by aliases (§8). Counters add; `firstSeen = min`; `lastFailure = max`; windows merge by sample order, keeping the `window` newest. `runsSinceLastFailure`:

- Neither entry has a `lastFailure`: the sum of both `runs`.
- Otherwise let X be the entry with the later `lastFailure` (LF; on a tie, either) and Y the other:
  - every run of Y is after LF (`Y.firstSeen` > LF): `X.runsSinceLastFailure + Y.runs`;
  - no run of Y is after LF (Y's newest window sample ≤ LF): `X.runsSinceLastFailure`;
  - otherwise: `X.runsSinceLastFailure` plus Y's window samples after LF (a lower bound).

The merge is exact in the alias case: the merged `from` runs all come before the first-seen run (§8.2's late rule ensures it), so one of the first two lines applies whichever side failed last. Which runs reach `from` at all is §8.2's question (one first-seen run for every environment).

### 7.5 Window size change

`history.window` changed between compactions:

- **Smaller**: every entry's window is cut to the new size at the start of the compaction.
- **Larger**: windows grow from new runs only. Old samples are gone.

Readers use the stored windows as they are; `state.window` says what the last compaction used.

### 7.6 Compaction

`HistoryCompaction.Plan(meta?, state?, shards, runs, options, now)` truncates `now` to whole milliseconds, UTC, first, so `compactedAt` is exactly the time the plan used and Spec 084 can replay it, then returns a `CompactionPlan`: files to write, files to delete, the new state, or a `CompactionRefusal` (`DamagedHistory`, `NewerMajor`) with its diagnostics. The inputs are files already read (`HistoryRead<T>`); `HistoryCompaction.PlanAsync(IHistorySnapshot, options, now, ct)` reads them in two batches (`meta.json` and `state.json`, then every shard and pending run) and calls it. `HistoryOptions` carries `Producer` (for `state.json`), `Window`, `RetainDays` and `FailureMessages`. `CompactionPlan.Changes()` serializes the plan into the dictionary `CommitCompactionAsync` takes, throwing `HistoryWriteException` naming the file when one would be rejected (§9.3). Spec 041 runs `history verify` first, then calls this, then `IHistoryStore.CommitCompactionAsync`.

0. **Refuse** (exit 2, nothing written) when `meta.json`, `state.json` or any shard is invalid (§9.3), when shards exist without `state.json`, or when any file is of a newer major (§4). Folding over a damaged state would double-count runs or lose counters; the team repairs or resets the branch (Spec 084 names the file).
1. **Pending** = run files under `runs/` not in `state.folded`, **except** runs with `startedAt` before `prunedBefore` (§10): those are deleted unfolded, never folded.
2. **Eligible** = pending runs with `startedAt ≤ now − 6 h` (the **settle time**, fixed in code; `HistoryCompaction.SettleTime`). It is measured from the **job** start (§5.1), so approval gates and queues before a job don't count. Six hours is the longest a hosted job may run on GitHub and Azure DevOps, so a job that doesn't finish within it is rare, and a run started before an eligible one has normally landed. It was 24 h until FU-006-0001: with a daily compaction that left up to two days of pending runs for `check` to read, now about one (§12.1). Pending runs that aren't eligible stay pending; readers still see them (§9).
3. Invalid run files (§9.3) are left as they are and reported; they are never folded or deleted. `history verify` reports them too.
4. Cut windows if `options.Window` is smaller (§7.5).
5. Take the aliases (§8.2), then walk eligible runs in run order. At each run, first apply the aliases first seen there, then fold each of its tests into the entry `(key, environment.key, target)`, with `t = run.startedAt`.
6. Retention (§10). Then change files with `recordedAt` before `now − retainDays` are folded into `state.changeTotals` and deleted; invalid ones stay (Spec 083 §5.4).
7. Write every shard with a changed entry, including entries only cut by step 4, delete emptied ones, and write the new `state.json` (`compactedAt = now`, `window`, `retainDays`, `prunedBefore`, `prunedRuns`, `changeTotals`, `folded`, `aliases`). Write a fold marker (§6.4) for each run folded here and kept, and delete the marker of each run retention deleted; a run folded and pruned in the same compaction never gets one.

Nothing eligible, nothing to prune and no change file to fold → an empty plan; `compact` makes no commit. `Plan` and `PlanAsync` take the change files (`PlanAsync` reads every one under `changes/` in its second batch) and `CompactionPlan` lists `FoldedChanges` (Spec 083 §5.4).

## 8. Aliases

When a test gets a fingerprint, its key changes from `fqn:…` to `fp:…`; its history carries over (Spec 002 §8).

### 8.1 Written by `record`

A run file's `aliases` lists `IdentityAliases.Of(identity)` for each fingerprinted execution it records, **except** pairs already in `state.aliases`. When `record` couldn't read the history, it lists them all. Repeats are harmless: only the first run, in run order, counts.

### 8.2 Applied by the fold

- **Pairs considered**: `state.aliases` plus the pairs in **every pending run**, eligible or still inside the settle time. The reader (§9.1) uses the same set, so `check` and `compact` always agree on which pairs apply.
- **First seen**: the earliest run in run order (§7.1) that lists the pair; for a stored pair, its `firstSeenAt` and `firstSeen`.
- **Conflict**: two pairs conflict when they share a `from` with different `to`s, or a `to` with different `from`s.
- Statuses are decided **in this order**, each step only among the pairs not yet decided: (1) superseded, (2) ambiguous, (3) late. A pair superseded in step 1 no longer takes part in step 2, so it can't make another pair ambiguous.
- **First pair wins** (step 1). A pair that conflicts with a pair first seen in an **earlier** run is `superseded` and never applied; the earlier pair is unaffected. This covers a fingerprinted test renamed (its history is already under `to`; the new name has none), a fingerprint changed (XP007), and a fingerprint copied onto another test after adoption (XP006 reports it; the copy's runs already share the `to` key).
- **Ambiguous** (step 2): among pairs not superseded, conflicting pairs first seen in the **same** run; none of them is applied. Two tests renamed into each other's names in one change, or a fingerprint copied in the change that adds it.
- A pending pair that conflicts with a stored pair is `superseded` even if its run is older (a late run, §7.3): stored pairs keep their status.
- **Late** (step 3, never applied): at the first-seen run, an entry under `from` **in any environment or target** already holds a sample with `t` ≥ that run's `startedAt` (the alias arrived in a late run). Merging would pull in runs of the new test that took the name, which `IdentityAlias.Covers` excludes. Late is a status of the pair, so no environment merges: the `from` entries in every environment keep their FQN history, separate from the fingerprint's.
- **Applied**: when the walk (§7.6 step 5) reaches the first-seen run, every entry with key `from` merges (§7.4) into the entry with key `to` for the same environment and target, and the `from` entries are removed. At that moment they hold only runs folded earlier in run order, which are exactly the runs `IdentityAlias.Covers` names. Later runs under the `from` key start a fresh entry. A `from` run that is folded after the alias was applied (a late run, in this or a later compaction) but started before the alias's `firstSeenAt` is folded into the `to` entry instead, since `Covers` names it.
- **Environments share one first-seen run.** In another environment, a job of an older commit can start after the first-seen run (queued behind it). Its FQN run then lands in a fresh `from` entry instead of the fingerprint's history. Accepted: that environment loses one run from its baseline, and its next runs use the fingerprint key. Tracking first-seen per environment would need every pair in every run file (§8.1), roughly doubling run files.
- **Stored when folded.** A pair goes into `state.aliases`, with its status, when its first-seen run is folded. Pairs seen only in runs still pending aren't stored; the next compaction reads them from those runs again.
- Status depends only on the run order of first-seen runs, so it is the same whichever compaction folds the runs, except for late runs. When all runs fold in one compaction, this matches `IdentityAliases.Collect` over the same runs in run order (Spec 002 §8). Because a later conflicting pair is always superseded, an applied merge never needs undoing.

## 9. Reading history

### 9.1 The view

`HistoryView.LoadAsync(IHistorySnapshot, HistoryReadOptions, CancellationToken)` reads `meta.json`, `state.json`, the shards it needs, and every **pending** run file (§7.6 step 1, so runs before `prunedBefore` are skipped; without the settle time), and folds the pending runs into the loaded entries in memory with the same code as §7.6 step 5 (aliases included). It reads in one batch: `meta.json`, `state.json`, every shard it needs and every run file without a fold marker (§6.4), in one `ReadManyAsync` call (§11), so a lazily fetched store makes one round trip, not one per file (FU-006-0001: it was two, `meta.json` and `state.json` first). `state.folded` then decides which of those runs are pending; a pending run the markers hid is read in a second batch, a folded one read by mistake is ignored. The other exception: a pending alias's pairs are known only once its run is read, so when a pending alias into a requested key needs the shard of its `from` key and that shard wasn't requested, one more batch reads it. So `check` sees a run as soon as `record` pushed it. The view never throws for bad content: an unusable history is an empty view with its `XPD013` or `XPD014` (§9.3).

`HistoryReadOptions.Window`: required, from `history.window` like `HistoryOptions.Window`. When it is smaller than the stored windows, the reader cuts them first (§7.5), as the next compaction will; when larger, windows grow from pending runs only. So the view equals what compaction will write.

`HistoryReadOptions.DeclarationKeys`: when set, only those keys' shards are loaded, plus the shard of each `from` key of a pending alias whose `to` is requested (it merges that entry in, and decides lateness from it). Stored aliases need no extra shard: an applied one is already merged, and a late `from` run is redirected from its run file. The view holds only entries of the requested declarations, so a partly loaded shard never shows. Null loads all shards. Spec 038 passes the declaration keys of the diff's tests and of the failing executions, so it reads a few shards, not all of them.

### 9.2 `HistoryBaselines : IBaselineSource`

Built from a `HistoryView` and the name of the branch the history was recorded on (the default branch, from Spec 008's provider context), which it returns as `IBaselineSource.Branch` for messages ("flaky on main"). It answers `Find` and `ForDeclaration` (Spec 004 §7.4) from the view's entries; window samples become `BaselineSample`s. A sample's time is dropped: Spec 025's numbers come from window order and counts, not timestamps. A key not loaded is reported as "no history", never as an error.

### 9.3 Untrusted input

Anyone with the writer credential can write history (Q7), so readers treat it as untrusted data:

- Size limits: a run file, a shard, a change file or `state.json` over 64 MiB is invalid. Writers check the same limits before writing: `record` refuses a run file over the limit (about 900 000 tests in one job) and `compact` refuses a plan with an oversized file, each with a message naming the file, so nothing is written that readers would skip.
- Every file is validated against the schema and the §6.3 invariants (counters ≥ 0; `flakyRuns + finalFailures ≤ runs`; `runsSinceLastFailure ≤ runs`; window length ≤ `min(runs, state.window)`, the stored value, never the configured one; timestamps parse; for `state.changeTotals` and change files, Spec 083 §5.3 and §6's rules: `analyzed ≥ 1`, `withFindings ≤ analyzed`, `firstRecordedAt ≤ lastRecordedAt`, rule IDs matching `^XP[0-9]{3}$`, each once, each item with a count > 0). A list keyed by the spec holds each key once: one run test per `(key, target)`, one entry per `(key, environmentKey, target)`, one `folded` entry per path, one stored alias per `(from, to)`. A repeated JSON property, a missing or malformed `schemaVersion`, an older major, or a `kind` other than the one expected also make the file invalid.
- `HistoryJson` reads one file at a time and never throws for bad content: it returns a `HistoryRead<T>` with `Valid`, `Invalid` (with `XPD013`) or `NewerMajor` (with `XPD014`), and the reader of the whole history (§9.1) applies the rules below. Its writers run the same checks on what they produce and throw `HistoryWriteException`, without the path, which the caller adds.
- An invalid run file is skipped. An invalid shard drops that shard only. An invalid `state.json` or `meta.json`, or shards without `state.json`, means no history. These rules are for readers; `compact` refuses instead (§7.6 step 0). Each is one `XPD013 HistoryFileInvalid` warning naming the path; `check` goes on without that history.
- History never lowers a finding (Spec 004 §8), so a forged file can change wording, not outcomes.

## 10. Retention

During compaction (§7.6 step 6), a run file is deleted when it's in `folded` (after this compaction's folding) and its `startedAt` is before `now − retainDays`. It leaves `folded` with it and adds one to `prunedRuns`. Then, **only if** this step deleted at least one file (dropping a pending run at §7.6 step 1 doesn't count), `prunedBefore` becomes the cutoff (`now − retainDays`) when that is later than the stored one. A compaction that deletes nothing leaves it as it is, so a backfill after the first `compact` is still folded.

Pending files are never deleted, with one exception: a pending run whose `startedAt` is before `prunedBefore`. Its job may already be in the counters from a file retention deleted, and nothing can tell a re-import from a new run, so `compact` drops it at §7.6 step 1, before folding, deletes it and lists it in its report; readers skip it the same way (§9.1). Backfill at adoption runs before any pruning, so it isn't affected. A pruned run's numbers live on in the counters; the file stays in git history (Spec 084 replays it).

## 11. `IHistoryStore`

The store moves bytes; `HistoryJson` (de)serializes. Implementations: an in-memory store (this spec, for tests), git (Spec 026), and one git bundle file kept by the CI or on a persistent disk (Spec 069).

```csharp
public interface IHistoryStore
{
    // A consistent read-only view at one point in time. Null when there is no history.
    Task<IHistorySnapshot?> OpenAsync(CancellationToken cancellationToken);

    // Adds one run file, or a change file (Spec 083 §5.4). Path must be under runs/ or changes/.
    // Creates meta.json if the history doesn't exist.
    Task<AppendResult> AppendRunAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    // Adds several run files as one change (Spec 026 §6.2); one result per path, in input order.
    // Passes no outputs.
    Task<IReadOnlyList<AppendResult>> AppendRunsAsync(
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files, CancellationToken cancellationToken);

    // The same, plus outputs: output paths (HistoryPaths.IsOutput, Spec 087 §6.3), written whatever
    // the tip holds, in the same change. They never commit alone and get no AppendResult.
    Task<IReadOnlyList<AppendResult>> AppendRunsAsync(
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files,
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> outputs,
        CancellationToken cancellationToken);

    // Writes stats/ files (null content = delete), writes output paths (never deletes them),
    // and deletes runs/ and changes/ files, as one change.
    Task<CompactResult> CommitCompactionAsync(
        IHistorySnapshot basedOn, IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes,
        CancellationToken cancellationToken);
}

public interface IHistorySnapshot
{
    string Version { get; }   // opaque; a commit SHA for git
    IReadOnlyList<string> List(string prefix);
    Task<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken cancellationToken);

    // Reads many files in one batch; missing paths are left out of the result.
    Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadManyAsync(
        IReadOnlyList<string> paths, CancellationToken cancellationToken);
}

public enum AppendResult { Added, AlreadyExists }
public enum CompactResult { Committed, Conflict }
```

Guarantees each implementation must meet, checked by a shared contract test suite (`HistoryStoreContract`, §14) that Spec 026 also runs against the git store:

- **Snapshot**: every read sees one state; changes after `OpenAsync` aren't visible.
- **Batch read**: `ReadManyAsync` returns the same bytes as `ReadAsync` for each path. A store that fetches lazily (Spec 026's blobless fetch) fetches all missing paths in one request.
- **Append**: atomic (a reader sees the whole file or nothing). Never overwrites: an existing path returns `AlreadyExists` without comparing content. Concurrent appends of different paths all land (the store retries internally). For Spec 069's `ciArtifact` store this holds only inside one lock domain; across CI jobs the CI must serialize writers (Spec 069 §6.2). A path outside `runs/` and `changes/` is an `ArgumentException`. **Outputs** (Spec 087 §6.3) are the exception to "never overwrites": each is created or replaced, whatever the tip holds, and gets no `AppendResult`. They are not written when every path in `files` is `AlreadyExists` (no commit): outputs never commit alone. A path in `outputs` other than `HistoryPaths.BadgeSvg` and `HistoryPaths.BadgeJson`, or an output path in `files`, is an `ArgumentException`. The store writes `meta.json` itself on the first append, so it is constructed with the producer (and, for tests, a clock).
- **Paths**: relative, `/`-separated, with no empty, `.` or `..` segment and no backslash; anything else is an `ArgumentException`, so no change escapes its folder.
- **Compaction commit**: atomic. Only `stats/` writes and deletions, `runs/` and `changes/` deletions, and output-path writes (Spec 087 §6.3) are allowed; anything else, including deleting an output path,, or a `basedOn` not opened from this store, is an `ArgumentException`. Returns `Conflict`, changing nothing, when any `stats/` file differs from `basedOn` (another compaction won; a file added or deleted counts). Runs appended after `basedOn` are kept. Deleting a missing path is not an error. A commit whose only changes are outputs is allowed; the `Conflict` rule is unchanged (it looks at `stats/` only).
- **No method edits a run file.** Spec 084 relies on it. Output paths are not history files, and they are the only paths that are overwritten (Spec 087 §5.1). Its rollback, which restores earlier bytes, goes through the stores' full-history push only (Spec 026 §6.6; Spec 069 §7.3 for the bundle store).
- Errors other than the two results (network, permissions) are exceptions with a message that never contains a credential.

Writing only from the default branch, the writer credential and the ref checks are Spec 026's; Spec 069's file stores keep the branch rule and need no credential.

## 12. Size estimate

Back-of-envelope for 5 000 tests × 3 environments, one target, 10 default-branch runs per weekday per environment, window 100, 90-day retention:

| Item | Size |
|---|---|
| Window sample | ~35 bytes (`[1764500000000,"pass",123.45,1]`; ~32 with whole milliseconds since FU-006-0001) |
| Entry | ~3.7 KB (100 samples + ~200 bytes of counters) |
| All shards (15 000 entries) | ~55 MB plain, ~8 MB as git compresses it |
| Run file | ~350 KB (5 000 lines of ~70 bytes) |
| Runs per year | ~7 800 files, ~2.7 GB plain |

Fetch with `--depth=1` downloads the current tree: ~8 MB of shards **plus every run file still on the branch**. At 90-day retention that is ~64 weekdays × 30 runs ≈ 1 900 files ≈ 670 MB plain, likely 100+ MB compressed. That term dominates and threatens the 30 s budget (Q24): `check` needs only the pending runs (up to about a day's worth, just before the daily compaction, with the 6 h settle time of §7.6) and a few shards. Loading all shards and the pending runs through `HistoryView` measured 8.5 s, over the 7 s history-stage target (Q24); only `compact`, `history verify` and `stats` load everything. `check` loads a few shards (§9.1) and measured 1.36 s. Shards change every compaction, and durations differ in every run file, so git deltas help less than for code.

Phase 4 measures, rather than trusts, these numbers. A generator builds that history in a local bare repo (one commit per run, daily compaction) and records: fetch `--depth=1` size (shards and runs separately), the size of a blobless fetch (`--filter=blob:none`) plus the blobs `check` actually reads (`state.json`, 20 declarations' shards, pending runs), time to load all shards, time to load 20 declarations, and the `.git` size after `git repack -a -d -f --window=250 --depth=50` for one year (the import's own packs are poorly deltified). Results are in §12.1 and are compared with Spec 010 §11's numbers from real providers. `check` downloads 2.6 MB blobless (120.7 MB at plain `--depth=1`) and loads in 1.36 s; a year adds up to 2.75 GB to a full clone (an upper bound, §12.1), accepted for v1 (developer clones exclude the branch, Q15; CI reads blobless), with a follow-up to shrink it before first release. **Read path (measured; partial clone confirmed on every provider by Spec 010 §11.4):** Spec 026 reads through a blobless partial fetch (`--filter=blob:none`), so only the files `HistoryView` opens are downloaded, in one batch (`ReadManyAsync`, §11), and retained run files cost `check` nothing. Spec 010 found partial clone on every provider, so the first fallback below is not needed. Fallbacks, chosen from the measurements:

- **Blobless fetch too big** (over ~20 MB for `check`), or a provider without partial clone (Spec 010): a `history.retainDays` of about 7–10 for that provider only (shards ~9 MB plus ~1.2 MB per retained day); the default stays 90.
- **Loading over 2 s or a year adding more than 1 GB to a full clone**: a per-shard run table instead of a timestamp per sample, coarser duration rounding, or a smaller default window. Spec 010 measures the same thing on real providers.

### 12.1 Measured

`TheFullSizeEstimate` (`tests/Xping.History.Tests/Size/`), run once on 2026-12-01 on an Apple Silicon Mac (arm64, .NET 10, Release): 1 h 34 min. It builds the history in a local bare repo with the real writers and fold (one commit per run, daily compaction) and measures it with the local `git` CLI. No provider was involved; Spec 010 measures the same on real providers.

**The one-year repository size is an upper bound.** The generator writes commits with `git fast-import`, whose packs only delta a blob against the previous version at the same path, with no window search. This run measured the repository after a plain `git gc`, which reuses those deltas. Run files share most of their bytes across paths, so a full delta search could shrink the number a lot. The generator now runs `git repack -a -d -f --window=250 --depth=50` before measuring, as git-fast-import(1) recommends; the 1.5 h run was not repeated, so the 2 753 MB below is fast-import's packing. Every other number is unaffected.

Scenario: 5 000 tests × 3 environments, one target, 10 default-branch runs per weekday per environment, window 100, `retainDays` 90, 365 days, 20 declarations read by `check`.

| Measure | Value | §12 estimate |
|---|---|---|
| Run files written | 7 830, 4 566 MB plain, 583 KB each | ~7 800, ~2.7 GB, ~350 KB each |
| Run files on the branch at the end | 1 950 (30 pending), ~1 137 MB plain | ~1 900, ~670 MB |
| Entries | 15 000, 52.2 MB plain in shards, 3.5 KB each | ~55 MB, ~3.7 KB each |
| Fetch `--depth=1` (received pack) | 120.7 MB | 100+ MB |
| … shards and `state.json` alone | 8.9 MB | ~8 MB |
| … run files alone | 111.7 MB | |
| Blobless fetch `--depth=1 --filter=blob:none` | 0.1 MB | |
| Blobs `check` reads (`state.json`, 20 declarations' shards, pending runs) | 2.5 MB packed, 21.8 MB plain | |
| **Blobless total for `check`** | **2.6 MB** | |
| Load 20 declarations and pending runs (`HistoryView`, best of 3) | **1 360 ms** | |
| Load all shards and pending runs | 8 533 ms | well under 1 s (shards only) |
| **Repository after `git gc`, one year** (fast-import's packing; upper bound) | **≤ 2 753 MB** | open |
| Generation, of which compaction | 5 605 s, 5 122 s (≈ 14 s per daily compaction) | |

**Against the budgets above:**

| Budget | Measured | Verdict |
|---|---|---|
| `check` fetch ≤ ~20 MB | 2.6 MB blobless; 120.7 MB at plain `--depth=1` | Met with the blobless read path; missed without it. |
| `check` load ≤ 2 s | 1.36 s (20 declarations + pending runs) | Met. Loading everything takes 8.5 s, but only `compact`, `history verify` and `stats` do that, outside the PR budget. |
| A year adds ≤ 1 GB to a full clone | ≤ 2.75 GB (upper bound) | **Not shown met.** The upper bound misses by 2.75×; a repacked measurement may come in lower. |

Run files came out 1.7× the estimate (583 KB vs 350 KB). Shards matched it.

**Decision:**

1. **Read path: blobless partial fetch, confirmed by measurement.** `check` downloads 2.6 MB instead of 120.7 MB. Spec 010 confirmed partial clone on every provider (§11.4 there).
2. **Plain `--depth=1` fallback** (a provider without partial clone): shards cost ~9 MB and each retained day of runs ~1.2 MB, so staying under ~20 MB needs `history.retainDays` of about 7–10. Spec 026 lowers retention to that only for such a provider; the default stays 90.
3. **Clone growth (up to 2.75 GB/year): accepted for v1 (option a).** The options were:
   - **(a) Accept for v1.** Developer clones exclude the branch with the negative refspec (Q15, printed by `init`), and CI reads depth-1 blobless. The full history is fetched only by `history verify` (Spec 084) and by anyone who clones every branch. The number is recorded in `docs/reference/history.md` (Size).
   - **(b) Shrink before v1.** Run files are 1.7× the estimate, and the daily rewrite of every shard churns git. Candidates from §12: coarser duration rounding (0.01 ms → 1 ms), leaner run lines, a per-shard run table instead of a timestamp per sample, a smaller default window. Needs a second measurement to show which one pays, and the run doesn't record how the 2.75 GB splits between run files and shards.

   Chosen: (a). Follow-up `FU-006-0001` (after Spec 010) first reruns `TheFullSizeEstimate` with the repack to replace the upper bound, then measures the split between run files and shards and shrinks whichever dominates, before the format becomes a public contract at first release.

**On real providers (Spec 010 §11.5, 2026-12-07).** Spec 010 ran this generator (unchanged, from a spike console) and pushed the year to GitHub, GitLab and Azure DevOps:

- **The repacked year is 1 002 MB** (`git repack -a -d -f --window=250 --depth=50`), not 2 753 MB: FU-006-0001's first step is done. A full clone downloads 1 002 MB on every provider: right at the 1 GB budget.
- **Blobless partial fetch works everywhere**, so no provider needs a lower `retainDays`; the per-provider fallback above is not used.
- **`check`'s read misses its 3 s share on latency, not bytes.** It downloads 4.3 MB, but p95 is 7.3 s on GitHub, 5.5 s on GitLab and 5.6 s on Azure DevOps (1.1 s alone, but four of 20 jobs were slow). GitHub serves these packs at about 1 MB/s, and 3.4 MB of the 4.3 are the ~60 pending run files; GitLab costs about 0.8 s per request, three requests in all. Shrinking shards doesn't help either.

So `FU-006-0001` then: measures the split between run files and shards in the repacked year; shrinks run files and, through a shorter settle time with more frequent compaction, the number of pending runs `check` reads (GitHub's lever); reads `state.json` and the shards in one request (GitLab's); and remeasures `check`'s read against the 3 s share on real providers. (All done; the rest of this section.)

**FU-006-0001: the first steps, in Spec 026 phase 3.**

- Done: fold markers (§6.4) let `check` read `state.json`, its shards and the pending runs in one batch, so a read is a tip fetch plus one blob fetch: two requests, not three (GitLab's lever). The settle time is 6 h, not 24 h (§7.6 step 2), so a daily compaction leaves about one day of pending runs, not two (GitHub's lever).
- Measured since (below): the split. Nothing was shrunk in phase 3: run files stay 583 KB each and the default window stays 100.
- Not verified in phase 3: `check`'s p95 on the real providers. Measured since (below, "The remeasure").

**The split (FU-006-0001, 2026-12-08).** `TheFullSizeEstimate` rerun on the format of Spec 026 phase 3 (fold markers, 6 h settle time), Apple M5 Pro, git 2.50.1, .NET 10: 2 h 23 min (6 799 s generation, 6 159 s of it compaction; the machine was shared with other builds, so times are slower than on 2026-12-01). The same scenario as above.

| Measure | 2026-12-08 | 2026-12-01 |
|---|---|---|
| Run files written | 7 830, 4 566 MB plain, 583 KB each | the same |
| Run files on the branch at the end | 1 950 (30 pending), ~1 137 MB plain | the same |
| Entries | 15 000, 52.2 MB plain in shards, 3.5 KB each | the same |
| Fetch `--depth=1`: shards and `state.json` / run files (each packed alone) | 120.9 MB: 8.9 MB / 111.9 MB | 120.7 MB: 8.9 / 111.7 MB |
| Blobs `check` reads (`state.json`, 20 declarations' shards, 30 pending runs) | 2.5 MB packed, 21.8 MB plain; 2.6 MB with the blobless fetch | the same |
| Load 20 declarations and pending runs / all shards and pending runs | 1 585 ms / 9 773 ms | 1 360 / 8 533 ms |
| **Repository after `git repack -a -d -f --window=250 --depth=50`, one year** | **1 001.9 MB** | ≤ 2 753 MB (fast-import's packing); 1 002 MB in Spec 010 §11.5 |
| … **shards** | **537.6 MB** (54 %) | |
| … **run files** | **448.9 MB** (45 %) | |
| … `state.json` / trees / commits / other files | 0.5 / 13.3 / 1.6 / 0.0 MB | |

- **Shards dominate the year, run files come close.** Shards are 8.9 MB packed at any one time, but every daily compaction rewrites nearly all 256 of them, and the year keeps all 260 versions. Both parts grow by about the same thing: every test result of the year, once as a run-file line and once as a window sample. Over 39.2 M test results (7 830 runs × 5 000 tests), that is about 13.7 bytes per sample in shards and 11.5 bytes per line in run files after delta compression.
- **Pending runs with the 6 h settle time.** The generator compacts at 02:00 and its jobs start 07:00–16:00. At 6 h every run of a day is folded by the next night's compaction, so `check` reads at most one day of pending runs, 30 files, at its worst point (just before compaction). At 24 h a day's runs waited one more night, up to 60 files, which is what Spec 010's M4 read. The tip here is a Monday with its 30 runs pending, the same count under either settle time, so the bytes above (2.5 MB packed for 30 runs and 20 shards) are also the worst point at 6 h. Spec 010 S1 measured 3.4 MB packed for 60 runs on GitHub.
- The loading times are slower than on 2026-12-01 because the machine was busy. The format `HistoryView` loads didn't change in phase 3, beyond one batch instead of two.

**The shrink (FU-006-0001, 2026-12-08): coarser duration rounding.** The candidates were coarser duration rounding, leaner run lines, a per-shard run table and a smaller default window (§12). The maintainer chose rounding alone. It is the one candidate that shrinks both halves of the year and the bytes `check` downloads, since every test result is stored twice. Leaner run lines mostly cut bytes git already deltas away. A run table cuts only shards and touches every fold rule that uses `t`. A smaller window barely changes the year, since each compaction adds the same new samples whatever the window. Measured durations now keep 0.1 ms below 10 ms and whole milliseconds from there (§2). That is the precision Spec 025's text shows. Declared timeout budgets keep 0.01 ms.

`TheFullSizeEstimate` rerun with it, the same machine and scenario: 1 h 54 min (5 496 s generation, 5 027 s of it compaction).

| Measure | 0.01 ms | 0.1 ms / 1 ms | Change |
|---|---|---|---|
| Run file | 583.2 KB | 571.4 KB | −2 % |
| Shards, plain (15 000 entries) | 52.2 MB | 48.7 MB | −7 % |
| Fetch `--depth=1`: shards and `state.json` / run files | 8.9 / 111.9 MB | 7.6 / 94.4 MB | −15 % / −16 % |
| **Blobs `check` reads** (`state.json`, 20 shards, 30 pending runs) | 2.5 MB packed, 21.8 MB plain | **2.1 MB** packed, 21.1 MB plain | **−16 %** |
| Blobless total for `check` | 2.6 MB | 2.2 MB | −15 % |
| Load 20 declarations and pending runs / all shards and pending runs | 1 585 / 9 773 ms | 1 447 / 8 554 ms | (busy machine both times) |
| **Repository after the repack, one year** | 1 001.9 MB | **863.2 MB** | **−14 %** |
| … shards / run files | 537.6 / 448.9 MB | 468.7 / 378.9 MB | −13 % / −16 % |
| … `state.json` / trees / commits | 0.5 / 13.3 / 1.6 MB | 0.5 / 13.5 / 1.6 MB | |

- **The year is under the 1 GB budget**, by 137 MB. The branch still grows by that much every year (git keeps every commit; retention bounds only the tip).
- Durations are the generator's: a log-uniform base from 1 ms to ~3 s with ±15 % noise per run. Real suites have their own spread, so the saving on a real history may differ.
- `check` downloads 16 % fewer bytes. What that does to its read time is measured below.

**The remeasure (FU-006-0001, 2026-12-10): done.** Spec 010 S1 and S2 run again with this year on the three providers (Spec 010 §11.5 has every number):

| | GitHub | GitLab | Azure DevOps |
|---|---|---|---|
| `check`'s read, p95: 20 jobs / alone | 4.2 / 4.6 s | 3.4 / 2.4 s | 4.3 / 0.9 s |
| … in Spec 010 (2026-12-07) | 7.3 / 7.2 s | 5.5 / 5.8 s | 5.6 / 1.1 s |
| Downloaded | 2.2 MB | 2.2 MB | 2.4 MB |
| A full clone's growth | 863 MB | 863 MB | 865 MB |

The clone is inside the 1 GB budget. The read is faster everywhere but still over the 3 s share, so the maintainer raised the share to **5 s** and Spec 038's history stage from 5 s to **7 s** (5 s to fetch, 2 s to load), rather than shrink more: compacting more often would cut the pending runs `check` reads, but rewrites the shards more often and so risks the 1 GB. FU-006-0001 is closed.

## 13. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| Gzip JSON, JSONL or SQLite | Plain JSON. Git already compresses every object with zlib and delta-packs similar ones. Gzip would block those deltas and make diffs unreadable. One format for every store. |
| Version format | `"1.0"` string, as every other schema (the old draft's integer `1` is dropped). |
| Who writes `stats/` | Only `compact`. `record` only adds run files. |
| One stats file or shards | 256 shards by declaration-key hash (§6.2), so `check` reads only what it needs. Measured in §12. |
| Run file content | The slim projection (Q23, §5); the old draft's embedded sessions are dropped. |
| Run file name | §5.4: flat, commit, run id, attempt, hash of environment key and job identity. Same job → same path, whoever records it. |
| Compaction cursor | The `folded` list in `state.json` (§6.1), not a time or a commit. Readers need no git history to find pending runs. |
| Order | By run start time, not record time (§7.1), so backfill and slow jobs land in place. |
| Late runs | Folded with a defined rule (§7.3); a 6 h settle time from the job start keeps them rare (24 h until FU-006-0001, §7.6). |
| Finding pending runs before `state.json` | Fold markers (§6.4): an empty file per folded run, so `check` reads everything in one batch. A hint only; `state.folded` decides. Alternatives dropped: a pending index (one more file to read), moving folded runs to another folder (edits run paths, which Spec 084 relies on). |
| First-attempt failures | No separate counter: Spec 025's flakiness measure is `(flakyRuns + finalFailures) / runs`, and the window holds the same outcomes. `TestBaseline.FirstAttemptFailures` is removed (Spec 004 §7.4). |
| Order key | The job's start time, not the run's (§5.1), so job retries and gated jobs come after earlier attempts. |
| Outcomes not counted | `skipped`, `notExecuted`, `inconclusive` aren't recorded; `timeout` is a failure (§5.2). |
| Duration of a failed run | None (`null` in the window); `BaselineSample.DurationMs` becomes `double?` (Spec 004 §7.4). |
| Multi-targeting | `target` is part of the entry key (Spec 024), as Spec 004 §7.4 already has it. |
| Retention setting | `.xping.yml` `history.retainDays` only; `meta.json` has no settings (the old draft's `retention` is dropped). |
| Window size change | §7.5. |
| Runner name | Never in history: Spec 001 marks it sensitive. The breakdown's Spec 024 line saying it is stored is corrected. |
| Excerpt redaction | Fixed pattern list (§5.3), then Spec 001 normalization, then a 200-character cut. |
| Fold ownership | The fold (counters, window, aliases, retention) is this spec's, since `compact`, `check` and `verify` must share it. Spec 025 keeps the derived numbers (rates, Wilson, quantiles, confidence); Spec 024 the runner slowdown factor; Spec 041 the command and IO. |
| `HistoryStoreKind` | Deleted. Stores are `IHistoryStore` implementations; Spec 069 adds `BundleHistoryStore`, chosen by `history.store`. |
| Per-rule finding counts (Spec 083) | Not in the run file: one change file per commit under `changes/` (Spec 083 §5), so a change counts once whatever the number of jobs, and retention never deletes it. Added to v1.0 (nothing is released). |

## 14. Tests

`Xping.History.Tests`:

- Schema and JSON (phase 1):
  - `TheSampleHistoryValidates` (`samples/history/`) / `EveryFileKindHasSchemaVersionAndKind`
  - `WritingIsCanonical` (same model → same bytes; round-trip equal) / `NoNullIsWrittenOutsideWindowSamples`
  - `DurationsKeepATenthOfAMillisecondBelowTenAndWholeMillisecondsAbove` (theory, 9.94 → 9.9, 9.95 → 10, 12.5 → 13) / `ADeclaredTimeoutBudgetKeepsAHundredthOfAMillisecond`
  - `ANewerMajorMakesHistoryUnavailable` (`XPD014`, `check` goes on) / `ANewerMinorWithUnknownPropertiesReads`
  - `OversizedFilesAreInvalid` / `WritersRefuseFilesReadersWouldReject` / `AnEntryBreakingAnInvariantInvalidatesItsShard` (theory over the §9.3 invariants) / `AnInvalidRunFileIsSkippedWithXPD013`
- Projection (phase 2):
  - `PlantedSecretsPathsAndMachineNamesNeverReachTheRunFile` (a session full of them: messages, stack traces, runner name, display names, source paths; the run file contains none)
  - `WithExcerptOnlyTheRedactedCutMessageAppears` / `EachRedactionPatternMasksItsSecret` (theory, including `DB_PASSWORD=hunter2`, `access_token=abc`, `id_token: x`, `github_token=…`, `dbPassword=hunter`, `accessToken=abc`, `refreshToken: x`, `authToken=x`, `token: Bearer abc123def456ghi`) / `TheExcerptCutKeepsSurrogatePairs` / `ALongWordRunIsRedactedInLinearTime`
  - `RetriesBecomeOneFlakyTest` / `AFinalFailureIsFail` / `TimeoutCountsAsFailure` / `TheRunBlockIsTheFirstWithARunId` / `SkippedAndNotExecutedAreNotRecorded` / `IndistinctExecutionsAreNotRecorded` / `TargetsAreSeparateTests`
  - `ASinglePassingAttemptHasNoAttemptsList` / `AFailedTestHasNoDuration`
  - Over the assembled run (Spec 023): `EachEnvironmentOfTheRunGetsItsOwnFile` / `OnlyTheJobsRunAttemptIsProjected` / `ATestTwoSessionsCannotTellApartIsNotRecorded` / `TwoFilesRunsOfOneTestAreNumberedInOrder` / `TwoAssembliesWithOneKeyWriteTheFirst` / `AnEnvironmentWithoutAnEnvironmentBlockKeysAsDefault`
  - `StartedAtIsTheJobStartThenRunStartThenSessionsNeverTheClock` / `ARetryThatPassesIsInOrderAfterTheFailedAttempt` / `RecordAndBackfillOfOneJobGetOneName` / `TwoLegsWithoutLegIdentityCollide` / `MatrixLegsWithLegIdentityGetTwoNames` / `ACiReRunGetsANewName` / `AJobRetriedInsideOneRunGetsANewName` / `UnsafeRunIdCharactersAreReplaced` / `ACommitShaThatIsNotHexIsRefused` / `AnEmptyJobAttemptIsRefused` / `NoStartTimeIsRefused`
- Fold (phase 3):
  - `FoldingInOrderIsAssociative` (`fold(fold(S, A), B) = fold(S, A ∪ B)`, counters and window, property-style over generated runs)
  - `CountersMatchTheRuns` / `TheWindowKeepsTheNewestN` / `SampleOrderDoesNotDependOnReadOrder`
  - `ALatePassAfterTheLastFailureCounts` / `ALateFailureMovesLastFailure` / `ALateFailureOlderThanTheWindowGivesALowerBound`
  - `AShrunkWindowIsCut` (every shard is rewritten, also those no run touched) / `AGrownWindowFillsFromNewRuns`
  - `MergingEntriesWithoutFailuresSumsRuns` / `MergingIsExactWhenTheOtherEntryIsAllAfterOrAllBefore`
  - `CompactionRefusesADamagedState` (theory: invalid `state.json`, invalid shard, shards without `state.json`, newer major)
  - `RetentionKeepsTheCounters` (450 runs, `retainDays: 30` → after pruning, "0 failures in 450 runs": `runs = 450`, `runsSinceLastFailure = 450`, the old files deleted and out of `folded`)
  - `ARunReaddedAfterPruningIsNotFoldedTwice` / `PrunedBeforeMovesOnlyWhenAFileIsDeleted` / `PendingRunsAreNeverPruned` / `RunsInsideTheSettleTimeStayPending` / `TheSettleTimeIsSixHours` / `ASecondCompactionIsEmpty` / `InvalidRunFilesAreNeitherFoldedNorDeleted`
  - `TheIdentityFixtureCompactsIntoOneBaseline` (`samples/identity/history/`: five FQN runs, then one fingerprinted run → one `fp:` entry with `runs = 6`; the second test stays FQN-keyed). The fixture files stay plain sessions; the test stamps each one with a fixed `run` (provider `gitHub`, one commit and `runId` per file, `startedAt` a day apart in file order) and one `environment`, as `record` does through Spec 008, then projects and compacts them.
  - `AnAmbiguousAliasIsNotApplied` / `AnAliasCoversOnlyEarlierRuns` / `AnAppliedAliasStaysApplied` / `RenamingAFingerprintedTestSupersedesTheNewPair` / `ACopyAfterAdoptionIsSuperseded` / `ConflictingPairsFirstSeenTogetherAreAmbiguous` / `ASupersededPairMakesNoOtherPairAmbiguous` (run 1 `fqn:A→fp:1`; run 2 `fqn:A→fp:2` and `fqn:B→fp:2` → the second is superseded, the third applies) / `OneLateEnvironmentMakesThePairLateEverywhere` / `ALateFqnRunBeforeAnAppliedAliasFoldsIntoTheFingerprint` / `AnAliasInALateRunIsNotApplied` / `AliasStatusDoesNotDependOnWhenCompactRuns` (one compaction vs one per run) / `PendingPairsAreNotStored` / `AStoredAliasKeepsItsOrderAfterRetention` / `AnOlderCommitsJobInAnotherEnvironmentStartsAFreshEntry` / `OneCompactionMatchesCollect` / `APairInsideTheSettleTimeIsSupersededByAnEligiblePair` (reader and compaction agree)
  - Fold markers (§6.4, Spec 026 phase 3): `AFoldMarkerIsNamedAsItsRunFile` / `FoldMarkersFollowTheFoldedList` / `TheHeadShardsAndPendingRunsAreReadInOneBatch` / `AForgedFoldMarkerCannotHideAPendingRun` / `AMissingFoldMarkerOnlyCostsARead`
  - `TheViewUsesTheConfiguredWindow` / `TheViewFoldsPendingRuns` / `TheViewLoadsOnlyRequestedShardsAndAliasSources` / `ReadingEqualsCompactingThenReading` (view over pending = view after compaction, same baselines)
  - `HistoryBaselinesAnswersFindAndForDeclaration` / `HistoryBaselinesReportsTheBranch` / `AnUnloadedKeyHasNoHistory`
- Store (phase 4):
  - `HistoryStoreContract` (abstract, run against `InMemoryHistoryStore`): `AnEmptyStoreHasNoHistory`, `ASnapshotDoesNotSeeLaterChanges`, `AppendNeverOverwrites`, `ConcurrentAppendsAllLand`, `AppendOutsideRunsAndChangesIsRefused` (Spec 083), `TheFirstAppendCreatesMeta`, `TheSecondAppendKeepsMeta`, `ACompactionWritesAndDeletesStatsAndDeletesRuns`, `ACompactionAfterAnotherConflicts`, `ACompactionConflictsWhenAStatsFileIsDeletedMeanwhile`, `ACompactionKeepsRunsAppendedMeanwhile`, `ACompactionCannotWriteRuns`, `ASnapshotFromAnotherStoreIsRefused`, `DeletingAMissingRunIsFine`, `ReadManyMatchesReadAsync`; output paths (Spec 087 §13.1): `OutputsAreCreatedAndReplaced`, `OutputsNeverCommitAlone`, `AnOutputPathInFilesIsRefused`, `AnUnknownPathInOutputsIsRefused`, `ACompactionMayWriteOutputs`, `AnOutputOnlyCompactionCommits`, `ACompactionMayNotDeleteAnOutput`, `ARetryRewritesTheOutputs`
  - `TheSizeEstimateRuns` (the generator at a small scale, through a local bare repo and the real `git`); `TheFullSizeEstimate` (explicit: `-- --filter-method "*TheFullSizeEstimate" --explicit only`) is the manual full-scale run whose result goes in §12.1

## 15. Code changes

| Where | Change |
|---|---|
| `schema/history.schema.json`, `schema/README.md` | Rewritten for §3–§6 (`meta`, `run`, `state`, `shard`), `schemaVersion` `"1.0"`; README status "v1.0 (Spec 006), unreleased". |
| `Xping.History/Model` | `RunFile`, `RunInfo`, `RunTest`, `RunAttempt`, `RunAlias`, `HistoryMeta`, `HistoryProducer`, `StatsState`, `FoldedRun`, `AliasRecord`, `AliasStatus`, `StatsShard`, `StatsEntry`, `WindowSample`, `AttemptOutcome` (`pass`, `fail`, `timeout`). The run outcome is Core's `RunOutcome` (Spec 004 §7.4); no new `TestOutcome`, which would clash with Session's. The environment, timeout budget and signature are Session's `SessionEnvironment`, `TimeoutBudget` and `FailureSignature`; the writer never writes `runner.name`, and the schema refuses a file that has it. |
| `Xping.History/HistoryPaths.cs` | The paths of §3 and `Shard(testKey)` (§6.2). Spec 087 §6.3: `BadgeSvg`, `BadgeJson`, `IsOutput`. |
| `Xping.History/Serialization` | `HistoryJson` (canonical writer, validating reader, size limits), `HistoryRead<T>`, `HistoryReadStatus`, `HistoryWriteException`; the schema as an embedded resource linked from `schema/`. |
| `Xping.History/Projection` | `RunProjection.Project(EnvironmentRun, RunProjectionOptions)` (switched by Spec 023 phase 1, with `RunAttempt`; §5.1, `FU-006-0002`) → `RunProjectionResult`: the environment's `RunFile` (`File`), or a `RunProjectionRefusal` (`NoRunId`, `InvalidCommitSha`, `InvalidJobAttempt`, `NoStartTime`) that Spec 040 maps to its refusal exit code; never an exception for bad input; `RunProjectionOptions` and `RunJob` (§5.1, job input); `RunFileNames`; `FailureExcerpt`, redacting with `SecretScrubber.PatternsOnly` (`Xping.Core/Diagnostics`; Spec 007 phase 2 moved the patterns there and deleted `SecretRedaction`). |
| `Xping.History/Fold` | `HistoryFold`, `HistoryCompaction` + `CompactionPlan` + `CompactionRefusal`, `AliasResolution` (internal), `HistoryOptions` (producer, window, retainDays, failureMessages: plain values; the CLI maps Spec 005's config). |
| `Xping.History/Reading` | `HistoryView`, `HistoryReadOptions`, `HistoryBaselines : IBaselineSource`. |
| `Xping.History/Stores` | `IHistoryStore`, `IHistorySnapshot`, `AppendResult`, `CompactResult`, `InMemoryHistoryStore`. Spec 087 §6.3: the `AppendRunsAsync` overload with outputs; output writes in `InMemoryHistoryStore`'s append and compaction. |
| `Xping.History/HistoryStoreKind.cs` | Deleted. |
| `Xping.Session/Identity/IdentityAliases.cs` | `Collect` takes runs (lists of sessions) in run order; first pair wins: a pair conflicting with one first seen in an earlier run is superseded, conflicting pairs first seen in the same run are ambiguous (Spec 002 §8). |
| `Xping.Core/Rules/Inputs` | `BaselineSample.DurationMs` → `double?`; `TestBaseline.FirstAttemptFailures` removed (Spec 004 §7.4). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | `XPD013 HistoryFileInvalid` (warning), `XPD014 HistoryVersionUnsupported` (warning). |
| `docs/reference/history.md` | New: the layout, the projection, the redaction list, how to query history (for teams, pre-spec §5). |
| `samples/history/` | A small valid tree: `meta.json`, three run files (one with retries and a signature, one backfilled), `state.json`, two shards; an `invalid/` folder for the reader tests. |
| `tests/Xping.History.Tests` | §14; the existing `HistorySchemaTests` rewritten. `samples/identity/history/` is unchanged: the fold test stamps its sessions (§14). |
| `docs/specs/work-breakdown.md`, `docs/specs/foundations/002-test-identity.md`, `docs/specs/foundations/004-findings-and-rule-contract.md`, `docs/specs/foundations/005-config.md` | Done with this spec: Spec 006 link; fold moved from 025 to 006; 041 uses `HistoryCompaction`; 024 no runner name in history; 052 `backfilled`; 004 nullable duration; 005's window-change risk points here; 002 §8 order in history is run order (§7.1); 008 context carries the job start time, run start time and job attempt; 025 flakiness from `flakyRuns + finalFailures`. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- The git store, the writer credential, ref checks (Spec 026); other stores (Spec 069).
- The `record`, `compact`, `history verify` and `stats` commands (Specs 040, 041, 084, 083).
- Derived statistics and confidence (Spec 025); the environment key algorithm and slowdown factor (Spec 024); run assembly (Spec 023).

## 16. Open questions and risks

- **Size** (§12): measured. A repacked year adds 863 MB to a full clone, inside the 1 GB budget (Spec 010 §11.5); accepted for v1. `check`'s history read takes at most 4.6 s at p95 on real providers, inside its 5 s share (it was 3 s; raised by `FU-006-0001`, which also shrank the year, §12.1). The branch still grows by that much every year, with no ceiling.
- **Settle time** of 6 h, measured from the job start, means compacted stats lag up to a day with a daily compaction; readers fold pending runs, so `check` doesn't. A job running longer than 6 h (a self-hosted runner, a raised GitLab timeout), or a `record` job that starts more than 6 h after the job it records, folds late, with §7.3's lower bound. On GitHub and Azure DevOps the job start needs one provider API call per `record`; without a token that allows it, the run start is the fallback and job retries inside one run can tie.
- **Backfill into compacted history** gives late runs (§7.3). Spec 052 §9 backfills before the first `compact` where it can, and says so (XPD082) when it can't.
- **Redaction** can miss a secret format. Opt-in, documented, and the pattern list can grow in a minor.
- **Spec 087 (README badge)**: `badge/xping.svg` and `badge/xping.json` are listed in §3 as output, not history; §11 gains output paths (the `AppendRunsAsync` overload, output writes in a compaction, the exception to "never overwrites") and their contract tests (§14). This spec has no conflicts section; the line is here.
- **Case IDs in keys** can contain test argument values. They are in the customer's own source, in the customer's own repo; accepted.

## 17. Implementation phases

Built on `feat/spec-006-history-format` off `main`, one branch per phase (`phase/spec-006-history-format/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow).

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Schema and model | `1-schema` | §2–§4, §6 shapes, §9.3: schema, model, `HistoryJson`, `samples/history/`, XPD013, XPD014, delete `HistoryStoreKind`; `IdentityAliases.Collect` takes runs, first pair wins (§15, follow-up FU-002-0001). | Schema and JSON tests; Spec 002's alias tests. | — |
| 2. Projection | `2-projection` | §5: projection, outcomes, excerpt and redaction, names. | Projection tests. | 1 |
| 3. Fold and reading | `3-fold` | §7–§10: fold, compaction plan, aliases, retention, `HistoryView`, `HistoryBaselines`; `BaselineSample.DurationMs` nullable; `TestBaseline.FirstAttemptFailures` removed. `IHistorySnapshot` (§11) is pulled in here, since `HistoryView` reads through it. | Fold tests. | 1, 2 |
| 4. Store contract and size | `4-store` | §11, §12: `IHistoryStore`, `AppendResult`, `CompactResult`, `InMemoryHistoryStore`, contract suite; then the size generator and the measured results in §12.1, which need phase 3's fold and are built after it merges. | Store tests. | 1 |
