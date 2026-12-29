---
spec: "036"
status: done
depends_on: ["004", "007", "008", "034", "035"]
---

# Spec 036: CI-Native Summary Reporter

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-036-ci-native-summary-reporter) (pre-spec §4, §11.6; Q5, Q8, Q20). This file says exactly what to build.
> Contract: the summary Markdown (§5), the GitLab Code Quality report (§6), the job-log section (§7), and the log-command rule in `TerminalText.Printable` (§8). Code: `SummaryReport`, `CodeQualityReport` and `LogSection` in `Xping.Reporters/Summary`; `SummaryTarget` and `ICiProviderAdapter.ReadSummaryTarget` in `Xping.Providers.*` (§4); `JobSummaryReporter` and the log-section step in `Xping.Cli`.
> One new diagnostic, XPD051 `SummaryNotWritten` (warning). No new exit code, config key, option or package. The JSON contract is Spec 007's and doesn't change.

## 1. Summary

The PR comment (Spec 035) needs a write token, and fork PRs don't get one. This spec puts the results where every CI run can write them, with no token and no HTTP call:

- **GitHub**: Markdown appended to the step summary (`GITHUB_STEP_SUMMARY`), shown on the run page.
- **Azure DevOps**: a Markdown file attached to the build with `##vso[task.uploadsummary]`, shown on the build's summary tab.
- **GitLab**: a Code Quality report (CodeClimate JSON), shown in the MR widget with file and line.
- **Every provider, with `--output`**: a collapsible section in the job log holding Spec 034's text report.

Rules of thumb: **the same body as the comment**. The Markdown summary is Spec 035's body with a few differences (§5), so a reviewer reads the same thing on the PR and on the run. **Never a call**: everything here is a file or a log line. **Never the exit code**: a summary that can't be written is a warning (§9).

## 2. Conventions

As Spec 034 §2 and Spec 035 §2 (numbers, short SHA, `\n` line ends, no BOM, values cut at 200 units in Markdown). Also:

| Topic | Rule |
|---|---|
| Files | UTF-8, no BOM, a final `\n`. A file Xping owns (Azure DevOps summary, Code Quality) is written to `<file>.<pid>.tmp` and moved over the target, as Spec 034 §3. The GitHub step summary is appended to, not replaced: other steps write there too. |
| JSON | `Utf8JsonWriter`, two-space indent, properties in §6.1's order. |
| Time | Only the GitLab section markers hold a time (§7.2). It comes from the CLI's `TimeProvider`, so tests use a fake one. |

## 3. When it runs

`check` runs `JobSummaryReporter` as a side reporter (Spec 007 §11) when all of these hold:

- A provider context exists (`ProviderContext` is not `null`). Its `Summary` capability is always available in CI (Spec 008 §5).
- `mode` is `ci`. `--local` and `analyze` never write a summary.

It runs **after** `PrCommentReporter` and **before** the `--format` reporter, in the `posting` stage (Spec 038). So the summary shows the comment's XPD050 as a check note, and the JSON holds the summary's XPD051.

What it writes depends on the result:

| Result | GitHub, Azure DevOps | GitLab (MR pipelines only) |
|---|---|---|
| Findings, suppressed findings or an XPD030 (any outcome but `error`) | The report (§5). | The findings (§6). |
| Clean (Spec 035 §3: none of the above, outcome not `error`) | The clean body, with any other warning notes after the header (Spec 035 §6.2). | `[]`. |
| `outcome: error` | The error body. | Nothing. |

- **Always written, clean or not.** Unlike the comment, a summary belongs to one run: there is nothing to keep up to date and no noise on the PR.
- **Code Quality only when `inputs.pullRequest` is set** (an MR pipeline or a merge train). GitLab merges every job's Code Quality artifact in a pipeline into one report, and the target branch's pipeline is the MR widget's base (§6.4). Findings from a `check` on a push would land in that base and hide a later MR finding with the same ID. So a `check` without an MR writes no file.
- **No Code Quality file on an error.** `[]` would tell the MR widget "no issues" when nothing was checked. Without the file the widget shows no report, and the failed job says why.

The job-log section (§7) is not a side reporter. The CLI writes it after the `--format` reporter, only with `--output`.

## 4. Targets

`ICiProviderAdapter` gains `SummaryTarget ReadSummaryTarget(IEnvironmentVariableProvider env, int processId)` (Spec 008 §8 leaves it to this spec). Pure: env and the process ID the CLI passes, no file access.

