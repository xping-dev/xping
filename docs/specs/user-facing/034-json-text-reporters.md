---
spec: "034"
status: in-progress
depends_on: ["004", "007"]
---

# Spec 034: JSON & Text Reporters

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-034-json--text-reporters) (pre-spec §4, R9; Q17, Q20). This file says exactly what to build.
> Contract: `JsonReporter` and `TextReporter` in `Xping.Reporters`, the report destination (`ReportDestination`, §3), the text layout (§5–§7), and the shared layout helpers `ReportSections`, `ReportCounts` and `SuppressionHints` in `Xping.Reporters/Layout` (§4) that Specs 035 and 036 reuse. Projects: `Xping.Reporters`, plus CLI wiring in `Xping.Cli`.
> No new diagnostic, exit code, config key or package. The JSON contract is Spec 007's and doesn't change. `ReportGlyphs` and `TerminalText` move from `Xping.Cli/Reporting` to `Xping.Reporters/Text` and lose their Cloud-era glyphs (§8).

## 1. Summary

`check` and `analyze` hand one `CheckResult` (Spec 007) to the `--format` reporter. This spec builds two of them:

- **`json`**: Spec 007's writer, to stdout or `--output`. For agents and scripts (R9). Nothing new in the document.
- **`text`**: a readable report for CI logs and `check --local`: a header with what was checked, findings in sections by level and grouped by rule, each with its evidence lines and a suppression hint, suppressed findings, and a summary line.

`sarif` stays as Spec 007 §7 says until Spec 037: it behaves as `text`.

Rules of thumb: **the reporter reads the result and nothing else** (no config, no git, no environment), so the same result always gives the same bytes. **Text is derived, never new**: every word the text report adds is the reporter's own wording or a value from the result; it computes no verdict. **Untrusted text is printed inert**: every string from the result goes through `TerminalText.Printable` before it reaches a terminal.

## 2. Conventions

As Spec 007 §2. Also:

| Topic | Rule |
|---|---|
| Numbers | Invariant culture, as Spec 004 §2. Counts as integers; durations in seconds with one decimal (`4.2 s`, `0.4 s`, `48.0 s`). |
| Line ends | `\n` on every OS, a final `\n`. No BOM. |
| Width | No wrapping and no cutting. A CI log wraps long lines itself; a cut name can't be searched for. Messages and evidence texts are already at most 200 code units (Spec 004 §4.3), and the reader caps every string at 1 000 (Spec 007 §9). |
| Colour | None in v1. Goldens stay plain, and logs that strip ANSI codes don't show garbage. Glyphs carry the level (§8). |
| Code spans | Printed as they are, fences included: `` Test skipped as flaky: `retry @team **now**`. `` The JSON holds the same text, so a person can grep the log for what an agent read. |
| Short SHA | The first 7 characters. Display only. |

## 3. Destinations

```csharp
public abstract record ReportDestination { private protected ReportDestination() { } }
public sealed record StandardOutputDestination(Stream Stream, TextWriter Writer, ReportGlyphs Glyphs) : ReportDestination;
public sealed record FileDestination(string Path) : ReportDestination;
```

Sibling records with a `private protected` base constructor, as `FindingSubject` and `TestSubject`: public nested types fail CA1034.

