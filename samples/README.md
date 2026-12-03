# Samples

Fixtures for tests and documentation. Keep them small and realistic.

| File | What it is |
|---|---|
| `config/full.xping.yml` | Every `.xping.yml` key, commented; valid (Spec 005 §6). `init` (Spec 043) can start from it |
| `config/valid/*.xping.yml` | Config files that load: required keys only, flow style with defaults written out, a newer minor with unknown keys (XPD010 warnings), a BOM |
| `config/invalid/*.xping.yml` | Config files that don't load. The first line of each is `# expect: <line>:<column> <message substring>`, the first error it must give |
| `results/trx/<host>-<framework>/` | TRX reports (Spec 021 §13), captured in the pinned `mcr.microsoft.com/dotnet/sdk` container (host name `runner`, checkout at `/home/runner/work/acme/acme`); the comment at the top names the host, framework, versions and command. `cart.trx` is a run of the usual tests (plus a `[Timeout]` and folded data rows for MSTest), `cart.junit.xml` the JunitXml.TestLogger report of the same run, `crash.trx` a run whose test host crashes. Only normalization: output cut to one line |
| `results/trx/generic/` | Hand-written TRX for the rules no capture shows (listed in Spec 021 §13), and `basic.trx`: the same three tests as `results/junit/generic/basic.xml` |
| `results/trx/<folder>/<case>.session.json` | The expected session of each TRX, as for JUnit |
| `results/trx/invalid/*.trx` | Files that give no session, with the same expect line as JUnit's `invalid/`: truncated, unbalanced tags, an undefined entity, an external entity pointing at `external-entity.secret.txt` (never read), a JUnit root |
| `results/junit/<writer>/<case>.xml` | JUnit reports (Spec 020 §13), one folder per writer of Spec 020 §10. Captured by running the writer in a pinned official container (`mcr.microsoft.com/dotnet/sdk`, `maven`, `gradle`, `python`, `node`; the tag is in each file's comment), host name `runner`, checkout at `/home/runner/work/acme/acme`), except `generic/`; the comment at the top names the writer, its versions and the command (double hyphens written as U+2010 twice). Each capture suite has a pass, an assertion failure, an unexpected exception, a skip, a parameterized test, an inherited test (.NET) and a test that fails once then passes. Only normalization: output cut to one line, `properties` to one entry |
| `results/junit/junitxml-logger/` | JunitXml.TestLogger 8.1.0 over VSTest: xUnit v3, NUnit 4 and MSTest 4 (`[Retry(3)]` on the flaky test: only the last attempt is written) |
| `results/junit/xunit/` | xUnit's own writers: `v3-retry-<n>.xml` are the three per-attempt reports of one Microsoft.Testing.Platform run with `--retry-failed-tests 2`; `v2-console.xml` is xunit.runner.console's, read with the non-.NET rules |
| `results/junit/surefire/` | Maven Surefire with `rerunFailingTestsCount=2`: `flakyFailure` and `rerunFailure`/`rerunError` children. `checkout.xml` fails with a cause chain |
| `results/junit/gradle/` | The same JUnit 5 tests under Gradle's test-retry plugin: each retry repeats the testcase |
| `results/junit/pytest/` | pytest with pytest-rerunfailures (`--reruns 2`): re-run runs are empty testcases; setup and teardown errors. `tb-short.xml` is the same run with `--tb=short` |
| `results/junit/jest-junit/` | jest with `jest.retryTimes(2)`: jest-junit writes only each test's final result |
| `results/junit/generic/` | Hand-written files for the rules no capture shows (listed in Spec 020 §13), and `basic.xml`: 1 passed, 1 failed, 1 skipped |
| `results/junit/<writer>/<case>.session.json` | The expected session of each report, imported with the fixed context of Spec 020 §13 and written indented by `SessionDocument`. A test compares them byte for byte; `.gitattributes` keeps the folder's line endings, since the session id hashes the report's bytes |
| `results/junit/<writer>/<case>.fingerprints.json` | The fingerprint lookup of a .NET report: `{ runName, fingerprint, declaringFullyQualifiedName, isParameterized }` per entry, with an inherited test |
| `results/junit/invalid/*.xml` | Files that give no session. The first line is `<!-- expect: XPD002 <line>:<column> -->` or `<!-- expect: XPD001 -->`: truncated, unbalanced tags, an undefined entity, an external entity pointing at `external-entity.secret.txt` (never read), a TRX root |
| `sessions/v1/minimal.json` | Session with required fields only, one passing execution |
| `sessions/v1/full.json` | Every session property at least once. Written byte-for-byte as the writer writes it (a test checks) |
| `sessions/v1/partial.json` | `state: partial`, an imported session with an overridden environment key |
| `sessions/v1/future-minor.json` | `schemaVersion: "1.7"` with unknown properties and enum values. Not schema-valid by design |
| `sessions/v1/future-major.json` | `schemaVersion: "2.0"`, which this version refuses |
| `sessions/invalid/*.json` | Files that are not sessions: truncated, and an integer `schemaVersion`. Each import gives XPD002 |
| `fake-importer/*.lines` | Input for the test-only importer that checks the importer contract (`<fqn>[(<arguments>)] <outcome>` per line). `crlf.lines` keeps CRLF endings (`.gitattributes`); `fingerprints.lines` is joined to a fingerprint lookup, `many.lines` has more than five tests without one (XPD005), `demoted.lines` has a method with a type-name-only case (XPD006) |
| `signatures/<dialect>/*.json` | Golden failure-signature cases (Spec 001 §4, §9), one folder per stack-trace dialect plus `none`. Each is `{ source, input, expected }`; `expected` pins the dialect, hash, quality and the frames read, or is `null` when there is nothing to sign. Python, Node and Ruby traces marked "Captured" came from real runs; the others follow the runners' documented output |
| `signatures/pairs.json` | Failures that must share a signature (`equal`) and failures that must not (`different`) |
| `identity/<sources>/src/*.cs`, `identity/Common.cs` | The test source the identity reports came from (Spec 002 §10): `xunit` (shared by xUnit v2 and v3, `#if XUNITV3` marks the v3-only test), `nunit4`, `mstest4` |
| `identity/<framework>/<writer>[-de].{trx,xml}` | Excerpts of real reports: every result's identity attributes, verbatim (TRX: `UnitTestResult testName` with the `TestMethod className`/`name` of its definition; JUnit: `testcase classname`/`name`, inside a `testsuite` named as the writer names it). Results are in source order; other elements and attributes are dropped. `-de` files keep only the culture-sensitive cases of the same run in de-DE (xUnit v3 in-process, NUnit VSTest TRX and JunitXml, MSTest VSTest TRX) |
| `identity/history/run-*.json` | Six sessions in record order for the alias test (Spec 002 §8): five runs of `CartTests.AddsItem` under its FQN key, then one under a fingerprint key |
| `facts/<fixture>/facts.json` | Hand-written static facts (Spec 003 §9), one `changeSetFacts` per folder, in canonical form (a test writes each back byte for byte). Spans and `text` point into the sources beside it: `old.<ext>`/`new.<ext>` for a one-file fixture, a subfolder per file (named after the file without its extension) otherwise. A side not analyzed for a reason other than `parseError` has no source |
| `facts/problem1-timeout`, `problem2-hollowed` | Pre-spec §4 Problems 1 and 2: a timeout loosened 250 ms → 2 s; three assertions removed, a test skipped as "flaky", the class under test replaced by a mock whose setup is the asserted value |
| `facts/q9-*`, `q17-expected-changed`, `bound-loosened`, `equal-strength-rewrite`, `expectation-unchanged` | Assertion strength (Q9) and expected values (Q17): level drops on one root, a tolerance 500× looser, looser bounds, a changed expectation, and rewrites that must not fire |
| `facts/helper-moved`, `q10-dependency-mocked`, `renamed-reformatted`, `disabled`, `suppressed`, `not-analyzed` | Assertions moved into a helper in another file; a mocked dependency and a partial mock; renamed tests with the same and a near body; every way to disable a test; `xping:ignore` comments; a side that doesn't parse |
| `facts/catalog` | No reader: every closed enum value and every field the other fixtures don't show (added, modified, deleted and renamed files, every `notAnalyzedReason`, a file in language `other`) |
| `facts/jest-weakened` | The one non-C# fixture: Jest, nested `describe`, `// xping:fp`, two weakened `expect`s and an `it.skip` |
| `history/` | A small valid history tree (Spec 006): `meta.json`; three run files under `runs/` (one backfilled, one with retries, a timeout budget and a signature, one still pending); `stats/state.json` folding the first two and one applied alias; two shards under `stats/tests/`, each at the path its declaration key hashes to. Every file is in canonical form (a test writes each back byte for byte) |
| `history/invalid/*.json` | History files readers reject with XPD013: a truncated run, a commit SHA that isn't hex, an outcome unknown to a required enum, a sensitive `runner.name`, a shard whose failures exceed its runs, a state with an unknown alias status |
| `providers/<provider>/<case>.env` | Hand-written CI environments for the provider readers (Spec 008 §13), `KEY=value` lines and `#` comments; `<provider>` is `github`, `gitlab` or `azure-devops`. Every case reads without XPD020. Specs 047–049 replace them with recorded fixtures |
| `providers/github/<case>.event.json` | The GitHub event file for the `.env` of the same name; tests point `GITHUB_EVENT_PATH` at it. `schedule` has no `repository`, `pr-deleted-fork` a `null` `head.repo`, `workflow-run-fork` an empty `pull_requests` |
| `check-results/*.json` | Check result goldens (Spec 007 §15), each built in C# (`CheckResultSamples`) and written byte for byte by `CheckResultJson`. Evidence kinds and `data` keys are illustrative: each rule spec owns its kinds and changes these files when it fixes them |
| `check-results/problem1-timeout.json` | Pre-spec Problem 1: one XP002 `warn` (`timeoutChange`, `durationBaseline`, `runnerSpeed`, `timeoutVerdict` `rerun`), `historyConfidence { high, 100 }`. Outcome `warn`, exit 0 |
| `check-results/problem2-hollowed.json` | Problem 2, an agent PR (`authorship: agent`, `applied: agent`): XP001 ×2 and XP004 at `block`, XP003 `warn` with `notFlaky`, one XP001 suppressed inline and `addedInChange`. Outcome `block`, exit 1 |
| `check-results/problem3-triage.json` | Problem 3, `mode: local`: two XP005 `info` (`rerun` from `flakyOnMain`, `investigate` from `neverFailsOnMain`, one without locations), history from another environment, `base.fetchedAt`, `head.workingTree`. Outcome `pass` |
| `check-results/error-config.json` | `outcome: error`, exit 2: two XPD009 on `.xping.yml` with line and column, no `policy` |
| `check-results/no-history.json` | A human GitLab MR with no history ref (`history.state: missing`) and one XP008 `info`. Outcome `pass` |
| `check-results/batch.json` | `mode: batch`: no provider fields, base and head refs, `results: []`, no `history`, one XPD029. Outcome `pass` |
| `check-results/full.json` | Every property at least once, and every value of the enums that repeat within one document (evidence `source`, `results[].state`, `level`, `category`, `confidence`, `ceiling`, `historyConfidence.level`, subject `kind` and `origin`, location `side`, suppression `source`, diagnostic `severity`) |
| `check-results/future-minor.json` | Hand-written reader fixture, not written by the writer: `schemaVersion: "1.7"`, unknown properties at every level, rule XP099, an unknown evidence kind and unknown enum values. Not schema-valid by design; `CheckResultReader` reads it (Spec 007 §9) |
| `check-results/future-major.json` | Hand-written reader fixture: `schemaVersion: "2.0"`, which `CheckResultReader` refuses with XPD015 |
| `identity/cases.json` | The identity fixture table: every report file with its writer, escaping and culture, and one entry per test case with the run name and case ID every one of its records must give |

Identity reports were captured with xunit.v3 4.0.3, xunit 2.9.3, NUnit 4.6.1 with NUnit3TestAdapter 6.3.1, MSTest 4.5.3, Microsoft.NET.Test.Sdk 18.12.0, JunitXml.TestLogger 8.1.0, Microsoft.Testing.Extensions.TrxReport 2.5.3 and the .NET 10 SDK, on macOS (en-US, and de-DE through `LANG=de_DE.UTF-8`).

Config fixtures are named `<name>.xping.yml`, never `.xping.yml` or `.xping.yaml`, so none is reported as an ignored config file (XPD011) when Xping checks this repository.

Changing a signature fixture's `expected` changes stored history. Do it only with a signature version bump (Spec 001 §4, Versioning).
