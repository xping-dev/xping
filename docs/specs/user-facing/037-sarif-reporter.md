---
spec: "037"
status: in-progress
depends_on: ["004", "007", "019", "034", "035", "046"]
---

# Spec 037: SARIF Reporter

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-037-sarif-reporter) (pre-spec §4, §9; Q19). This file says exactly what to build.
> Contract: the SARIF log `--format sarif` writes (§4–§8). Code: `SarifLog` and `SarifReporter` in `Xping.Reporters/Sarif`; `ReporterFactory` returns `SarifReporter` for `Sarif`. A hand-written page, `docs/reference/sarif.md`, says how to upload the log (§10).
> One new option, `record --sarif <file>` (§10; Spec 040 wires it), and one new diagnostic, XPD052 `SarifBaselineNotWritten` (warning). No new exit code, config key or package in a shipped project. The JSON contract is Spec 007's and doesn't change.

## 1. Summary

`xping check --format sarif` writes one SARIF 2.1.0 log for code-scanning UIs: GitHub code scanning and GitLab's vulnerability report (Ultimate). It is a secondary output: the PR comment and the CI summary are what reviewers read (pre-spec §9). The log is built from the `CheckResult` (Spec 007) and nothing else.

The CLI never uploads it. The workflow does, with the provider's own step: `github/codeql-action/upload-sarif` on GitHub, `artifacts:reports:sarif` on GitLab. So Xping makes no new call and needs no new token.

Rules of thumb, as Spec 034: **the reporter reads the result and nothing else**, so the same result gives the same bytes. **Text is derived, never new.** **Untrusted text stays inert** in every field a viewer may show (§7).

## 2. Conventions

As Spec 034 §2 and Spec 007 §8. Also:

| Topic | Rule |
|---|---|
| JSON | `Utf8JsonWriter`, two-space indent, `\n` line ends, a final `\n`, UTF-8 without BOM, properties in the order of §4–§8. Absent values are left out, never `null`. Same encoder as `CheckResultJson` (`UnsafeRelaxedJsonEscaping`). |
| `##` | Every `#` in a run of two or more inside a string is written as `\u0023`, as `CheckResultJson` does (Spec 036 §8). The helper moves to an internal `LogSafeJson` in `Xping.Reporters/Json` that both writers call. |
| Columns | UTF-16 code units (Spec 003 §2), written as `columnKind: "utf16CodeUnits"`. |
| Deterministic | No time, no run ID, no machine value. Two runs over the same inputs differ only in `semanticVersion`. |

## 3. Destinations

`--format sarif` uses Spec 034 §3's destinations as `json` does:

- **Stdout**: UTF-8 bytes on the stdout stream, after flushing the writer. Stdout then carries only the log. Spec 036 §5.1 sends Azure DevOps's upload command to stderr in this case (its `stdoutCarriesDocument` must be true for `sarif`, §15), and Spec 034 §10 writes no log section without `--output`.
- **`--output <file>`**: atomic write, missing directories created. A failure is `XPD046 OutputUnwritable`, exit 2 (Spec 034 §3).
- Diagnostics still go to stderr (Spec 007 §7).

`docs/reference/sarif.md` recommends `--output`: the job log then gets Spec 036's log section, and the SARIF file is what the upload step reads.

## 4. Log

```json
{
  "$schema": "https://json.schemastore.org/sarif-2.1.0.json",
  "version": "2.1.0",
  "runs": [
    {
      "tool": { "driver": { … } },
      "invocations": [ { … } ],
      "originalUriBaseIds": { "SRCROOT": { "description": { "text": "The repository root." } } },
      "columnKind": "utf16CodeUnits",
      "results": [ … ]
    }
  ]
}
```

- One run. `originalUriBaseIds.SRCROOT` has no `uri`: the runner's path must never be written (Spec 007 §2). Every `artifactLocation` is repo-relative with `uriBaseId: "SRCROOT"`. GitHub reads relative URIs from the repository root.
- No `automationDetails`. GitHub tells analyses apart by tool name, so Xping never replaces CodeQL's alerts. A repository that runs two `check`s sets `category` on the upload step (§10).
- No `versionControlProvenance`: the result holds no repository URI.

## 5. Tool

```json
"driver": {
  "name": "xping",
  "organization": "Xping",
  "semanticVersion": "0.4.0+abc1234",
  "informationUri": "https://github.com/xping-dev/xping",
  "rules": [ … ]
}
```

