---
spec: "029"
status: in-progress
depends_on: ["002", "003", "004", "006", "013", "014", "017", "018", "023", "024", "025", "027", "028"]
---

# Spec 029: Rule XP002 — Timeout Loosened

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-029-rule-xp002--timeout-loosened) (pre-spec §3, §4 Problem 1, §11.9; Q4, Q7, Q14, Q17). This file says exactly what to build.
> Contract: the rule class `TimeoutLoosenedRule` in `Xping.Core/Rules/TimeoutLoosened`, its evidence kinds and messages (§9). Project: `Xping.Core`, plus one line in `Xping.Cli`. Internal: no public schema. Evidence kinds reach Spec 007's check result, where readers ignore kinds they don't know.
> No new diagnostic, exit code, config key or package. One catalog change: XP002 also declares `changedFiles` as an optional input (§3).

## 1. Summary

XP002 flags a test that gave itself more time. It compares the old and new timeouts (Spec 003 §3.6, Spec 014) of each paired test (Spec 017) and reports:

- **raised**: a limit at least `RaisedRatio` (2) times larger (§6);
- **unbounded**: a limit replaced by an explicit infinite one (§6);
- **removed**: a limit that is gone (§6).

With history it adds a **verdict** on the limit that was raised or removed (§7): did the test's usual duration fit under the old limit, and was this run's runner slow enough to explain a timeout? Pre-spec §4 Problem 1 is the bar:

> Timeout raised 8× (250 ms → 2000 ms); p99 236 ms over the last 100 of 412 runs; runner 1.7× slower: re-run, don't change the test.

Rules of thumb, as in Specs 014 and 028: **a value XP002 isn't sure of is not compared**. An `unresolved` timeout is never compared by value. A removal next to a call XP002 can't see into only informs. And **history never decides**: it adds words and a verdict, never a finding, a level or a confidence (Q7, Spec 004 §8).

## 2. Conventions

As Spec 004 §2 and Spec 028 §2 (group, side). Also:

| Term | Meaning |
|---|---|
| Limit | One `timeout` fact (Spec 003 §3.6). |
| Pair | An old limit and the new limit §5 matches it with. |
| Old limit `L` | The old limit's `ms`, when it is `declared`. |
| Whole-test limit | A limit on the whole test: source `frameworkAttribute`. Every other source (`cancellationToken`, `waitAsync`, `wait`, `delayRace`, `elapsedAssertion`, `polling`, and any new one) may cover only part of the test. |
| Candidate | One environment key and target with a duration baseline for the test (§7.1). |
| Factor | Spec 024's runner slowdown factor for the session that ran the test (§7.2). |

## 3. Descriptor and inputs

The catalog row is Spec 004 §3.3's, with one more optional input: `XP002`, slug `timeout-loosened`, title "Timeout loosened", category `weakening`, default `warn`, not locked, inputs `testChanges` (required) · `baselines`, `results`, `changedFiles` (optional).

- **`changedFiles`** is new. Spec 024 §9.2 needs it to exclude tests in changed files from the slowdown factor, and §7.3 needs it to tell a slow runner from changed production code. Spec 024 §9.3 said XP002 "needs no new rule input", but `RuleContext` throws on an undeclared one (Spec 004 §6.2). Spec 004's row and `RuleCatalog` gain it.
- **`baselines`** and **`results`** feed only the verdict (§7). Without them XP002 is diff-only: same findings, same levels.
- **Class under test**: read from `TestChange.ClassUnderTest` (Spec 018 §5) for wording only (Q17), as Spec 028 §3.
- **Not read**: the session's runtime `timeoutBudget` (Spec 001). A later spec may use it; not v1.

## 4. Groups

XP002 walks `ChangeGroups.Of(context.TestChanges)` (Spec 028 §4) and skips a group exactly as Spec 028 §4 says: an `unchanged` primary change, or any `disabled` version. A skipped test (`skip` set) is compared as usual.

Limits are paired per **version pair**: each old version of the group against each new version (a pair or move: one; a split: the parent against each piece; a merge: each source against the merged test). Each version's limits are its `timeouts` in fact order (by span).

- A raise or an unbounded limit found in any version pair is a signal. Signals from **different** version pairs are one signal when they share the old limit (same old version and position in its fact order; a span isn't unique, since a helper's limits keep the helper's span: a split that raises the parent's limit in two pieces), or when their old limits are equal in `source`, value and `text` and they share the new limit or are both removals (a merge of two sources with the same limit, raised once or removed). Signals within one version pair are never merged: two equal `WaitAsync(1 s)` calls raised to 5 s are two signals. A merged signal reports the highest-priority one of its parts (§6), with its new limit; its old limit is the first in group order.
- An old limit is **removed** only when it is left unpaired in every version pair it takes part in: a split piece that never had the parent's limit doesn't make it removed while another piece kept it.

