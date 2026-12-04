---
spec: "087"
status: draft
depends_on: ["004", "005", "006", "026", "040", "041", "043", "046", "083", "084"]
---

# Spec 087: README badge

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-087-readme-badge). This file says exactly what to build.
> Contract: what the badge counts and shows (§3, §4), the two badge files on the history branch (§5), and the `badge` config section (§7). Code: totals in `Xping.History/Reading`, the report model and text in `Xping.Core/Badge`, the writers in `Xping.Reporters/Badge`, a badge stage shared by `record` and `compact` in `Xping.Cli/Pipeline`, and output paths in the history stores.
> Two new diagnostics: XPD104 `BadgeWindowShortened` (warning) and XPD105 `BadgeNotWritten` (warning). One new config section (`badge`). No new exit code, command or package.

## 1. Summary

A README badge, like a CI status or coverage badge, that tells a visitor two things: Xping analyzes the changes merged into this repository, and whether any of them weakened the tests without anyone acknowledging it.

```
[ xping | intact · 412 changes ]                    green
[ xping | 2 unreviewed weakenings · 30d ]           yellow
[ xping | 4 unreviewed weakenings · 30d ]           red
```

The badge is built from data the history branch already holds: the change files `record` writes for every default-branch commit (Spec 083 §5). An **unreviewed weakening** is a finding of a weakening or pipeline rule that reached the default branch without a suppression. A suppression (an `xping:ignore` comment or a `.xping.yml` entry, each with a reason, Spec 019 §6) is how a team says "we saw this, and it's fine". So the badge rewards the behaviour Xping exists for: every weakening gets a human look.

This spec fixes:

- what is counted, and over which window (§3);
- the four states, their colors and their exact text (§4);
- two files, `badge/xping.svg` and `badge/xping.json` (shields.io endpoint format), on the history branch, so a README can link to a stable URL with no service involved (§5);
- who writes them: `record` on every run that appends, and `compact` once a day so the window moves without merges (§6);
- the `badge` config section (§7) and the README snippet (§8);
- the privacy rule: counts, the window and fixed words, nothing else (§9).

Rules of thumb: **built from history, never from a PR** (no provider API call, no PR data). **The badge never costs a run**: a failure in the badge stage is a warning, and the run and the compaction are still written. **Same input, same bytes**: the files hold no timestamp, so an unchanged badge is never rewritten.

## 2. Conventions

As Spec 083 §2. Also:

| Term | Meaning |
|---|---|
| Counted rule | A rule whose descriptor in `RuleCatalog` (Spec 004 §3.3) has category `weakening` (XP001–XP004) or `pipeline` (XP010) (Spec 004 §3.1). A rule ID the catalog doesn't know (written by a newer CLI) is not counted. |
| Window | `badge.window` days, shortened to `history.retainDays` when longer (§3.3). |
| Now | The clock at the start of the badge stage (§6). |
| Output path | `badge/xping.svg` or `badge/xping.json`. The only paths on the history branch Xping overwrites (§5.1). |

## 3. What the badge counts

### 3.1 Inputs

- `stats/state.json`: its `changeTotals` (Spec 083 §6), when present and valid.
- Every change file under `changes/`, read and validated with `HistoryJson.ReadChange` (Spec 083 §5.3).
- In `record`, the change file this run is about to append (Spec 083 §5.2), when the change stage produced one and the snapshot doesn't hold its path yet.

A change file that is invalid is left out (one verbose line per file, no XPD013: `compact` and `stats` already report it). A change file of a newer major makes the counts unknown: XPD105 (`a change file was written by a newer Xping`), and nothing is written (§6.3). An invalid `state.json` counts as absent.

### 3.2 Totals

| Total | Counts |
|---|---|
| Changes analyzed | `changeTotals.analyzed` (0 when absent) + the valid change files. Lifetime, as Spec 083 §4.4. |
| Unreviewed weakenings | The sum of `count` over the counted rules' items (§2), in the valid change files whose `recordedAt` ≥ now − window. `suppressed` is never added. |

- Counts come after policy, as Spec 083 §5.2 writes them: a rule a team set to `off` writes no count, so it never reaches the badge. Levels don't matter: `info`, `warn` and `block` all count. An off rule is the team's own decision; a finding that still resolves above `off` is one the team wants to see.
- One change with 3 unsuppressed findings counts 3: the badge counts findings, not changes.
- `recordedAt` is when `record` wrote the change file, a few minutes after the merge. The window is in days, so the gap doesn't matter.
- Folded change totals have no dates, so they can only count toward the lifetime total, never toward the window (§3.3).

### 3.3 The window and retention

