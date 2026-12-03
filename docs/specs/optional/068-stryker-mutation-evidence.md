---
spec: "068"
status: on-hold
depends_on: ["001", "002", "003", "004", "007", "017", "018", "019", "023", "027", "028", "034", "038", "039", "046"]
---

# Spec 068: Stryker Mutation Evidence

> **On hold (2026-12-03): optional.** It is optional (work-breakdown section 7) and waits on demand or a decision, not on build work (PR #138). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §3 "opt.", §9 "Mutation", §10 "Advanced rule packs"; Q19, Q26). This file says exactly what to build. Optional: built by demand after about 10 active teams (milestone M6), and only once O1 (§17) is decided.
> Contract: the reader `StrykerReportReader` in `Xping.Evidence/Mutation` (§4), the input model `MutationEvidence` in `Xping.Core/Rules/Mutation` (§5), the options `--mutation` and `--mutation-base` on `check` (§6), and the rule `MutantsSurvivedRule` (XP011) in `Xping.Core/Rules/MutantsSurvived` with its evidence kinds and messages (§7, §8). Projects: `Xping.Core`, `Xping.Evidence`, `Xping.Reporters`, `Xping.Cli`.
> Three new diagnostics: XPD086 `MutationReportUnusable` (warning), XPD087 `MutantsNotCompared` (info) and XPD088 `MutationReportNotFound` (warning). One new rule ID, XP011, reserved in Spec 004 §3.3 now. Additions to closed sets: `RuleInput.Mutations` and evidence `source: mutation` (Spec 004), each a Spec 007 minor bump. One new `inputs.mutation[]` field in the check result (Spec 007 §3.2). No new exit code, config key, package or history field.

## 1. Summary

Mutation testing measures what a test checks by its effect: it changes the production code (a mutant) and sees whether some test fails (the mutant is killed). Stryker exposed a weak test the pilot scored high (pre-spec §1). This spec lets Xping use that evidence without running it:

- **The customer's CI runs Stryker** and pays its runtime. Xping never runs Stryker, never downloads a report, and stores nothing about mutants. It reads report files the job already has on disk: one or more from the PR's base and one or more from its head (§3).
- **One rule, XP011 `mutants-survived`**: a changed test killed mutants on base, and on head those mutants survive. "3 of the 12 mutants this test killed on base now survive." The diff rules (XP001–XP004) say *what* was weakened; XP011 says the weakening *let real faults through*. Pre-spec Problem 2's "mutation score 78 % → 31 %" is this signal.
- **Deterministic.** Same two reports and the same diff give the same findings. A mutant is compared only when both reports were made on the same text of its file (§7.2). A mutant can still survive because *another* file changed (in the PR, or on `main` after a stale base report), so a finding is `high` only when no report file changed between the sides (§7.6).

The reader handles the public, versioned [mutation-testing-elements report schema](https://github.com/stryker-mutator/mutation-testing-elements/tree/master/packages/report-schema) (versions 1 and 2), which every Stryker (.NET, JS, Scala) writes. Xping's first version joins its tests to C# tests only, since only C# has facts (§4.5).

## 2. Conventions

As Spec 004 §2 and Spec 028 §2 (group, side). Also:

| Term | Meaning |
|---|---|
| Report | One mutation-testing-elements JSON file (Stryker's `json` reporter). |
| Side | `base` (`--mutation-base`) or `head` (`--mutation`). Each side is one or more reports, merged (§4.6). |
| Source hash | SHA-256 of a report file's `source` text, UTF-8, BOM dropped, `\r\n` and `\r` turned into `\n`. |
| File pair | A base report file and a head report file with the same source hash (§7.2). |
| Mutant key | `(mutatorName, replacement ?? "", start.line, start.column, end.line, end.column)` inside one file pair. Stryker's mutant `id` is never used: it differs between runs. |
| Killed set of a group | The base mutants of its file pairs with status `Killed` whose `killedBy` names one of the group's `Old` versions (§7.3). |
| Survived | A mutant of the killed set whose head counterpart has status `Survived` or `NoCoverage`. |

## 3. Where the reports come from

Xping reads files; how they get there is the customer's pipeline. The guide (§13) shows this setup for Stryker.NET, checked against the Stryker.NET version phase 1 pins:

- **Base report.** A full Stryker run on the default branch with the `json` reporter, kept by the customer's CI (a cache or artifact keyed by commit, or Stryker's own `--with-baseline` storage on disk, Azure Files or S3). The PR job restores it to disk before `xping check`. Any recent default-branch commit works: files that changed since are left out (§7.2), and their change lowers the findings to `medium` (§7.6). The base report of the PR's merge base gives the most `high` findings.
- **Head report.** A Stryker run on the PR head. **A full run is recommended.** `--since:origin/<default>` is the cheap one (Spec 064 §5.3: a PR checkout has no local `main`): Stryker then retests the mutants that tests in a changed test file cover *on head*. XP011 reads the mutants a test killed *on base*, so a weakening that removes coverage (the class under test mocked, a call dropped) leaves those mutants untested: no result, left out (§7.4), and XP011 is silent. A full run shows them as `NoCoverage`, which counts. XP004 still reports the mock. `--with-baseline` copies base results for mutants it doesn't retest, so it misses the same cases.
- **`--disable-bail` on the base run.** By default Stryker stops a mutant at its first failing test, so `killedBy` names one killer, chosen by test order. A survived mutant is still survived; only which changed test gets the finding depends on it (§15).
- **Coverage analysis `perTest`** (Stryker.NET's default), which diff mode needs to pick the tests.

What Spec 064 found applies: Stryker can't start when its initial test run fails (a red test job), so a PR with a failing test has no head report: the pattern finds no report (XPD088) and XP011 is silent. Timing tests that fail under instrumentation are filtered out of the Stryker run by the customer (Spec 064 §5.1).

Xping makes no outbound call for any of this. Restoring the base report uses the CI provider's own cache or artifact steps, outside Xping (AGENTS.md hard rules).

## 4. Reading a report (`Xping.Evidence/Mutation`)

```csharp
public sealed class StrykerReportReader
{
    // No IO but reading the file and §4.2's existence check under repositoryRoot. Errors are diagnostics;
    // exceptions only for bugs and cancellation.
    public Task<MutationReadResult> ReadAsync(string path, string? repositoryRoot, CancellationToken ct);
}

public sealed record MutationReadResult(MutationReport? Report, IReadOnlyList<Diagnostic> Diagnostics);

// Merges one side's reports (§4.6); adds their Dropped counts together.
public static class MutationMerge { public static MutationReport Merge(IReadOnlyList<MutationReport> reports); }
```

Not an `IEvidenceImporter`: a report holds no test executions and makes no session (Spec 001 §7: "Stryker gets its own contract"). `EvidenceFormat.StrykerJson` is removed; a Stryker report passed to `--results` stays XPD001.

### 4.1 Size and parsing

- At most 256 MiB per file (a report embeds every source file). Larger: XPD002, "over 256 MiB". Read with `Utf8JsonReader` in one streaming pass; `source` texts are hashed as they stream, never kept.
- Malformed JSON, a missing required field (`schemaVersion`, `thresholds`, `files`; per file `language`, `source`, `mutants`; per mutant `id`, `mutatorName`, `location`, `status`): XPD002, naming the JSON path.
- `schemaVersion` must match `^[0-9]{1,9}(\.[0-9]{1,9}){0,2}$` (ASCII digits, bounded, so the major always parses), else XPD002 (an invalid `schemaVersion`, as for every reader). A major other than 1 or 2 (the schema's own range): XPD003, naming it. Unknown properties are ignored at every level, so a newer minor reads.
- Property names are matched ordinally (the schema is camelCase). Nothing else in the file is read: `config`, `framework`, `system`, `performance`, `thresholds` values, `description`, `statusReason`, `duration`.

### 4.2 Files and paths

Each `files` entry becomes a `MutatedFile` with its source hash and two paths:

- `ReportPath`: the key as written, `\` turned into `/`. Used for merging and pairing ties (§4.6, §7.2). Never written to output: it may hold a runner path (Spec 007 §2).
- `RepoPath`: the repo-relative path on head, or null. Rooted (`/…`, a drive letter, UNC) and under `repositoryRoot` (compared without case when the root has a drive letter) → made relative. Relative and the report's `projectRoot` is rooted under `repositoryRoot` → combined, then made relative. Relative otherwise → kept when that file exists under `repositoryRoot` (the reader's one IO besides the file). Else null. `.` and empty segments are dropped and `..` resolved first; a result that leaves the root, or that `FindingLocation` would refuse (Spec 004 §4.2), is null. Only head mutants become locations (§8.1), so a base report from another runner (`D:\a\1\s\…`) needs no repo path.
- `ShownPath`: what output names the file by: `RepoPath`, else the last segment of `ReportPath` (the file name). Evidence, XPD087's sample paths and messages use it, so no runner or container path (`/home/runner/work/…`, `/src/…`) is written.

### 4.3 Mutants

Each mutant keeps its key fields, `status` and `killedBy`. `location` positions are 1-based with an exclusive end, the same as a Spec 003 `Span`; a position below 1 or an end before its start drops the mutant (XPD087 `invalid`). A `status` outside the schema's eight (`Killed`, `Survived`, `NoCoverage`, `CompileError`, `RuntimeError`, `Timeout`, `Ignored`, `Pending`) is read as `Pending` (no verdict, §7.4). `coveredBy`, `testsCompleted` and `static` are not read.

### 4.4 Tests

`killedBy` holds test IDs; `testFiles[*].tests[]` gives each ID its `name`. Only the **base** side needs them: the rule reads base `killedBy` (§7.3) and head status only (§7.4). A base report with killed mutants but no `testFiles`, or with no `killedBy` on any killed mutant, can't say which test killed what: XPD086, and that report is dropped; the other reports of the side are kept. Head reports are never dropped for it, and their test names are not resolved.

### 4.5 Names

Each test `name` becomes a run name with `TestNames.FromResult` (Spec 002 §4.3): the text before the argument list is split at its last `.` outside `<…>` into class and method; the argument list, if any, is dropped (cases of one method are one test here, as in facts). Then `TestNames.Open`. A name whose method isn't recovered (a custom display name) resolves to nothing: its kills count for no test (XPD087 `testUnresolved`). Phase 1 pins the name format Stryker.NET writes for xUnit, NUnit and MSTest with recorded reports (§11); if it differs from an FQN, the split is adapted there and this section updated.

`Mutant.KilledBy` is the sorted, distinct list of resolved run names (open form); IDs never leave the reader, since they are per report.

### 4.6 Several reports per side

First, within each report file, a mutant key that occurs more than once is ambiguous: all its mutants are dropped from that file (`keyAmbiguous`, XPD087). Two distinct mutants are never merged.

Stryker.NET writes one report per tested project (or one per solution run), often from parallel jobs with different checkout paths. All reports of one side are then merged into one `MutationReport`: files from different reports with the same source hash are one file when their `RepoPath`s are equal, or, when either has none, when their `ReportPath`s are each other's unique best match by trailing `/` segments shared (at least the file name). Files are grouped by these links as connected components, so the grouping doesn't depend on report order; a component with two files from one report isn't merged at all. Same-hash files that don't merge stay apart, for §7.2 step 3. Within a merged file, mutants with one key (one per report, after the step above) are one mutant, with `killedBy` unioned and the status of highest precedence: `Killed` > `Timeout` > `Survived` > `NoCoverage` > `CompileError` > `RuntimeError` > `Ignored` > `Pending`. So a source file mutated by two test projects' runs counts as killed when either project killed it. Files and mutants are ordered by `ReportPath`, then key, so input order never matters.

## 5. Model (`Xping.Core/Rules/Mutation`)

```csharp
// Built by MutationPairing.Build (§7.2), pure, before the rules run.
public sealed record MutationEvidence(IReadOnlyList<FilePair> Pairs, bool CodeChanged, MutationLeftOut LeftOut);

public sealed record FilePair(MutatedFile Base, MutatedFile Head);

// Counts per reason, from the reader and the pairing; the CLI turns them into XPD087 (§10).
public sealed record MutationLeftOut(int SourceChanged, int FileAmbiguous, int KeyAmbiguous, int TestUnresolved,
    int Invalid, IReadOnlyList<string> SamplePaths);

// Dropped: the reader's and the merge's counts (keyAmbiguous, testUnresolved, invalid), carried to LeftOut.
public sealed record MutationReport(IReadOnlyList<MutatedFile> Files, MutationDropped Dropped);
public sealed record MutationDropped(int KeyAmbiguous, int TestUnresolved, int Invalid, IReadOnlyList<string> SamplePaths);

public sealed record MutatedFile(string ReportPath, string? RepoPath, string ShownPath, string SourceHash, IReadOnlyList<Mutant> Mutants);

public sealed record Mutant(string Mutator, string? Replacement, Span Location, MutantStatus Status,
    IReadOnlyList<string> KilledBy);                       // run names, open form, ordinal

public enum MutantStatus { Killed, Survived, NoCoverage, Timeout, CompileError, RuntimeError, Ignored, Pending }
```

- In `Xping.Core` because rules read it (module boundaries: `Xping.Evidence` references Core, not the reverse).
- `RuleInputs` gains `MutationEvidence? Mutations`; `RuleInput` gains `Mutations`; `RuleContext.Mutations` throws `UndeclaredRuleInputException` like the others (Spec 004 §6.2, §7).
- `MutationPairing.Build(MutationReport base, MutationReport head)` in `Xping.Core/Rules/Mutation` does §7.2 once and adds both sides' `Dropped` counts to its own in `LeftOut`. `Pairs` are ordered by head `ShownPath`, then head `ReportPath`, ordinal. The rule only reads `Pairs` and `CodeChanged`, so a rule returns findings only (Spec 004 §6.1); the CLI reports `LeftOut` (XPD087).
- `null` unless both sides were read without an error and each side has at least one report left (none found, XPD088, or every base report dropped, XPD086, leaves it empty). Then nothing is paired and no XPD087 is given: an empty head side would otherwise read as "every base file changed".

## 6. Command (`check`)

```
xping check … [--mutation <pattern>…] [--mutation-base <pattern>…]
```

- Patterns use `--results`' syntax and validation (Spec 023 §4.2: absolute or relative to the current directory, globs, XPD009 and exit 64 before anything runs), but only files: no store selection and no directory walk. A pattern that names a directory or a missing file, or a glob that matches nothing, is XPD088 (warning), never an error: a Stryker step that didn't run must not fail the check. No discovery: without the options XP011 has no input and is silent.
- Also on `check --local` (Spec 039): a developer who ran Stryker locally gets the same rule. Not on `analyze` (Spec 027): batch mode has no reports.
- No config key: the reports are a CI step's output, like `--results` on the command line. Wrapper inputs (Specs 056–058) are added by demand.

### 6.1 Pipeline

In the `import` stage (Spec 038 §4.4, §7.1), after the results: each side's patterns are expanded; each file is read (§4); each side is merged (§4.6); `MutationPairing.Build` makes `MutationEvidence` when both sides are usable; XPD087 when `LeftOut` has any count. The budget is unchanged: reading is linear, and a team that adds a 100 MB report sees it in `import`.

### 6.2 Missing or unusable sides

| Case | Effect | Shown as |
|---|---|---|
| Neither option | XP011 silent | nothing |
| One option only | XP011 silent | XPD086 ("head report given without `--mutation-base`", or the reverse) |
| A pattern that matches nothing, a missing file, a directory | That side is empty: XP011 silent | XPD088 |
| A matched file malformed, too large, or of another major | exit 2, as a result file (Spec 038 §6.1) | XPD002, XPD003 |
| A base report without test names (§4.4) | That report dropped; XP011 silent when it was the only one | XPD086 |

`mutations` is an **optional** input of XP011 (§7.1), so the engine never adds XPD029 for it: mutation testing is opt-in, and a check without it must not print a line about it. The diagnostics above say why a side that was asked for is missing.

A broken file the job passed explicitly is an input error, as for `--results`. An empty glob is not: a Stryker step that didn't run (a red test job, §3) must not fail the check.

### 6.3 Result

`inputs.mutation[]` (Spec 007 §3.2, additive): one `{ path, side, state, mutants? }` per file, `path` written as `results[].path` is (Spec 007 §2's path rule, through `MessageScrubber`), `side` `base | head`, `state` `read | failed | unusable`, `mutants` the count read; ordered by side (`base` first), then `path`. Absent when neither option was given. Spec 034's text reporter adds one clause to its summary line, after the results clause and before the history one: ``Mutation: 2 reports (1 base, 1 head), 1840 mutants.``

## 7. Rule XP011

### 7.1 Descriptor and inputs

| ID | Slug | Title | Category | Default | Locked | Inputs (required · optional) |
|---|---|---|---|---|---|---|
| XP011 | `mutants-survived` | Mutants survive a changed test | weakening | warn | no | testChanges · mutations |

- **Category `weakening`, default `warn`**, like XP001–XP004 (pre-spec §11.1): it reports the effect of a weakening. `policy.categories.weakening` covers it.
- **`mutations` optional**, so a run without reports gets no XPD029 (§6.2); the rule returns no findings when it is `null`.
- **No history, no changed files.** The base report is the "before"; Spec 004 §8 passes trivially. Equal source text decides what compares (§7.2), and the reports themselves say whether code changed (§7.6).
- **`high` only when no report file changed** (§7.6); else `medium` with ceiling `info`. The thresholds (§7.5) keep single flips out.

### 7.2 File pairs (`MutationPairing`)

Before the rules run, `MutationPairing.Build` pairs files once:

1. Group base and head files by source hash.
2. A hash with one file on each side is a pair.
3. A hash with several files on a side (identical sources: generated or empty files): a base file and a head file pair when each is the other's **unique** best match by the number of trailing `/` segments their `ReportPath`s share. Pairs are one-to-one; every other file of that hash is left out (`fileAmbiguous`).
4. A base file with no head file of the same hash (its source changed, or a stale base report) is left out (`sourceChanged`).
5. `CodeChanged` is true when any file on either side is left without a partner by steps 2–4 (an edited, added, deleted or renamed-and-edited file, or a file a stale base report has and head doesn't). `fileAmbiguous` files don't set it: their text is the same on both sides. If Stryker's diff mode leaves unchanged files out of the head report, every such run sets it; phase 1 checks this, and the guide then says diff mode gives `medium` findings only.

So a production change in the PR, or on `main` after the base report was made, removes that file's mutants from the comparison. It doesn't stop a mutant in an unchanged file from surviving because a file it depends on changed (a caller no longer reaching it): §7.6 lowers the confidence then. Renamed files pair by content. A mutant key on one side only (another Stryker version or mutation level) has no counterpart: `noVerdict`.

### 7.3 Groups and killed sets

XP011 walks `ChangeGroups.Of(context.TestChanges)` (Spec 028 §4) and skips a group as Spec 028 §4 does: an `unchanged` primary change or any `disabled` version (XP003's). Added and deleted tests are in no group: an added test killed nothing on base, and a deleted one is XP003's.

The names of a version: `fqn:` keys of `DeclarationKeys.Of` (Spec 004 §7.4) computed without the fingerprint branch, as run names: the facts `name`, plus `<concrete>.<method>` per `concreteClasses`, in open form. Reports carry no fingerprints, so names are the join; Only `Old` names are joined, against the base report: head `killedBy` is never read (§7.4). Spec 017 pairs a renamed test, so its old name finds its base kills.

- **Killed set**: every paired base mutant (§7.2) with status `Killed` whose `KilledBy` holds a name of any `Old` version of the group.
- A mutant killed by two changed tests is in both groups' sets.

### 7.4 Head verdicts

For each mutant of the killed set, its head counterpart (same file pair, same key):

| Head | Counts as |
|---|---|
| `Killed`, `Timeout` | still killed (by any test: the suite still catches the fault) |
| `Survived`, `NoCoverage` | **survived** |
| `CompileError`, `RuntimeError`, `Ignored`, `Pending`, or no counterpart | not compared (`noVerdict`) |

Head `killedBy` is not read. Whether the changed test or another one kills the mutant now, the fault is caught; only a mutant nobody catches any more is a loss. That also makes the verdict independent of bail and test order on head (§3).

### 7.5 When it fires

Let `K` be the killed set's size after leaving out `noVerdict` mutants, and `S` the survived count. A finding when **`S ≥ 2` and `S / K ≥ 0.10`**. Code constants `MutantsSurvived.MinSurvived` and `MinShare`, as Spec 064 §4's 10-point drop; a later study can tune them. One survivor alone is silent: one flaky kill on base would otherwise be a finding.

### 7.6 Confidence

- `high` when `CodeChanged` is false: every report file on base has the same text on head, so a survivor can only come from the tests.
- `medium`, ceiling `info` (Spec 004 §4.5), when `CodeChanged` is true: a production change in the PR, or on `main` after a stale base report, may have moved coverage between files (a deleted caller leaves its callee's mutants uncovered). The PR's changed files alone aren't enough: the base report may be older than the merge base. Production files outside every report (a project Stryker didn't mutate) aren't seen (§15).
- **An exception to Q17**, which says co-changed production code never lowers a weakening finding (Spec 004 §4.5). XP001–XP004 read the test's own diff, which production code can't fake; XP011 reads an effect that a production change alone can cause. So an agent PR that edits `FeeCalculator.cs` and hollows its test gets XP011 at `info`, while XP001/XP004 still gate. O3 (§17).

## 8. Finding

### 8.1 Shape

- **Subject**: `TestSubject.From(group.Primary)`. **ID**: `FindingIds.ForTest("XP011", Primary.Subject, changes, null)`. One finding per group.
- **Confidence** per §7.6.
- **Locations**, in order, without duplicates: (1) the primary change's head test span; (2) each survived mutant's head location, `Location` on `RepoPath` on `head`, for mutants whose file has a `RepoPath` (§4.2), at most 10, in survived-item order.
- **Evidence order**: `mutantsSurvived`, then `mutantSurvived` items ordered by `ShownPath`, then head `ReportPath`, then location, then key (all ordinal), at most 10; the location cap takes the first 10 of these that have a `RepoPath`. All `source: mutation`.

### 8.2 Evidence kinds

| Kind | `data` keys |
|---|---|
| `mutantsSurvived` | `compared` (K), `survived` (S), `stillKilled` (K − S), `notCompared` (the killed set's `noVerdict` mutants, §7.4; files left out by the pairing are XPD087's), `codeChanged` (§7.6) |
| `mutantSurvived` | `path` (`ShownPath`, §4.2), `line`, `column`, `mutator`, `replacement`?, `status` (`survived` or `noCoverage`) |

`replacement` is untrusted source text: in `text` through `FindingText.Quote`. Item texts: ``12 compared mutants killed on base; 3 survive on head, 9 still killed.`` (with `` 2 more not compared.`` when `notCompared` > 0) and ``Mutant `Equality` at `src/Fees/FeeCalculator.cs:42` survives (`!=`).`` (`no test covers it` instead of `survives` for `noCoverage`).

### 8.3 Message

``<S> of the <K> compared mutants this test killed on base now survive.`` and, when `S = K`: ``All <K> compared mutants this test killed on base now survive.`` "Compared" because `noVerdict` kills are left out of `K` (§7.5). The test is not named (the subject carries it). Reporters need nothing new: Spec 035 and 036 show it with the other weakening findings, with the primary location as anchor; SARIF and Code Quality take it like any rule.

## 9. What XP011 doesn't report

- **Why** the test got weaker: XP001–XP004 say that from the diff. XP011 adds no cause, and the PR comment shows both on the same test.
- A test that never killed anything on base (an empty killed set), and added tests.
- Mutants in files whose source changed (§7.2). A PR that changes `FeeCalculator` and weakens its test only shows the mutants of unchanged files, at `medium` (§7.6).
- Shared helpers: a weakened `AssertFee` helper in an unchanged test changes no test's facts, so no group reads it. A later spec could read the reports for every test (results subjects, Spec 004 §4.1); not v1.
- Score thresholds over the whole run (Stryker's own `--break-at` does that), and mutation score as a number per PR.
- Non-C# tests: reports from StrykerJS or Stryker4s read, but their names join no facts until Specs 072–074.

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| **XPD086** | `MutationReportUnusable` | warning | Only one of `--mutation` and `--mutation-base` was given (XP011 gets no input), or a base report has killed mutants but no test names (§4.4: no `testFiles`, or no `killedBy`; that report is dropped). Names the side and the file, with a hint (pass the other option; use Stryker's `json` reporter with per-test coverage). |
| **XPD087** | `MutantsNotCompared` | info | Once per check, from `MutationEvidence.LeftOut`, when any count is above zero: the counts per reason (`sourceChanged` and `fileAmbiguous` files; `keyAmbiguous`, `testUnresolved` and `invalid` entries) and up to three files by `ShownPath`. Emitted by the CLI after `MutationPairing.Build`, not by the rule. A high `sourceChanged` count means a stale base report. Per-test `noVerdict` mutants are in the finding's `notCompared`, not here. |
| **XPD088** | `MutationReportNotFound` | warning | A `--mutation` or `--mutation-base` pattern found no report: a glob matched nothing, or a literal path is missing or a directory (§6). Names the pattern. Not XPD036, which Spec 023 defines for result patterns whose literal paths are read and walked. |

All three go to `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md` when built.

## 11. Fixtures (`samples/mutation/`)

- `stryker-net/`: real reports recorded with the Stryker.NET version phase 1 pins, on a small xUnit, NUnit and MSTest project each (`--reporter json`, `--disable-bail`): base and head of one weakened test (an assertion removed, as Spec 064's F1). Pins the name format (§4.5) and the path form (§4.2). With a README saying how they were made.
- `schema/`: hand-written minimal reports: version `1` and `2.0`, a newer major, every status, an unknown status, unknown properties, a report without `testFiles`, a missing required field, duplicate keys, two reports of one project (§4.6), Windows paths, a `projectRoot`.
- `rule/`: facts (Spec 003 format) plus base and head reports for each §12 rule case.

## 12. Tests

- Reader (`Xping.Evidence.Tests/Mutation`): `BothSchemaMajorsRead` / `ANewerMajorIsXPD003` / `UnknownPropertiesAreIgnored` / `AMissingRequiredFieldIsXPD002WithItsPath` / `AnOversizedReportIsXPD002` / `SourceIsHashedNotKept` / `LineEndingsAndBomDontChangeTheHash` / `AnUnknownStatusReadsAsPending` / `AnInvalidLocationDropsTheMutant` / `TestIdsResolveToRunNames` / `ArgumentListsAreDropped` / `ACustomDisplayNameResolvesToNothing` / `NoTestFilesIsUnusable` / `AbsolutePathsUnderTheRootBecomeRepoRelative` / `AForeignRootHasNoRepoPath` / `ProjectRootIsApplied` / `ReportsOfOneSideMerge` (status precedence, `killedBy` union) / `DuplicateKeysInOneReportAreDropped` / `MergeOrderDoesntMatter` / `AnInvalidSchemaVersionIsXPD002` (non-ASCII digits, over nine digits) / `ABaseReportWithoutNamesIsDroppedAlone` / `AHeadReportNeedsNoNames` / `SameFileFromTwoCheckoutsMerges` / `ShownPathNeverHoldsARunnerPath` / `TheRecordedReportsRead` (§11, each framework).
- Rule (`Xping.Core.Tests/Rules/MutantsSurvived`): `SurvivorsAfterAWeakeningFire` / `OneSurvivorIsSilent` / `UnderTenPercentIsSilent` / `AMutantKilledByAnotherTestOnHeadIsStillKilled` / `NoCoverageCountsAsSurvived` / `NoVerdictIsNotCompared` / `AChangedSourceFileIsLeftOut` / `ARenamedFilePairsByContent` / `IdenticalSourcesPairByPathSuffix` / `AnAmbiguousPairIsLeftOut` / `TwoBaseFilesNeverShareOneHeadFile` / `AnEditedFileSetsCodeChanged` / `ADeletedOrAddedFileSetsCodeChanged` / `AnAmbiguousFileDoesntSetCodeChanged` / `LeftOutCountsEachReason` (pairing, `Xping.Core.Tests/Rules/Mutation`) / `CodeChangedMakesFindingsMedium` / `ARenamedTestJoinsByItsOldName` / `AnInheritedTestJoinsByConcreteClass` / `ASplitIsComparedAsAGroup` / `AMergeIsComparedAgainstAllItsSources` / `AnUnchangedOrDisabledGroupIsSkipped` / `AddedAndDeletedTestsAreSilent` / `AMutantKilledByTwoChangedTestsCountsForBoth` / `SurvivedItemsAreCappedAtTen` / `ALocationNeedsARepoPath` / `TheMessageSaysAllWhenEverythingSurvived` / `ReplacementTextIsQuoted` / `ConfidenceIsHighOnlyWithoutCodeChanges`.
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic`, `AssertHistoryInvariant` over every rule case.
- CLI (`Xping.Cli.Tests/Check`): `OnlyOneMutationOptionIsXPD086` / `NoMutationOptionsIsSilent` / `ABrokenReportIsExit2` / `AnEmptyMutationGlobIsXPD088` / `AMissingLiteralReportIsXPD088` / `ADirectoryIsNotWalked` / `LeftOutBecomesXPD087` / `MutationInputsAreInTheResult`. `TheRuleListMatchesTheCatalog` covers the new rule.
- End to end (`Xping.Cli.IntegrationTests/Check`): `check --provider none --base <sha> --mutation … --mutation-base …` over a sample repo with the recorded reports: one XP011 finding on the weakened test, beside XP001.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Evidence/Mutation/` | New: `StrykerReportReader`, `MutationReadResult`, `MutationMerge` (§4.6), internal `StrykerTestNames` (§4.5). |
| `Xping.Evidence/EvidenceFormat.cs` | Remove `StrykerJson` (§4). |
| `Xping.Core/Rules/Mutation/` | New: `MutationEvidence`, `FilePair`, `MutationLeftOut`, `MutationReport`, `MutationDropped`, `MutatedFile`, `Mutant`, `MutantStatus` (§5); `MutationPairing` (§7.2). |
| `Xping.Core/Rules/` (Spec 004) | `RuleInput.Mutations`, `RuleInputs.Mutations`, `RuleContext.Mutations`; evidence source `mutation`; XP011 in `RuleCatalog` and `RuleIds`. Spec 004 §3.3, §4.4, §4.5 (the XP011 ceiling and the Q17 exception), §6.2, §7 updated in the same PR. |
| `Xping.Core/Rules/MutantsSurvived/` | New: `MutantsSurvivedRule` (`IRule`), internal `MutantsSurvivedText` (§8). |
| `Xping.Core/Results` (Spec 007) | `inputs.mutation[]` (§6.3), the `mutation` evidence source; Spec 007 §3.2 and §4 updated, minor bump, a golden with both. |
| `Xping.Reporters` (Spec 034) | The "Mutation:" line (§6.3). |
| `Xping.Cli/Check` (Spec 038), `--local` (Spec 039) | `--mutation`, `--mutation-base`; reading in `import` (§6.1), XPD087; `MutationEvidence` passed to `CheckEvaluation.Evaluate` (a new parameter, Spec 027 §9: `null` in `analyze`); the exit-2 row already in Spec 038 §6.1. |
| `Xping.Cli/Rules/CheckRules.cs` | Adds `MutantsSurvivedRule` (Spec 018 §4). This table assumes O1 is decided "open source"; if paid, the catalog row and the rule both move to `xping-pro` under an ID in XP500–XP999 (Spec 075 §10). |
| `Xping.Core/Diagnostics`, `docs/reference/diagnostics.md` | XPD086, XPD087, XPD088 (§10). |
| `Xping.Evidence/Xping.Evidence.csproj` | Description: Stryker reports are read into mutation evidence, not sessions. |
| `Xping.Core/Results` `MessageScrubber` (Spec 007 §12) | Also scrubs `inputs.mutation[].path`. |
| `Xping.Core/Rules/Guides/XP011.md`, `docs/reference/rules/xp011.md` | The guide (Spec 046): what it means, the Stryker.NET setup of §3 as a GitHub Actions example, what it doesn't report (§9). |
| `samples/mutation/`, `samples/README.md` | §11. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Running Stryker, installing it, or fetching a report (§3).
- Storing mutation results in the history branch, and a base report built from history.
- Config keys and wrapper inputs (§6).
- Batch mode (`analyze`), Spec 065-style precision study for XP011.
- Joining non-C# tests (§9).

## 14. Decisions

| Question | Decision |
|---|---|
| Who runs Stryker | The customer's CI. Xping reads files: deterministic, no runtime cost, no network (pre-spec §9, AGENTS.md). |
| One report or two | Two (base and head). A head report alone gives a score, not a drop; the rule is about change. Comparing against history was rejected: mutant identities don't survive code changes, and Stryker's own baseline storage already exists. |
| What compares | Mutants of files with identical source text on both sides, by mutant key (§7.2). Mutant IDs are per run; paths differ between runners; equal text makes the key exact. |
| Changes elsewhere | A report file edited between the sides makes findings `medium`, ceiling `info` (§7.6): a mutant in an unchanged file can lose its coverage through a changed caller. Leaving out whole groups instead would silence every PR that touches production code. |
| Head run mode | A full run recommended; diff mode supported but misses coverage losses (§3). |
| Per-test kills or suite survival | The killed set is per test (base `killedBy`); the loss is suite-wide (head status). Spec 064 §4 graded per-test kills on both sides; reading head status instead means a mutant another test still catches is no loss, and head bail or test order can't fake one (§7.4). |
| Thresholds | `S ≥ 2` and `S / K ≥ 10 %` (§7.5), code constants. Spec 064's 10 points; the second survivor guards against one flaky kill. |
| Rule ID and slug | XP011, the next free ID (Q19), reserved now in Spec 004 so another rule can't take it. `mutants-survived` names what was seen; "mutation-score drop" (the breakdown's wording) suggests a project score, which this isn't. |
| Q17 | An exception: XP011 drops to `medium` when report code changed (§7.6), because its signal, unlike XP001–XP004's, can come from production code alone. |
| Category and level | `weakening`, `warn`: measured effect of a weakening, at the same default as XP001–XP004. A team that provides reports has opted in. |
| Pairing outside the rule | `MutationPairing` runs before the rules, so its counts become XPD087 without a rule emitting diagnostics (Spec 004 §6.1). |
| Not an `IEvidenceImporter` | A report has no executions; forcing it into a session would invent tests (Spec 001 §7). `EvidenceFormat.StrykerJson` goes. |
| Options, not config | Reports are per-job outputs, like `--results` from the command line; no `.xping.yml` key until a team asks (§6). |
| Malformed report | Exit 2, as a malformed result file: the job passed it explicitly. An empty glob or missing file is only XPD088 (§6.2). |
| Schema versions | Majors 1 and 2, the schema's own range; unknown fields ignored. The schema is public and versioned, so reading it is a stable contract. |

## 15. Risks

- **Stryker.NET's test names are unverified** (§4.5): its docs don't say what `testFiles` names hold. If they are display names, custom names resolve to nothing (XPD087 `testUnresolved`). Phase 1 records real reports before writing the reader.
- **Bail on the base run** (§3): `killedBy` lists only the first killer, so when two changed tests kill one mutant, only one gets it. A survivor still shows on some changed test, or on none if the first killer was unchanged. The guide asks for `--disable-bail`; not detectable from the report.
- **Flaky kills.** A mutant killed on base by a timing-dependent failure "survives" on head. The two-survivor minimum and Stryker's `Timeout` status (still killed) limit it.
- **Diff mode is experimental** in Stryker.NET ("results can contain false positives and false negatives"). A head mutant it didn't retest has no result and is left out (§7.4), never read as survived, so coverage losses are missed in diff mode (§3). Phase 1 checks how Stryker.NET marks untested mutants (`Ignored` or absent).
- **Production files outside every report** (a library Stryker didn't mutate) can change without setting `CodeChanged` (§7.6), so a survivor caused by them stays `high`. The guide asks to mutate every production project the tests reach.
- **Cost.** Mutation runs take minutes to hours; the customer's choice, which is why the rule is optional. A stale base report only shrinks what compares; XPD087 says how much.
- **Report size.** Reports embed all sources; 256 MiB per file covers large solutions. Old reports left in a self-hosted runner's `StrykerOutput/` would be merged in by a broad glob: the guide uses the job's own output path.

## 16. Conflicts found while writing this spec

- **The breakdown** called the rule "mutation-score-drop" and listed deps 001, 004, 017. The rule is `mutants-survived` (§14), and it also needs Specs 002, 003, 007, 018, 019, 023, 027, 028, 034, 038, 039 and 046. Row updated, with the link.
- **Spec 004 §3.3** has no room for an unbuilt rule's ID. A reservation line added there, so XP011 isn't reused before this spec is built.
- **`EvidenceFormat.StrykerJson`** (code) implied Stryker is a results format; it is removed when this spec is built (§4).
- **Spec 038 §6.1** listed the only exit-2 causes; a malformed mutation report is one (§6.2). Row added, marked as applying once this spec is built.
- **Q17 and Spec 004 §4.5**: co-changed production code never lowers a weakening finding. XP011 is lowered when report code changed (§7.6); the exception is noted in Spec 004 §4.5 now and is O3.
- **Spec 005 §16** used XP011 as its example of an unknown rule ID; the example now uses an ID no spec reserves.
- **Spec 022 §14** says every `EvidenceFormat` but Stryker has its importer; still true until this spec removes `StrykerJson`, then there is no exception. Left as is.
- **Spec 007 §15** said of `problem2-hollowed.json` "Spec 068 isn't a rule". Reworded: XP011 is a rule; that sample has no reports.

## 17. Open points

- **O1. Open source or paid rule pack?** Pre-spec §10 lists "mutation-backed scoring" as a paid rule pack, built in `xping-pro` (Q26). Recommended: **all in the MIT CLI**. The reader and `MutationEvidence` must be in the OSS packages either way (no runtime plugins, so a paid rule can only read inputs the OSS build defines), so paid would hold back only a ~200-line rule; the customer already pays Stryker's runtime; and a free XP011 makes the "verification" pitch checkable by anyone. The alternative: the rule class lives in the private repo and `xping-pro` registers it; the OSS CLI then accepts the options but has no rule reading them, and the rule takes an ID in the paid range XP500–XP999 instead of XP011, which the OSS build accepts and ignores in `.xping.yml` (Spec 075 §10.2).
- **O2. Build earlier than M6?** Recommended: no, by demand after ~10 teams, as the breakdown says. Earlier only if Spec 064's Stryker result (its "What this means") shows teams already run Stryker and the demo (Spec 066) needs pre-spec Problem 2's mutation line.
- **O3. May a production change lower XP011?** Recommended: yes, as §7.6 says (`medium`, ceiling `info` when any report file changed). Without it, a PR that deletes a caller gets a `high` finding on a test that did nothing wrong. The cost: on agent PRs that edit code and test together, XP011 never gates; XP001–XP004 still do. The alternative keeps XP011 `high` always (Q17 as written) and accepts those false positives.

## 18. Implementation phases

Built on `feat/spec-068-stryker-mutation-evidence` off `main`, one branch per phase (`phase/spec-068-stryker-mutation-evidence/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Reader | `1-reader` | Record §11's Stryker.NET reports and pin the version; §4, the §5 model, the Spec 004 input and source additions, XPD086, XPD087. | Reader tests. | — (Specs 001, 002 [built], 004 [built]) |
| 2. Rule | `2-rule` | §7, §8: the rule, its texts, the catalog row, the guide; `samples/mutation/rule/`. | Rule and harness tests. | 1 (Spec 028 phase 1 [`ChangeGroups`]; Spec 017 phase 1; Spec 018 phases 1–2) |
| 3. Command | `3-command` | §6: options, reading in `import`, `inputs.mutation[]`, the text line, the `CheckRules` line (per O1), the end-to-end test. | CLI and end-to-end tests. | 2 (Specs 023, 038, 039 built) |

## 19. Acceptance criteria

- Every test of §12 passes. The end-to-end `check` over the recorded reports gives one XP011 finding on the weakened test, beside XP001.
- The reader takes report schema versions 1 and 2 from every framework recorded in §11; a newer major is XPD003, a broken report exit 2.
- Xping never runs Stryker and never downloads a report; history holds nothing about mutants.
- XP011 is in `RuleCatalog` with its texts and guide, and `TheRuleListMatchesTheCatalog` passes.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
