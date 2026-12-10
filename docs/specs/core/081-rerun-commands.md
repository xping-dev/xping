---
spec: "081"
status: in-progress
depends_on: ["001", "002", "005", "020", "021"]
---

# Spec 081: Re-run Command Builders

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-081-re-run-command-builders) (Q3). This file says exactly what to build.
> Contract: `RerunPlanner.Plan` and `RerunTemplate.Validate` in `Xping.Core/Rerun`; the placeholders of `capture.rerunCommand` (Spec 005 §6.6). Pure functions: no processes, no IO, no clock, no environment. Two new diagnostic codes (XPD048, XPD049). No new package, no new exit code; only the `rerunCommand` description in `schema/config.schema.json` changes.

## 1. Summary

`xping capture` (Spec 080) runs the test command once, imports its results and picks the failed tests. This spec turns that list into the commands that re-run only those tests:

- detect the runner from the wrapped command's argv (§4);
- for `dotnet test`, rewrite the argv: a filter for the selected tests, a results directory of its own, no build (§5, §6);
- for any other runner, fill the team's template, `capture.rerunCommand` (§7);
- otherwise say why it can't re-run, never guess a command (§8).

Two rules shape everything:

- **Select too much rather than too little.** A filter may run more tests than asked (a parameterized method's other cases, a method of the same name in another target). Capture keeps an execution only when its key is in the `Keys` of the invocation that produced it, and only from the **first** such invocation of the attempt in plan order; a selected test with no target in the first run matches on its key alone (JunitXml.TestLogger writes no target, Spec 020 §17), with the assembly when both have one. So extra tests, and a test that two invocations both happened to run (MTP's A/B pair), cost time, never evidence. A selected test that didn't run is visible: it has no re-run execution (Spec 080).
- **Evidence comes only from result files.** A re-run's exit code means nothing here: a test that fails again exits non-zero, and a project that matched no test may exit 8. Capture imports the re-run's results and ignores its exit code.

.NET is built first (Q3, M4). pytest, Maven, Gradle, jest and vitest are detected now, but their builders wait for their language's run-name rule (Specs 072–074, §9): until then, a result name can't be turned back into a filter without guessing.

## 2. Conventions

As Spec 001 §2. Also:

| Term | Meaning |
|---|---|
| Argv | The command as a list of strings, as `capture` got it after `--`. Never joined into a shell line. |
| Run name | The class the test ran on, `.`, the method (Spec 002 §4.3). `concreteClass` when present, else the class part of `fullyQualifiedName`. |
| Method filter | Selects every case of one method in one run class. |
| Invocation | One process `capture` starts for one re-run attempt. An attempt can need several (§5.4, §6). |
| *(expected)* | Runner behaviour from documentation, not yet seen on a capture. Phase 2 confirmed or corrected every one (`samples/rerun/README.md`). |

## 3. API (`Xping.Core/Rerun`)

```csharp
public static class RerunPlanner
{
    public static RerunPlan Plan(RerunRequest request);   // pure
}

public sealed record RerunRequest(
    IReadOnlyList<string> Command,        // the wrapped argv
    IReadOnlyList<RerunTest> Tests,       // chosen by Spec 080, any order
    string ResultsDirectory,              // this attempt's, chosen by Spec 080; opaque here
    string WorkingDirectory,              // capture's, repo-relative with '/' ("" at the root); for {file}
    DotnetTestMode DotnetMode,            // from DotnetTestModes.FromGlobalJson; ignored for other commands
    string? Template);                    // capture.rerunCommand, head side (Spec 005 §10); parsed here (§7.1)

public sealed record RerunTest(
    string Key, string FullyQualifiedName, string? ConcreteClass,
    string? DisplayName, string? SourceFile, bool Indistinct)
{
    public static RerunTest From(TestExecution execution);   // identity fields; Indistinct = identity.indistinct == true
}

public enum DotnetTestMode { VSTest, Mtp }

public static class DotnetTestModes
{
    // "test": { "runner": "Microsoft.Testing.Platform" } → Mtp; anything else, null or unreadable → VSTest.
    // Read as the SDK reads it: comments allowed, names with case, the value without. A trailing
    // comma is read too, though SDK 10.0.404 fails on it.
    public static DotnetTestMode FromGlobalJson(string? globalJsonText);
}

public sealed record RerunPlan(
    RerunRunner Runner,
    IReadOnlyList<RerunInvocation> Invocations,   // empty when Unavailable is set or every test is skipped
    IReadOnlyList<RerunSkip> Skipped,
    RerunUnavailable? Unavailable);

public enum RerunRunner { Unknown, Template, DotnetTestVSTest, DotnetTestMtp, Pytest, Maven, Gradle, Jest, Vitest }

public sealed record RerunInvocation(
    IReadOnlyList<string> Argv,
    string? ResultsDirectory,         // where the results land; null: in place, through `results` (§7.3)
    RerunScope Scope,
    IReadOnlyList<string> Keys,       // the selected keys this invocation covers, ordinal order
    bool CmdSafe);                    // no argument holds a cmd.exe metacharacter (§5.5)

public enum RerunScope { Method, Test }

public sealed record RerunSkip(string Key, RerunSkipReason Reason);
public enum RerunSkipReason { Indistinct, CustomName, TooLong, NoValue }

public sealed record RerunUnavailable(
    RerunUnavailableReason Reason,
    string? Program,                       // §4; null for EmptyCommand and InvalidTemplate
    IReadOnlyList<string> TemplateErrors); // §7.1; empty unless InvalidTemplate
public enum RerunUnavailableReason { UnknownRunner, NotBuilt, EmptyCommand, InvalidTemplate }

public static class RerunTemplate
{
    public static IReadOnlyList<string> Validate(string text);   // §7.1's errors; empty when valid
}
```