`compact` folds change files older than `retainDays` into `state.changeTotals` and deletes them (Spec 083 §5.4). A window longer than `retainDays` would therefore miss changes once they are folded. The badge stage uses `min(badge.window, history.retainDays)` days and, when that is shorter than `badge.window`, raises XPD104 once (``badge.window is <w> days but history.retainDays is <r>; the badge counts the last <r> days.``). The badge text shows the window actually used (§4).

A window that ends inside the retention period counts every change in it: a change file is folded only when `recordedAt` < now − `retainDays` (Spec 041's `now`), and the badge counts only `recordedAt` ≥ now − window, with window ≤ `retainDays`.

## 4. States and text

| State | When | Message color | Message |
|---|---|---|---|
| `pending` | changes analyzed = 0 | `8b949e` | `no changes analyzed yet` |
| `intact` | unreviewed = 0 | `2ea44f` | `intact · <analyzed> changes` |
| `warn` | 1 ≤ unreviewed < `badge.failAt` | `dbab09` | `<n> unreviewed weakenings · <window>d` |
| `fail` | unreviewed ≥ `badge.failAt` | `cf222e` | `<n> unreviewed weakenings · <window>d` |

- The first state that matches, top to bottom.
- The label is always `xping`. The label background is `2b2a2a`, the logo's own dark background (§5.4).
- Singular forms: `intact · 1 change`, `1 unreviewed weakening · 30d`.
- `·` is U+00B7 with one space on each side.
- Numbers: invariant culture, no grouping separators (Spec 025 §8.4). The analyzed count from 10 000 on is shortened: thousands with one decimal, rounded **down**, `.0` left out (`10000` → `10k`, `12431` → `12.4k`, `999999` → `999.9k`), and from 1 000 000 on the same in millions (`1.2M`). Rounding down never shows more changes than were analyzed. The unreviewed count is never shortened.
- `warn` and `fail` keep the long text on purpose: a badge that isn't green should stand out next to the others. `intact` is short so it sits well beside build and coverage badges.

## 5. Files

### 5.1 Location and ownership

```
badge/xping.svg       the badge image (§5.2)
badge/xping.json      the same badge in shields.io's endpoint format (§5.3)
```

- On the history branch (`history.ref`), beside the history (Spec 006 §3), so a README links to a raw-file URL on the team's own provider (§8). No service is involved.
- **They are output, not history.** No Xping command reads them for anything but "are these the bytes I would write" (§6). They are not history paths in the sense of Spec 084 §2, so `history verify` ignores them, as it ignores a README a team adds.
- They are the only paths the stores **overwrite** (§6.3). Nothing deletes them: a team that turns the badge off (§7) deletes them by hand if it wants.
- **Deterministic.** Both files depend only on the badge report (§10): no timestamp, no version. A stage whose rendered bytes equal the snapshot's writes nothing.

### 5.2 `badge/xping.svg`

The shields.io "flat" style, so the badge looks at home in a row of other badges. Height 20, rounded corners (radius 3), a white text layer with a 1-px dark shadow.

```
lw = 5 + 14 + 4 + width("xping") + 6        label width: padding, logo, gap, text, padding
mw = 6 + width(message) + 6                  message width
```

```xml
<svg xmlns="http://www.w3.org/2000/svg" width="{lw+mw}" height="20" role="img" aria-label="xping: {message}">
<title>xping: {message}</title>
<linearGradient id="s" x2="0" y2="100%"><stop offset="0" stop-color="#bbb" stop-opacity=".1"/><stop offset="1" stop-opacity=".1"/></linearGradient>
<clipPath id="r"><rect width="{lw+mw}" height="20" rx="3" fill="#fff"/></clipPath>
<g clip-path="url(#r)"><rect width="{lw}" height="20" fill="#2b2a2a"/><rect x="{lw}" width="{mw}" height="20" fill="#{color}"/><rect width="{lw+mw}" height="20" fill="url(#s)"/></g>
<svg x="5" y="3" width="14" height="14" viewBox="0 0 387 383">{logo paths}</svg>
<g fill="#fff" text-anchor="middle" font-family="Verdana,Geneva,DejaVu Sans,sans-serif" text-rendering="geometricPrecision" font-size="11">
<text x="{23+width("xping")/2}" y="15" fill="#010101" fill-opacity=".3">xping</text><text x="{23+width("xping")/2}" y="14">xping</text>
<text x="{lw+mw/2}" y="15" fill="#010101" fill-opacity=".3">{message}</text><text x="{lw+mw/2}" y="14">{message}</text>
</g>
</svg>
```

- `width(s)` is the sum of each character's advance width in Verdana at 11 px, rounded **up** to a whole pixel. The widths come from a checked-in table (`VerdanaWidths`), never from a font at run time: CI machines have no fonts. The table covers every character §4 can produce (`a`–`z`, `0`–`9`, `.`, space, `·`, `M`). Its comment names the source of the metrics. A test checks that every character of every message in §4 has a width (§13.1).
- Coordinates are integers or halves, written with invariant culture.
- `{message}` is §4's text. It holds only the characters above, so it needs no escaping; the writer still escapes `&`, `<` and `>`, so a bug can't make the file invalid XML.
- One element per line as above, `\n` line ends, a final `\n`, UTF-8 without BOM.

### 5.3 `badge/xping.json`

shields.io's [endpoint badge](https://shields.io/badges/endpoint-badge) format, for teams that want shields' styles (`for-the-badge`, `flat-square`) or a different label color:

```json
{"schemaVersion":1,"label":"xping","message":"2 unreviewed weakenings · 30d","color":"dbab09","labelColor":"2b2a2a","logoSvg":"<svg xmlns=…>…</svg>","cacheSeconds":300}
```

- Properties in that order, one line, no other whitespace, a final `\n`. `logoSvg` is the logo file (§5.4) as a JSON string.
- shields' own schema, not an Xping contract: there is no `schema/*.json` for it, and its `schemaVersion` is shields'.
- shields.io fetches it, so with this file the badge's text passes through shields. `badge/xping.svg` doesn't need it.

### 5.4 Logo

The Xping mark for dark surfaces: four paths, the top-right one `#ec3013`, the others `#f3f2f2`, `viewBox="0 0 387 383"`. Embedded as a resource of `Xping.Reporters` (`Badge/xping-logo.svg`), minified: no comment, no `width`, `height` or `version`, coordinates to one decimal (about 1.1 KB). It is legible at 14 px, so there is no separate badge-only mark. The SVG writer inlines its paths (§5.2), so the badge is one self-contained file; the JSON writer inlines the whole file (§5.3).

## 6. Who writes the badge

One `BadgeStage` (§10) used by both writers. It reads `stats/state.json`, every path under `changes/` and the two output paths in **one** `ReadManyAsync` (the snapshot is blobless, Spec 026 §5.3), computes the report (§3), renders both files (§5) and returns the files whose bytes differ from the snapshot's. Its time is logged as `badge` through Spec 038's `StageClock`.

The stage is skipped, with a verbose line, when `badge.mode` is `off` (§7), and when the store is not the git store (Spec 069's file stores have no URL a README could use).

### 6.1 In `record`

A new stage in Spec 040's pipeline, after the change stage (Spec 040 §4.7.1, Spec 083 §5.2) and only when at least one run file is left to append:

1. `BadgeStage.RunAsync` on the snapshot of Spec 040 §4.6 (null on the first run: only this run's change file counts), with the change file the change stage produced, if any.
2. Changed files go into the same `AppendRunsAsync` call as the run files, as **outputs** (§6.3): one commit and one push for the job, as today.
3. Stdout, after the change line (Spec 040 §4.9): ``Updated badge: intact · 412 changes.`` Nothing when the badge is unchanged.

The badge goes into every append, on push, schedule and manual runs alike. A scheduled run brings no change file (Spec 083 §5.1) but still moves the window.

### 6.2 In `compact`

A new stage in Spec 041's pipeline, after the plan (Spec 041 §4.6) and before the commit, also when the plan is empty:

1. `BadgeStage.RunAsync` on the compaction's snapshot, with no pending change file. The counts don't depend on the plan: folding moves change files older than `retainDays` into `changeTotals`, which keeps the lifetime total equal and, by §3.3, touches no change in the window.
2. Changed files go into `CommitCompactionAsync`'s `changes` as writes (§6.3).
3. When the plan is empty and the badge changed, the commit holds only the badge files. Stdout is ``Updated badge: <message>.`` instead of ``Nothing to compact.`` An empty plan and an unchanged badge stay ``Nothing to compact.``, with no commit.
4. `--dry-run`: ``Would update badge: <message>.``
5. `Conflict` (another compaction landed first) means nothing is written, the badge included. The other compaction wrote the same badge, or will tomorrow.

This is what keeps the badge current without merges. A red badge turns green on its own once its unreviewed weakenings leave the window, at the next daily compaction.

### 6.3 Store contract: output paths

Spec 006 §11 and Spec 026 §6 change as follows:

- `HistoryPaths` gains `BadgeSvg` (`badge/xping.svg`), `BadgeJson` (`badge/xping.json`) and `IsOutput(path)`, true for exactly those two.
- `IHistoryStore.AppendRunsAsync` gains an overload with `outputs`, written whatever the tip holds (created or replaced, never `AlreadyExists`). Outputs never make a commit alone: when every appended path is `AlreadyExists`, there is no commit and the outputs are not written either. They get no `AppendResult`.
- `CommitCompactionAsync` accepts writes (never deletes) to output paths besides its `stats/` writes and `runs/` and `changes/` deletes. A commit whose only changes are outputs is allowed. The `Conflict` rule (the `stats` tree, Spec 026 §6.5 step 2) is unchanged.
- An output path anywhere else (an append's `files`, a delete) and any other path in `outputs` is an `ArgumentException`, as other paths are today.
- On a rejected push the store rebuilds on the new tip as today (Spec 026 §6.4) and writes the outputs again, overwriting whatever another writer put there. The "did my push land" check counts an output as landed when the path holds our blob ID.
- The commit message is unchanged (Spec 026 §6.1): a badge-only compaction commit is `xping compact [skip ci]`. Spec 084 never trusts messages and ignores output paths, so such a commit is in its `Other` class (Spec 084 §4.2).
- `InMemoryHistoryStore` and the shared contract suite (Spec 006 §14) cover all of the above.

### 6.4 Failures

Any exception in the badge stage, other than cancellation, is XPD105 (``Badge not updated: <message>. The run is recorded.``, or ``… The compaction is written.``), with the exception type in the message and the stack trace in the verbose log. The run files, the change file and the compaction are still written, and the exit code doesn't change. Cancellation propagates (exit 130). This mirrors Spec 083's change stage: an optional output must never cost a run in history or turn the default branch red.

## 7. Config: `badge`

```yaml
badge:
  mode: on       # on | off
  window: 30     # days
  failAt: 3      # unreviewed weakenings that turn the badge red
```

| Key | Type | Default | Meaning |
|---|---|---|---|
| `mode` | `on \| off` | `on` | `off` skips the badge stage (§6). Existing badge files stay until removed by hand. |
| `window` | integer 1–3650 | 30 | Days of changes the unreviewed count covers (§3.2), shortened to `history.retainDays` (§3.3). |
| `failAt` | integer 1–1000 | 3 | Unreviewed weakenings from which the badge is red. `warn` is 1 to `failAt` − 1, so `failAt: 1` has no yellow. |

- A new root key in `.xping.yml` 1.0 (Spec 005 §6). Nothing is released, so it is added to 1.0 without a bump, as Spec 083 added `changes/` to the history format.
- `mode` is an enum, not a boolean: the YAML subset has no booleans (Spec 005 §4: `true` and `false` are strings). `on` and `off` match the policy levels' `off`.
- `window` and `failAt` join `history.retainDays` and `history.window` in Spec 005 §4's list of keys where a plain scalar is an integer.
- No command-line flag. `record` and `compact` read the section from the config they already load (Spec 040 §4.3, Spec 041 §4.3). `check` ignores it.

## 8. Embedding

`docs/reference/badge.md` (new, hand-written, published as `https://docs.xping.io/reference/badge.html`) gives the snippets, with the history ref filled in:

| Provider | Markdown |
|---|---|
| GitHub | `[![xping](https://raw.githubusercontent.com/<owner>/<repo>/<history ref>/badge/xping.svg)](https://docs.xping.io/reference/badge.html)` |
| GitLab | Settings → General → Badges. Link `https://docs.xping.io/reference/badge.html`, image `https://gitlab.com/%{project_path}/-/raw/<history ref>/badge/xping.svg` |
| shields.io (public repos) | `![xping](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/<owner>/<repo>/<history ref>/badge/xping.json&style=for-the-badge)` |

- **Public repositories only.** A raw-file URL of a private repository needs a credential the README viewer doesn't send. The page says so. A private repository's badge works only for viewers signed in to the provider, and only where the provider serves raw files to them; this is unverified, so the page doesn't promise it.
- **Azure DevOps** serves repository files only to signed-in users with access, so the page lists it as unsupported.
- **Caching.** GitHub serves README images through its image proxy and caches raw files for a few minutes; shields caches for `cacheSeconds`. The page says the badge lags a merge by minutes.
- The badge links to the reference page, which explains what the badge counts (§3) and how to suppress a finding (Spec 019 §6). It never links to a page about the repository: there is none (§9).
- `init` (Spec 043 §10.4, "Every provider") gains one setup step, printed from stage 2 (history) on: ``README badge (public repositories): see https://docs.xping.io/reference/badge.html``. `init` doesn't edit the README.

## 9. Privacy

The badge files hold only:

- §4's fixed words, the counts and the window in days;
- the label `xping`, the colors and the logo.

Never: the repository, branch or ref names, commit SHAs, rule IDs, test or file names, users, dates. Each input on the branch is already public wherever the branch is (change files, Spec 083 §5.3), so the badge discloses nothing new: it adds two numbers derived from files a visitor could read anyway.

## 10. C# API

```csharp
// Xping.Core/Badge: the report and its text, read by the writers (Reporters may not reference History).
public enum BadgeState { Pending, Intact, Warn, Fail }

public sealed record BadgeReport(BadgeState State, long ChangesAnalyzed, int Unreviewed, int WindowDays);

public sealed record BadgeOptions(bool On, int WindowDays, int FailAt)   // from XpingConfig.Badge (§7)
{
    // §3.3: the window actually used, and whether it was shortened (XPD104).
    public (int Days, bool Shortened) EffectiveWindow(int retainDays);
}

public static class BadgeText
{
    public static string Message(BadgeReport report);      // §4
    public static string Color(BadgeState state);          // §4, six lowercase hex digits
    public static string Count(long value);                // §4's shortening
    public const string Label = "xping";
    public const string LabelColor = "2b2a2a";
}

public static class BadgeRules
{
    public static bool Counts(string ruleId);              // §2: catalog category weakening or pipeline
}

// Xping.History/Reading
public static class BadgeTotals
{
    // §3. Pure: no IO, no clock. Changes are the valid change files, the pending one included.
    public static BadgeReport Compute(ChangeTotals? folded, IReadOnlyList<ChangeFile> changes,
        DateTimeOffset now, int windowDays, int failAt);
}

// Xping.Reporters/Badge
public static class BadgeSvgWriter { public static byte[] Write(BadgeReport report); }      // §5.2
public static class BadgeShieldsWriter { public static byte[] Write(BadgeReport report); }  // §5.3
internal static class VerdanaWidths { public static int Width(string text); }               // §5.2

// Xping.History: HistoryPaths gains BadgeSvg, BadgeJson, IsOutput (§6.3). IHistoryStore gains:
Task<IReadOnlyList<AppendResult>> AppendRunsAsync(
    IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files,
    IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> outputs,
    CancellationToken cancellationToken);
// The existing overload passes no outputs. CommitCompactionAsync's `changes` may hold output paths (§6.3).

// Xping.Cli/Pipeline: shared by record and compact.
internal sealed class BadgeStage
{
    public BadgeStage(CliContext cli, TimeProvider time);

    // §6. Files: the outputs whose bytes differ from the snapshot's (empty when unchanged).
    // Diagnostics: XPD104, XPD105. Never throws except OperationCanceledException.
    public Task<BadgeStageResult> RunAsync(BadgeOptions options, int retainDays, IHistorySnapshot? snapshot,
        ChangeFile? pending, StageClock clock, CancellationToken cancellationToken);
}

internal sealed record BadgeStageResult(
    BadgeReport? Report,                                               // null when skipped or failed
    IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> Files,
    IReadOnlyList<Diagnostic> Diagnostics);
```

`XpingConfig` gains `Badge` (`BadgeConfig { Mode, Window, FailAt }`, Spec 005 §11); `BadgeOptions.From(BadgeConfig)` builds the options.

## 11. Decisions

| Question | Decision |
|---|---|
| How a weakening counts as reviewed | A suppression with a reason (Spec 019 §6), already counted separately in change files. Not a PR label: a label lives on the provider, so it would need an API call per PR on every run, PR data on the branch (which Spec 083 §5.3 rules out), and a rule for who may add it. A suppression is in the diff, so it gets the same review as the code. |
| What the badge counts | Changes merged to the default branch, not PRs. Change files are per commit and hold no PR data (Spec 083 §10). |
| Which rules | `weakening` and `pipeline` categories (§2). `triage` (XP005) never fires in `record`; `fingerprint` findings are bookkeeping; `review` (XP009, an expected value changed) needs a look but isn't a weakening. |
| Levels | Ignored: any level above `off` counts (§3.2). Change files hold no levels (Spec 083 §5.2). |
| Window longer than retention | Shortened, with XPD104 (§3.3). A config error would stop `record` and `compact` over a cosmetic key. |
| Where the files live | `badge/` on the history branch, written by `record` and `compact` (§5.1, §6). A separate command would need a publishing step in every team's pipeline. |
| Badge or history | Output, not history: never read for content, ignored by `history verify`, the only overwritten paths (§5.1, §6.3). |
| Why `compact` writes too | So the window moves without merges: a red badge clears itself once its weakenings age out (§6.2). |
| A stale state | None. A static file can't know how old it is, and `record` and `compact` rewrite it every day a pipeline runs. A repository whose pipelines stopped keeps its last badge, as with any CI badge. |
| Default | `mode: on`. The inputs are already on the branch; two small files cost nothing, and a badge nobody embeds harms no one. |
| Label color | `2b2a2a`, the logo's background, not shields' `555`, so the badge is recognisable in a row of grey labels. |
| Short `intact` text | `intact · <n> changes`. The long form ("safety net intact · … checked") was twice the width of its neighbours. |
| Shortened counts | Rounded down (§4), so the badge never shows more changes than were analyzed. |
| Deterministic bytes | No timestamp or version in the files (§5.1), so an unchanged badge makes no commit. |
| Text widths | A checked-in Verdana 11 px table (§5.2). Measuring at run time needs fonts CI doesn't have. |

## 12. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD104 | `BadgeWindowShortened` | warning | `badge.window` is longer than `history.retainDays`; the badge counts `retainDays` (§3.3). Once per run. |
| XPD105 | `BadgeNotWritten` | warning | The badge stage failed, or a change file of a newer major made the counts unknown (§3.1, §6.4). The run or compaction is still written; exit code unchanged. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers them. XPD103 is Spec 076's; these are the next free codes.

## 13. Tests

### 13.1 Unit

`Xping.Core.Tests/Badge`:

- `TheStatesFollowTheTable` (theory over §4's rows, `failAt` 1 and 3) / `FailAtOneHasNoWarn` / `PendingWinsOverIntact`
- `MessagesMatchTheTable` / `SingularFormsAreUsed` (`1 change`, `1 unreviewed weakening`) / `CountsAreShortenedDown` (theory: `9999`, `10000` → `10k`, `12431` → `12.4k`, `999999` → `999.9k`, `1000000` → `1M`, `1299999` → `1.2M`) / `TheUnreviewedCountIsNeverShortened`
- `OnlyWeakeningAndPipelineRulesCount` (every catalog rule) / `AnUnknownRuleIdDoesNotCount`
- `TheWindowIsShortenedToRetention` / `AWindowWithinRetentionIsKept`

`Xping.History.Tests/Badge`:

- `TotalsMatchTheFixture` (`samples/badge/history/`: hand-counted analyzed and unreviewed)
- `FoldedTotalsCountTowardAnalyzedOnly` / `SuppressedFindingsNeverCount` / `AChangeOutsideTheWindowDoesNotCount` / `AChangeOnTheWindowEdgeCounts` (`recordedAt` = now − window) / `AnOffRuleWritesNothingToCount` (via a change file with no item for it) / `ThePendingChangeCounts`
- `FoldingDoesNotChangeTheBadge` (property: for random change files and `now`, the report before and after `HistoryCompaction`'s fold with `retainDays` ≥ window is equal)
- Store contract (Spec 006 §14): `OutputsAreCreatedAndReplaced` / `OutputsNeverCommitAlone` / `AnOutputPathInFilesIsRefused` / `AnUnknownPathInOutputsIsRefused` / `ACompactionMayWriteOutputs` / `AnOutputOnlyCompactionCommits` / `ACompactionMayNotDeleteAnOutput` / `ARetryRewritesTheOutputs`

`Xping.Reporters.Tests/Badge`:

- `TheSvgMatchesTheGolden` (one golden per state) / `TheShieldsJsonMatchesTheGolden` / `TheSvgIsWellFormedXml` / `TheSvgEmbedsTheLogoInline` (no `href`, no external reference) / `TheLabelColorIs2b2a2a`
- `EveryMessageCharacterHasAWidth` (every character of every message §4 can produce, over a generated set of counts) / `WidthsRoundUp`
- `SameReportSameBytes` / `TheShieldsLogoIsTheLogoFile`

### 13.2 `record` (`Xping.Cli.IntegrationTests/Record`, Spec 040 §11.2's setup)

- `RecordWritesTheBadgeWithTheRunFiles` (one commit holds the run file, the change file and both badge files)
- `AnUnchangedBadgeIsNotRewritten` (second run on a new commit with no findings and the same rounded count: no badge path in the commit)
- `TheNewChangeFileCountsInTheBadge` (first run on a fresh ref: `intact · 1 change`)
- `ASuppressedWeakeningKeepsTheBadgeGreen` / `AnUnsuppressedWeakeningTurnsItYellow`
- `AScheduledRunUpdatesTheBadge` (window moved past the last weakening: green, no change file)
- `ModeOffWritesNoBadge` / `AFileStoreWritesNoBadge` (Spec 069's store, when built: skipped)
- `ABadgeFailureIsXPD105AndTheRunIsRecorded` (a throwing writer: exit 0, run file on the tip) / `ANewerMajorChangeFileIsXPD105`
- `AWindowLongerThanRetentionIsXPD104`
- `NothingRecordedMeansNoBadge` (XPD058) / `EveryRunFileAlreadyThereMeansNoBadge` (no commit)
- `TwoLegsRacingBothLand` (both pushes land; the tip's badge is the last writer's)

### 13.3 `compact` (`Xping.Cli.IntegrationTests/Compact`, Spec 041 §11.2's setup)

- `CompactUpdatesTheBadgeWithTheCompaction` / `AnEmptyPlanWithAMovedWindowCommitsTheBadgeOnly` (stdout `Updated badge: …`, not `Nothing to compact.`) / `AnEmptyPlanAndAnUnchangedBadgeWriteNothing`
- `DryRunSaysWouldUpdateBadge` / `AConflictWritesNoBadge`
- `ABadgeOnlyCommitVerifies` (`history verify` exits 0 after it)
- `ABadgeFailureIsXPD105AndTheCompactionIsWritten`

## 14. Code changes

| Where | Change |
|---|---|
| `schema/config.schema.json`, `samples/config/full.xping.yml` | The `badge` section (§7). `docs/reference/config.md` is regenerated from them (Spec 046). |
| `Xping.Core/Config` | `BadgeConfig`, `XpingConfig.Badge`; `window` and `failAt` in the integer-key list (Spec 005 §4). |
| `Xping.Core/Badge` (new) | `BadgeState`, `BadgeReport`, `BadgeOptions`, `BadgeText`, `BadgeRules`. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD104, XPD105. |
| `Xping.History/Reading/BadgeTotals.cs` (new) | §3. |
| `Xping.History/HistoryPaths.cs` | `BadgeSvg`, `BadgeJson`, `IsOutput`. |
| `Xping.History/Stores` | `AppendRunsAsync` with outputs; output writes in compaction (§6.3); `InMemoryHistoryStore`; the contract suite. |
| `Xping.History/Git/GitHistoryStore` | The same for the git store, including the rebuild and the "did it land" check (Spec 026 §6.4). |
| `Xping.Reporters/Badge` (new) | `BadgeSvgWriter`, `BadgeShieldsWriter`, `VerdanaWidths`, `xping-logo.svg` (embedded resource). |
| `Xping.Cli/Pipeline/BadgeStage.cs` (new) | §6. |
| `Xping.Cli/Record` | `RecordPipeline` calls `BadgeStage` after the change stage and passes outputs to the append (§6.1). |
| `Xping.Cli/Compact` | `CompactPipeline` calls `BadgeStage` after the plan; an empty plan with a changed badge commits (§6.2). |
| `Xping.Cli/Init` | The setup step (§8). |
| `docs/reference/badge.md` (new), `docs/reference/history.md` | §8; history.md lists `badge/` as output on the branch. |
| `samples/badge/` | A history fixture (change files in and out of the window, a folded total, a suppressed and an unsuppressed weakening, an XP009 finding that doesn't count) and the SVG and JSON goldens. |

No new exit code, command or package.

### Out of scope

- A badge per PR, or a status for an open PR. The badge is about what reached the default branch.
- Other badges (per rule, flaky tests, skipped-test trend). They can read the same totals later.
- A report page behind the badge listing changes or findings. It would put SHAs and test names in a public place (§9).
- Azure DevOps embedding and private repositories (§8).
- Writing badge files from Spec 069's file stores.
- An `xping badge` command that prints the badge locally. Additive later: `BadgeTotals` and the writers don't depend on the pipeline.

## 15. Changes to other specs

| Spec | Change |
|---|---|
| 005 | §6: the `badge` root key in the example and root-key list; new §6.8 with its table (§7 here). §4: `badge.window` and `badge.failAt` are integer keys. §9: a `badge.*` row, no flag. §10: `check` doesn't read `badge`; `record` and `compact` do. §11: `XpingConfig.Badge`, `BadgeConfig`, `BadgeMode`. §14 tests, §15 code changes. No conflicts section: the line is in §16. |
| 006 | §3: `badge/xping.svg` and `badge/xping.json` listed as output written by `record` and `compact`, never read for content. §11: the output paths of §6.3 (append overload, compaction writes, the exception to "never overwrites"). §14: the contract tests. §15 code changes. No conflicts section: the line is in §16. |
| 026 | §6.1: outputs are written like appended files but replace the tip's blob; no new message. §6.2: the append overload; outputs count toward the limits. §6.4: the retry rewrites outputs; the landed check covers them. §6.5: output writes in a compaction commit. §6.6: outputs are the second exception to append-only. §8, §12 tests, §13 code changes. |
| 040 | New §4.7.2: the badge stage (§6.1). §4.8: the badge files go to the append as outputs (with a split append, in the last call). §4.9: the `Updated badge` line. §6.2: XPD105. §8: `BadgeStage` in the constructor. §11.2, §12. |
| 041 | §4.6, new §4.6.1, §4.7, §4.8: the badge stage, the badge-only commit and its output lines (§6.2). §6.3: XPD105. §8: `BadgeStage` in the constructor. §11.2, §12. |
| 043 | §10.4: the README badge setup step (§8), from stage 2 (§1.1). §14, §15: `docs/reference/ci.md` gains the line. |
| 069 | §5.4: both file stores implement output paths for the shared contract; `record` and `compact` never pass outputs to them (§6). §12, §13. |
| 084 | No rule change: §2 already ignores paths outside the history (it now names `badge/` as an example), and a badge-only commit is in the `Other` class (§4.2). A test is added here (§13.3). |

## 16. Risks

- **Multi-commit pushes count only their tip** (Spec 083 §5.1). A rebase merge or a direct push of several commits can carry a weakening in a commit that is never analyzed, so the badge can say `intact` while a weakening reached the branch. The reference page says the badge counts analyzed changes.
- **Races leave the badge a step behind.** Each writer computes from its own snapshot. When two `record` runs of different commits race, the push that lands last can write a badge without the other's change file. The next `record` or the daily `compact` corrects it.
- **A forged badge.** Anyone with the writer credential can write any badge, as they can any change file (Spec 083 §14, Q7). Nothing verifies the badge (§5.1). A forgery fools visitors, not Xping.
- **A badge a team can't see.** Private repositories and Azure DevOps can't embed it (§8). The default `mode: on` still writes the files there; they cost two small blobs a day at most.
- **Suppressions as an escape hatch.** An agent can add a suppression with a reason to keep the badge green. The PR comment shows a suppression added in the change prominently (Spec 019 §6.4), and the agent overlay can block the PR (Spec 019 §4), so the reviewer sees it; the badge itself can't tell.
- **Viewers without Verdana** see the text in a fallback font, slightly off-centre, as with every shields-style badge.
- **No `compact`, no aging.** Without the daily job the window moves only when `record` runs.

## 17. Conflicts found while writing this spec

- **Spec 006 §11 and Spec 026 §6.6 say no method overwrites a file.** The badge needs two overwritten paths. They are output, not history (§5.1), and the never-overwrite rule still holds for every history path. Specs 006 and 026 need the change in §15.
- **Spec 006 §3 says nothing else on the branch is read**, and lists other files as a team's own. `badge/` is Xping's but still never read for content (§5.1); §3 needs to list it.
- **Spec 041 §4.6 ends on an empty plan with `Nothing to compact.`** It now commits a changed badge (§6.2).
- **Spec 005 §4 lists the integer keys.** `badge.window` and `badge.failAt` join them.
- **Spec 043 §10.4 has no README step.** One line added from stage 2 on (§8).

## 18. Implementation phases

Built on `feat/spec-087-readme-badge` off `main`, one branch per phase (`phase/spec-087-readme-badge/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Counts and rendering | `1-render` | §2, §3, §4, §5.2–§5.4, §7, §10 (Core, History reading, Reporters, config): `BadgeTotals`, `BadgeText`, `BadgeRules`, the writers, `VerdanaWidths`, the logo resource, the `badge` config section, XPD104. | §13.1 `Xping.Core.Tests/Badge`, `Xping.History.Tests/Badge` except the store contract, `Xping.Reporters.Tests/Badge`. | — (Spec 083 phase 1 [`ChangeFile`, `ChangeTotals`], Spec 005, Spec 004 [`RuleCatalog`]) |
| 2. Store outputs and `record` | `2-record` | §5.1, §6, §6.1, §6.3, §6.4: output paths in both stores, `BadgeStage`, the `record` stage, XPD105. | §13.1 store contract, §13.2. | 1 (Spec 026 phase 1, Spec 040 phase 1, Spec 083 phase 3) |
| 3. `compact` | `3-compact` | §6.2: the stage in `compact`, the badge-only commit, the output lines. | §13.3. | 2 (Spec 041) |
| 4. Docs and `init` | `4-docs` | §8, §12's docs: `docs/reference/badge.md`, `history.md`, `diagnostics.md`, `init`'s setup step. | `init`'s setup-step text test (Spec 043 §14), the diagnostics sync test. | 2 (Spec 043) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
