---
spec: "001"
status: done
depends_on: []
---

# Spec 001: Session Schema v1

> Built in #16 (model), #17 (signature), #18 (importer contract); done 2026-11-29. Follow-ups: `FU-0001`–`FU-0003` in [`followups/backlog.yml`](../followups/backlog.yml).
> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-001-session-schema-v1) (PR #14). This file says exactly what to build.
> Contract: [`schema/session.schema.json`](../../../schema/session.schema.json). Projects: `Xping.Session`, `Xping.Evidence` (importer contract), `Xping.Core` (diagnostics).

## 1. Summary

A session is one producer's record of one test run: one input file, one SDK run, or one `xping capture` re-run attempt. Importers write it, history projects it (Spec 006) and rules read it. This spec fixes:

- the v1 JSON shape and the C# model behind it;
- the failure signature algorithm (version 1);
- that nothing from the pilot SDK is read (§6);
- the `IEvidenceImporter` contract and the first diagnostic codes.

Three values are **stored, never recomputed when read**: the identity key, the environment key and the failure signature. The raw inputs may be gone (history keeps no text), may not be recomputable (an `--env` leg comes from the command line), and history is grouped by these values.

## 2. Conventions

| Topic | Rule |
|---|---|
| Names | camelCase properties, camelCase enum values. |
| Timestamps | ISO 8601, UTC, `Z` suffix (`2026-11-30T09:15:02.123Z`). |
| Durations | `…Ms` properties: a non-negative JSON number of milliseconds, up to 4 decimals (tick precision). Not .NET `TimeSpan` strings: teams query these files from any language. |
| Unknown vs absent | Absent means the producer didn't know. Never write `"unknown"`, `""`, `0` or `null` as a placeholder. Explicit "none" values exist only where none differs from unknown (`timeoutBudget.kind: infinite`). |
| `null` | Readers treat `null` as absent. Writers never write it. |
| Unknown properties | Readers ignore them. An unknown enum value in an optional property is read as absent. In a required property, see §5. |
| Sensitive fields | Marked in the schema with `"x-xping-sensitive": true`. Any writer whose output leaves the machine (history, artifacts, PR comments) drops them. |
| Case | Writers emit exact property names. Readers match them case-insensitively (hand-edited files). |

## 3. Document

### 3.1 Session

| Property | Type | Req. | Notes |
|---|---|---|---|
| `schemaVersion` | string `"major.minor"` | yes | `"1.0"`. See §5. Written first. |
| `producer` | object | yes | `{ name, version }`. Names: `xping-sdk-dotnet`, `xping-import-junit`, `xping-import-trx`, `xping-capture` (re-run attempts, Spec 080 §4.7), `xping-session` (this library's default). |
| `sessionId` | string (uuid) | yes | Importers of JUnit and TRX derive it deterministically (§7); TRX's own `TestRun id` is not read (Spec 021 §9). The session importer keeps the file's (Spec 022 §5). Never random at import. |
| `startedAt` | timestamp | | Absent when the input doesn't say (JUnit without a `timestamp`). Never the import time. |
| `endedAt` | timestamp | | |
| `state` | enum | yes | `complete` or `partial` (the run stopped early: crash, cancel, killed shard). |
| `run` | object | | §3.2. Absent for local runs. |
| `environment` | object | | §3.3. Every importer sets it (§7); the SDK always writes it, host-only outside CI (Spec 061 §4). Optional for other producers. |
| `executions` | array | yes | §3.4. May be empty. |

### 3.2 `run`

Where the session came from in CI. Filled from `ProviderContext` (Spec 008). The CLI's values win over the file's. (Not so for `environment`: a file's environment wins whole, Spec 008 §9.)

| Property | Type | Req. | Notes |
|---|---|---|---|
| `provider` | enum | yes | `gitHub`, `gitLab`, `azureDevOps`. |
| `repository` | string | | As the provider names it: `owner/name`, `group/sub/project`, `org/project/repo`. |
| `runId` | string | | Provider's pipeline/workflow run id. String, because ADO and GitLab ids are not all numeric-safe. |
| `runAttempt` | integer ≥ 1 | | CI-level re-run number ("Re-run failed jobs"). |
| `commitSha` | string | | The commit actually checked out and tested. On GitHub PRs that is the merge commit (`GITHUB_SHA`). |
| `branch` | string | | The branch the run belongs to; for PRs the head branch. |
| `pullRequest` | object | | `{ number, baseBranch, headBranch }`. No author: authorship is detected at check time (Q18, Spec 050). |

No job fields: the job is part of the environment.

### 3.3 `environment`

| Property | Type | Req. | Notes |
|---|---|---|---|
| `key` | string | yes | Opaque to readers. Built once by `EnvironmentKey.Build` (Spec 024 §6: labelled, escaped segments, e.g. `linux-x64/image:ubuntu24/job:ci.yml:test`), or with the leg `--env` names (§7 there); `default` when no part is known. Never empty, never rebuilt. |
| `keySource` | enum | yes | `auto`, or `override` when `--env` set the matrix leg (Spec 024 §7; no config key, Spec 005 §6.7). |
| `runnerClass` | object | | `{ os, arch, image, pool, tags }`. Part of the key, except `tags` (information only, Spec 024 §4.2). |
| `runnerClass.os` | enum | | `linux`, `windows`, `macos`. |
| `runnerClass.arch` | enum | | `x64`, `x86`, `arm64`, `arm`. |
| `runnerClass.image` | string | | Hosted image, e.g. `ubuntu24` (GitHub `ImageOS`). |
| `runnerClass.pool` | string | | ADO agent pool. |
| `runnerClass.tags` | string[] | | GitLab runner tags, sorted ordinal, duplicates and blanks dropped (Spec 024 §4.2). |
| `job` | object | | `{ name, matrixLeg }`. Part of the key. |
| `runner` | object | | `{ name, type, cpuCount }`. Information only, not part of the key (Q4). |
| `runner.name` | string | | **Sensitive.** |
| `runner.type` | enum | | `hosted`, `selfHosted`. |
| `runner.cpuCount` | integer ≥ 1 | | |

### 3.4 Execution

One run of one test. A retried test appears once per attempt.

| Property | Type | Req. | Notes |
|---|---|---|---|
| `identity` | object | yes | §3.5. |
| `target` | string | | Build target of the test binary when one job runs a project for several targets (`net8.0`). Language-neutral and optional: a Python matrix varies the interpreter per job leg instead. |
| `attempt` | object | yes | §3.6. |
| `outcome` | enum | yes | `passed`, `failed`, `skipped`, `inconclusive`, `notExecuted`, `timeout`. JUnit `error` maps to `failed`; TRX `NotExecuted` (how both .NET hosts write a skipped test) maps to `skipped` (Spec 021 §6.1). |
| `durationMs` | number | | |
| `startedAt` | timestamp | | End time is `startedAt + durationMs`. |
| `timeoutBudget` | object | | `{ kind: "declared", ms }` or `{ kind: "infinite" }`. Absent: unknown. |
| `failure` | object | | §3.7. Only on `failed` and `timeout`; may be absent there too (JUnit without a message). |

### 3.5 `identity`

All values are opaque strings here. Spec 002 defines how `key`, `keyKind`, `caseId` and `caseIdSource` are built.

| Property | Type | Req. | Notes |
|---|---|---|---|
| `key` | string | yes | The join key for history. Stored. |
| `keyKind` | enum | yes | `fingerprint` or `fqn`. |
| `fingerprint` | string | | `[TestFingerprint]` value, as written. |
| `fullyQualifiedName` | string | yes | `Namespace.Class.Method`, as written by the producer. |
| `concreteClass` | string | | The class the test ran on, when it differs from the declaring class (inherited tests). |
| `caseId` | string | | One case of a parameterized test. |
| `caseIdSource` | enum | | `producer` (exact, from the SDK) or `displayName` (derived). |
| `displayName` | string | | Raw, as the producer gave it (Q13). |
| `assembly` | string | | Test assembly or project name. |
| `source` | object | | `{ file, line }`. `file` is repo-relative with `/` separators. |

`TestIdentityBuilder` builds `key` and `keyKind` as Spec 002 §3 defines (`fp:…` or `fqn:…`, plus `#<caseId>`). It replaced the interim rule this spec shipped with (`fingerprint ?? fullyQualifiedName` plus `#case:<caseId>`).

### 3.6 `attempt`

| Property | Type | Req. | Notes |
|---|---|---|---|
| `number` | integer ≥ 1 | yes | This test's runs in this job, counting from 1. |
| `origin` | enum | yes | `initial`, `frameworkRetry`, `xpingRerun`. |
| `retryAttribute` | string | | Retry attribute name, when the framework gives one. |

- SDK-observed retries are `frameworkRetry`; `producer` says who saw them.
- `xpingRerun` always means the failed tests ran apart from the rest, so XP005 can say "order-dependent", unless history shows the test flaky on main (Spec 032 §8).
- A CI-level re-run is not an origin. It is a new job, recorded in `run.runAttempt`. Evidence is ordered by `run.runAttempt` → session → `origin` → `number`, and numbered across a job's sessions, by Spec 023 §5.6.

### 3.7 `failure`

| Property | Type | Req. | Notes |
|---|---|---|---|
| `exceptionType` | string | | Full type name as reported. |
| `message` | string | | Raw. **Sensitive.** |
| `stackTrace` | string | | Raw. **Sensitive.** |
| `site` | enum | | `testBody`, `testSetup`, `testTeardown`, `fixtureSetup`, `fixtureTeardown`, `assemblySetup`, `assemblyTeardown`. Absent: unknown. |
| `signature` | object | | §4. Absent when there is nothing to sign. |

### 3.8 Signature object

| Property | Type | Req. | Notes |
|---|---|---|---|
| `version` | integer | yes | `1`. |
| `hash` | string | yes | 16 lowercase hex characters. |
| `dialect` | enum | yes | Stack trace language: `dotnet`, `jvm`, `python`, `javascript`, `go`, or `none` (no frames read). |
| `quality` | enum | yes | `full` (user frames found) or `degraded` (framework frames only, or no frames). |
| `exceptionType` | string | | Copy of `failure.exceptionType`, trimmed. |
| `site` | enum | | Copy of `failure.site`. Not part of the hash. |

The copies let the history projection, which keeps only the signature, still say "NullReferenceException in setup". Neither is sensitive.

### 3.9 Sensitive fields

Exactly: `failure.message`, `failure.stackTrace`, `environment.runner.name`. A test keeps this list and the schema in sync (§10).

## 4. Failure signature, version 1

The algorithm `Xping.Core/Signatures/FailureSignatureFactory` implements today, moved to `Xping.Session` and written down here so other implementations can match it. Changes against today's code: frames read per dialect (step 3; today's rules become `dotnet`, made stricter so other languages' lines aren't read as .NET frames), the dialect in the canonical string, and separator removal (step 4). The golden fixtures (§9) are the reference; this prose explains them.

**Input:** `outcome`, `failure.exceptionType`, `failure.message`, `failure.stackTrace`.

1. **Exception type:** trimmed. Empty or whitespace counts as absent.
2. **Message**, normalized:
   1. `\r\n` and `\r` become `\n`.
   2. Cut to 4 096 characters.
   3. Whitespace runs become one space; trim.
   4. Quoted literals (`"…"`, `'…'`) with no digit, URI or path are copied through as they are, case kept. A quoted literal that is only a path becomes `"<path>"` (same quote). Other quoted literals are treated like the text around them.
   5. The text between literals has these replaced, in this order: GUIDs → `<guid>`; URIs → `<uri>`; paths (two or more segments, Windows or Unix) → `<path>`; ISO timestamps, dates, clock times → `<time>`; `0x…` and runs of 16+ hex digits → `<hex>`; numbers not part of an identifier (`Nullable`1`, `SHA256` stay) → `<num>`. Then it is lowercased (invariant).
3. **Frames** from the stack trace. Xping reads JUnit from any language, so frames are read per **dialect**. Each dialect turns its own trace format into language-neutral frame strings without paths to the machine, line numbers or columns. Everything else in the algorithm is shared.
   1. **Pick the dialect:** the first trace line (after trimming) that matches a dialect's frame pattern decides; only that dialect's lines are then read. Patterns are tried in the order of the table below. A trace no dialect matches gets `dialect: none` and no frames.
   2. **Read frames** with that dialect's rules:

      | Dialect | Frame line | Frame string | Framework roots (examples; full list in code) |
      |---|---|---|---|
      | `dotnet` | A localized "at" word (`at`, `bei`, `à`, `en`, `em`, `in`, `w`, `v`, `в`, `konum`, `場所`, `在`, `於`, `위치`), optionally followed by `:`, an identifier with a dot, a .NET argument list (`()` or comma-separated `<type>` or `<type> <name>`; a type is a short name with no `.` or `:`, array ranks such as `Int32[,]` allowed; never `(Native Method)` or `(Unknown Source)`, which are JVM), then nothing or a location ending `:<word> <number>` (a space after the `:` allowed, as zh-Hant writes it). | `Namespace.Type.Method(args)`. Compiler-generated names (`<Place>d__5`, `<>c__DisplayClass4_0`) rewritten to the declared method; generic arity kept. | Assertion/mocking libraries, test frameworks, IDE and coverage tools, `System.`, `Microsoft.`, `Internal.`, `InvokeStub_` (today's `FrameworkNamespaces`). |
      | `jvm` (Java, Kotlin, Scala) | `at <qualified.method>(<File>.<ext>[:<line>])`, `(Native Method)` or `(Unknown Source)`; no space before `(` (spaces inside the name are allowed, for Kotlin's backticked test names). Reading stops at the first `Caused by:`; `... N more` is skipped. | `pkg.Class.method`. Module prefixes (`java.base/`, `app//`) dropped; lambda ordinals (`lambda$add$0` → `add`; Kotlin 2's `add$lambda$0` and `add$lambda$0$0` → `add`), JVM lambda classes (`Foo$$Lambda$14/0x…`, Java 8's `Foo$$Lambda$1/1283928880` → `Foo$$Lambda`) and anonymous-class ordinals (`Foo$1` → `Foo`) rewritten. | `java.`, `javax.`, `jdk.`, `sun.`, `com.sun.`, `kotlin.`, `scala.`, `org.junit.`, `junit.`, `org.opentest4j.`, `org.assertj.`, `org.hamcrest.`, `org.mockito.`, `io.mockk.`, `org.testng.`, `io.kotest.`, `org.spockframework.`, `org.gradle.`, `org.apache.maven.surefire.` |
      | `python` | Traceback `File "<path>", line <n>, in <function>`, or pytest's `<path>.py:<n>: in <function>` (`--tb=short`). pytest's default long format names no function: its `<path>.py:<n>:` location lines and closing `<path>.py:<n>: <ExceptionType>` line count as frames with no function, written `<path>`. | `<path>:<function>`, path normalized (below). | Paths under `site-packages/`, `dist-packages/`, the standard library (`lib/python3.*/`; on Windows `Python3*/Lib/` or `Python/3.*/<arch>/Lib/`; `<frozen …>`), `_pytest/`, `pluggy/`, `unittest/`. |
      | `javascript` (Node/V8: jest, mocha, vitest) | `at <function> (<path>:<line>:<col>)`, `at <path>:<line>:<col>`, with optional `async ` / `new `; vitest's own `❯ [<function>] <path>:<line>:<col>`. | `<path>:<function>`, path normalized; `Object.<anonymous>` and missing names become `<anonymous>`; a ` [as alias]` suffix is dropped. | Paths under `node_modules/`, `node:` and `internal/` built-ins. |
      | `go` (`go test` output, as gotestsum and go-junit-report write it) | A panic's function line, `<import path>.<function>(<arguments>)`, where the arguments are Go's: hex words with an optional `?`, braces around a struct's words, or `...`; `()` only when the name has an import path (a `/`). Or a test's log line, `<file>.go:<line>: <text>` (`t.Errorf`, `t.Fatal`, `t.Log`). Location lines (`/…/cart.go:17 +0x1c`), `goroutine N [running]:` and `created by …` are skipped. | A function line: `pkg/path.Function`, receivers kept (`example.com/shop/cart.(*Cart).Total`); closure and wrapper ordinals dropped (`TestTotal.func1.2`, `.gowrap1` → `TestTotal`). A log line: `<file>.go`, the only place Go names. | `runtime.`, `testing.`, `reflect.`, the builtin `panic`, `github.com/stretchr/testify/`, `gotest.tools/`, `github.com/onsi/ginkgo`, `github.com/onsi/gomega`. |

   3. **Path normalization** (`python`, `javascript`): `\` becomes `/`; `file://` is dropped. A path under the repository root (`ImportContext.RepositoryRoot`, §7) is made repo-relative (compared without case when the root has a drive letter). Otherwise only its last three segments are kept, so checkout locations (`/home/runner/work/r/r/…`, `/builds/g/r/…`, `D:\a\1\s\…`) don't change the hash of a file at least three directories deep. A shallower file keeps part of the checkout (`D:\a\1\s\src\x.js` → `s/src/x.js`), which is why producers pass the root when they know it.
   4. A frame is a framework frame if it matches one of its dialect's roots. Python and JavaScript roots are matched against the whole slashed path, before step 3.3 shortens it.
   5. Keep the first 5 user frames. If there are none, keep the first 5 framework frames and mark the result degraded.
4. **Separators:** U+001E and U+001F are removed from the exception type, the normalized message and each frame, so step 6 can't collide.
5. **Nothing to sign:** no exception type, an empty normalized message and no frames → no `signature`. A failure without a signature **never groups** with another test's failure and never forms a cluster (XP005, triage, history): consumers never treat it as one shared "null" key. `outcome` still tells a timeout from a failure. Within one test, triage shows its unsigned failures as one "nothing recorded" mode per outcome, so a test that always fails without detail isn't read as failing a new way every run.
6. **Canonical string:** dialect + US + `("timeout" US, if outcome is timeout)` + exceptionType + US + message + US + frames joined by RS, where US = U+001F and RS = U+001E.
7. **Hash:** SHA-256 over UTF-8; the first 8 bytes as lowercase hex.
8. **Quality:** `full` when user frames were found; otherwise `degraded`. A trace in a language with no dialect yet (Ruby, PHP…) gets `dialect: none` and `degraded`, so it matches on exception type and message only. It still works, just more coarsely.

**Go.** gotestsum and go-junit-report write no type and the message `Failed` for every failure. The JUnit importer takes the real message from the text: a panic's value, or the test's log output (Spec 020 §6.2). A `t.Errorf` failure has no stack, so its frame is the file its log line names, and the message carries the rest. Two tests in one file that fail with the same wording, numbers aside, share a signature. That is harmless where signatures are compared, within one test's history (Spec 025 §5.4). A failure left with no message and no frames (go-junit-report's panic, whose trace is in `system-out`; the parent of a failed subtest) gets no signature (step 5).

**Versioning.** Signatures are compared only when `version` and `dialect` are both equal. Adding a dialect does **not** bump the version, as long as every existing dialect fixture keeps its dialect and hash (test `AddingADialectChangesNoExistingFixture`). Then only that language's traces change, from `none` to the new dialect. If an existing fixture would change, the new pattern must be narrowed, or the version bumped. Any change to the shared steps or to an existing dialect's rules or roots bumps the version. Stored hashes are never rewritten. After a bump, older history stops matching until new runs build up.

**Removed with this:** the "unsignable" hash that mixed in the test fingerprint, `errorMessageHash`, `stackTraceHash`, and `ITestIdentityGenerator.GenerateErrorMessageHash` / `GenerateStackTraceHash`.

## 5. Versioning and reading

- `SessionSchema.Current` = `1.0`. `schemaVersion` matches `^\d+\.\d+$`.
- **Additive only within a major:** new optional properties, new enum values. Anything else is a new major and a new schema file (Q22).
- `SessionDocument.Read`:
  - major 1, any minor → read; unknown properties ignored;
  - newer major → `UnsupportedSchemaVersionException`;
  - no `schemaVersion`, an integer (`1`), or anything else → `JsonException`. There is no migration for pilot or draft files (§6).
- An unknown value in a **required** enum (from a newer minor):
  - `outcome`, `attempt.origin`, `identity.keyKind` → the execution is skipped. `Xping.Session` can't reference `Xping.Core`, so `SessionDocument.Read` returns a `SessionReadResult { Session, Skipped }`, where each skipped entry has the execution's index and the reason. `Xping.Evidence` turns each one into XPD004. Guessing a value could turn a failure into a pass or mix histories.
  - `state` → read as `partial`, the cautious reading.
  - `run.provider` → `run` is dropped; `environment.keySource` → read as `auto`; `signature.quality` → read as `degraded`; `signature.dialect` → the signature is dropped (it can't be compared).
- The writer emits `1.0` only.

## 6. No backward compatibility

The pilot SDK (`Xping.Sdk.Core` 1.0.0-rc.x) had no users whose files need reading, so nothing it wrote is read (its Cloud accounts and data are Spec 063's). `LegacySessionImporter` and its v0 test file are deleted. A file without a valid `schemaVersion` is invalid input (XPD002). `sdk-dotnet` moves to this schema instead (Spec 061, `followups/sdk-on-xping-session.md`).

## 7. Importer contract (`Xping.Evidence`)

```csharp
public interface IEvidenceImporter
{
    EvidenceFormat Format { get; }

    // head: the first 4 KiB of the file. Used for --results auto-detect; must not throw.
    bool CanRead(string path, ReadOnlyMemory<byte> head);

    Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken cancellationToken);
}

public sealed record ImportContext(RunContext? Run, SessionEnvironment Environment, string? RepositoryRoot, TimeProvider Clock);

public sealed record ImportResult(IReadOnlyList<TestSession> Sessions, IReadOnlyList<Diagnostic> Diagnostics);
```

- **Stamping, field by field** (`SessionStamping`). *Changed by Spec 008 §9: a file's `environment` wins whole, the context's is used only when the file has none, and `--env` sets only the leg and the key; the field-by-field rule below now applies to `run` only.* For `run` and `environment`, each property the context has wins; each property only the file has is kept (e.g. an SDK-recorded `runner.cpuCount`). Nested objects (`pullRequest`, `runnerClass`, `job`, `runner`) merge the same way, but only when both sides describe the same thing: the same PR number, runner OS, job name or runner name, or that field missing on one side. Otherwise the context's object is taken whole, so a merge never builds a key for a job that never ran. `Run` is null in local runs, so the file's `run`, if any, is kept. *Changed by Spec 024: a stored key is never rebuilt. A context environment is built with its key by `EnvironmentCapture.Build`; `--env` goes through `EnvironmentKey.WithOverride`, which sets the leg and builds the key from that environment's parts (`keySource: override`), on the context's environment and on files written in the same job (Spec 024 §7). In CI a file environment without a job is replaced by the context's (Spec 024 §7.1). A blank `--env` is no override.* Both live in `Xping.Session`, so the SDK builds the same key.
- **Pure mapping.** Identity keys come from the Session identity builder and signatures from the Session signature builder, so every importer produces the same values. Importers never read environment variables.
- **`RepositoryRoot`** is the checkout root (the git work tree), used for path normalization in signatures (§4 step 3.3) and, by importers that read a test's file path, to make `identity.source.file` repo-relative (Spec 020 §5.4). The SDK passes its own `RepositoryRoot` lookup.
- **Deterministic.** The same file and context always give the same sessions. A `sessionId` the importer derives (`SessionIds.Derive`; JUnit and TRX always, Spec 021 §9) is a UUIDv5 in the namespace `cfa6ccb7-1d86-4bc5-9c7f-ff6b6263deeb` over the UTF-8 name made of five fields, each written `<length in UTF-16 code units>:<value>` so no value runs into the next: the SHA-256 of the file's bytes (lowercase hex), the session's index, `run.runId`, `run.runAttempt` and `environment.key`. Absent values are empty, all from the context. The key is the context's after `--env` is applied (Spec 024 §7). Two matrix legs with different keys and byte-identical files still get different ids. Legs or shards that share a key (shards always, Spec 024; GitHub legs without `--env`) get one id for byte-identical files; Spec 023 §5.1 keeps both when their runner names differ. A missing `startedAt` stays absent.
- **One session per producer invocation:** one per input file. `capture` keeps the first run's sessions as imported, one per file, and writes one session per re-run attempt (Spec 080 §4.3, §4.7). Spec 023 assembles the logical run.
- **Errors are diagnostics.** An unknown format, a truncated file or a newer major gives no sessions and an `error` diagnostic. A bad execution is skipped with a `warning`. Exceptions are only for bugs and cancellation. `ImportDiagnostics` holds one wording per code and maps input exceptions (malformed JSON or XML, a missing or unreadable file, a newer major) to their diagnostic; anything else is rethrown. The command maps an `error` on an input to exit code 2 (`ImportResult.HasErrors`).
- Stryker (Spec 068) is not covered; it gets its own contract.

## 8. Diagnostics (`Xping.Core`)

```csharp
public sealed record Diagnostic(
    string Code, DiagnosticSeverity Severity, string Message, string? File = null, int? Line = null, int? Column = null);
// Column added by Spec 005 §8: config errors point at a column. The message never carries the location.

public enum DiagnosticSeverity { Info, Warning, Error }
```

- Codes are defined once in `src/Xping.Core/Diagnostics/DiagnosticCodes.cs` and documented in `docs/reference/diagnostics.md`. A test keeps them in sync, as for exit codes. Codes are never reused.
- Diagnostics are never findings, never block, and can't be suppressed (Q19). Spec 007 serializes them.

| Code | Name | Severity | When |
|---|---|---|---|
| XPD001 | `InputFormatUnknown` | error | No importer can read the file, or the importer called doesn't read its format (a wrong root, Spec 020 §12). |
| XPD002 | `InputUnreadable` | error | Malformed or truncated XML/JSON, or an invalid `schemaVersion`. |
| XPD003 | `SchemaVersionUnsupported` | error | The file's major version is newer than this Xping. The message names both versions. |
| XPD004 | `ExecutionSkipped` | warning | One execution is unusable (e.g. no test name). The rest of the file is read. |

## 9. Fixtures (`samples/`)

| Path | Content |
|---|---|
| `samples/sessions/v1/minimal.json` | Required fields only, one passing execution. |
| `samples/sessions/v1/full.json` | Every property at least once: CI `run`, full `environment`, `target`, a framework retry, a timeout, every `failure.site`. |
| `samples/sessions/v1/partial.json` | `state: partial`. |
| `samples/sessions/v1/future-minor.json` | `schemaVersion: "1.7"` with unknown properties, an unknown optional enum value and an unknown `outcome`. Not schema-valid by design. |
| `samples/sessions/v1/future-major.json` | `schemaVersion: "2.0"`. |
| `samples/signatures/<dialect>/*.json` | One folder per dialect (`dotnet`, `jvm`, `python`, `javascript`, `go`). Each file is one case, `{ source, input: { outcome, exceptionType, message, stackTrace, site?, repositoryRoot? }, expected: { dialect, hash, quality, frames } \| null }`. `source` says where the trace came from; `frames` lets a reviewer check what was read without running the code. Cases per dialect below. |
| | Per dialect, real failures from its runners: **dotnet** xUnit, NUnit, MSTest (assertion failure, NRE, async trace with `--- End of stack trace ---`, one trace per localized "at" word, Windows CRLF, framework-only trace, timeout); **jvm** JUnit 5 via Surefire and Gradle, Kotlin with lambdas, a `Caused by:` chain, `Native Method`; **python** pytest default and `--tb=short`, a unittest traceback, indented source lines that call methods; **javascript** jest, mocha, vitest, async frames, `Object.<anonymous>`; **go** a panic, `t.Errorf` and testify's `assert.Equal` from gotestsum, and `t.Errorf` from go-junit-report. |
| `samples/signatures/none/*.json` | A Ruby trace (`dialect: none`, `degraded`); a message containing U+001F; no type, message or trace (`null`); the parent of a failed Go subtest, which has only gotestsum's `=== RUN` and `--- FAIL` lines (`null`). |
| `samples/signatures/pairs.json` | `{ equal: [{ name, a, b }], different: [...] }`, `a` and `b` shaped like `input` above. Pairs that must hash equal (different GUIDs, paths, line numbers, timestamps, machine, checkout root; one Go failure from gotestsum and go-junit-report, and from Go 1.24 and 1.25) and pairs that must differ (another exception type, another user frame, timeout vs failure, another Go log message). |

Update `samples/README.md`.

## 10. Tests

Projects mirror `src/`. Names are behaviours.

**`Xping.Session.Tests`**
- `EverySampleSessionMatchesTheSchema`: every `samples/sessions/v1/*.json` except `future-minor` and `future-major` validates against `schema/session.schema.json`.
- `ASessionSurvivesARoundTrip`: model → JSON → model is equal, and `full.json` → model → JSON is byte-equal.
- `TheWriterEmitsTheCurrentVersionOnly`
- `ANewerMinorIsReadAndItsUnknownPartsAreIgnored`
- `ANewerMajorIsRefused`
- `AnIntegerSchemaVersionIsRefused`
- `AFileWithoutASchemaVersionIsRefused`
- `AnUnknownOutcomeSkipsTheExecution`
- `AnUnknownStateReadsAsPartial`
- `EverySchemaPropertyIsClassifiedForSensitivity`: walks the schema; the set of `x-xping-sensitive` paths equals the list in §3.9, and every other leaf is in a non-sensitive list kept in the test. A new property must be added to one of them.
- `NoPlaceholderIsWrittenForAnUnknownValue`: a model with no optional values serializes with no optional properties.
- `EverySignatureFixtureHashesAsExpected`
- `EquivalentFailuresShareASignature` / `DifferentFailuresGetDifferentSignatures` (from `pairs.json`)
- `EachDialectIsRecognizedFromItsOwnTrace`
- `NoDialectReadsAnotherLanguagesLines` (Java and JS `at` lines aren't .NET frames, Python source lines aren't frames, and a method call or a dict in a message isn't a Go frame)
- `AGoClosureIsReadAsTheFunctionItIsDeclaredIn`
- `ATraceInAnUnknownLanguageGivesNoneAndDegraded`
- `EveryLocalizedFrameWordIsRecognized`
- `TheCheckoutLocationDoesntChangeTheHash` (python, javascript)
- `SeparatorCharactersInAMessageDontChangeTheCanonicalForm`
- `AFailureWithNothingToSignHasNoSignature`
- `AddingADialectChangesNoExistingFixture`: every fixture's detected dialect and hash are pinned; a new dialect must not change any.
- `SchemaVersionInCodeMatchesTheSchemaFile` (exists; update to the string form)

**`Xping.Evidence.Tests`**
- `AnImporterStampsTheContextsRunAndEnvironment` (fake importer)
- `AFileValueFillsOnlyWhatTheContextLacks` (for `run` and `environment`)
- `ImportingTheSameFileTwiceGivesTheSameSessionId`
- `IdenticalFilesFromTwoMatrixLegsGetDifferentSessionIds`
- `AnEnvOverrideSurvivesTheMerge`
- `ASkippedExecutionBecomesXPD004`
- `AnUnreadableFileGivesADiagnosticNotAnException`

**`Xping.Core.Tests`**
- `DiagnosticCodesMatchTheReferencePage`
- `DiagnosticCodesAreUnique`

Schema validation needs a JSON Schema 2020-12 validator in the test project only (`JsonSchema.Net` 8.0.5, the last MIT release; 9.0 moved to the OSMF EULA). The PR states the reason, as `AGENTS.md` asks. No shipped project gets a new dependency.

## 11. Code changes

| Where | Change |
|---|---|
| `schema/session.schema.json` | Rewrite to §3; no `TODO(spec)`; `$id` stays `urn:xping:schema:session:v1`. `schema/README.md`: version rule as in §5. |
| `Xping.Session/Models` | Reshape to §3. Renames: `EnvironmentInfo` → `SessionEnvironment`, `PullRequestContext` → `RunContext` (+ `PullRequestInfo`), `RetryMetadata` → `Attempt`, new `Failure`, `FailureSignature`, `TimeoutBudget`, `RunnerClass`, `JobIdentity`, `RunnerInfo`. Delete `QuickStatistics`, `AssemblyStatistics`, `TestMetadata`, `TestOrchestrationRecord`, `PrecedingTestRecord`, `TimeoutBudgetSource`, `TestSessionState.Initial`. Builders follow. |
| `Xping.Session/Signatures` (new) | `FailureSignatureBuilder` (public: the SDK and importers call it), moved from `Xping.Core/Signatures`. `SHA256.Create().ComputeHash` for netstandard2.0. `MessageNormaliser`, `StackFrameExtractor`, `StackFrameLookup`, `FrameworkNamespaces` stay in `Diagnostics`; `StackFrameExtractor` becomes one frame reader per dialect (§4 step 3); `FrameworkNamespaces` becomes the `dotnet` roots. |
| `Xping.Session/Identity` | Drop the hash methods and the `fingerprint:parameterHash` mixing; add the interim key rule (`TODO(spec 002)`). |
| `Xping.Session/Serialization` | `SessionDocument` version parsing per §5; delete `LegacySessionImporter` and `tests/…/Serialization/TestData/afbba725-….json`; duration and timestamp converters. |
| `Xping.Session/Store` | No session-level `assemblies` any more: take assemblies from the file-name tags already written, else from `identity.assembly`. Delete `SessionFileHeader` (it read `assemblies` from the file head) and `LocalSessionProperties` (it named `customProperties` keys). An undated session is named by `endedAt`, else by write time, so retention doesn't prune it first. A scoped delete leaves a file it only partly read (newer minor, skipped executions) whole. Reading a file's assemblies now deserializes it; a cheap header or index is left to Spec 006. |
| `Xping.Providers.Abstractions` | The environment and pull-request detectors produced `EnvironmentInfo` and `PullRequestContext`, which the session no longer has. Those shapes move here, unchanged, as the detectors' own output (`TODO(spec 008)`): Spec 008 replaces them with `ProviderContext` and fills `run` and `environment`. |
| `Xping.Evidence` | `IEvidenceImporter`, `ImportContext`, `ImportResult`. |
| `Xping.Core/Diagnostics` (new) | `Diagnostic`, `DiagnosticSeverity`, `DiagnosticCodes`. `docs/reference/diagnostics.md`. |
| `Xping.Core/Signatures` | Delete; callers use `failure.signature`. |
| `Xping.Core/Triage` | Delete `ParallelSensitiveProvider` and `TimeSensitiveProvider` (it read the dropped `utcOffset`/`timeZoneId`), with their finding kinds and constants, and `ReproTarget` (it read `customProperties`). Adapt `RetryProvider` to `attempt`: the configuration is the `retryAttribute` only (no limit, reason or delay), and a masked pass needs an earlier failed attempt in the same run. Adapt `FailureModeProvider` to `failure` and `failure.signature` (dropping the `FailureSiteMember` and message-hash paths). Executions have no id: ties break on their position in the session. `RevisionContext` reads `run.commitSha` and `run.branch`. `SessionView` reads `state: partial` instead of session statistics; `SessionSource` stops using `assemblies`. Spec 060 inventories what is left. |

Done when: `dotnet build` is clean, `dotnet test` passes for Session, Evidence, Core and the CLI integration tests, and `dotnet format --verify-no-changes` passes.

## 12. Out of scope

- Identity and case-ID rules (Spec 002), the environment key algorithm (Spec 024), filling `run` from the provider (Spec 008).
- Importer implementations (Specs 020–022), run assembly (Spec 023), the history projection (Spec 006).
- The SDK writer API and moving `sdk-dotnet` onto this model (Spec 061).

## 13. Implementation phases

Built on `feat/spec-001-session-schema` off `main`. Each phase is a branch off it (`phase/spec-001-session-schema/<n>-<name>`) with a PR into the feature branch; the feature branch merges into `main` after phase 3 (`AGENTS.md`, Workflow). Every phase leaves the build clean and its tests passing.

| Phase | Branch suffix | Covers | Tests from §10 | Depends on |
|---|---|---|---|---|
| 1. Model and serialization | `1-model` | §2, §3, §5, §6; the `schema/` rows of §11; `Xping.Session/Models`, `Identity` (interim key), `Serialization`, `Store`; the `Xping.Core/Triage` row of §11 except the switch to `failure.signature`, because the dropped fields break it. `failure.signature` exists but stays unset. Triage keeps using `Xping.Core/Signatures` for now: `FailureSignatureFactory` is adapted to read `failure.exceptionType`, `message` and `stackTrace` and loses its `ErrorMessageHash` path; `FailureModeProvider` keeps calling it. The session fixtures of §9. | Schema, round-trip, versioning, unknown-enum, sensitivity, no-placeholder tests | — |
| 2. Failure signature | `2-signature` | §4: `FailureSignatureBuilder` in `Xping.Session/Signatures`, the four dialects, path normalization; builders set `failure.signature`; delete `Xping.Core/Signatures` and switch `FailureModeProvider` to `failure.signature`, with missing signatures never grouping (§4 step 5). The signature fixtures of §9. | Signature, dialect, localized-word, checkout-location, separator tests | 1 |
| 3. Importer contract and diagnostics | `3-importer` | §7, §8: `IEvidenceImporter`, `ImportContext`, `ImportResult`, field-by-field stamping, deterministic session ids, the fake importer; `Diagnostic`, `DiagnosticCodes`, `docs/reference/diagnostics.md`. | `Xping.Evidence.Tests`, `Xping.Core.Tests` diagnostics tests | 1 (can run alongside 2) |

Phase 2 carries the most risk: four dialects, each needing real traces as fixtures.