`Plan` is deterministic: the same request gives the same plan, whatever the order of `Tests`. Every list it returns is in ordinal order. Tests are deduplicated by key: Spec 080 selects by `(key, target)`, so one key can arrive once per target with different fields. The merged test is `Indistinct` when any copy is; its other fields come from the copy whose `(FullyQualifiedName, ConcreteClass, DisplayName, SourceFile)` is least in ordinal order, null first.

Code lives in `Xping.Core`: it needs `TestExecution` from `Xping.Session`, and nothing from the importers or the CLI.

## 4. Runner detection

Order:

1. A template is set: `Template` (§7). It wins over a built-in builder, so a team can always correct one. An invalid template gives `InvalidTemplate` with its errors and no invocations; the built-in builder is not used instead, since the team asked for the template.
2. `Command` is empty: `EmptyCommand`.
3. `argv[0]`'s file name, case-insensitive, without a `.exe`, `.cmd` or `.bat` extension:

| Program | Rest of argv | Runner | v1 |
|---|---|---|---|
| `dotnet` | `argv[1]` is `test` | `DotnetTestVSTest` or `DotnetTestMtp`, by `DotnetMode` | Built (§5, §6) |
| `pytest`, `py.test` | — | `Pytest` | `NotBuilt` (Spec 073) |
| `python`, `python3`, `python3.N` | `-m pytest` | `Pytest` | `NotBuilt` |
| `mvn`, `mvnw` | — | `Maven` | `NotBuilt` (Spec 072) |
| `gradle`, `gradlew` | — | `Gradle` | `NotBuilt` (Spec 072) |
| `jest` | — | `Jest` | `NotBuilt` (Spec 074) |
| `vitest` | — | `Vitest` | `NotBuilt` (Spec 074) |
| anything else | | `Unknown` | `UnknownRunner` |

Before step 3, one launcher prefix is dropped: `npx`, `pnpm exec`, `yarn`, `bunx`, `uv run`, `poetry run`, `pipenv run`. `npx jest` is `Jest`; `npm test` and `make test` run a script whose content Xping can't see, so they are `UnknownRunner`. A launcher with nothing after it is `EmptyCommand`. `RerunUnavailable.Program` is the launcher and the next token (`npx mocha`, `yarn test`), or argv[0]'s file name without one.

**Indistinct tests are skipped by every builder and by templates**, reason `Indistinct`: one key stands for several tests (Spec 002 §7, Spec 023 §5.5), so a re-run's outcome can't be credited to the one that failed. Global options of `dotnet` before the verb (`dotnet --diagnostics test`) are not recognized: the verb must be `argv[1]`.

`DotnetMode` comes from the `global.json` the .NET SDK itself would use: Spec 080 finds it (the nearest one from the working directory up) and passes its text to `DotnetTestModes.FromGlobalJson`. Projects that run Microsoft.Testing.Platform (MTP) through VSTest's bridge (`TestingPlatformDotnetTestSupport` without the `global.json` switch) are `VSTest` here. The .NET 10 SDK refuses to run them, so there is nothing to re-run; older SDKs are not tested.

## 5. `dotnet test` with VSTest

### 5.1 Selecting tests

Per test, in order:

1. `Indistinct` → skipped (§4).
2. The run name. With `ConcreteClass`: `ConcreteClass + "." + method`, where the method is the text after the last `.` outside `<…>` in `FullyQualifiedName`. Without: `FullyQualifiedName` itself, and the method is found the same way.
3. The method must be a C# identifier (letters, digits, `_`, not starting with a digit), and the class part must hold no whitespace outside `<…>` and `(…)` (`Loads appsettings.json` reads as a class `Loads appsettings`); for an inherited test, the class part of `FullyQualifiedName` too. Otherwise the result carried a custom display name (Spec 002 §4.3 step 4: `Adds 1.5 items`) and VSTest's `FullyQualifiedName` holds something else → skipped, `CustomName`.
4. Grouped by run name. Two failed cases of one method share one filter, and the invocation's `Keys` lists both.

Run names keep what the runner printed: `+` for nested classes (`Acme.Shop.Tests.Outer+Inner.Works`) and closed generic fixtures (`Acme.Shop.Tests.GenericFixture<Int32>.Works`). Inherited tests use the class they ran on, which is what every runner reports (Spec 002 §4.4).

**Always a method filter.** VSTest's `FullyQualifiedName` is the same for every case of an xUnit theory or an MSTest data row, so one case can't be selected. The whole method re-runs; capture keeps the failed case's execution by its key. The filter is one clause per method:

```
FullyQualifiedName=<m>
```

It selects every case of a parameterized method in xUnit, MSTest and NUnit, and NUnit's generic methods. NUnit's adapter parses the filter itself, and crashes on an unbalanced `\(`, so there is no `~<m>\(` clause: one would lose every NUnit test of the batch. Seen on NUnit3TestAdapter 6.3.1 with its defaults; adapter 3.x and `NUnit.UseNUnitFilter=false` are not tested, and may not select a parameterized method's cases (they show as not re-run).

`<m>` is the run name with VSTest's filter characters escaped by a backslash: `\ ( ) & | = ! ~`. Then, unless the head runs a `.dll` or `.exe` directly (§5.2: then `dotnet test` hands the filter to vstest.console without MSBuild), because `dotnet test` hands the filter to MSBuild as a property, `%` becomes `%25`, `,` becomes `%2C`, `;` becomes `%3B` and `"` becomes `%22`: a fixture with constructor arguments (`Args(1,"a b")`) otherwise fails the whole command.

### 5.2 Rewriting the argv

The argv splits at its first `--`: options before it, RunSettings arguments after it (`-- MSTest.Parallelize.Workers=1`). The tail is kept, except `RunConfiguration.ResultsDirectory=…` and `RunConfiguration.TestCaseFilter=…`, which would compete with the added directory and filter. In the head:

| Removed | Why |
|---|---|
| `--filter` | Replaced. The selected tests already passed the team's own filter in the first run. |
| `--results-directory` | Replaced. |
| `--logger`, `-l`, except a `console` logger | A TRX, JUnit or HTML logger with an absolute `LogFilePath` would overwrite the first run's file, which `check` reads later. A GitHub annotation logger would report the failure twice. |
| `CollectCoverage` and `Coverlet*` in `-p`/`--property`, alone or in a `;` list | Coverlet would overwrite the first run's coverage file with the failed tests' coverage. `--collect` stays: it writes to the results directory. |

Each option in all three spellings: `--opt value`, `--opt=value`, `--opt:value`. Everything else stays: configuration, framework, runtime, `--settings`, `--blame*`, `--collect`, `--diag`, positional project or solution paths.

Then added, in this order, before the tail:

1. `--no-build`, unless the head already has it or any token that doesn't start with `-` ends in `.dll` or `.exe` (the value of an option such as `-e`, `--diag`, `--settings` or `--test-adapter-path` doesn't count). Safe: capture re-runs only after the first run wrote results, so the build it needs exists, with the same configuration and framework options.
2. `--filter`, the batch's clauses (§5.1) joined by `|`.
3. `--logger`, `trx`. No `LogFileName`: a fixed name is overwritten by each project of a solution. The default name (user, machine, timestamp) is unique per project and target: projects of one solution that finish in the same second get `[1]`, `[2]`.
4. `--results-directory`, the invocation's directory (§5.4).

Example. Command `dotnet test Acme.sln -c Release --logger "trx;LogFileName=/out/r.trx" --logger "console;verbosity=normal" -- RunConfiguration.TreatNoTestsAsError=true`, failed tests `Acme.Shop.Tests.CartTests.AddsItem` and case `(qty: 2)` of `Acme.Shop.Tests.PriceTests.Rounds`:

```
dotnet test Acme.sln -c Release --logger console;verbosity=normal --no-build
  --filter FullyQualifiedName=Acme.Shop.Tests.CartTests.AddsItem|FullyQualifiedName=Acme.Shop.Tests.PriceTests.Rounds
  --logger trx --results-directory <dir>/1 -- RunConfiguration.TreatNoTestsAsError=true
```

