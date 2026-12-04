---
spec: "020"
status: done
depends_on: ["001", "002"]
---

# Spec 020: JUnit Importer

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-020-junit-importer) (R4, Q3, Q13). This file says exactly what to build.
> Contract: `IEvidenceImporter` (Spec 001 §7). Projects: `Xping.Evidence` (`JUnit/`, and `Results/` shared with Spec 021). No schema change. No new diagnostic code.

## 1. Summary

JUnit XML is the input every test runner can write (pre-spec R4). This spec reads one JUnit file into one session v1. It fixes:

- how a file is recognized and read safely (§4);
- how each `testcase` becomes an identity, through Spec 002's name and case rules (§5);
- outcomes, failures and the failure site (§6);
- retries: the elements some writers add, and repeated testcases (§7);
- durations and times (§8);
- the session around the executions (§9);
- what each common writer produces, retries included (§10);
- the parts Spec 021 (TRX) reuses (§11).

Rules of thumb: **absent beats guessed** (Spec 001 §2), and **two tests are never read as one test's attempts**. JUnit is loose, so whenever a value can't be read for sure, it is left out.

Retries in JUnit are a weak source. XP005 doesn't rely on them; `xping capture` is the main source (Q3, Spec 080).

## 2. Conventions

As Spec 001 §2. Also:

| Term | Meaning |
|---|---|
| Writer | The tool that wrote the file: JunitXml.TestLogger, xUnit's own reporter, Surefire, Gradle, pytest, jest-junit, or any other. |
| Leaf suite | A `testsuite` element with at least one `testcase` child. |
| Suite chain | The `name` attributes of every `testsuite` around a testcase, outermost first. A missing name is an empty string. |
| Element names | Matched by local name, ordinal, in any namespace. Attribute names: local name, no namespace. |
| Rooted | Starts with `/`, `\\` (UNC), or a drive letter followed by `:\` or `:/`. The same on every host: never `Path.IsPathRooted`, so a Windows report reads alike on a Linux runner. |
| .NET suite | Walking outward from a testcase, the first enclosing `testsuite` whose `name` ends in `.dll` or `.exe` (ordinal, ignoring case), however deep; class-named suites nested inside it don't stop the walk. JunitXml.TestLogger and xUnit v3's own writers write one. Writers that don't are not recognized (§10, §17): .NET converters (trx2junit, NUnit's JUnit transform) and xUnit v2's console runner, which names each suite after its test collection (`Test collection for Acme.Shop.Tests.CartTests`). |

## 3. API (`Xping.Evidence/JUnit`)

```csharp
public sealed class JUnitImporter : IEvidenceImporter
{
    // producerVersion: the Xping version, written to producer.version. The CLI passes its own;
    // tests pass a fixed one so expected sessions don't change with every build.
    public JUnitImporter(string producerVersion);