```csharp
public abstract record SummaryTarget { private protected SummaryTarget() { } }
public sealed record StepSummaryFile(string Path) : SummaryTarget;      // GitHub: append
public sealed record UploadedSummaryFile(string Path) : SummaryTarget;  // Azure DevOps: write, then ##vso[task.uploadsummary]
public sealed record CodeQualityFile(string Path) : SummaryTarget;      // GitLab: write
public sealed record NoSummaryTarget(string Variable, SummaryVariableProblem Problem) : SummaryTarget;  // the variable is missing or not usable
public enum SummaryVariableProblem { Unset, NotAbsolute, UnusableCharacter }
```

In `Xping.Providers.Abstractions/Summary`. Sibling records with a `private protected` constructor, as Spec 034's `ReportDestination`. `Problem` picks XPD051's wording (§9): the reporter sees only the target, not env. The check below is shared: `SummaryTarget.FromVariable(env, variable, value => target)`, which each adapter calls with its variable.

| Provider | Target | Path |
|---|---|---|
| GitHub | `StepSummaryFile` | `GITHUB_STEP_SUMMARY`, as set by the runner. |
| Azure DevOps | `UploadedSummaryFile` | `AGENT_TEMPDIRECTORY` + `/xping/<pid>/Xping.md`. The file name is the section title on the summary tab; the process ID keeps two `check` steps in one job from overwriting each other's file before the agent reads it. |
| GitLab | `CodeQualityFile` | `CI_PROJECT_DIR` + `/xping-code-quality.json`. Artifact paths are relative to the project directory, so the job declares `artifacts:reports:codequality: xping-code-quality.json`. |

- A variable that is unset, empty (or white space only), not an absolute path (`Path.IsPathFullyQualified`), or holds CR, LF or `%` gives `NoSummaryTarget` naming it. The value is used as set, not trimmed. `%` and line breaks would need the logging command's escapes; temp directories never hold them.
- The names are constants on each adapter (`GitLabAdapter.CodeQualityFileName`, `AzureDevOpsAdapter.SummaryFileName`): `Xping.Reporters` can't see the adapters, and the renderers don't need the names.
- The GitLab name is fixed, not an option. `init`'s `xping-check` and `xping-record` jobs declare it (Spec 043 §7.3); a hand-written `.gitlab-ci.yml` copies it from `docs/reference/ci.md` (Spec 043). Spec 057's component installs only and declares no report.

## 5. Markdown summary (GitHub, Azure DevOps)

`SummaryReport.Render(CheckResult, CiProvider)` returns the body. It is Spec 035's body, built by the same code: Spec 035 §4–§8 apply as written (sections, caps, Markdown safety, 60 000-unit budget and truncation, dialects), except:

| Part | Comment (Spec 035) | Summary |
|---|---|---|
| Marker | `<!-- xping:check -->` on line 1 | None. Nothing looks for it. |
| Header, first sentence | ``Head `5d6e7f8` (`agent/refactor-fees`) against `main` `1a2b3c4`.`` | The same, after what was checked: ``Pull request #128 in `acme/shop`.`` The run page isn't the PR, so it names it. Without `pullRequest`, Spec 034 §6.1's event word: ``Push to `acme/shop`.``, ``Scheduled run in `acme/shop`.`` (`in` for every word but `Push`); no `repository`: ``Pull request #128.`` |
| Clean | Written only to update an existing comment | Always written. |
| Error | ``… The job log has the details. Earlier findings in this comment are out of date.`` | The PR sentence above, then ``Invalid input (exit 2) on head `9a8b7c6`. The job log has the details.`` |
| `mode` other than `ci` | Not posted (Spec 035 §3) | Not written (§3). `Render` still renders it, with no PR sentence, as the comment does. |
| Truncation note | ``(comment size limit)`` | ``(summary size limit)`` |

- The repository goes through `MarkdownText.Code` (Spec 035 §7); the PR number is digits.
- **No timing**, as the comment: the result the summary gets has no `posting` stage yet, so a duration would be wrong. The log section has the final one (§7).
- The Azure DevOps dialect (`\n` line breaks) for Azure DevOps; GFM for GitHub. GitLab gets no Markdown: it has no job summary.
- The 60 000 budget is far under GitHub's 1 MiB per step. Azure DevOps documents no limit; 60 000 is what its PR threads take already.

Spec 035 phase 1 builds the body in `CommentReport`. This spec moves the builder to an internal `MarkdownReport.Render(result, provider, MarkdownMedium medium)` with `MarkdownMedium { Comment, Summary }`. `CommentReport.Render` calls it with `Comment` and keeps its bytes: Spec 035's goldens don't change.

### 5.1 Writing