So a split that repeats the parent's `CancellationTokenSource(250)` in one piece and raises it to 2 s in another reports the raise, and a merge that keeps one of two equal limits is silent: each source pairs with the merged test's copy.

## 5. Pairing

Spec 014 lists every limit and gives no pairing key, so XP002 pairs them, per version pair (§4). Five passes, each in fact order on both sides, each on what earlier passes left; a pair consumes one limit from each side. Passes 1–2 run over **every** version pair of the group before passes 3–5 run over any: an old limit they paired anywhere (a split piece kept it) is not offered to pass 5 in the other version pairs, so it can't be paired with an unrelated limit of another source in another piece and read as raised. Passes 3–4 still see it: a piece that raised the limit another piece kept is a raise (§4's split example).

1. `elapsedAssertion` limits with a `subject`, against a new `elapsedAssertion` with an equal `subject` (ordinal). This keeps XP001's hand-off (Spec 028 §8, Spec 014 §8.4): the bound XP001 skipped is the one XP002 compares;
2. same `source`, value and `text`: an unchanged limit. Value too, because two calls of one same-file helper give facts with the helper's text and different values (Spec 014 §10). It runs before pass 3, so when one of two cancellation sources goes, the one that stayed is paired with itself and the other reads as removed, not as "raised";
3. same `source`, both values `declared` or `infinite`;
4. same `source`, the rest (an `unresolved` side): a literal moved to a constant in another file (`250` → `Settings.Timeout`) pairs here, after pass 3, so an unrelated new `unresolved` limit of the same source can't take the old limit from its real raise;
5. any source, only between limits whose values are `declared` or `infinite` on both sides, and never an old `infinite`: a limit moved to another form (`new CancellationTokenSource(250)` → `[Fact(Timeout = 2000)]`) is compared, not read as one removal and one addition. An unrelated new `unresolved` limit (`WaitAsync(cancel)`) must not hide a removed one, and an old "no limit" must not use up a new limit that replaced a real one.

In passes 2–5, two `elapsedAssertion` limits whose `subject`s are both present and differ pair only when each is the only `elapsedAssertion` with a `subject` on its side of the version pair: a renamed stopwatch (`sw` → `stopwatch`) is still compared, while with several timers a bound on `sw` and a bound on `total` never pair.

Old limits left after pass 5 are **removed**. New limits left are **added**: a tighter test, never reported.

### 5.1 Comparing a pair

| Old \ New | `declared` `n` | `infinite` | `unresolved` |
|---|---|---|---|
| `declared` `o` | **raised** when `n > o` and either `o = 0` or `n / o ≥ RaisedRatio`; else nothing | **unbounded** | not compared |
| `infinite` | nothing (tighter) | nothing | not compared |
| `unresolved` | not compared | not compared | not compared |

And for an old limit left unpaired:

| Old | Result |
|---|---|
| `declared` | **removed** |
| `unresolved` | **removed**, without a value, always `medium` (§5.2) |
| `infinite` | nothing: no limit before, none now |

- `RaisedRatio` is a code constant, `TimeoutLoosenedRule.RaisedRatio = 2`, not config (Spec 005 §6.7). The same value as XP001's `LooserRatio` (Spec 028 §8), for the same reason: below it is tuning more often than weakening. Spec 065 tunes both. Problem 1's 8× fires, and so do the usual agent raises (5 s → 10 s, 250 ms → 1 s).
- The ratio is `n / o`, as Spec 003 §6.2's `tolerance`. From 0 (`WaitOne(0)` → `WaitOne(100)`) it has no ratio and any raise fires, as Spec 028 §8 does for a tolerance from 0.
- **Not compared** means silent. An old literal replaced by a constant from another file (`250` → `Settings.Timeout`) is `unresolved` on the new side, and pass 4 pairs it (same source): no "removed". That is Spec 014 §16's risk, accepted: a guess would be wrong more often.
- An elapsed upper bound raised less than 2× (`< 250` → `< 400`) is silent. XP001 fires on any looser bound, but this bound is XP002's (Spec 028 §8), and a time limit follows the time threshold (§15).

### 5.2 Unseen limits

A removed limit may have moved where facts can't see it: into a helper in another file, a deeper helper, setup or a fixture (Spec 014 §10, §16). When the group has a **new helper call** (Spec 028 §6.2: a `helperCalls` name that occurs more often on the new side, with Spec 028 §5's count-once rule across pieces), a **removed** item has confidence `medium`. Raised and unbounded items are always `high`: both limits are visible.

