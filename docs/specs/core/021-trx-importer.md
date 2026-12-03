---
spec: "021"
status: in-progress
depends_on: ["001", "002", "020"]
---

# Spec 021: TRX Importer

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-021-trx-importer) (R4, Q3, Q13). This file says exactly what to build.
> Contract: `IEvidenceImporter` (Spec 001 §7). Projects: `Xping.Evidence` (`Trx/`, reusing `Results/` from Spec 020 §11). No schema change. No new diagnostic code.

## 1. Summary

TRX is the report `dotnet test` writes with `--logger trx` (VSTest) or `--report-trx` (Microsoft.Testing.Platform, MTP). It has more .NET detail than JUnit: the class and the method apart, a timeout outcome (in its outcome set; no captured host writes it, §10), a duration and start time per result, and inner results (pre-spec §6). This spec reads one TRX file into one session v1. It fixes:

- how a file is recognized and read (§4);
- how a result is joined to its test definition and becomes an identity (§5);
- outcomes and failures (§6);
- inner results: data rows, and why none is read as a retry yet (§7);
- durations and times (§8);
- the session around the executions (§9);
- what each host and framework writes (§10).

It mirrors Spec 020 and reuses its helpers (Spec 020 §11). Where this spec is silent, Spec 020's rule holds. The same rules of thumb apply: **absent beats guessed**, and **two tests are never read as one test's attempts**.

## 2. Conventions

As Spec 001 §2 and Spec 020 §2 (element and attribute names by local name; "rooted"). Also:

| Term | Meaning |
|---|---|
| Host | What ran the tests and wrote the file: VSTest's TRX logger, or MTP's TRX report extension (`Microsoft.Testing.Extensions.TrxReport`). |
| Result | A `UnitTestResult` element, at any depth under `TestRun/Results`. |
| Leaf result | A result with no result under its `InnerResults`. Only leaves become executions (§7). |
| Definition | A `UnitTest` element under `TestRun/TestDefinitions`, with its `TestMethod` child. |

## 3. API (`Xping.Evidence/Trx`)

```csharp
public sealed class TrxImporter : IEvidenceImporter
{
    // producerVersion: as JUnitImporter (Spec 020 §3).
    public TrxImporter(string producerVersion);

    public EvidenceFormat Format => EvidenceFormat.Trx;
    public bool CanRead(string path, ReadOnlyMemory<byte> head);                                   // §4.1
    public Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken ct); // §4–§9
}
```

- One session per file (Spec 001 §7). VSTest writes one file per test project and target; MTP one per test application run.
- Pure and deterministic, as Spec 020 §3. `context.Clock` is not used.
- The frame is `ResultImport` (Spec 020 §11): bytes read once, session id, build, stamp, XPD005, XPD006, exception mapping. This spec only adds executions and XPD004s.

Registering the importer for `--results` auto-detection is the commands' job (Specs 038, 040).

## 4. Reading the file

### 4.1 Recognizing it (`CanRead`)

`true` when `ResultXml.RootElement(head)` (Spec 020 §4.1) is `TestRun`, in any namespace. The path and extension are not used. Never throws. JUnit roots and session files are never read as TRX.

### 4.2 Safe XML

`ResultXml.CreateReader` (Spec 020 §4.2): DTDs ignored, no resolver, one streaming pass, no recursion (inner results are tracked on an explicit stack). `StdOut`, `StdErr`, `DebugTrace`, `TextMessages`, `ResultFiles`, `CollectorDataEntries`, `TestSettings` and `TestEntries`/`TestLists` are skipped without reading their text into memory. A `RunInfo`'s `Text` is read only when its outcome is `Error`, to match it against the two lines that only say tests failed (§9), and never kept.

### 4.3 Structure

- The root is `TestRun`. Any other root gives XPD001.
- Results usually come before definitions, but the order is not relied on. The reader keeps each leaf result as a small record (ids, names, outcome, times, failure text, line) and joins them to definitions at the end of the pass. The failure text would be in the session anyway, so this costs no more memory than the session.
- Only `UnitTestResult` and `UnitTest` are read. Other result and test kinds (legacy ordered, generic and web tests) are ignored with their content, including any `UnitTestResult` nested in them (an ordered test's `TestResultAggregation` holds its tests that way). Each ignored result element gives one XPD004 (`its kind, TestResultAggregation, is not read`), so no test disappears silently.
- `ResultSummary/Counters` are not read or checked (as Spec 020 §4.3). `ResultSummary outcome` is read for the state only (§9).
- Malformed XML anywhere gives XPD002 with line and column, and **no session** (Spec 020 §4.3).

## 5. Identity

### 5.1 Joining a result to its definition

A leaf result's `testId` (or, when it has none, the nearest enclosing result's) names a definition by its `id`. Ids are compared ordinal, ignoring case (they are GUIDs). The result is skipped with XPD004 when:

- no definition has that id;
- two definitions have that id with different `TestMethod` `className`, `name` or `codeBase`, or different `storage` when the file uses the `storage` fallback (§5.3) (the first can't be trusted over the second; `its test definition is given twice, differently.`);
- the definition has no `TestMethod`, or its `className` or `name` is missing or blank (`its test definition names no test method.`).

The message counts results (`Result 4 was skipped: it names no test definition.`; a new `ImportDiagnostics.ResultSkipped` wording). The index is the result's position, from 0, among the result elements under `Results` in document order: every `UnitTestResult` at any depth, parents included, and each ignored result element once (§4.3; what it contains is not counted). The line is the result's.

### 5.2 Names

1. **Run name:** `TestNames.FromResult(className, methodName, DisplayNameEscaping.None)` (Spec 002 §4.3) with the definition's `TestMethod className` and `name`, both trimmed. That is Spec 002 §4.3's TRX row. NUnit under VSTest writes the case into `TestMethod name` (`Ints(1)`) or a custom name (`Custom name`); `FromResult` already drops the argument list or leaves the custom name unrecovered.
2. **Display name:** the result's `testName`, raw. It may be missing; then there is no display name and no case.
3. `ResultIdentities.Builder(resultName, displayName, DisplayNameEscaping.None, context.Fingerprints)` (Spec 002 §6.3) parses the case from the display name (Q13), joins the fingerprint lookup, and sets `fullyQualifiedName`, `concreteClass`, `fingerprint` and `displayName`. `parseCase` stays `true`: every TRX is .NET.
4. The importer adds `assembly` and `target` (§5.3).

No TRX writer escapes the display name (`samples/identity/cases.json` lists every TRX report as `none`). The definition's `UnitTest name` is not read: it repeats `testName` for one row and can't tell rows apart.

### 5.3 Assembly and target

`DotNetOutputs.Parse` (Spec 020 §5.3) on the definition's `TestMethod codeBase`, the full path of the test binary, so a TRX and a JUnit file of one run agree. When no definition in the file has a `codeBase`, `UnitTest storage` is used for all of them. VSTest writes `storage` as the whole path lowercased (phase 1 captures), so the assembly name then differs in case from JUnit's; it is used only as a fallback. A file where only some definitions have a `codeBase`: those without one get no `assembly` or `target`, so one file never spells one assembly two ways.

### 5.4 Source and what is never read

TRX names no source file: `identity.source` is never set.

Never read: `computerName` (the runner name, sensitive, Spec 001 §3.9), `TestRun runUser` and `name` (user and host names), `TestSettings` and its `Deployment` (machine paths), `RunInfo` text (only its `outcome` is read, §9), output, attachments, `adapterTypeName`, `executionId`, `testType`, `testListId`, `relativeResultsDirectory`. None of it reaches the session.

## 6. Outcomes and failures

### 6.1 Outcome

From the leaf result's `outcome` attribute, ordinal ignoring case:

| TRX outcome | Session outcome | Why |
|---|---|---|
| `Passed`, `PassedButRunAborted` | `passed` | The test passed; the second means the run stopped later. |
| `Failed`, `Error` | `failed` | As JUnit's `failure` and `error` (Spec 020 §6.1). |
| `Timeout` | `timeout` | In TRX's outcome set, but no captured host writes it: MSTest 4.5.3's `[Timeout]` is `Failed` under both VSTest and MTP, with the message `Test '<name>' timed out after <n>ms` (§10). |
| `NotExecuted` | `skipped` | Both hosts write a skipped test this way (TRX has no `Skipped`). JUnit of the same run says `skipped`, so both formats agree. Under VSTest it also holds VSTest's `None` and `NotFound`, where MSTest's inconclusive and not-runnable tests land by default *(expected)*; they read as `skipped` (§17). |
| `Inconclusive`, `Warning`, `Completed` | `inconclusive` | Finished with no pass or fail. Not counted in history (Spec 006 §5.2). |
| `NotRunnable`, `Aborted`, `Disconnected`, `InProgress`, `Pending` | `notExecuted` | The test didn't run, or didn't finish. Not counted. |

A missing or other value skips the result with XPD004 (`its outcome is unknown`). A parent result's outcome is not read: it summarizes its leaves (§7).

`timeoutBudget` is never set. Declared timeouts come from source (Spec 014).

### 6.2 Failure fields

Only on `failed` and `timeout` (Spec 001 §3.4). From the leaf result's `Output/ErrorInfo`:

| Field | From |
|---|---|
| `exceptionType` | Never set. TRX has no field for it; the type is inside the message, written differently per framework (`System.X : …`, `Test method … threw exception: System.X: …`). Parsing it would be a guess. |
| `message` | `Message` text, as written. Absent when blank. |
| `stackTrace` | `StackTrace` text, trimmed at both ends. Absent when blank. |
| `site` | Never set (§16). |
| `signature` | Built by the session builder (Spec 001 §4), as Spec 020 §6.2. |

No `ErrorInfo`, or both texts blank: no `failure`. An `ErrorInfo` on any other outcome is not read: under VSTest all four frameworks write the skip reason there (phase 1 captures).

## 7. Inner results

A result with any result element under its `InnerResults`, read or ignored (§4.3), is a **parent**. A parent is not an execution: its outcome, duration and `ErrorInfo` summarize its children. Each leaf below it is an execution, with its own `testId` (or the parent's, §5.1), `testName`, outcome, duration, start time and failure. Inner results may nest; only leaves count.

**Data rows.** A leaf with `resultType="DataDrivenDataRow"` is one case of a data-driven test (MSTest when it folds data rows into one test). Every data row is its own attempt group with one `initial` attempt. Under VSTest, MSTest 4 writes folded rows (`[TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Fold)]`) as top-level results instead, one per row, all naming the method's one definition and each with its own `testName` (`FoldedRows (2)`): no parent, no `resultType`. They read as the method's cases, as unfolded rows do. Rows that print alike share a key with attempt 1 each, which Spec 002 §7 sees as a collision: the method is demoted or marked `indistinct`, with XPD006. Never a retry.

**No retries yet.** Every other leaf is also its own attempt group with one `initial` attempt. Leaves that print alike are then a collision, as data rows are. A host that writes rows without `resultType`, or retries in a shape nobody has captured, could otherwise turn two cases into one test's attempts. Retries need a **positive marker**. Phase 1 found none: under VSTest, NUnit's and MSTest's `[Retry]` write only the last attempt, one result (§10). If phase 2 finds MTP writing inner results for a retry, that PR adds the exact marker that tells them apart (an attribute value, not a guess from names) and groups only leaves that carry it: same parent, same definition (§5.1), same `testName`, numbered by `Attempts.Number` (Spec 020 §11), `initial` then `frameworkRetry`.

**Top-level results** are never grouped: each is its own group with one `initial` attempt. Two top-level results with the same key, target and assembly are a collision (Spec 002 §7), never retries. A collision is safer than a false retry (Spec 020 §16).

`retryAttribute` is never set: TRX doesn't name one.

## 8. Durations and times

- **`durationMs`** from the leaf's `duration`: `TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture)` (`[-][d.]hh:mm:ss[.fffffff]`). Negative or unreadable: absent, without a diagnostic. Then `TotalMilliseconds`, rounded to 4 decimals (one tick is 0.0001 ms, so nothing is lost).
- A `skipped` or `notExecuted` execution has no `durationMs` and no `startedAt`: hosts write zeros or the scheduling time for tests that never ran or never finished (Spec 001 §2 forbids placeholders). Every other outcome, `inconclusive` included, ran: its values are kept, and `0` is a real measurement.
- **Execution `startedAt`**: the leaf's `startTime` via `ResultTimestamps.Parse` (Spec 020 §8): read only with an offset or `Z`, converted to UTC. `endTime` is not read; the end is `startedAt + durationMs`.
- **Session `startedAt`** and **`endedAt`**: `Times start` and `Times finish`, the same way. `creation` and `queuing` are not read. A `finish` earlier than `start` drops `endedAt`.

## 9. Session

| Property | Value |
|---|---|
| `producer` | `{ name: "xping-import-trx", version: producerVersion }`. |
| `sessionId` | `SessionIds.Derive(bytes, 0, context)` (Spec 001 §7). `TestRun id` is not read: the derived id carries the context, so a file shared between two matrix legs gets two ids, and no writer's id format is trusted. Spec 001 §3.1 updated. |
| `startedAt`, `endedAt` | §8. |
| `state` | `partial` when the file shows the run stopped early, so some tests may be missing: `ResultSummary outcome` is `Aborted`; or a `RunInfos/RunInfo` has `outcome="Error"` and isn't a line that only says tests failed (below); or a leaf result's outcome is `Aborted`, `Disconnected`, `PassedButRunAborted`, `InProgress` or `Pending`. Else `complete`; a file with none of these elements is `complete`. A `RunInfo` error that isn't a crash (an adapter error) also makes it `partial`: some tests may not have run, so that is still true. |
| `run`, `environment` | None from the file, as Spec 020 §9. `SessionStamping.Stamp` takes both from the context. |
| `executions` | Leaf results in document order. |

**Crashes under VSTest** (phase 1 captures, `Environment.FailFast` in a test): the file has no results at all, `ResultSummary outcome` is `Failed`, not `Aborted`, and one `RunInfo` error says `The active test run was aborted. Reason: Test host process crashed…` (xUnit v3: `[xUnit.net 00:01:00.23]     [FATAL ERROR] Xunit.Sdk.TestPipelineException`). So the `RunInfo` is the only sign. But xUnit's VSTest adapter (v2 and v3) also writes one `RunInfo outcome="Error"` per failed test, `[xUnit.net 00:00:00.27]     Acme.Shop.Tests.CartTests.TotalIsWrong [FAIL]`, in runs that finished. A `RunInfo` error whose `Text` starts with `[xUnit.net ` and ends with ` [FAIL]` (ordinal, trailing whitespace ignored) is therefore not a sign; every other one is. The text is matched, never kept: it can name the machine. Matching xUnit's line rather than VSTest's abort message keeps crashes found under a localized SDK, whose abort message is translated.

**Crashes and failures under MTP** (phase 2 captures). MTP's TRX report writes one `RunInfo outcome="Error"` with the test application's exit code whenever it isn't 0: `Exit code indicates failure: '2'. Please refer to https://aka.ms/testingplatform/exitcodes` in every run where a test failed (exit code 2, all three frameworks). A `RunInfo` error whose `Text` starts with `Exit code indicates failure: '2'.` (ordinal) is therefore not a sign either; any other exit code (3, the session was aborted; 7, the process was killed; …) is. A crash writes `Test host process pid: <n> crashed.` instead, with `ResultSummary outcome="Failed"`, and keeps the results written before it (NUnit and MSTest; xUnit v3's crash file holds none). A localized MTP whose exit-code line is translated reads `partial` on every failing run: an overcall, never a missed crash.

Then, as every importer: `TestSessionBuilder.Build()` resolves cases (Spec 002 §7); `IdentityNotes` become XPD006; `ImportDiagnostics.TestsWithoutFingerprint` gives one XPD005 for the file.

## 10. Hosts and frameworks

One captured sample per host and framework, with retries turned on where the framework has them (§13). "Keeps" says whether the file keeps every attempt or only the last. Values marked *expected* are from documentation; the phase that captures them confirms or corrects this table in the same PR.

| Host and framework | Folder | Retries turned on with | Keeps |
|---|---|---|---|
| VSTest TRX logger (Microsoft.NET.Test.Sdk 18.12.0), xunit 2.9.3, xunit.runner.visualstudio 3.1.5 | `vstest-xunit-v2/` | — (no built-in retry) | — |
| VSTest TRX logger, xunit.v3 4.0.3, xunit.runner.visualstudio 4.0.1 (`IsTestingPlatformApplication=false`) | `vstest-xunit-v3/` | — | — |
| VSTest TRX logger, NUnit 4.6.1, NUnit3TestAdapter 6.3.1 | `vstest-nunit4/` | `[Retry(3)]` | Last only: NUnit retries inside the test |
| VSTest TRX logger, MSTest 4.5.3 | `vstest-mstest4/` | `[Retry(3)]` | Last only, one result. `[Timeout]` reads `Failed`; folded data rows are top-level results (§7) |
| MTP 2.5.3 TrxReport, Microsoft.Testing.Extensions.Retry 2.5.3, xunit.v3 4.0.3 (`UseMicrosoftTestingPlatformRunner`) | `mtp-xunit-v3/` | `--retry-failed-tests 2` | One TRX per attempt, each holding only the tests that attempt ran |
| MTP 2.5.3 as above, NUnit 4.6.1, NUnit3TestAdapter 6.3.1 (`EnableNUnitRunner`) | `mtp-nunit4/` | `[Retry(3)]`; `--retry-failed-tests 2` | `[Retry]`: last only, as under VSTest. The extension: one TRX per attempt |
| MTP 2.5.3 as above, MSTest 4.5.3 (`EnableMSTestRunner`) | `mtp-mstest4/` | `[Retry(3)]`; `--retry-failed-tests 2` | As NUnit. `[Timeout]` reads `Failed`, not `Timeout`; folded rows are top-level results |
| Hand-written | `generic/` | — | — |

**MTP's retry extension** reruns failed tests in a new process and writes one TRX per attempt. Each file is its own session with `initial` attempts. Joining them into one test's attempts is Spec 023's job (§5.5 there: a rerun when the files don't overlap in time), or `capture`'s (Spec 080); this importer never does.