- `semanticVersion` is `producer.version` (already SemVer 2.0). No `version`: GitHub ignores it when `semanticVersion` is set, and GitLab reads either.
- `informationUri` is the repository's URL (not Spec 035's feedback URL, which is its discussions page).

### 5.1 Rules

Every descriptor of `RuleCatalog.All`, in ID order, so `ruleIndex` is the same for a rule in every log:

```json
{
  "id": "XP001",
  "name": "assertion-removed",
  "shortDescription": { "text": "Assertion removed or weakened" },
  "fullDescription": { "text": "A test checks less than before: an assertion was removed, made weaker or looser, or moved where its failure is caught." },
  "help": {
    "text": "A test checks less than before: … Suppress with an `xping:ignore XP001: <reason>` comment on the test while it exists, or a `suppressions` entry in .xping.yml (`test` for a test, `path` for a file).",
    "markdown": "<the guide's Why it matters and How to fix, then the same suppression sentence>"
  },
  "helpUri": "https://docs.xping.io/reference/rules/xp001.html",
  "defaultConfiguration": { "level": "warning" },
  "properties": { "tags": [ "weakening" ] }
}
```

| Field | Value |
|---|---|
| `id` | Rule ID. |
| `name` | Slug (Q19). |
| `shortDescription.text` | `title`. |
| `fullDescription.text` | The descriptor's `Summary` (Spec 046 §3.1). |
| `help.text` | `Summary`, a space, then how to suppress the rule, with its ID. Most rules: the sentence above. It names the inline form for a test that exists and the `path` form for a file, so it holds for a deleted test and for XP009 on a snapshot file too (Spec 019 §6.1). Rules whose descriptor has `InlineSuppressible: false` (XP005, XP010; Spec 046 §3.1): ``Suppress with a `suppressions` entry in .xping.yml (`<key>`).`` without the inline form, which only gives XPD032 there; `<key>` is `test` or `path` from the descriptor's `SuggestedSuppressionKey`. |
| `defaultConfiguration.level` | The descriptor's default level, mapped by §6.2. |
| `properties.tags` | `[category]`, the camelCase value Spec 007 writes. One tag: GitHub shows up to 10, GitLab reads up to 10. |

- `help.markdown`: the guide's "Why it matters" and "How to fix" sections (`RuleGuides.Section`, Spec 046 §3.4), each under its own `## ` heading, then the suppression sentence, separated by empty lines. Code scanning shows it next to the alert, offline. Rule fields are catalog text and get no §7 processing.
- `helpUri`: `RuleCatalog.HelpUri` (Spec 046 §3.3).
- These come from Spec 046 phase 1, which this spec waits for (§18).
- A finding whose rule isn't in the catalog can't come from `check` (`CheckResults.Build` throws). The writer still never throws on one: it appends a rule after the catalog's, with `id`, `name` = `slug`, `shortDescription` and `fullDescription` = `title`, the most-rules help sentence, and no `help.markdown` or `helpUri`, in first-seen order.

## 6. Results

One result per item of `findings[]`, then one per item of `suppressed[]`, each list in its own order (Spec 004 §5.1). A finding without a location is left out (§6.4).

```json
{
  "ruleId": "XP001",
  "ruleIndex": 0,
  "level": "error",
  "message": {
    "text": "3 assertions removed: `Assert.Equal(8.93m, breakdown.Tax)` and 2 more.",
    "markdown": "3 assertions removed: `Assert.Equal(8.93m, breakdown.Tax)` and 2 more\\.\n\n- Assertions that can fail: 4 → 1\\.\n- Assertion removed: `Assert.Equal(8.93m, breakdown.Tax)`\\."
  },
  "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "tests/Billing/FeeCalculatorTests.cs", "uriBaseId": "SRCROOT" }, "region": { "startLine": 42, "startColumn": 5 } } } ],
  "partialFingerprints": { "primaryLocationLineHash": "xf_7d1c9e2a4b6f8031", "xpingFindingId/v1": "xf_7d1c9e2a4b6f8031" }
}
```

(Markdown escapes shown as Spec 035 §7 writes them; the goldens fix the exact bytes.)

### 6.1 Fields