A removed **`unresolved`** limit is always `medium`: Spec 014 makes some things `unresolved` that may not be a time limit at all (a `WaitAsync(cancel)` whose token name it can't recognize, §7.3 there; MSTest's `Timeout(0)`, which falls back to the run settings). It informs, never gates.

`helperCalls` only lists calls that may assert (Spec 013 §12.3), so a limit moved into `RunWithTimeout(…)` in another file still reads as removed at `high`. §15 lists the risk; Spec 065 measures it.

## 6. Signals

Each fired pair or removed limit is one **signal** and one `timeoutChange` item (§9.2). Signals are ordered by **priority**:

1. `high` before `medium`;
2. removed, then unbounded, then raised;
3. a `declared` old limit before an `unresolved` one;
4. raised: no ratio (from 0) first, then the larger ratio;
5. old-side order (old versions in group order, then fact order).

The first signal is the **primary signal**: the message (§9.3), the primary location and the verdict (§7) are built from it.

## 7. Verdict (history)

Only when `context.Baselines` is not null. The **history version** is the old version that holds the old limit of the verdict's signal (§7.3), or of the primary signal when there is none; for a signal merged from several merge sources (§4), the first of them in group order. Everything here is `source: history` or `verdict` (Spec 004 §4.4), so it changes text only (§10).

### 7.1 Candidates

1. **Baselines**: `Baselines.ForDeclaration(DeclarationKeys.Of(v.Test))`, where `v` is the history version. History was recorded on the base branch under the old test's keys, so a renamed test without a fingerprint still finds it.
2. **Stats**: `BaselineStatistics.Group`, then `Combine` per group (Spec 025 §6.1: cases combined, durations from the slowest case).
3. **In the run**: a group is in the run when `context.Results` has an `EnvironmentRun` with its key and, in it, an `AssembledTest` with its target whose `IdentityKeys.DeclarationKey(Key)` is in `DeclarationKeys.Of` of a new version of the group. When at least one group is in the run, only those are kept.
4. **Floor**: groups whose `Durations` is null (below 5 passing samples) are dropped after step 3, so a PR that ran only where history is thin gets no verdict rather than one from an environment it didn't run in. The rest are the candidates. This settles Spec 025 §6.2: XP002 compares with the environments the PR ran in, and with all of them when it ran in none (`check` without results, `check --local` on a laptop key, Spec 039).

No candidate: no history evidence and no verdict. The finding reads as diff-only.

### 7.2 Factor

