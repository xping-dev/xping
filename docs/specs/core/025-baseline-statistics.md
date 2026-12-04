---
spec: "025"
status: in-progress
depends_on: ["001", "004", "006"]
---

# Spec 025: Baseline Statistics & Confidence

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-025-baseline-statistics--confidence) (Q7, Q14, Q16, pre-spec §11.9). This file says exactly what to build.
> Contract: no schema. Code: `Xping.Core/Statistics/Baselines` (pure functions over Spec 004's `TestBaseline`) and three shared evidence kinds, `failureHistory`, `recentFailures` and `durationBaseline`, that reach `--format json` (Spec 007). Project: `Xping.Core`. No new diagnostic code, no new package.

## 1. Summary

Spec 006 folds runs into a `TestBaseline` per test key, environment key and target: lifetime counters and a window of the last N samples. This spec turns one baseline, or the baselines of one parameterized test, into the numbers rules cite, and says how sure each number is. It fixes:

- the measures: failure counts and rates with Wilson intervals, the failure-free streak, durations (p50, p95, p99, dispersion) (§4, §5);
- which part of the history each measure comes from, lifetime or window (§3);
- how the cases of a parameterized test are combined, and that environments and targets never are (§6);
- the confidence levels and their fixed thresholds, and the floor below which history isn't cited (§7);
- the shared history evidence kinds and their wording, so XP002, XP003 and XP005 say the same thing the same way (§8);
- how hostile baselines are read without throwing (§9).

Rules of thumb: **every number says what it is over** ("0 failures in 450 runs" is lifetime, "p99 236 ms over the last 100 runs" is the window). **Confidence follows the sample the number came from**, not the lifetime count. **History only adds words** (Q7): nothing here feeds a finding's level.

Out: the fold itself (counters, window, aliases, retention: Spec 006 §7). The runner slowdown factor (Spec 024 §9). Reading history and IO (Specs 006 §9, 026). Each rule's message and verdict (Specs 029, 030, 032).

## 2. Conventions

| Topic | Rule |
|---|---|
| Purity | No IO, no clock, no randomness. Same input, same output, same bits. |
| Arithmetic | Counters are summed in `long`. Rates and quantiles are `double`, computed in a fixed order, so results are bit-identical on every machine. |
| Rounding | Only for evidence `data` and text (§8): durations in `data` to 0.01 ms, half away from zero; text as §8.4. `dispersion` to 0.01. Rates in `data` keep full precision, so a non-zero rate is never stored as 0. The stats records keep full precision. |
| Order | Baselines are processed sorted by `TestKey`, ordinal, whatever order the caller passed. |
| Failure | A run whose first attempt failed: outcome `fail` or `flaky` (Q16). A `timeout` attempt is a failure (Spec 006 §5.2). |

## 3. Lifetime and window

Q14 keeps two parts of history. Each measure comes from exactly one:

| Part | Source | Measures |
|---|---|---|
| Lifetime | `Runs`, `FlakyRuns`, `FinalFailures`, `RunsSinceLastFailure`, `LastFailure` (exact, never pruned) | failure counts and rates "in N runs", the failure-free streak |
| Window | `Window`, oldest first, at most `history.window` samples | recent failure rates, trailing final failures, durations, signature matches |

Text and data always name the part (§8). Q14's "recent failure rate" is the window's; the lifetime rate is kept because "0 failures in 450 runs" is the strongest claim history can make.

## 4. API

```csharp
// Xping.Core/Statistics/Baselines
public static class BaselineStatistics
{
    // One baseline.
    public static BaselineStats Of(TestBaseline baseline);

    // The cases of one parameterized test in one environment and target (§6).
    // Throws ArgumentException when the list is empty, mixes environment keys or targets, or repeats a TestKey.
    public static BaselineStats Combine(IReadOnlyList<TestBaseline> cases);

    // ForDeclaration's result split per (environment key, target), sorted by environment key,
    // then target (null first), ordinal; each group's baselines sorted by TestKey.
    public static IReadOnlyList<BaselineGroup> Group(IReadOnlyList<TestBaseline> baselines);

    // How often a failure signature appears among the window's failures (§5.4).
    public static SignatureMatches MatchSignature(TestBaseline baseline, FailureSignature signature);
}

public sealed record BaselineGroup(string EnvironmentKey, string? Target, IReadOnlyList<TestBaseline> Cases);

public sealed record BaselineStats(
    string EnvironmentKey, string? Target, int Cases,
    FailureStats Lifetime, FailureStats Recent,
    long RunsSinceLastFailure, DateTimeOffset? LastFailure,
    int TrailingFinalFailures,
    DurationStats? Durations);              // null below the floor (§7)

public sealed record FailureStats(
    long Runs,                               // the confidence denominator (§6)
    long Trials,                             // case runs; equals Runs for one case
    long FirstAttemptFailures, long FinalFailures, long FlakyRuns,
    RateEstimate? FirstAttemptFailureRate,   // null when Trials is 0
    RateEstimate? FinalFailureRate,
    RateEstimate? RecoveryRate,              // FlakyRuns / FirstAttemptFailures; null without failures
    HistoryConfidence? Confidence);          // null below the floor

public sealed record RateEstimate(long Events, long Trials, double Rate, double Low, double High);

public sealed record DurationStats(
    int Samples, double P50Ms, double P95Ms, double P99Ms, double Dispersion,
    string CaseKey,                          // the case the durations come from (§6)
    int WindowRuns, long Runs)               // that case's window length and lifetime runs
{
    public HistoryConfidence? Confidence(DurationQuantile quantile);   // §7
}

public enum DurationQuantile { P50, P95, P99 }

public sealed record SignatureMatches(int Matches, int FailuresWithSignature, int Failures);

public static class HistoryConfidences
{
    public const int Floor = 5;                                                            // §7
    public static HistoryConfidence? ForRuns(long runs);                                 // §7
    public static HistoryConfidence? ForDurations(DurationQuantile quantile, int samples);
    // The weakest of the confidences a finding cites; null when all are null.
    public static HistoryConfidence? Weakest(IEnumerable<HistoryConfidence?> confidences);
}

public static class BaselineEvidence                                                      // §8
{
    public const string FailureHistoryKind = "failureHistory";
    public const string RecentFailuresKind = "recentFailures";
    public const string DurationBaselineKind = "durationBaseline";
    public static Evidence? FailureHistory(BaselineStats stats, string branch);
    public static Evidence? RecentFailures(BaselineStats stats, string branch);
    public static Evidence? DurationBaseline(BaselineStats stats, DurationQuantile quantile, string branch);
}
```

`HistoryConfidence` and `HistoryConfidenceLevel` are Spec 004's (`Xping.Core/Findings`). `HistoryConfidence.Runs` is an `int` and its constructor doesn't clamp, so `ForRuns` and `ForDurations` pass `Math.Min(n, int.MaxValue)`.

## 5. Measures

### 5.1 Failures (lifetime)

From the counters, for one baseline, after §9's clean-up of bad values:

- `Runs` = `Trials` = `baseline.Runs` (raised to the failure count when that is larger, §9).
- `FirstAttemptFailures` = `FlakyRuns + FinalFailures` (Q16; no separate counter, Spec 006 §13). This is the flakiness measure.
- `FinalFailureRate` = `FinalFailures / Runs`: how often the test was still failing after its retries, "main is broken" rather than flaky.
- `RecoveryRate` = `FlakyRuns / FirstAttemptFailures`: of the runs that failed first time, how many passed on retry. Spec 032 reads recovery as `flaky` runs in the window (§6.2 there), not this rate.
- Each rate is a `RateEstimate`: the point estimate and the Wilson 95 % interval (`WilsonInterval`, z = 1.96). Wilson, not Wald, because the interesting rates sit at 0 and 1, where Wald has zero width.
- `RunsSinceLastFailure`, `LastFailure`: copied. This is the **failure-free streak**: "no failure in the last 300 runs" holds even when the test failed once a year ago. It is exact for in-order runs and a lower bound after late runs (Spec 006 §7.3), which only makes a claim weaker.

### 5.2 Failures (window)

The same fields over the window: `Runs` = `Trials` = window length; `FlakyRuns` and `FinalFailures` count the samples with outcome `flaky` and `fail`.

`TrailingFinalFailures`: how many samples at the end of the window, newest first, are `fail` before the first that isn't. Two or more means main is broken now, whatever the rate says (Spec 032).

### 5.3 Durations (window)

- **Samples**: the window samples with outcome `pass` and a finite, non-negative `DurationMs`. `flaky` samples are left out: their duration is the retry's, and a retry can run warm. `fail` samples have no duration (Spec 006 §5.2). This is the same selection as Spec 024 §9.1 step 3, so the slowdown factor and the baseline agree on what "usual" is.
- **Floor**: fewer than 5 samples gives `Durations = null`.
- **Quantiles**: exact, from the sorted samples (Q14; no sketches), by linear interpolation between the two nearest ranks (`Quantile.Interpolated`, the R-7 definition). Durations are continuous, so interpolation is the right definition (`Quantile` remarks). p50 is the median Spec 024 uses.
- **Dispersion**: `RobustDispersion.Of(samples)`: the larger of the scaled MAD and IQR over the median, corrected for sample size. Zero when it can't be computed, or when the result isn't finite (a tiny median under a huge spread overflows). Spec 029 may use it to tell a steady test from a noisy one; nothing gates on it here.

With the default window of 100, p99 interpolates between the two slowest passing runs. For a timeout that is the right number: the old limit had to clear the slowest normal run. Confidence (§7) says how little a p99 from few samples means.

### 5.4 Signature matches (window)

For XP005 (Spec 032): over the window's `fail` and `flaky` samples, `Failures` counts them, `FailuresWithSignature` those with a signature, `Matches` those whose signature equals the given one. Equal means same `version`, `dialect` and `hash` (Spec 001 §3.8: signatures of different versions or dialects are never compared). `quality` and the display fields don't count.

## 6. Combining

### 6.1 Cases of one test

A diff finding is about a declaration; history is per execution key, so a parameterized test has one baseline per case (Spec 004 §7.4). An unfingerprinted inherited test also has one per concrete class (`DeclarationKeys.Of`). Both are "cases" here; text calls them **variants**, which fits either. `Combine` takes the cases of **one** environment key and target:

| Field | Combined |
|---|---|
| `Trials`, failure counters | Summed: every case run that failed is a failure. |
| `Runs` | The **largest** case's `Runs`. The cases of one test run together, so five cases × 380 runs is 380 runs of evidence, not 1 900. Confidence uses this (§7). |
| Rates | Over the summed counters: a rate per case run. |
| `RunsSinceLastFailure` | The smallest across cases: the test's most recent failure is its newest case failure. |
| `LastFailure` | The latest. |
| `TrailingFinalFailures` | The largest: one broken case is a broken test. |
| `Durations` | The **slowest case**: the case with the highest p99 among cases at or above the floor; a tie goes to the first `TestKey`, ordinal. All its fields come from that case, including `WindowRuns` and `Runs`, and `CaseKey` names it. A timeout or budget applies to every case, so the slowest is what it must clear. Pooling windows would hide a slow case among fast ones. |
| `Cases` | How many baselines were combined. |

`Of(b)` equals `Combine([b])`.

### 6.2 Environments and targets

Never combined (pre-spec §5: baselines are per environment key, never mixed). A Windows p99 and a Linux p99 are different facts. `Group` splits `ForDeclaration`'s result; the rule decides what to cite per group:

- **XP002** (Spec 029 §7): the groups the PR's run has, or every group when it ran in none; one `durationBaseline`, from the group its verdict comes from (the highest p99, or the slowest runner that explains a timeout).
- **XP003** (Spec 030 §7.2): "0 failures" only when every group has none, below the floor included, citing the group with a confidence and the most runs; otherwise cite the group with a confidence and the most first-attempt failures, then the highest rate, so a claim never hides flakiness in another environment. When only groups below the floor failed, nothing is cited. Ties go to `Group` order.
- **XP005** (Spec 032 §6.1): no combining at all; the failing execution's own key, environment and target (`Find`). When that has no confidence, Spec 032 §6.1 picks one baseline of the same key (same target, or any when the test has none) across every environment, own included, as XP003 picks a group; the message says so. A local run's key never equals a CI key (Spec 024 §4.3).

## 7. Confidence

`historyConfidence` (Spec 004 §4.5) is `{ level, runs }`. `runs` is the sample size behind the cited number: lifetime `Runs` for lifetime claims, window length for recent rates, duration `Samples` for quantiles. Fixed in code, not configurable (Spec 005 §6.7), and documented in `docs/reference/baselines.md`.

| Claim | Sample | none (not cited) | `low` | `medium` | `high` |
|---|---|---|---|---|---|
| Failure count or rate (lifetime or window), failure-free streak | runs | < 5 | 5–29 | 30–99 | ≥ 100 |
| p50, p95 | passing samples | < 5 | 5–19 | 20–49 | ≥ 50 |
| p99 | passing samples | < 5 | 5–49 | 50–89 | ≥ 90 |

Why these numbers:

- **The floor of 5** is pre-spec §11.9's "fall back to diff-only wording below threshold". Below it a rule cites no history and sets no `historyConfidence`; its message reads as if there were none. It matches the pilot's per-test reporting floor (`MinimumSessionsPerTestToReport`).
- **Counts**: 0 failures in n runs bounds the failure rate below about 3/n at 95 % (rule of three). At 30 runs that is 10 %; at 100 runs, 3 %. A test that fails 5 % of the time shows at least one failure in 100 runs with over 99 % probability, so "0 failures in 100 runs" is a strong "not flaky". At 30 runs that probability is 79 %.
- **Quantiles**: a quantile needs samples above it. p50 and p95 settle with tens of samples. p99 from a window of 100 is near the slowest run; it is `high` only when the window is nearly all passes (≥ 90), and a test that fails or retries more than 10 % of the time never gets a `high` p99. That is the breakdown's risk: confidence follows the window, not the lifetime count. With the default window; a larger `history.window` holds more passing samples and can reach `high` despite failures. A team with `history.window` below 90 never gets a `high` p99, below 50 never `medium`. Documented.
- **Combined cases** use the largest case's `Runs` (§6.1), and the chosen case's samples for durations. Pooling never raises confidence above what one case has.

Every history item a rule cites has a confidence, so a finding with history evidence always has `historyConfidence` (Spec 004 §4.5). Items outside §8 use the count row: signature matches (§5.4) `ForRuns(window length)`; XP002's `runnerSpeed` (Spec 024 §9, Spec 029 §7.4) `ForRuns(SlowdownFactor.Tests)`, at least `medium` since the factor needs 30 tests. A finding citing several items sets `historyConfidence` to the weakest (`Weakest`: lowest level, then smallest `runs`). Confidence never changes a level or whether a finding exists (Q7, Spec 004 §8).

## 8. Evidence

Three `source: history` kinds that more than one rule cites. Their `data` keys and text are fixed here; rule specs add their own kinds for everything else. Each builder returns `null` when the measure is below the floor, so a rule can't cite what §7 says not to. `branch` is `IBaselineSource.Branch`, written with `FindingText.Name`. Text goes through `FindingText.Sentence`.

### 8.1 `failureHistory` (lifetime)

| Key | Type | Meaning |
|---|---|---|
| `runs` | integer | `Lifetime.Runs` (the confidence denominator; the largest case for cases) |
| `caseRuns` | integer | `Lifetime.Trials`. Only when more than one case was combined. |
| `firstAttemptFailures`, `finalFailures`, `flakyRuns` | integer | Lifetime counters. For cases they are summed, and their denominator is `caseRuns`, not `runs`. |
| `rate`, `rateLow`, `rateHigh` | double | First-attempt failure rate and its 95 % interval. Absent with no trials. For cases, `rateLow` and `rateHigh` are left out: case runs aren't independent, so an interval over them would claim too much. |
| `runsSinceLastFailure` | integer | The streak |
| `lastFailure` | string | ISO 8601 UTC, ms. Absent when none. |
| `cases` | integer | Only when more than one case was combined. |

Text:

- No failure: "0 failures in 380 runs on `main`."
- Failures: "23 of 380 runs on `main` failed first time (6.1 %); 20 passed on retry." The retry clause is always there, "0 passed on retry" included: it is what tells flaky from broken. When the streak is at least 5 and shorter than `runs`: "…; none in the last 300."
- Cases: the counts are case runs, so the text counts `Trials`, not `Runs`: "23 of 1900 runs of 5 variants on `main` failed first time (1.2 %)." and "0 failures in 1900 runs of 5 variants on `main`." The count and the rate always share a denominator. The streak clause is left out for cases.

### 8.2 `recentFailures` (window)

Same keys as `failureHistory` without `runsSinceLastFailure` and `lastFailure`; `runs` is the window length (`caseRuns` the summed window lengths); plus `trailingFinalFailures`. Cases are worded as in §8.1. Text: "6 of the last 100 runs on `main` failed first time (6 %); 5 passed on retry." With no failures: "0 failures in the last 100 runs on `main`." With two or more trailing final failures: "…; the last 3 failed."

### 8.3 `durationBaseline` (window)

| Key | Type | Meaning |
|---|---|---|
| `p50Ms`, `p95Ms`, `p99Ms` | double | All three, whatever the text cites |
| `samples` | integer | Passing samples used |
| `window` | integer | `Durations.WindowRuns`: the window length of the case the durations come from |
| `runs` | integer | `Durations.Runs`: that case's lifetime runs, for context |
| `dispersion` | double | §5.3 |
| `quantile` | string | `p50`, `p95` or `p99`: the one the text cites |
| `cases` | integer | Only when more than one case was combined; the case is the slowest. |

Text: "p99 236 ms over the last 100 of 412 runs on `main`." When some window samples weren't passes: "p99 236 ms over 97 passing of the last 100 of 412 runs on `main`." "of N runs" is left out when N isn't larger than the window. Cases: "…, slowest of 5 variants."

### 8.4 Number format

Invariant culture, no grouping separators, half away from zero. Rounding applies to a double's shortest round-trip form (`"R"`), so 1.005 ms is 1.01 in `data` as a reader expects, not 1.00 by its binary value 1.00499…; magnitudes of 10^15 and above have no decimals to round and are kept. Durations: when the value rounded to 0.1 ms is below 10, that value with one decimal, a trailing `.0` dropped ("4.2 ms", "5 ms"); otherwise the **original** value rounded once to whole milliseconds (236.46 → "236 ms"; 9.97 → "10 ms"). Never rounded twice. Rates as percentages with at most one decimal, a trailing `.0` dropped, and a space before `%` as in Specs 004 and 007 ("6 %", "6.1 %"); a non-zero rate below 0.05 % is "<0.1 %" and one that would round to 100 % without being 100 % is ">99.9 %", so text never says "0 %" about a test that failed or "100 %" about one that passed.

## 9. Untrusted baselines

History is untrusted (Q7, Spec 006 §9.3). The reader validates files, but rules also get in-memory baselines (Spec 004 §8's adversarial sources: counters at `int.MaxValue`, a window longer than `Runs`, `LastFailure` before `FirstSeen`, durations of `double.MaxValue`). Every function here returns a result for any `TestBaseline`, never throws on its values, and never produces NaN or infinity (evidence refuses them, Spec 004 §4.4):

- A negative counter counts as 0. A null `Window` reads as empty and a null sample isn't one.
- Lifetime counters below the window's: `FlakyRuns` and `FinalFailures` are raised to at least the window's `flaky` and `fail` counts, so "0 failures in 380 runs" never sits beside a window with failures. The fold guarantees this for real history (Spec 006 §7).
- Then `Runs` and `Trials` are raised to at least `FlakyRuns + FinalFailures` and the window length, so rates stay in [0, 1] and text never says more runs failed than ran.
- Counters are summed in `long`, so `int.MaxValue` cases don't overflow.
- A duration that is NaN, infinite or negative isn't a sample.
- `double.MaxValue` durations: interpolation subtracts two non-negative finite values, so it stays finite. Dispersion can overflow; a non-finite dispersion is 0 (§5.3).
- A `long` sample size passed to `HistoryConfidence` is clamped to `int.MaxValue` (§4).
- The streak is clamped to [0, `Runs − FirstAttemptFailures`] (every failure comes before it), and, when the window holds a `fail` or `flaky` sample, to the number of samples after the newest one. `LastFailure` is dropped when there are no failures.
- Two baselines with the same `TestKey` in one `Combine` call are a programming error and throw (`IBaselineSource` never returns them), so order can't decide which is used.

Only programming errors throw: `null` arguments, an empty or mixed list, or a duplicate `TestKey` in `Combine`.

## 10. Decisions

| Question | Decision |
|---|---|
| Quantiles | Exact over the window, R-7 interpolation (Q14). No sketches. |
| Duration samples | `pass` samples with a finite, non-negative duration, as Spec 024 §9.1. A `flaky` run's duration is its retry's. |
| Flakiness measure | First-attempt failure rate, `(flaky + fail) / runs` (Q16, Spec 006 §13). Final-failure rate for "main is broken". |
| Interval | Wilson 95 %. |
| Lifetime or window | Both, and every number says which (§3). The failure-free streak is lifetime. |
| Confidence thresholds | §7. Fixed in code, documented; not configurable (Spec 005 §6.7). |
| Floor | 5 runs or samples: below it nothing is cited, no `historyConfidence`. |
| Parameterized tests | Cases combined within one environment and target: counters summed, confidence from the largest case, durations from the slowest case (§6.1). |
| Environments and targets | Never combined (§6.2). |
| Shared evidence kinds | `failureHistory`, `recentFailures`, `durationBaseline` owned here (§8). Rule-specific kinds stay in rule specs. |
| `EvidenceLevelResolver` | Not reused. Its bands (8 and 15 sessions) and the reporting floor belong to the pilot's Triage engine; Spec 060 deletes it with the rest. |
| Where | `Xping.Core/Statistics/Baselines`, public (rules may live outside Core). The existing internal helpers (`WilsonInterval`, `Quantile`, `RobustDispersion`) stay internal. |

## 11. Tests

`Xping.Core.Tests/Statistics/Baselines`. Baselines are built in memory by a `BaselineFixtures` helper (as Spec 004 §8's adversarial sources), since `TestBaseline` is an in-memory input; no file format is involved.

- Measures:
  - `FirstAttemptFailuresAreFlakyPlusFinal` / `NinetyFourPassesAndSixFlakyAreSixPercentFlakyAndNeverBroken` (Spec 032's fixture: first-attempt 6 %, final 0, recovery 100 %)
  - `SixFlakyIn380IsNotZeroFailures` (Spec 030's fixture)
  - `TheWilsonIntervalMatchesKnownValues` (0/100, 6/100, 100/100, 1/1) / `NoTrialsGiveNoRate` / `NoFailuresGiveNoRecoveryRate`
  - `TheStreakIsCopiedFromTheCounters` / `TrailingFinalFailuresCountFromTheNewestSample`
  - `OnlyPassingSamplesAreDurations` (flaky and fail excluded) / `FewerThanFiveSamplesGiveNoDurations`
  - `QuantilesAreInterpolatedR7` (against NumPy's default on fixed samples) / `TheMedianIsTheR7Midpoint` / `DispersionUsesRobustDispersion`
  - `SignaturesMatchOnVersionDialectAndHash` / `ADifferentVersionOrDialectNeverMatches` / `QualityDoesNotMatter`
- Combining:
  - `OneCaseCombinedEqualsOf` / `CasesSumCountersButRunsIsTheLargestCase` / `TheStreakIsTheSmallestAcrossCases`
  - `DurationsComeFromTheSlowestCase` / `ACaseBelowTheFloorIsNeverTheSlowest` / `ASlowestCaseTieGoesToTheFirstKey`
  - `CombiningMixedEnvironmentsOrTargetsThrows` / `CombiningNothingThrows` / `CombiningADuplicateKeyThrows` / `InputOrderDoesNotMatter`
  - `GroupSplitsByEnvironmentAndTargetInOrder`
- Confidence:
  - `RunThresholdsAreFiveThirtyAndOneHundred` (theory over 4, 5, 29, 30, 99, 100) / `DurationThresholdsDependOnTheQuantile` (theory)
  - `ConfidenceFollowsTheWindowNotTheLifetime` (5 000 runs, 40 passing samples → p99 `low`)
  - `CombinedCasesNeverRaiseConfidence` / `WeakestPicksTheLowestLevelThenTheSmallestSample`
- Evidence:
  - `Problem1DurationBaselineText` ("p99 236 ms over the last 100 of 412 runs on `main`.") / `Problem2FailureHistoryText` ("0 failures in 380 runs on `main`.") / `Problem3FailureHistoryText` (23 of 376 runs: "6.1 %"; 0 of 377 runs: "0 failures in 377 runs on `main`.") / `RecentFailuresTextOverTheDefaultWindow` ("6 of the last 100 runs … (6 %)")
  - `EveryBuilderReturnsNullBelowTheFloor` / `DataKeysAreTheDocumentedOnes` / `NumbersAreRoundedAsDocumented` / `RatesNeverReadZeroOrHundredWhenTheyArent`
  - `AWindowLongerThanRunsRaisesRuns` / `ALongBranchNameIsCut` / `CombinedCasesCountCaseRunsInText` / `CombinedDurationsCiteTheSlowestCasesWindow` / `ATinyNonZeroRateIsNotZeroInData` / `JustUnderTenMillisecondsReadsTen`
- Hostile input:
  - `AnyBaselineGivesFiniteStats` (theory over Spec 004 §8's `Extreme` and `Random(1..3)` shapes, and negative counters, failures above runs, lifetime failures below the window's, a streak longer than the runs after the failures, NaN and infinite durations, `[0.001 ×3, double.MaxValue ×2]` for dispersion overflow): the text never contradicts itself: no exception, no NaN or infinity, rates in [0, 1], every builder's `Evidence` constructs.
- Determinism:
  - `SameInputSameBits` (property style: shuffled case order and repeated calls give equal records, compared bit for bit).

## 12. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Statistics/Baselines/` (new) | `BaselineStatistics`, `BaselineGroup`, `BaselineStats`, `FailureStats`, `RateEstimate`, `DurationStats`, `DurationQuantile`, `SignatureMatches`, `HistoryConfidences`, `BaselineEvidence`, `BaselineText` (internal, §8.4; its rate formatting is the public `Xping.Core/Statistics/RateText`, shared with `xping stats`, Spec 083 §2). |
| `Xping.Core/Statistics/WilsonInterval.cs`, `Quantile.cs`, `RobustDispersion.cs` | Used as they are. Remarks that name the pilot's providers stay until Spec 060. |
| `docs/reference/baselines.md` (new) | What each number means, lifetime vs window, the confidence table and why, the evidence kinds. |
| `tests/Xping.Core.Tests/Statistics/Baselines/` (new) | §11. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- The fold and its associativity (Spec 006 §7, §14 `FoldingInOrderIsAssociative`).
- The runner slowdown factor (Spec 024 §9).
- Rule messages, verdicts and which group a rule cites (Specs 029, 030, 032).
- `EvidenceLevelResolver` and the Triage engine (Spec 060).

## 13. Risks

- **Thresholds are judgment calls.** The count thresholds rest on the rule of three; the quantile ones on the default window. They are constants in one place, revisited with history from the first teams; Spec 065's dataset study can't (batch has no history, Spec 065 §2).
- **p99 from a window of 100 is close to the maximum.** One slow outlier in the window moves it. Accepted: for a timeout, the slowest normal run is the question, and `durationBaseline` also carries p95.
- **Pass-only durations** drop flaky runs, so a test that is often flaky has fewer samples and lower confidence. That is the honest answer.
- **Case runs aren't independent.** Rates over combined cases count case runs; confidence uses the largest case's runs (§6.1), so the interval may look narrower than the evidence is. Text cites counts over case runs and no interval.
- **A late failure** makes the streak a lower bound (Spec 006 §7.3). It can only understate "no failure in N runs".

## 14. Conflicts found while writing this spec

- **The breakdown's acceptance criterion** `fold(fold(S, A), B) = fold(S, A ∪ B)` belongs to Spec 006, which owns the fold (§13 there) and already tests it. Replaced in the breakdown with this spec's criteria.
- **The breakdown listed `EvidenceLevelResolver` as a starting point.** It depends on the Triage engine's index and the pilot's session bands; not reused (§10). Spec 060 deletes it.
- **"Durations from passing attempts only"** (Q16) didn't say whether a `flaky` run's passing retry counts. It doesn't, matching Spec 024 §9.1 (§5.3).
- **Spec 029's acceptance criterion** said "p99 236 ms over 412 runs", but the p99 comes from the window, and verdicts must say which part they use. It now reads "p99 236 ms over the last 100 of 412 runs". The pre-spec's worked example keeps its short form.
- **Spec 007's goldens** cite `durationBaseline` and `failureHistory` with no owner for their data keys. They are this spec's (§8); Spec 007 points here. Problem 1's `historyConfidence` is `{ high, 100 }`, not the 412 lifetime runs: a quantile's sample is the passing window samples (§7). Spec 007's row says so.
- **Specs 041 and 084** listed 025 as a dependency, from when it owned the fold. They use Spec 006's fold only; the breakdown's dependencies and the history track's order are updated.
- **Spec 004 §7.4** said "Spec 025 says how to combine" the cases of a parameterized test, and §4.5 that it owns the thresholds. Both now point to §6 and §7.
- **Breakdown dependencies** listed only 006. This spec also needs 004 (`TestBaseline`, `HistoryConfidence`, `Evidence`) and 001 (signature equality). Updated.

## 15. Implementation phases

Built on `feat/spec-025-baseline-statistics` off `main`, one branch per phase (`phase/spec-025-baseline-statistics/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Measures and confidence | `1-measures` | §3–§7, §9 | Measures, combining, confidence, hostile input, determinism | — (needs Spec 006 phase 3: `TestBaseline` without `FirstAttemptFailures`, nullable `DurationMs`) |
| 2. Evidence | `2-evidence` | §8; `docs/reference/baselines.md` | Evidence | 1 |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