**What the VSTest captures showed** (phase 1). Every result is top-level; no inner results. xUnit's `testName` is the whole display name with the class (`Acme.Shop.Tests.CartTests.PricedItem(qty: 1, sku: "a")`), NUnit's and MSTest's the method and arguments only; `TestMethod name` holds NUnit's case (`PricedItem(1,"a")`), as §5.2 expects. `codeBase` is the binary's full path, `storage` the same path lowercased. `Times` and `startTime` carry an offset (`+00:00`). xUnit v3 under VSTest rounds every duration to 1 ms. A skipped test has an `ErrorInfo` holding its reason. xUnit's adapter writes a `RunInfo` per skipped (`Warning`) and failed (`Error`) test (§9). Each capture's JunitXml.TestLogger report of the same run gives the same keys and assemblies.

**What the MTP captures showed** (phase 2). As under VSTest: every result top-level, no inner results, no retry marker; MSTest's folded rows top-level results sharing a testId; `[Retry]` keeps the last attempt; offsets on `Times` and `startTime`; skip reasons in `ErrorInfo`. MSTest 4.5.3's `[Timeout]` reads `Failed` under MTP too, with VSTest's message (`Test 'TakesTooLong' timed out after 200ms`): no captured host writes `Timeout`, so the outcome is reached only by hand-written files today. `TestMethod name` is NUnit's bare method, and xUnit v3's `testName` the whole display name, as under VSTest. Each framework's first attempt gives the same keys as its VSTest capture (`VSTestAndMTPOfOneSuiteGiveTheSameKeys`). The retry extension writes the attempts to `Retries/<id>/<n>/` and publishes the last as the run's report; every attempt's file holds only the tests it ran, so the published file alone loses the tests that passed first time.