For a candidate in the run: `RunnerSlowdown.Compute(environment, context.Baselines, SlowdownExclusions.From(context.ChangedFiles, context.TestChanges))` (Spec 024 §9), once per environment, then `For(session)`, where `session` is the session of the last attempt of the first matching `AssembledTest` (by Spec 023's order). Null when the run has no factor for it: too few eligible tests, an earlier run attempt, an unknown diff (`ChangedFiles` null gives no exclusions and so no factor). A candidate not in the run has no factor.

### 7.3 Verdicts

`P` is a candidate's p99 (`Durations.P99Ms`), `f` its factor. "Production changed" means `context.ChangedFiles` is not null and holds a file with role `Production` (Spec 004 §7.3). `SlowRunnerFactor = 1.2`, a code constant.

With an old limit `L` (the primary signal's old limit is `declared`), the first row that applies:

| Verdict | When | Cited candidate |
|---|---|---|
| `limitTight` | The old limit is a whole-test limit, and some candidate has `P > L`. | The highest `P` among them. |
| `rerun` | Some candidate **explains** a timeout: `P ≤ L`, `f ≥ SlowRunnerFactor` and `P × f > L`; and production didn't change. | The highest `f` among those that explain. |
| `suiteSlowdown` | As `rerun`, but production changed. | The highest `f` among those that explain. |
| `limitHeld` | Every candidate has `P ≤ L`. | The highest `P`. |
| none | Otherwise. | The highest `P`. |

The verdict is built from the primary signal. When it has no `L` (an `unresolved` limit removed, always `medium` and so after every `high` signal), the first signal in priority order with a `declared` old limit is used instead; with none, there is no verdict and the highest `P` is cited. Ties go to the first candidate in `Group` order (environment key, then target).

- **`P ≤ L`**: the test's slowest normal run fit under the old limit. Durations are the whole test's, which is at least as long as any part a limit covers, so this holds for every source.
- **`P × f > L`**: this runner was slow enough to push a normal run past the old limit. That is Problem 1: 236 ms × 1.7 = 401 ms > 250 ms. A runner 1.7× slower under a test whose p99 is 50 ms explains nothing: `limitHeld`.
- **`SlowRunnerFactor`** keeps a factor of 1.05 from reading as a slow runner. Revisited with history from the first teams; Spec 065 can't tune it (batch has no history, Spec 065 §2).
- **`limitTight`** only for a whole-test limit. A `WaitAsync` limit covers part of the test, so a test p99 above it says nothing about the part.
- **`rerun` on a partial limit** rests on `P ≤ L`, which holds for every source: the old limit cleared every normal run, so raising it isn't needed. `P × f > L` only shows that a slow runner *could* have pushed the whole test past `L`; for a limit around one call it may not have. The advice ("don't change the test") stays sound; the explanation is a likely one, not a proof (§16).
- **`suiteSlowdown`, never `rerun`, when production changed** (Spec 024 §9.2): production code excludes no test from the factor, so a PR that slows shared code slows every test and looks like a slow runner. The wording says both are possible.
- A verdict never lowers anything (Q7). `limitTight` says the old limit was already tight; the finding stays at its level, and a suppression with a reason is the way to accept the raise (Spec 019).

### 7.4 Cited evidence

- `durationBaseline` (Spec 025 §8.3) for the cited candidate, quantile `p99`;
- `runnerSpeed` (§9.2) when the cited candidate has a factor;
- `timeoutVerdict` (§9.2) when there is a verdict.

**`historyConfidence`** is `HistoryConfidences.Weakest` of the p99 confidence (`Durations.Confidence(P99)`, Spec 025 §7) and, when cited, `runnerSpeed`'s `ForRuns(factor.Tests)`. This confirms Spec 025 §7's row: the factor is a median over its tests, so its sample is the test count, at least `medium` since the factor needs 30. Problem 1 (100 passing samples, a factor from 120 tests) gets `{ high, 100 }`, as Spec 007's golden has it.

## 8. Finding

- **Subject**: `TestSubject.From(group.Primary)`. **ID**: `FindingIds.ForTest("XP002", Primary.Subject, changes, null)`; no rule discriminator (one finding per test, Spec 004 §5).
- **Confidence**: `high` when any signal is `high`; else `medium` with ceiling `info`. Production code changing in the same diff never lowers it (Q17).
- **Locations**, in this order, without duplicates:
  1. primary: the primary signal's new limit span on head; for a removal, the head test span of the new version (the primary change's);
  2. the head test span when not already first;
  3. the old limit's span on base, for every signal.
  Built as Spec 028 §9.1 does (`FindingLocation.From`, `headPath` for a base location in a renamed file).
- **Evidence order**: `timeoutChange` items in signal order (§6); then `unseenLimit`, `classUnderTestChanged`; then `durationBaseline`, `runnerSpeed`, `timeoutVerdict`.

A shared limit (a `const` field, an NUnit class `[Timeout]`) raised once gives every test that uses it a finding. That is correct: each test got more time (Spec 014 §5.2). Findings stay per test, so suppressions stay per test (Spec 004 §5); reporters may group equal changes (Specs 034–036).

## 9. Evidence and messages

### 9.1 Numbers

- **Durations**: Spec 025 §8.4 below 10 000 ms ("250 ms", "2000 ms", "4.2 ms"); from 10 000 ms, seconds rounded half away from zero to 0.1, a trailing `.0` dropped ("30 s", "12.5 s"). One unit per text: XP002's message and each `timeoutChange`, `runnerSpeed` and `timeoutVerdict` text use seconds for all their durations when any of them is 10 000 ms or more **and** every one is at least 1 000 ms, the p99 included; otherwise the ms form for all ("5 s → 10 s", not "5000 ms → 10 s"; "10000 ms → 30000 ms; p99 40 ms", not "p99 0 s"). `durationBaseline` keeps Spec 025's text, which is shared with other rules. `data` keeps milliseconds.
- **Ratios**: three significant digits, as Spec 028 §9.2 ("8×", "2.5×", "120×").
- **Factor**: one decimal, a trailing `.0` dropped ("1.7×", "2×"); `data` rounded to 0.01. Comparisons use the unrounded factor.
- Invariant culture throughout.

### 9.2 Evidence kinds

| Kind | Source | When | `data` keys |
|---|---|---|---|
| `timeoutChange` | `diff` | each signal | `change` (`raised`, `unbounded`, `removed`), `source` (old), `newSource`? (only when it differs from `source`), `oldMs`?, `newMs`?, `ratio`?, `subject`?, `oldText`, `newText`?, `oldLine`, `newLine`? |
| `unseenLimit` | `diff` | a removal is `medium` because of a new helper call (§5.2) | `helperNames` (the new helper call names, ordinal, distinct) |
| `classUnderTestChanged` | `diff` | as Spec 028 §9.2 | `type`, `paths` |
| `durationBaseline` | `history` | §7.4 | Spec 025 §8.3 |
| `runnerSpeed` | `history` | §7.4 | `factor`, `tests`, `environmentKey`, `target`? |
| `timeoutVerdict` | `verdict` | §7.3 gives a verdict | `verdict`, `oldMs`, `p99Ms`, `environmentKey`, `target`?, `factor`?, `productionChanged` |

- `?` keys are left out when there is no value: `newMs`, `newText`, `newLine` for a removal; `newMs` for `unbounded`; `newSource` for a removal and when the source didn't change; `oldMs` for an `unresolved` removal; `ratio` from 0 and for `unbounded` and `removed`; `subject` when the old limit has none; `factor` for `limitHeld`, `limitTight` and no factor.
- Durations in `data` are rounded as Spec 025 §2 (0.01 ms); `ratio` keeps full precision.
- Texts and source quotes go through `FindingText` (Spec 004 §4.3): source text with `Quote`, the branch and type with `Name`.

Item texts:

| Item | Text |
|---|---|
| `timeoutChange` raised | "Timeout raised from 250 ms to 2000 ms (8×)." / from 0: "Timeout raised from 0 ms to 100 ms." When the source changed: "… (`new CancellationTokenSource(…)` → `Timeout = 2000`)." |
| `timeoutChange` unbounded | "Timeout of 250 ms made unbounded: `Timeout = Timeout.Infinite`." |
| `timeoutChange` removed | "Timeout of 250 ms removed: `new CancellationTokenSource(…)`." / unresolved: "Timeout removed: `WaitAsync(Settings.ImportTimeout)`." |
| `unseenLimit` | "The test now calls `AssertCompletesWithin`, which may set the limit." (first name; ` and 2 more` when more) |
| `runnerSpeed` | "This run's runner was 1.7× slower than usual (median of 120 tests)." / "… 0.9× as slow as usual …" below 1 |
| `timeoutVerdict` `rerun` | "The old limit cleared p99 on `main`, and this runner was 1.7× slower: re-run, don't change the test." |
| `timeoutVerdict` `suiteSlowdown` | "The old limit cleared p99 on `main`, but the suite ran 1.7× slower and production code changed: slow runner or shared code changed." |
| `timeoutVerdict` `limitHeld` | "p99 236 ms on `main` is within the old 250 ms limit." |
| `timeoutVerdict` `limitTight` | "p99 300 ms on `main` is above the old 250 ms limit: it was already tight." |

### 9.3 Message

One sentence (Spec 004 §4.3), the test not named (Spec 028 §9.3):

```
<change>[ (and N more)][; <baseline>][<verdict>][ (low confidence)].[ <type> also changed.]
```

| Part | Text |
|---|---|
| change (raised) | ``Timeout raised 8× (250 ms → 2000 ms)``; from 0: ``Timeout raised from 0 ms to 100 ms`` |
| change (unbounded) | ``Timeout of 250 ms made unbounded`` |
| change (removed) | ``Timeout of 250 ms removed``; unresolved: ``Timeout `WaitAsync(Settings.ImportTimeout)` removed`` |
| `(and N more)` | `N` other signals |
| baseline | ``p99 236 ms over the last 100 of 412 runs``: Spec 025 §8.3's phrase without "on `main`" or the case suffix, the p99 in §9.1's format |
| verdict `rerun` | ``; runner 1.7× slower: re-run, don't change the test`` |
| verdict `suiteSlowdown` | ``; suite-wide slowdown (1.7×): slow runner or shared code changed`` |
| verdict `limitHeld` | ``, within the old limit`` |
| verdict `limitTight` | ``, above the old limit`` |
| `(low confidence)` | when `historyConfidence.level` is `low` (Spec 025 §7: under 50 passing samples for a p99) |
| `<type> also changed.` | when `classUnderTestChanged` is there |

`FindingText.Sentence` cuts it at 200, so the class suffix goes first when space runs out.

Problem 1 reads: ``Timeout raised 8× (250 ms → 2000 ms); p99 236 ms over the last 100 of 412 runs; runner 1.7× slower: re-run, don't change the test.`` Without history: ``Timeout raised 8× (250 ms → 2000 ms).``

Pre-spec §11.9's "fall back to diff-only wording below threshold" is Spec 025's floor: under 5 passing samples there is no candidate (§7.1) and the message is the diff part only.

## 10. History invariance

Spec 004 §8 holds by construction: findings, subjects, locations, confidence and ceiling come from the facts only (§4–§6, §8). `durationBaseline` and `runnerSpeed` are `history`, `timeoutVerdict` is `verdict`, and only the message's tail and `historyConfidence` depend on them. `AssertHistoryInvariant` runs over every fixture and unit case, with and without `Results`.

Spec 018 §3.4's retry covers a hostile baseline: if XP002 throws with history, it runs again without. Spec 025 §9 already makes every stat finite, so this is a backstop.

## 11. What XP002 doesn't report

- A tighter limit, an added limit, an `infinite` limit removed.
- Values it can't fold: `unresolved` on either side (§5.1).
- Elapsed lower bounds and other bounds of the same assertion: XP001 (Spec 028 §8). A removed elapsed assertion is both XP001's "assertion removed" and XP002's "timeout removed": two rules, two true statements.
- Limits outside the test and its same-file helpers (setup, fixtures, other files, `runsettings`, `xunit.runner.json`): not in the facts (Spec 014 §3). Test config files are XP010's (Spec 086).
- Timeouts on the code under test (`client.Timeout = …`, Spec 014 §3).
- Deleted, disabled or added tests: XP003 (Spec 030), or nothing to compare. A skipped test's limits are compared (§4); the skip itself is XP003's.
- Runtime `timeoutBudget` (§3).

## 12. Fixtures

### 12.1 Spec 003 fixtures

Through `RuleSamples.PairByName` until Spec 017 ships, then `TestChangeMatcher` (as Spec 028 §11.1):

| Fixture | Expected |
|---|---|
| `problem1-timeout` | One finding on `OrderService_ProcessesBatch_Under250ms`: `timeoutChange` raised 250 → 2000, ratio 8, source `cancellationToken`; message ``Timeout raised 8× (250 ms → 2000 ms).`` |
| every other `samples/facts` fixture | None. `catalog`'s timeouts are on an added test. |

### 12.2 Problem 1 with history

Built in code (`Xping.Core.Tests/Rules/TimeoutLoosened`), with Spec 025's `BaselineFixtures` and a `TestRun` assembled from sessions built in code, as Spec 024 §10's slowdown cases:

- the `problem1-timeout` facts;
- a baseline for the test's key in environment `E`: 412 lifetime runs, a window of 100 `pass` samples whose R-7 p99 is 236 ms (p50 181, p95 224);
- a run in `E` with the test and 120 other tests outside the diff, each with a baseline of at least 10 passing samples and a median of at least 5 ms, every one 1.7× its median;
- `changedFiles`: the test file only.

Expected: the message of §9.3, `durationBaseline` with Spec 025's text "p99 236 ms over the last 100 of 412 runs on `main`.", `runnerSpeed` factor 1.7 over 120 tests (the changed test is excluded, Spec 024 §9.2), `timeoutVerdict` `rerun`, `historyConfidence` `{ high, 100 }`. That is the breakdown's acceptance criterion and Spec 007's `problem1-timeout.json` golden.

Variants of it: a production file in `changedFiles` → `suiteSlowdown`; no run → `limitHeld`, no `runnerSpeed`; p99 300 ms → no verdict (a `cancellationToken` limit); the same with `[Fact(Timeout = 250)]` → `limitTight`; 20 passing samples → `(low confidence)`; 4 → diff-only.

### 12.3 Unit cases

Built in code with Spec 028's facts builder (tests, timeouts with source, value, subject, span, text; helper calls). No Roslyn.

### 12.4 Batch fixtures (phase 3)

Spec 027 §12's `samples/batch/` gets `xp002-problem1` and `xp002-timeouts` (one repo from Spec 014's `samples/timeouts/` pairs), so a change that moves an XP002 finding shows up as a golden diff through the real analyzer and matcher.