    public EvidenceFormat Format => EvidenceFormat.JUnit;
    public bool CanRead(string path, ReadOnlyMemory<byte> head);                                   // §4.1
    public Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken ct); // §4–§9
}
```

- One session per file (Spec 001 §7), whatever the number of suites.
- Pure and deterministic: no environment variables, no clock, no network. `context.Clock` is not used.
- Errors are diagnostics (§12). Exceptions only for bugs and cancellation, mapped by `ImportDiagnostics.FromException`.

Registering the importer for `--results` auto-detection is the commands' job (Specs 038, 040).

## 4. Reading the file

### 4.1 Recognizing it (`CanRead`)

`true` when the first element in `head` is `testsuites` or `testsuite`. Before it, only a BOM, the XML declaration, comments, processing instructions, a `DOCTYPE` and whitespace may appear. The path and extension are not used. Never throws: a head that isn't XML, is empty, or ends before the first element gives `false`. TRX (`TestRun`) and session files (`{`) are never read as JUnit.

`ResultXml.RootElement(head)` does the scan; Spec 021 calls it for `TestRun`.

### 4.2 Safe XML

`ResultXml.CreateReader(Stream)` is the one reader setup, shared with Spec 021:

- `DtdProcessing.Ignore` and no `XmlResolver`. A `DOCTYPE` is skipped, never resolved; no entity is expanded, so no file or URL is read and no "billion laughs" grows. An undefined entity reference is then malformed XML (XPD002).
- Streaming, one pass, no recursion: nested suites are tracked on an explicit stack, so a deeply nested file can't overflow the stack.
- `system-out`, `system-err` and `properties` are skipped without reading their text into memory.

The importer reads the file's bytes once: they feed the session id hash (Spec 001 §7) and the reader.

### 4.3 Structure

- The root is `testsuites` or `testsuite`. Any other root gives XPD001.
- `testsuite` may nest to any depth, under either root. Each `testcase` belongs to its nearest `testsuite`; a `testcase` directly under `testsuites` has an empty suite chain.
- Unknown elements and attributes are ignored, with their content.
- Count attributes (`tests`, `failures`, `errors`, `skipped`, `assertions`) are not read or checked. Writers disagree on them, and a wrong count says nothing about a test.
- Malformed XML anywhere (truncated, unbalanced, bad encoding) gives XPD002 with line and column, and **no session**. A file read half-way is not a partial session: the missing part could be any test.

## 5. Identity

### 5.1 Names

For each `testcase`:

1. `name`, trimmed. Missing or blank: the testcase is skipped with XPD004, at the line of the `testcase`. The message counts testcases, not executions (`Testcase 4 was skipped: it has no name.`; a new `ImportDiagnostics.TestcaseSkipped` wording), since one testcase can expand into several executions (§7.1). Its index is the testcase's position among all `testcase` elements of the file, from 0.
2. `classname`, trimmed. Missing or blank: the nearest suite name that is not a binary or a path (doesn't end in `.dll` or `.exe`, contains no `/` or `\`). If there is none, the class is absent.
3. **In a .NET suite:** `TestNames.FromResult(class, name, escaping)` (Spec 002 §4.3) gives the run name, escaping per §5.2. Then `ResultIdentities.Builder(resultName, displayName: raw name attribute, escaping, context.Fingerprints)` (Spec 002 §6.3) parses the case (§5.1 there), joins the fingerprint lookup, and sets `fullyQualifiedName`, `concreteClass`, `fingerprint` and `displayName`.
4. **Anywhere else:** the run name is `class + "." + name` (just `name` without a class), whitespace runs collapsed to one space. No case ID, no lookup (`ResultIdentities.Builder` gets a `parseCase: false` flag and a `ResultName` with `MethodRecovered: false`). `displayName` is the raw name.
5. The importer adds `assembly`, `target` and `source` (§5.3, §5.4).

The display name is kept raw (Q13). The importer never decides that a name is unsafe: the case-ID builder and the session builder do (Spec 002 §5.3, §7). An unsafe name is XPD006, never an error.

**Other languages.** Spec 002 §4 and §5.1 are .NET rules. Applied to other languages they would misread titles: jest's `adds (once)` and `adds (twice)` would become two cases of one method `adds`, and a demotion (Spec 002 §7) would then merge two distinct tests' histories. So outside a .NET suite every testcase is one whole name, with no case (step 4). Each title, and each pytest `test_x[1-2]` or JUnit 5 `add(int, int)[1]` case, gets its own FQN key. Specs 072–074 replace this with each language's own rule (Spec 002 §4.5); keys are stored, so that change starts new keys once for that language (§17).

### 5.2 Display-name escaping

Only xUnit's own JUnit writers escape the display name once more (Spec 002 §5.1). xUnit v3's (the in-process runner's `-result-junit`, and `--report-xunit-junit` under Microsoft.Testing.Platform) are told apart by the .NET suite's name: a rooted path (§2), ending in `.dll` or `.exe` like every .NET suite name (`/home/…/Tests.dll`, `D:\a\…\Tests.exe`). JunitXml.TestLogger writes the file name only (`Tests.dll`). Such a testcase gets `DisplayNameEscaping.Backslash`; every other one `None`. xUnit v2's console (`-junit`) escapes too, but writes no .NET suite (§2), so its testcases get the non-.NET rules of §5.1 step 4 and keep their escaping (§10).

The rule is per suite, not per file: a merged file can hold both writers. Phase 1 confirmed it on full captures of both v3 writers and JunitXml.TestLogger (§10).

### 5.3 Assembly and target

From the .NET suite's name, after `\` → `/`:

- `assembly`: the last path segment without the extension (`Acme.Shop.Tests`).
- `target`: a .NET target framework moniker (TFM): `net<major>.<minor>` with an optional platform suffix (`net10.0`, `net8.0-windows`), `netcoreapp<major>.<minor>`, `net<2–3 digits>` (`net48`) or `netstandard<major>.<minor>`. Checked in order: the segment before the file name, if it is a TFM; else, if that segment is an artifacts-layout folder (below), its target; else, if it is a runtime identifier (`<os>[-<qualifier>]-<arch>`, `arch` one of `x64`, `x86`, `arm64`, `arm`, `s390x`, `ppc64le`, `loongarch64`, `riscv64`: `win-x64`, `linux-musl-x64`), the segment before it, if it is a TFM. Otherwise absent. An artifacts-layout folder (`UseArtifactsOutput`: `<config>[_<tfm>][_<rid>]`) is a segment with a `_` whose last `_`-separated TFM part is the target (`debug_net8.0`, `release_net8.0_win-x64` → `net8.0`; Spec 061 §6); RIDs have no `_`, so it is checked before them. The TFM check comes first, so `net8.0-windows` is never taken for a runtime identifier.

No .NET suite: both absent. JunitXml.TestLogger writes no path, so its results never carry `target` (§17). Spec 021 reads the same values from TRX's `TestMethod codeBase` path with the same helper (`DotNetOutputs.Parse`), so JUnit and TRX of one run agree on `assembly` (Spec 021 §5.3; `storage` is lowercased, so it is only a fallback).

`target` matters: one job that runs a project for two targets writes the same test twice, and only `target` keeps the two from looking like retries or a collision (Spec 001 §3.4, Spec 002 §7).

### 5.4 Source

`identity.source.file` from the `testcase`'s `file` attribute (JunitXml.TestLogger for xUnit and MSTest, not NUnit; pytest's legacy family, jest-junit with `addFileAttribute`, GitLab-style files), via `SourcePaths.RepoRelative(file, context.RepositoryRoot)` (`Xping.Session`, Spec 061 §3):

- `\` → `/`, a leading `./` dropped. The repository root is normalized the same way, without a trailing `/`.
- Rooted (§2) and under the repository root: made relative. "Under" means the root followed by `/`, so `/home/r/acme` never matches `/home/r/acme-other/x.js`. Compared without case when the root has a drive letter.
- Anything else is dropped (no `source`): rooted elsewhere, a `..` segment, no repository root, or **relative**. A relative path is relative to the runner's working directory, which the file doesn't name: pytest run in `services/api` writes `tests/test_orders.py`. Read against the repository root it would point at the wrong file.

`line` is never read. Writers disagree on whether it counts from 0 or 1 (pytest's legacy family writes 0-based lines), and a wrong line points a reviewer at the wrong code.

### 5.5 What is never read

`hostname`, `properties`, `system-out`, `system-err`, `id`, `package`. `hostname` is the runner name, which is sensitive (Spec 001 §3.9); properties hold system properties and environment values, sometimes secrets. None of it reaches the session.

## 6. Outcomes and failures

### 6.1 Outcome

The `testcase`'s own result, from its children:

| Children | Outcome |
|---|---|
| A `failure` or `error` | `failed` |
| Else a `skipped` | `skipped` |
| None of these | `passed`, unless a later testcase of its attempt group follows it (§7.2) |

- `error` and `failure` both mean `failed` (Spec 001 §3.4). The difference (an unexpected exception vs an assertion) stays in `exceptionType`.
- A failure outranks a skip.
- JUnit has no timeout, inconclusive or not-executed result. The importer never infers `timeout` from a message or exception type; such a test is `failed`. TRX does report timeouts (Spec 021); the signature of the same failure differs between the two, accepted (§17).
- `timeoutBudget` is never set.

### 6.2 Failure fields

From the first `failure` or `error` child, in document order. Later ones are ignored.

| Field | From |
|---|---|
| `exceptionType` | The `type` attribute, trimmed. Absent when blank, or when it only names the element (`failure`, `error`, ordinal ignoring case): some writers put the element name there, which is no type. |
| `message` | The `message` attribute, as written. Absent when blank. When the type is absent and the message is exactly `Failed` (ordinal), it names the outcome, not the failure: gotestsum and go-junit-report write it for every Go failure, so it would give every Go failure one signature. The message is then taken from the text (below), or absent. |
| `stackTrace` | The element's text (text and CDATA), trimmed at both ends. Absent when blank. Writers put different things there (a trace, the message and a trace, pytest's source excerpt); it is kept raw. |
| `site` | §6.3. |
| `signature` | Built by the session builder from the fields above and `context.RepositoryRoot` (Spec 001 §4). The dialect is found from the trace, not the writer. |

Nothing is moved between fields: a message only in the text stays there. The signature still works from type and frames. The one exception is Go's `Failed`, whose writers put the message only in the text and give no type:

- a line `panic: <value>` gives `<value>`, without a trailing `[recovered]` or `[recovered, repanicked]` (Go 1.24 and 1.25 write the same panic differently);
- otherwise the test's log output does: from the first `<file>.go:<line>:` line until gotestsum's next `=== ` or `--- ` line, each line trimmed and stripped of that prefix, empty lines dropped, joined with `\n`. Further lines of one entry are kept: testify's `assert.Equal` writes an empty log line and its message below it;
- otherwise the message is absent. With no text left either, as go-junit-report writes a panic (its trace goes to `system-out`, §5.5) and a parent whose subtest failed, the execution has no `failure`.

The text stays the trace; Spec 001 §4's `go` dialect reads it.

### 6.3 Failure site

Set only when the writer says it. pytest's `error` messages start with `failed on setup with ` or `failed on teardown with ` (ordinal): the site is `testSetup` or `testTeardown`. Otherwise absent (unknown). No other writer states a site in JUnit.

## 7. Attempts

### 7.1 Inside one testcase

Surefire's `rerunFailingTestsCount` writes earlier or later runs inside the `testcase`:

- `flakyFailure`, `flakyError`: a failed run of a test that passed in the end.
- `rerunFailure`, `rerunError`: a failed re-run of a test that failed every time.

Each has `type` and `message` attributes and a `stackTrace` child for the trace. A testcase expands into attempts in this order:

1. its own `failure` or `error`, if any (failed, §6.2);
2. each `flaky*` and `rerun*` child, in document order (failed; fields as §6.2, trace from `stackTrace`);
3. a `passed` attempt, when the testcase has no `failure` or `error`.

A skipped testcase is one skipped attempt; retry children on it are ignored. Without retry children the testcase is one attempt.

### 7.2 Repeated testcases

Some writers repeat the `testcase` instead (Gradle's test-retry plugin, §10). Testcases are one test's attempts when they share the **attempt group**: the same `testsuite` **element** (not just its name), the `file` attribute, and the class and name as read in §5.1 steps 1–2 (trimmed, before any parsing). Their attempts are concatenated in document order.

**A run followed by its retry didn't pass.** pytest-rerunfailures writes each failed run it re-ran as an empty `testcase`, with no `failure` or `error` (§10). Writers only retry failures, so outside .NET suites (§2) a testcase with no result that is followed by another testcase of its group is `failed`, with no failure fields (so no signature, Spec 001 §4 step 5). Gradle's test-retry writes the failure on each run, so this changes nothing there. Not in .NET suites: there, two cases that print alike in one suite are one test's two cases (Spec 002 §13), and no .NET writer repeats a testcase for a retry, so the rule would only turn real passes into failures.

**pytest's teardown error.** When a test fails in its call and then errors in teardown, pytest closes the first `testcase` and writes a second one with the same names in the same suite, holding only an `error` whose message starts with `failed on teardown with `. That is the same run, not a retry: such a testcase, when the testcase before it in its group has a `failure` or `error`, adds no attempt and is ignored (the call failure already explains the run). After a testcase with no result it is a run of its own: when a test passes its call but errors in teardown, pytest writes one testcase holding the `error`, and pytest-rerunfailures writes the runs it re-ran as empty testcases before it.

The group is the element, not the suite name, so that two tests that print alike in different suites are never read as attempts of one test: jest-junit writes one `<testsuite name="utils">` per file that has a top `describe('utils')`, and doesn't name the file. They then share a key with attempt 1 each, which Spec 002 §7 sees as a collision when their assembly and target also match (outside .NET suites both are absent, so they always do): the method is demoted or marked `indistinct`, with XPD006. Coarse, never mixed. The same text twice in one suite of one file is still read as retries (§17).

### 7.3 Numbering

Within an attempt group, attempts are numbered from 1 in order. Attempt 1 has origin `initial`, later ones `frameworkRetry` (Spec 001 §3.6: a retry the reporting tool saw). `retryAttribute` is never set: JUnit doesn't name one.

`xping capture` writes one file per attempt and sets `xpingRerun` itself after import (Spec 080); this importer never writes that origin.

## 8. Durations and times

- **`durationMs`** from the `testcase`'s `time` attribute: seconds, invariant culture, `NumberStyles.Float` (pytest and jest-junit write plain decimals; exponents are allowed). Negative values are rejected before scaling. Then × 1000, rounded to 4 decimals, kept when the result is finite and fits a duration (checked after scaling, so `1e306` is absent, not infinite, and so is `1e20`); a `-0` from rounding is written `0`. Anything else (`1,234.5`, empty, negative, `NaN`) is absent, without a diagnostic.
- A **skipped** attempt has no `durationMs`: writers put `time="0"` on tests that never ran, and Spec 001 §2 forbids `0` as a placeholder. On a run test, `0` is a real measurement rounded by the writer and is kept.
- A testcase that expands into several attempts (§7.1) has one `time` for all of them, and writers don't say which run it measured. Every attempt's duration is then absent, unless the retry element carries its own `time`, which goes to that attempt. Coarse: durations come only from passing attempts anyway (Q16).
- **Timestamps** (`testsuite timestamp`, and a `testcase timestamp` some writers add) are read only with an offset or `Z` (`2026-11-30T09:15:02Z`, `…+01:00`), via `ResultTimestamps.Parse`, and converted to UTC. Without an offset the time zone is unknown (Surefire writes local time, Gradle and jest-junit UTC, with the same shape), so the value is absent. Never the import time.
- **Execution `startedAt`**: the `testcase timestamp`, when readable. Otherwise absent. On an expanded testcase (§7.1) it is absent for every attempt, as the duration is, unless a retry element carries its own `timestamp`.
- **Session `startedAt`**: the earliest leaf-suite timestamp, only when every leaf suite has a readable one, there is at least one leaf suite, and no testcase sits outside a suite (directly under `testsuites`). **`endedAt`**: the maximum over leaf suites of timestamp + `time` (suites run in parallel, so the one that started last isn't always the one that ended last), under the same conditions, with every leaf suite having both. Otherwise absent: a bound over some tests only would be wrong.

## 9. Session

| Property | Value |
|---|---|
| `producer` | `{ name: "xping-import-junit", version: producerVersion }` (§3). |
| `sessionId` | `SessionIds.Derive(bytes, 0, context)` (Spec 001 §7). JUnit `id` attributes are not UUIDs and are not read. |
| `startedAt`, `endedAt` | §8. |
| `state` | `complete`. A JUnit file can't say it is partial; a truncated one is an error (§4.3). A shard that wrote no file is not detected (Spec 023 §5.7). |
| `run`, `environment` | None from the file. `SessionStamping.Stamp` takes both from the context (Spec 008 §9: a file environment would win whole, and JUnit has none worth keeping; `hostname` is never read, §5.5). |
| `executions` | In document order, attempts of one testcase in §7.1 order. |

Then, as every importer: `TestSessionBuilder.Build()` resolves cases (Spec 002 §7); `IdentityNotes` become XPD006; `ImportDiagnostics.TestsWithoutFingerprint` gives one XPD005 for the file.

## 10. Writers

One captured sample per writer, with retries turned on where the writer has them (§13). "Keeps" answers the breakdown's question: does the file keep every attempt, or only the last? Every row was confirmed by its phase's capture.

| Writer (version pinned at capture) | Folder | Retries turned on with | In the file | Keeps |
|---|---|---|---|---|
| trx2junit, NUnit's JUnit transform, other .NET converters | — | — | Suites named after classes, so not a .NET suite (§2): whole names, no case, no fingerprint (§17) | — |
| JunitXml.TestLogger 8.1.0 over VSTest (xunit.v3 4.0.3, NUnit 4.6.1, MSTest 4.5.3) | `junitxml-logger/` | NUnit `[Retry(3)]`, MSTest `[Retry(3)]` (xUnit has no built-in retry) | One `testcase` per test: the framework retries inside the test and reports the last run. One suite named after the binary's file name (no path, so no target). No XML declaration; suite timestamps without an offset (absent, §8); `type="failure"` on every failure (no exception type, §6.2); `file` with the absolute source path for xUnit and MSTest, not NUnit. xUnit v3 4.x needs `IsTestingPlatformApplication=false` to run under VSTest on the .NET 10 SDK | Last only |
| xunit.v3 4.0.3 under Microsoft.Testing.Platform 2.5.3, `--report-xunit-junit` | `xunit/` | `--retry-failed-tests 2` (Microsoft.Testing.Extensions.Retry 2.5.3) | One report per attempt, under `Retries/<id>/<n>/`; each holds only the tests that attempt ran (8, then 3, then 2). The report published to the results directory is a copy of the last attempt's, so on its own it lacks every test that passed earlier. Suite named by the binary's rooted path; no XML declaration; failures carry no `type` | Every attempt, one file each; one session each, every execution attempt 1. Joining them is Spec 023's and Spec 080's job |
| xunit 2.9.3, xunit.runner.console 2.9.3 `-junit` | `xunit/` | — (no built-in retry) | Suites named after test collections (`Test collection for <class>`, or a custom `[Collection]` name), never the binary: not a .NET suite (§2). Read with the non-.NET rules: the run name is `classname.name` with the class twice (`Acme.Shop.Tests.CartTests.Acme.Shop.Tests.CartTests.AddsAnItem`), no case ID, no fingerprint, no assembly, and the escaping stays. Failures carry the real exception type. Teams on xUnit v2 import TRX or use JunitXml.TestLogger | — |
| maven-surefire-plugin 3.6.1, JUnit Jupiter 5.14.5, Maven 3.9.16 | `surefire/` | `-Dsurefire.rerunFailingTestsCount=2` | One report per class, suite named after it. One `testcase` per test: the first failure as `failure`/`error`, then `rerunFailure`/`rerunError` children for later failed runs, or `flakyFailure`/`flakyError` children before a final pass (§7.1), each with `type`, `message` and a `stackTrace` child, no `time`. Parameterized cases named `pricedItem(int, String)[1]`. No suite `timestamp`; a `flakes` count on the suite | Every attempt |
| Gradle 8.14.8, org.gradle.test-retry 1.6.6, JUnit Jupiter 5.14.5 | `gradle/` | `retry { maxRetries = 2 }` | One report per class. Each round of retries repeats the `testcase`s after all the first runs, in order (§7.2), each with its own `time` and `failure`. The message starts with the exception type (`org.opentest4j.AssertionFailedError: expected: …`), so the same failure signs differently from Surefire's (§17). Every error is a `failure`. Parameterized cases are named by their display name only (`[1] 1, a`), without the method (§17). Suite timestamp in UTC with `Z` | Every attempt |
| pytest 8.4.2, pytest-rerunfailures 16.7 (`junit_family` default `xunit2`) | `pytest/` | `--reruns 2` | One suite `pytest` under `testsuites`; `classname` is the module (`tests.test_cart`). Each run that was re-run is an empty `testcase` (no `failure`, read as failed by §7.2); the last run holds the `failure` or `error`. No `type`; the message is pytest's one-line summary; the text is the `--tb` traceback. Setup and teardown errors as §6.3, the teardown one as a second testcase after a call failure (§7.2). Suite timestamp with offset | Every attempt (earlier failed runs without details) |
| jest-junit 16.0.0, jest 30.5.2 | `jest-junit/` | `jest.retryTimes(2)` | One `testcase` per test with its final result only; a test that failed then passed is a plain pass. `classname` and `name` are both the full title. Failures carry no `type` or `message`, only the text. Suite timestamp without offset (absent, §8) | Last only |
| gotestsum 1.13.0, go 1.25.14, testify 1.11.1 | `gotestsum/` | `--rerun-fails=2` | One suite per package, named by its import path; `classname` is the import path, `name` the test, subtests as `TestPricedItem/two` (whole names, §5.1). Every failure has `type=""` and `message="Failed"`; the text is the test's whole output with `=== RUN` and `--- FAIL` lines, and a panic's goroutine trace (§6.2). Failures come first, then skips and passes. Each round of retries repeats the failed testcases after the first run's (§7.2); a passing retry repeats the testcase with no `failure`. After a panic gotestsum runs no retries. A skip's `message` is the test's output. One `go.version` property per suite; no `hostname` | Every attempt |
| go-junit-report 2.1.0 (`go test -v 2>&1 \| go-junit-report`), go 1.25.14 | `go-junit-report/` | — (no retry) | One suite per package, as gotestsum. Every failure has `message="Failed"` and no `type`; the text is the test's log lines only. A panic goes to the suite's `system-out`, so its failure is empty. A parent whose subtest failed is an empty failure too | — |
| GitLab-compatible (any writer GitLab's unit test reports accept) | `generic/` | — | Hand-written from GitLab's documented format: a `testsuite` root, nested suites, `file`, missing optional attributes, repeated testcases | — |

A writer that keeps only the last attempt hides flakiness from this importer. That is why Q3 made `capture` the source XP005 trusts.

The breakdown's risk ("dialect sprawl") is handled by the design: nothing in §4–§9 depends on the writer except §5.1 (.NET suites), §5.2 (xUnit escaping), §6.2 (Go's `Failed`) and §6.3 (pytest site). A new writer needs a sample, not code, unless it invents a new retry shape.

## 11. Shared with Spec 021 (`Xping.Evidence/Results`)

Spec 021 mirrors this spec. These helpers are written here, used by both, and tested once:

| Helper | Does |
|---|---|
| `ResultXml` | `RootElement(head)` (§4.1), `CreateReader(stream)` (§4.2). |
| `ResultImport` | The frame every XML importer shares: read the bytes once, derive the session id, build and stamp the session, add XPD005 and XPD006, and map exceptions through `ImportDiagnostics.FromException`. The format-specific part is a callback that adds executions to a `TestSessionBuilder` and reports XPD004s. |
| `DotNetOutputs.Parse(path)` | Assembly and target from a test binary path (§5.3): JUnit's .NET suite name, TRX's `codeBase` (Spec 021 §5.3). Lives in `Xping.Session/Models/Executions`, public: the SDK names its assembly and target with it (Spec 061 §6). |
| `ResultSources.RepoRelative(file, root)` | §5.4, with the rooted test of §2. Lives in `Xping.Session/Identity` as `SourcePaths.RepoRelative`, public: the SDK writes `source.file` with it (Spec 061 §3). |
| `ResultTimestamps.Parse(text)` | Offset-required ISO 8601 → UTC (§8). |
| `Attempts.Number(groups)` | Numbering and origins within attempt groups (§7.3). TRX inner results use it too. |

Seconds-to-milliseconds is JUnit's own (TRX writes `hh:mm:ss.fffffff`). Both round to 4 decimals (Spec 001 §2).

## 12. Diagnostics

Existing codes only:

| Code | When |
|---|---|
| XPD001 | `ImportAsync` called on a file whose root is not `testsuites` or `testsuite` (`ImportDiagnostics.WrongRoot`, §15: `The file's root is TestRun; this importer reads testsuites or testsuite.` `FormatUnknown` would say no importer reads the file, which is wrong when only this one doesn't). |
| XPD002 | Malformed XML (§4.3), an undefined entity, a file that can't be opened. File, line and column from `XmlException`. No session. |
| XPD004 | A `testcase` with no `name` (§5.1). File, line and testcase index. The rest is read. |
| XPD005 | Once per file: tests with no fingerprint (Spec 002 §9). |
| XPD006 | Per demoted or indistinct method (Spec 002 §7), including tests printed alike in two suite elements with the same assembly and target (§7.2). |

