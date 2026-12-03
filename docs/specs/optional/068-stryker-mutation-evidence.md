---
spec: "068"
status: ready
depends_on: ["001", "002", "004", "017", "018", "019", "023", "028", "034", "038", "046"]
---

# Spec 068: Stryker Mutation Evidence

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §3 "opt.", §9 "Mutation", §10 "Advanced rule packs"; Q19, Q26). This file says exactly what to build. Optional: built by demand after about 10 active teams (milestone M6), and only once O1 (§17) is decided.
> Contract: the reader `StrykerReportReader` in `Xping.Evidence/Mutation` (§4), the input model `MutationEvidence` in `Xping.Core/Rules/Mutation` (§5), the options `--mutation` and `--mutation-base` on `check` (§6), and the rule `MutantsSurvivedRule` (XP011) in `Xping.Core/Rules/MutantsSurvived` with its evidence kinds and messages (§7, §8). Projects: `Xping.Core`, `Xping.Evidence`, `Xping.Cli`.
> Two new diagnostics: XPD086 `MutationReportUnusable` (warning) and XPD087 `MutantsNotCompared` (info). One new rule ID, XP011, reserved in Spec 004 §3.3 now. Additions to closed sets: `RuleInput.Mutations` and evidence `source: mutation` (Spec 004), each a Spec 007 minor bump. One new `inputs.mutation[]` field in the check result (Spec 007 §3.2). No new exit code, config key, package or history field.

## 1. Summary

Mutation testing measures what a test checks by its effect: it changes the production code (a mutant) and sees whether some test fails (the mutant is killed). Stryker exposed a weak test the pilot scored high (pre-spec §1). This spec lets Xping use that evidence without running it:

- **The customer's CI runs Stryker** and pays its runtime. Xping never runs Stryker, never downloads a report, and stores nothing about mutants. It reads two report files the job already has on disk: one from the PR's base and one from its head (§3).
- **One rule, XP011 `mutants-survived`**: a changed test killed mutants on base, and on head those mutants survive. "3 of the 12 mutants this test killed on base now survive." The diff rules (XP001–XP004) say *what* was weakened; XP011 says the weakening *let real faults through*. Pre-spec Problem 2's "mutation score 78 % → 31 %" is this signal.
- **Deterministic.** Same two reports and the same diff give the same findings. A mutant is compared only when both reports were made on the same source text (§7.2), so a stale base report gives fewer findings, never false ones.

