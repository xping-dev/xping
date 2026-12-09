---
spec: "083"
status: in-progress
depends_on: ["005", "006", "007", "008", "011", "025", "026", "027", "033", "034", "038", "039", "040", "041"]
---

# Spec 083: `xping stats`

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-083-xping-stats) (pre-spec §5, §11.10; Q6). This file says exactly what to build.
> Contract: the command, its output and its privacy rule (§3, §4, §7); the change file that `record` adds to history for the findings counts (§5, a new `kind` in `schema/history.schema.json`); `state.prunedRuns` (§6); the JSON shape (new `schema/stats.schema.json`). Code: `StatsCommand` and `StatsPipeline` in `Xping.Cli/Stats`, totals in `Xping.History/Reading`, the report model in `Xping.Core/Stats`, the writers in `Xping.Reporters/Stats`, and a change stage in `Xping.Cli/Record`.
> Two new diagnostics: XPD071 `StatsHistoryUnavailable` (error), XPD072 `ChangeNotAnalyzed` (warning). No new exit code, config key or package.

## 1. Summary

`xping stats` prints totals from the team's own history: how long Xping has recorded, how many runs, test results, tests and environments, and how many findings each rule raised on changes merged to the default branch. It is adoption evidence without telemetry (Q6). The team shares the output by hand if it wants. The tool never sends it anywhere.

This spec fixes:

- the command and where it reads history: the local copy of the history ref only, never a fetch (§3, §4);
- what each number counts (§4.4) and how it is printed (§4.5);
- where the findings counts come from. PR checks write no history, so `record` analyzes the change it records and adds one small **change file** per default-branch commit (§5);
- a lifetime run count that survives retention: `state.prunedRuns` (§6);
- the privacy rule: the output holds numbers, dates, rule IDs and fixed words, nothing else (§7).

Rules of thumb: **totals only**, never a name. **Local only**: `stats` reads what the developer already has and makes no network call. **Counting never fails `record`**: a change that can't be analyzed is a warning, and the run is still recorded.

## 2. Conventions

As Spec 034 §2. Also:

| Topic | Rule |
|---|---|
| Numbers | Spec 025 §8.4: invariant culture, no grouping separators. A rate is a percentage with at most one decimal and a space before `%` ("0.1 %"), with Spec 025's `<0.1 %` and `>99.9 %` edges. Spec 025's internal `BaselineText` rate formatter moves to a public `Xping.Core/Statistics/RateText`, so `Xping.Reporters` uses the same code. |
| Dates | UTC calendar dates, `yyyy-MM-dd`, in text and JSON. No times: a day is enough for a span and says less about when a team works. |
| H, P | The commit `record` runs on, and its first parent. |

## 3. Command

```
xping stats [--history-ref <branch>] [--format text|json] [--output <file>] [--verbose]
```

- `--history-ref` is Spec 005 §9's. `--format` and `--output` behave as Spec 034 §3 (atomic write, parent folders created, XPD046 and exit 2 on a write failure). `--format` accepts `text` (default) and `json`; `sarif` is a parse error, exit 64.
- No `--provider` and no `--local`. `stats` never detects a CI provider and never fetches (§4.2). It behaves the same on a laptop and in CI.
- No `--since`. Every number covers the whole history (§4.4). A time filter is additive later.

## 4. Pipeline

One `StatsPipeline.RunAsync` call, in this order. The first stage that ends in an exit-2 error stops it.

### 4.1 Config and ref

1. The repo root: `git rev-parse --show-toplevel`. Failure is XPD017, exit 2.
2. `.xping.yml` from the working tree (`RepoConfig.TryLoad`, Spec 005 §10), as other local commands. Invalid is XPD009, another major XPD003, both exit 2. `stats` reads only the `history` section: `ref` and `window`.
3. `history.ref`: `--history-ref`, else the config's (`ConfigPrecedence`).
4. `HistoryRefGuard.Check` as Spec 039 §4.5 step 1 (default branch from `origin/HEAD`, current branch from `git symbolic-ref --short HEAD`). XPD043, exit 2.

### 4.2 Open

`HistoryStores.OpenForRead(provider: none, historyRef, repoRoot, local: true)` (a `ProviderResolution` with no adapter and no context, as `check --local` passes) → `GitHistoryStore.LocalRef` (Spec 026 §5.5): it reads `refs/remotes/origin/<ref>`, never fetches, and sets `GIT_NO_LAZY_FETCH=1`. It runs §4.1 step 4's ref guard itself; its two `symbolic-ref` calls set `GIT_NO_LAZY_FETCH=1` too. Then `OpenAsync`.

| State | Result |
|---|---|
| No ref (`OpenAsync` returns `null`) | XPD071 with the fetch command of Spec 039 §4.5: ``No local copy of the history branch `origin/<ref>`. Fetch it first: `git fetch origin +refs/heads/<ref>:refs/remotes/origin/<ref>`.`` Exit 2. |
| The ref has no `meta.json`: `stats` reads it itself (`ReadAsync("meta.json")`), since Spec 026 §3.2's readers take a code branch as empty history | XPD071: ``` `origin/<ref>` is not Xping history (no meta.json).``` Exit 2. |
| A blob is missing (a blobless clone) | XPD042 with Spec 026 §5.5's `--refetch` hint, then XPD071 ``History on `origin/<ref>` can't be read; no totals printed.`` Exit 2. |