| Field | Value |
|---|---|
| `ruleId`, `ruleIndex` | The rule ID and its index in `rules`. |
| `level` | §6.2. A suppressed finding is always `note`, whatever level it would have had: GitHub fails its code-scanning check on a new `error` alert, and a suppressed finding must never fail anything (Spec 007 §6). The would-be level stays in the JSON. |
| `message.text` | `message`, made plain by §7. |
| `message.markdown` | `MarkdownText.Inline(message)` (Spec 035 §7), then an empty line and one `- ` item per evidence item with a non-empty `text`, through `MarkdownText.Inline`, in the result's order. |
| `locations` | The primary location (§6.3), one item. |
| `relatedLocations` | Every other location, mapped the same way, with `id` 1, 2, … Absent when there is none. |
| `partialFingerprints` | `primaryLocationLineHash` and `xpingFindingId/v1`, both the finding ID (Spec 004 §5). |
| `suppressions` | §6.5, suppressed findings only. |

- **Fingerprints.** GitHub matches alerts across runs only by `primaryLocationLineHash`, an opaque string; `upload-sarif` computes one from the line's content only when it is absent. Xping writes the finding ID there. It survives line moves, and it keeps apart findings that share a location: three deleted tests in one file all point at its line 1 (§6.3), and a line hash would merge them into one alert. `xpingFindingId/v1` carries the same ID under Xping's own name for other consumers. GitLab builds its own identity from rule and location and ignores both (§16).
- No `rank`, `properties.security-severity` or `precision`. These are not security findings; a security severity would put them in the security overview and, on GitLab, raise their severity by a number Xping can't justify.
- No `properties` on a result. The JSON has `confidence`, `historyConfidence` and the evidence `data` for agents.

### 6.2 Level

| Xping | SARIF `level` | GitHub shows | GitLab severity |
|---|---|---|---|
| `block` | `error` | Error | High |
| `warn` | `warning` | Warning | Medium |
| `info` | `note` | Note | Low |

`error` never becomes GitLab's Critical, which needs `rank` ≥ 90. That's intended: Xping's exit code decides what blocks, not the code-scanning UI.

### 6.3 Locations

A location of the result (Spec 007 §4.2) maps to a `physicalLocation`:

| Location | `artifactLocation.uri` | `region` | `message` |
|---|---|---|---|
| `head`, with a span | `path` | §6.3.1 | — |
| `head`, no span | `path` | `{ startLine: 1 }` | — |
| `base` | `headPath ?? path` | `{ startLine: 1 }` | ``On base at line <n>.`` with the span's `line`; none without a span |

- **Head path, line 1 for base.** A base line number means nothing in head's file, and GitHub shows a result only on a file that exists at the analysed commit. This is Spec 036 §6.1's rule for Code Quality, so both UIs point at the same place. A deleted file still won't show on GitHub; the log, comment and summary show it.
- **Line 1 without a span.** GitHub requires a `startLine`, and GitLab merges results of one rule in one file that have no region. A file-level finding (XP010 without a line) points at line 1.
- **URIs.** The path is percent-encoded per RFC 3986, segment by segment: every byte of the UTF-8 form that isn't an unreserved character (`A–Z a–z 0–9 - . _ ~`) or a sub-delim (`! $ & ' ( ) * + , ; =`) becomes `%XX`, and `/` stays. `:` and `@` are encoded too: a first segment with `:` would read as a scheme (RFC 3986 §4.2). So `tests/My Tests/#1.cs` is `tests/My%20Tests/%231.cs` and `ab:c/T.cs` is `ab%3Ac/T.cs`. A location path is repo-relative (Spec 004 §2), so it never starts with `/`.

#### 6.3.1 Region

- **The primary location is one line**: `startLine` and `startColumn` from the span's start, no end, which SARIF reads as "to the end of that line". GitHub annotates a PR only when every line of an alert is added or edited. A test's span covers the whole test, and an agent usually edits one line in it, so a full-span alert would almost never show on the diff. One line shows whenever the test's first line changed; otherwise the alert is in the list (§16). The JSON keeps the full span.
- **Related locations keep the full span.** Spec 004's span (1-based, end exclusive, UTF-16 columns) is SARIF's region model with the same meaning, so `line`, `column`, `endLine`, `endColumn` become `startLine`, `startColumn`, `endLine`, `endColumn` as they are, with one exception:

  - **An end at column 1 of a later line** (`endColumn: 1`, `endLine > line`), which is how Spec 004 writes a whole line (`FindingLocation.FromSession`) or a block that ends with its last line break, is written as `endLine - 1` with no `endColumn`: SARIF's "to the end of that line". Otherwise GitHub would count the next line as part of the alert and hide it on a PR when that line isn't in the diff.