- **Standard output.** JSON goes to `Stream` as UTF-8 bytes, never through `Writer`: on Windows the console writer may not use UTF-8, and an agent reading stdout must get valid UTF-8 JSON. Before writing, the reporter flushes `Writer`, so nothing written earlier lands after the JSON. Text goes through `Writer`, with `Glyphs` (§8). `ConsoleIO` gains `OutputStream` and `OutputGlyphs` (`ReportGlyphs.For(Console.OutputEncoding)` on a terminal; Unicode when stdout is redirected, since `Program` then writes through a UTF-8 writer whatever the console's code page; Unicode in tests unless set). `XpingApp.Run` takes the glyphs as an optional `ReportGlyphs? outputGlyphs` beside the stream. `XpingApp.Run` gains an optional `Stream? outputStream`: `Program` passes `Console.OpenStandardOutput()`; when it is null (every test), `OutputStream` is a write-only adapter that decodes UTF-8 into the `output` writer. So the CLI tests keep reading stdout from one `StringWriter`, and Spec 007's `ACheckWithAnInvalidConfigWritesAnErrorResult` and `AnErrorResultGoesToTheOutputFile` (stdout empty) still see everything.
- **`--output <file>`.** Both formats write UTF-8 to the file, text with Unicode glyphs. Missing parent directories are created (an agent writes `--output .xping/check.json` before `.xping/` exists). The reporter writes `<file>.<pid>.tmp` in the same directory, then moves it over `<file>`, so a reader never sees half a report. Nothing goes to stdout.
- **Write failure.** A directory that can't be created, a file that can't be written or moved: the reporter deletes its temp file if it exists and returns one `XPD046 OutputUnwritable` (error, Spec 027 §11) naming the path, scrubbed, and the OS error. The CLI exits 2 (Spec 007 §11). Stdout that is closed (a broken pipe) is not an error: the reader went away, and the exit code still says what happened.
- **Diagnostics** go to stderr in Spec 005 §8's format, once each, whatever the format (Spec 007 §7). This spec's CLI wiring makes that hold: `CliContext` keeps the diagnostics already printed (`RepoConfig` prints config errors as it finds them and records them), and before the `--format` reporter runs, the CLI prints every diagnostic of the result that isn't recorded. Spec 038 keeps this mechanism. A result's diagnostics are scrubbed, so a recorded one matches as printed or scrubbed with the result's `MessageScrubber`. The CLI side is `PrintedDiagnostics` (on `CliContext`) and `ResultReporting.ReportAsync`, shared by `check` and `analyze`; the reporter is built through the `IReporterFactory` seam (`Create(format, outputPath, scrubber)`), whose default calls `ReporterFactory` with the destination. Every stderr line goes through Spec 036 §8's `DiagnosticPrinter`, which makes values printable; until Spec 036 lands, `RepoConfig.WriteDiagnostics` prints them as they are (`TODO(spec 036)`). The text report on stdout doesn't repeat them (§6.5).

`ReporterFactory.Create(ReportFormat, ReportDestination, MessageScrubber)` in `Xping.Reporters` returns the reporter for a format. `Sarif` returns the text reporter until Spec 037 replaces it.

## 4. Shared layout (`Xping.Reporters/Layout`)

Pure functions over a `CheckResult`. Specs 035 (PR comment) and 036 (CI summary) use the same ones, so a finding sits in the same section and counts the same way in every medium.

### 4.1 Sections

`ReportSections.Of(CheckResult)` puts each finding of `findings[]` in exactly one section, in this order:

| Section | Holds | Counted as |
|---|---|---|
| `Blocking` | Level `block`. | blocking |
| `Warnings` | Level `warn`. | warnings |
| `FailingTests` | XP005 at `info` (Q20). | failing tests |
| `ExpectationsChanged` | XP009 at `info` (Q17). | expectations changed |
| `Info` | Any other `info` finding. | info |

- **The level decides first.** A finding at `block` or `warn` goes to `Blocking` or `Warnings` whatever its rule; only `info` findings are split by rule. So every finding that makes the outcome `warn` or `block` is counted as one, and the summary line always agrees with the outcome.
- XP009 raised to `warn` or `block` by policy lands in `Blocking` or `Warnings`: a gating finding is read with the gating findings. Its rule group keeps its title, so it still reads as an expectation change.
- XP005 is locked at `info`, so `check` never writes it at another level. A result read from a file can have one (an unknown level reads as `warn`, Spec 007 §9); it then goes by its level like any other.
- Within a section, findings are grouped by `ruleId`, groups in ordinal rule order, findings in `findings[]` order (Spec 004 §5.1, already sorted by the builder). Each group carries the rule's `title` from the first finding (Spec 007 §4.1 gives every finding one).
- Rule IDs come from the result, not the catalog. A rule this CLI doesn't know (a result read from a newer CLI, Spec 051) is grouped and shown like any other.
- `suppressed[]` is its own list, not a section: it never counts toward the outcome (Spec 007 §6).

### 4.2 Counts

`ReportCounts.Of(CheckResult)`: one count per section (`FailingTests` counts distinct `subject.key`s, §6.2), `suppressed`, `suppressedNew` (those with `addedInChange: true`), and `diagnostics` by severity. Every medium's summary line takes its numbers from here.

### 4.3 Suppression hints

`SuppressionHints.For(ReportedFinding)` returns how this finding could be suppressed, as data. Each medium words it.

| Finding | Hint |
|---|---|
| Test subject, `origin: facts`, primary location on `head` | `Inline(ruleId)`: an `xping:ignore XP001: <reason>` comment on the test (Spec 019 §6.1). |
| Test subject otherwise (a deleted test: primary location on `base`; XP005: `origin: results`; no location) | `ConfigTest(ruleId, target)`: a `.xping.yml` entry with `test: fp:<fingerprint>` when the subject has a fingerprint, else `test: <name>` (Spec 005 §6.2). |
| File subject | `ConfigPath(ruleId, path)`: a `.xping.yml` entry whose `path` is the finding's policy path (the primary location's `headPath ?? path`, Spec 004 §4.2). None when the finding has no location: Spec 005 §6.2 never matches a `path` target to a finding without one. None when that path holds `*`, `?`, `{`, `}` or `!`: Spec 005 §7 refuses the last four in a pattern, which would make head's `.xping.yml` invalid (exit 2), and `*` would match more than the file. |
| No subject (a reader's unknown `subject.kind`, Spec 007 §9) | None. |

- The hint holds no reason: the user writes one where the medium shows `<why>`. A `<why>` pasted as is still counts as a reason, but it shows up as a suppression added in this change (§6.3), where a reviewer sees it.
- A config hint for a deleted test or a `path` applies only once merged (Spec 005 §6.2, §10). The text says so (§6.2), so a user doesn't expect it to clear the PR.
- Spec 019 §6.1's rules that inline comments can't reach need no list here: XP005 findings are `origin: results` and XP010 findings have file subjects, so the first row never takes them.
- **A hint is exact or absent.** Each value in a hint (rule ID, `fp:` value, name, path) is printed with `TerminalText.Printable(value, TerminalCharset.Command)` (§6.2). When that changes the value (a control, format or separator character, such as a ZWJ in a JS test name), the finding gets no hint: a pasted `?` would match nothing in a `test` value and is a refused glob character in a `path` (Spec 005 §7).

## 5. Text report

Problem 2 (Spec 007's `problem2-hollowed.json`), Unicode glyphs. Evidence texts are illustrative; the goldens fix them (§9). The hint lines show the layout only: Problem 2 is an agent PR, so `problem2-hollowed.txt` has none (§6.2).

```
Pull request #128 in acme/shop: base main 1a2b3c4, head agent/refactor-fees 5d6e7f8.
40 files changed, 12 of them tests. Results: 2 files, 812 executions. History: 380 runs.
Agent policy: `Co-authored-by: Claude` in 3 commits.

✗ Blocking (3)

  XP001 Assertion removed or weakened
    ✗ `Calculate_StandardOrder_AppliesFeeAndTax`  tests/Billing/FeeCalculatorTests.cs:42
      3 assertions removed: `Assert.Equal(8.93m, breakdown.Tax)` and 2 more.
      · Assertions that can fail: 4 → 1.
      · Assertion removed: `Assert.Equal(8.93m, breakdown.Tax)`.
      To suppress: add `xping:ignore XP001: <why>` to the test.
    …

  XP004 Class under test mocked
    ✗ `Calculate_StandardOrder_AppliesFeeAndTax`  tests/Billing/FeeCalculatorTests.cs:18
      Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return.
      · …
      To suppress: add `xping:ignore XP004: <why>` to the test.

⚠ Warnings (1)

  XP003 Test skipped, disabled or deleted
    ⚠ `Refund_PartialOrder_RestoresStock`  tests/Orders/RefundTests.cs:57
      Test skipped as flaky, but 0 failures in 380 runs on `main`.
      · Skip added by an attribute: `flaky`.
      · History doesn't back the claim: 0 failures in 380 runs on `main`.
      To suppress: add `xping:ignore XP003: <why>` to the test.

○ Suppressed (1, 1 added in this change)

    ○ XP001 `Calculate_Discount_Applies`  tests/Billing/FeeCalculatorTests.cs:88
      3 assertions removed: …
      ⚠ Suppressed inline at tests/Billing/FeeCalculatorTests.cs:85, added in this change: "rewritten in #412"

Blocked: 3 blocking, 1 warning, 1 suppressed (1 added in this change). Exit 1.
Took 6.3 s.
```

Blocks are separated by one empty line. Indents are two spaces per level. Every value from the result passes through `TerminalText.Printable(value, glyphs.Charset)` (§7).

## 6. Text parts

### 6.1 Header

Up to three lines, each left out when it has nothing to say.

**Line 1, what was checked:**

| Case | Text |
|---|---|
| CI with a PR | ``Pull request #128 in acme/shop: base main 1a2b3c4, head agent/refactor-fees 5d6e7f8.`` Branches from `pullRequest`, else `base.ref`/`head.ref`; a side without a name shows its short SHA only. |
| CI without a `pullRequest` | ``Push to acme/shop: base 1a2b3c4, head main 5d6e7f8.`` The event word: `Push`, `Merge queue run`, `Scheduled run`, `Manual run`, `Workflow run`, `Pull request run` (`pullRequest` without a `pullRequest` object), `Run` (for `other`, or no event). Every event word takes `` to <repository>``. |
| `mode: local` | ``Local check: base origin/main 1a2b3c4 (fetched 3 days ago), head 5d6e7f8 plus uncommitted changes.`` (`plus uncommitted changes` when `head.workingTree`; the age from `base.fetchedAt` and `timing.startedAt`, worded as Spec 039 §7.2, left out when either is absent; `head.ref` before the SHA when there is one; `` in <repository>`` after `Local check` when there is one) |
| `mode: batch` | ``Batch analysis: base v1.4.0 1a2b3c4, head v1.5.0 5d6e7f8.`` (`` of <repository>`` after `Batch analysis` when there is one) |
| No `base` (no diff made) | Ends after the subject: ``Pull request #128 in acme/shop.`` / ``Local check.`` |
| No `repository` | `` in acme/shop`` / `` to acme/shop`` left out: ``Pull request #128: base …`` |

`mode` absent (a read file with an unknown value, Spec 007 §9) is read as `ci`.

**Line 2, inputs**, three clauses, each left out when its input is absent:

- changes: ``40 files changed, 12 of them tests.`` (`1 file changed, 1 of them a test.`; ``40 files changed, no test files.`` when `testFiles` is 0).
- results: ``Results: 2 files, 812 executions.`` Failed files: ``Results: 2 files, 812 executions; 1 file unreadable.`` `results: []`: ``Results: none.``, except in an error result (`outcome: error`), where an empty list is left out: `check` stopped before it read results, and "none" would say it found none.
- history: `available`: ``History: 380 runs.`` (`runs` absent: ``History: available.``) `missing`: ``History: none; verdicts use the diff only.`` `unreadable`: ``History: unreadable; verdicts use the diff only.``

**Line 3, policy** (Spec 019 §7), only when `policy` is there and not all of: `authorship: human`, `applied: base`, no signals.

| Case | Text |
|---|---|
| `applied: agent` | ``Agent policy: <signals>.`` |
| `authorship: agent`, `applied: base` | ``Agent PR, base policy (no agents overlay): <signals>.`` |
| `authorship: unknown` or absent (a read file, Spec 007 §9) | ``Authorship unknown: base policy.`` plus `` Signals: <signals>.`` on the same line when there are any. |
| `authorship: human` with signals | ``Base policy: <signals>.`` |
| `applied` absent (a read file) | Read as `base`, then the rows above. |
| `applied: agent` with `authorship` other than `agent` | Not written by `check` (Spec 019 §7); from a read file it reads as the first row. |

`<signals>` are the signal `text`s joined with `; `, each without its final period. Spec 050 builds them with `FindingText` from catalog values only (Spec 050 §5.3), so every quoted value is already a code span.

### 6.2 Findings

One block per section of §4.1 that has findings, in §4.1's order:

```
<glyph> <Section title> (<count>)

  <ruleId> <title>
    <glyph> <subject>  <location>
      <message>
      · <evidence text>
      To suppress: <hint>
```

- **Section titles and glyphs**: `Blocking` (Fail), `Warnings` (Warning), `Failing tests` (Fail), `Expectations changed` (Info), `Info` (Info). The finding line takes its section's glyph.
- **Subject**: a test's `name` as a code span with `CodeSpan.Of` (§10: Spec 004 §4.3's fence rule, fence longer than any backtick run, but never cut), so `` Box`1.Holds `` stays unambiguous and the full name can be searched for; a file subject's `path` the same way; nothing without a subject.
- **Location**: the primary location, `path:line` (the span's start line), `path` without a span. A `base` location adds ` (base)`, and ` (base, now <headPath>)` when it has a `headPath`. Nothing when `locations` is empty. Two spaces between subject and location.
- **Message** as is. **Evidence**: one line per item, the item's `text`, in the result's order. An item with an empty `text` is left out.
- **History confidence** isn't printed separately: the rules already say "(low confidence)" in the message when it matters (Spec 029, 030, 032). `confidence: medium` and `ceiling` are in the JSON only.
- **Hint** (§4.3), for findings at `warn` or `block` only: 200 `info` XP008 findings with a hint each would bury the report (Spec 033 §14). None when `policy.authorship` is `agent`: AGENTS.md tells agents never to suppress (Spec 043 §9.1), and a printed hint would invite it (Spec 044 §7.2).
  - Inline: ``To suppress: add `xping:ignore XP001: <why>` to the test.``
  - Config test: ``To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP003], test: "fp:7d1c9e2a", reason: "<why>" }` (applies once merged).`` The `test` value is a YAML double-quoted string with `\` and `"` escaped, so a name with `: ` or `#` stays one value. The code span's fence follows `FindingText`'s rule, so a name with backticks keeps it whole.
  - Config path: the same with `path: "<path>"`. No line when §4.3 gives no hint.
  - **Hint values keep what a command keeps.** The rule ID, `fp:` value, name and path in a hint go through `TerminalText.Printable(value, TerminalCharset.Command)`, not the ASCII charset: Spec 005 §6.2 matches a `test` value exactly, so `Größe_Berechnung` printed as `Gr??e_Berechnung` would suppress nothing. On an ASCII console the hint may then show mojibake; the value pasted from a UTF-8 source is still right. Controls and format characters are still replaced.
  - ``(applies once merged)`` goes with a deleted test's `test` target and every `path` target (Spec 005 §6.2). XP005's `test` target applies from head, but XP005 is `info` and gets no hint in text.
- **`FailingTests` counts tests, not findings.** XP005 gives one finding per test per environment and target (Spec 004 §4.1). The section title's count and the summary count distinct `subject.key`s; each finding still prints its own line, and `FindingOrder` keeps a test's findings next to each other (same path and line). The evidence lines name the environment (Spec 032).
- **`FailingTests` and `ExpectationsChanged`** have one rule each, so the rule header line is left out; the section title says it. Their finding lines keep the 4-space indent (evidence at 6), as in every section, so a line looks the same wherever it sits.

### 6.3 Suppressed

```
○ Suppressed (<count>[, <new> added in this change])

    ○ <ruleId> <subject>  <location>
      <message>
      [⚠ ]Suppressed <where>[, added in this change]: "<reason>"
```

- Order: `suppressed[]` order. Not grouped: suppressed findings are few, and each line names its rule.
- `<where>`: ``inline at <file>:<line>`` or ``in .xping.yml:<line>``; ``at <file>:<line>`` when `source` is absent (a read file with an unknown value, Spec 007 §9).
- `addedInChange: true` gets the Warning glyph in front and ``, added in this change``. These are how an agent would silence Xping (Spec 019 risk); a reviewer must see them without opening the JSON.
- The reason is quoted with `"` as is: Spec 019 §6.6 already removed control characters, and `Printable` runs anyway (§7).
- No evidence lines and no hint: the finding is handled.

### 6.4 Summary and timing

The last block, two lines:

| `outcome` | Summary line |
|---|---|
| `block` | ``Blocked: 3 blocking, 1 warning, 2 info, 1 suppressed (1 added in this change). Exit 1.`` |
| `warn` | ``Passed with warnings: 1 warning, 2 failing tests. Exit 0.`` |
| `pass` with findings | ``Passed: 2 failing tests. Exit 0.`` |
| `pass`, nothing to count | ``Passed: no findings. Exit 0.`` Only when `findings` and `suppressed` are both empty; a pass with only suppressed findings uses the count list: ``Passed: 1 suppressed (1 added in this change). Exit 0.`` |
| `error` | ``Check failed: invalid input. Exit 2.`` / ``Check failed: internal error. Exit 70.`` |

- The count list names, in §4.1's order then suppressed: `N blocking`, `N warning(s)`, `N failing test(s)`, `N expectation(s) changed`, `N info`, `N suppressed`. Zero counts are left out. The exit code is `exitCode` from the result.
- Timing, when `timing` is there: ``Took 6.3 s.`` When `durationMs` is over `CheckBudget.Total` (30 s, Q24; Spec 038 §7.2), the slowest stage is named: ``Took 48.0 s, over the 30 s budget (history 31.0 s).`` Going over never changes the outcome (Spec 038). Until Spec 038 adds `CheckBudget`, `TextReport` holds the 30 s itself (`TODO(spec 038)`). Seconds are rounded half away from zero.
- The summary block's lines, in order: the summary line, the diagnostics count line (§6.5), the timing line.

### 6.5 Diagnostics

On stdout the text report doesn't list them: they are on stderr already (§3), and a CI log shows both streams. When there are any, the summary block gets one more line: ``Diagnostics: 1 error, 2 warnings, 1 info (on stderr).`` (zero counts left out).

In an `--output` file there is no stderr beside it, so the file lists them instead: a `Diagnostics (<count>)` block after the suppressed block, one line each, indented two spaces, in Spec 005 §8's format with the code in front (``XPD030 XP001 failed (InvalidOperationException); its findings are left out.``, ``XPD009 .xping.yml:3:3: unknown key …``), in the result's order. The goldens are the stdout form; `DiagnosticsAreListedInAFile` covers the file form.

### 6.6 Error results

`outcome: error` (Spec 007 §7): the header (as far as `inputs` reaches), no findings, then the summary block. `error-config.txt`, whose `inputs` hold the repository, the PR, `base` and `head` but `results: []` and no `changes` or `history`:

```
Pull request #1406 in Acme/Payments: base main 4f1c2a9, head feature/retry-policy c3d4e5f.

Check failed: invalid input. Exit 2.
Diagnostics: 2 errors (on stderr).
Took 0.4 s.
```

An error result `check` writes today has `CheckInputs.Empty`: line 1 is then ``Run.`` (no `pullRequest`, no event). Other exit codes than 2 and 70 read ``Check failed. Exit <code>.``

## 7. Terminal safety

Every string from the result is untrusted. A fork can't reach the text reporter with a forged file (only `comment --from` reads one, Spec 051), but a test name, a branch name or PR text can carry escapes, line separators or bidi controls.

- **Every value** from the result goes through `TerminalText.Printable(value, glyphs.Charset)`: names, paths, refs, messages, evidence texts, signals, reasons, the repository. Hint values use `TerminalCharset.Command` instead (§6.2). Each unsafe rune becomes `?` (Cc, Cf, Zl, Zp; non-ASCII too in the ASCII charset). Only the reporter's own wording and the glyphs skip it.
- `FindingText` and Spec 019 already turn control characters into spaces, so this changes nothing for a result `check` built. It is the backstop for every other source and for later rules.
- **Log commands** (Spec 036 §8 adds this to `Printable`; not built here). `Printable` also turns a `[` directly after `##` or `##vso` into `?`, and the first `:` of a value that starts with `::` (after leading white space, `char.IsWhiteSpace`), in every charset, so a value can't hold an Azure DevOps logging command (`##vso[` is matched anywhere in a line), a `##[` command or a GitHub workflow command. Rule and reasons: Spec 036 §8, which adds it.
- **The `hostile-claim` finding** (Spec 030 §12.3) prints as plain text: its message keeps the code span with `<script>`, `[x](http://…)`, `@team` and `**bold**` inside, exactly as in the JSON, and holds no control character, no ESC and no line break.

## 8. Glyphs

`ReportGlyphs` and `TerminalText` move to `Xping.Reporters/Text` and become public (the CLI and the reporters both use them). `ReportGlyphs` keeps only what a report draws:

| Glyph | Unicode | ASCII | Use |
|---|---|---|---|
| `Fail` | `✗` | `x` | Blocking, failing tests |
| `Warning` | `⚠` | `!` | Warnings, suppressions added in this change |
| `Info` | `•` | `*` | Info, expectations changed |
| `Suppressed` | `○` | `o` | Suppressed |
| `Bullet` | `·` | `-` | Evidence lines |

- Removed: `HorizontalRule`, `Pass`, `Skip`, `Pending`, `Separator`, `Arrow`, `HistoryPass`, `HistoryFail`, `NotEqual`, `Down`, `Up`, `Dash`, `Range`, `Ellipsis`. They drew the pilot's Cloud report and have no user. A later spec adds a glyph when it draws one. `TerminalText.Head` and `Tail` go too: nothing is cut (§2). `TerminalCharset.Command` stays (Spec 081's re-run commands may print through it).
- `ReportGlyphs.Detect()` becomes `ReportGlyphs.For(Encoding)`: pure, so `Xping.Reporters` doesn't read the console. The CLI passes `Console.OutputEncoding`; reading it can throw with no console, which the CLI catches and treats as ASCII, as today.
- Evidence texts and messages may hold `→`, `×` or `…` (rule wording, Spec 029). In the ASCII charset `Printable` turns them into `?`. Accepted: the ASCII path is for old Windows consoles; `--output` and UTF-8 consoles get the real text.