`ImportDiagnostics.Unreadable` gains a `column` parameter, and `FromException` passes `XmlException.LinePosition` (Spec 001 §8 added `Column` to `Diagnostic`). Any `error` makes `ImportResult.HasErrors` true; the command maps that to exit code 2 (FU-001-0003, Spec 038).

## 13. Fixtures (`samples/results/junit/`)

| Path | Content |
|---|---|
| `<writer>/<case>.xml` | Real reports, one folder per writer of §10. Each has a pass, an assertion failure, an unexpected exception, a skip, a parameterized test, and a retried test that fails then passes (where the writer retries). `pytest/` also has tests that error in setup, fail in their call and then error in teardown, and pass their call but error in teardown; `pytest/tb-short.xml` is the same run with `--tb=short`. Captured, not hand-written, except `generic/`. Absolute paths replaced with `/home/runner/work/acme/acme/…`; host names with `runner`; `properties` and output cut to one entry each, so a test can prove they are ignored. A comment after the XML declaration (first, when the writer writes none) names the writer, its version and the command. An XML comment can't hold `--`, so a command's double hyphens are written `‐‐` (U+2010 twice). |
| `<writer>/<case>.session.json` | The expected session: the import with the fixed context below, serialized by `SessionDocument`. |
| `<writer>/<case>.fingerprints.json` | Optional. A list of `{ runName, fingerprint, declaringFullyQualifiedName, isParameterized }` for the lookup, so .NET samples show fingerprint keys and an inherited test. |
| `generic/` | Hand-written. `gitlab.xml`: a `testsuite` root; three-level nested suites; `file` attributes (relative, under the root, outside it); missing `classname`s; repeated testcases (§7.2) and the same name in two suites; a `type="failure"`; timestamps with and without offset; unreadable `time` values; testcases without `name`; planted secrets in properties, output and `hostname`. `times.xml` and `outside-suite.xml`: session bounds. `jest-titles.xml`: titles that read like cases, the same test in two suites. `dotnet-class-suites.xml`, `xunit-windows.xml`, `two-targets.xml`: class suites under a binary suite, an unsafe display name, xUnit's writer on Windows with a runtime identifier folder, two targets and the artifacts layout in one file. `basic.xml`: the old `basic.junit.xml`. |
| `invalid/*.xml` | Files that give no session. None has an XML declaration; the first line is `<!-- expect: XPD002 <line>:<column> -->`, or `<!-- expect: XPD001 -->` (no location): truncated, unbalanced tags, an undefined entity, an external entity pointing at a file next to it (never read), a root that isn't JUnit (XPD001). |