**Where the hosts differ** (the breakdown's risk). Expected differences, each confirmed on capture: `TestMethod name` for NUnit (the case under VSTest, the method under MTP, handled by §5.2 step 1); `storage` case (§5.3); `Times` and `startTime` offsets (§8); what `ResultSummary outcome` says on a crash (§9). The rules above read both. A difference the captures find that the rules don't cover changes this spec and its fixture in the same PR.

## 11. Shared with Spec 020

Everything in Spec 020 §11 is reused as it is, and so is `ImportDiagnostics.WrongRoot` (XPD001, Spec 020 §12). One shared addition:

- `ImportDiagnostics.ResultSkipped(path, index, reason, line)` (XPD004, §5.1).

`TrxDurations.Parse(text)` (§8) is not shared: it stays in `Trx/`, since only TRX writes `TimeSpan` text.

Spec 020 §5.3 and §11 said TRX reads `storage`; they now say `codeBase` (§5.3).

## 12. Diagnostics

Existing codes only:

| Code | When |
|---|---|
| XPD001 | `ImportAsync` called on a file whose root is not `TestRun` (`WrongRoot`, Spec 020 §12: `The file's root is testsuites; this importer reads TestRun.`). XPD001's meaning covers this (Spec 001 §8). |
| XPD002 | Malformed XML, an undefined entity, a file that can't be opened. File, line and column. No session. |
| XPD004 | A result with no usable definition (§5.1), an unknown outcome (§6.1), or a result kind that is not read (§4.3). File, line and result index. The rest is read. |
| XPD005 | Once per file: tests with no fingerprint (Spec 002 §9). |
| XPD006 | Per demoted or indistinct method (Spec 002 §7), including data rows and top-level results that print alike (§7). |

Any `error` makes `ImportResult.HasErrors` true; the command maps it to exit code 2 (FU-001-0003, Spec 038).

## 13. Fixtures (`samples/results/trx/`)

| Path | Content |
|---|---|
| `<host>-<framework>/<case>.trx` | Real reports, one folder per row of §10: `crash.trx` for the crash; under VSTest `cart.trx` for the run, under MTP `retry-1.trx` to `retry-3.trx`, the retry extension's attempts (the third is the report it publishes). Each has a pass, an assertion failure, an unexpected exception, a skip, a parameterized test, an inherited test, and a retried test that fails then passes where the framework retries. MSTest also has a `[Timeout]` test (`failed` under both hosts) and a folded data-driven test (`[TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Fold)]`). Each phase adds, per host it captures, a run whose test host crashes (`Environment.FailFast`) for §9; one per framework. MTP's crash builds go to a folder outside `bin/<tfm>/`, so their results have no target. VSTest captures run with `--logger trx --logger junit` and keep the JunitXml.TestLogger file of the same run beside the TRX as `<case>.junit.xml` (normalized as Spec 020 §13), for `TrxAndJUnitOfOneRunGiveTheSameKeys`. Captured, not hand-written. Absolute paths replaced with `/home/runner/work/acme/acme/…`; `computerName`, `runUser` and the run name with `runner` (the container's host name already gives `runner`); `StdOut`, `StdErr` and `DebugTrace` cut to their first line, so a test can prove they are ignored. `RunInfo` text is kept: §9 reads it. A comment after the XML declaration names the host, framework, versions and command. |
| `<host>-<framework>/<case>.session.json` | The expected session, as Spec 020 §13. |
| `<host>-<framework>/<case>.fingerprints.json` | Optional lookup entries, as Spec 020 §13. |
| `generic/` | Hand-written, one file per concern (`definitions`, `outcomes`, `inner`, `times`, `storage`, `partial-codebase`, `aborted`, `no-summary`): `basic.trx` (moved from `samples/results/basic.trx`); an ordered test (`TestResultAggregation`); a result whose `testId` names no definition; two definitions with one id and different methods, and two identical ones; a missing and an unknown outcome; every TRX outcome of §6.1; nested inner results; data rows that print alike; retries under one parent with two `testName`s; the same top-level result twice; an `ErrorInfo` on a skipped result; durations that are negative, unreadable and over a day; timestamps with and without offset; `codeBase` missing everywhere (falls back to `storage`) and on one definition only; no `ResultSummary`; `ResultSummary outcome="Aborted"`; a finish earlier than the start; definitions before results; output, `computerName`, `runUser`, the run name, `storage` and the deployment root holding planted secrets. |
| `invalid/*.trx` | As Spec 020 §13: truncated, unbalanced, an undefined entity, an external entity (never read), a JUnit root (XPD001). |

**Fixed context** as Spec 020 §13.

`samples/identity/` TRX excerpts are reused (§14). They hold each `TestMethod` inside its result, not in `TestDefinitions`, so the test turns each excerpt into a minimal TRX in memory before importing it: each result gets a fresh `testId`, `outcome="Passed"`, and one definition with that id holding its `TestMethod`. The excerpts stay as they are.

Update `samples/README.md`.

## 14. Tests (`Xping.Evidence.Tests/Trx`)

**Golden**
- `EveryTrxSampleImportsToItsExpectedSession`: byte-equal JSON.
- `EveryExpectedTrxSessionMatchesTheSchema`.
- `ImportingTheSameTrxTwiceGivesTheSameSession`.
- `EveryIdentityTrxGivesItsCasesJsonNames`: each TRX in `samples/identity/` imports to the run names and case IDs `cases.json` lists for it.
- `VSTestAndMTPOfOneSuiteGiveTheSameKeys`: for each framework, the MTP capture's first attempt and the VSTest capture give the same keys.
- `TrxAndJUnitOfOneRunGiveTheSameKeys`: for each `vstest-*` capture, the TRX and its `<case>.junit.xml` (§13) give the same keys and assemblies. VSTest writes MSTest's folded rows as top-level results and the logger as testcases, so there is no parent to leave out (§7). Not the target: JunitXml.TestLogger writes none (Spec 020 §17).

**Reading**
- `ATestRunRootIsRecognized` / `JUnitAndSessionsAreNotTrx` / `CanReadNeverThrows`
- `MalformedTrxGivesXPD002WithLineAndColumnAndNoSession` (from `invalid/`) / `AJUnitRootGivesWrongRootXPD001`
- `AnOrderedTestGivesXPD004`
- `AnExternalEntityIsNeverResolved`
- `DeeplyNestedInnerResultsAreReadWithoutRecursion` (10 000 levels)
- `OutputComputerNameAndRunUserNeverReachTheSession`

**Identity**
- `AResultWithoutADefinitionIsSkippedWithXPD004` / `ADefinitionIdGivenTwiceWithDifferentMethodsSkipsItsResults` / `AnIdenticalDuplicateDefinitionIsRead` / `ADefinitionWithoutAMethodSkipsItsResults`
- `TheMethodComesFromTheDefinitionAndTheCaseFromTheTestName`
- `NUnitsCaseInTheMethodNameIsDropped` (VSTest `PricedItem(1,"a")`, MTP `PricedItem`)
- `TheAssemblyAndTargetComeFromTheCodeBase` / `StorageIsTheFallbackOnlyWhenNoDefinitionHasACodeBase`
- `AFingerprintFromTheLookupKeysTheTest`
- `TrxNamesNoSource`

**Outcomes and failures**
- `EveryTrxOutcomeMapsAsTheTableSays` / `AnUnknownOutcomeIsSkippedWithXPD004`
- `NotExecutedIsSkipped` / `TimeoutIsTimeout` (generic: no captured host writes `Timeout`) / `AnMSTestTimeoutIsFailedUnderBothHosts`
- `NoExceptionTypeIsGuessed`
- `AFailureNeedsAMessageOrATrace`
- `ASkipReasonIsNotAFailure`

**Inner results**
- `AParentIsNotAnExecution`
- `InnerResultsWithoutARetryMarkerAreNeverRetries`
- `DataRowsAreNeverRetries` (rows that print alike → XPD006)
- `TopLevelResultsAreNeverRetries`
- `MSTestsFoldedRowsAreTopLevelResults` / `AFrameworkRetryKeepsOnlyTheLastAttempt` (both hosts)
- `EachMTPRetryFileIsItsOwnSessionOfInitialAttempts`

**Times and state**
- `ADurationIsReadToTheTick` (`TrxDurations`) / `TheDurationIsReadToTheTick` / `ANegativeOrUnreadableDurationIsAbsent`
- `ATestThatDidntRunHasNoDurationOrStart` / `AnInconclusiveTestKeepsItsDuration`
- `ATimestampWithoutAnOffsetIsAbsent`
- `TheSessionTimesComeFromTimes`
- `AnAbortedRunIsPartial` / `ACrashedTestHostMakesItPartial` / `ACrashCanLeaveNoResults` / `MTPKeepsTheResultsWrittenBeforeACrash` / `AnAbortedResultMakesItPartial` / `LinesThatOnlySayTestsFailedAreNoCrash` / `AnyOtherRunInfoErrorIsACrash` / `ARunThatShowsNoStopIsComplete`

## 15. Code changes

| Where | Change |
|---|---|
| `Xping.Evidence/Trx` (new) | `TrxImporter` (§3); internal reader, definition join (§5.1), leaf expansion (§7), `TrxDurations` (§8). |
| `Xping.Evidence/ImportDiagnostics` | `ResultSkipped(path, index, reason, line)` (XPD004). |
| `Xping.Evidence/SessionIds` | Doc: importers of JUnit and TRX always derive the id; TRX's `TestRun id` is not read (§9). |
| `Xping.Evidence/EvidenceFormat` | `TODO(spec 021-022)` becomes `TODO(spec 022)`. |
| `samples/results/` | `basic.trx` moves to `trx/generic/basic.trx` with its expected session; §13. `samples/README.md`. |
| `tests/Xping.Evidence.Tests` | §14. Delete `SampleResultsTests` (its last row was TRX). The session schema is loaded once for the JUnit and TRX golden tests (`SessionSchemaFile`): JsonSchema.Net registers it by id, so a second load fails. |
| `docs/specs/foundations/001-session-schema.md` | §3.1 `sessionId` and §7 (Deterministic): JUnit and TRX importers always derive it; TRX's `TestRun id` is not read. §3.4 `outcome`: TRX `NotExecuted` maps to `skipped`. |
| `docs/specs/core/020-junit-importer.md` | §5.3, §11: TRX reads `codeBase`, not `storage`. §12, §14, §15: XPD001 uses a new `WrongRoot`, which Spec 021 reuses. |

No new dependency.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Attachments, `ResultFiles`, output beyond the failure message (breakdown).
- Ordered, generic and web tests (§4.3).
- Joining MTP retry files into one test's attempts (Specs 023, 080).
- Wiring `--results` and exit codes into commands (Specs 038, 040; FU-001-0003).

## 16. Decisions

| Question | Decision |
|---|---|
| Method and case source | Method from `TestMethod` (Spec 002 §4.3), case from `testName` (§5.2). |
| `NotExecuted` | `skipped` (§6.1), to agree with JUnit of the same run. `notExecuted` is for tests that didn't run or finish for another reason. |
| `Warning`, `Completed` | `inconclusive`: not counted rather than guessed a pass. |
| Exception type | Never set (§6.2). Parsing it from the message would differ per framework and culture. |
| Failure site | Never set. MSTest (`Class Initialization method … threw exception`) and NUnit (`OneTimeSetUp:`) put it in the message, but MSTest's text is localized and neither is captured yet. A later change can add exact, captured prefixes, as Spec 020 §6.3 does for pytest. |
| Inner results | Parents are summaries; leaves are executions; no leaf is read as a retry without a captured, positive marker; top-level results never group (§7). |
| Session id | Derived, `TestRun id` not read (§9). |
| Partial state | From `ResultSummary`, a `RunInfo` error's outcome attribute, or an aborted leaf (§9). |
| Assembly path | `codeBase`, `storage` as fallback (§5.3). |
| Times on tests that didn't run | Dropped (§8). |
| New diagnostic codes | None (§12). |

## 17. Risks

- **TRX retries read as collisions until captured.** Until a host's retry marker is known (§7), retries in TRX become collisions (indistinct or demoted), not attempts. XP005 doesn't rely on them (Q3). Visible, never mixed; phase 1 captures it and adjusts §7 if a safe grouping exists.
- **Hosts that keep only the last attempt** hide flakiness, as in JUnit. XP005 uses `capture` (Q3).
- **TRX and JUnit of the same failure sign differently**: TRX has no exception type (§6.2), and a TRX `Timeout` reads `timeout` where JUnit says `failed` (no captured host writes it yet, §10). Spec 020 §17 already accepts this; a team that switches formats starts new failure modes once.
- **`partial` may be missed or overcalled.** If a host marks a crash in none of §9's places, the session reads `complete` and the missing tests look absent rather than lost; an adapter error with every test run reads `partial`. Under VSTest a crash shows only as a `RunInfo` error (§9). An adapter other than xUnit's that writes a `RunInfo` error per failed test would make every failing run `partial`: visible, and fixed by naming its line in §9 as xUnit's is. If xUnit changes its line's shape, xUnit runs with failures read `partial` until §9 follows.
- **MTP's published retry report is only the last attempt.** A pipeline that keeps only `TestResults/<name>.trx` loses the first attempt's tests; importing every attempt's file keeps them, each its own session (§10).
- **A crash loses every result under VSTest.** The phase 1 crash files hold no results, even for tests that ran before the crash. The session is `partial` with no executions; history sees a missing run, not passes.
- **`NotExecuted` under VSTest is more than a skip** (§6.1). MSTest's inconclusive and not-runnable tests read as `skipped` *(expected; not captured)*. None of these outcomes is counted in history (Spec 006 §5.2), so only reports see the difference.
- **`storage` lowercase.** Only when `codeBase` is missing; the assembly then differs in case from JUnit's. Keys have no assembly (Spec 002 §3), and §5.3 never mixes `codeBase` and `storage` in one file, so the spelling is consistent and Spec 002 §7's collision check is unaffected. Anything that compares `assembly` across a TRX and a JUnit session (Spec 023) must compare without case.
- **Large files**: as Spec 020 §17.

## 18. Conflicts found while writing this spec

- **Spec 020 §5.3 and §11** said TRX reads `storage`. VSTest lowercases it (confirmed in phase 1), so a TRX and a JUnit file of one run would disagree on `assembly`. Changed to `codeBase`, `storage` as fallback; Spec 020 updated.
- **Spec 001 §3.1** said `sessionId` is derived "when the input has none". TRX has one; it is not used (§9). Spec 001 §3.1 updated.
- **Spec 001 §3.4** didn't say what TRX `NotExecuted` maps to. `skipped` (§6.1); Spec 001 §3.4 updated.
- **Breakdown "inner results (retries)".** Inner results are also MSTest's folded data rows, which are cases, not retries. §7 reads no inner result as a retry without a captured marker; breakdown updated.
- **§9 `RunInfo` errors** (found in phase 1). The spec read any `RunInfo` error as a crash, attribute only. xUnit's VSTest adapter writes one per failed test, so every xUnit run with a failure would have read `partial`. Narrowed to every `RunInfo` error except xUnit's per-test line, which needs the text matched (never kept); §4.2 and §9 updated, decided in session.
- **§9 MTP exit code** (found in phase 2). MTP writes a `RunInfo` error with exit code 2 in every run where a test failed, so every failing MTP run would have read `partial`. That line is now also not a sign; any other exit code is. Decided in session.
- **§6.1 MTP timeout** (found in phase 2). The spec expected MSTest's `[Timeout]` to read `Timeout` under MTP; it reads `Failed`, as under VSTest. The mapping is unchanged; §6.1, §10, §13, §14 and §17 updated.
- **§7 data rows** (found in phase 1). Under VSTest, MSTest's folded rows are top-level results, not inner results with `resultType`. The rules already read them as cases; §7, §10 and §14's TRX/JUnit test updated.
- **Spec 002 §10 TRX excerpts** have no `TestDefinitions`. The test builds a minimal TRX from each (§13); the excerpts don't change.

## 19. Implementation phases

Built on `feat/spec-021-trx-importer` off `main`, one branch per phase (`phase/spec-021-trx-importer/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Needs Spec 020 phase 1 (the `Results/` helpers) merged first.

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Importer and VSTest | `1-vstest` | §3–§9, §11, §12; captures for the four `vstest-*` folders; `generic/`, `invalid/`; `basic.trx` moved; `SampleResultsTests` deleted. Confirms the VSTest rows of §10 and MSTest's retry shape (§17). | All; the crash tests on the VSTest captures. | — (Spec 020 phase 1) |
| 2. MTP | `2-mtp` | Captures for the three `mtp-*` folders, retry files and a crash included (§9). Confirms the MTP rows and the host differences of §10. | Golden for the new folders; the crash tests on the MTP captures. | 1 |