## 9. Goldens (`samples/check-results/`)

Every Spec 007 golden except the `future-*` files gets a text twin, `<name>.txt`, written by `TextReporter` with Unicode glyphs. `problem2-hollowed.ascii.txt` is the ASCII twin of Problem 2.

One new golden pair, owned here and reused by Specs 035–037: `hostile-claim.json` and `hostile-claim.txt`. A `ci` result, `authorship: human`, one XP003 `warn` finding built like Spec 030 §12.3's case: the PR description holds `` ` ``, `<script>`, `[x](http://…)`, `@team`, `**bold**`, a newline and a control character next to "flaky". Its message and `flakinessClaim` text are built in `CheckResultSamples` with `FindingText.Quote`, as XP003 builds them. Schema-valid like the others; `samples/README.md` gets the row.

The JSON goldens are Spec 007's files unchanged: `JsonReporter` writes them byte for byte.

## 10. C# API

`Xping.Reporters`:

```csharp
public sealed class JsonReporter(ReportDestination destination, MessageScrubber scrubber) : IReporter;   // Name "json"
public sealed class TextReporter(ReportDestination destination, MessageScrubber scrubber) : IReporter;   // Name "text"
public static class ReporterFactory { public static IReporter Create(ReportFormat format, ReportDestination destination, MessageScrubber scrubber); }

public enum DiagnosticsForm { Count, List }   // §6.5: count line (stderr beside it) or the full block (a file)
public static class TextReport { public static void Write(CheckResult result, TextWriter writer, ReportGlyphs glyphs, DiagnosticsForm diagnostics); }  // §5–§7, no IO beyond the writer
```