## 13. Tests

- Groups: `AnUnchangedTestIsNotCompared` / `ADisabledVersionSkipsTheGroup` / `ASkippedTestIsStillCompared` / `ASplitThatRepeatsTheLimitInEachPieceIsSilent` / `ASplitPieceThatRaisesTheLimitFiresWhileAnotherKeepsIt` / `ALimitKeptInOnePieceIsNotRemoved` / `AMergeThatKeepsOneOfTwoEqualLimitsIsSilent` / `TheSameRaiseInTwoPiecesIsOneSignal`
- Pairing: `ElapsedLimitsPairBySubjectFirst` / `AnUnchangedLimitPairsWithItself` (two sources, one removed: one removal, no raise) / `ALimitMovedToAnotherSourceIsCompared` / `AnUnrelatedUnresolvedLimitDoesNotHideARemoval` / `AnUnresolvedLimitOfTheSameSourceDoesNotHideARaise` / `ElapsedBoundsOnDifferentTimersNeverPair` / `ARenamedStopwatchIsCompared` / `HelperCallSitesPairByValue` / `ALimitKeptByOnePieceIsNotPairedInAnother` / `AMergedSignalReportsItsHighestPriorityPart` / `LongAndShortDurationsShareOneUnit` / `TwoEqualLimitsInOneTestAreTwoSignals` / `AMergeRemovingTwoEqualLimitsIsOneSignal` / `AnOldInfiniteLimitDoesNotTakeANewLimit` / `AnAddedLimitIsSilent` / `PairingDoesNotDependOnInputOrder`
- Values: `ARaiseOfTwiceFires` (2× fires, 1.9× doesn't) / `ARaiseFromZeroFires` / `ATighterLimitIsSilent` / `DeclaredToInfiniteIsUnbounded` / `InfiniteToDeclaredIsSilent` / `UnresolvedIsNeverCompared` (either side) / `ALiteralMovedToAnotherFilesConstantIsSilent` / `ARemovedDeclaredLimitFires` / `ARemovedUnresolvedLimitIsMediumWithoutAValue` / `ARemovedInfiniteLimitIsSilent` / `AnElapsedBoundRaisedUnderTwiceIsSilent`
- Unseen: `ARemovalNextToANewHelperCallIsMediumWithCeilingInfo` / `ARaiseNextToANewHelperCallIsHigh` / `ARepeatedHelperCallInASplitIsNotNew`
- Finding: `OneFindingPerTestWithOneItemPerSignal` / `SignalsFollowThePriority` / `ThePrimaryLocationIsTheNewLimit` / `ARemovalPointsAtTheTestAndTheOldLimit` / `TheClassUnderTestIsContextOnly` / `SourceTextIsQuoted` / `LongDurationsReadInSeconds`
- Verdict: `TheProblem1VerdictIsRerun` (§12.2) / `TheCitedCandidateExplainsTheVerdict` (one candidate explains, another has a higher `f` but doesn't: the first is cited) / `AnUnresolvedRemovalDoesNotTakeTheVerdict` / `ProductionChangesGiveSuiteSlowdown` / `ASlowRunnerThatCantExplainATimeoutIsLimitHeld` (p99 50 ms, 1.7×) / `AFactorUnderTheThresholdIsNotASlowRunner` / `APartialLimitBelowP99HasNoVerdict` / `AWholeTestLimitBelowP99IsLimitTight` / `CandidatesInTheRunWin` / `ThinHistoryInTheRunGivesNoVerdict` / `WithoutARunTheHighestP99IsCited` / `AnUnknownDiffGivesNoFactor` / `ARenamedTestFindsItsOldHistory` / `CasesCombineToTheSlowestCase` / `AnUnresolvedRemovalCitesTheBaselineWithoutAVerdict` / `BelowTheFloorTheMessageIsDiffOnly` / `LowConfidenceIsWorded` / `HistoryConfidenceIsTheWeakestCited`
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic` and `AssertHistoryInvariant` over every §12 fixture and unit case.
- `Xping.Core.Tests`: `RuleCatalogTests.TheCatalogMatchesTheBreakdownTable`'s XP002 row gains `changedFiles`; `Xping.Cli.Tests`: `TheRuleListMatchesTheCatalog` covers the new entry.

## 14. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules/RuleCatalog.cs` | XP002 also declares `ChangedFiles`, optional (§3). |
| `Xping.Core/Rules/TimeoutLoosened/` | New: `TimeoutLoosenedRule` (`IRule`, descriptor from `RuleCatalog`), `RaisedRatio`, `SlowRunnerFactor`; internal `TimeoutPairing` (§4, §5), `TimeoutVerdicts` (§7), `TimeoutText` (§9). |
| `Xping.Core/Statistics/Baselines/` | `BaselineText`'s duration phrase is reachable from the rule (internal, same assembly) for §9.3's baseline part. |
| `Xping.Core/Facts/TimeoutFact.cs` | `Subject`, if Spec 014 or 028 hasn't added it yet (Spec 014 §14). |
| `tests/Xping.Core.Tests/Rules/RuleCatalogTests.cs` | XP002's row: `baselines, results, changedFiles`. |
| `Xping.Cli/Rules/CheckRules.cs` | Adds `TimeoutLoosenedRule` (Spec 018 §4). |
| `tests/Xping.Core.Tests/Rules/TimeoutLoosened/` | §13. |
| `samples/batch/`, `samples/README.md` | §12.4 (phase 3). |
| `docs/reference/` | Nothing here: rule pages are generated by Spec 046 from the catalog and the rule's guide (`Xping.Core/Rules/Guides`), written from this spec. A PR that changes the rule's behaviour updates its guide and regenerates. `docs/reference/baselines.md` (Spec 025) names `runnerSpeed`'s confidence. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

## 15. Decisions

| Question | Decision |
|---|---|
| Ratio to fire (breakdown) | `RaisedRatio = 2`, as XP001's `LooserRatio`; any raise from 0; unbounded and removed always (§5.1). Spec 065 tunes it. |
| Pairing (breakdown) | Elapsed by subject, then unchanged by source and text, then by source (known values first), then any source between known values (§5). |
| Removed limit | Fires for `declared` and `unresolved`, not `infinite`. `medium`, ceiling `info`, next to a new helper call, and always for `unresolved` (§5.2). |
| Splits and merges | Paired per version pair, so one piece can't hide another's raise (§4). |
| Which environment XP002 cites (Spec 025 §6.2) | The candidates the PR's run has, else all; one candidate cited, the one the verdict came from (§7.1, §7.3). Not one item per environment: one verdict per finding (Spec 004 §4.4), and the verdict's own candidate is what explains it. |
| `runnerSpeed` confidence (Spec 025 §7, confirmed) | `ForRuns(Tests)`: `medium` from 30 tests, `high` from 100 (§7.4). |
| Slow runner | `f ≥ 1.2` and `P × f > L`: slow enough to push a normal run past the old limit (§7.3). |
| Shared code changed | `suiteSlowdown`, never `rerun` (Spec 024 §9.2). |
| Shared constant raised | One finding per test; reporters group (§8). |
| Low confidence | `(low confidence)` in the message when `historyConfidence` is `low`; diff-only below the floor (§9.3). |
| Runtime `timeoutBudget` | Not read in v1 (§3). |

## 16. Risks

- **Legitimate raises** (breakdown): a code path that really got slower. `limitTight` and the class-under-test suffix say so; the finding stays, and a suppression with a reason accepts it (Spec 019).
- **Limits moved out of sight** read as removed (Spec 014 §16). A new assert-named helper call lowers the item to `medium`; any other helper doesn't. Spec 065 measures how often a "removed" limit was moved.
- **Values moved to another file** are `unresolved` and silent. An agent can hide a raise by moving a literal into a shared settings class.
- **Raises under 2×** are silent, including elapsed upper bounds XP001 would have flagged.
- **p99 near the window's maximum**: one slow outlier in 100 runs moves it (Spec 025 §13). It can turn `rerun` into `limitTight`, never add or remove a finding.
- **Durations include setup** the limit may not cover: `P ≤ L` still holds (§7.3), but a test whose setup dominates makes `limitTight` rarer than it should be. Only whole-test limits get it.
- **Coarse runner groups** (Spec 024 §14) give a factor near 1: `limitHeld` instead of `rerun`.
- **A partial limit's `rerun`** (§7.3): a slow runner may not have reached a limit around one short call. The advice holds because `P ≤ L`; the slow-runner reason may be wrong.
- **Many findings for one raise**: a shared `const` raises every test's limit (§8).

## 17. Conflicts found while writing this spec

- **Spec 024 §9.3** said XP002 needs no new rule input, but the factor needs `ChangedFiles`, which XP002 didn't declare. XP002 now declares it, optional (§3). Spec 004 §3.3 and Spec 024 §9.3 updated.
- **Spec 025 §6.2** recommended one `durationBaseline` per environment the run has. One verdict per finding (Spec 004 §4.4) cites one candidate, so XP002 cites one (§7.1). Spec 025 §6.2 and §7 updated.
- **Spec 014 §5.2** said Spec 029 groups the findings of a shared constant. They stay one per test, for suppressions; grouping is display (§8). Spec 014 updated.
- **Spec 004 §4.4's XP002 example** showed `timeoutChange` without `change`, `source` or lines. It now matches §9.2; Spec 007's golden row lists `timeoutVerdict` too.
- **Breakdown dependencies** listed 003, 004, 014, 017, 025, 006. XP002 also needs 002 (`IdentityKeys`), 013 (`helperCalls`), 018 (rule list, class-under-test flag), 023 (`TestRun`), 024 (`RunnerSlowdown`), 027 (batch fixtures, phase 3) and 028 (`ChangeGroups`). Updated.

## 18. Implementation phases

Built on `feat/spec-029-xp002-timeout-loosened` off `main`, one branch per phase (`phase/spec-029-xp002-timeout-loosened/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). The breakdown ships detection before the verdict; the phases follow.

| Phase | Branch suffix | Covers | Tests from §13 | Depends on |
|---|---|---|---|---|
| 1. Detection | `1-detection` | §3–§6, §8, §9 without history, §11; the catalog and `CheckRules` lines; §12.1, §12.3. | Groups, pairing, values, unseen, finding; the harness. | — (Spec 028 phase 1 [`ChangeGroups`, facts builder]; Spec 017 phase 1; Spec 018 phases 1–2) |
| 2. Verdict | `2-verdict` | §7, §9's history parts, §10; §12.2. | Verdict; the harness with history. | 1 (Spec 024 phase 2; Spec 025 phases 1–2; Spec 023 phase 1) |
| 3. Batch fixtures | `3-batch` | §12.4. | The batch goldens. | 1 (Spec 027 phase 1; Specs 012, 014, 017 phase 2 built) |

Phase 1 needs no analyzer and no history: it runs on hand-written facts. Phase 2 carries the Problem 1 acceptance case.