**Fixed context** for expected sessions: `Run` null; environment `{ runnerClass: { os: linux, arch: x64 }, job: { name: "test" } }`, key built (`linux-x64/test`); `RepositoryRoot` `/home/runner/work/acme/acme`; the sample's fingerprints, if any; producer version `0.0.0-test`.

The existing `samples/results/basic.junit.xml` moves to `generic/basic.xml` with its expected session. `samples/identity/` JUnit excerpts are reused (§14). The xUnit v2 console excerpt's single `.dll` suite was not what that writer writes; phase 1 renamed its suites to the `Test collection for <class>` the capture showed (§10).

**FU-001-0002.** The JVM, Python, JavaScript and Go signature fixtures in `samples/signatures/` were written by hand from documentation. All of them now hold the type, message and trace their writer wrote. Phase 2 captured `jvm/junit5-surefire`, `jvm/junit5-gradle`, `jvm/caused-by` (a test that fails with a cause), `python/pytest-long`, `python/pytest-short` and `javascript/jest` (`source` names the sample). The rest were captured afterwards in containers, checkout `/home/runner/work/acme/acme`, host name `runner` (`source` names the runner, versions and command): `jvm/kotlin-lambdas` (Kotlin 2.2.21, Gradle 8.14.8), `jvm/native-method` (JUnit 4 on JDK 17, Surefire), `jvm/java8-lambda` (JUnit 4 on Java 8, Surefire), `javascript/mocha` (mocha-junit-reporter), `javascript/vitest` (vitest's JUnit reporter) and `none/go-panic` (gotestsum; now `go/panic`, read by the `go` dialect). A changed hash means the dialect rules need fixing, not the fixture (Spec 001 §4, Versioning). One such case: Kotlin 2 names a lambda's body `add$lambda$0` (`add$lambda$0$0` when nested), which the JVM rules didn't know, so a single lambda read as `add$lambda`; the rule now reads both as `add` (Spec 001 §4). Every other frame was read as before. `junit5-surefire`, `caused-by` and `native-method` keep their hashes. The others changed because the hand-written inputs didn't match what the runners write, not because a frame was read differently: Gradle puts the type before the message; pytest writes no type, jest-junit no type or message, and jest 30 names the test frame `Object.toBe`; the JVM hides its lambda classes (`Foo$$Lambda$1/…`, `Foo$$Lambda/0x…`), so `kotlin-lambdas` and `java8-lambda` lose that frame, Kotlin 2 compiles lambdas to methods instead of `$1.invoke` classes, and Java 8's `lambda$checkoutEach$0` repeats the test method; mocha strips the working directory from its traces, so the path is relative with no repository root; `vitest`'s hand-written `src/cart.ts` frame can't come from a `toBe` in the test, so the capture asserts in a helper in another file to keep a named `❯` frame; gotestsum writes no type and the message `Failed`. With the fixtures' old type and message, the real Gradle, pytest and gotestsum traces give the old hashes. The pair "java 8: another lambda class suffix" was built on the hidden lambda class; it is now two captures whose lambda ordinal differs (`lambda$checkoutEach$0`, `$1`).

Update `samples/README.md`.

## 14. Tests (`Xping.Evidence.Tests/JUnit`, `…/Results`)

**Golden**
- `EveryJUnitSampleImportsToItsExpectedSession`: byte-equal JSON.
- `EveryExpectedJUnitSessionMatchesTheSchema`.
- `ImportingTheSameFileTwiceGivesTheSameSession`.
- `EveryIdentityReportGivesItsCasesJsonNames`: each JUnit file in `samples/identity/` imports to the run names and case IDs `cases.json` lists for it, with the escaping it lists. Except `xunit-v2/xunit-junit.xml`: the v2 console writes no .NET suite (§10), so its excerpt only checks Spec 002's parsers.

**Reading**
- `TestsuitesAndTestsuiteRootsAreRecognized` / `TrxSessionsAndOtherXmlAreNotJUnit`
- `CanReadNeverThrows` (empty, binary, a head cut inside a comment)
- `MalformedXmlGivesXPD002WithLineAndColumnAndNoSession` (from `invalid/`) / `AnotherRootGivesWrongRootXPD001`
- `AnExternalEntityIsNeverResolved`
- `DeeplyNestedSuitesAreReadWithoutRecursion` (10 000 levels)
- `PropertiesOutputAndHostnameNeverReachTheSession` (planted secrets absent from the serialized session)

**Identity**
- `ATestcaseWithoutANameIsSkippedWithXPD004` (counting testcases, not executions)
- `ATestcaseInAClassSuiteUnderADllSuiteIsDotNet`
- `AMissingClassnameFallsBackToTheSuiteNameButNeverToAPath`
- `OnlyXunitsOwnWriterIsUnescaped` (a Windows path too, on any host) / `TheXunitV2ConsoleIsReadOutsideTheDotNetRules`
- `OutsideADotNetSuiteATitleIsOneWholeName` (jest `adds (once)` / `adds (twice)` are two keys with no case)
- `TheAssemblyAndTargetComeFromADllPath` (with and without a runtime identifier folder, and an artifacts-layout folder; in `Xping.Session.Tests` with `DotNetOutputs`, Spec 061 §12)
- In `Xping.Session.Tests` with `SourcePaths` (Spec 061 §12): `AFileAttributeBecomesARepoRelativeSource` (Windows paths and root too; a sibling folder sharing the root's prefix isn't under it) / `AFileOutsideTheRepositoryIsDropped` / `ARelativeFileIsDropped` / `TheLineIsNeverRead`
- `AnUnsafeDisplayNameIsXPD006NotAnError`
- `AFingerprintFromTheLookupKeysTheTest`

**Outcomes and failures**
- `ErrorAndFailureBothMeanFailed` / `AFailureOutranksASkip`
- `ATypeThatOnlyNamesTheElementIsNoExceptionType`
- `GosFailedMessageIsReplacedByThePanicValue`, `GosFailedMessageIsReplacedByTheTestsLogOutput` (gotestsum and go-junit-report), `AGoFailureWithNothingButFailedHasNoMessageAndNoSignature`, `FailedIsKeptWhenTheWriterGaveAType`
- `OnlyTheFirstFailureIsRead`
- `PytestsTeardownTestcaseIsNotARetry` (and is a run of its own after empty re-runs)
- `PytestSetupAndTeardownErrorsSetTheSite` / `NoOtherWriterStatesASite`
- `NoTimeoutIsInferred`

**Attempts**
- `FlakyFailuresComeBeforeTheFinalPass` / `RerunFailuresComeAfterTheFirstFailure` / `ASkippedTestcaseIsOneSkippedAttempt`
- `GradlesRepeatedTestcasesAreAttempts`
- `ARunFollowedByItsRetryDidNotPass` / `InADotNetSuiteTwoCasesPrintedAlikeBothPass`
- `RepeatedTestcasesAreAttemptsInFileOrder`
- `TheSameNameInTwoSuitesIsNeverARetry` (two suites with the same name too; → XPD006)
- `TwoTargetsInOneFileAreNotRetries` (xUnit's own writer, which names the path)
- `EachMtpRetryReportIsItsOwnSessionOfFirstAttempts` (§10)
- `TheFirstAttemptIsInitialAndLaterOnesFrameworkRetries`

**Times**
- `AnUnreadableTimeIsAbsent` / `ANegativeTimeIsAbsent` / `ATimestampWithoutAnOffsetIsAbsent`
- `SessionBoundsNeedEveryLeafSuite`
- `AnExpandedTestcaseHasNoDurationsOrStartTimes`
- `ASkippedTestHasNoDuration` / `AHugeTimeIsAbsentNotInfinite`
- `TheSessionEndsWhenItsLastSuiteEnds`

**Shared helpers** (`Results/`): one test per helper rule above, written so Spec 021 adds only TRX cases.

## 15. Code changes

| Where | Change |
|---|---|
| `Xping.Evidence/JUnit` (new) | `JUnitImporter` (§3); internal reader, testcase expansion (§7.1), writer rules (§5.2, §6.3). |
| `Xping.Evidence/Results` (new) | §11 helpers, except `DotNetOutputs` and `RepoRelative` (`Xping.Session`, Spec 061 §3, §6). |
| `Xping.Evidence/ResultIdentities` | `Builder` gains `parseCase` (default `true`); `false` sets no case and skips the lookup (§5.1 step 4). Spec 002 §6.3 updated. |
| `Xping.Evidence/IEvidenceImporter` | `ImportContext.RepositoryRoot` doc: also makes `source.file` repo-relative (§5.4). Spec 001 §7 updated. |
| `Xping.Evidence/ImportDiagnostics` | `TestcaseSkipped(path, index, reason, line)` (XPD004, §5.1); `WrongRoot(path, expected, found)` (XPD001, §12; Spec 021 reuses it), with the XPD001 docs (`FormatUnknown`'s XML doc, `docs/reference/diagnostics.md`) widened as Spec 001 §8 now reads; `Unreadable(path, reason, line, column)`; `FromException` passes the column for `XmlException`. |
| `Xping.Evidence/EvidenceFormat` | `TODO(spec 020-022)` becomes `TODO(spec 021-022)`. |
| `samples/results/` | §13; `basic.junit.xml` moved, and `basic.trx`'s header comment points at its new path. `samples/README.md`. |
| `samples/signatures/{jvm,python,javascript}` | Phase 2, FU-001-0002 (§13). |
| `tests/Xping.Evidence.Tests` | §14; `SampleResultsTests` loses its JUnit row (TRX stays until Spec 021). |

No new dependency: `System.Xml` is in the BCL.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- TRX (Spec 021), SDK sessions (Spec 022), merging sessions across files (Spec 023).
- Wiring `--results` and exit codes into commands (Specs 038, 040; FU-001-0003).
- `capture`'s attempt tagging (Spec 080).
- Language name rules for Java, Python and JavaScript (Specs 072–074).
- Attachments and output (`system-out`, GitLab's `[[ATTACHMENT|…]]`).

## 16. Decisions

| Question | Decision |
|---|---|
| Name rules outside a .NET suite | One whole name, no case, until Specs 072–074 (§5.1). The .NET case rules would read titles as cases and could merge two tests on demotion. |
| Writer detection | Only where it changes a value: .NET suites (§5.1, §5.3), xUnit escaping (§5.2), Go's `Failed` (§6.2) and pytest's site (§6.3). No writer field in the session. |
| Go's `message="Failed"` | Not a message (§6.2): replaced by the panic's value or the test's log output from the text. Kept when the writer gives a type. |
| `type="failure"` | Not an exception type (§6.2). |
| Timeout outcome | Never inferred (§6.1). |
| Timestamps without offset | Absent (§8). Session and run order come from the provider anyway (Spec 006). |
| Retry grouping | Same `testsuite` element, `file`, classname, name (§7.2). A collision is safer than a false retry. |
| Relative `file` | Dropped (§5.4): the working directory is unknown. |
| `time` and `timestamp` on an expanded testcase | Dropped (§8). |
| `time` on a skipped test | Dropped (§8). |
| `line` attribute | Never read (§5.4). |
| `hostname`, properties | Never read (§5.5). |
| Malformed XML | Whole file fails; no partial session (§4.3). |
| Producer version | Constructor argument (§3), so expected sessions are stable. |
| New diagnostic codes | None (§12). |

## 17. Risks

- **Non-.NET keys change once** when Specs 072–074 add their language's name rule. History under the old keys stays, and the new keys start fresh. Acceptable before release; it can't mix two tests.
- **The same testcase twice in one suite element** is read as retries (§7.2). A writer that prints two distinct tests alike in one suite mixes them as attempts. Spec 002 §13 accepts the same for xUnit.
- **Writers that keep only the last attempt** hide flakiness (§10): jest-junit with `jest.retryTimes`. XP005 uses `capture` (Q3).
- **Gradle names JUnit 5 parameterized cases by display name only** (`[1] 1, a`). Two parameterized methods in one class with the same arguments print alike in one suite, so §7.2 reads them as one test's attempts and mixes them. Nothing in the file tells them apart from retries. Teams can set `reports.junitXml.mergeReruns = true` (Surefire's `flaky*`/`rerun*` shape, §7.1) or a parameterized `name` that includes the method.
- **pytest-rerunfailures' earlier runs have no details** (§7.2): they are `failed` with no message, trace or signature, so they never group with another failure. Only the last run's failure is known.
- **Reading a run followed by its retry as failed** (§7.2) assumes the writer only retries failures. A non-.NET writer that prints two distinct passing tests alike in one suite would turn the first into a failure. That writer mixes them as attempts anyway (above).
- **JUnit and TRX of the same failure sign differently** when TRX says `timeout` (§6.1), and when the `type` or message differs between writers. Signatures compare within one producer's history in practice; a team that switches writers starts new failure modes once.
- **.NET converters without a `.dll` suite** (trx2junit, common on GitLab; NUnit's JUnit transform) get the non-.NET rules: no case IDs, no fingerprint lookup, keys that differ from a TRX import of the same tests. Teams with TRX should import TRX (Spec 021). A fallback signal (a .NET trace dialect, .NET-shaped class names) can be added later; guessing now risks applying the .NET case rules to other languages.
- **xUnit escaping by suite path** (§5.2) may misfire on an unknown writer that also writes rooted `.dll` or `.exe` paths. It would only unescape `\"` and `\\` in display names: case IDs for that writer would be consistent across its runs.
- **No target from JunitXml.TestLogger.** It names the binary without its path (§5.3), so a project run for two targets gives two sessions with no `target`. Teams must write one file per target (the logger's `{framework}` file-name token); Spec 023 still sees the same key twice. Worse, two such reports merged into one file hold two `Tests.dll` suites with the same tests: every test collides, theories are demoted and plain tests marked indistinct (kept out of history), with one XPD006 per method. Visible, never mixed. Phase 1 checked the logger's full report: the framework appears only in `system-out` (the adapter's "Running all tests in …/net10.0/…" line), which is never read (§5.5).
- **Dotted names outside .NET suites.** `test_total[1.5-2]` or `renders v1.2 header` hold dots, and helpers that split a run name at its last `.` (`IdentityKeys.ClassOf`) show fragments in reports. Display only; keys are whole. The text report prints names whole (Spec 034 §2); a reporter that shortens them (Specs 035, 036) should cut only outside brackets.
- **Large files.** Reading the bytes once keeps the file in memory (a 100 MB report is 100 MB). Measured in phase 1 against Q24's import stage (3 s): 5 000 testcases (50 suites, every tenth failing) import in about 80 ms in a Debug build; `FiveThousandTestcasesImportWellUnderTheImportBudget` holds it under 1 s.
- **xUnit v2's console report** gets the non-.NET rules (§10): its keys differ from a TRX or JunitXml.TestLogger import of the same tests, and theories have no case IDs. Detecting it by its `Test collection for ` suite names would miss custom collections, and by its `<testsuites name="Test results">` root would lean on a generic string, so it isn't. v2 projects running `dotnet test` get the full rules through the logger or TRX.
- **MTP's published retry report** holds only the last attempt's tests (§10). A team that imports it alone loses every test that passed before the last attempt. The per-attempt reports under `Retries/` are complete together; `capture` (Spec 080) is the trusted source anyway.

## 18. Conflicts found while writing this spec

- **Spec 002 §7** said a repeated testcase is read as retries. Narrowed to the same attempt group (§7.2); Spec 002 §7 and §13 updated.
- **Spec 002 §4.5** left non-.NET JUnit names undefined until Specs 072–074. Until then they are whole names with no case (§5.1); Spec 002 §4.5 updated.
- **Breakdown acceptance "malformed XML → exit code 2".** No command imports yet. This spec proves the importer side (XPD002 error with file, line and column, `HasErrors`); the exit code is Spec 038's (FU-001-0003). Breakdown updated.
- **`RepositoryRoot` vs Spec 001 §7.** Spec 001 said it was used only for signatures. It now also makes `source.file` repo-relative (§5.4); Spec 001 §7 and the `ImportContext` doc updated.
- **`ResultIdentities.Builder`** always parsed a case. It gains `parseCase` (§5.1); Spec 002 §6.3 updated.
- **`hostname` vs Spec 008 §9.** Putting it into a file environment would make the file's environment win whole over the context. It is never read (§5.5, §9).

## 19. Implementation phases

Built on `feat/spec-020-junit-importer` off `main`, one branch per phase (`phase/spec-020-junit-importer/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Importer and .NET writers | `1-dotnet` | §3–§9 except §6.3 and §7.1; §11, §12; captures for `junitxml-logger/` and `xunit/`; `generic/` and `invalid/`; `basic.junit.xml` moved. Confirms §5.2 and the .NET rows of §10. | Golden, reading, identity; times except `AnExpandedTestcaseHasNoDurationsOrStartTimes` (it needs §7.1); outcomes except the pytest site; attempts except §7.1. | — |
| 2. Other writers and retries | `2-other-writers` | §6.3, §7.1; captures for `surefire/`, `gradle/`, `pytest/`, `jest-junit/` with retries on; the rest of §10; FU-001-0002 in part (§13). | The pytest site; §7.1 attempts and `AnExpandedTestcaseHasNoDurationsOrStartTimes`; golden for the new folders. | 1 |

Phase 1 is what `check` and `record` need for .NET teams. Phase 2 carries the most uncertainty: four toolchains to capture, and retry shapes that may differ from §10's expectations.