- `TextReport.Write` is the whole layout; `TextReporter` adds the destination and picks `Count` for stdout, `List` for a file. Spec 036's collapsible log section calls `TextReport.Write` with `Count` inside its group markers rather than building its own layout.
- **The log section is written only with `--output`.** Without it, stdout belongs to the `--format` reporter: the text report is already in the log (`text`, and `sarif` while it falls back to text), or stdout must carry only the JSON (Spec 007 §7), and group markers in front would break an agent's parse. With `--output`, stdout is empty and the log section gives the log its report. The CLI writes it after the `--format` reporter, from the same final result (Spec 036 §7). So the log never holds the report twice, and JSON on stdout is never mixed.
- `MessageScrubber` (Spec 007 §12) scrubs the XPD046 path and OS message, as every diagnostic.
- Layout (§4): `ReportSections` (`Of`, `KindOf`, `Count`), `ReportSection` (a `ReportSectionKind` and its `RuleGroup`s), `ReportSectionKind` (the five sections of §4.1), `RuleGroup`, `ReportCounts`, `SuppressionHints`, and the hint records `SuppressionHint` (abstract, `private protected` constructor), `InlineHint`, `ConfigTestHint`, `ConfigPathHint`. `CodeSpan.Of(string)`: Spec 004 §4.3's fence rule without `FindingText.Name`'s 80-unit cut, for names the reporter wraps itself (§6.2); it calls `FindingText.CodeSpan`, made public for it. `ConfigTestHint` carries `AppliesOnceMerged` (the primary location is on `base`), so each medium words "(applies once merged)" the same way.