### 6.4 Findings without a location

Left out, as in Code Quality (Spec 036 §6.1). GitHub doesn't show a result without a location, and GitLab doesn't ingest one: it counts toward GitLab's drop rate, and a report where more than half the results are dropped fails as a whole. XP005 on a JUnit test without a source file is the usual case. The comment, the summary, the text report and the JSON still show it.

### 6.5 Suppressions

A suppressed finding (Spec 007 §4.3) gets one suppression:

```json
"suppressions": [ { "kind": "inSource", "status": "accepted", "justification": "rewritten in #412", "location": { "physicalLocation": { "artifactLocation": { "uri": "tests/Billing/FeeCalculatorTests.cs", "uriBaseId": "SRCROOT" }, "region": { "startLine": 85 } } } } ]
```

| Field | Value |
|---|---|
| `kind` | `inSource` for `source: inline`, `external` for `config` (and for an absent `source`, a read value Spec 007 §9 allows). |
| `status` | `underReview` when `addedInChange: true`, else `accepted`. |
| `justification` | `reason`, made plain by §7. |
| `location` | `file` and `line` as a physical location (`.xping.yml` for config). |

- **Added in this change is `underReview`.** A suppression the PR adds is how an agent would silence Xping (Spec 019 risk). SARIF's `underReview` means the suppression isn't settled; GitLab still ingests a result whose suppressions are all `underReview` or `rejected`, and skips one whose suppression is `accepted`. So a new suppression stays visible in the vulnerability report until it is on the default branch.
- GitHub's handling of `suppressions` isn't documented. The dry run (§10) records what it does; the log is correct SARIF either way.

## 7. Text safety

Every string from the result is untrusted (Spec 035 §7). A code-scanning UI may show it as text, as Markdown, or in a PR annotation.

