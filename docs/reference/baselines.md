# Baselines

Findings can cite a test's execution history from the history branch ([history.md](history.md)): how often it failed, how long it usually takes. This page says what each number means, which part of history it comes from, and how sure it is. Design: [Spec 025](https://github.com/xping-dev/xping/blob/main/docs/specs/core/025-baseline-statistics.md).

History only adds words. It never changes a finding's level or whether a finding exists.

## Lifetime and window

Each test has one baseline per environment key and build target, with two parts:

| Part | Holds | Numbers from it |
|---|---|---|
| Lifetime | Exact counters since the test was first seen: runs, flaky runs, final failures, runs since the last failure | "0 failures in 380 runs", "23 of 380 runs failed first time", the failure-free streak |
| Window | The last `history.window` runs (default 100), oldest first | "6 of the last 100 runs", "the last 3 failed", durations |

Every number says which part it is over: "in 380 runs" is lifetime, "the last 100 runs" is the window.

## Measures

| Measure | Meaning |
|---|---|
| First-attempt failures | Runs whose first attempt failed: `flaky` + `fail`. The flakiness measure. |
| Final failures | Runs still failing after their retries (`fail`). "Main is broken" rather than flaky. |
| Failure rate | First-attempt failures over runs, with a Wilson 95 % interval. |
| Failure-free streak | Runs since the last failure. Exact for in-order runs, a lower bound after late ones. |
| Trailing final failures | `fail` runs at the end of the window, newest first. Two or more means the test is broken now. |
| p50, p95, p99 | Exact quantiles (linear interpolation, R-7) over the window's `pass` runs. A `flaky` run's duration is its retry's, so it isn't used; a `fail` run has none. |
| Dispersion | Robust spread over the median (scaled MAD or IQR). 0 when it can't be computed. |

Environments and targets are never combined: a Windows p99 and a Linux p99 are different facts.

A parameterized test has one baseline per case. Its cases (in one environment and target) are combined: counters are summed, so rates count case runs; confidence uses the largest case's runs, since cases run together; durations come from the slowest case (highest p99), since a timeout applies to every case. Text calls cases **variants**.

## Confidence

Each cited number carries a confidence, `{ level, runs }`, where `runs` is the sample behind it. A finding that cites several sets `historyConfidence` to the weakest. Below the floor of 5, history isn't cited at all and the finding reads as diff-only. The thresholds are fixed, not configurable.

| Claim | Sample | Not cited | `low` | `medium` | `high` |
|---|---|---|---|---|---|
| Failure count or rate (lifetime or window), streak | runs | < 5 | 5–29 | 30–99 | ≥ 100 |
| p50, p95 | passing samples | < 5 | 5–19 | 20–49 | ≥ 50 |
| p99 | passing samples | < 5 | 5–49 | 50–89 | ≥ 90 |

Why:

- **Counts.** 0 failures in n runs bounds the failure rate below about 3/n at 95 % (rule of three): 10 % at 30 runs, 3 % at 100. A test that fails 5 % of the time shows a failure in 100 runs with over 99 % probability.
- **Quantiles** need samples above them. p50 and p95 settle with tens of samples. A p99 from a window of 100 is near the slowest run, so it is `high` only when at least 90 of the window's runs passed: a test that fails or retries more than 10 % of the time never gets a `high` p99 with the default window. A `history.window` below 90 never gives a `high` p99, below 50 never `medium`.
- **Confidence follows the sample**, not the lifetime count: a test with 5 000 runs and 40 passing window samples has a `low` p99.

## Evidence

Three `history` evidence kinds are shared by the rules. Other kinds are listed on each rule's page.

### `failureHistory` (lifetime)

| Key | Type | Meaning |
|---|---|---|
| `runs` | integer | Lifetime runs; for variants, the largest variant's |
| `caseRuns` | integer | Summed runs of all variants. Only for variants. |
| `firstAttemptFailures`, `finalFailures`, `flakyRuns` | integer | Lifetime counters; for variants, summed over `caseRuns` |
| `rate`, `rateLow`, `rateHigh` | number | First-attempt failure rate and its 95 % interval. No interval for variants: their runs aren't independent. |
| `runsSinceLastFailure` | integer | The failure-free streak |
| `lastFailure` | string | ISO 8601 UTC with milliseconds. Absent when it never failed. |
| `cases` | integer | How many variants. Only for variants. |

Text: "0 failures in 380 runs on `main`." or "23 of 380 runs on `main` failed first time (6.1 %); 20 passed on retry; none in the last 300." The streak clause appears when the streak is at least 5 and shorter than the runs, and never for variants. For variants: "23 of 1900 runs of 5 variants on `main` failed first time (1.2 %); 20 passed on retry."

### `recentFailures` (window)

The keys of `failureHistory` without `runsSinceLastFailure` and `lastFailure`, over the window (`runs` is the window length), plus `trailingFinalFailures`.

Text: "6 of the last 100 runs on `main` failed first time (6 %); 5 passed on retry." or "0 failures in the last 100 runs on `main`." With two or more trailing final failures: "…; the last 3 failed."

### `durationBaseline` (window)

| Key | Type | Meaning |
|---|---|---|
| `p50Ms`, `p95Ms`, `p99Ms` | number | All three, to 0.01 ms |
| `samples` | integer | Passing samples used |
| `window` | integer | The window length |
| `runs` | integer | Lifetime runs, for context |
| `dispersion` | number | To 0.01 |
| `quantile` | string | `p50`, `p95` or `p99`: the one the text cites |
| `cases` | integer | How many variants. Only for variants; the numbers are the slowest variant's. |

Text: "p99 236 ms over the last 100 of 412 runs on `main`." When some window runs didn't pass: "p99 236 ms over 97 passing of the last 100 of 412 runs on `main`." For variants: "…, slowest of 5 variants."

## Number format

Invariant culture, no grouping separators, half away from zero.

- Durations below 10 ms have one decimal, a trailing `.0` dropped ("4.2 ms", "5 ms"); from 10 ms, whole milliseconds ("236 ms").
- Rates are percentages with at most one decimal and a space before `%` ("6 %", "6.1 %"). A rate that isn't 0 never reads "0 %" ("<0.1 %"), and one that isn't 1 never reads "100 %" (">99.9 %").
- Rates in `data` keep full precision.
