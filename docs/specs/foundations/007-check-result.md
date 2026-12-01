---
spec: "007"
status: draft
depends_on: ["004", "005"]
---

# Spec 007: Check Result & Machine Output Contract (`--format json` v1)

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-007-check-result--machine-output-contract---format-json-v1) (Q8, Q19, Q20, Q22). This file says exactly what to build.
> Contract: `schema/check-result.schema.json` (public, `urn:xping:schema:check-result:v1`), the C# model in `Xping.Core/Results`, and the writer, reader and `IReporter` contract in `Xping.Reporters`. Project: `Xping.Core`, `Xping.Reporters`, plus CLI wiring in `Xping.Cli`.

## 1. Summary

`xping check` produces one `CheckResult`. Every reporter reads it: text, JSON, SARIF, the PR comment, the CI summary. Its JSON form is what agents read (`--format json`) and what `xping comment --from` (Spec 051) renders from. This spec fixes:

- the document: inputs, findings, suppressed findings, diagnostics, policy, outcome, timing (§3–§6);
- when a result is written, including when `check` fails (§7);
- the JSON writer: byte-for-byte deterministic (§8);
- the reader: tolerant of a newer minor, safe on an untrusted file (§9);
- versioning, and a compatibility test that guards every `schema/*.json` (§10);
- the `IReporter` contract and `--format` (§11).

Rules of thumb: **every number is structured data, prose is derived from it** (agents must never parse prose), and **an old reader can show a finding it doesn't understand** from its generic fields alone (Q22).

Spec 007 owns the output shapes. Spec 019 (policy) and Spec 050 (authorship) fill them: 019 returns `ResolvedFinding`s and a `PolicySummary` (§5), and doesn't define its own. That is why 007 doesn't depend on 019.

## 2. Conventions

As Spec 004 §2: camelCase names and enum values, absent instead of `null` or placeholders, paths repo-relative with `/`, spans 1-based with an exclusive end, ordinal string compare, invariant culture.

| Topic | Rule |
|---|---|
| Sensitive data | The result never holds a field marked `x-xping-sensitive` in another schema: no raw failure message or stack trace, no runner name. It is uploaded as a CI artifact and rendered into PR comments, so it leaves the machine. Rules build evidence from non-sensitive fields only (XP005 uses `signature.exceptionType` and `site`, not `failure.message`). |
| Paths | Repo-relative. A result file outside the repo root is written by file name only, so no runner path (`/home/runner/work/…`) is written. |
| Untrusted text | Text quoted from PR text or source is already a code span built by `FindingText` (Spec 004 §4.3). The writer doesn't escape beyond JSON; reporters escape for their own medium. |

## 3. Document

```
checkResult:  schemaVersion, producer, mode, outcome, exitCode, inputs, policy?, findings[], suppressed[], diagnostics[], timing?
producer:     name, version
inputs:       provider?, repository?, run?, pullRequest?, base?, head?, results[], history?
finding:      id, ruleId, slug, title, category, level, message, subject, locations[], evidence[], confidence, ceiling?, historyConfidence?, discriminator?
suppressed:   finding + suppression
diagnostic:   code, severity, message, file?, line?, column?
policy:       authorship, applied, signals[]
timing:       startedAt, durationMs, stages[]
```

Properties are written in the order listed in this section. `schemaVersion` is first.

### 3.1 Top level