- **Plain fields** (`message.text`, notification messages, and `justification` for step 1; a location's `message.text` holds only the reporter's words and a number), by `SarifText.Plain`:
  1. Each Cc, Cf, Zl and Zp character becomes U+FFFD, as `CodeQualityText.Plain` step 1 (Spec 036 §6.3). No line break, bidi control or zero-width character survives.
  2. `\` becomes `\\`, `[` becomes `\[` and `]` becomes `\]`, everywhere, code spans included.
  3. `{` becomes `{{` and `}` becomes `}}` (SARIF 2.1.0 §3.11.5: braces in a message string are doubled, so a consumer that formats placeholders doesn't read `{0}` in a test name as one). SARIF reads `[text](target)` in a plain-text message as an embedded link (SARIF 2.1.0 §3.11.6) and GitHub renders it; backticks mean nothing in plain text. With the brackets escaped, a consumer shows them as literal brackets and makes no link. Steps 2 and 3 apply to messages only: `justification` and an unknown rule's `name` are plain strings SARIF never parses for links, so it gets step 1 only, and a reason with `[#412]` reads as written.

  Code spans keep their backticks, as in the text report and Code Quality. No cut: values are already at most 200 code units (Spec 004 §4.3), reasons at most 500, and GitHub's and GitLab's limits are higher (§9).
- **No word joiners in plain fields.** GitHub and GitLab show `message.text` as text, and SARIF viewers in editors copy it. A joiner there would break search and paste for a risk neither UI has. This differs from Code Quality, whose description GitLab may render as Markdown.
- **`message.markdown`** goes through `MarkdownText.Inline` (Spec 035 §7), then step 3 (braces doubled): code spans stay code, everything else is escaped, and mentions, references and autolinks get U+2060. Any viewer that renders it shows the same inert text as the PR comment.
- **Rule fields** hold only catalog text, or for an unknown rule the finding's `slug` (step 1 only) and `title` (steps 1–3).
- **Diagnostics** (§8) are made plain the same way.
- **`##`** is written as `\u0023\u0023` (§2), so a log on stdout holds no Azure DevOps command.

The `hostile-claim` finding (Spec 034 §9): `message.text` is its message as in the JSON with brackets escaped (`\[x\](http://…)`), with the code span holding `<script>`, `@team` and `**bold**` and its backticks, and no unescaped `[` or `]`; `message.markdown` holds the same span as one code span, and no `<script`, `](` or `@t` outside it.

## 8. Invocation

```json
"invocations": [
  {
    "executionSuccessful": true,
    "toolExecutionNotifications": [
      { "level": "warning", "message": { "text": "XPD030 XP001 failed (InvalidOperationException); its findings are left out." } }
    ]
  }
]
```

- `executionSuccessful`: `false` when `outcome` is `error`, else `true`. A `block` outcome is a successful run that found problems.
- `toolExecutionNotifications`: one per item of `diagnostics[]`, in its order. No `descriptor`: it would point into `tool.driver.notifications`, which Xping doesn't list; the code leads the text instead. `level` maps `error` → `error`, `warning` → `warning`, `info` → `note`; `message.text` is Spec 034 §6.5's file form: ``XPD009 .xping.yml:3:3: <message>``, with file, line and column as far as the diagnostic has them, else ``XPD030 <message>``; the message is (already scrubbed by the builder, Spec 007 §12), made plain (§7). No `locations`: a diagnostic's `file` isn't always a repo path (XPD012's `<base-sha>:.xping.yml`, a file outside the repo written by name only, Spec 007 §2), and a wrong URI would point a viewer at the wrong file. Absent when there are no diagnostics.
- **An error result has no `results`.** SARIF reads an absent `results` as "the tool couldn't tell whether there are any", and an empty array as "none". Uploading `[]` would close every open Xping alert on GitHub for a run that checked nothing. With `results` absent, an upload can't do that. §10 also tells the workflow not to upload after exit 2 or 70.

An error log is Spec 007 §7's: `executionSuccessful: false` and the diagnostics as notifications. Spec 007 §7 is updated to say `results` is absent.

## 9. Size

No cap. `check` writes a few findings per test changed; the largest realistic case is a few hundred XP008 notes (Spec 033 §14). GitHub takes 25 000 results per run (shows 5 000) and 10 MB gzipped; GitLab takes 5 000 results per run and 10 MB. Texts are under both limits (GitLab cuts `message.text` at 2 048, GitHub's rule names at 255). A larger log is cut by the provider with a warning, never refused for size by Xping. If Spec 065 finds real PRs near these limits, a cap is added then.

## 10. Uploading (`docs/reference/sarif.md`)

A hand-written page in `docs/reference/`, as `exit-codes.md`. It stays hand-written: it is steps and a dry-run record, not facts in code (Spec 046 §2). It says:

- **GitHub.** Run `check --format sarif --output xping.sarif`, then `github/codeql-action/upload-sarif` with `sarif_file: xping.sarif`. The job's `permissions` list `contents: read` (a job-level block drops everything unlisted, and checkout needs it), `security-events: write`, and `actions: read` on a private repository (`upload-sarif` reads the workflow run); that token belongs to the workflow, and the upload is GitHub's own API (AGENTS.md hard rule holds: Xping calls nothing). Code scanning on a private repository needs GitHub Code Security. Fork PRs get a read-only token, so the upload fails there; the step uses `if:` to skip forks, and the summary covers them (Q8).
- **Upload only after exit 0 or 1.** The snippet keeps `check`'s exit code in a step output, runs the upload when it is 0 or 1, and fails the job afterwards when it was 1. So a block still fails the job, and an error log is never uploaded (§8).
- **GitLab.** Ultimate only. The job declares `artifacts:reports:sarif: xping.sarif`. GitLab ingests a SARIF report only from a job that **succeeds**, and a blocked `check` exits 1. The page shows a separate job that maps exit 1 to 0 for this report only, next to the gating `check` job. Code Quality (Spec 036) stays the MR widget's source on every tier.
- **Azure DevOps.** No built-in viewer. The page says the file is plain SARIF 2.1.0 and links nothing; Advanced Security for Azure DevOps is out of scope (§15).
- **Dry run.** A "Verified" section records one real upload per provider made while building this spec: the date, the `upload-sarif` (or GitLab) version, the `problem2-hollowed` and `hostile-claim` logs, and a log for a test file whose path holds a space and `#` (how each provider resolves the percent-encoded URI), the permissions used (public and private repository), whether each was accepted, whether the hostile log shows any link, how suppressions (`accepted` and `underReview`) and the error log were treated, and whether `message.markdown` is rendered. A finding that contradicts §6.5 or §8 updates this spec in the same PR.

**Default-branch baseline.** GitHub and GitLab compare a PR's analysis with the target branch's. Without one, GitHub's code-scanning check warns that the base has no analysis, and GitLab's MR security widget has nothing to compare with. Xping's findings are about the diff only, so the right baseline is empty, as for Code Quality (Spec 036 §6.4). `SarifLog.WriteEmpty(ProducerInfo, Stream)` writes the same log (`record` passes the `ProducerInfo` it builds as `check` does, Spec 007 §3.1) with `results: []` and no notifications. `record --sarif <file>` (Spec 040) writes it on every run it accepts, as a side output: a failure is **XPD052 `SarifBaselineNotWritten`** (warning, ``SARIF baseline not written to <path>: <OS error>.``, scrubbed), and `record`'s exit code doesn't change. Not XPD051: that is the CI summary, one per run, and `record` on GitLab can fail both. The page's default-branch job uploads that file with the same step and `category` as the PR job. The dry run records what each provider shows on a PR with and without it.

The GitHub Action (Spec 056) and the GitLab component (Spec 057) don't upload SARIF: no logic in wrappers (pre-spec §9), and the upload step needs a permission the user grants. Their entries say so.

## 11. Goldens (`samples/check-results/`)

- `<name>.sarif`: every golden in `samples/check-results/` except `future-*` and `batch` (`analyze` writes no SARIF, §12), `hostile-claim` included. `error-config.sarif` pins the error log (no `results`, `executionSuccessful: false`).
- `samples/sarif/sarif-schema-2.1.0.json`: the SARIF 2.1.0 JSON Schema, copied from `microsoft/sarif-sdk` (MIT) with its `$comment` naming the source and commit. For tests only; never shipped. Phase 1 was built without network access, so the file is for now a hand-written subset (every object and property Xping writes, closed with `additionalProperties: false` as the official schema closes them, with its constraints), marked `TODO(spec 037 §11)` in its `$comment`; swapping in the official copy needs no code change.

`samples/README.md` gets the rows.

## 12. C# API

`Xping.Reporters/Sarif`:

```csharp
public static class SarifLog
{
    public const string SchemaUri = "https://json.schemastore.org/sarif-2.1.0.json";
    public const string InformationUri = "https://github.com/xping-dev/xping";
    public static void Write(CheckResult result, Stream stream);   // §4–§9, pure
    public static void WriteEmpty(ProducerInfo producer, Stream stream);   // §10's baseline: no results, no notifications
}

public sealed class SarifReporter(ReportDestination destination, MessageScrubber scrubber) : IReporter;   // Name "sarif"
```

- `SarifReporter` writes through the destination as `JsonReporter` does (Spec 034 §3): bytes to the stream, or the atomic file write with XPD046.
- `ReporterFactory.Create(ReportFormat.Sarif, …)` returns `SarifReporter`. The text fallback and Spec 034's `SarifFallsBackToText` test go.
- Internal: `SarifText.Plain(string)` (§7), `SarifUris.Encode(string)` (§6.3), `LogSafeJson` (§2, moved out of `CheckResultJson`).
- `--format sarif` already parses (`CheckCommand`). `analyze` gets no `sarif` (Spec 027 §3).

## 13. Decisions

| Question | Decision |
|---|---|
| Who uploads | The workflow, with the provider's own step. The CLI writes a file (§1, §10). |
| Rule list | The whole catalog, in ID order (§5.1). |
| Rule metadata | `title` for `shortDescription`, Spec 046's `Summary` for `fullDescription`, its guide for `help.markdown`, `HelpUri` for `helpUri` (§5.1). |
| Level | `block` → `error`, `warn` → `warning`, `info` → `note`; suppressed always `note`; no security severity (§6.1, §6.2). |
| Fingerprint | The finding ID as `primaryLocationLineHash` and `xpingFindingId/v1` (§6.1). |
| Base locations, no span | Head path, line 1, as Code Quality (§6.3). |
| Region | Primary: the span's first line only, so PR annotations can show; related: the full span, a whole-line span ending on its own line (§6.3.1). |
| Findings without a location | Left out (§6.4). |
| Suppressions | One per suppressed finding; `underReview` when added in this change (§6.5). |
| Plain text | Controls replaced, brackets and backslashes escaped (no embedded links), no word joiners; Markdown through `MarkdownText.Inline` (§7). |
| Diagnostic locations | None; file and line go in the notification text (§8). |
| Error result | `executionSuccessful: false`, no `results`, diagnostics as notifications (§8). |
| Size | No cap (§9). |
| Base-branch analysis | An empty log from `record --sarif` (§10), as Code Quality's `[]`. |

## 14. Tests

`Xping.Reporters.Tests/Sarif`:

- `EachGoldenHasItsSarifTwin` (byte for byte) / `EveryLogMatchesTheSarifSchema` (every twin against `sarif-schema-2.1.0.json` with JsonSchema.Net)
- `EveryLogMeetsGitHubsRequirements` (every rule has `shortDescription`, `fullDescription`, `help.text`; every result has `ruleId`, `message.text`, a location with `uri` and `region.startLine`, and `partialFingerprints`)
- `TheRulesAreTheCatalogInOrder` (ids, slugs as `name`, category as the one tag, default levels) / `AnUnknownRuleIsAppended` / `RuleIndexPointsAtTheRule`
- `LevelFollowsThePolicyLevel` / `ASuppressedFindingIsANote` (a suppressed `block` finding)
- `TheFingerprintIsTheFindingId` / `ARerunGivesTheSameBytes` (timing different)
- `ThePrimaryRegionIsOneLine` / `ARelatedSpanIsWrittenAsIs` / `AWholeLineSpanEndsOnItsOwnLine` (Spec 004's session span, as a related location) / `ASpanlessLocationIsLine1` / `ABaseLocationPointsAtTheHeadPathLine1` (with the base-line message) / `OtherLocationsAreRelated` / `AFindingWithoutALocationIsLeftOut`
- `PathsArePercentEncoded` (space, `#`, `%`, `?`, `ü`, `:` in the first segment; a sub-delim kept)
- `InlineSuppressionsAreInSource` / `ConfigSuppressionsAreExternal` / `ASuppressionAddedInThisChangeIsUnderReview`
- `TheHostileClaimIsInert` (valid JSON; §7's checks on `message.text` and `message.markdown`; no Cc, Zl, Zp or Cf in plain fields; no `[` or `]` in `message.text` without a `\` before it)
- `PlainTextEscapesBrackets` (`[x](1)` in a test name and a diagnostic: written `\[x\](1)`; a `\` doubled) / `AJustificationKeepsItsBrackets`
- `Xp005AndXp010HelpOffersOnlyConfig`
- `PlainFieldsReplaceControls` (ESC, U+202E, U+2028 in a message, a reason and a diagnostic: each U+FFFD)
- `NoLogCommandInTheBytes` (a test named `##vso[task.setvariable variable=X]true`: no `##` in the bytes; the parsed text is unchanged)
- `AnErrorLogHasNoResults` / `DiagnosticsAreNotifications` (level map; code, file, line and column in the text; no descriptor; no location, XPD012's `<sha>:.xping.yml` included) / `NoDiagnosticsNoNotifications`
- `TheMarkdownListsTheEvidence` (empty `text` left out)
- `BracesAreDoubledInMessages` (a test named `Theory(x: {0})`: `{{0}}` in `message.text` and `message.markdown`; a reason keeps `{0}`)
- `TheEmptyLogHasAnEmptyResultsArray` (valid against the schema; `executionSuccessful: true`; the same rules)

`Xping.Reporters.Tests/Destinations`: `SarifGoesToStdoutAsBytes` / `SarifToAnUnwritableOutputIsXPD046`.

`Xping.Cli.IntegrationTests`: `CheckWithFormatSarifWritesOneLog` (stdout parses as one SARIF log, diagnostics on stderr) / `AzureDevOpsSendsItsCommandToStderrWithSarif` (Spec 036 §5.1's rule, once Spec 036 phase 2 is in `main`).

## 15. Code changes

| Where | Change |
|---|---|
| `Xping.Reporters/Sarif` | `SarifLog`, `SarifReporter`, `SarifText`, `SarifUris`. |
| `Xping.Reporters/Json` | `LogSafeJson` moved out of `CheckResultJson`; both writers call it. |
| `Xping.Reporters/ReporterFactory.cs` | `Sarif` → `SarifReporter`. |
| `Xping.Core/Diagnostics` | XPD052 `SarifBaselineNotWritten` in `DiagnosticCodes`; `docs/reference/diagnostics.md` gets its row. Spec 040 raises it. |
| `Xping.Cli` (Spec 036's `stdoutCarriesDocument`) | True for `sarif` as for `json` without `--output`, so Azure DevOps's upload command goes to stderr (§3). Only if Spec 036 phase 2 is already in `main`; otherwise Spec 036 does it (§18). Built as `JobSummaryReporter.StdoutCarriesDocument(format, outputPath)`, the one place the rule lives; Spec 038 passes it when it wires the reporter into `check`. |
| `docs/reference/sarif.md` | §10. |
| `samples/check-results/`, `samples/sarif/`, `samples/README.md` | §11. |
| `tests/` | §14; Spec 034's `SarifFallsBackToText` deleted. |

`Xping.Reporters.Tests` references `JsonSchema.Net` (already in `Directory.Packages.props`) if it doesn't yet. No shipped project gains a package.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, and §10's dry run is recorded. Phase 1 couldn't make real uploads (no network); `docs/reference/sarif.md`'s "Verified" section is marked `TODO(spec 037 §10)` until a person records them, and the spec stays open until then.

### Out of scope

- Uploading from the CLI, the Action or the GitLab component (§10).
- GitHub check-run annotations (Spec 035 decided: comment only).
- Advanced Security for Azure DevOps and other SARIF viewers.
- The rule pages themselves (Spec 046).
- `--format sarif` for `analyze`.

## 16. Risks

- **Error logs on GitHub.** A workflow that uploads after every run would upload an error log. With `results` absent GitHub can't read it as "no alerts", but it may refuse the upload and fail the step. The dry run records which; the snippet in §10 avoids it either way.
- **GitLab ingests only from a succeeded job.** A blocked `check` exits 1, so the gating job's report is never processed. The separate job (§10) costs a second `check` run. Accepted: SARIF on GitLab is Ultimate-only and secondary; Code Quality covers every tier.
- **GitHub may not treat `primaryLocationLineHash` as opaque.** Its docs describe the key, not its format. If the dry run shows GitHub rejecting or recomputing it, the writer leaves it out, `upload-sarif` computes its line hash, and the line-1 merge (§6.1) becomes a known limit.
- **GitLab merges findings that share a location.** It keys on rule plus `file:startLine:endLine`, so three deleted tests in one file are one vulnerability there. Accepted: GitLab's SARIF is Ultimate-only; Code Quality, keyed on the finding ID, shows each.
- **Deleted files don't show on GitHub** (§6.3). The other outputs show them.
- **PR annotations only for changed lines.** GitHub shows an alert on a PR only when all its lines are added or edited. With a one-line region (§6.3.1) that is the test's first line; a finding whose first line didn't change (XP001 on one edited assertion) shows in the alert list and the PR's code-scanning check, not on the diff. Pointing at the changed line instead needs a rule-specific location; Spec 004's evidence spans could give one later. Accepted for a secondary output: the comment shows every finding.

## 17. Conflicts found while writing this spec

- **The breakdown made Spec 046 a dependency** for rule metadata. Spec 046 isn't written and the catalog has no descriptions yet; GitHub's required fields are filled from `title` and a suppression sentence (§5.1), with `TODO(spec)` for 046. Dependency kept as "enriches", not "blocks"; the breakdown entry says so. Spec 046 has since defined the fields (§5.1 uses them).
- **Spec 007 §7 said the error log has the diagnostics as notifications** but not what `results` holds. It is absent (§8); Spec 007 §7 is updated.
- **Specs 047, 056 and 057 didn't say who uploads SARIF.** The workflow does (§10). Spec 056's and 057's entries say the wrappers don't.
- **No base-branch analysis existed for code scanning.** `record --sarif` writes an empty one (§10); the Spec 040 entry says so. Spec 019 §3 gains `InlineUnreachableRuleIds` (built in its phase 2) for the rule help (§5.1).
- **The breakdown's acceptance said "a dry run doc".** It is §10's "Verified" section in `docs/reference/sarif.md`.

## 18. Implementation phases

One phase on `feat/spec-037-sarif-reporter`. It starts when these are in `main`:

- Spec 007 (model, writer with the `##` rule, `IReporter`) and Spec 034 (`ReportDestination`, `ReporterFactory`, `JsonReporter`, the goldens and `hostile-claim`).
- Spec 035 phase 1 for `MarkdownText`.
- Spec 019 phase 2 for `PolicyEngine.InlineUnreachableRuleIds`, and Spec 046 phase 1 for `Summary`, `InlineSuppressible`, `SuggestedSuppressionKey`, the guides and `HelpUri` (§5.1).
- Not Spec 036: `CodeQualityText` isn't reused (`SarifText.Plain` is the same first step, three lines). Whichever of 036 and 037 lands second makes `stdoutCarriesDocument` true for `sarif` and adds `AzureDevOpsSendsItsCommandToStderrWithSarif`.

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. SARIF | `1-sarif` | §3–§12 and §15 | All of §14 | — (the specs listed above in `main`) |