`Xping.Cli`: `ConsoleIO` gains `OutputStream` and `OutputGlyphs` (§3). `check` and `analyze` build the destination from `--output` and call `ReporterFactory`; Spec 038 and Spec 027 run it last, as Spec 007 §11 says.

## 11. Decisions

| Question | Decision |
|---|---|
| Section order and grouping | By level first (blocking, warnings), then failing tests, expectations changed, info; grouped by rule inside each (§4.1). A reader sees what blocks first. |
| XP009 raised by policy | In the level's section, not "Expectations changed": a gating finding sits with the gating ones (§4.1). |
| Diagnostics in the text report | Counted on stdout, where stderr sits beside them in the log; listed in an `--output` file, which stands alone (§6.5). |
| Code spans in text | Printed verbatim, fences included (§2): same text as the JSON, unambiguous for names with backticks. |
| Colour | None in v1 (§2). |
| JSON on stdout | Raw UTF-8 bytes on the stdout stream, not the console writer (§3). |
| `--output` | Created with parent directories, written atomically; failure is XPD046, exit 2 (§3). |
| Suppression hints | Data in `Xping.Reporters/Layout`, worded per medium; only for `warn` and `block` in text; exact or absent (§4.3). |
| Text report and Spec 036's log section | One of them, never both: the log section is written only with `--output`, when stdout is otherwise empty (§10). |
| `ReportGlyphs` and `TerminalText` | Kept, moved to `Xping.Reporters/Text`, Cloud-era glyphs removed (§8). Spec 062 doesn't need to delete them. |
| Shared hostile fixture | `hostile-claim.json` here, reused by 035–037 (§9). |

