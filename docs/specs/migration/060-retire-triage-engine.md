---
spec: "060"
status: ready
depends_on: ["025", "032"]
---

# Spec 060: Retire the Pilot Triage Engine

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-060-retire-the-pilot-triage-engine). This file says exactly what to delete, keep and reword.
> Contract: none. Nothing here reaches a user, a schema, `--format json` or a config file. Code: deletions in `Xping.Core`, `Xping.Session` and `Xping.Cli`, their tests, one `.editorconfig` exception.
> No new diagnostic, exit code, config key, option, package or schema change.

## 1. Summary

The pilot's local flaky engine was moved to `Xping.Core/Triage` as a seed for XP005 (migration plan Q3, option a). Spec 032 then designed XP005 without it: XP005 is a pure function of Spec 023's `TestRun`, Spec 025's baseline statistics and the diff, and uses nothing from `Triage` (Spec 032 §16). Nothing composes the engine today; it is kept alive by a DI registration, a `CA1812` exception and 413 test methods.

This spec deletes it, and everything that only it (or the purged `report`/`where`/`clear` commands) used: ten statistics helpers, the local store's read and delete paths, the CLI's store factory. It keeps the three statistics helpers Spec 025 uses, trimmed to what Spec 025 calls, with remarks that no longer name the pilot.

XP005 itself is not built yet (Spec 032 is `ready`); deleting the engine doesn't wait for it, because nothing of the engine would be reused either way.

Despite the breakdown's old title ("Repurpose the Triage Engine for XP005"), nothing is repurposed: §6 says why.

## 2. Conventions

| Term | Meaning |
|---|---|
| Delete | `git rm` the file, or remove the member. No shim, no `[Obsolete]`, no replacement. |
| Keep | Unchanged, except for the rewording in §4.3. |
| Trim | Keep the file; delete the members named. |
| A user | Code outside the deleted set, or a written spec that names the type or member as something it builds on. A spec that only mentions the type as pilot code is not a user. |

## 3. Inventory

Checked against `main` at `c3cbe9d`. Every row was looked up with `grep` across `src/`, `tests/` and `docs/specs/`.

### 3.1 `Xping.Core/Triage` — delete all

| Path | What it is | User outside `Triage` |
|---|---|---|
| `AnalysisContext.cs`, `RevisionContext.cs`, `LocalAnalysisConstants.cs`, `EvidenceText.cs` | The engine's context, thresholds and evidence phrasing. | Statistics remarks and `FalseDiscoveryRateTests` only (both deleted or reworded below). |
| `FindingCoordinator.cs`, `FindingOrder.cs`, `LatestRunAnalyzer.cs` | Runs the providers, ranks and orders findings, analyses the newest run. | DI registration only (§3.4). |
| `Providers/` (`IFindingProvider`, `DurationProvider`, `FailureModeProvider`, `RetryProvider`, `VanishedProvider`) | The pilot's flakiness detectors. | DI registration and its test only. |
| `Indexes/` (`SessionOutcomes`, `SessionView`, `SignatureIndex`, `TestIndex`, `TriageSignature`) | Per-window session indexes. | `EvidenceLevelResolver`, `ImpactScorer` (deleted). |
| `Windowing/` (`AnalysisWindow`, `WindowResolver`) | Which local sessions form a window. | DI registration only. |
| `Model/` (`Finding`, `FindingId`, `FindingKind`, `LatestRunAnalysis`, `PopulationRule`, `Repro`, `Severity`) | The engine's own finding model. Spec 004 §11 left it as a separate namespace. | None. `Repro` is the "Spec 060 decides" item of Spec 081 §16 (out of scope): XP005's re-run commands are Spec 081's `RerunPlanner`, so it goes. |
| (already gone) `ParallelSensitiveProvider`, `TimeSensitiveProvider`, `ReproTarget` | Deleted by Spec 001 (§11) when their inputs left the session. | — |
| `ShortNames.cs` | `Class.Method(args)` display names. | None. Spec 020 §17 names it as an example of a name splitter; reporters print names whole (Spec 034 §2) or shorten them themselves (Specs 035, 036). |
| `Store/SessionSource.cs` | The engine's only disk reader, over `ILocalSessionStore.ReadRecent`/`ReadEach`. | None. |

### 3.2 `Xping.Core/Statistics` — keep three, delete ten