- **GitHub**: append the body to `StepSummaryFile.Path`, after `\n`s added until the file ends in two of them (none when it is empty), so a summary written by an earlier step, with or without a final newline, never runs into ours. Create the file if it is missing.
- **Azure DevOps**: write the body to `UploadedSummaryFile.Path` (creating its directories), then write ``##vso[task.uploadsummary]<path>`` as one line to **stdout**, or to **stderr** when stdout carries a document: no `--output` and a `--format` whose reporter writes one (`json`, and `sarif` once Spec 037 lands; Spec 034 §10). Stdout by default because script steps with `failOnStderr: true` fail on any stderr output, even on a clean run. The line is the reporter's own command: it is written as is, not through `DiagnosticPrinter`, whose `Printable` would break it (§8). The path is checked in §4.

## 6. GitLab Code Quality report

`CodeQualityReport.Write(CheckResult, Stream)` writes a JSON array, one object per finding of `findings[]`, in that order. The format is GitLab's documented Code Quality format (a subset of CodeClimate's).

### 6.1 Fields

```json
[
  {
    "description": "XP001 Assertion removed or weakened: 3 assertions removed: `Assert.Equal(8.93m, breakdown.Tax)` and 2 more.",
    "check_name": "XP001",
    "fingerprint": "xf_7d1c9e2a4b6f8031",
    "severity": "critical",
    "location": { "path": "tests/Billing/FeeCalculatorTests.cs", "lines": { "begin": 42 } }
  }
]
```

| Field | Value |
|---|---|
| `description` | ``<ruleId> <title>: <message>``, through `CodeQualityText.Plain` (§6.3), then `` See <url>.`` (below), appended after `Plain` so the URL keeps no word joiners. |
| `check_name` | `ruleId`. |
| `fingerprint` | The finding `id` (Spec 004 §5). It survives re-runs of the same commit and line moves, so GitLab matches a finding across pipelines. |
| `severity` | §6.2. |
| `location.path` | The primary location's path on head (below). |
| `location.lines.begin` | The span's `line` on a `head` location; else `1`. |

- **Location.** A `head` location gives its `path` and line. A `base` location (a deleted test, a removed line) gives `headPath ?? path` and line 1: a base line number means nothing in head's file. GitLab shows the path even when the file is gone.
- **No location, no entry.** GitLab requires a path. A finding without one (XP005 on a JUnit test without a source file, Spec 004 §4.2) is left out of the report; the log, the comment and the step summary still show it. The rule already falls back to the test's declaration when it can (Spec 032 §9); the reporter reads the result only and can't do better.
- **Suppressed findings are left out.** They are handled, and GitLab has no "suppressed" state. The log and the comment show them, with those added in this change marked.
- No `categories`, `type`, `content` or `other_locations`. GitLab doesn't need them, and `content` would carry the full evidence the widget can't render well.
- The description ends with ``See <url>.``, appended after `CodeQualityText.Plain`, with the rule's `RuleCatalog.HelpUri` (Spec 046 §3.3, §9). The URL comes from the catalog, never the result; a rule not in the catalog gets none. If this spec is built before Spec 046 phase 1, `TODO(spec)` in `CodeQualityReport`, and that phase adds it.

### 6.2 Severity

| Level | Severity |
|---|---|
| `block` | `critical` |
| `warn` | `minor` |
| `info` | `info` |

`major` and `blocker` are not used. `critical` sorts a blocking finding first in the widget; `blocker` reads as "this blocks the merge", which Xping's exit code decides, not the widget.

### 6.3 Description text

The widget shows the description as text, and on some tiers in the diff. It is untrusted: messages quote PR text and names.

`CodeQualityText.Description(ruleId, title, message)` does steps 1 and 2 on each value, joins them, and passes the whole to `CodeQualityText.Plain(string)`, which does steps 1 and 3:

1. Each Cc, Cf, Zl and Zp character becomes U+FFFD (Spec 035 §7 step 1). No line break, bidi control or zero-width character survives.
2. Each value is cut at 200 units with `…` (Spec 035 §2) before it is joined, with `FindingText.Sentence`'s cut, which keeps a code span whole or drops it.
3. U+2060 WORD JOINER after every `@`, `#`, `!`, `~`, `$`, `%`, `&`, `:`, `.` and `-`: Spec 035 §7's full list, applied to the whole text, code spans included. GitLab escapes HTML in the widget, so no backslash or entity is added: they would show. The joiner renders as nothing in plain text, and if a GitLab version renders the description as Markdown, it still breaks mentions, references and autolinks (`https://`, `www.`, `evil.example`).

Code spans keep their backticks, as in the text report (Spec 034 §2). JSON escaping is `Utf8JsonWriter`'s.

### 6.4 GitLab needs a base report

GitLab's MR widget compares the MR's report with the target branch's. With no report on the target branch it shows nothing. Xping's findings are about the diff only, so the right base report is empty:

- `CodeQualityReport.WriteEmpty(Stream)` writes `[]`.
- `record` (Spec 040) writes it to the same `CodeQualityFile` target on GitLab, on every run it accepts. It is a side output there too: a failure is XPD051, and `record`'s exit code doesn't change.
- `init`'s `xping-check` and `xping-record` jobs (Spec 043 §7.3) declare `artifacts:reports:codequality: xping-code-quality.json` with `artifacts:when: always`. A blocked check exits 1, and GitLab uploads artifacts only on success by default.

## 7. Job-log section

### 7.1 When

When `--output` is set, a provider context exists and the result's `mode` is `ci`, the CLI writes the text report to stdout inside the provider's collapsible group, **after** the `--format` reporter, from the same result. Not when that reporter failed (XPD046, exit 2): its result says `Exit 0` or `Exit 1`, and stderr already has the error. Without `--output`, stdout already carries the text report or must carry only the JSON (Spec 034 §10), so there is no section.

After, not as a side reporter, because it is the log's copy of the `--output` file: it needs the final result, with every diagnostic and the `posting` stage in `timing`. It returns no diagnostics (a closed stdout is not an error, Spec 034 §3).

### 7.2 Markers

`LogSection.Write(CheckResult result, CiProvider provider, TextWriter writer, ReportGlyphs glyphs, TimeProvider time)`:

| Provider | Start | End |
|---|---|---|
| GitHub | `::group::<title>` | `::endgroup::` |
| GitLab | `ESC[0Ksection_start:<unix>:xping_report[collapsed=true]` `CR` `ESC[0K<title>` | `ESC[0Ksection_end:<unix>:xping_report` `CR` `ESC[0K` |
| Azure DevOps | `##[group]<title>` | `##[endgroup]` |

- Between the markers: `TextReport.Write(result, writer, glyphs, DiagnosticsForm.Count)` (Spec 034 §10). The diagnostics are on stderr beside it.
- `<unix>` is seconds since the epoch from `time`, taken at start and at end.
- Collapsed on every provider. GitHub and Azure DevOps groups always start collapsed; GitLab's are set to match. The title says what is inside.
- `glyphs` are stdout's (`ConsoleIO.OutputGlyphs`), as for the text report.

### 7.3 Title

``Xping report: <outcome>, <counts>``. `<outcome>`: `blocked`, `passed with warnings`, `passed`, `check failed`. `<counts>`: Spec 034 §6.4's count list from `ReportCounts`, or `no findings`; for `outcome: error`, `invalid input` (exit 2) or `internal error` (exit 70), as Spec 034 §6.4's error row. Examples: ``Xping report: blocked, 3 blocking, 1 warning, 1 suppressed (1 added in this change)``, ``Xping report: passed, no findings``, ``Xping report: check failed, invalid input``. Only the reporter's words and digits: no value from the result reaches a marker line.

## 8. Log commands in values

CI runners act on commands printed to the log. Every log line Xping prints (the text report, the log section, stderr diagnostics, JSON on stdout) can hold untrusted values: test names, paths, branch names, quoted PR text.

| Provider | Command | Where it's matched | Defence |
|---|---|---|---|
| GitHub | `::name::value` | At the start of a line, after leading spaces | A value can start a line: a message after its indent, a diagnostic's path on stderr. `Printable` breaks a leading `::` (below). Values can't start a second line: `Printable` removes line breaks. |
| Azure DevOps | `##vso[…]` | **Anywhere in a line** | `Printable` breaks it (below). |
| Azure DevOps, GitHub (legacy) | `##[…]` | At the start of a line; broken anyway, below | `Printable` breaks it. |
| GitLab | `section_start` / `section_end` | Needs ESC and CR | `Printable` already removes both (Cc). |

**`TerminalText.Printable` gains two rules**, in every charset, `Command` included:

- A `[` directly after `##` or `##vso` (in any case: the agent matches `##vso[` ignoring case), anywhere in the value, becomes `?`. So `##vso[task.setvariable variable=X]1` prints as `##vso?task.setvariable variable=X]1`. The rules run after the character replacements, so a removed control can't hide a command.
- When the value, after leading white space (every `char.IsWhiteSpace` character, U+00A0 and U+3000 included, as the runner's `TrimStart` removes them), starts with `::`, the first `:` becomes `?`. So `::error file=x::forged` prints as `?:error file=x::forged`. Only at the start: `Foo::Bar` and `global::System` keep their colons.

One `?` per rune, as for every other replacement, so widths hold (Spec 034 §2).

- It applies on every provider and locally: goldens don't depend on where they run.
- A hint value that changes this way gets no hint, by Spec 034 §4.3's rule (exact or absent).
- **Every stderr line goes through one printer.** Diagnostic messages quote paths, keys and names, and a PR controls `.xping.yml` and file names. `DiagnosticPrinter` in `Xping.Cli` formats Spec 005 §8's line and passes its file and message through `Printable(…, Unicode)`. `RepoConfig` (which prints config errors as it finds them, Spec 034 §3), the stderr pass before the reporter, `NotImplemented`, `XpingApp.Run`'s internal-error line and its `--verbose` stack trace (one `Printable` per line of `ToString()`), and the verbose logger (`VerboseLoggerProvider`, after its redaction) all write through it, and any new stderr writer does too. (System.CommandLine's parse errors echo only the command line, which the workflow wrote.) Spec 034 §3 is updated.
- **JSON on stdout.** `--format json` without `--output` prints the document to the job log, and the JSON writer doesn't use `Printable`. Spec 007's `CheckResultJson` writes every `#` in a run of two or more `#` inside a string as `\u0023`. The value reads back the same, so the JSON contract doesn't change; `##vso[` and `##[` never appear in the bytes. It applies to files too, so stdout and `--output` stay byte for byte equal. JSON lines start with spaces and `"` or a bracket, never `::`. Spec 037's SARIF writer does the same. Spec 007 §8 is updated.
- **The reporter's own commands** (the group markers of §7.2, the upload line of §5.1) are written as is. They hold only the reporter's words, digits and a path checked in §4.
- Narrow but real: a PR's test code already runs in the test job and can print any command there. The risk is a `check` job separate from the test job (results passed as artifacts), with variables or secrets the test job didn't have.

## 9. Failures

Any failure to write is one **XPD051 `SummaryNotWritten`** (warning). The exit code doesn't change (Spec 007 §11):

- `NoSummaryTarget`: ``CI summary not written: GITHUB_STEP_SUMMARY is not set.`` (the variable's name; ``is not an absolute path`` or ``holds a character the summary can't use`` for the other cases).
- An IO error: ``CI summary not written to <path>: <OS error>.`` The temp file is deleted if it exists.

The message goes through `MessageScrubber` (Spec 007 §12). XPD051 reaches the JSON, the text report and stderr. One per run at most: the reporter writes one target.

`record`'s empty report (§6.4) uses the same code and message.

The log section never adds a diagnostic (§7.1).

## 10. C# API

`Xping.Reporters/Summary`:

```csharp
public static class SummaryReport
{
    public static string Render(CheckResult result, CiProvider provider);   // §5, pure; GitHub and Azure DevOps
}

public static class CodeQualityReport
{
    public static void Write(CheckResult result, Stream stream);   // §6; nothing for outcome error: the caller doesn't call it
    public static void WriteEmpty(Stream stream);                  // §6.4
}

public static class LogSection
{
    public static void Write(CheckResult result, CiProvider provider, TextWriter writer, ReportGlyphs glyphs, TimeProvider time);   // §7
}
```

`SummaryReport.Render` with `CiProvider.GitLab` throws `ArgumentOutOfRangeException`: GitLab has no Markdown summary. `CodeQualityText` and `MarkdownReport` are internal.

`Xping.Providers.Abstractions/Summary`: `SummaryTarget` and its records (§4). `ICiProviderAdapter.ReadSummaryTarget`.

`Xping.Cli/Summary`: `JobSummaryReporter(SummaryTarget target, CiProvider provider, TextWriter stdout, TextWriter stderr, bool stdoutCarriesDocument, MessageScrubber scrubber) : IReporter`, `Name` `"jobSummary"` (Spec 007 §11). The CLI builds it only when a provider context exists. `ReportAsync` returns `[]` when the result's `mode` isn't `ci`, on GitLab when it writes nothing (§3: no `inputs.pullRequest`, or `outcome: error`; no XPD051 then, even without a target), or on success; else one XPD051. `stdoutCarriesDocument` is §5.1's condition, set by the CLI from `--format` and `--output`. `LogSectionWriter(ProviderContext? context, string? outputPath, TextWriter stdout, ReportGlyphs glyphs, TimeProvider time)` writes §7 after the `--format` reporter, under §7.1's three conditions: `Write(result, formatReporterFailed)`. `ResultReporting.ReportAsync` takes it as an optional last argument and calls it after the reporter, with whether the reporter returned an error. Spec 038 builds both and runs them in that order; until then the CLI tests of §13 drive them in that order themselves.

## 11. Goldens (`samples/check-results/`)

- `<name>.summary.md`: every Spec 007 golden with `mode: ci` except `future-*`, and Spec 035's three new ones, rendered for GitHub. `error-config.summary.md` pins the error body. `problem2-hollowed.azure-devops.summary.md` and `hostile-claim.azure-devops.summary.md` for Azure DevOps.
- `<name>.codequality.json`: every golden above whose outcome isn't `error`. A clean one is `[]`.
- `problem2-hollowed.github.log.txt`, `.gitlab.log.txt`, `.azure-devops.log.txt`: the log section with a fixed time (`2026-01-01T00:00:00Z` at start and end).

`samples/code-quality/gitlab-code-quality.schema.json`: GitLab's documented format as a JSON Schema, for the validation test. Its `$comment` names the GitLab docs page it was written from. GitLab publishes no schema of its own; this one is ours and only for tests.

`samples/README.md` gets the rows.

## 12. Decisions

| Question | Decision |
|---|---|
| Markdown summary body | Spec 035's body, same builder, a few differences (§5). One layout to keep right. |
| Clean and error runs | Summary always written; Code Quality `[]` when clean, nothing on error (§3). |
| GitLab path | Fixed `xping-code-quality.json` in `CI_PROJECT_DIR` (§4). No option. |
| Severity | `block` → `critical`, `warn` → `minor`, `info` → `info` (§6.2). |
| Findings without a location | Left out of Code Quality; shown everywhere else (§6.1). |
| Suppressed findings in Code Quality | Left out (§6.1). |
| GitLab base report | `record` writes `[]` on GitLab; `init`'s jobs declare the artifact with `when: always` (§6.4, Spec 043 §7.3). |
| Azure DevOps command stream | stdout, or stderr when stdout must hold only JSON (§5.1). |
| Log section | Only with `--output`, after the `--format` reporter, collapsed on every provider (§7). |
| Log commands in values | `Printable` breaks `##[` and `##vso[` everywhere and a leading `::`; every stderr line goes through one printer (§8). |
| Code Quality outside MRs | Not written: it would pollute the widget's base report (§3). |
| Opting out | None. A summary needs no token and posts nothing. |

## 13. Tests

`Xping.Reporters.Tests/Summary`:

- `EachGoldenHasItsSummaryTwin` (theory over §11's goldens, byte for byte, GitHub and the Azure DevOps twins) / `TheCommentGoldensDoNotChange` (Spec 035's twins after the builder moves)
- `TheSummaryHasNoMarker` / `TheHeaderNamesThePullRequest` (one case per event word, with and without `repository`) / `ACleanSummaryIsWritten` / `TheErrorSummaryDoesNotMentionAComment` / `TruncationNamesTheSummaryLimit` (`oversized`)
- `TheHostileClaimRendersInertInTheSummary` (Spec 035 §7's checks, both dialects)
- `GitLabHasNoMarkdownSummary`

`Xping.Reporters.Tests/CodeQuality`:

- `EachGoldenHasItsCodeQualityTwin` / `EveryReportMatchesGitLabsFormat` (every twin and `[]` against `gitlab-code-quality.schema.json`)
- `TheFingerprintIsTheFindingId` / `ARerunGivesTheSameFingerprints` (the same result built twice, `timing` different: same bytes)
- `SeverityFollowsTheLevel` / `ABaseLocationPointsAtTheHeadPathLine1` / `AFindingWithoutALocationIsLeftOut` / `SuppressedFindingsAreLeftOut` / `TheEmptyReportIsAnEmptyArray`
- `TheHostileClaimIsPlainAndInert` (valid JSON; the description keeps the code span's backticks; no Cc, Zl or Zp, and no Cf but U+2060; every `@` followed by U+2060; no `\` added)
- `DescriptionValuesAreCutAt200`

`Xping.Reporters.Tests/Summary/LogSection`:

- `EachProviderHasItsLogGolden` / `TheTitleHoldsNoResultValue` (a result whose rule title, name and branch hold `::endgroup::` and `##[endgroup]`: the marker lines are unchanged) / `GitLabMarkersUseTheTime` (fake `TimeProvider`)

`Xping.Reporters.Tests/Text` (Spec 034's suite):

- `PrintableBreaksLogCommands` (`##vso[`, `##[` at the start, in the middle, in every charset; `#[` and `##` alone unchanged; widths kept) / `PrintableBreaksALeadingDoubleColon` (`::error::x`, `  ::stop-commands::t`, U+00A0 then `::error::x`; `Foo::Bar` unchanged) / `AHintWithALogCommandHasNoHint`

`Xping.Providers.{GitHub,GitLab,AzureDevOps}.Tests`:

- `TheSummaryTargetComesFromEnv` / `AMissingVariableIsNoTarget` / `ARelativeOrUnusablePathIsNoTarget` (CR, LF, `%`)

`Xping.Cli.IntegrationTests/Summary` (env fixtures from Spec 008, temp directories, fake provider):

- `GitHubAppendsToTheStepSummary` (earlier content kept, with and without a final newline: one empty line between) / `AzureDevOpsWritesTheCommandOnStdout` (`--format text`; stderr empty on a clean run) / `AzureDevOpsWritesTheCommandOnStderrWithJson` (`--format json`: stdout parses as one JSON document; the command is unbroken) / `GitLabWritesTheCodeQualityFile`
- `AnErrorResultWritesNoCodeQualityFile` / `ACleanResultWritesAnEmptyArray`
- `AGitLabForkMrWritesTheReportAndNoComment` (fork MR fixture, no token, `--output`: the Code Quality file and the log section, no HTTP call, no XPD050)
- `TheLogSectionNeedsOutput` (without `--output`: no markers on stdout, on every provider) / `TheLogSectionComesAfterTheFormatReporter` (its timing holds `posting`) / `WithOutputEveryProviderWritesTheLogSection`
- `AnUnwritableSummaryIsXPD051AndKeepsTheExitCode` (a summary directory that can't be created because its parent is a file, on a `block` result: exit 1, XPD051 in the JSON; not a read-only directory, which doesn't stop root or a Windows runner) / `AMissingVariableIsXPD051`
- `TheSummaryShowsTheCommentsXPD050` (comment 403, then the summary: XPD050 is a check note)
- `LocalModeWritesNoSummary` / `LocalModeWritesNoLogSection` (`--local --output` in a CI env) / `NoContextWritesNoSummary`
- `TheLogSectionIsSkippedWhenTheOutputFails` (XPD046, exit 2: no markers on stdout)
- `JsonOnStdoutHoldsNoLogCommand` (a test named `##vso[task.setvariable variable=X]true`: the bytes hold no `##`, the parsed name is unchanged)
- `StderrDiagnosticsAreMadePrintable` (a config key `##vso[task.setvariable variable=X]1` printed by `RepoConfig`, a result file named `::error::x.xml` in an XPD diagnostic, a verbose log line, an internal error whose message holds a newline then `::error::x`: none holds a live command)
- `APushRunWritesNoCodeQualityFile` (GitLab push fixture: no file)
- `ModuleBoundaryTests` unchanged.

## 14. Code changes

| Where | Change |
|---|---|
| `Xping.Reporters/Summary` | `SummaryReport`, `CodeQualityReport`, `CodeQualityText`, `LogSection` (§5–§7). |
| `Xping.Reporters/Comment`, `Xping.Reporters/Markdown` | The body builder moves to internal `MarkdownReport` with `MarkdownMedium` in `Markdown/`, beside the dialects; `CommentReport.Render` calls it (§5). Spec 034 §6.1's event words move to `ReportWords.EventWord`, shared by the text report and the summary header. |
| `Xping.Reporters/Text/TerminalText.cs` | The log-command rules (§8). |
| `Xping.Reporters/Json/CheckResultJson.cs` | `#` runs written as `\u0023` (§8). |
| `Xping.Providers.Abstractions/Summary` | `SummaryTarget` and its records (§4). |
| `Xping.Providers.Abstractions/ICiProviderAdapter.cs` | `ReadSummaryTarget`. |
| `Xping.Providers.GitHub`, `.GitLab`, `.AzureDevOps` | Each adapter's `ReadSummaryTarget` and file-name constant. |
| `Xping.Core/Diagnostics` | XPD051 `SummaryNotWritten` in `DiagnosticCodes`; `docs/reference/diagnostics.md` gets its row. |
| `Xping.Cli/Summary` | `JobSummaryReporter`, `LogSectionWriter` (§10). |
| `Xping.Cli/Hosting`, `XpingApp.cs` | `DiagnosticPrinter`; `RepoConfig`, `NotImplemented`, `XpingApp.Run`'s exception handler and `VerboseLoggerProvider` write stderr through it (§8). |
| `samples/check-results/`, `samples/code-quality/`, `samples/README.md` | §11. |
| `tests/` | §13. |

Spec 038 wires both into `check`; Spec 040 calls `WriteEmpty` from `record`.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- MR comments (Spec 035) and fork relaying on GitHub (Spec 051).
- GitLab's `artifacts:expose_as` HTML link: not planned (Q5).
- SARIF and GitHub code scanning (Spec 037). GitHub check-run annotations.
- The pipeline files that declare the artifacts (`init`'s templates, Spec 043 §7.3; the install wrappers of Specs 056–058 declare none).

## 15. Risks

- **GitLab tiers.** From GitLab's docs (19.x): the MR shows the Code Quality report on every tier (the **Reports** tab on newer versions, the widget on older ones), the pipeline's Code Quality tab needs Premium, and markers in the MR's diff need Ultimate. Spec 049 §16 confirmed the Premium and Ultimate parts on a gitlab.com trial (2026-12-28, check 1), with the base from `record`'s `[]` on `main` and a fork MR's report from the fork's pipeline; Free and self-managed GitLab stay as documented (Spec 049 §13). The log section starts collapsed on gitlab.com (check 2), and the U+2060 in descriptions leaves no reference or mention (check 4).
- **GitLab child pipelines.** A report from `check` in an MR's child pipeline shows on the MR, also when the parent has none (Spec 049 §16, check 9). The child's jobs need a rule matching `$CI_PIPELINE_SOURCE == "parent_pipeline"`, or GitLab refuses the child as empty.
- **No base report, no widget.** If `record` doesn't run on the target branch's merge-base pipeline (skipped, failed before writing), the widget has nothing to compare with and shows no findings. The log and the comment still do. `record` writes `[]` early, before history is pushed, to make this rare. An MR into a branch `record` never runs on (a release branch, a stacked MR) never has a base report; accepted for v1, the log and the comment cover it.
- **The short Code Quality text loses the evidence.** Reviewers open the job log or the comment for it. The rule page link (Spec 046) says what the rule means.
- **Azure DevOps summary rendering** was checked on a real run (Spec 048 §16 check 1, runs 54 and 60): `<details>`, `<summary>` and `<sub>` render in the build summary, and the logging command attaches the file from stderr (`--format json`) as from stdout; two `check` steps give two sections. Other agent versions are not checked. The fallback (drop the HTML in the Azure DevOps dialect) isn't needed. With `--format json`, `failOnStderr: true` fails the step; `docs/reference/ci.md` (Spec 043) says to use `--output` there.
- **GitHub summary rendering** was checked on a real run (Spec 047 §9 check 1, run 48575747285): the report starts as its own block after another step's summary, with and without that summary's final newline, `<details>` folds and no `<sub>` tag shows.
- **The section name on Azure DevOps** comes from the file name (`Xping.md` → "Xping"), confirmed by Spec 048 §16.
- **The word joiner in Code Quality** is invisible but present: someone copying a name out of the widget gets it. The log and the JSON have the clean text.
- **Two `check` runs in one GitLab job** overwrite `xping-code-quality.json`: the last one wins. One `check` per job is supported; `docs/reference/ci.md` (Spec 043) says so. A monorepo with two result sets runs one `check` with both, or two jobs.
- **Two `check` jobs in one GitLab pipeline** each write `xping-code-quality.json` in their own job; GitLab merges the reports. Same finding in both (same ID) shows once.

## 16. Conflicts found while writing this spec

- **The breakdown said a finding without a source line points at the test's declaration.** The reporter reads only the result and can't find a declaration. Spec 032 §9 already falls back to the test change; anything still without a location is left out of Code Quality (§6.1). The breakdown entry is updated.
- **The breakdown said the description links the rule page.** Spec 046 defines the URL (`RuleCatalog.HelpUri`); §6.1 uses it.
- **The breakdown left `block` as `critical` or `major`.** `critical` (§6.2).
- **GitLab's widget needs a base report**, which `check` on MRs alone never makes. `record` writes an empty one (§6.4); the Spec 040 and 057 entries say so. The jobs need `artifacts:when: always`, or a blocked check uploads nothing; Spec 057 then moved the jobs to `init`'s templates (Spec 043 §7.3).
- **Spec 007 §11 runs the `--format` reporter last.** The log section runs after it (§7.1). It is not a reporter and adds no diagnostic, so the JSON still has everything. Spec 007 §11 and Spec 034 §10 say so.
- **Spec 034 §7 left log commands out.** `Printable` now breaks `##[`, `##vso[` and a leading `::`, and every stderr line goes through one printer (§8). Spec 034 §3 and §7 are updated. JSON on stdout was open too; Spec 007's writer now escapes `##` (§8), and Spec 007 §8 says so.
- **The breakdown said the Code Quality report is always written.** Not on an error result and not outside an MR (§3). The breakdown entry is updated.
- **Spec 008 §5 said the `Summary` capability writes Code Quality and the job log in every CI run**, and §8 named a "summary writer". Code Quality is MR-only, the log section needs `--output`, and the member is `ReadSummaryTarget` (§3, §4, §7). Spec 008 is updated.
- **Specs 047 and 048 listed a "summary writer" and "summary upload".** Built here from env (§4); those specs only verify them on real runs. Their entries are updated.

## 17. Implementation phases

On `feat/spec-036-ci-summary`, two phases. Full `check` runs come with Spec 038; `record`'s empty report with Spec 040.

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Rendering | `1-render` | §5 (with the `MarkdownReport` move), §6, §7.2–§7.3, §8's `Printable` rule, §11 | The Reporters tests of §13 | — (Spec 035 phase 1 in `main` [`CommentReport`, `MarkdownText`, the dialects] and Spec 034 [`TextReport`, `ReportCounts`]) |
| 2. Writing | `2-write` | §4, §5.1, §7.1, §9, XPD051, `JobSummaryReporter`, `LogSectionWriter`, the diagnostic printer, §8's JSON `#` escape in `CheckResultJson` | The provider and CLI tests of §13 | 1 (Spec 008's adapters and `ProviderContext`) |