(Shown wrapped; one argv element per token, the filter one element.) `TreatNoTestsAsError` may fail projects with no selected test; their exit code is ignored (§1).

Results: TRX, read by Spec 021. Keys match the first run's even when it was read from JUnit (Spec 021's `TrxAndJUnitOfOneRunGiveTheSameKeys`).

### 5.3 What is not added

- No `--framework`. Restricting a solution to one target fails projects that don't have it. A multi-target project re-runs every target; capture keeps the target it selected, by `(key, target)`.
- Loggers and a `ResultsDirectory` in a `.runsettings` file are not touched. The command-line directory wins over the file's; a logger configured there with an absolute path can still overwrite a first-run file (§14).

### 5.4 Batches

A Windows command line is limited, and batch files (`npx.cmd`, `mvnw.cmd`, a template's program) go through `cmd.exe`, whose limit is 8,191 characters. The budget is **8,000 characters** of the command line as `ProcessStartInfo.ArgumentList` quotes it on Windows (the `CommandLineToArgvW` rules), on every OS, so goldens don't depend on the OS.

Run names are taken in ordinal order and added to the current batch while the whole argv fits. A batch that would overflow is closed and a new one opened. A run name whose own filter doesn't fit with the rest of the argv is skipped, `TooLong`.

A run name that holds `(`, `)` or `"` (a fixture's constructor arguments) gets a batch of its own, after the others. NUnit's filter parser crashes on some of them (`Args('(')`, `Args("a\"b")`), and would lose the whole batch; this way such a test loses only itself.

Invocation `n` (from 1) writes to `<ResultsDirectory>/<n>`.

### 5.5 Batch files on Windows

Without a shell, an argument reaches the program as it is, except when the program is a `.cmd` or `.bat` file: Windows starts those through `cmd.exe`, which reads `% ^ & | < > ( ) " !` as syntax even inside an argument. A VSTest filter is full of `|`, and a template value is a test name nobody vetted (`x & calc`). So every invocation carries `CmdSafe`: true when no argument holds one of those characters or a control character (below U+0020: a line break ends a `cmd.exe` command). Spec 080 never starts an invocation whose program resolves to a batch file unless it is `CmdSafe`; its keys are reported as not re-run, with the reason. Escaping for `cmd.exe` is not attempted: its rules differ by context and a mistake runs a command.

## 6. `dotnet test` with Microsoft.Testing.Platform

In MTP mode (.NET 10 SDK, `global.json` switch), `dotnet test` passes its options to each test application, and filter options differ per framework: MSTest and NUnit read VSTest's syntax through `--filter`; xUnit v3 has `--filter-method`, and from 4.x reads `--filter` too. An application rejects an option it doesn't know with exit code 5 before it runs any test. So each batch is **two invocations** with the same selection, and each project accepts at least one of them:

| Invocation | Filter | Results | For |
|---|---|---|---|
| A | `--filter` with §5.1's clauses, without the MSBuild encoding (MTP options don't pass through MSBuild) | `--report-trx` | MSTest, NUnit |
| B | `--filter-method` followed by each run name (`Acme.Shop.Tests.Outer+Inner.Works`), one value per run name | `--report-xunit-junit` (xUnit's built-in writer, read by Spec 020; no extra package; its default file name differs between applications only by a timestamp in microseconds) | xUnit v3 |

This needs no knowledge of which framework a project uses. `--report-trx` needs the Microsoft.Testing.Extensions.TrxReport package, which MSTest's SDK brings and NUnit projects add; a project without it rejects the option, and its tests show as not re-run. A project of the other framework exits 5 without running anything; a project with no matching test runs none. An xUnit v3 4.x project that references the TrxReport package accepts both, so its tests run twice per attempt. Evidence is safe (capture keeps only the first invocation's, §1); it costs time. Without the package it rejects A for `--report-trx` (confirmed on xunit.v3 4.0.3, SDK 10.0.404).

TUnit (`--treenode-filter`) and frameworks not listed reject both, so their tests show as not re-run. Added by demand.

**Rewriting.** The same split at `--` as §5.2. Removed from the head **and from what follows `--`**, which reaches the test applications like any other option (a second `--results-directory` there exits 5; a filter narrows the added one): `--filter`, every `--filter-*`, `--treenode-filter`, `--results-directory`, every `--report-*`, `--coverage`, `--coverage-*`, `--coverlet`, `--coverlet-*`, and §5.2's coverage properties. `--filter-*` takes every token up to the next one that starts with `-`, since xUnit's filters take several values. The others take one value (`--report-*` only when its name ends in `-filename`; `--coverage` and `--coverlet` none), since a project or solution path may follow: MTP mode accepts positional arguments. Added: `--no-build` (unless present, or the head has `--test-modules`, which runs prebuilt applications), the filter, the report option, `--results-directory <ResultsDirectory>/<n>`. Invocations are numbered A then B per batch: batch 1 gives `1` and `2`.

Batches as §5.4, sized by the longer of the two invocations.

## 7. Templates (`capture.rerunCommand`)

For any runner without a builder: `npm test -- -t {name}`, `pytest -k {name} --junitxml={results}/r.xml`.

### 7.1 Parsing

The template is split into argv without a shell:

- Whitespace separates tokens. `"…"` and `'…'` group; inside `"…"`, `\"` and `\\` are the only escapes; `'…'` has none. The quotes are removed, and quoted and unquoted parts next to each other form one token (`'$'{method}` is `$` then the method).
- `{placeholder}` and `{placeholder:regex}` are replaced inside a token; the value never splits the token, so a name with spaces stays one argument. `{{` and `}}` are literal braces.

`Validate` returns errors, each a sentence. `Plan` runs it first; capture reports them as XPD048 and still runs the test command and passes its exit code through (§8). The config loader doesn't call it: a config error exits 2, which `capture`'s exit-code contract doesn't allow (Q29), and the base side's template is never read (Spec 005 §10).

| Error | Why |
|---|---|
| Unbalanced quote; `{` without `}`; empty `{}` | |
| Unknown placeholder or modifier | Lists the valid ones. |
| No test placeholder (`{name}`, `{fqn}`, `{class}`, `{method}`, `{file}`) | It would re-run every test, not the failed ones. |
| Shell syntax outside quotes: a token that is `&`, `&&`, `\|`, `\|\|`, `\|&` or `;`; a token that starts with `>`, `<`, `1>` or `2>`; a token that contains `&&`, `\|\|`, `` ` `` or `$(` | There is no shell: it would reach the runner as an argument. |
| `$NAME` or `${NAME}` outside `'…'` (bare or inside `"…"`) | Not expanded. A literal `$` is written inside `'…'`. `$` right before a placeholder (`x${method}`) is the same error: write `x'$'{method}`. |
| No program (template is only whitespace) | |

### 7.2 Placeholders

| Placeholder | Value | Missing when |
|---|---|---|
| `{name}` | `displayName`: the name the runner printed (`test_total[2-3]`, `adds one item`) | the result had no display name |
| `{fqn}` | The run name (§2): `classname.name` outside .NET (Spec 020 §5.1) | — |
| `{class}`, `{method}` | The run name split at its last `.` outside `<…>` (§5.1 steps 2–3) | §5.1 step 3 fails (a custom name, a jest title), or the name has no such `.` |
| `{file}` | `source.file`, made relative to `WorkingDirectory` with `/` (`../lib/test_x.py` when outside it), since the runner resolves paths from where it runs | the result had no source: importers keep only absolute paths under the repository root (Spec 020 §5.4), so pytest's and most JavaScript reports, and every TRX, have none |
| `{results}` | `<ResultsDirectory>/<n>` | — |

`:regex` escapes the value for a regular expression (`\ ^ $ . | ? * + ( ) [ ] { } /` get a backslash), for runners whose filter is a pattern (`jest -t`, `vitest -t`). Anchoring is up to the template: `-t ^{name:regex}$`. On Windows, `npx` and `npm` are batch files and `^`, `(`, `)` are `cmd.exe` syntax, so such an invocation is not `CmdSafe` (§5.5) and doesn't run there. A template meant for Windows runners names the runner's executable (`node node_modules/jest/bin/jest.js`) instead of a `.cmd` launcher.

### 7.3 Invocations

One invocation **per test**, scope `Test`: placeholders take one test's values, and runners disagree on how to pass several (`-t` takes one pattern, pytest takes many ids). An indistinct test is skipped (§4). A test with a missing value for a placeholder the template uses is skipped, `NoValue`; one whose argv exceeds §5.4's budget, `TooLong`. Invocations are numbered in key order.

Without `{results}`, the runner writes where it always does: `ResultsDirectory` is null and capture reads the re-run through `results` (Spec 005 §6.3). Those are the first run's paths, and every invocation of the attempt writes to them. So capture moves the first run's files aside before the first invocation, reads (and moves aside) each invocation's results before the next one starts, and puts the first run's files back after the last (Spec 080). With `{results}`, capture reads that directory.

## 8. Can't re-run

| Plan | Diagnostic (emitted by `capture`, Spec 080) |
|---|---|
| `Unavailable`: `UnknownRunner`, `NotBuilt`, `EmptyCommand` or `InvalidTemplate` | XPD048, once (one per error for `InvalidTemplate`, at `.xping.yml`'s key). `UnknownRunner` names `Program`; `NotBuilt` names the runner (`RerunPlan.Runner`), not the launcher (`npx jest` is jest). |
| Tests in `Skipped` | XPD049, once per attempt plan, with the count by reason and the first five keys |

Messages:

```
can't re-run failed tests: 'npm' is not a test runner Xping knows; set capture.rerunCommand in .xping.yml
can't re-run failed tests: re-runs for pytest are not built yet; set capture.rerunCommand in .xping.yml
can't re-run failed tests: capture.rerunCommand: unknown placeholder '{nme}'; use name, fqn, class, method, file or results
3 failed tests can't be re-run: 2 have a custom display name, 1 is indistinct (Acme.Tests.A#…, …)
```

Capture still exits with the test command's code (Spec 080).

## 9. Other runners: what their builders will do

Recorded now so Specs 072–074 start from it. None is built in v1: each needs its language's run-name rule (Spec 002 §4.5) to turn a result back into a filter. Until then, `classname.name` outside .NET can't be split reliably (pytest's `tests.test_cart.TestCart.test_total`: which part is the file?). Each language spec adds its builder to this spec, with goldens, in its own PR.

| Runner | Filter | Results | Skip the build |
|---|---|---|---|
| pytest | node ids as arguments, `path/test_x.py::Class::test[id]` (case-level) | `--junitxml=<dir>/r.xml`, replacing the team's | — |
| Maven Surefire | `-Dtest=pkg.Class#method+method2,…` and `-Dsurefire.failIfNoSpecifiedTests=false` for multi-module builds | none: reports go to `target/surefire-reports`, in place (§7.3) | not safe (other modules) |
| Gradle | `--tests pkg.Class.method`, one per method | in place, `build/test-results` | Gradle decides |
| jest | `-t <regex of the full title>` plus the test file as a path pattern | `jest-junit` through `JEST_JUNIT_OUTPUT_DIR` | — |
| vitest | `-t <regex>` plus the file | `--reporter=junit --outputFile=<dir>/r.xml` | — |

Templates (§7) cover these runners until then.

## 10. Decisions

| Question | Decision |
|---|---|
| A parameterized case that can't be filtered (breakdown) | Every .NET re-run is a method filter (§5.1). The failed case's evidence stays per case: the runner reports each case, and capture keeps only selected keys. Nothing is marked in the session: `xpingRerun` still means "ran apart from the rest" (Spec 001 §3.6), true for a method re-run. The plan's `Scope` tells Spec 080, which records it in `summary.json`. |
| Over- or under-select | Over (§1). Under-selection loses evidence silently unless capture reports it; over-selection costs time only. |
| VSTest vs MTP | `global.json`, read the way the SDK reads it (§4). MTP framework differences are handled by two invocations (§6), not by detecting the framework: detection would need the test binary's path or package references, neither of which the session holds. |
| Template vs built-in | Template wins (§4). |
| Template: one invocation per test, or all tests in one | Per test (§7.3). No join syntax in v1. |
| Template errors | Checked by `capture` when it plans, not by the config loader: XPD048 warnings, the test command still runs and its exit code passes through (Q29). A loader error would exit 2, and on the base side would make the whole base file unusable and drop the base policy to the defaults (Spec 005 §8). `check` doesn't use the template, so it doesn't check it. |
| Length budget | 8,000 characters everywhere (§5.4). |
| Where the code lives | `Xping.Core/Rerun` (§3). |
| Non-.NET runners | Detected now, built with their language specs (§9). The breakdown's ".NET first; other runners by demand". |

## 11. Diagnostics

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`:

| Code | Name | Severity | When |
|---|---|---|---|
| XPD048 | `RerunUnavailable` | warning | The plan has `Unavailable` (§8). |
| XPD049 | `RerunTestsSkipped` | info | The plan skipped tests (§8). |

Template errors are XPD048 (`InvalidTemplate`), not XPD009: they never stop `capture` (§7.1).

## 12. Fixtures (`samples/rerun/`)

| Path | Content |
|---|---|
| `<case>.request.json` | A request: `command`, `dotnetMode`, `template`, `resultsDirectory` (`/r`), `tests` (`RerunTest` fields); optional `workingDirectory` (default `""`) and `globalJson` (a `global.json`'s text, read for the mode when there is no `dotnetMode`; without both, VSTest). |
| `<case>.plan.json` | The expected plan. |
| `xunit-v3/` | A small xUnit v3 project for phase 2's end-to-end test: a passing test, a failing test, a theory with one failing case, a nested class's failing test. References `xunit.v3` through `Directory.Packages.props`, so restoring it needs no package the repo's own tests don't already use. Not in `Xping.slnx`. `samples/rerun/Directory.Build.props` and an empty `samples/rerun/Directory.Build.targets` are found first, so the repo's are not imported (its targets would add `xunit.v3` twice, coverage and `tests/Shared`); central package versions still apply. The props make an MTP test executable (`OutputType=Exe`, `IsTestProject`) without the repo's analyzer mode, warnings as errors or XML-doc requirement, which a deliberately failing sample doesn't meet, and set `NuGetAudit=false` so restore makes no audit call. |

Cases (phase 1): one test; two cases of one theory (one filter, two keys); a nested class; a closed generic fixture with one and with two type arguments (`%2C`); a fixture with constructor arguments (`%22`, a batch of its own); an inherited test (`ConcreteClass`); a custom display name (skipped); an indistinct test (skipped); filter characters in a run name (escaped); a team `--filter`, `--results-directory`, TRX logger with absolute path, console logger and RunSettings tail with `RunConfiguration.ResultsDirectory`; `--no-build` already present; `-c Release bin/Tests.dll`; one key twice with different fields (merged); a template value with `&` (not `CmdSafe`); 300 tests (three batches); one run name longer than the budget; MTP with xUnit and MSTest flags to remove; each unknown and not-built program, with and without a launcher, and a launcher alone; a commented `global.json` with trailing commas; MTP with `--test-modules`; MTP with options after `--` and a project after a removed option; coverage properties and a `.exe` in an option's value; a custom display name with a dot; an indistinct test under a template; `{file}` from a subdirectory; a template with each placeholder, `:regex`, quotes, `{{`, no `{results}`, a missing value.

## 13. Tests

`Xping.Core.Tests/Rerun`:

- `GoldenPlansMatch` (theory over `samples/rerun/*.request.json`).
- `PlansDontDependOnTestOrder` (each golden request, tests shuffled).
- `AFailedCaseReRunsItsWholeMethod` / `TwoCasesOfOneMethodShareOneFilter`
- `TheRunClassIsUsedForInheritedTests` / `NestedAndGenericRunNamesAreKeptAsPrinted`
- `FilterCharactersAreEscaped` / `ACustomDisplayNameIsSkipped` / `IndistinctTestsAreSkipped`
- `TheTeamsFilterResultsDirectoryAndFileLoggersAreReplaced` / `AConsoleLoggerIsKept` / `RunSettingsArgumentsStayAfterTheSeparator`
- `NoBuildIsAddedOnce` / `NoBuildIsNotAddedForADll`
- `MsBuildSeparatorsAreEncodedInVSTestFilters` / `TailResultsDirectoryAndFilterAreDropped` / `DuplicateKeysMergeTheSameWayInAnyOrder` / `CmdMetacharactersMakeAnInvocationUnsafe`
- `AFixtureWithArgumentsGetsItsOwnBatch` / `BatchesStayWithinTheBudget` / `ARunNameLongerThanTheBudgetIsSkipped` / `EachInvocationHasItsOwnResultsDirectory`
- `MtpGivesOneInvocationPerFilterSyntax` / `MtpRemovesMultiValueFilterOptions`
- `GlobalJsonSelectsMtp` / `GlobalJsonCommentsAndTrailingCommasAreRead` / `AnUnreadableGlobalJsonIsVSTest` / `TestModulesGetNoNoBuild`
- `TemplatesSkipIndistinctTests` / `FileIsRelativeToTheWorkingDirectory` / `ALauncherAloneIsAnEmptyCommand`
- `AnInvalidTemplateIsUnavailableNotABuiltInFallback` / `DollarBeforeAPlaceholderIsAnError`
- `DllModeFiltersAreNotMsBuildEncoded` / `ControlCharactersMakeAnInvocationUnsafe`
- `UnknownProgramsCantReRun` / `KnownRunnersWithoutABuilderSayNotBuilt` / `LaunchersAreSeenThrough` / `AnEmptyCommandCantReRun`
- `ATemplateWinsOverABuiltInRunner` / `TemplateTokensAreSplitWithoutAShell` / `AValueWithSpacesStaysOneArgument` / `RegexValuesAreEscaped` / `AMissingValueSkipsTheTest` / `WithoutResultsTheRunIsReadInPlace`
- `TemplateErrors` (theory: each row of §7.1).

Integration tests start `dotnet` with the CI variables (`CI`, `GITHUB_*`, `GITLAB_*`, `TF_BUILD`, `SYSTEM_*`) removed from the child's environment (AGENTS.md, Tests).

`Xping.Cli.IntegrationTests/Rerun` (phase 2, real processes, no network):

- `AFailingXunitTestIsReRunAlone`: `dotnet test --project samples/rerun/xunit-v3` once (it fails), then the plan's invocations for the failing test; the re-run's results hold that test and no other method.
- `AFailingTheoryCaseReRunsItsMethod`: the theory's two cases run; the failed case's key is among them.
- `TheOtherFrameworksInvocationRunsNothing`: invocation A against the xUnit sample exits without results for any test.

The mixed-solution case (§6: an MSTest and an xUnit project in one run, each failing test in exactly one invocation's results) needs MSTest packages the repo doesn't restore, so phase 2 checks it by hand once and records the command, versions and outcome in `samples/rerun/README.md`, as Specs 020 and 021 record their captures. The same goes for VSTest (§4's bridge, §5.1's NUnit and generic clauses with the MSBuild encoding, §5.2's tail and §5.3's directory precedence): the repo's `global.json` selects MTP and its packages have no VSTest adapter, so these are recorded runs on a copy of the samples with its own `global.json`, not integration tests.

## 14. Risks

- **Runner flags change** (breakdown). Goldens pin today's flags; phase 2's captures confirm them, and `samples/rerun/README.md` says which versions they were seen on. A wrong flag shows as "not re-run", never as wrong evidence.
- **Over-selection costs time.** A theory with 500 cases re-runs all of them. Spec 080's time cap bounds it.
- **A file logger configured in `.runsettings` with an absolute path** overwrites the first run's file (§5.3). Rare; documented.
- **MTP rejection behaviour** (§6). An application that accepts both invocations runs its tests twice (§6: xUnit v3 4.x with the TrxReport package). That costs time, never evidence.
- **Order-dependent tests** pass when re-run alone. That is evidence, not noise: XP005 says "order-dependent" (Spec 080), unless history shows the test flaky on main (Spec 032 §8).
- **Templates run per test.** Ten failed tests with `npm test -- -t …` is ten full `npm test` start-ups per attempt.

## 15. Conflicts found while writing this spec

- **Breakdown: "mark the evidence as such"** for a method-level re-run. The session needs no mark: each case is reported on its own, and capture keeps only selected keys (§10). The plan's scope goes to Spec 080's `summary.json`. Breakdown updated.
- **Breakdown scope listed pytest, Maven, Gradle, jest and vitest as built.** Their result names can't be turned into filters before Specs 072–074 define run names (Spec 002 §4.5, Spec 020 §5.1). Detected now, built with those specs (§9). Breakdown updated; Specs 072–074's rows note it.
- **Spec 080 assumed a re-run's exit code shows whether the phase failed.** It doesn't: tests failing again is the normal case (§1). Spec 080's entry now reads evidence from results only, keeps only selected keys from re-run sessions, reports selected keys that didn't run, and restores in-place result files (§7.3).
- **Spec 005 §6.6** left placeholders and validation to this spec. They are §7. Validation is `capture`'s, not the loader's (§10): a loader error would break `capture`'s exit-code contract and could void the base policy. Spec 005 §6.6 updated.
- **Breakdown dependencies** listed 002 and 005. This spec also reads Spec 020's and 021's identity output (run names, display names, TRX keys). Updated.

## 16. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rerun/` (new) | §3–§7. |
| `schema/config.schema.json` | `capture.rerunCommand` description: a template that wins over the built-in builders; placeholders in Spec 081 §7. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD048, XPD049. |
| `samples/rerun/`, `samples/README.md` | §12. |
| `tests/Xping.Core.Tests/Rerun/`, `tests/Xping.Cli.IntegrationTests/Rerun/` | §13. |

### Out of scope

- Starting processes, timeouts, caps, choosing the failed tests, `summary.json`, moving in-place result files aside (Spec 080).
- CI-level re-runs (Spec 082).
- The local `Repro` model in `Xping.Core/Triage` (Spec 060 deletes it).
- Builders for pytest, Maven, Gradle, jest, vitest (Specs 072–074, §9); TUnit and other .NET frameworks (by demand).

## 17. Implementation phases

Built on `feat/spec-081-rerun-commands` off `main`, one branch per phase (`phase/spec-081-rerun-commands/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §13 | Depends on |
|---|---|---|---|---|
| 1. Planner | `1-planner` | §3–§8, §11; goldens; the schema description. | `Xping.Core.Tests` | — (Spec 005 [in `main`]) |
| 2. Captures | `2-captures` | The `xunit-v3/` sample and the recorded runs (§13); confirms every *(expected)* in §4–§6 with real runs, correcting this spec and the goldens in the same PR. | `Xping.Cli.IntegrationTests` | 1 (Spec 020 phase 1 [xUnit JUnit], Spec 021 phase 2 [MTP TRX]) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