Spec 025 §10 names its users: `WilsonInterval`, `Quantile.Interpolated` and `RobustDispersion.Of`. Spec 024's runner slowdown is its own median (Spec 024 §9); Specs 029, 030, 032 and 083 go through Spec 025. No written spec uses a two-sample test, trend test or FDR control.

| File | Verdict | Why |
|---|---|---|
| `WilsonInterval.cs` | **Trim**: keep `ConfidenceZ`, `LowerBound` and `UpperBound` (both overloads each), `Proportion`; delete both `DifferenceBoundNearestZero` overloads and `Square`. | Spec 025 §5 (rates, Wilson 95 %). The difference bound has no caller in production code (only its tests and `FisherExact`'s remarks). |
| `Quantile.cs` | **Trim**: keep `Interpolated`; delete `NearestRank`. | Spec 025 §5 (R-7 quantiles). `NearestRank` served only `RetryProvider`. |
| `RobustDispersion.cs` | **Keep.** | Spec 025 §5 (dispersion). |
| `BenjaminiHochberg.cs` | Delete. | Only `FindingCoordinator` and the providers. |
| `BrunnerMunzel.cs`, `HodgesLehmann.cs` | Delete. | Only `DurationProvider`. |
| `FisherExact.cs` | Delete. | Only `VanishedProvider`. |
| `KendallTau.cs`, `CochranArmitage.cs`, `TrendPoint.cs`, `NormalTail.cs` | Delete. | Only each other: already dead before this spec. |
| `ImpactScorer.cs` | Delete. | Only `FindingCoordinator`; reads `Triage` types. |
| `EvidenceLevelResolver.cs` | Delete. | Only `Triage`; reads `TestIndex` and the pilot's 8/15-session bands. Replaced by Spec 004's `historyConfidence` and Spec 025 §7 (Spec 025 §10). |

A pure helper deleted here can come back from git history when a spec needs it, with that spec's tests.

### 3.3 `Xping.Session/Store` — delete the read and delete paths

`ILocalSessionStore` holds the SDK's write path (`Write`, retention, path resolution) and the pilot CLI's read paths. The readers were `Triage` (`ReadRecent`, `ReadEach`) and the purged `where` and `clear` commands (`Summarize`, `Delete`). Spec 022 reads the store its own way (`LocalStorePathResolver.ResolveForRead`, `SessionFileName`, Spec 022 §9) and says these reads aren't used. The SDK only writes.

| Item | Verdict |
|---|---|
| `ILocalSessionStore.ReadRecent`, `ReadEach`, `Summarize`, `Delete` and their `JsonSessionStore` implementations, with the helpers only they call: `Files` and `ListNewestFirst` (`ReadEach`), `CompareNewestFirst` (`ReadRecent`; `internal static`, so no analyzer flags it), `TryRewriteFile` (`Delete` by assembly) | Delete. |
| `LocalSessionReadResult`, `LocalSessionFile`, `LocalStoreAssembly`, `LocalStoreSummary` (in `ILocalSessionStore.cs`) | Delete. |
| `SessionAssemblies.Covers`, `Project`, `Excluding` (and the private `Filter`) | Delete: only the reads and `Delete` scoped by assembly. `SessionAssemblies.Of` stays (file names, retention). |
| `ReportWindow` | Delete the class. `DefaultRuns` (20) becomes `StoreRetention.SparedRunsPerAssembly`, an `internal const` with the same value (tests read it, §3.5), so the size pass keeps its behaviour (§6). `DefaultDays` goes: its only users were `Triage` and an options test. |
| `LocalStoreOptions` remarks | Reword: no `ReportWindow`, no `--runs`/`--since`/`--test`. Defaults unchanged (50 runs, 100 MB, 30 days; Spec 022 §7 relies on them). |
| `ILocalSessionStore` and `SessionAssemblies` remarks | Reword: the store is the SDK's write path, not "the substrate for local analysis"; no "report" that a read or a scope serves. `SessionAssemblies` explains `Of` only. |
| `LocalSessionStore` | Keep `Create` (Spec 061 later makes the class public, renames `Create` to `Open` and deletes `ILocalSessionStore`). Its remark ("the CLI reads full sessions through this for local analysis") becomes the SDK's write path. Gains `internal const string StoreVariable = "XPING_LOCAL_STORE"` (§3.4). |
| `StoreRetention`, `JsonSessionStore` and `SessionFileName` remarks, and kept test comments | Reword: `SessionFileName`'s tags exist for retention's per-assembly count, not for a scoped read; comments such as `RetentionCountsRunsPerAssembly`'s "the report's default window" go; no "default report window", no "empty another's report" (`Ranked.InWindow` becomes `Ranked.Spared`); `WriteThenMove`'s `File.Replace` branch is justified by an existing file of the same name, not by a rewrite. |
| `ILocalSessionStore.IsAvailable`, `StorePath`, `SessionsPath`, `Write`; `JsonSessionStore`'s write, temp-file and retention code; `TryReadFile`, used by retention to name a file's assemblies | Keep. |

### 3.4 `Xping.Cli`

| Item | Verdict |
|---|---|
| `Hosting/ServiceCollectionExtensions.AddXpingLocalAnalysis` and its `TODO(spec)` | Delete, with the `Triage` usings. |
| `Services/LocalSessionStoreFactory.cs` (`ILocalSessionStoreFactory`, `LocalSessionStoreFactory`) and its registration | Delete: `Create` returns a store to read, and nothing reads one. `StoreVariable` moves to `Xping.Session/Store/LocalSessionStore.StoreVariable` (Xping.Session already has `InternalsVisibleTo` `xping`; Spec 022 adds `Xping.Evidence`), so the CLI and every project in this repository name it once; `LocalStorePathResolverTests` and `JsonSessionStoreTests` use it instead of their own string. It stays internal: the SDK (another repository) can't see it, and a public name is Spec 061's call. |
| `Hosting/ProcessEnvironment` and its `IEnvironmentVariableProvider` registration | Keep: Spec 008's provider readers and Spec 022's `XPING_LOCAL_STORE` read go through it. Its remark drops the purged auth commands. |

### 3.5 Configuration and tests

| Item | Verdict |
|---|---|
| `.editorconfig`: the `[src/Xping.Core/Triage/**.cs]` section (`CA1812` off) and its comment | Delete. |
| `tests/Xping.Core.Tests/Triage/` (16 files, 413 test methods, with `TestSessionFactory`, `EvidenceSamples`, `Calibration`) | Delete. |
| `tests/Xping.Core.Tests/Xping.Core.Tests.csproj`: the `<Compile Include>` link to `Xping.Session.Tests/Diagnostics/RealFailureSamples.cs` | Delete: `FailureModeProviderTests` was its only user in `Xping.Core.Tests` (Spec 062 §4.1). The file stays in `Xping.Session.Tests`. |
| `tests/Xping.Core.Tests/Statistics/`: `BenjaminiHochbergTests`, `FalseDiscoveryRateTests`, `BrunnerMunzelTests`, `HodgesLehmannTests`, `FisherExactTests`, `KendallTauTests`, `CochranArmitageTests`, `NormalTailTests`, `EvidenceLevelResolverTests` | Delete. |
| `WilsonIntervalTests`, `QuantileTests`, `RobustDispersionTests` | Keep. Namespace `Xping.Core.Tests.Triage` → `Xping.Core.Tests.Statistics`; drop the `using Xping.Core.Triage`; delete the `DifferenceBoundNearestZero` and `NearestRank` cases; reword comments that name providers (§4.3). |
| `tests/Xping.Cli.Tests/Hosting/ServiceCollectionExtensionsTests` | Keep `EveryRegisteredServiceCanBeBuilt`; drop the `IFindingProvider` count assertion and its using. |
| `tests/Xping.Cli.Tests/Services/LocalSessionStoreFactoryTests.cs` | Delete. |
| `tests/Xping.Session.Tests/Store/`: every test whose subject is a deleted member, by behaviour, not by name prefix: unscoped and scoped reads, read ordering and narrowing, unreadable-file counting by a read, summaries, delete and clear (scoped or not), rewrites of a mixed run after a scoped delete. In `JsonSessionStoreTests` that is `ReadRecent*`, `ReadEach*`, `Summarize*`, `Delete*`, `UnreadableFilesAreSkippedAndCounted`, `SessionsWithoutExecutionsAreSkippedButNotCountedAsUnreadable`, `ClearingEverythingRemovesTempFilesAndCountsOnlyRuns`, `AStaleTempFileFromAnEarlierCrashDoesNotBlockAWriteOrCountAsARun` (asserts on `Delete`; the stale-temp case of a plain write is `RetentionDeletesATempFileAKilledWriteLeftBehind`), `AScopedDeleteLeavesAFileItOnlyPartlyReadWhole`, `AScopedClearLeavesTempFiles`, `ScopedReadSkipsAnotherAssemblysFileWithoutOpeningIt`, `ARunCoveringSeveralAssembliesIsARunOfEachOfThem`, `AScopedReadNarrowsAMixedRunToTheRequestedAssembly`, `AMixedRunCostsOneSlotOfTheRequestedMaximum`, `ScopedReadingIsUnaffectedByWhichAssemblyRanFirst`, `AStrippedRunKeepsItsIdentityAndStaysReadable`, `ARewriteNeverLeavesTheStoreWithoutTheRunItIsReplacing`, `ARunThatNamedNoAssemblyIsUnreachableByAnyScope`, `ReadingBeforeAnythingIsWrittenYieldsAnEmptyResult`. Elsewhere: `SessionAssembliesTests`' `Covers`/`Project`/`Excluding`/filter cases, `LocalStoreReviewFixesTests.AMalformedSessionDoesNotBreakDelete`, `LocalStorePerformanceTests.ReadingAFullWindowIsFastEnoughForTheCli`, `LocalStoreOptionsTests.DefaultsCoverTheReportsDefaultWindow` and `SummaryTypesRejectNullArguments`. | Delete. |
| Write and retention tests that only *observe* the store through `ReadRecent` (the `Retention*` cases, `AnUndatedSessionIsNotTheFirstRunRetentionRemoves`, `WriteNamesTheFileAfterTheAssembliesItsExecutionsCover`, and `WriteThenReadPreservesEverythingAnalysisNeeds`, renamed `AWrittenSessionReadsBackWhole`: the only round-trip test of the write path) | Keep the behaviour, change the observation: a test-only `StoredSessions.Read(store, assembly = null)` lists `SessionsPath` by `SessionFileName.SearchPattern`, newest name first, gunzips each file and parses it with `SessionDocument.Read` (as `JsonSessionStore.TryReadDocument` does), and with an assembly keeps the files whose `SessionAssemblies.Of` contains it (so per-assembly retention counts stay checked). The size-pass test, renamed `RetentionBySizeSparesEveryAssemblysNewestRunsFirst`, reads `StoreRetention.SparedRunsPerAssembly` instead of `ReportWindow.DefaultRuns`. `RetentionCountsRunsPerAssembly` asserts what retention keeps, 40 runs per assembly under `MaxRuns` 50: its 20 was `ReadRecent`'s limit, not retention's. |
| `.github/workflows/ci.yml`: Windows skips `Category=Performance` because the deleted read test missed its budget there | Phase 2 runs the remaining write budgets on Windows once. If they pass, drop the filter (and the coverage comment's reason); if not, keep it and update the comment and the migration plan's row with the write test's measured time. |

## 4. Code changes

### 4.1 Order

One feature branch, two phases (§10), each green: `Xping.Core` and `Xping.Cli` first, then the store, so the store's reads lose their last caller before they go.

### 4.2 What the build proves

`AnalysisMode=All` with warnings as errors turns every leftover into a build failure: an unused private member (IDE0051), an unused using (IDE0005), an internal class nobody instantiates (CA1812, now on for the whole of `Xping.Core`), a `cref` to a deleted type (CS1574). No extra test is added for "nothing left".

### 4.3 Remarks in kept files

The kept statistics remarks justify themselves by the pilot ("every rate a provider computes", "the duration provider reads three quantiles", "the report says a rate is at least…", "`LocalAnalysisConstants`", "`ImpactScorer`"). Reword each to the property it states, without naming a caller: a reader of Spec 025's code shouldn't look for providers. `UpperBound`'s remark ("exists to feed `DifferenceBoundNearestZero`") becomes the bound's own definition. Where a remark's only point was a pilot caller (`Quantile.NearestRank`'s lower-middle preference, `WilsonInterval`'s ranking argument), it goes with the member or is cut to the property. No behaviour changes: the kept tests pass unchanged apart from §3.5.

## 5. Tests

Nothing new beyond `StoredSessions` (§3.5). Done when:

- `dotnet build` is clean, `dotnet format --verify-no-changes` passes, and `dotnet test` passes for every project.
- `grep -rn "Xping\.Core\.Triage\|Tests\.Triage" src tests` finds nothing. (`RuleCategory.Triage`, `RuleIds.FailureTriage` and Spec 032's `Rules/FailureTriage` are XP005's, not the engine's.) `grep -rn "ReportWindow\|ReadRecent\|LocalSessionStoreFactory\|LocalAnalysisConstants" src tests` finds nothing.
- `.editorconfig` has no `Triage` section.

## 6. Decisions

| Question | Decision |
|---|---|
| Repurpose any part of the engine for XP005? | No. Spec 032 §16: its inputs are windows of local sessions with the pilot's model; XP005's are a `TestRun`, `TestBaseline`s and the diff. Nothing ports without a rewrite. The spec is renamed from "Repurpose" to "Retire" to say so; the number stays. |
| Keep a statistics helper "for later"? | No. Keep only what a written spec uses (Spec 025). Git history keeps the rest; a spec that needs one brings it back with its tests. |
| Delete the store's reads here, or in Spec 061 or 062? | Here. They exist for `Triage` and the purged commands, and Spec 022 already chose not to use them. Leaving them makes Spec 061 decide the public surface of code nobody calls. |
| Retention behaviour | Unchanged. The size pass still spares each assembly's newest 20 runs first; only the name stops pointing at a report that no longer exists. Whether the SDK store needs that rule is Spec 061's question, not a deletion's. |
| Where `XPING_LOCAL_STORE` is named | `LocalSessionStore.StoreVariable` in `Xping.Session` (internal): one definition for this repository, next to the store it names. The SDK keeps its own string until Spec 061 decides the public surface. |
| Determinism test the breakdown asked for | Comes with XP005's implementation: Spec 032 §14 runs Spec 004's `AssertDeterministic` over it. The engine had none to lose (migration plan). |

## 7. Risks

- **A deleted helper is wanted later** (a two-sample duration test for XP002, an FDR pass over many XP005 findings). Cheap to restore from history; the tests come with it.
- **An unbuilt spec still names a deleted member.** Checked: Spec 022 and its breakdown entry (`LocalSessionStoreFactory`), Spec 020 (`ShortNames`) and the `sdk-on-xping-session` follow-up (`ReadRecent`, the read budget), all updated here (§8).

## 8. Conflicts found while writing this spec

- **Breakdown title and purpose.** "Repurpose the Triage Engine for XP005" no longer matches its scope (delete all). Renamed "Retire the Pilot Triage Engine"; scope widened to the store reads and the CLI factory that only the pilot used.
- **Spec 022 §3** named `LocalSessionStoreFactory.StoreVariable`; now `LocalSessionStore.StoreVariable`, moved by whichever of Spec 022 and this spec's phase 2 lands first, so 022 doesn't depend on 060. §9's note on the old reads now says this spec deletes them.
- **Spec 020 §17** named `ShortNames` as a splitter that shows fragments in reports; it is deleted, so only `IdentityKeys.ClassOf` remains as the example.
- **Spec 022's breakdown entry** named `LocalSessionStoreFactory` as a starting point; now `LocalSessionStore.StoreVariable`.
- **Follow-up `sdk-on-xping-session.md`** recommended `ReadRecent(n)` in the SDK's public facade and kept every `LocalStorePerformanceTests` budget. The SDK only writes: the facade is `Create` and `Write`, and the budgets kept are the write budgets.
- **Spec 025 §10, §14** and **Spec 004 §11** left `EvidenceLevelResolver` and the engine's model to this spec: deleted.
- **Spec 081 §16** left the `Repro` model to this spec: deleted (§3.1).
- **Migration plan** rows for `Report/Scoring` (statistics "for XP002 verdicts, XP005, baselines"), `Report/{Providers,…}`, the dropped-tests note and the `CA1812` exception describe the interim state; each now points here.

## 9. Open points

None that block. One for the record:

- **O1. Restore the pilot's flakiness signals as rules later?** Duration regressions (`DurationProvider`), retry masking (`RetryProvider`) and vanished tests (`VanishedProvider`) have no new-product rule. XP002 covers loosened timeouts, XP005 failing tests. If one is wanted, it is a new rule spec on Spec 025's statistics, not a revival of this code.

## 10. Implementation phases

Feature branch `feat/spec-060-retire-triage-engine` (the spec itself was written on a separate docs branch).

| Phase | Branch | Content | Done when |
|---|---|---|---|
| 1. Engine | `phase/spec-060-retire-triage-engine/1-engine` | §3.1, §3.2, §3.4's `AddXpingLocalAnalysis`, §3.5's `.editorconfig`, Core statistics and Cli hosting test rows, §4.3. | Build, format and all tests green; no `Xping.Core.Triage` namespace. |
| 2. Store | `phase/spec-060-retire-triage-engine/2-store` | §3.3, §3.4's factory, §3.5's Session and factory test rows, `StoredSessions`. | §5 in full. |