| Property | Type | Meaning |
|---|---|---|
| `schemaVersion` | string `"1.0"` | `major.minor` (Q22). |
| `producer` | `{ name: "xping", version }` | `version` is the CLI's informational version (`0.4.0+abc1234`). |
| `mode` | `ci \| local` | `local` for `check --local` (Spec 039). The same schema for both. |
| `outcome` | `pass \| warn \| block \| error` | §6. |
| `exitCode` | integer | The process exit code that goes with this result (`0`, `1`, `2` or `70`, §7). Agents read it from the file when they only have the file. |
| `inputs` | object | §3.2. Always present; may be `{ "results": [] }` when `check` failed early. |
| `policy` | object | §5. Absent when `outcome` is `error` and policy wasn't resolved. |
| `findings` | array | Findings after policy, not suppressed, level `info`, `warn` or `block` (findings at `off` are dropped by Spec 019 and aren't written). Order: §8. |
| `suppressed` | array | Suppressed findings (§4.3). Kept, never silent (Spec 019). |
| `diagnostics` | array | §3.3. |
| `timing` | object | §3.4. The only field that differs between two runs over the same inputs. |

### 3.2 `inputs`

What `check` looked at. Specs 008 (provider context), 023 (results) and 026 (history read) fill it; this spec fixes the minimal shape and they may add fields additively.

| Property | Type | Meaning |
|---|---|---|
| `provider` | `gitHub \| gitLab \| azureDevOps` | Absent locally. Same values as session `run.provider` (Spec 001). |
| `repository` | string | As the provider names it (`owner/name`, `group/sub/project`). |
| `run` | `{ id, attempt? }` | CI run ID and run attempt. Absent locally. |
| `pullRequest` | `{ number, baseBranch?, headBranch? }` | PR or MR. Absent on a non-PR run and locally. |
| `base` | `{ sha, ref? }` | The diff base. Absent when no diff was made. |
| `head` | `{ sha, ref?, workingTree? }` | The checked-out commit. `workingTree: true` locally, when uncommitted changes were analyzed too (Spec 039). |
| `results[]` | `{ path, format, state, sessions?, executions? }` | One per result file. `format`: `junit \| trx \| xpingSession` (open set). `state`: `imported \| failed`; a failed file has a diagnostic. `sessions` and `executions` are counts. Order: by `path`, ordinal. |
| `history` | `{ state, ref?, runs? }` | `state`: `available \| missing \| unreadable`. `missing` means no history ref; `unreadable` has a diagnostic. `runs` is the number of default-branch runs the baselines cover. Absent when `check` didn't get as far as reading history. |

How sure history is about each finding is per finding (`historyConfidence`, §4), not here.

### 3.3 `diagnostics[]`

`Xping.Core.Diagnostics.Diagnostic` as is: `code` (`XPDnnn`), `severity` (`info \| warning \| error`), `message`, `file?`, `line?`, `column?`. Every diagnostic of the run is written, including those also printed to stderr. Diagnostics never block and can't be suppressed (Q19).

### 3.4 `timing`

`startedAt` (UTC, ISO 8601 with `Z`, millisecond precision), `durationMs` (integer), and `stages[] { name, durationMs }` in the order they ran. Stage names are an open set owned by Spec 038 (`startup`, `git`, `history`, `import`, `analysis`, `rules`, `policy`, `posting`). The result is written by the last reporter (§11), so stages after it (none today) are not in it. Absent only when the caller passes none (tests).

## 4. Finding

### 4.1 Generic fields

Enough to show a finding from a rule the reader doesn't know (Q22). All required.

| Property | From | Meaning |
|---|---|---|
| `id` | `Finding.Id` | `xf_…` (Spec 004 §5). |
| `ruleId` | `Finding.RuleId` | `XPnnn`. |
| `slug`, `title`, `category` | `RuleCatalog` descriptor | `title` lets a reader that doesn't know the rule head a section with it. |
| `level` | Spec 019 | `info \| warn \| block`. After policy and ceiling. |
| `message` | `Finding.Message` | One sentence (Spec 004 §4.3). |
| `locations[]` | `Finding.Locations` | May be empty. The first one is primary. |

### 4.2 Detail fields

| Property | Shape |
|---|---|
| `subject` | `{ kind: "test", key, origin, name, fingerprint?, caseId?, previousName? }` or `{ kind: "file", path }`. `DeclaringName` and `OnHead` are not written (Spec 004 §4.1). |
| location | `{ path, side, span?, headPath? }`, `span` = `{ line, column, endLine, endColumn }`. |
| `evidence[]` | `{ kind, source, data, text }`, in the order the rule gave. `data` keys in ordinal order (Spec 004 §4.4). |
| `confidence` | `high \| medium`. |
| `ceiling` | `info \| warn`, when the rule set one. Tells a reader why a finding sits below its policy level. |
| `historyConfidence` | `{ level: low \| medium \| high, runs }`. |
| `discriminator` | When the ID has one (Spec 004 §5), so the ID can be checked. |

**Numbers in `data`.** An integer `EvidenceValue` is written as a JSON integer (`8`). A double is always written with a fraction or exponent (`8.0`, `0.061`, `1.5E+300`), the shortest round-trip form with `.0` added when it has neither. The reader reads a number with `.`, `e` or `E` as a double and any other as an integer, so the type survives a round trip. Lists keep their element type the same way.

### 4.3 Suppressed findings

`suppressed[]` items are findings (§4.1, §4.2) with one more property, `suppression`. `level` is the level the finding would have had.

```
suppression:  source, rules[], reason, file, line, test?, path?, addedInChange?
```

| Property | Meaning |
|---|---|
| `source` | `inline \| config`. |
| `rules` | The rule IDs the suppression names, sorted. |
| `reason` | The reason. A suppression without one isn't applied (Spec 019 gives a diagnostic), so it's never here. |
| `file`, `line` | Where it is: the test file and the comment's line (inline), or `.xping.yml` and the entry's line (config, Spec 005 §6.2). |
| `test` / `path` | Config only: the entry's target, as written. |
| `addedInChange` | `true` when the suppression is new in this change: inline, the test's base version has no suppression naming the rule; config, the suppression key isn't on base (`AppliedSuppression.InBase`, Spec 005 §10). Absent when there is no base. Reporters show these prominently (Spec 019 risk: agents silencing Xping). |

## 5. Policy and the Spec 019 interface

```
policy:   authorship: agent | human | unknown,  applied: base | agent,  signals[] { kind, text }
```

- `authorship` is Spec 050's verdict; `applied` is which policy was used (`agent` only when authorship is `agent` and the config has an `agents` overlay, Q18).
- `signals` say why, for example kind `coAuthoredBy` with the text ``` `Co-authored-by: Claude` in 3 commits. ```. `kind` is an open set owned by Spec 050; `text` is one sentence built with `FindingText`, since it quotes commit text. Empty for `human` without signals.

C# types Spec 019 returns, defined here in `Xping.Core/Results`:

```csharp
public sealed record ResolvedFinding(Finding Finding, PolicyLevel Level, ReportedSuppression? Suppression);
public sealed record PolicySummary(Authorship Authorship, AppliedPolicy Applied, IReadOnlyList<PolicySignal> Signals);
```

`Level` is never `Off` (019 drops those). `Suppression` non-null means the finding goes to `suppressed[]`.

## 6. Outcome and exit code

| `outcome` | When | `exitCode` |
|---|---|---|
| `block` | Any finding in `findings[]` at `block`. | `1` |
| `warn` | Otherwise, any finding at `warn`. | `0` |
| `pass` | Otherwise: no findings, or only `info`. XP005 is locked at `info` (Q20), so failing tests alone are a `pass` here; the test step is their gate (Q30). | `0` |
| `error` | `check` couldn't finish: invalid input (exit 2) or an internal error (exit 70). §7. | `2` or `70` |

Suppressed findings never count. `CheckOutcomes.From(findings)` computes the outcome; `CheckOutcomes.ExitCode(outcome, errorCode)` maps it, using the constants in `ExitCodes`. No new exit codes.

## 7. When a result is written

| Exit | Result written | Contents |
|---|---|---|
| 0, 1 | yes | Full result. |
| 2 | yes | `outcome: error`, the diagnostics that caused it (at least one `error`), `inputs` as far as known, no `policy`, no findings. |
| 70 | yes, when the failure happens inside the `check` action | `outcome: error`, one `XPD016 InternalError` diagnostic with the scrubbed exception message (`Redaction.Scrub`), no stack trace. stderr gets the same line as today. |
| 64 | no | The command line didn't parse, so `--format` may itself be the error. stderr only. |
| 69, 130 | no | Not implemented (temporary) or cancelled. |

With `--format json`, stdout carries only the JSON (or nothing, with `--output`); diagnostics still go to stderr as text for the log. A failure to locate the repository (today a bare stderr line in `RepoConfig`) becomes diagnostic `XPD015 WorkspaceUnavailable`, so an error result always has a coded diagnostic.

## 8. Writer

`CheckResultJson.Write(CheckResult, Stream)` in `Xping.Reporters/Json`, hand-written on `Utf8JsonWriter`: fixed property order, no reflection.

- UTF-8 without BOM, indented with two spaces, `\n` line ends, a final `\n`. Same encoder as the session writer (`JavaScriptEncoder.UnsafeRelaxedJsonEscaping`), so names with `<` or `'` stay readable.
- Absent values are left out, never written as `null`. Empty arrays are written (`"findings": []`), so a reader can tell "none" from an older writer.
- **Order.** `findings` and `suppressed` by `FindingOrder` (Spec 004 §5.1), done by the builder (§12). `diagnostics` by code, then file (absent first), line, column, message, all ordinal, so config errors stay in line order. `results` by path.
- **Deterministic.** The same `CheckResult` gives the same bytes on every OS. Golden tests build the model in C# with fixed timing, so they need no normalization. End-to-end tests (Spec 038) compare with `CheckResultJson.WithoutTiming`.

## 9. Reader

`CheckResultReader.Read(Stream, CheckResultReadOptions?)` returns `(CheckResult? Result, IReadOnlyList<Diagnostic> Diagnostics)`. It is what `comment --from` uses (Spec 051), and it assumes the file is hostile: a fork author can upload anything.

It does **not** validate against the JSON Schema: the schema's `const` version and closed enums would refuse every later minor. It does a tolerant typed read with these limits:

| Check | On failure |
|---|---|
| Size ≤ `MaxBytes` (default 8 MiB), nesting ≤ 32, valid UTF-8 JSON, top level an object | `XPD013 CheckResultUnreadable`, no result. |
| `schemaVersion` matches `^[0-9]+\.[0-9]+$` with major `1` | `XPD013` naming both versions, no result. |
| Any minor of major 1 | Read. Unknown properties ignored at every level. |
| A finding without a string `id`, `ruleId` or `message`, or a non-array `locations` or `evidence` | That finding skipped, `XPD014 CheckResultPartSkipped`. |
| A location whose path isn't repo-relative (`FindingLocation` refuses it) | That location dropped, `XPD014`. |
| An evidence `data` value that is nested, `null` or a mixed list | That key dropped, `XPD014`. |
| A string over 1 000 UTF-16 code units | Cut with `…`, never inside a surrogate pair. Room for later growth; still bounds what a hostile file can make a reporter print. |

Unknown values of closed sets are read the cautious way:

| Field | Unknown value reads as |
|---|---|
| `outcome` | `warn`: never claims a pass or a block it can't explain. |
| finding `level` | `warn`. |
| `category`, `confidence`, evidence `source`, suppression `source`, `mode`, `authorship`, `applied` | absent (the C# property is nullable for this case only). |
| `subject.kind` | subject absent; reporters show the message. |
| location `side` | location dropped, `XPD014`. |
| `historyConfidence.level` | `historyConfidence` absent. |
| diagnostic `severity` | `warning`. |

Unknown evidence `kind`s and rule IDs are ordinary strings and need no rule. The reader never sanitizes text for a medium: reporters escape (Spec 004 §2), and Spec 051 adds mention and link neutralization.

## 10. Versioning and the compatibility test

Q22, as in the work breakdown: additions only within a major (optional fields, rule IDs, evidence kinds, enum values, diagnostics), the minor goes up; anything else is a new major in a new file, only with a CLI major. The CLI writes only the latest major.

**Compatibility test**, for **every** `schema/*.json`, not only this one. `SchemaCompatibilityTests` in `tests/Xping.Cli.IntegrationTests` (repo-wide, like `ModuleBoundaryTests`) compares each schema with a frozen copy in `tests/Xping.Cli.IntegrationTests/SchemaBaselines/<name>`. Every schema file must have a baseline.

It walks both trees in parallel through `properties`, `items`, `prefixItems`, `$defs`, `additionalProperties` (as a schema), and `allOf`/`anyOf`/`oneOf` (by index). A change is:

| Kind | Changes |
|---|---|
| **Neutral** | `description`, `title`, `examples`, `$comment`, `default`. |
| **Additive** | A new property not in `required`; a new `enum` value; a new `$defs` entry; a new `anyOf`/`oneOf` branch; a raised `maxLength`/`maxItems`/`maximum` or a lowered `min…`; `schemaVersion`'s `const` going from `1.N` to `1.M`, `M > N`. |
| **Breaking** | Anything else: a removed property, enum value or `$defs` entry; a property newly `required`; a changed `type`, `pattern`, `format` or `const`; `additionalProperties` tightened; a changed `$id`; a new `x-xping-sensitive` mark taken away. |

The test fails on any breaking change, and on an additive change without a minor bump. Neutral changes need nothing.

**Before the first release** nothing is released, so the baselines are refreshed by hand in the same PR as a schema change (copy the file). The test is still useful: the diff of the baseline shows up in review, and the bump check catches a forgotten minor once release discipline starts. At the first release tag (cut with Spec 056) the baselines are frozen, and from then on only a release updates them. `schema/README.md` says so. No spec owns the release checklist yet; the test carries `TODO(spec)` pointing at the missing freeze step.

## 11. Reporters and `--format`

```csharp
public interface IReporter
{
    string Name { get; }   // "text", "json", "sarif", "prComment", "jobSummary": for timing and diagnostics
    Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken);
}
```

- A reporter is built with its destination (stdout, `--output` file, provider client); the result is its only input.
- Expected failures (no token, fork PR, Q8) are returned as diagnostics, never thrown. An exception is a bug; Spec 038 catches it, adds a warning and keeps going. Exit code unchanged, except that failing to write the `--format` output (a bad `--output` path) is exit 2.
- **Order.** Side reporters (comment, summary) run first, the `--format` reporter last, so the JSON includes their diagnostics and the `posting` stage.
- **`--format`** is `text | json | sarif`, one value, default `text`. `ReportFormat` keeps only `Text`, `Json`, `Sarif`: the PR comment and CI summary are side outputs chosen by provider and capability (Specs 035, 036), not formats.
- `FakeReporter` in `tests/Shared` records every result it's given. CLI tests use it.

## 12. C# API

`Xping.Core/Results` (model; no IO):

```csharp
public sealed record CheckResult(
    string SchemaVersion, ProducerInfo Producer, CheckMode? Mode, CheckOutcome Outcome, int ExitCode,
    CheckInputs Inputs, PolicySummary? Policy,
    IReadOnlyList<ReportedFinding> Findings, IReadOnlyList<ReportedFinding> Suppressed,
    IReadOnlyList<Diagnostic> Diagnostics, CheckTiming? Timing);

public sealed record ReportedFinding(
    string Id, string RuleId, string Slug, string Title, RuleCategory? Category, PolicyLevel Level,
    string Message, ReportedSubject? Subject, IReadOnlyList<FindingLocation> Locations,
    IReadOnlyList<ReportedEvidence> Evidence, DetectionConfidence? Confidence, PolicyLevel? Ceiling,
    HistoryConfidence? HistoryConfidence, string? Discriminator, ReportedSuppression? Suppression);

public static class CheckResults
{
    public static CheckResult Build(CheckMode mode, CheckInputs inputs, PolicySummary policy,
        IReadOnlyList<ResolvedFinding> findings, IReadOnlyList<Diagnostic> diagnostics, CheckTiming? timing, ProducerInfo producer);
    public static CheckResult Error(int exitCode, CheckMode mode, CheckInputs inputs,
        IReadOnlyList<Diagnostic> diagnostics, CheckTiming? timing, ProducerInfo producer);
}
```

- A separate output model, not Spec 004's `Finding`: the reader must build one from an untrusted file, and `FindingId`'s constructor is internal on purpose. It reuses 004's value types (`FindingLocation`, `EvidenceValue`, `HistoryConfidence`, `PolicyLevel`, `RuleCategory`, `DetectionConfidence`, `EvidenceSource`, `LocationSide`, `SubjectOrigin`); `FindingLocation` validates paths in the reader for free.
- `Build` takes descriptors from `RuleCatalog` (an unknown rule ID is a bug: it throws), sorts (§8), and sets `Outcome` and `ExitCode` (§6). `Error` requires at least one `error` diagnostic and an exit code of 2 or 70.
- Nullable `Category`, `Confidence`, `Subject`, `Mode` happen only on read (§9); `Build` always sets them.
- `CheckResultSchema.Current = "1.0"`; a test keeps it equal to the schema's `const`, as `SessionSchema.Current`.

`Xping.Reporters`: `IReporter`, `ReportFormat`, `Json/CheckResultJson` (`Write`, `WithoutTiming`), `Json/CheckResultReader`, `Json/CheckResultReadOptions`.

## 13. Decisions

| Question (breakdown) | Decision |
|---|---|
| How much evidence to include | Both: `data` for agents, `text` for people, `text` derived from `data` (Spec 004 §4.4). Nothing is only in prose. |
| Same schema for `--local` and CI | Yes; `mode` tells them apart, provider fields are absent locally. |
| 007 ↔ 019 cycle | 007 owns the shapes (`ResolvedFinding`, `PolicySummary`, `ReportedSuppression`, outcome); 019 fills them. 007 depends on 004 and 005. |
| Result on failure | Always written for exit 2 and 70, with `outcome: error` (§7). |
| Reader validation | A tolerant typed read with limits (§9), not JSON Schema validation, so a later minor reads. |
| Rule metadata | `slug`, `title`, `category` on each finding; no separate rules table. Repetition is cheap; one place to look is simpler for agents. |
| Doubles | Always written with a fraction or exponent, so integer and double survive a round trip (§4.2). |
| Compatibility test | For every `schema/*.json`, with hand-refreshed baselines until the first release (§10). |

## 14. Tests

`Xping.Core.Tests/Results`:

- `OutcomeIsBlockWhenAnyFindingBlocks` / `OutcomeIsWarnWhenTheHighestLevelIsWarn` / `OnlyInfoFindingsPass` / `FailingTestsAloneArePass` (XP005 info) / `SuppressedFindingsNeverCount`
- `TheExitCodeFollowsTheOutcome` (every outcome; error with 2 and 70; error with 1 refused)
- `AnErrorResultNeedsAnErrorDiagnostic`
- `BuildTakesSlugTitleAndCategoryFromTheCatalog` / `BuildRefusesAnUnknownRuleId`
- `BuildSortsFindingsSuppressedAndDiagnostics`
- `SchemaVersionInCodeMatchesTheSchemaFile`

`Xping.Reporters.Tests/Json`:

- `EachGoldenIsWrittenByteForByte` (theory over §15's samples, built in C# in `CheckResultSamples`)
- `EveryGoldenMatchesTheSchema` / `WhatTheWriterWritesMatchesTheSchema` / `TheFutureFixturesAreNotSchemaValid`
- `ARoundTripIsLossless` (`full.json`: model → JSON → model equal)
- `DoublesKeepTheirTypeAcrossARoundTrip` (`8.0`, `0.061`, `1E-7`, a list of doubles) / `IntegersStayIntegers`
- `AbsentValuesAreNotWritten` / `EmptyArraysAreWritten` / `OutputIsTheSameOnEveryOs` (LF, no BOM, final newline)
- `WithoutTimingDropsOnlyTiming`
- `NoSensitiveFieldIsInTheSchema` (none of the session schema's `x-xping-sensitive` names appear as a property)
- Reader:
  - `AV1ReaderReadsALaterMinor` (`future-minor.json`: unknown rule XP099, unknown evidence kind, unknown properties; message, level and location shown)
  - `ANewerMajorIsRefused` / `AnOversizedFileIsRefused` / `DeepNestingIsRefused` / `ATruncatedFileIsRefused` (all XPD013, no result)
  - `UnknownEnumValuesReadCautiously` (one case per row of §9's second table)
  - `AFindingWithoutAnIdIsSkipped` / `AnAbsolutePathLocationIsDropped` / `NestedEvidenceDataIsDropped` (XPD014)
  - `LongStringsAreCut` (no split surrogate pair)

`Xping.Cli.IntegrationTests`:

- `SchemaCompatibilityTests`: `EverySchemaHasABaseline` / `TheSchemasMatchTheirBaselines` (passes on the repo), and the classifier on in-memory pairs: `ANewOptionalPropertyIsAdditive` / `ANewEnumValueIsAdditive` / `ARemovedPropertyIsBreaking` / `ANewlyRequiredPropertyIsBreaking` / `AChangedTypeIsBreaking` / `ADescriptionChangeIsNeutral` / `AnAdditionWithoutAMinorBumpFails` / `AChangedIdIsBreaking`.
- `ACheckWithAnInvalidConfigWritesAnErrorResult` (`--format json`: stdout is one JSON document, `outcome: error`, XPD009, exit 2; diagnostics on stderr too)
- `AnErrorResultGoesToTheOutputFile` (`--output`: stdout empty)
- `AnInternalErrorInCheckWritesAnErrorResult` (a test seam throws: XPD016, exit 70, scrubbed message)
- `AParseErrorWritesNoResult` (exit 64, stdout empty)
- `FormatAcceptsTextJsonAndSarifOnly`
- `DiagnosticsDocMatchesTheCodes` (existing test; covers XPD013–XPD016)

## 15. Samples (`samples/check-results/`)

Golden files, each written byte-for-byte by the writer. Evidence `kind`s and `data` keys in them are **illustrative**: each rule spec owns its kinds and changes these files when it fixes them.

| File | Content |
|---|---|
| `problem1-timeout.json` | Pre-spec §4 Problem 1: XP002 `warn` on `OrderService_ProcessesBatch_Under250ms`: `timeoutChange` (diff), `durationBaseline` (p99 236 ms, 412 runs), `runnerSpeed` (1.7× slower); `historyConfidence` high. Outcome `warn`, exit 0. |
| `problem2-hollowed.json` | Problem 2: an agent PR (`authorship: agent`, `applied: agent`, one `coAuthoredBy` signal). XP001 ×2 and XP004 at `block`, XP003 `warn` with `failureHistory` (0 failures in 380 runs). One XP001 suppressed inline, `addedInChange: true`. Outcome `block`, exit 1. No mutation score (Spec 068 isn't a rule). |
| `problem3-triage.json` | Problem 3, `mode: local`: two XP005 `info` findings, `triageVerdict` `rerun` (6.1 % on main, unrelated) and `investigate` (0 in 377 runs, covers a changed file), one without locations. Outcome `pass`, exit 0. |
| `error-config.json` | `outcome: error`, exit 2, two XPD009 diagnostics with line and column, no `policy`. |
| `full.json` | Every property and enum value at least once: a file subject, a base location with `headPath`, a `ceiling`, a `discriminator`, a config suppression with `path`, every evidence `source`, every `history.state` and `results[].state`. |
| `future-minor.json` | `schemaVersion: "1.7"`, unknown properties at every level, rule XP099, an unknown evidence kind and unknown enum values. Not schema-valid by design. |
| `future-major.json` | `schemaVersion: "2.0"`. |

`samples/README.md` gets these rows.

## 16. Code changes

| Where | Change |
|---|---|
| `schema/check-result.schema.json`, `schema/README.md` | New schema (JSON Schema 2020-12, `additionalProperties: false` on every object, a `description` on every property); README row, and the baseline rule of §10. |
| `Xping.Core/Results` | New: §12 model, `ResolvedFinding`, `PolicySummary`, `PolicySignal`, `Authorship`, `AppliedPolicy`, `ReportedSuppression`, `SuppressionSource`, `CheckInputs` and its parts, `CheckTiming`, `StageTiming`, `CheckOutcome`, `CheckOutcomes`, `CheckMode`, `ProducerInfo`, `CheckResults`, `CheckResultSchema`. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD013 `CheckResultUnreadable` (error), XPD014 `CheckResultPartSkipped` (warning), XPD015 `WorkspaceUnavailable` (error), XPD016 `InternalError` (error). |
| `Xping.Reporters` | `IReporter`; `ReportFormat` loses `PrComment` and `JobSummary`; new `Json/CheckResultJson`, `Json/CheckResultReader`, `Json/CheckResultReadOptions`. |
| `Xping.Cli/Commands/CheckCommand.cs`, `RepoConfig.cs` | `--format` bound to `ReportFormat`. On a config error, a workspace failure or an exception in the action, write the error result (§7) with `--format json`. The workspace failure becomes XPD015. The `NotImplemented` path is unchanged (exit 69, no result). |
| `tests/Shared` | `FakeReporter`. |
| `tests/Xping.Cli.IntegrationTests/SchemaBaselines/` | Copies of all four `schema/*.json`. |
| `samples/check-results/`, `samples/README.md` | §15. |

No new exit codes. No new package: `JsonSchema.Net` is already used in tests.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- The reporters themselves: text and JSON output of a full check (Spec 034), PR comment (035), CI summary (036), SARIF (037).
- Filling `inputs`, `policy` and real findings: Specs 008, 019, 023, 026, 038, 050.
- Size caps, mention and link neutralization for `comment --from` beyond the reader's limits (Spec 051).
- JSON output for other commands (`record`, `compact`, `history verify`, `fingerprint add`). Each command's spec decides; a shared envelope can come later, additively.
- Freezing schema baselines at the first release (no owning spec yet, §10).

## 17. Risks

- **Evidence kinds drift from the goldens.** Rule specs own them; the goldens are marked illustrative and each rule spec updates them.
- **A rule copies a sensitive field into evidence** (XP005 quoting a failure message). Nothing in the writer can detect it. Spec 032 must use signature fields only; its review checks it.
- **The hand-written writer and the schema drift.** `WhatTheWriterWritesMatchesTheSchema` over `full.json` catches a misspelled or missing property; `EveryGoldenMatchesTheSchema` catches the rest.
- **Hand-refreshed baselines before release** make the compatibility test weak until they are frozen at the first release. Accepted: nothing is released, and the baseline diff is visible in review.
- **The cautious `warn` for an unknown outcome or level** may under-state a newer CLI's `block` in a comment rendered by an older CLI. Acceptable: `comment --from` runs the same pinned CLI version as stage 1 in Spec 056's templates.

## 18. Implementation phases

Built on `feat/spec-007-check-result` off `main`, one branch per phase (`phase/spec-007-check-result/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow). Specs 004 and 005 are in `main`.

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Model, schema and writer | `1-writer` | §2–§6, §8, §12 model and builders, `schema/check-result.schema.json` and README row, §15 samples except `future-*`, `samples/README.md`. | `Xping.Core.Tests/Results`; writer, golden, schema and round-trip tests in `Xping.Reporters.Tests/Json`. | — |
| 2. Reader and compatibility | `2-reader` | §9 reader, `future-minor.json` and `future-major.json`, XPD013 and XPD014 with their doc rows, §10 compatibility test and baselines for all four schemas, `schema/README.md` baseline rule. | Reader tests; `SchemaCompatibilityTests`; `TheFutureFixturesAreNotSchemaValid`. | 1 |
| 3. Reporter contract and CLI | `3-cli` | §7, §11: `IReporter`, `ReportFormat` trimmed, `FakeReporter`, `--format` binding, error results from `check`, XPD015 and XPD016 with their doc rows. | `Xping.Cli.IntegrationTests` tests from §14 except `SchemaCompatibilityTests`. | 1 |