`stats` exits 2 when it has no history, unlike `check --local`, whose XPD055 is info. A `check` without history still checks the diff. `stats` without history has nothing to say, and a row of zeros is easy to paste by mistake.

### 4.3 Read

1. `HistoryView.LoadAsync(snapshot, new HistoryReadOptions { Window = window }, ct)` (`DeclarationKeys` left null): every shard and every pending run, folded in memory (Spec 006 §9.1). This is the slow read Spec 006 §12.1 measured (8.5 s at 5 000 tests × 3 environments). There is no budget: `stats` is ad hoc.
2. The view's history-level diagnostics: XPD014 (a newer major), or XPD013 on `meta.json` or `state.json`, mean no history. They are printed, then XPD071 (``History on `origin/<ref>` can't be read; no totals printed.``), exit 2.
3. Change files: `snapshot.List("changes/")` (every shard folder), then one `ReadManyAsync`, then `HistoryJson.ReadChange` on each (§5.3). A change file of a newer major is XPD014, then XPD071, exit 2, as in step 2 (Spec 006 §4: one newer file makes the whole history unavailable).
4. A file skipped for bad content (an invalid run file, shard or change file) is one XPD013 warning, as Spec 006 §9.3. The totals leave it out and count it in `skippedFiles`.

### 4.4 Totals

`HistoryTotals.Compute(view, changes, skippedChangeFiles)` → `StatsReport` (§9). Pure, no IO, no clock.