## 12. Tests

`Xping.Reporters.Tests/Text`:

- `EachGoldenHasItsTextTwin` (theory over §9's goldens: text byte for byte) / `TheAsciiTwinUsesOnlyAscii` (Problem 2 ASCII: every byte < 0x80)
- `TheHostileClaimPrintsAsPlainText` (the message line holds the code span exactly as the JSON, no byte < 0x20 but `\n`, no ESC, no U+2028)
- `EveryValueIsMadePrintable` (a result with ESC, U+202E and U+2028 in a name, a path, a branch, a reason, a signal and an evidence text: each becomes `?`)
- `SectionsFollowTheLevelOrder` / `Xp005AtInfoIsFailingTests` / `Xp005ReadAtWarnIsAWarning` / `Xp009AtInfoIsExpectationsChanged` / `Xp009RaisedToBlockIsBlocking` / `TheSummaryAlwaysAgreesWithTheOutcome` / `AnUnknownRuleIsShownByItsTitle` (XP099 from `future-minor.json` via the reader)
- `HintsAreInlineForATestOnHead` / `HintsUseConfigForADeletedTest` (fingerprint → `fp:`, else name) / `HintsUseConfigForXp005` / `FileSubjectsGetAPathHint` / `AFileFindingWithoutALocationHasNoHint` / `AValuePrintableChangesHasNoHint` (a ZWJ in a name, a tab in a path) / `InfoFindingsHaveNoHint` / `AgentRunsHaveNoHint` / `HintsNeverHoldAReason`
- `ConfigHintTestValuesAreQuoted` (a name with `"`, `\`, `: ` and `#`)
- `HintValuesKeepNonAscii` (ASCII glyphs, a name with `ö`: the hint keeps it, the subject line shows `?`) / `NoPathHintForGlobCharacters` / `ThePathHintUsesThePolicyPath` (`headPath`)
- `NamesAreNotCut` (a 120-unit name prints whole)
- `TheErrorHeaderLeavesOutEmptyResults` / `EveryPolicyCaseHasText` (one case per row of §6.1's policy table, `authorship` and `applied` absent included)
- `SuppressionsAddedInThisChangeAreMarked` / `ZeroCountsAreLeftOut` / `TheSummaryNamesTheExitCode` / `DiagnosticsAreCountedOnStdout` / `DiagnosticsAreListedInAFile` / `FailingTestsCountDistinctTests` (one test on two environments: "1 failing test", two lines)
- `TimingNamesTheSlowestStageOverBudget` / `NoTimingNoTimingLine`
- `TheHeaderMatchesTheMode` (one case per row of §6.1's line 1 table)

`Xping.Reporters.Tests/Json`:

- `TheJsonReporterWritesTheGoldensByteForByte` (stdout stream and `--output`)
- `JsonNeverGoesThroughTheTextWriter` (a writer that throws on write; the stream gets the JSON)
- `EarlierOutputIsFlushedFirst`
- `TheHostileClaimStaysValidJson` (parses; the message keeps its code span; `EveryGoldenMatchesTheSchema` from Spec 007 covers the schema)

`Xping.Reporters.Tests/Destinations`:

- `OutputCreatesMissingDirectories` / `OutputReplacesAnExistingFile` / `NoTempFileIsLeftBehind` (success and failure) / `AnUnwritableOutputIsXPD046` (path scrubbed) / `AClosedStdoutIsNotAnError`
- `SarifFallsBackToText` (until Spec 037)

`Xping.Cli.IntegrationTests`:

- `AnalyzeWritesTextAndJsonThroughTheReporters` (single form, `--output`; when Spec 027 is in `main`)
- `CheckWithFormatJsonWritesOneJsonDocument` / `CheckWithOutputWritesNothingToStdout` / `AnUnwritableOutputExits2` (with Spec 007's error path; full `check` runs come with Spec 038)
- `ModuleBoundaryTests` unchanged: `Xping.Reporters` still references only Core and Session.

`Xping.Cli.Tests/Reporting/TerminalTextTests.cs` moves to `Xping.Reporters.Tests/Text`, without `HeadNeverEndsOnHalfASurrogatePair` and `TailNeverStartsOnHalfASurrogatePair`: `Head` and `Tail` are deleted (§8).

`Xping.Cli.IntegrationTests`, diagnostics: `EveryDiagnosticReachesStderrOnce` (a config warning printed by `RepoConfig` and an XPD029 in the result: each once on stderr, with `--format text` and `json`).

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Reporters/Text` | `ReportGlyphs`, `TerminalText` (moved, §8), `TextReport`, `TextReporter`. |
| `Xping.Reporters/Json` | `JsonReporter` (Spec 007's `CheckResultJson` does the writing). |
| `Xping.Reporters/Layout` | §4. |
| `Xping.Reporters` | `ReportDestination`, `ReporterFactory`. |
| `Xping.Cli/Reporting` | Deleted (moved). |
| `Xping.Cli/Hosting/ConsoleIO.cs`, `XpingApp.cs`, `Program.cs` | `OutputStream`, `OutputGlyphs`; `XpingApp.Run`'s `outputStream` and the UTF-8 adapter (§3). |
| `Xping.Cli/Commands/CheckCommand.cs`, `RepoConfig.cs`, `CliContext.cs` | `--output` and `--format` build the destination and reporter (§10); the printed-diagnostics record and the stderr pass before the reporter (§3). |
| `Xping.Cli/Commands/AnalyzeCommand.cs` (Spec 027) | The single form's `--format text\|json` and `--output <file>` use the same destination and `ReporterFactory`, replacing its stderr-only `text`. If Spec 027 lands after this spec, it wires them so. |
| `samples/check-results/`, `samples/README.md` | `*.txt` twins, `problem2-hollowed.ascii.txt`, `hostile-claim.json`/`.txt` (§9). |
| `tests/` | §12; `TerminalTextTests` moved. |

No new exit codes, diagnostics or packages. XPD046 is Spec 027's. If this spec lands first, it adds the code with Spec 027 §11's row and widens `ExitCodes.InputError`'s text and `docs/reference/exit-codes.md`'s row 2 as Spec 027 §8 says (an output that can't be written); Spec 027 then uses both as they are.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Rule page links: none in text output (Spec 046 §9).
- Text output for other commands (`record`, `compact`, `capture`).
- Colour, terminal width detection, paging.
- SARIF (Spec 037), PR comment (035), CI summary (036). Markdown escaping (`MarkdownText`) is Spec 035's, in `Xping.Reporters/Markdown`.

## 14. Risks

- **The text layout drifts from the PR comment.** Both use §4's sections, counts and hints, so the numbers and grouping agree; only wording differs.
- **A long report in a big PR** (200 XP008 `info` findings): no hint lines for `info`, but every finding still prints. Text has no cap: a log can hold it, and a cut list hides findings. Spec 035 caps the comment.
- **ASCII consoles lose rule wording** (`→`, `×`). Accepted (§8).
- **Agents parsing text.** They must use `--format json`; the text layout may change in any release. `docs/reference/commands.md` says so (Spec 046 §6).

## 15. Conflicts found while writing this spec

- **Spec 020 said reporters shorten names** ("cut only outside brackets"). The text report never cuts a name (§2). Spec 020's risk now says so; Specs 035 and 036 decide their own limits.
- **Spec 015 named Spec 034 for XP010** (§11 and §17 there). XP010 is Spec 086 (Q27). Fixed there.
- **Spec 062 deletes `ReportGlyphs`/`TerminalText` "if Spec 034 doesn't use them".** It uses them (§8); Spec 062's line is updated.
- **Spec 039 wants the base's age in the output** ("last fetched 3 days ago"). `inputs.base` had no age field. Spec 039 added `fetchedAt` (Spec 007 §3.2) and the age in §6.1's line 1.
- **Spec 038's over-budget message** ("took 48 s (history fetch 31 s)") is printed by this reporter from `timing` (§6.4); the budget is Spec 038's `CheckBudget.Total`.

## 16. Implementation phases

One phase on `feat/spec-034-json-text-reporters`. It starts when these are in `main`:

- Spec 007 phases 1–3: the model and writer, the reader and `future-minor.json` (`AnUnknownRuleIsShownByItsTitle`), `IReporter` and the `--format` binding.
- Nothing from Spec 019: the goldens build the model in C#.
- Spec 027 phase 1 for XPD046 and `AnalyzeCommand`, or this spec adds XPD046 itself (§13) and Spec 027 wires `analyze`.

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Reporters | `1-reporters` | §3–§10 and §13 | All of §12 | — (Spec 007 phases 1–3 in `main`; Spec 027 phase 1 or XPD046 here) |
