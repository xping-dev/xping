---
spec: "007"
status: in-progress
depends_on: ["004", "005", "006"]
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

Spec 007 owns the output shapes. Spec 019 (policy) and Spec 050 (authorship) fill them: 019 returns `ResolvedFinding`s and a `PolicySummary` (§5), and doesn't define its own. That is why 007 doesn't depend on 019. Spec 007 also owns `RunEvent` (§3.2), which Spec 008 uses. Only its phase 2 depends on Spec 006: `history.schema.json`, `HistoryJson.CurrentVersion` and the secret patterns (§10, §12, §18).

## 2. Conventions

As Spec 004 §2: camelCase names and enum values, absent instead of `null` or placeholders, paths repo-relative with `/`, spans 1-based with an exclusive end, ordinal string compare, invariant culture.

| Topic | Rule |
|---|---|
| Sensitive data | The result never holds a field marked `x-xping-sensitive` in another schema: no raw failure message or stack trace, no runner name. It is uploaded as a CI artifact and rendered into PR comments, so it leaves the machine. Rules build evidence from non-sensitive fields only (XP005 uses `signature.exceptionType` and `site`, not `failure.message`). |
| Paths | No runner path (`/home/runner/work/…`) is written anywhere. Every path field (`results[].path`, `diagnostics[].file`, locations) is repo-relative; a file outside the repo root is written by file name only. XPD012's `<base-sha>:.xping.yml` form is kept. In diagnostic messages, the builder (§12) replaces the repo root with nothing (`/home/runner/work/r/r/src/A.cs` → `src/A.cs`) and the user's home directory with `~`, with either separator. Only a whole directory is replaced (`/work/r` in `/work/r2` is left alone), case-insensitively; a bare repo root not followed by a separator becomes `.`. |
| Untrusted text | Text quoted from PR text or source is already a code span built by `FindingText` (Spec 004 §4.3). The writer doesn't escape beyond JSON; reporters escape for their own medium. |

## 3. Document