| Total | Counts | From |
|---|---|---|
| First run | The earliest `firstSeen` of any entry. | Shards and pending runs. Survives retention. |
| Last run | The latest window sample time of any entry. | Same. |
| Last compaction | `state.compactedAt`. Absent when never compacted. | `stats/state.json` |
| Runs | `state.prunedRuns` + `state.folded` entries + pending runs the view folded. One run is one run file: one job and environment (Spec 006 §5). | §6 |
| Test results | The sum of `runs` over every entry: one per test, target and environment per run. Also `flaky` (sum of `flakyRuns`) and `failed` (sum of `finalFailures`). | Shards and pending runs |
| Tests | Distinct test keys (`key`), whatever the target or environment. After aliases (Spec 006 §8), a fingerprinted test counts once. | Same |
| Environments | Distinct environment keys. | Same |
| Changes analyzed | `state.changeTotals.analyzed` + change files read. | §5 |
| Changes with findings | `state.changeTotals.withFindings` + change files with at least one item whose `count` > 0 (suppressed-only changes don't count). `compact` uses the same rule when it folds. | §5 |
| First and last change | Earliest and latest `recordedAt` over `state.changeTotals` and the change files. | §5 |
| Findings per rule | Per `ruleId`, summed over `state.changeTotals.findings` and the change files: findings, and suppressed findings. Rules with neither are left out. | §5 |
| Skipped files | Files left out for bad content (§4.3 step 4). | |

Every total is lifetime, not windowed. A deleted test still counts in tests and test results: history keeps its entry. A test renamed without a fingerprint counts twice, once per name (Spec 002).

### 4.5 Output

**Text**, to stdout or `--output`:

```
History       2026-03-04 to 2026-12-01, last compacted 2026-12-01
Runs          7830 recorded
Test results  1204312: 412 flaky, 1033 failed (0.1 % failed first time)
Tests         5012 in 3 environments
Changes       412 analyzed, 9 with findings (2026-03-10 to 2026-12-01)

Findings on analyzed changes:
  XP001  Assertion removed or weakened       6, 1 suppressed
  XP003  Test skipped, disabled or deleted   4
  XP009  Expected value changed             11

xping 2.0.0. Totals only: no repository, branch, test, file or user names. Nothing was sent anywhere.
```

- Labels are padded to 14 characters. In the findings table the rule title is padded to the longest title, and the count is right-aligned. `, <n> suppressed` is left out when zero.
- Nouns agree with their count: `1 environment`, `1 unreadable history file`.
- The failed-first-time rate is `(flaky + failed) / test results` (Spec 025's first-attempt measure). With zero test results the line is `Test results  0` with no counts and no rate.
- The title is the catalog's (`RuleCatalog`). A rule ID the catalog doesn't know (written by a newer CLI) is shown without a title.
- Empty states: `History       no runs recorded yet`; `Runs          0 recorded`; `Tests         0 in 0 environments`; `, last compacted` left out when never compacted; `Changes       none analyzed yet` and no findings table; `Findings on analyzed changes: none.` when the findings table would have no rows.
- With skipped files, one more line after `Changes`: `Skipped       2 unreadable history files (warnings on stderr)`.

**JSON** (`schema/stats.schema.json`, `$id` `urn:xping:schema:stats:v1`, version 1.0), written as Spec 034 §3 writes JSON (UTF-8 to stdout's stream, or `--output`):

```json
{
  "schemaVersion": "1.0",
  "producer": { "name": "xping", "version": "2.0.0" },
  "history": { "firstRun": "2026-03-04", "lastRun": "2026-12-01", "lastCompaction": "2026-12-01" },
  "runs": 7830,
  "testResults": { "total": 1204312, "flaky": 412, "failed": 1033 },
  "tests": 5012,
  "environments": 3,
  "changes": { "analyzed": 412, "withFindings": 9, "first": "2026-03-10", "last": "2026-12-01" },
  "findings": [
    { "ruleId": "XP001", "count": 6, "suppressed": 1 },
    { "ruleId": "XP003", "count": 4, "suppressed": 0 },
    { "ruleId": "XP009", "count": 11, "suppressed": 0 }
  ],
  "skippedFiles": 0
}
```

- Every property is always written, except the dates, which are absent when there is nothing to date. `findings` is sorted by `ruleId`, ordinal; it may be empty.
- Same versioning rules as the other schemas (`schema/README.md`): additive within a major, readers ignore unknown properties. It becomes a public contract at the first release.
- No timestamp of the `stats` call: the same history gives the same bytes.

Diagnostics go to stderr through `DiagnosticPrinter`, once each, as other commands. They may name files on the history branch (XPD013), so a team can fix them. Stderr is not part of the totals (§7).

## 5. Findings counts: the change file

PR checks write no history, so their findings can't be counted. `record` runs on the default branch after a merge, so it analyzes the change it records instead. The counts are therefore **findings on merged changes**: what reached the default branch, not what PR checks caught and the author fixed.

### 5.1 Which change

H's first-parent change: P → H. For a merge commit that is the whole merged PR; for a squash merge, the squashed PR. Only on push runs (`RunEvent.Push`, Spec 008 §3.2): a scheduled or manual run re-tests a commit a push already brought.

One change file per commit: its path is `changes/<xx>/<H>.json`, where `xx` is H's first two hex characters, so the first job to write it wins and every later job of the same commit (other legs, re-runs) gets `AlreadyExists`. A change is counted once, however many jobs record it. `compact` folds change files into `state.changeTotals` after `retainDays` and deletes them (§5.4); a re-run of that commit's push job after that would count it again. Rare, and accepted.

A push of several commits at once (a rebase merge, a direct push) records only its tip, so the commits before it are not counted. The counts are a lower bound. Push events' `before` SHA would cover them, but Azure DevOps has none and the diff would then span several changes; left out.

### 5.2 The change stage in `record`

A new stage in Spec 040's pipeline, after the projection (Spec 040 §4.7) and only when at least one run file is left to append. In order:

0. **Event.** Not a push run (`context.Event` isn't `Push`): skip, verbose line.
1. **H.** `git rev-parse HEAD`. When `context.CommitSha` is set and differs: XPD072 (``HEAD is not the run's commit``), skip.
2. **Already counted.** The snapshot from Spec 040 §4.6 lists `changes/<xx>/<H>.json`: skip, verbose line. A missing ref (first run) goes on.
3. **P.** The first `parent` line of `git cat-file commit H`, which lists parents in a depth-1 clone too. A root commit has none: skip, verbose line.
4. **Analyze.** `DiffPipeline.Analyze` (Spec 027 §9) in Spec 011's `Commits` CI mode with `ChangeRequest.FirstParent` set (Spec 011 §4.1 rule 0): B is P and M is P, with no `merge-base` call and no deepening. A depth-1 clone lists H in `.git/shallow`, so git sees H without parents and a merge-base would fail and deepen; the diff and the config read need only P's and H's trees. P missing locally is fetched once with `--depth=1`, as Spec 011 §4.1 fetches a SHA base. An invalid `.xping.yml` at P gives the base defaults and XPD012 (Spec 005 §10), and the change is still counted. Then `CheckEvaluation.Evaluate(diff, sides: null, results: null, baselines: null, fingerprints, AuthorshipVerdict.Unknown, …)`, with the fingerprint search `check` uses (Spec 033). Same rules, same config sides (base at P, head at H), same policy as a PR check. No results and no history, so XP005 never fires here.
5. **Count.** Per `ruleId`: the resolved findings of `Evaluation.Policy` (levels `info`, `warn`, `block`; `off` is already dropped, Spec 019) and the suppressed ones.
6. **Write.** `HistoryJson.Write(ChangeFile)` (an overload beside `Write(RunFile)`). The file goes into the same `AppendRunsAsync` call as the run files (Spec 040 §4.8): one commit. `Added` prints one stdout line after the run lines: ``Counted change 3f2b9c1: 2 findings, 1 suppressed.`` (short SHA, Spec 034 §2; the noun agrees with its count, `, <n> suppressed` is left out when zero: ``Counted change 3f2b9c1: 0 findings.``). `AlreadyExists` (a sibling job won the race) is a verbose line, never XPD057. A split append (Spec 040 §4.8) that fails names only the run files not written.

Of the analysis's own diagnostics only XPD012 (an invalid `.xping.yml` at P) reaches stderr; the rest (XPD015, XPD029, XPD030 and the like) go to the verbose log. They describe a change already merged, which nobody can act on from the default branch's job.

Failures never change `record`'s exit code:

- `DiffInputException` (XPD024: P can't be fetched or read): one XPD072 with the first error's message, e.g. ``Change 3f2b9c1 not analyzed: <message>. Its run is recorded; its findings are not counted.`` The run files are still appended.
- Any other exception in the stage (a git call in steps 1–3 failing, a bug in a rule): also XPD072, with the exception type in the message and the stack trace in the verbose log. The run files are still appended. Unlike Spec 040 §6.3's "a bug is a bug", an optional count must never cost a run in history or turn the default branch red. Cancellation still propagates (exit 130).

The stage logs its time as `change` through Spec 038's `StageClock` (`CheckStages.Change`, after `history`; `record` only, Spec 038 §7.1). It adds the diff pipeline's time to the default-branch job (seconds for a typical change, Spec 011 §12; Spec 009). `record` has no budget. Step 2 only sees files already on the snapshot, so matrix legs that record at the same moment each run the analysis, and all but one get `AlreadyExists`.

The authorship verdict is `unknown`: a push is no PR, so `stats` doesn't run Spec 050's detection and the agent overlay (Q18) never applies, and levels may differ from what the PR check showed. The counts don't depend on levels (§5.3).

### 5.3 The file

```json
{
  "schemaVersion": "1.0",
  "kind": "change",
  "producer": { "name": "xping", "version": "2.0.0" },
  "commitSha": "3f2b9c1e…",
  "parentSha": "a1b2c3d4…",
  "recordedAt": "2026-11-30T10:07:12.000Z",
  "findings": [
    { "ruleId": "XP001", "count": 1, "suppressed": 1 },
    { "ruleId": "XP003", "count": 1, "suppressed": 0 }
  ]
}
```

| Property | Req. | Rule |
|---|---|---|
| `commitSha`, `parentSha` | yes | H and P, 40 or 64 lowercase hex (Spec 006 §5.4). |
| `recordedAt` | yes | When `record` wrote it. Information only; `stats` takes the span of changes from it. |
| `findings` | yes | One item per rule with a finding or a suppressed finding, sorted by `ruleId`, each `ruleId` once. Always written; empty means "analyzed, nothing found". One item per line (Spec 006 §2's canonical form, `findings` added to its list). |
| `findings[].ruleId` | yes | Matches `^XP[0-9]{3}$`. |
| `findings[].count`, `suppressed` | yes | Integers ≥ 0, at least one of them > 0. |

Never written: messages, paths, test names, levels, suppression reasons, PR or author data. Only rule IDs and counts.

`HistoryJson.ReadChange` (beside `ReadRun`) validates it as Spec 006 §9.3 does for other files (schema, size, duplicates, `kind`, major) and, beyond the schema, that the path is `changes/<xx>/<commitSha>.json` with `xx` the SHA's first two characters. A file that fails is invalid (XPD013) and skipped.

### 5.4 The history format (Spec 006)

- A new file kind, `change`, in `schema/history.schema.json`, under a new folder `changes/`, sharded by the SHA's first two characters (256 folders, as `stats/tests/`), so a `record` append rewrites one small subtree. Nothing is released, so it is added to version 1.0 without a bump.
- `IHistoryStore.AppendRunAsync` and `AppendRunsAsync` accept paths under `runs/` and `changes/` (Spec 006 §11). A change file is never edited.
- **Folded by `compact`.** A new step in Spec 006 §7.6, after retention: every valid change file with `recordedAt` before `now − retainDays` is added to `state.changeTotals` (§6) and deleted, in the same compaction commit. So `changes/` holds about `retainDays` of commits (30 a day for 90 days: 2 700 files, about 190 KB of tree, which `check`'s blobless fetch downloads, Spec 006 §12), far below Spec 026 §5.2's 200 000-entry cap, and never grows with the history's age. Invalid change files are left in place and reported, as invalid run files (Spec 006 §7.6 step 3). So is a valid file, in path order, whose counts would push a `changeTotals` sum past 2³¹ − 1 (only forged files can, §14), so `compact` never fails on one. The compaction commit may delete under `changes/` (Spec 006 §11, Spec 026 §6.5).
- Read by `stats` (all of it), `record` (whether H's file exists), `compact` (to fold) and `history verify`; never by `check`.
- `history verify` (Spec 084) checks change files: added only by `record`, deleted only by a compaction that folded them into `state.changeTotals`, never edited, valid.

## 6. State additions: `prunedRuns` and `changeTotals`

Both in `stats/state.json`, written only by `compact` (`HistoryCompaction.Plan`, Spec 006 §7.6), replayed by `history verify` with the rest of the file.

**`prunedRuns`.** Retention deletes run files (Spec 006 §10), so counting files undercounts. `prunedRuns` is the number of folded run files retention has deleted over the history's life: the stored value plus the folded files this compaction deletes. Pending runs dropped at §7.6 step 1 (before `prunedBefore`) don't count: their job is already counted. Required, an integer ≥ 0, `0` until retention first deletes a file.

**`changeTotals`.** The change files `compact` has folded (§5.4):

```json
"changeTotals": {
  "analyzed": 1520, "withFindings": 31,
  "firstRecordedAt": "2026-03-10T09:12:00.000Z", "lastRecordedAt": "2026-09-01T17:40:03.000Z",
  "findings": [ { "ruleId": "XP001", "count": 18, "suppressed": 4 } ]
}
```

Same rules for `findings` as a change file (§5.3), summed per `ruleId`; always written, possibly empty (Spec 006 §2). `withFindings` counts folded files with an item whose `count` > 0, as §4.4. Absent until the first change file is folded. Invariants (Spec 006 §9.3): `withFindings ≤ analyzed`, `analyzed ≥ 1`, `firstRecordedAt ≤ lastRecordedAt`.

## 7. Privacy

The output (stdout, `--output`, text and JSON) holds only:

- numbers and `yyyy-MM-dd` dates;
- rule IDs, and rule titles from this CLI's own catalog;
- the CLI's name and version;
- fixed wording from this spec.

Never: the repository, the history ref name, branch names, commit SHAs, run IDs, test keys or names, environment keys, job names, paths, users, messages. Rule IDs are read from history, which is untrusted (Spec 006 §9.3), so only IDs matching `^XP[0-9]{3}$` reach the output (§5.3); an invalid one makes its file invalid.

`stats` makes no network call (§4.2) and writes nothing but `--output`.

## 8. Exit codes

| Code | When |
|---|---|
| 0 | Totals printed, including an empty history (a ref with `meta.json` and nothing else) and skipped files. |
| 2 | XPD017 (not a git repo), XPD009 or XPD003 (config), XPD043 (ref is the default or current branch), XPD071 (no usable history, §4.2, §4.3), XPD046 (`--output` not written). |
| 64 | Parse errors, `--format sarif` included. |
| 70 | An unexpected exception (XPD018). |
| 130 | Cancelled. |

Precedence as Spec 040 §6.4: 130 > 64 > 70 > 2 > 0. `stats` never exits 1. No new exit code.

## 9. C# API

```csharp
// Xping.Core/Stats: the report, read by the writers (Reporters may not reference History).
public sealed record StatsReport(
    DateOnly? FirstRun, DateOnly? LastRun, DateOnly? LastCompaction,
    long Runs, long TestResults, long FlakyResults, long FailedResults,
    int Tests, int Environments,
    int ChangesAnalyzed, int ChangesWithFindings, DateOnly? FirstChange, DateOnly? LastChange,
    IReadOnlyList<RuleFindingCount> Findings,   // sorted by RuleId, ordinal
    int SkippedFiles)
{
    public const string CurrentSchemaVersion = "1.0";
}

public sealed record RuleFindingCount(string RuleId, long Count, long Suppressed);

// Xping.History/Model
public sealed record ChangeFile(HistoryProducer Producer, string CommitSha, string ParentSha,
    DateTimeOffset RecordedAt, IReadOnlyList<ChangeFindingCount> Findings);
public sealed record ChangeFindingCount(string RuleId, int Count, int Suppressed);
public sealed record ChangeTotals(int Analyzed, int WithFindings, DateTimeOffset FirstRecordedAt,
    DateTimeOffset LastRecordedAt, IReadOnlyList<ChangeFindingCount> Findings);
// StatsState gains: public required long PrunedRuns { get; init; }  public ChangeTotals? ChangeTotals { get; init; }

// Xping.History/Reading
public static class HistoryTotals
{
    public static StatsReport Compute(HistoryView view, IReadOnlyList<ChangeFile> changes, int skippedChangeFiles);
}
// HistoryView gains: StatsState? State, IReadOnlyList<string> PendingRuns (paths folded in memory),
// int SkippedFiles (XPD013 skips while loading).

// Xping.Reporters/Stats
public static class StatsTextWriter { public static void Write(StatsReport report, ProducerInfo producer, TextWriter writer); }
public static class StatsJsonWriter { public static void Write(StatsReport report, ProducerInfo producer, Stream stream); }
public static class StatsOutput   // Spec 034 §3's destinations: stdout (JSON as bytes to its stream) or an atomic --output file
{
    public static Task<IReadOnlyList<Diagnostic>> WriteAsync(StatsReport report, ProducerInfo producer, ReportFormat format,
        ReportDestination destination, MessageScrubber scrubber, CancellationToken cancellationToken);   // XPD046 on a write failure
}

// Xping.Cli/Stats
internal sealed record StatsOptions(string? HistoryRef, ReportFormat Format, string? Output);
internal sealed class StatsPipeline
{
    // Git runs only in the store and its ref guard (HistoryStores, whose GitRunner comes from DI); no clock is read.
    public StatsPipeline(CliContext cli, IHistoryStoreFactory stores);
    public Task<int> RunAsync(StatsOptions options, CancellationToken cancellationToken);
}
// IReporterFactory gains ReportDestination Destination(string? outputPath), so stats writes where check's reporters do.
// producer.version is the SemVer without build metadata.

// Xping.Cli/Record
internal sealed class ChangeStage
{
    // rules: null runs check's list through CheckEvaluation (the only reference to CheckRules.All); tests pass their own.
    public ChangeStage(GitRunner git, AnalyzerSet analyzers, IReadOnlyList<IRule>? rules, TimeProvider time, ILogger log);

    // §5.2. File is null when skipped; Diagnostics holds XPD072 when analysis failed, XPD012 for an invalid base config.
    public Task<ChangeStageResult> RunAsync(
        ProviderContext context, IHistorySnapshot? snapshot, string repoRoot, CancellationToken cancellationToken);
}

internal sealed record ChangeStageResult(   // Change feeds the stdout line
    ChangeFile? Change, KeyValuePair<string, ReadOnlyMemory<byte>>? File, IReadOnlyList<Diagnostic> Diagnostics);
// RecordPipeline takes a ChangeStage; RecordPipeline.Create(cli, limits, git, rules) builds it over the same GitRunner.
```

`HistoryPaths` gains `Changes = "changes/"` and `Change(string commitSha)`. `HistoryJson` gains a `Write(ChangeFile)` overload and `ReadChange`.

## 10. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| Where the findings counts live | A change file per commit (`changes/<xx>/<H>.json`, §5), not a field in the run file as the breakdown proposed. There is one run file per job and environment, so per-run counts would count a change once per leg, and retention deletes run files after 90 days, so lifetime counts would be lost. A file named by commit deduplicates by path and is never pruned. |
| Which change | First parent → H (§5.1), diffed directly without a merge base. No new provider field; a multi-commit push counts only its tip (lower bound). |
| A failure in the change stage | Always XPD072, never exit 70 (§5.2). Counting is optional; the run is not. |
| `changes/` layout | Sharded by SHA prefix (§5.4), as `stats/tests/`. |
| Which findings | After policy, by rule: resolved findings (any level) and suppressed ones, separately (§5.2). No levels: they depend on the authorship verdict, which a push doesn't have. |
| Where `stats` reads | The local ref only, never a fetch, no provider (§4.2). Meets the breakdown's "no network calls" test literally and works the same everywhere. A CI job that wants totals fetches the ref with git first. |
| No history | XPD071, exit 2 (§4.2). Zeros would be pasted by mistake. |
| Lifetime runs | `state.prunedRuns` (§6), not a count of run files on the branch. |
| Keeping `changes/` bounded | `compact` folds change files older than `retainDays` into `state.changeTotals` (§5.4). Unbounded, the folder would grow past Spec 026's 200 000-entry tree cap on a busy repo, and every PR fetch pays for its tree. |
| Which events count | Push runs only (§5.1). Scheduled and manual runs re-test commits a push brought, and after folding would count them again. |
| `--format json` | Yes, with its own schema, `schema/stats.schema.json` (§4.5). Agents and survey scripts read it; AGENTS.md wants JSON output versioned. |
| Dates | Days only, no times (§2). |
| Last compaction | Shown (§4.5), as Spec 041 §13 suggested. |
| Config source | The working tree, as other local commands (§4.1). |
| A change `record` can't analyze | XPD072, the run still recorded, exit unchanged (§5.2). |
| Complexity | M, not S: a history format addition and a `record` stage come with the command. |

## 11. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD071 | `StatsHistoryUnavailable` | error | `stats` has no usable history: no local ref (with the fetch command), a ref that isn't Xping history, or a history it can't read (§4.2, §4.3). Exit 2. |
| XPD072 | `ChangeNotAnalyzed` | warning | `record` couldn't analyze the change it records (§5.2). The run is recorded; the change isn't counted. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers them. XPD070 is Spec 080's; these are the next free codes.

## 12. Tests

### 12.1 Unit

`Xping.History.Tests`:

- `HistoryTotalsMatchTheFixture` (`samples/stats/history/`: every row of §4.4 against hand-counted values) / `AnEmptyHistoryHasZerosAndNoDates` / `PrunedRunsCountInRuns` / `AFingerprintAliasCountsAsOneTest` / `PendingRunsCount`
- `TheChangeFileValidates` / `WritingAChangeFileIsCanonical` / `AChangeFileNotNamedByItsCommitIsInvalid` / `ARuleIdOutsideThePatternIsInvalid` / `AnAllZeroFindingIsInvalid` / `AnEmptyFindingsListIsValid`
- `RetentionAddsToPrunedRuns` / `DroppedRunsDoNotCountAsPruned` / `ACompactionThatDeletesNothingKeepsPrunedRuns`
- `OldChangeFilesFoldIntoChangeTotalsAndAreDeleted` / `ChangeFilesInsideRetentionStay` / `AnInvalidChangeFileIsNeitherFoldedNorDeleted` / `AChangeFileThatOverflowsTheTotalsIsNeitherFoldedNorDeleted` / `TotalsAddChangeTotalsAndChangeFiles` / `ACompactionCanDeleteAChangeFileItFolded`
- Store contract (Spec 006 §14): `AppendOutsideRunsIsRefused` becomes `AppendOutsideRunsAndChangesIsRefused`; new `AChangeFileIsAppendedWithTheRuns`.
- Verifier (`Xping.History.Tests/Verification`, Spec 084 §13.1, which lands first and leaves `TODO(spec 083)`s): `AWrongPrunedRunsIsReported` / `AWrongChangeTotalsIsReported` / `AFoldedChangeFileKeptIsReported` / `AnInvalidChangeFileAtTheTipIsReported`, the change-file case of `ACompactionRebuiltOnANewerTipPasses`, and change files folded in `AnUntouchedHistoryPasses`. Phase 1 reads change files with this spec's reader in `ParsedBlobs.ValidAsync` and adds old change files to the replay's candidates (Spec 084 §4.3 step 5).

`Xping.Reporters.Tests/Stats`:

- `TheTextReportMatchesTheGolden` / `TheJsonReportMatchesTheGolden` / `TheJsonValidatesAgainstTheSchema` / `EmptyStatesAreWorded` / `AnEmptyHistoryPrintsNoRate` / `AnUnknownRuleIdHasNoTitle` / `SuppressedIsLeftOutWhenZero` / `TheRateUsesSpec025Format` (theory: `<0.1 %`, `>99.9 %`, `6.1 %`)
- `TheSchemaVersionsMatchTheCode` (Spec 007 §10, in `Xping.Cli.IntegrationTests/SchemaCompatibilityTests`) gains `stats.schema.json` and `StatsReport.CurrentSchemaVersion`; `stats.schema.json` gets a baseline in `SchemaBaselines/`.

### 12.2 End to end (`Xping.Cli.IntegrationTests/Stats`)

`TempGitRepo` (Spec 011) with the fixture pushed to a local bare repo and fetched into `refs/remotes/origin/<ref>`.

- **Breakdown acceptance:**
  - `AFixtureHistoryGivesTheExpectedTotals` (text and JSON goldens).
  - `TheOutputHasNoIdentifyingStrings`: every identifying value in the fixture carries a unique marker (`zq7` in the repository, history ref, branch, job, environment, namespace, class and method names, paths and user; commit SHAs and run IDs are distinct hex and digit strings that can't occur in counts). Neither format's output contains `zq7` (case-insensitive), any SHA or its 7-character short form, or any run ID as a whole token. Markers, not the raw values, so a job named `test` can't match the fixed word "Tests".
  - `StatsMakesNoNetworkCall`: `origin`'s URL points at a path that doesn't exist; `stats` succeeds. A recording `GitRunner` (a shell script that logs and runs git, registered in DI, where `HistoryStores` takes its runner from; skipped on Windows) shows no `fetch`, `ls-remote`, `push` or `remote` call, and every call has `GIT_NO_LAZY_FETCH=1` (the ref guard's calls set it too, as the store does). The test's workspace is a stub, so it runs no git. The pipeline resolves no provider adapter: the test replaces every adapter in DI with one that throws and sees no call. No HTTP client is registered in DI for a command to resolve.
- The tests that check diagnostic codes run `StatsPipeline` directly (stderr prints messages, not codes); the goldens, the privacy and no-network tests and `FormatSarifIsAUsageError` run the whole CLI.
- The fixture's names carry `zq7` (`RegenerateStatsHistory` writes them); variants (an invalid shard, a newer major) are edits of it made in the test.
- `NoLocalRefIsXPD071AndExit2` (the message has the fetch command) / `ARefWithoutMetaIsXPD071` (a code branch as `--history-ref`) / `ANewerMajorChangeFileIsXPD014AndXPD071` / `AMissingBlobIsXPD042AndXPD071` (a blobless clone) / `ANewerMajorIsXPD014AndXPD071`
- `AnInvalidShardIsSkippedAndCounted` (XPD013, exit 0, `skippedFiles: 1`, the text's `Skipped` line)
- `TheHistoryRefOptionWins` / `AnInvalidWorkingTreeConfigExits2` / `AHistoryRefOnTheDefaultBranchExits2` / `FormatSarifIsAUsageError` / `OutputGoesToTheFileOnly` / `AnUnwritableOutputExits2`

### 12.3 `record` (`Xping.Cli.IntegrationTests/Record`, Spec 040 §11.2's setup)

- `RecordWritesAChangeFileWithTheRunFiles` (one commit holds both; the fixture change removes an assertion and adds a suppressed skip: `XP001 1/0`, `XP003 0/1`)
- `ASecondJobOfTheSameCommitDoesNotAnalyzeAgain` (the file is on the tip: no diff stage run, one change file) / `TwoLegsRacingWriteOneChangeFile` (`AlreadyExists` for the loser, no XPD057)
- `AParentThatCannotBeFetchedIsXPD072AndTheRunIsRecorded` (exit 0)
- `AShallowCheckoutNeverDeepens` (depth-1 clone: one `--depth=1` fetch of P, no `--deepen`) / `AnExceptionInTheChangeStageIsXPD072AndTheRunIsRecorded` (a throwing rule: exit 0, run file on the tip)
- `AScheduledRunWritesNoChangeFile`
- `ARootCommitWritesNoChangeFile` / `HeadDifferentFromTheRunCommitIsXPD072`
- `AChangeWithNoFindingsWritesAnEmptyList`
- `NothingRecordedMeansNoChangeFile` (XPD058: no analysis runs)

## 13. Code changes

| Where | Change |
|---|---|
| `schema/history.schema.json`, `schema/README.md` | `kind: change` (§5.3); `state.prunedRuns`, `state.changeTotals` (§6); README lists five kinds. |
| `samples/history/stats/state.json` and every other `state` fixture | `prunedRuns` added (now required). |
| `schema/stats.schema.json` (new), `schema/README.md` | §4.5; README row "v1.0 (Spec 083), unreleased". |
| `Xping.History/Model`, `Serialization`, `HistoryPaths.cs` | `ChangeFile`, `ChangeFindingCount`, `ChangeTotals`, `StatsState.PrunedRuns`, `StatsState.ChangeTotals`; `HistoryJson.Write(ChangeFile)`, `ReadChange`; `HistoryPaths.Changes`, `Change`. |
| `Xping.History/Fold/HistoryCompaction.cs` | `prunedRuns`; folding and deleting old change files into `changeTotals` (§5.4, §6). |
| `Xping.History/Stores` | Append accepts `changes/` (§5.4); `InMemoryHistoryStore` and the contract suite. |
| `Xping.History/Reading` | `HistoryTotals`; `HistoryView.State`, `PendingRuns`, `SkippedFiles`. |
| `Xping.Core/Stats` | `StatsReport`, `RuleFindingCount`. |
| `Xping.Core/Statistics/RateText.cs` | Public rate formatter moved out of `BaselineText` (§2). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD071, XPD072. |
| `Xping.Reporters/Stats` | `StatsTextWriter`, `StatsJsonWriter`. |
| `Xping.Cli/Commands/StatsCommand.cs` (new), `XpingApp.cs` | The command (§3), added to the root. |
| `Xping.Cli/Stats` | `StatsOptions`, `StatsPipeline`. |
| `Xping.Cli/Record` | `ChangeStage` (§5.2), called by `RecordPipeline` before the append. |
| `Xping.History/Git/GitHistoryStore` | Append accepts `changes/`; a compaction may delete under `changes/` (Spec 026 §6.2, §6.5). |
| `docs/reference/commands.md` | Regenerated (Spec 046). |
| `docs/reference/history.md` | "Change files" and `prunedRuns`; a "Sharing totals" section: run `stats`, check the output, paste it. |
| `samples/stats/` | `history/` (a small tree with retention already applied, aliases, an invalid shard in a separate variant, change files) and the goldens. |

No new config key, package or exit code.

### Out of scope

- Any upload, and the survey itself (Q6).
- A time filter (`--since`), per-level counts, per-environment breakdowns. Additive later.
- Backfill writing change files for old commits: not written (Spec 052 §14).
- PR-check counts: PR checks write no history (Q7).

## 14. Risks

- **Teams may not share.** The public signals of pre-spec §11.10 carry most of the measuring.
- **Lower bound.** Multi-commit pushes count only the tip (§5.1); changes whose analysis failed (XPD072) aren't counted. The output says "analyzed", not "merged".
- **A re-run of an old push job** after its change file was folded counts the change twice (§5.1). Needs a CI re-run more than `retainDays` after the push.
- **Without `compact`**, change files are never folded and `changes/` grows (as run files do, Spec 041 §13).
- **`record` gets slower.** The diff pipeline runs once per pushed default-branch commit, or once per leg when legs record at the same moment (§5.2). A large merge can take tens of seconds; Spec 011 §12's targets apply. A team that objects has no switch yet; a config key is additive.
- **Fetching P by SHA** on Azure Repos is unverified (Spec 011 §16). If refused, shallow Azure DevOps jobs give XPD072 on every commit until the checkout is deeper.
- **Forged counts.** Anyone with the writer credential can write change files (Q7). The totals are the team's own and only shared by them, so a forgery fools only themselves.
- **The full read is slow on large histories** (Spec 006 §12.1: 8.5 s). Acceptable for an ad-hoc command.

## 15. Conflicts found while writing this spec

- **The breakdown put the counts in the run file.** A per-commit change file instead (§10). Spec 006 §13's row said the same; updated.
- **Spec 006 §3 said nothing else on the branch is read**, and §11 allowed appends under `runs/` only. Both widened to `changes/` (§5.4). Spec 006 updated.
- **Spec 006 had no lifetime run count.** `state.prunedRuns` added (§6). Specs 006 and 041 updated.
- **Spec 006 §7.6 and §11 let a compaction delete only `runs/`.** It now folds and deletes old change files (§5.4); Specs 006 and 026 §6.5 updated.
- **Spec 026 §3.2 reads a branch without `meta.json` as empty history.** `stats` checks `meta.json` itself and refuses (§4.2), since zeros would mislead.
- **Spec 040 §4.9 and §6.2** had no change line or XPD072 row. Updated.
- **Spec 026 §4.1 listed `stats` among the commands that read history with the job's credential.** `stats` never fetches (§4.2). Spec 026 updated.
- **Spec 005 §10 had `stats` read only `history.ref`.** It reads `history` (`ref` and `window`, which `HistoryView` needs). Spec 005 updated.
- **Spec 040 left the counts out of scope.** It now runs the change stage (§5.2). Spec 040 updated.
- **Spec 011 §4 always took a merge base,** which fails on a depth-1 clone when the base is H's own parent. `ChangeRequest.FirstParent` (rule 0) added for `record` (§5.2). Spec 011 updated.
- **Spec 005 §10 said both config sides are one file on default-branch runs.** Not for `record`'s change stage, which reads P and H. Spec 005 updated.
- **Spec 084's breakdown entry checked run files only.** Change files and `prunedRuns` added.
- **Breakdown dependencies** missed 005, 007, 008, 011, 025, 027, 033, 034, 038, 039 and 041. Updated.
- **Spec 041** had no change files in its plan or output. `FoldedChanges` and one output line added.
- **Spec 025's `BaselineText`** is internal to Core; its rate formatting moves to a public `RateText` for the reporters (§2). Spec 025 updated.

## 16. Implementation phases

Built on `feat/spec-083-stats` off `main`, one branch per phase (`phase/spec-083-stats/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Format | `1-format` | §5.3, §5.4, §6: the change file, `prunedRuns`, `changeTotals` and their compaction, the store contract, `HistoryView` additions, `HistoryTotals`, `StatsReport`. | §12.1 `Xping.History.Tests`. | — (Spec 006 [in `main`], Spec 026 phase 1 [`AppendRunsAsync`]; Spec 041's output line follows when 041 is built) |
| 2. Command | `2-command` | §3, §4, §7, §8, the writers, `stats.schema.json`, XPD071, the docs. | §12.1 reporters, §12.2. | 1 (Spec 026 phase 2, Spec 034) |
| 3. Record | `3-record` | §5.1, §5.2: `ChangeStage`, XPD072. | §12.3. | 1 (Specs 008, 033, 038 [`StageClock`], Spec 027 phase 1, Spec 040 phase 1) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