The reader handles the public, versioned [mutation-testing-elements report schema](https://github.com/stryker-mutator/mutation-testing-elements/tree/master/packages/report-schema) (versions 1 and 2), which every Stryker (.NET, JS, Scala) writes. v1 joins its tests to C# tests only, since only C# has facts (§4.5).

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

Xping reads files; how they get there is the customer's pipeline. The guide (§13) shows this setup for Stryker.NET, checked against the Stryker.NET version phase 3 pins:

- **Base report.** A full Stryker run on the default branch with the `json` reporter, kept by the customer's CI (a cache or artifact keyed by commit, or Stryker's own `--with-baseline` storage on disk, Azure Files or S3). The PR job restores it to disk before `xping check`. Any recent default-branch commit works: files that changed since are left out (§7.2), not misread.
- **Head report.** A Stryker run on the PR head. A full run gives the most; `--since:origin/<default>` is the cheap one (Spec 064 §5.3: a PR checkout has no local `main`). In diff mode Stryker retests every mutant covered by tests in a changed test file, which is exactly the set XP011 reads; other mutants have no result and are left out (§7.4).
- **`--disable-bail` on the base run.** By default Stryker stops a mutant at its first failing test, so `killedBy` names one killer, chosen by test order. A survived mutant is still survived; only which changed test gets the finding depends on it (§15).
- **Coverage analysis `perTest`** (Stryker.NET's default), which diff mode needs to pick the tests.

What Spec 064 found applies: Stryker can't start when its initial test run fails (a red test job), so a PR with a failing test has no head report: the glob matches nothing (XPD036) and XP011 is silent. Timing tests that fail under instrumentation are filtered out of the Stryker run by the customer (Spec 064 §5.1).

Xping makes no outbound call for any of this. Restoring the base report uses the CI provider's own cache or artifact steps, outside Xping (AGENTS.md hard rules).

## 4. Reading a report (`Xping.Evidence/Mutation`)

```csharp
public sealed class StrykerReportReader
{
    // Pure apart from reading the file. Errors are diagnostics; exceptions only for bugs and cancellation.
    public Task<MutationReadResult> ReadAsync(string path, string? repositoryRoot, CancellationToken ct);
}

public sealed record MutationReadResult(MutationReport? Report, IReadOnlyList<Diagnostic> Diagnostics);
```

Not an `IEvidenceImporter`: a report holds no test executions and makes no session (Spec 001 §7: "Stryker gets its own contract"). `EvidenceFormat.StrykerJson` is removed; a Stryker report passed to `--results` stays XPD001.

### 4.1 Size and parsing

- At most 256 MiB per file (a report embeds every source file). Larger: XPD002, "over 256 MiB". Read with `Utf8JsonReader` in one streaming pass; `source` texts are hashed as they stream, never kept.
- Malformed JSON, a missing required field (`schemaVersion`, `thresholds`, `files`; per file `language`, `source`, `mutants`; per mutant `id`, `mutatorName`, `location`, `status`): XPD002, naming the JSON path.
- `schemaVersion` matches the schema's pattern `^([1-2])(\.(([1-9]\d*)|0)){0,2}$`. Another major, or a value the pattern refuses: XPD003, naming it. Unknown properties are ignored at every level, so a newer minor reads.
- Property names are matched ordinally (the schema is camelCase). Nothing else in the file is read: `config`, `framework`, `system`, `performance`, `thresholds` values, `description`, `statusReason`, `duration`.

### 4.2 Files and paths

Each `files` entry becomes a `MutatedFile` with its source hash and two paths:

- `ReportPath`: the key as written, `\` turned into `/`. Used for file pairing ties (§7.2) and shown when there is no repo path.
- `RepoPath`: the repo-relative path on head, or null. Rooted (`/…`, a drive letter, UNC) and under `repositoryRoot` (compared without case when the root has a drive letter) → made relative. Relative and the report's `projectRoot` is rooted under `repositoryRoot` → combined, then made relative. Relative otherwise → kept when that file exists under `repositoryRoot`. Else null. `..` segments are resolved first; a result that leaves the root is null. Only head mutants become locations (§8.1), so a base report from another runner (`D:\a\1\s\…`) needs no repo path.

### 4.3 Mutants

Each mutant keeps its key fields, `status` and `killedBy`. `location` positions are 1-based with an exclusive end, the same as a Spec 003 `Span`; a position below 1 or an end before its start drops the mutant (XPD087 `invalid`). A `status` outside the schema's eight (`Killed`, `Survived`, `NoCoverage`, `CompileError`, `RuntimeError`, `Timeout`, `Ignored`, `Pending`) is read as `Pending` (no verdict, §7.4). `coveredBy`, `testsCompleted` and `static` are not read.

### 4.4 Tests

`killedBy` holds test IDs; `testFiles[*].tests[]` gives each ID its `name`. A report with killed mutants but no `testFiles`, or with no `killedBy` on any killed mutant, can't say which test killed what: XPD086, and that side is unusable (§6.2).

### 4.5 Names

Each test `name` becomes a run name with `TestNames.FromResult` (Spec 002 §4.3): the text before the argument list is split at its last `.` outside `<…>` into class and method; the argument list, if any, is dropped (cases of one method are one test here, as in facts). Then `TestNames.Open`. A name whose method isn't recovered (a custom display name) resolves to nothing: its kills count for no test (XPD087 `testUnresolved`). Phase 1 pins the name format Stryker.NET writes for xUnit, NUnit and MSTest with recorded reports (§11); if it differs from an FQN, the split is adapted there and this section updated.

`Mutant.KilledBy` is the sorted, distinct list of resolved run names (open form); IDs never leave the reader, since they are per report.

### 4.6 Several reports per side

Stryker.NET writes one report per tested project (or one per solution run). All reports of one side are merged into one `MutationReport`: files with the same source hash **and** the same `ReportPath` are one file; their mutants with one key are one mutant, with `killedBy` unioned and the status of highest precedence: `Killed` > `Timeout` > `Survived` > `NoCoverage` > `CompileError` > `RuntimeError` > `Ignored` > `Pending`. So a source file mutated by two test projects' runs counts as killed when either project killed it. Files and mutants are ordered by `ReportPath`, then key, so input order never matters.

## 5. Model (`Xping.Core/Rules/Mutation`)

```csharp
public sealed record MutationEvidence(MutationReport Base, MutationReport Head);

public sealed record MutationReport(IReadOnlyList<MutatedFile> Files);

public sealed record MutatedFile(string ReportPath, string? RepoPath, string SourceHash, IReadOnlyList<Mutant> Mutants);

public sealed record Mutant(string Mutator, string? Replacement, Span Location, MutantStatus Status,
    IReadOnlyList<string> KilledBy);                       // run names, open form, ordinal

public enum MutantStatus { Killed, Survived, NoCoverage, Timeout, CompileError, RuntimeError, Ignored, Pending }
```

- In `Xping.Core` because rules read it (module boundaries: `Xping.Evidence` references Core, not the reverse).
- `RuleInputs` gains `MutationEvidence? Mutations`; `RuleInput` gains `Mutations`; `RuleContext.Mutations` throws `UndeclaredRuleInputException` like the others (Spec 004 §6.2, §7).
- `null` unless both sides were read without an error and neither is unusable (§6.2).

## 6. Command (`check`)

```
xping check … [--mutation <pattern>…] [--mutation-base <pattern>…]
```

- Patterns as `--results` (Spec 023 §4.2): absolute or relative to the current directory, globs, validated before anything runs (XPD009, exit 64). No discovery: without the options XP011 has no input and is silent.
- Also on `check --local` (Spec 039): a developer who ran Stryker locally gets the same rule. Not on `analyze` (Spec 027): batch mode has no reports.
- No config key: the reports are a CI step's output, like `--results` on the command line. Wrapper inputs (Specs 056–058) are added by demand.

### 6.1 Pipeline

In the `import` stage (Spec 038 §4.4, §7.1), after the results: each side's patterns are expanded; each file is read (§4); each side is merged (§4.6); `MutationEvidence` is built when both sides are usable. The budget is unchanged: reading is linear, and a team that adds a 100 MB report sees it in `import`.

### 6.2 Missing or unusable sides

| Case | Effect | Shown as |
|---|---|---|
| Neither option | XP011 silent | nothing |
| One option only | XP011 silent | XPD086 ("head report given without `--mutation-base`", or the reverse) |
| A pattern that matches nothing | That side is empty: XP011 silent | XPD036 (Spec 023) |
| A file malformed, too large, or of another major | exit 2, as a result file (Spec 038 §6.1) | XPD002, XPD003 |
| No test names (§4.4) | XP011 silent | XPD086 |

`mutations` is an **optional** input of XP011 (§7.1), so the engine never adds XPD029 for it: mutation testing is opt-in, and a check without it must not print a line about it. The diagnostics above say why a side that was asked for is missing.

A broken file the job passed explicitly is an input error, as for `--results`. An empty glob is not: a Stryker step that didn't run (a red test job, §3) must not fail the check.

### 6.3 Result

`inputs.mutation[]` (Spec 007 §3.2, additive): one `{ path, side, state, mutants? }` per file, `side` `base | head`, `state` `read | failed | unusable`, `mutants` the count read; ordered by side (`base` first), then `path`. Absent when neither option was given. Spec 034's text reporter adds one line after "Results:": ``Mutation: 2 reports (1 base, 1 head), 1 840 mutants.``

## 7. Rule XP011

### 7.1 Descriptor and inputs

| ID | Slug | Title | Category | Default | Locked | Inputs (required · optional) |
|---|---|---|---|---|---|---|
| XP011 | `mutants-survived` | Mutants survive a changed test | weakening | warn | no | testChanges · mutations |

- **Category `weakening`, default `warn`**, like XP001–XP004 (pre-spec §11.1): it reports the effect of a weakening. `policy.categories.weakening` covers it.
- **`mutations` optional**, so a run without reports gets no XPD029 (§6.2); the rule returns no findings when it is `null`.
- **No history, no changed files.** The base report is the "before"; Spec 004 §8 passes trivially. Which files changed doesn't matter: equal source text decides what compares (§7.2).
- **Always `high`, no ceiling.** A survived mutant is measured, not guessed. The thresholds (§7.5) keep single flips out.

### 7.2 File pairs

Before any test is looked at, the rule pairs files once:

1. Group base and head files by source hash.
2. A hash with one file on each side is a pair.
3. A hash with several files on a side (identical sources: generated or empty files): pair each base file with the head file whose `ReportPath` shares the most trailing `/` segments with it; a tie on either side leaves those files out (`fileAmbiguous`).
4. A base file with no head file of the same hash (its source changed, or a stale base report) is left out (`sourceChanged`).

So a production change in the PR, or on `main` after the base report was made, removes that file's mutants from the comparison: a mutant that survives because the code changed is not the test's fault. Renamed files pair by content. Within a pair, a mutant key that occurs more than once on either side is left out on both (`keyAmbiguous`).

### 7.3 Groups and killed sets

XP011 walks `ChangeGroups.Of(context.TestChanges)` (Spec 028 §4) and skips a group as Spec 028 §4 does: an `unchanged` primary change or any `disabled` version (XP003's). Added and deleted tests are in no group: an added test killed nothing on base, and a deleted one is XP003's.

The names of a version: `fqn:` keys of `DeclarationKeys.Of` (Spec 004 §7.4) computed without the fingerprint branch, as run names: the facts `name`, plus `<concrete>.<method>` per `concreteClasses`, in open form. Reports carry no fingerprints, so names are the join; Spec 017 pairs a renamed test, so `Old` names join the base report and `New` names the head report.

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

## 8. Finding

### 8.1 Shape

- **Subject**: `TestSubject.From(group.Primary)`. **ID**: `FindingIds.ForTest("XP011", Primary.Subject, changes, null)`. One finding per group.
- **Confidence** `high`, no ceiling.
- **Locations**, in order, without duplicates: (1) the primary change's head test span; (2) each survived mutant's head location, `Location` on `RepoPath` on `head`, for mutants whose file has a `RepoPath` (§4.2), at most 10, in survived-item order.
- **Evidence order**: `mutantsSurvived`, then `mutantSurvived` items ordered by `RepoPath ?? ReportPath`, then location, then key, at most 10. All `source: mutation`.

### 8.2 Evidence kinds

| Kind | `data` keys |
|---|---|
| `mutantsSurvived` | `killedOnBase` (K), `survived` (S), `stillKilled` (K − S), `notCompared` (the killed set's mutants left out: `noVerdict`, plus base mutants killed by the group in `sourceChanged`, `fileAmbiguous` or `keyAmbiguous` files) |
| `mutantSurvived` | `path` (`RepoPath ?? ReportPath`), `line`, `column`, `mutator`, `replacement`?, `status` (`survived` or `noCoverage`) |

`replacement` is untrusted source text: in `text` through `FindingText.Quote`. Item texts: ``12 mutants killed on base; 3 survive on head, 9 still killed.`` and ``Mutant `Equality` at `src/Fees/FeeCalculator.cs:42` survives (`!=`).`` (`no test covers it` instead of `survives` for `noCoverage`).

### 8.3 Message

``<S> of the <K> mutants this test killed on base now survive.`` and, when `S = K`: ``All <K> mutants this test killed on base now survive.`` The test is not named (the subject carries it). Reporters need nothing new: Spec 035 and 036 show it with the other weakening findings, with the primary location as anchor; SARIF and Code Quality take it like any rule.

## 9. What XP011 doesn't report

- **Why** the test got weaker: XP001–XP004 say that from the diff. XP011 adds no cause, and the PR comment shows both on the same test.
- A test that never killed anything on base (an empty killed set), and added tests.
- Mutants in files whose source changed (§7.2). A PR that changes `FeeCalculator` and weakens its test only shows the mutants of unchanged files.
- Shared helpers: a weakened `AssertFee` helper in an unchanged test changes no test's facts, so no group reads it. A later spec could read the reports for every test (results subjects, Spec 004 §4.1); not v1.
- Score thresholds over the whole run (Stryker's own `--break-at` does that), and mutation score as a number per PR.
- Non-C# tests: reports from StrykerJS or Stryker4s read, but their names join no facts until Specs 072–074.

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| **XPD086** | `MutationReportUnusable` | warning | A side can't be used: only one of `--mutation` and `--mutation-base` was given, or a report has killed mutants but no test names (§4.4: no `testFiles`, or no `killedBy`). Names the side and the file, with a hint (pass the other option; use Stryker's `json` reporter with per-test coverage). XP011 gets no input and is silent. |
| **XPD087** | `MutantsNotCompared` | info | Once per check where XP011 ran and some base mutant killed by a changed test wasn't compared, or some report entry was dropped: the counts per reason (`sourceChanged`, `fileAmbiguous`, `keyAmbiguous`, `noVerdict`, `testUnresolved`, `invalid`) and up to three file paths per reason. A high `sourceChanged` count means a stale base report. |

Both go to `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md` when built.

## 11. Fixtures (`samples/mutation/`)

- `stryker-net/`: real reports recorded with the Stryker.NET version phase 1 pins, on a small xUnit, NUnit and MSTest project each (`--reporter json`, `--disable-bail`): base and head of one weakened test (an assertion removed, as Spec 064's F1). Pins the name format (§4.5) and the path form (§4.2). With a README saying how they were made.
- `schema/`: hand-written minimal reports: version `1` and `2.0`, a newer major, every status, an unknown status, unknown properties, a report without `testFiles`, a missing required field, duplicate keys, two reports of one project (§4.6), Windows paths, a `projectRoot`.
- `rule/`: facts (Spec 003 format) plus base and head reports for each §12 rule case.

## 12. Tests

- Reader (`Xping.Evidence.Tests/Mutation`): `BothSchemaMajorsRead` / `ANewerMajorIsXPD003` / `UnknownPropertiesAreIgnored` / `AMissingRequiredFieldIsXPD002WithItsPath` / `AnOversizedReportIsXPD002` / `SourceIsHashedNotKept` / `LineEndingsAndBomDontChangeTheHash` / `AnUnknownStatusReadsAsPending` / `AnInvalidLocationDropsTheMutant` / `TestIdsResolveToRunNames` / `ArgumentListsAreDropped` / `ACustomDisplayNameResolvesToNothing` / `NoTestFilesIsUnusable` / `AbsolutePathsUnderTheRootBecomeRepoRelative` / `AForeignRootHasNoRepoPath` / `ProjectRootIsApplied` / `ReportsOfOneSideMerge` (status precedence, `killedBy` union) / `MergeOrderDoesntMatter` / `TheRecordedReportsRead` (§11, each framework).
- Rule (`Xping.Core.Tests/Rules/MutantsSurvived`): `SurvivorsAfterAWeakeningFire` / `OneSurvivorIsSilent` / `UnderTenPercentIsSilent` / `AMutantKilledByAnotherTestOnHeadIsStillKilled` / `NoCoverageCountsAsSurvived` / `NoVerdictIsNotCompared` / `AChangedSourceFileIsLeftOut` / `ARenamedFilePairsByContent` / `IdenticalSourcesPairByPathSuffix` / `AnAmbiguousPairIsLeftOut` / `DuplicateKeysAreLeftOut` / `ARenamedTestJoinsByItsOldAndNewNames` / `AnInheritedTestJoinsByConcreteClass` / `ASplitIsComparedAsAGroup` / `AMergeIsComparedAgainstAllItsSources` / `AnUnchangedOrDisabledGroupIsSkipped` / `AddedAndDeletedTestsAreSilent` / `AMutantKilledByTwoChangedTestsCountsForBoth` / `SurvivedItemsAreCappedAtTen` / `ALocationNeedsARepoPath` / `TheMessageSaysAllWhenEverythingSurvived` / `ReplacementTextIsQuoted` / `ConfidenceIsAlwaysHigh`.
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic`, `AssertHistoryInvariant` over every rule case.
- CLI (`Xping.Cli.Tests/Check`): `OnlyOneMutationOptionIsXPD086` / `NoMutationOptionsIsSilent` / `ABrokenReportIsExit2` / `AnEmptyMutationGlobIsNotAnError` / `MutationInputsAreInTheResult`. `TheRuleListMatchesTheCatalog` covers the new rule.
- End to end (`Xping.Cli.IntegrationTests/Check`): `check --provider none --base <sha> --mutation … --mutation-base …` over a sample repo with the recorded reports: one XP011 finding on the weakened test, beside XP001.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Evidence/Mutation/` | New: `StrykerReportReader`, `MutationReadResult`, internal `StrykerTestNames` (§4.5), `MutationMerge` (§4.6). |
| `Xping.Evidence/EvidenceFormat.cs` | Remove `StrykerJson` (§4). |
| `Xping.Core/Rules/Mutation/` | New: `MutationEvidence`, `MutationReport`, `MutatedFile`, `Mutant`, `MutantStatus` (§5). |
| `Xping.Core/Rules/` (Spec 004) | `RuleInput.Mutations`, `RuleInputs.Mutations`, `RuleContext.Mutations`; evidence source `mutation`; XP011 in `RuleCatalog` and `RuleIds`. Spec 004 §3.3, §4.4, §6.2, §7 updated in the same PR. |
| `Xping.Core/Rules/MutantsSurvived/` | New: `MutantsSurvivedRule` (`IRule`), internal `FilePairs` (§7.2), `MutantsSurvivedText` (§8). |
| `Xping.Core/Results` (Spec 007) | `inputs.mutation[]` (§6.3), the `mutation` evidence source; Spec 007 §3.2 and §4 updated, minor bump, a golden with both. |
| `Xping.Reporters` (Spec 034) | The "Mutation:" line (§6.3). |
| `Xping.Cli/Check` (Spec 038), `--local` (Spec 039) | `--mutation`, `--mutation-base`; reading in `import` (§6.1); `MutationEvidence` passed to `CheckEvaluation.Evaluate` (a new parameter, Spec 027 §9: `null` in `analyze`). |
| `Xping.Cli/Rules/CheckRules.cs` | Adds `MutantsSurvivedRule` (Spec 018 §4), or not, per O1. |
| `Xping.Core/Diagnostics`, `docs/reference/diagnostics.md` | XPD086, XPD087 (§10). |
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
| What compares | Mutants of files with identical source text on both sides, by mutant key (§7.2). Mutant IDs are per run; paths differ between runners; equal text makes the key exact and makes a stale base report safe (fewer findings, never false ones). |
| Per-test kills or suite survival | The killed set is per test (base `killedBy`); the loss is suite-wide (head status). Spec 064 §4 graded per-test kills on both sides; reading head status instead means a mutant another test still catches is no loss, and head bail or test order can't fake one (§7.4). |
| Thresholds | `S ≥ 2` and `S / K ≥ 10 %` (§7.5), code constants. Spec 064's 10 points; the second survivor guards against one flaky kill. |
| Rule ID and slug | XP011, the next free ID (Q19), reserved now in Spec 004 so another rule can't take it. `mutants-survived` names what was seen; "mutation-score drop" (the breakdown's wording) suggests a project score, which this isn't. |
| Category and level | `weakening`, `warn`, `high`: measured effect of a weakening, at the same default as XP001–XP004. A team that provides reports has opted in. |
| Not an `IEvidenceImporter` | A report has no executions; forcing it into a session would invent tests (Spec 001 §7). `EvidenceFormat.StrykerJson` goes. |
| Options, not config | Reports are per-job outputs, like `--results` from the command line; no `.xping.yml` key until a team asks (§6). |
| Malformed report | Exit 2, as a malformed result file: the job passed it explicitly. An empty glob is only XPD036 (§6.2). |
| Schema versions | Majors 1 and 2, the schema's own range; unknown fields ignored. The schema is public and versioned, so reading it is a stable contract. |

## 15. Risks

- **Stryker.NET's test names are unverified** (§4.5): its docs don't say what `testFiles` names hold. If they are display names, custom names resolve to nothing (XPD087 `testUnresolved`). Phase 1 records real reports before writing the reader.
- **Bail on the base run** (§3): `killedBy` lists only the first killer, so when two changed tests kill one mutant, only one gets it. A survivor still shows on some changed test, or on none if the first killer was unchanged. The guide asks for `--disable-bail`; not detectable from the report.
- **Flaky kills.** A mutant killed on base by a timing-dependent failure "survives" on head. The two-survivor minimum and Stryker's `Timeout` status (still killed) limit it.
- **Diff mode is experimental** in Stryker.NET ("results can contain false positives and false negatives"). A head mutant it didn't retest has no result and is left out (§7.4), never read as survived.
- **Cost.** Mutation runs take minutes to hours; the customer's choice, which is why the rule is optional. A stale base report only shrinks what compares; XPD087 says how much.
- **Report size.** Reports embed all sources; 256 MiB per file covers large solutions. Old reports left in a self-hosted runner's `StrykerOutput/` would be merged in by a broad glob: the guide uses the job's own output path.

## 16. Conflicts found while writing this spec

- **The breakdown** called the rule "mutation-score-drop" and listed deps 001, 004, 017. The rule is `mutants-survived` (§14), and it also needs Specs 002, 018, 019, 023, 028, 034, 038 and 046. Row updated, with the link.
- **Spec 004 §3.3** has no room for an unbuilt rule's ID. A reservation line added there, so XP011 isn't reused before this spec is built.
- **`EvidenceFormat.StrykerJson`** (code) implied Stryker is a results format; it is removed when this spec is built (§4).

## 17. Open points

- **O1. Open source or paid rule pack?** Pre-spec §10 lists "mutation-backed scoring" as a paid rule pack, built in `xping-pro` (Q26). Recommended: **all in the MIT CLI**. The reader and `MutationEvidence` must be in the OSS packages either way (no runtime plugins, so a paid rule can only read inputs the OSS build defines), so paid would hold back only a ~200-line rule; the customer already pays Stryker's runtime; and a free XP011 makes the "verification" pitch checkable by anyone. The alternative: the rule class lives in the private repo and `xping-pro` registers it; the OSS CLI then accepts the options but has no rule reading them, and Spec 075 must say how `.xping.yml` names a paid rule's ID in the OSS build.
- **O2. Build earlier than M6?** Recommended: no, by demand after ~10 teams, as the breakdown says. Earlier only if Spec 064's Stryker result (its "What this means") shows teams already run Stryker and the demo (Spec 066) needs pre-spec Problem 2's mutation line.

## 18. Implementation phases

Built on `feat/spec-068-stryker-mutation-evidence` off `main`, one branch per phase (`phase/spec-068-stryker-mutation-evidence/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Reader | `1-reader` | Record §11's Stryker.NET reports and pin the version; §4, the §5 model, the Spec 004 input and source additions, XPD086, XPD087. | Reader tests. | Specs 001, 002 (built), 004 (built). |
| 2. Rule | `2-rule` | §7, §8: the rule, its texts, the catalog row, the guide; `samples/mutation/rule/`. | Rule and harness tests. | 1; Spec 028 phase 1 (`ChangeGroups`); Spec 017 phase 1; Spec 018 phases 1–2. |
| 3. Command | `3-command` | §6: options, reading in `import`, `inputs.mutation[]`, the text line, the `CheckRules` line (per O1), the end-to-end test. | CLI and end-to-end tests. | 2; Specs 023, 038, 039 built. |