```
checkResult:  schemaVersion, producer, mode, outcome, exitCode, inputs, policy?, findings[], suppressed[], diagnostics[], timing?
producer:     name, version
inputs:       provider?, repository?, event?, run?, pullRequest?, base?, head?, changes?, results[], history?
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
| `producer` | `{ name: "xping", version }` | Once Spec 075 is built, `name` may also be `xping-pro` (the paid build, Spec 075 §9.4), added with a minor bump. `version` is the CLI's informational version (`0.4.0+abc1234`). |
| `mode` | `ci \| local \| batch` | `local` for `check --local` (Spec 039), `batch` for the hidden `analyze` command (Spec 027). The same schema for all three. |
| `outcome` | `pass \| warn \| block \| error` | §6. |
| `exitCode` | integer | The process exit code that goes with this result (`0`, `1`, `2` or `70`, §7). Agents read it from the file when they only have the file. For `mode: batch` it is the code `check` would exit for this result; a manifest run writes many results from one process with its own code (Spec 027 §8). |
| `inputs` | object | §3.2. Always present; may be `{ "results": [] }` when `check` failed early. |
| `policy` | object | §5. Absent when `outcome` is `error` and policy wasn't resolved. |
| `findings` | array | Findings after policy, not suppressed, level `info`, `warn` or `block` (findings at `off` are dropped by Spec 019 and aren't written). Order: §8. |
| `suppressed` | array | Suppressed findings (§4.3). Kept, never silent (Spec 019). |
| `diagnostics` | array | §3.3. |
| `timing` | object | §3.4. With `producer.version`, the only field that differs between two runs over the same inputs. `inputs.base.fetchedAt` (Spec 039 §7.3) is part of the inputs: a fetch that brings nothing new can still change it. |

### 3.2 `inputs`

What `check` looked at. Specs 008 (provider context), 023 (results) and 026 (history read) fill it; this spec fixes the minimal shape and they may add fields additively.

| Property | Type | Meaning |
|---|---|---|
| `provider` | `gitHub \| gitLab \| azureDevOps` | Absent locally. Same values as session `run.provider` (Spec 001). |
| `repository` | string | As the provider names it (`owner/name`, `group/sub/project`). |
| `event` | `pullRequest \| mergeQueue \| push \| scheduled \| manual \| workflowRun \| other` | The kind of CI run. Absent locally. C# `RunEvent` in `Xping.Core/Runs`, owned here: `CheckInputs` (Core) and the reader (`Xping.Reporters`) can't reference `Xping.Providers.Abstractions`. Spec 008 §3.2 maps provider events onto it and uses the same type in `ProviderContext`. |
| `run` | `{ id, attempt? }` | CI run ID and run attempt. Absent locally. |
| `pullRequest` | `{ number, baseBranch?, headBranch? }` | PR or MR. Absent on a non-PR run and locally. |
| `base` | `{ sha, ref?, fetchedAt? }` | The diff base. Absent when no diff was made. `fetchedAt` (UTC, ISO 8601 with `Z`, second precision): locally, when the remote-tracking base ref was last fetched, as far as git records it (Spec 039 §7.1); absent otherwise. |
| `head` | `{ sha, ref?, workingTree? }` | The checked-out commit. `workingTree: true` locally, when uncommitted changes were analyzed too (Spec 039 §4.3); absent otherwise. |
| `changes` | `{ files, testFiles }` | Counts from the change set (Spec 011): changed files, and those with role `Test`. Absent when no diff was made. Spec 065 measures PR sizes from it (Q24, Spec 027 §6.1). |
| `results[]` | `{ path, format, state, sessions?, executions? }` | One per result file. `format`: `junit \| trx \| xpingSession` (open set). `state`: `imported \| failed`; a failed file has a diagnostic. `sessions` and `executions` are counts. Order: by `path`, ordinal. |
| `history` | `{ state, ref?, runs? }` | `state`: `available \| missing \| unreadable`. `missing` means no history ref; `unreadable` has a diagnostic. `runs` is the number of default-branch runs the baselines cover. Absent when `check` didn't get as far as reading history. |

How sure history is about each finding is per finding (`historyConfidence`, §4), not here.

### 3.3 `diagnostics[]`

`Xping.Core.Diagnostics.Diagnostic` as is: `code` (`XPDnnn`), `severity` (`info \| warning \| error`), `message`, `file?`, `line?`, `column?`. Every diagnostic of the run is written, including those also printed to stderr. Diagnostics never block and can't be suppressed (Q19).

### 3.4 `timing`

`startedAt` (UTC, ISO 8601 with `Z`, millisecond precision), `durationMs` (integer), and `stages[] { name, durationMs }`, each stage once with its total time, in the order Spec 038 §7.1 fixes. Stage names are an open set owned by Spec 038 (`startup`, `provider`, `git`, `analysis`, `import`, `history`, `rules`, `policy`, `posting`). The result is written by the last reporter (§11), so stages after it (none today) are not in it. Absent only when the caller passes none (tests).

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
| `subject` | `{ kind: "test", key, origin, name, fingerprint?, caseId?, previousName? }` or `{ kind: "file", path }`. `DeclaringName`, `OnHead` and `Version` are not written (Spec 004 §4.1). |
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
| `rules` | The catalog rule IDs the suppression names, distinct and sorted. |
| `reason` | The reason, one line, at most 500 code units (Spec 019 §6.6). A suppression without one isn't applied (Spec 019 gives a diagnostic), so it's never here. |
| `file`, `line` | Where it is: the test file and the comment's line (inline), or `.xping.yml` and the entry's line (config, Spec 005 §6.2). |
| `test` / `path` | Config only: the entry's target, as written. |
| `addedInChange` | `true` when the suppression is new in this change: inline, not every paired base version of the test has a suppression with a reason naming the rule (Spec 019 §6.4: an added test has none, a merge needs all); config, the suppression key isn't on base (`AppliedSuppression.InBase`, Spec 005 §10). Absent when there is no base. Reporters show these prominently (Spec 019 risk: agents silencing Xping). |

## 5. Policy and the Spec 019 interface

```
policy:   authorship: agent | human | unknown,  applied: base | agent,  signals[] { kind, text }
```

- `authorship` is Spec 050's verdict; `applied` is which policy was used (`agent` only when authorship is `agent` and the config has an `agents` overlay, Q18).
- `signals` say why, for example kind `coAuthoredBy` with the text ``` `Co-authored-by: Claude` in 3 commits. ```. `kind` is an open set owned by Spec 050; `text` is one sentence built with `FindingText` from catalog values only (Spec 050 §5.3). Empty for `human` without signals.

C# types Spec 019 returns, defined here in `Xping.Core/Results`:

```csharp
public sealed record ResolvedFinding(Finding Finding, PolicyLevel Level, ReportedSuppression? Suppression);
public sealed record PolicySummary(Authorship? Authorship, AppliedPolicy? Applied, IReadOnlyList<PolicySignal> Signals);
```

`Authorship` and `Applied` are null only when read from a file with an unknown value (§9).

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
| 70 | yes, when the failure happens inside the `check` action | `outcome: error`, one `XPD018 InternalError` diagnostic with the exception type and message, scrubbed for secrets and paths by the builder (§12), no stack trace. stderr gets the same line as today. If reporting it fails too, that failure is dropped: stderr and `--verbose` describe the original exception. |
| 64 | no | The command line didn't parse, so `--format` may itself be the error. stderr only. |
| 69, 130 | no | Not implemented (temporary) or cancelled. |

"Written" means handed to the `--format` reporter, whatever the format:

- `json`: the error result, to stdout or `--output`. Built in this spec.
- `text`: the diagnostics, as today (stderr). Spec 034 adds any stdout text.
- `sarif`: Spec 037 writes a log with `invocations[0].executionSuccessful: false`, the diagnostics as `toolExecutionNotifications`, and no `results` (SARIF's "unknown", so an upload can't close alerts; Spec 037 §8). Until then, `sarif` behaves as `text`.

With `--format json`, stdout carries only the JSON (or nothing, with `--output`); diagnostics still go to stderr as text for the log. A failure to locate the repository (today a bare stderr line in `RepoConfig`) becomes diagnostic `XPD017 WorkspaceUnavailable`, so an error result always has a coded diagnostic.

## 8. Writer

`CheckResultJson.Write(CheckResult, Stream)` in `Xping.Reporters/Json`, hand-written on `Utf8JsonWriter`: fixed property order, no reflection.

- UTF-8 without BOM, indented with two spaces, `\n` line ends, a final `\n`. Same encoder as the session writer (`JavaScriptEncoder.UnsafeRelaxedJsonEscaping`), so names with `<` or `'` stay readable.
- Absent values are left out, never written as `null`. Empty arrays are written (`"findings": []`), so a reader can tell "none" from an older writer.
- **Order.** `findings` and `suppressed` by `FindingOrder` (Spec 004 §5.1), done by the builder (§12). `diagnostics` by code, then file (absent first), line, column, message, all ordinal, so config errors stay in line order. `results` by path.
- **Deterministic.** The same `CheckResult` gives the same bytes on every OS. The CLI keeps them on stdout too: when stdout is redirected it writes UTF-8 without BOM to the raw stream, whatever the console's code page (`Program.StandardOutput`); a terminal keeps `Console.Out`, whose encoding is the one the console displays. Golden tests build the model in C# with fixed timing, so they need no normalization. End-to-end tests (Spec 038) compare with `CheckResultJson.ForComparison`, which drops `timing` and sets `producer.version` to `"0.0.0"`, so a golden survives a new commit.
- **Log commands.** Inside a string, every `#` in a run of two or more is written as `\u0023`, so `##vso[` and `##[` never appear in the bytes an Azure DevOps agent scans (Spec 036 §8). The value reads back the same. `Utf8JsonWriter`'s encoder decides per character, so a string holding `##` is escaped by the writer's own helper and written with `WriteRawValue`; every other string goes through the encoder as before, and a lone `#` (`#412`) stays as it is.

## 9. Reader

`CheckResultReader.Read(Stream, CheckResultReadOptions?)` returns `(CheckResult? Result, IReadOnlyList<Diagnostic> Diagnostics)`. It is what `comment --from` uses (Spec 051), and it assumes the file is hostile: a fork author can upload anything.

It does **not** validate against the JSON Schema: the schema's `const` version and closed enums would refuse every later minor. It does a tolerant typed read with these limits:

| Check | On failure |
|---|---|
| Size ≤ `MaxBytes` (default 8 MiB), nesting ≤ 32, valid UTF-8 JSON, top level an object | `XPD015 CheckResultUnreadable`, no result. |
| `schemaVersion` matches `^[0-9]+\.[0-9]+$` with major `1` | `XPD015` naming both versions, no result. |
| Any minor of major 1 | Read. Unknown properties ignored at every level. |
| A finding without a string `id`, `ruleId` or `message`, or a non-array `locations` or `evidence` | That finding skipped, `XPD016 CheckResultPartSkipped`. |
| A finding without a string `slug` or `title` | Reads as the `ruleId`. No diagnostic: a reporter can still head the finding. |
| A finding without a string `level` | Reads as `warn` (as an unknown level, below). |
| A finding at `off` (never written: Spec 019 drops those) | That finding skipped, `XPD016`. A level policy turned off is never shown. |
| `outcome` and `exitCode` | Not trusted. Unless `outcome` is `error`, the reader recomputes the outcome from the findings it read (`CheckOutcomes.From`, §6), whatever the file says, known or unknown value. `exitCode` is then the one §6 gives (`error` keeps 70 when the file says 70, else 2). No diagnostic. A hostile file can't claim `pass` next to a `block` finding. |
| A location whose `path` isn't repo-relative (`FindingLocation` refuses it) | That location dropped, `XPD016`. |
| A `span` that isn't 1-based or ends before it starts | The span dropped, the location kept, `XPD016`. |
| A `headPath` that isn't repo-relative, or on a `head` location | The `headPath` dropped, `XPD016`. |
| A file `subject` whose `path` isn't repo-relative | Subject absent, `XPD016`. |
| `historyConfidence.runs` not a non-negative integer | `historyConfidence` absent, `XPD016`. |
| A `ceiling` other than `info` or `warn` | `ceiling` absent. |
| An evidence `data` value that is nested, `null` or a mixed list | That key dropped, `XPD016`. |
| A string over 1 000 UTF-16 code units | Cut with `…`, never inside a surrogate pair. Room for later growth; still bounds what a hostile file can make a reporter print. |
| A string with an escaped lone surrogate (`"\ud800"`) | Not a string: read as if absent. An evidence `data` key with one: that key dropped, `XPD016`. Any other key with one: ignored, as an unknown property. |
| An entry of `suppressed[]` without a usable `suppression` (string `reason` and `file`, integer `line`, an array of strings `rules`) | That finding skipped, `XPD016`. A `suppression` on an entry of `findings[]` is ignored: a hostile file can't hide a `block` finding from the outcome with it. |
| `producer` without a string `name` and `version` | Reads as `unknown` / `unknown`; `XPD016` when `producer` is there. |
| Any other part of the wrong shape: an object or array that isn't one, an optional value of the wrong type, an `inputs`, `policy`, `diagnostics` or `timing` part without what the schema requires (a `run` without `id`, a `diagnostic` without `code`, a `timing` without a UTC `startedAt`) | That part absent (an array item: skipped), `XPD016`. |

Unknown values of closed sets are read the cautious way:

| Field | Unknown value reads as |
|---|---|
| `outcome` | Recomputed from the findings (first table). |
| finding `level` | `warn`. |
| `category`, `confidence`, evidence `source`, suppression `source`, `mode`, `authorship`, `applied`, `inputs.provider`, `inputs.event`, `inputs.results[].state`, `inputs.history.state` | absent (the C# property is nullable for this case only). |
| `subject.kind`, test subject `origin` | subject absent; reporters show the message. |
| location `side` | location dropped, `XPD016`. |
| `historyConfidence.level` | `historyConfidence` absent. |
| diagnostic `severity` | `warning`. |

The reader checks every value before it calls a Core constructor (`FindingLocation`, `Span`, `FileSubject`, `HistoryConfidence`, `EvidenceValue`, `Evidence`), so no constructor exception escapes: whatever the input, `Read` returns a result or XPD015. Unknown evidence `kind`s and rule IDs are ordinary strings and need no rule. The reader never sanitizes text for a medium: reporters escape (Spec 004 §2), and the PR comment neutralizes mentions and links for every comment, relayed or not (Spec 035 §7).

## 10. Versioning and the compatibility test

Q22, as in the work breakdown: additions only within a major (optional fields, rule IDs, evidence kinds, enum values, diagnostics), the minor goes up; anything else is a new major in a new file, only with a CLI major. The CLI writes only the latest major.

**Compatibility test**, for **every** `schema/*.json`, not only this one. `SchemaCompatibilityTests` in `tests/Xping.Cli.IntegrationTests` (repo-wide, like `ModuleBoundaryTests`) compares each schema with a frozen copy in `tests/Xping.Cli.IntegrationTests/SchemaBaselines/<name>`. Every schema file must have a baseline.

It walks both trees in parallel through `properties`, `items`, `prefixItems`, `$defs`, `additionalProperties` (as a schema), and `allOf`/`anyOf`/`oneOf` (by index). A change is:

| Kind | Changes |
|---|---|
| **Neutral** | `description`, `title`, `examples`, `$comment`, `default`. |
| **Additive** | A new property not in `required`; a new `enum` value; a new `$defs` entry; a new `anyOf`/`oneOf` branch; a raised (or removed) `maxLength`/`maxItems`/`maximum` or a lowered (or removed) `min…`; a new `x-xping-sensitive` mark. |
| **Breaking** | Anything else: a removed property, enum value or `$defs` entry; a property newly `required`; a changed `type`, `pattern`, `format` or `const`; `additionalProperties` tightened; a changed `$id`; an `x-xping-sensitive` mark taken away. A subschema the walk doesn't enter (`if`/`then`/`else`, `not`, `propertyNames`) breaks on any change but a neutral one, since an addition there can tighten. |

**Where the version lives.** The schemas don't keep it in one place: session and check result pin `schemaVersion` with a string `const`, config and history (Spec 006) use a `major.minor` `pattern`. So every schema gets a top-level `"x-xping-version": "major.minor"` (`1.0` for all four now), and the test reads the version from there. A bump is that value going from `1.N` to `1.M`, `M > N`. Changing it, and a `schemaVersion` `const` that follows it (session, check result), is not itself a breaking `const` change. `TheSchemaVersionsMatchTheCode` checks `x-xping-version` against `SessionSchema.Current`, `CheckResultSchema.Current`, `XpingConfig.CurrentSchemaVersion` and `HistoryJson.CurrentVersion` (Spec 006).

**What the schemas are for.** The session, history and check-result schemas describe exactly what their version writes: closed enums and a version `const` (session, check result) or `pattern` (history); session and check result close every object with `additionalProperties: false`, history leaves them open because its reader validates every file against it (Spec 006 §4). They check writers and goldens, not readers: a file of a later minor can fail the schema of an earlier one. The config schema describes what a user may write for its version; the loader still reads a later minor with a warning (Spec 005). Tools that validate a file use the schema of the version the file declares; readers follow the tolerant rules of their spec (§9 here). `schema/README.md` says so.

The test fails on any breaking change, and on an additive change without a minor bump. Neutral changes need nothing.

**Before the first release** nothing is released, so the baselines are refreshed by hand in the same PR as a schema change (copy the file). The test is still useful: the diff of the baseline shows up in review, and the bump check catches a forgotten minor once release discipline starts. At the first release tag (migration plan Phase 4; Spec 056's smoke test waits for it) the baselines are frozen, and from then on only a release updates them. `schema/README.md` says so. No spec owns the release checklist yet; the test carries `TODO(spec)` pointing at the missing freeze step.

## 11. Reporters and `--format`

```csharp
public interface IReporter
{
    string Name { get; }   // "text", "json", "sarif", "prComment", "jobSummary": for timing and diagnostics
    Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken);
}
```

- A reporter is built with its destination (stdout, `--output` file, provider client); the result is its only input.
- Expected failures (no token, fork PR, Q8) are returned as diagnostics, never thrown. An exception is a bug; Spec 038 catches it, adds a warning (XPD050 for the comment, XPD051 for the summary, Spec 038 §6.2) and keeps going. Exit code unchanged, except that failing to write the `--format` output (a bad `--output` path) is exit 2: `XPD046 OutputUnwritable` (Spec 027 §11's generic code, added by this spec's phase 3), on stderr only since the result wasn't written. An error result keeps its own code (2 or 70).
- `JsonReporter` (`Xping.Reporters/Json`) is the `json` reporter: `ToWriter(stdout)` or `ToFile(path)`. It serializes before it touches the destination, so a writer exception leaves no partial file. The CLI builds reporters through an `IReporterFactory` seam; `text` and, until Spec 037, `sarif` are a reporter that writes nothing yet (the diagnostics are already on stderr; Spec 034 adds stdout text).
- **Order.** Side reporters (comment, summary) run first, the `--format` reporter last, so the JSON includes their diagnostics and the `posting` stage. Spec 036's job-log section comes after it: it isn't a reporter and adds no diagnostic (Spec 036 §7).
- **`--format`** is `text | json | sarif`, one value, default `text`. `ReportFormat` keeps only `Text`, `Json`, `Sarif`: the PR comment and CI summary are side outputs chosen by provider and capability (Specs 035, 036), not formats.
- `FakeReporter` in `tests/Xping.Cli.IntegrationTests` records every result it's given. CLI tests use it. Not in `tests/Shared`: `Directory.Build.targets` compiles that folder into every test project, and most don't reference `Xping.Reporters`.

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
        IReadOnlyList<ResolvedFinding> findings, IReadOnlyList<Diagnostic> diagnostics, CheckTiming? timing, ProducerInfo producer, MessageScrubber scrubber);
    public static CheckResult Error(int exitCode, CheckMode mode, CheckInputs inputs,
        IReadOnlyList<Diagnostic> diagnostics, CheckTiming? timing, ProducerInfo producer, MessageScrubber scrubber);
}
```

- A separate output model, not Spec 004's `Finding`: the reader must build one from an untrusted file, and `FindingId`'s constructor is internal on purpose. It reuses 004's value types (`FindingLocation`, `EvidenceValue`, `HistoryConfidence`, `PolicyLevel`, `RuleCategory`, `DetectionConfidence`, `EvidenceSource`, `LocationSide`, `SubjectOrigin`); `FindingLocation` validates paths in the reader for free.
- `Build` takes descriptors from `RuleCatalog` (an unknown rule ID is a bug: it throws), sorts (§8), and sets `Outcome` and `ExitCode` (§6). `Error` requires at least one `error` diagnostic and an exit code of 2 or 70.
- `MessageScrubber(string? repoRoot, string? homeDirectory, SecretScrubber secrets)` applies `secrets` and then §2's path rule to diagnostic messages, and the path rule to `diagnostics[].file` and `results[].path`. Pure: the CLI passes in the two directories and a snapshot of the known secrets. Both builders run every diagnostic through it, so no caller can skip it, and the same inputs give the same bytes (§8) whatever else the process registered.
- `SecretScrubber` in `Xping.Core/Diagnostics`: immutable, built from a set of known secret values, `Scrub(string)` replaces them and the built-in patterns with `<secret>`. It holds the one pattern list in the repo. Phase 1 moves today's `Redaction` patterns into it; `Redaction` stays in `Xping.Cli/Hosting` as the process-wide registry (`AddSecret`), delegates matching to `SecretScrubber`, and gives the builders a snapshot (`Redaction.Snapshot()`). Its placeholder changes from `[redacted]` to `<secret>`, Spec 006's. Phase 2, after Spec 006 is in `main`, moves 006's `SecretRedaction` patterns (§5.3) into `SecretScrubber` and deletes `SecretRedaction`; `FailureExcerpt` uses `SecretScrubber` with no known secrets, so history excerpts now also get the merged rows (HTTP header, OAuth form field, JSON member, strict JWT; Spec 006 §5.3 lists them). The long base64-like run row (`[A-Za-z0-9+/_-]{40,}`) applies to failure excerpts only (`SecretScrubber.FailureExcerpts`): in a diagnostic or on stderr it would replace a runner path or a 40-hex commit SHA with `<secret>` before the path rule could strip it, so `SecretScrubber.PatternsOnly`, `Redaction` and `MessageScrubber` leave it out. Phase 2 updates Spec 006's code-changes row in the same PR.
- Nullable `Category`, `Confidence`, `Subject`, `Mode`, `ReportedEvidence.Source`, `ReportedSuppression.Source`, `PolicySummary.Authorship` and `Applied`, `ResultFileInput.State` and `HistoryInput.State` happen only on read (§9); `Build` always sets them, and the writer leaves a null one out.
- `RepoPaths` (`Xping.Core/Findings`) is public, so the reader checks a path with the same rule before it calls `FindingLocation` or `ReportedFileSubject`.
- `ReportedSubject` is `ReportedTestSubject(Key, Origin, Name, Fingerprint?, CaseId?, PreviousName?)` or `ReportedFileSubject(Path)` (path checked like `FileSubject`). `ReportedEvidence(Kind, Source?, Data, Text)` keeps `Data` in ordinal key order. The records compare their lists element by element, so a round trip can be checked with `Equals`.
- `DiagnosticOrder.Comparer` is §8's diagnostic order. `Build` and `Error` sort diagnostics with it and result files by path; the writer applies both orders again, so a hand-built result writes the same bytes.
- `CheckOutcomes.ExitCode(outcome, errorCode = null)` takes `errorCode` only for `error`, and only 2 or 70.
- `CheckResultSchema.Current = "1.0"`; a test keeps it equal to the schema's `const`, as `SessionSchema.Current`.

`Xping.Reporters`: `IReporter`, `ReportFormat`, `Json/CheckResultJson` (`Write`, `ForComparison`), `Json/JsonReporter`, `Json/CheckResultReader`, `Json/CheckResultReadOptions`.

## 13. Decisions

| Question (breakdown) | Decision |
|---|---|
| How much evidence to include | Both: `data` for agents, `text` for people, `text` derived from `data` (Spec 004 §4.4). Nothing is only in prose. |
| Same schema for `--local` and CI | Yes; `mode` tells them apart, provider fields are absent locally. Batch mode (Spec 027) uses it too, with `mode: batch`. |
| Where `RunEvent` lives | `Xping.Core/Runs`, owned here: Core and Reporters can't reference `Xping.Providers.Abstractions`; Spec 008 uses it from Core. |
| Secret scrubbing | In the builders, through `MessageScrubber` with an explicit secret snapshot: no caller can skip it, and no global state leaks into the bytes. One pattern list (`SecretScrubber`) for check results, stderr and history excerpts (§12). |
| 007 ↔ 019 cycle | 007 owns the shapes (`ResolvedFinding`, `PolicySummary`, `ReportedSuppression`, outcome); 019 fills them. 007 depends on 004, 005 and 006 (history schema only). |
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
- `DiagnosticPathsAreRepoRelative` (an absolute `.xping.yml` path becomes `.xping.yml`; a file outside the root becomes its name; `<sha>:.xping.yml` is kept) / `RunnerPathsAreRemovedFromMessages` (repo root and home directory, `/` and `\`) / `SecretsAreRemovedFromMessages` (a known secret and a bearer token in an error diagnostic, through both builders) / `OnlyTheGivenSecretsAreScrubbed` (a secret not in the snapshot stays)
- `SchemaVersionInCodeMatchesTheSchemaFile`

`Xping.Reporters.Tests/Json`:

- `EachGoldenIsWrittenByteForByte` (theory over §15's samples except `future-*`, built in C# in `CheckResultSamples`) / `EveryEnumValueIsInAGolden` / `EveryRunEventIsWrittenCamelCase` (phase 1, each `inputs.event` value) / `EveryRunEventRoundTrips` (phase 2, each value model → JSON → model)
- `EveryGoldenMatchesTheSchema` / `WhatTheWriterWritesMatchesTheSchema` / `TheFutureFixturesAreNotSchemaValid`
- `ARoundTripIsLossless` (phase 2, `full.json`: model → JSON → model equal)
- `DoublesAreWrittenWithAFractionOrExponent` / `AListOfDoublesKeepsTheFractions` (phase 1: `8.0`, `0.061`, `1E-07`) / `DoublesKeepTheirTypeAcrossARoundTrip` (phase 2, the same values read back) / `IntegersStayIntegers`
- `AbsentValuesAreNotWritten` / `EmptyArraysAreWritten` / `OutputIsTheSameOnEveryOs` (LF, no BOM, final newline) / `RunsOfHashesAreEscaped` / `ALoneHashIsKept`
- `ForComparisonDropsOnlyTimingAndVersion`
- `NoSensitiveDataIsInTheSchema`: the check-result schema has no `failure`, `stackTrace` or `runner` property at any depth, and no property marked `x-xping-sensitive`. Compared by the parent object's name, not the bare property name, since `message` and `name` are legitimate here (a finding's message is not `failure.message`).
- Reader:
  - `AV1ReaderReadsALaterMinor` (`future-minor.json`: unknown rule XP099, unknown evidence kind, unknown properties; message, level and location shown)
  - `ANewerMajorIsRefused` / `AnOversizedFileIsRefused` / `DeepNestingIsRefused` / `ATruncatedFileIsRefused` (all XPD015, no result)
  - `UnknownEnumValuesReadCautiously` (one case per row of §9's second table)
  - `AFindingWithoutAnIdIsSkipped` / `AnAbsolutePathLocationIsDropped` / `NestedEvidenceDataIsDropped` (XPD016)
  - `LongStringsAreCut` (no split surrogate pair)
  - `AMissingSlugOrTitleReadsAsTheRuleId` / `AMissingLevelReadsAsWarn` / `AnOffFindingIsSkipped` / `TheOutcomeIsRecomputedFromTheFindings` (`pass` with a `block` finding reads as `block`, exit 1; an unknown outcome likewise; `error` with 70 kept)
  - `HostileValuesAreDroppedNotThrown` (one case per row of §9's first table from `slug` down: bad span, head-side `headPath`, absolute file subject, `runs: -1`, `ceiling: block`)
  - `NoInputMakesTheReaderThrow` (every golden truncated at each of 64 evenly spaced byte offsets, and with each scalar replaced by `null`, `-1`, `""` and `{}`: always a result or XPD015)

`Xping.Cli.IntegrationTests`:

- `SchemaCompatibilityTests`: `EverySchemaHasABaseline` / `EverySchemaHasAVersion` / `TheSchemaVersionsMatchTheCode` / `TheSchemasMatchTheirBaselines` (passes on the repo), and the classifier on in-memory pairs: `ANewOptionalPropertyIsAdditive` / `ANewEnumValueIsAdditive` / `ARemovedPropertyIsBreaking` / `ANewlyRequiredPropertyIsBreaking` / `AChangedTypeIsBreaking` / `ADescriptionChangeIsNeutral` / `AnAdditionWithoutAMinorBumpFails` / `AChangedIdIsBreaking`.
- `ACheckWithAnInvalidConfigWritesAnErrorResult` (`--format json`: stdout is one JSON document, `outcome: error`, XPD009, exit 2; diagnostics on stderr too)
- `AnErrorResultGoesToTheOutputFile` (`--output`: stdout empty)
- `AnInternalErrorInCheckWritesAnErrorResult` (a test seam throws with a message holding a token and the repo's absolute path: XPD018, exit 70, neither in the JSON)
- `AnErrorResultHoldsNoAbsolutePath` (invalid config in a temp repo: no occurrence of the temp directory in stdout)
- `AParseErrorWritesNoResult` (exit 64, stdout empty)
- `FormatAcceptsTextJsonAndSarifOnly`
- XPD015–XPD018 rows in `docs/reference/diagnostics.md`, kept in sync by the existing `DiagnosticCodesMatchTheReferencePage` (`tests/Xping.Core.Tests/DiagnosticCodesTests.cs`).

## 15. Samples (`samples/check-results/`)

Golden files, each written byte-for-byte by the writer, except the two `future-*` files: those are hand-written reader fixtures (the writer can't produce XP099 or version 1.7), so `EachGoldenIsWrittenByteForByte`, `EveryGoldenMatchesTheSchema` and `EveryEnumValueIsInAGolden` skip them. Evidence `kind`s and `data` keys in them are **illustrative**: each rule spec owns its kinds and changes these files when it fixes them.

| File | Content |
|---|---|
| `problem1-timeout.json` | Pre-spec §4 Problem 1: XP002 `warn` on `OrderService_ProcessesBatch_Under250ms`: `timeoutChange` (diff), `durationBaseline` (p99 236 ms, 412 runs; data keys and text from Spec 025 §8), `runnerSpeed` (1.7× slower), `timeoutVerdict` `rerun` (Spec 029 §9.2); `historyConfidence` `{ high, 100 }` (the passing window samples behind the p99, Spec 025 §7). Outcome `warn`, exit 0. |
| `problem2-hollowed.json` | Problem 2: an agent PR (`authorship: agent`, `applied: agent`, one `coAuthoredBy` signal). XP001 ×2 and XP004 at `block` (XP004 with `mockReplacedReal` and `mockReturnAsserted`, Spec 031 §10.1), XP003 `warn` with `testSkipped`, `flakinessClaim` (the skip reason), `failureHistory` (0 failures in 380 runs) and `flakinessVerdict` `notFlaky`, `historyConfidence { high, 380 }` (Spec 030 §12.2). One XP001 suppressed inline, `addedInChange: true`. Outcome `block`, exit 1. No XP011: mutation evidence (Spec 068) is optional and needs Stryker reports this sample doesn't have. |
| `problem3-triage.json` | Problem 3, `mode: local` (Spec 032 §13.2): two XP005 `info` findings, `triageVerdict` `rerun` (reason `flakyOnMain`: 6.1 % on main, `linked: false`) and `investigate` (reason `neverFailsOnMain`: 0 in 377 runs, `changeLink` `namesChangedFile`), one without locations. Both cite `failureHistory` from a CI environment (`ownEnvironment: false`). `base.fetchedAt` and `head.workingTree: true` (Spec 039). Outcome `pass`, exit 0. |
| `error-config.json` | `outcome: error`, exit 2, two XPD009 diagnostics with line and column (`file` is `.xping.yml`, repo-relative), no `policy`. |
| `no-history.json` | A human PR with no history ref: `authorship: human`, `applied: base`, `history.state: missing`, one XP008 `info`. Outcome `pass`. |
| `batch.json` | `mode: batch` (Spec 027): no provider fields, `inputs.base` and `inputs.head` with `ref`, `inputs.changes`, `results: []`, no `history`, one XPD029 ("No test results: skipped XP005."). Outcome `pass`, exit 0. |
| `full.json` | Every property at least once, and every value of the enums that repeat within one document: every evidence `source`, `results[].state`, finding `level`, `category`, `ceiling`, `confidence`, `historyConfidence.level`, subject `kind` and `origin`, location `side`, suppression `source`, diagnostic `severity`. Also a file subject, a base location with `headPath`, a `ceiling`, a `discriminator`, a config suppression with `path`. Single-valued enums take `ci`, `block`, `authorship: unknown` and `history.state: unreadable`. |
| `future-minor.json` | `schemaVersion: "1.7"`, unknown properties at every level, rule XP099, an unknown evidence kind and unknown enum values. Not schema-valid by design. |
| `future-major.json` | `schemaVersion: "2.0"`. |

Across the goldens, every value of the single-valued enums appears once: `mode` (problem 3 `local`, `batch` `batch`, the rest `ci`), `outcome` (`warn`, `block`, `pass`, `error`), `authorship` and `applied` (problem 2, `no-history`, `full`), `history.state` (problem 1 `available`, `no-history` `missing`, `full` `unreadable`). `EveryEnumValueIsInAGolden` checks it against the schema. `inputs.provider` takes `gitHub` (problems 1 and 2, `full`), `gitLab` (`no-history`) and `azureDevOps` (`error-config`). Two are exempt: `inputs.event`, where the goldens use `pullRequest` (problems 1 and 2, `no-history`, `error-config`) and `mergeQueue` (`full`) and `EveryRunEventIsWrittenCamelCase` covers all seven values; and `exitCode` 70, which only an internal error writes (phase 3's CLI tests).

`samples/README.md` gets these rows.

## 16. Code changes

| Where | Change |
|---|---|
| `schema/check-result.schema.json`, `schema/README.md` | New schema (JSON Schema 2020-12, `additionalProperties: false` on every object, a `description` on every property); README row, and the baseline, `x-xping-version` and "what the schemas are for" rules of §10. |
| `schema/session.schema.json`, `config.schema.json`, `history.schema.json` | Top-level `x-xping-version: "1.0"` (§10). No other change. `history.schema.json` is the one Spec 006 rewrote, so phase 2 starts after 006 is in `main`. |
| `Xping.Core/Results` | New: §12 model, `ReportedSubject`, `ReportedEvidence`, `ResolvedFinding`, `PolicySummary`, `PolicySignal`, `Authorship`, `AppliedPolicy`, `ReportedSuppression`, `SuppressionSource`, `CheckInputs` and its parts, `CheckTiming`, `StageTiming`, `CheckOutcome`, `CheckOutcomes`, `CheckMode`, `ProducerInfo`, `CheckResults`, `CheckResultSchema`, `MessageScrubber`, `DiagnosticOrder`. |
| `Xping.Core/Runs` | New: `RunEvent` (§3.2), shared with Spec 008. |
| `Xping.Core/Diagnostics/SecretScrubber.cs`, `Xping.Cli/Hosting/Redaction.cs` | `SecretScrubber` new, with today's `Redaction` patterns (phase 1) and Spec 006's `SecretRedaction` patterns (phase 2). `Redaction` keeps the registry and delegates (§12). |
| `Xping.History/Projection/SecretRedaction.cs`, Spec 006 §16 | Phase 2: deleted; `FailureExcerpt` uses `SecretScrubber`. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD015 `CheckResultUnreadable` (error), XPD016 `CheckResultPartSkipped` (warning), XPD017 `WorkspaceUnavailable` (error), XPD018 `InternalError` (error). Phase 3: XPD046 `OutputUnwritable` (error), as Spec 027 §11 defines it. |
| `Xping.Reporters` | `IReporter`; `ReportFormat` loses `PrComment` and `JobSummary`; new `Json/CheckResultJson`, `Json/JsonReporter`, `Json/CheckResultReader`, `Json/CheckResultReadOptions`. |
| `Xping.Cli/Commands/CheckCommand.cs`, `RepoConfig.cs` | `--format` bound to `ReportFormat`. On a config error, a workspace failure or an exception in the action, write the error result (§7) with `--format json`. The workspace failure becomes XPD017. The `NotImplemented` path is unchanged (exit 69, no result). |
| `tests/Xping.Cli.IntegrationTests` | `FakeReporter`, which also stands in for the CLI's `IReporterFactory`; the in-process tests reach `XpingApp` through `InternalsVisibleTo`. |
| `tests/Xping.Cli.IntegrationTests/SchemaBaselines/` | Copies of all four `schema/*.json`. |
| `samples/check-results/`, `samples/README.md`, `.gitattributes` | §15; the goldens kept LF on checkout. |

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
- **The cautious `warn` for an unknown outcome or level** may under-state a newer CLI's `block` in a comment rendered by an older CLI. Acceptable: `comment --from` runs the same pinned CLI version as stage 1 in `init`'s templates (Specs 043, 051).

## 18. Implementation phases

Built on `feat/spec-007-check-result` off `main`, one branch per phase (`phase/spec-007-check-result/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow). Specs 004 and 005 are in `main`. Phases 1 and 3 can start now. Phase 2 starts after Spec 006 is in `main`: it versions and baselines `history.schema.json` and reads `HistoryJson.CurrentVersion`, and moves 006's secret patterns, all from 006.

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Model, schema and writer | `1-writer` | §2–§6, §8, §12 model and builders, `RunEvent`, `SecretScrubber` with `Redaction`'s patterns, `MessageScrubber`, `schema/check-result.schema.json` and README row, §15 samples except `future-*`, `samples/README.md`, all four codes XPD015–XPD018 with their doc rows (so phases 2 and 3 don't both edit them). | `Xping.Core.Tests/Results`; writer, golden and schema tests in `Xping.Reporters.Tests/Json`. The round-trip tests need the reader and are phase 2's. | — |
| 2. Reader and compatibility | `2-reader` | §9 reader, `future-minor.json` and `future-major.json`, Spec 006's patterns into `SecretScrubber`, §10 compatibility test, `x-xping-version` on the other three schemas and baselines for all four, `schema/README.md` rules. | Reader tests; `ARoundTripIsLossless`, `EveryRunEventRoundTrips`, `DoublesKeepTheirTypeAcrossARoundTrip`; `SchemaCompatibilityTests`; `TheFutureFixturesAreNotSchemaValid`. | 1 (and Spec 006 in `main`) |
| 3. Reporter contract and CLI | `3-cli` | §7, §11: `IReporter`, `ReportFormat` trimmed, `FakeReporter`, `--format` binding, error results from `check`. | `Xping.Cli.IntegrationTests` tests from §14 except `SchemaCompatibilityTests`. | 1 |
