---
spec: "032"
status: done
depends_on: ["001", "002", "004", "017", "018", "019", "020", "021", "023", "024", "025"]
---

# Spec 032: Rule XP005 — Failure Triage (Flaky vs Real)

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-032-rule-xp005--failure-triage-flaky-vs-real) (pre-spec §4 Problem 3; Q3, Q7, Q16, Q20, Q21, Q30). This file says exactly what to build.
> Contract: the rule class `FailureTriageRule` in `Xping.Core/Rules/FailureTriage`, its verdicts, reasons, evidence kinds and messages (§8, §10). Project: `Xping.Core`, plus one line in `Xping.Cli`. Internal: no public schema. Evidence kinds reach Spec 007's check result, where readers ignore kinds they don't know.
> No new diagnostic, exit code, config key or package. Nothing from `Xping.Core/Triage` is used (§16).

## 1. Summary

XP005 gives each failing test in the run a verdict:

- **`rerun`**: flaky. It passed when run again on this commit, or it is flaky on the default branch.
- **`investigate`**: likely real. It failed every re-run, or it never fails on the default branch.
- **`orderDependent`**: it passed only when re-run alone, so it may depend on other tests.
- **`mainBroken`**: it is already failing on the default branch.
- **`insufficientEvidence`**: no re-run and no history. XP005 says so and never guesses.

Evidence comes from re-runs on the same commit first (`xping capture`, CI re-run attempts, framework retries, SDK retries), then from history (Spec 025), then from how the test relates to the diff. Every verdict names its source (§8).

Pre-spec §4 Problem 3 is the bar:

> one test fails 6.1% on main and is unrelated to the diff (re-run); another has 0 failures in 377 runs and covers a changed file (investigate).

Rules of thumb:

- **XP005 never gates** (Q20). It is locked at `info`. Failing tests alone give exit 0; the test step is their gate. A pass on re-run never turns a build green (Q30).
- **The finding comes from the results; history only changes the verdict** (Q7, Spec 004 §8). Every failing test gets a finding, whatever history says.
- **Two tests are never read as one test's attempts** (Spec 023). A test that can't be told apart from another in the run gets `insufficientEvidence`, never a re-run or history verdict.
- **Signature fields only**. Text never quotes a failure message or stack trace (Spec 007 §2).

## 2. Conventions

As Spec 004 §2. Also:

| Term | Meaning |
|---|---|
| Group | In one `EnvironmentRun`, the `AssembledTest`s with one `(Key, Target)`. Usually one test. More than one means two assemblies share the key (Spec 023 §5.2). |
| Run attempt R | The newest `RunAttempt` among the group's attempts (absent counts lowest, as Spec 023 §5.6 orders it). Attempts of other run attempts are earlier CI attempts on this commit (Spec 082). |
| Step attempt | An attempt in R with `origin` `initial` or `frameworkRetry`: one the test step itself ran. `xpingRerun` attempts are `capture`'s and never decide the step's result (Q30). |
| Failed, passed | Spec 023's outcome classes: `failed` and `timeout` fail; `passed` passes. Attempts in class `none` are ignored everywhere here. |
| Failure attempt | The first step attempt that failed, in Spec 023's attempt order. Its execution is the finding's subject; its signature is compared with re-runs and history. |
| Branch | `Baselines.Branch` (Spec 004 §7.4), written with `FindingText.Name`. Examples use `main`. |
| Same failure | Two signatures with equal `version`, `dialect` and `hash` (Spec 025 §5.4). Within one test on this commit, two failures without a signature are the same failure when their outcomes are equal: Spec 001 §4 step 5's "nothing recorded" mode per outcome, so a test that always fails without detail isn't read as failing a new way each time. History matching (§6.3) needs a signature. |

## 3. Descriptor and inputs

The catalog row is Spec 004 §3.3's, unchanged: `XP005`, slug `failure-triage`, title "Failing test triage", category `triage`, default `info`, **locked**, inputs `results` (required) · `baselines`, `testChanges`, `changedFiles` (optional).

- **`results`**: the assembled `TestRun` (Spec 023). Without it the engine skips XP005 with XPD029 (Spec 018 §3.3): "No test results: skipped XP005."
- **`baselines`**: history (§6). Null: verdicts from re-runs only.
- **`testChanges`** and **`changedFiles`**: the change link (§7). Read only when both are there. Otherwise the link is unknown and no message says "not linked".

Locked means config can't set the level (Spec 005 §6.1, Spec 019 §4.1). Inline `xping:ignore` comments never reach XP005 (Spec 019 §6.1, XPD032). A `test` entry in `.xping.yml` suppresses it (Spec 019 §6.3).

## 4. Failing tests

XP005 reads `context.Results.Environments` in order and, in each, the groups in `Tests` order (first test of each group).

### 4.1 Which groups fail

- A test **fails** when its last step attempt failed. Here and below, an attempt with `SharedKey` (demoted cases, Spec 023 §5.5) counts as `Indistinct`. A test with any `Indistinct` attempt in R fails when any of its step attempts in R failed: its outcomes belong to different tests, so "last" means nothing.
- A group fails when at least one of its tests fails. A test with no step attempt in R doesn't fail.

So a test that a framework retry rescued in R passed, and gets no finding: the step saw it pass. A test that failed and then passed under `capture` still fails: `capture` never changes the step's result (Q30). A test that failed in an earlier CI attempt and passed in R gets no finding.

The **failing test** of a group is its first failing test in `Tests` order. Its **failure attempt** is its first failing step attempt in R.

### 4.2 Ambiguous groups

A group is **indistinct** when its failing test has an `Indistinct` attempt in R, or when more than one of its tests fails. It gets one finding (Spec 004 §4.1: indistinct executions fold into one) with verdict `insufficientEvidence`, reason `indistinct`, no re-run evidence and no history: its attempts may belong to different tests. It gets one `testFailed` item per failing test (§10.1).

Any other group of two or more tests (two assemblies with one key, exactly one failing, the failing one without `Indistinct` attempts in R) is **shared**, whatever the other tests' attempts are. Each assembly's test has its own attempts (Spec 023 §5.2), so §5 reads the failing test's attempts as usual. Only history is skipped (§6): two assemblies with one key share it (Spec 006 §5.2 writes the first).

## 5. Re-runs on this commit

Only for a group that isn't indistinct. The **re-runs** are every attempt of the failing test except the failure attempt, in Spec 023's order, minus attempts in class `none` and attempts with `Indistinct` set in any run attempt: Spec 023 §5.5 marks a collision per run attempt, and a collided earlier attempt must not read as a pass on re-run. Each re-run has one **source**:

| Source | Attempts | Runs the test |
|---|---|---|
| `capture` | `origin: xpingRerun`, in any run attempt (Spec 080) | alone, with only the failed tests |
| `ciRerun` | in a run attempt other than R, `origin` `initial` or `frameworkRetry` (Spec 082) | in order, with the rest of the job |
| `jobRerun` | in R, `origin: initial` (the job ran the tests again: two test steps, MTP's retry extension, Spec 023 §5.5) | in order |
| `frameworkRetry` | in R, `origin: frameworkRetry`, from any producer whose name doesn't start with `xping-sdk-` (importers, `capture`'s first run, `xping-session`) | in order |
| `sdkRetry` | in R, `origin: frameworkRetry`, from a producer whose name starts with `xping-sdk-` (Spec 001 §3.1: `xping-sdk-dotnet`) | in order |

The table's order is the **strength order** (the breakdown's: capture, CI re-runs, framework retries, SDK attempts; a second run in the same job sits with the CI re-runs, as both rerun the whole step). Within one source, a re-run before the failure attempt counts like one after it: an earlier pass in the same job is still a pass on this commit.

Per source: `attempts`, `passed`, `failed`, and `sameFailure` (failed re-runs with the same failure as the failure attempt, §2: unsigned failures of the same outcome count). From these:

- **Passed in order**: some `ciRerun`, `jobRerun`, `frameworkRetry` or `sdkRetry` re-run passed; or `capture` re-runs both passed and failed. A test that fails when run alone isn't explained by test order, so a mixed `capture` result is plain flakiness.
- **Passed alone**: `capture` re-runs passed, none failed, and nothing passed in order.
- **Failed every re-run**: at least one re-run, and none passed.
- **Not captured**: the test has no `capture` re-run, but its environment has some (`capture` ran and passed it over, for example at its cap, Spec 080).

The decisive source of each is the first in strength order that has the event (a pass in order, a pass alone, a re-run). For a mixed `capture` result it is `capture`.

## 6. History

Only when `context.Baselines` is not null and the group is neither indistinct nor shared (§4.2). Everything here is `source: history` or `verdict` (Spec 004 §4.4), so it changes text and the verdict only (§11).

### 6.1 Which baseline

XP005 cites one baseline, never combined (Spec 025 §6.2): the failing execution's own key, without case combining.

1. **Own**: `Baselines.Find(Key, environment.Key, Target)`. When its stats have a lifetime confidence (Spec 025 §7: at least 5 runs), it is cited, with `ownEnvironment: true`. The own environment wins even when another one fails more: it is the one the test just ran in, and Q4 keeps environments apart. A thin own history (5–29 runs) is marked `(low confidence)`; §17 lists the trade-off.
2. **Another environment**: otherwise, the candidates are `Baselines.ForDeclaration([IdentityKeys.DeclarationKey(Key)])` with `TestKey` equal to `Key` (ordinal) and `Target` equal to the test's target, or any target when the test has none. The own baseline is among them when it exists. Spec 030 §7.2's rule picks one, with groups read as baselines:
   - **Clean**: every candidate, with a confidence or not, has 0 first-attempt failures. Cite the one with a confidence and the most `Runs`; none has a confidence: nothing is cited.
   - **Failing**: some candidate with a confidence has first-attempt failures. Cite the one, among those with a confidence, with the most first-attempt failures, then the highest first-attempt rate.
   - **Unclear**: only candidates below the floor have failures. Nothing is cited. When some candidate has a confidence (and is clean), the message says the environments disagree; otherwise it says there is too little history (§10.3).
   - Ties go to environment key, then target (absent first), ordinal.
   The cited one has `ownEnvironment: false`, and the message says so (§10.3).
3. Nothing cited: no history evidence. The verdict reads as if there were no history.

Why step 2: a laptop's key never equals a CI key (Spec 024 §4.3), so `check --local` would never find history, and Problem 3's local verdict (Spec 007's `problem3-triage.json`) would be impossible. A new matrix leg has the same gap. Citing the most failing environment, as XP003 does, never hides flakiness that one environment shows. This settles Spec 039's open point for XP005: a local run is compared with whichever CI environment the rule above picks.

### 6.2 Measures

`S = BaselineStatistics.Of(b)` for the cited baseline `b` (Spec 025 §4). Each measure is yes or no; more than one can hold, and §8's row order decides.

| Measure | When |
|---|---|
| **Main broken** | `S.Recent.Confidence` is not null and `S.TrailingFinalFailures` ≥ 2 (Spec 025 §5.2: the newest window samples are final failures). |
| **Flaky on main** | `S.Lifetime.Confidence` is not null, the lifetime first-attempt rate is at least `FlakyRateFloor` (1 %), and the window has at least one `flaky` sample (`S.Recent.FlakyRuns` ≥ 1). |
| **Never fails on main** | `S.Lifetime.Confidence` is not null and `S.Lifetime.FirstAttemptFailures` is 0. |
| **Fails on main** | `S.Lifetime.Confidence` is not null and none of the above: rare failures, failures that never recovered, or flakiness that stopped. |

- The rate is the lifetime first-attempt rate (Q16), as Problem 3 cites it ("6.1 %"). Flaky runs and final failures both count.
- "Recovered" means `flaky` runs (failed, then passed). Final failures alone are not flakiness. Two or more of them at the end of the window are a broken main. Older ones are "fails on main".
- The window condition keeps a test that stopped flaking out of "flaky". A test with 6.1 % lifetime and no `flaky` run in its last 100 is "fails on main", and the `failureHistory` streak clause shows why ("none in the last 300").
- `FlakyRateFloor` is a code constant (Spec 005 §6.7), revisited with history from the first teams (Spec 065 can't tune it: batch has no history, Spec 065 §2). Below it, a failure on this PR is more likely real than the rare flake.

### 6.3 Same failure on main

When the failure attempt has a signature: `M = BaselineStatistics.MatchSignature(b, signature)` (Spec 025 §5.4). It is **comparable** when `S.Recent.Confidence` is not null and `M.FailuresWithSignature` ≥ 1.

- **Seen on main**: comparable and `M.Matches` ≥ 1.
- **New on main**: comparable and `M.Matches` is 0.

Its confidence is `ForRuns(window length)` (Spec 025 §7).

## 7. Change link

Only when `context.TestChanges` and `context.ChangedFiles` are both not null. Otherwise `linked` is unknown.

The **matching changes** are those in `TestChanges` with a `New` version whose `DeclarationKeys.Of(New.Test)` holds `IdentityKeys.DeclarationKey(Key)`. `TestChanges` lists every test in the change set's analyzed test files (Spec 004 §7.1), so a matching change means the test's file is in the diff.

The link is the first that holds:

| Link | When |
|---|---|
| `testChanged` | A matching change's `Kind` is not `unchanged`. |
| `classUnderTestChanged` | A matching change has `ClassUnderTest.Changed` `true` (Spec 018 §5). |
| `testFileChanged` | A matching change exists; or none does and the failing execution's `identity.source.file` is the `File.Path` of a `ChangedFile`. |
| `namesChangedFile` | No matching change exists, and the test class's name (below) equals the file name, without its last extension, of at least one `ChangedFile` with role `Production`. |

- For each link, among the matching changes that give it, the one whose `New` comes first by `New.Path`, then the test's `name`, then `New.Ordinal` (ordinal) is used, so the result never depends on list order (Spec 004 §6.1).
- **Test class name**: the class part is `IdentityKeys.RunName(fullyQualifiedName, concreteClass)` up to its last `.` outside any `<…>` or `[…]` group (Spec 002 §4 keeps closed generic arguments in the run name). Generic argument groups (`<…>`, `[…]`, and a `` `n `` arity) are removed; the class name is then the part after the last `.` and the last `+` (nested classes, Spec 002 §4), or the whole part when there is neither. `Ns.FeeCalculatorTests+WhenNegative.Adds` gives `WhenNegative`, then the outer class `FeeCalculatorTests` is tried too: each `+` segment, innermost first, and the first that matches wins. `Ns.FeeCalculatorTests<System.Int32>.Adds` gives `FeeCalculatorTests`. One trailing `Tests`, `Test`, `Specs` or `Spec` is removed, ordinal and case-sensitive. Nothing left, or no `.` in the run name, gives no match. `Billing.Tests.FeeCalculatorTests.Adds_Surcharge` gives `FeeCalculator`, which matches `src/Billing/FeeCalculator.cs`.
- `namesChangedFile` is for tests outside the diff. Spec 018's class-under-test flag exists only for tests in changed files, and Problem 3's "covers a changed file" is usually about a test file the PR didn't touch. A test in the diff already has Spec 018's answer, so the name match doesn't overrule a `false` there.
- `linked` is `true` with a link, else `false`. A `null` `ClassUnderTest.Changed` is no link (Spec 018 §5.4).

The link is a hint, not coverage. It decides only one row of the verdict (§8, row 8) and adds words elsewhere.

## 8. Verdict

The first row that holds:

| # | When | `verdict` | `reason` | `source` |
|---|---|---|---|---|
| 1 | Indistinct group (§4.2) | `insufficientEvidence` | `indistinct` | `none` |
| 2 | Passed in order, and never fails on main with lifetime confidence `medium` or `high` | `investigate` | `newlyFlaky` | the decisive in-order source |
| 3 | Passed in order | `rerun` | `passedOnRerun` | the decisive in-order source |
| 4 | Passed alone, and flaky on main | `rerun` | `passedAloneFlakyOnMain` | `capture` |
| 5 | Passed alone | `orderDependent` | `passedAlone` | `capture` |
| 6 | Main broken | `mainBroken` | `mainBroken` | `history` |
| 7 | Failed every re-run | `investigate` | `failedEveryRerun` | the decisive re-run source |
| 8 | Flaky on main, `linked` is `true`, and not seen on main | `investigate` | `flakyButLinked` | `history` |
| 9 | Flaky on main | `rerun` | `flakyOnMain` | `history` |
| 10 | Never fails on main | `investigate` | `neverFailsOnMain` | `history` |
| 11 | Fails on main | `investigate` | `failsOnMain` | `history` |
| 12 | Otherwise | `insufficientEvidence` | `noEvidence` | `none` |

`verdict` values are Spec 004 §9's. `source` is `capture`, `ciRerun`, `jobRerun`, `frameworkRetry`, `sdkRetry`, `history` or `none`. A shared group (§4.2) has no history, so rows 2, 4, 6 and 8–11 never hold for it.

Why this order:

- **This commit before history.** A pass on this commit is a direct observation. History says what usually happens.
- **Row 2.** A test that never fails on main and flakes on this commit is more likely made flaky by this change than unlucky. It needs at least 30 runs (Spec 025 §7) to override a pass.
- **Rows 4 and 5.** A pass alone can be a flake or an order dependency (Spec 080). History that shows the test flaky decides for the flake. Without it, XP005 says what it saw: it passed alone. A pass in order (row 3) rules out an order dependency, so it wins.
- **Row 6 before 7.** A test that fails every time on this commit and on main is main's breakage, not this change's.
- **Row 8.** Flaky on main is a reason to re-run only when nothing ties the failure to the change. When the change touches the test and the failure isn't one main has seen (new, or nothing to compare), XP005 asks for a look.
- **Row 12.** No re-run and no history: no guess (breakdown). A link alone isn't evidence of a regression.

## 9. Finding

- **Subject**: `TestSubject.From(failure attempt's execution)`: the execution key, with case and concrete class (Spec 004 §4.1).
- **ID**: `FindingIds.ForExecution("XP005", Key, discriminator)`, where the discriminator is the environment key, plus `\n` and the target when the group has one (Spec 004 §5). One finding per group: per execution key, environment and target.
- **Location**: `FindingLocation.FromSession(identity.source)` of the failure attempt. When that is null and a matching change exists (§7), `FindingLocation.From(New)` of the first one in §7's order. Else none: a JUnit test with no source file has no location (Spec 004 §4.2).
- **Confidence**: `high`. No ceiling (Spec 004 §4.5: a locked rule's findings are `high`; how sure the verdict is goes in `historyConfidence`).
- **`historyConfidence`**: the weakest of the cited history items (Spec 025 §7, `HistoryConfidences.Weakest`): `failureHistory` `ForRuns(Lifetime.Runs)`, `recentFailures` and `signatureHistory` `ForRuns(window length)`. Absent when none is cited.
- **Evidence order**: `testFailed` (one per failing test for an indistinct group, in `Tests` order); `rerunAttempts` (one per source with re-runs, strength order); `changeLink`; `failureHistory`; `recentFailures`; `signatureHistory`; `triageVerdict`.

A test that fails on linux and on windows gets two findings (Spec 004 §4.1). Reporters may group them in the "Failing tests" section (Spec 035).

## 10. Evidence and messages

Numbers as Spec 025 §8.4. Type names through `FindingText.Name`, paths through `FindingText.Name`, the branch through `FindingText.Name`.

### 10.1 Evidence kinds

| Kind | Source | When | `data` keys |
|---|---|---|---|
| `testFailed` | `results` | always | `outcome` (`failed`, `timeout`), `exceptionType`?, `site`?, `signature`?, `signatureQuality`?, `runAttempt`?, `attempt`, `assembly`? |
| `rerunAttempts` | `attempts` | per source with re-runs (§5) | `source`, `alone`, `attempts`, `passed`, `failed`, `sameFailure`, `runAttempts`? |
| `changeLink` | `diff` | `linked` is `true` | `link`, `change`?, `type`?, `paths` |
| `failureHistory` | `history` | a baseline is cited (§6.1) | Spec 025 §8.1, plus `environmentKey`, `target`?, `ownEnvironment` |
| `recentFailures` | `history` | verdict `mainBroken` | Spec 025 §8.2, plus `environmentKey`, `target`?, `ownEnvironment` |
| `signatureHistory` | `history` | comparable (§6.3) | `matches`, `failuresWithSignature`, `failures`, `window`, `environmentKey`, `target`?, `ownEnvironment` |
| `triageVerdict` | `verdict` | always | `verdict`, `reason`, `source`, `linked`? |

- `testFailed` reads `failure.signature.exceptionType` and `site`, falling back to `failure.exceptionType` and `failure.site`; `signature` is the hash, `signatureQuality` its `quality`. Never `message` or `stackTrace` (Spec 007 §2). `attempt` is the assembled `Number`; `runAttempt` is R; `assembly` only for a group of more than one test.
- `rerunAttempts.runAttempts`: for `ciRerun` only, the distinct run attempts it read, ascending. An absent run attempt (a session without `run`, Spec 023 §5.6) has no number and is left out; the key is absent when none is left. `alone` is `true` for `capture` only.
- `changeLink`: `change` is the change's `Kind` for `testChanged`; `type` is `ClassUnderTest.Type` for `classUnderTestChanged`; `paths` are `ClassUnderTest.Paths`, the test's file path, or the matching production paths (ordinal), by link.
- `linked` is absent when unknown (§7).
- `?` keys are left out when there is no value.

### 10.2 Item texts

| Item | Text |
|---|---|
| `testFailed` | "Failed with `System.InvalidOperationException` in setup." / without type: "Failed in setup." / "Failed." / "Timed out." / "Timed out in setup." (a timeout names its site, never a type). Sites: `testBody` adds nothing; `testSetup` "in setup"; `testTeardown` "in teardown"; `fixtureSetup` "in fixture setup"; `fixtureTeardown` "in fixture teardown"; `assemblySetup` "in assembly setup"; `assemblyTeardown` "in assembly teardown". |
| `rerunAttempts` | Lead by source: `capture` "Re-run alone by `xping capture` 2 times"; `ciRerun` "Run 2 times in 1 other CI run attempt of this commit" (times count attempts, the second number the length of `runAttempts`; without `runAttempts`, "Run 2 times in another CI run attempt of this commit"); `jobRerun` "Run 2 more times in this job"; `frameworkRetry` "Retried 2 times by the test framework"; `sdkRetry` "Run 2 more times in this job (SDK)". An attempt count of one reads "once" ("Run once in 1 other CI run attempt of this commit"). Then ": 2 passed.", ": 2 failed, the same way.", ": 1 passed, 1 failed." "the same way" only when every failed re-run is the same failure. |
| `changeLink` | `testChanged`: "This change adds the test." (`modifies`, `renames`, `moves`, `splits`, `merges`). `classUnderTestChanged`: "`FeeCalculator` changed in this diff." `testFileChanged`: "The test's file changed in this diff." `namesChangedFile`: "`src/Billing/FeeCalculator.cs` changed in this diff; it matches the test class's name." (` and 2 more` when more) |
| `failureHistory`, `recentFailures` | Spec 025 §8.1, §8.2. |
| `signatureHistory` | Seen: "4 of the 6 failures in the last 100 runs on `main` failed the same way." New: "None of the 6 failures in the last 100 runs on `main` failed this way." The count is `failuresWithSignature`. |
| `triageVerdict` | "Verdict: re-run, from `xping capture`." Verdict words: `rerun` "re-run", `investigate` "investigate", `orderDependent` "order-dependent", `mainBroken` "broken on `main`", `insufficientEvidence` "not enough evidence". Source words: `capture` "from `xping capture`", `ciRerun` "from another CI run attempt", `jobRerun` "from another run in this job", `frameworkRetry` "from framework retries", `sdkRetry` "from SDK retries", `history` "from history on `main`", `none`: nothing. |

### 10.3 Message

One sentence (Spec 004 §4.3), the test not named (as Spec 030 §9.3). `<history>` is Spec 025 §8.1's first clause without its final period ("23 of 376 runs on `main` failed first time (6.1 %)"). `<rate>` is the lifetime first-attempt rate. `<retry>` by decisive source: `capture` "a re-run by `xping capture`", `ciRerun` "another CI run attempt", `jobRerun` "another run in this job", `frameworkRetry` "a framework retry", `sdkRetry` "a retry". `<runs>` is the lifetime `Runs`; `<n>` is the trailing final failures (`mainBroken`) or 1 plus the re-runs (`failedEveryRerun`).

| Reason | Message |
|---|---|
| `indistinct` | ``Not enough evidence: this run has results under this name that can't be told apart.`` (two tests, two legs on one key, demoted cases, or a rerun Spec 023 §5.5 couldn't prove) |
| `newlyFlaky` | ``Failed, but passed on <retry>; it never failed in <runs> runs on `main`: this change may have made it flaky.`` |
| `passedOnRerun` | ``Failed, but passed on <retry>: flaky, re-run.`` ("but", not "then": the pass may have come first) |
| `passedAloneFlakyOnMain` | ``Passed when re-run alone and flaky on `main` (<rate>): re-run.`` |
| `passedAlone` | ``Passed when re-run alone: flaky, or depends on test order or shared state.`` |
| `mainBroken` | ``Already failing on `main`: its last <n> runs there failed[, the same way].`` (the same way: every trailing `fail` sample's signature is the same failure as the failure attempt) |
| `failedEveryRerun` | ``Failed all <n> runs on this commit[, the same way]: investigate.`` (two runs: "both runs"; the same way: every re-run is the same failure as the failure attempt) |
| `flakyButLinked` | ``Flaky on `main` (<rate>), but this change touches it[ and the failure is new]: investigate.`` (new: new on main) |
| `flakyOnMain` | ``Flaky on `main` (<rate>)[, same failure as there][, not linked to this change]: re-run.`` (`linked` `false`) |
| `neverFailsOnMain` | ``Never failed in <runs> runs on `main`[, and this change touches it]: investigate.`` |
| `failsOnMain` | ``<history>, none passed on retry: investigate.`` when lifetime `FlakyRuns` is 0; else ``<history>, too rare or too long ago to call flaky: investigate.`` |
| `noEvidence` | ``Not enough evidence: <rerun part>, and <history part>[; run the tests through `xping capture`].`` `<rerun part>`: "no re-run on this commit", or "`xping capture` didn't re-run it" when not captured (§5). `<history part>`, first that holds: "no history" when `Baselines` is null; "no history for this name" for a shared group (§4.2); "history on `main` disagrees across environments" in §6.1's Unclear case with a clean candidate that has a confidence; "too little history on `main`" when some candidate existed; else "no history on `main`". The advice is added only when not captured is false. Examples: ``Not enough evidence: no re-run on this commit, and no history on `main`; run the tests through `xping capture`.`` / ``Not enough evidence: `xping capture` didn't re-run it, and no history on `main`.`` |

When a history item is cited and the message uses it (rows 2, 4, 6, 8–11), a suffix goes before the final period: ` (low confidence)` when `historyConfidence.level` is `low`, ` (history from another environment)` when `ownEnvironment` is `false`, both as ` (low confidence; history from another environment)`. "This change touches it" means `linked` is `true`.

`FindingText.Sentence` cuts at 200. With a normal branch name nothing is cut; a branch name near 80 code units can lose the suffix (Spec 004 §4.3), which `data` still holds.

Examples:

- Problem 3, flaky: ``Flaky on `main` (6.1 %), not linked to this change: re-run.``
- Problem 3, real: ``Never failed in 377 runs on `main`, and this change touches it: investigate.``
- The same locally (Spec 039), history from CI: ``Flaky on `main` (6.1 %), not linked to this change: re-run (history from another environment).``
- Capture: ``Failed all 3 runs on this commit, the same way: investigate.`` / ``Passed when re-run alone: flaky, or depends on test order or shared state.``
- Nothing: ``Not enough evidence: no re-run on this commit, and no history on `main`; run the tests through `xping capture`.``

## 11. History invariance

Spec 004 §8 holds by construction. Which groups fail, the subject, ID, location and confidence come from the results (§4, §9). `testFailed`, `rerunAttempts` and `changeLink` come from the results and the diff. History changes only `failureHistory`, `recentFailures`, `signatureHistory`, `triageVerdict`, the message and `historyConfidence`. That is allowed: XP005 is locked at `info` (Spec 004 §8), so a verdict can't gate. `AssertHistoryInvariant` runs over every fixture and unit case.

If XP005 throws with history, Spec 018 §3.4 runs it again without.

## 12. What XP005 doesn't report

- A test that passed in R: rescued by a framework retry, or failed only in an earlier CI attempt (§4.1).
- A test with no step attempt in R, and attempts in class `none` (skipped, not executed).
- A test missing from the results: "not run" (Q25).
- Why a test failed: no message or stack trace (§10.1).
- A common cause: 200 tests failing because a database is down get 200 findings. Reporters cap the section (Spec 035). Clustering by signature across tests is not v1 (§17).
- A quarantine or any pass that changes the exit code (Q30).

## 13. Fixtures

### 13.1 Result fixtures (`samples/triage/`)

One folder per case: session JSON (Spec 001 v1) for `capture` attempts, TRX and JUnit reports where the case is about an importer. They pass the real import and assembly (Spec 023) in two steps, since `Xping.Core.Tests` can't reference the importers: `Xping.Evidence.Tests` (`TriageSamplesTests`) reads each report through `ResultReader` and checks it gives the `<report>.session.json` stored beside it (`RegenerateTriageSessions` rewrites them); `Xping.Core.Tests` reads every `*.session.json` of a case, assembles them with `RunAssembler` and triages. `two-assemblies` has one subfolder per case (`one-fails`, `both-fail`).

| Fixture | Content | Expected without history |
|---|---|---|
| `capture-passed` | An `initial` session where `CheckoutTests.Applies_Voucher` fails, and one `xpingRerun` session where it passes | `orderDependent`, `passedAlone`, source `capture` |
| `capture-failed` | `initial` fails, two `xpingRerun` sessions fail, all three with the same signature | `investigate`, `failedEveryRerun`, ``Failed all 3 runs on this commit, the same way: investigate.`` |
| `capture-mixed` | `initial` fails; `xpingRerun` sessions fail, then pass | `rerun`, `passedOnRerun`, source `capture` |
| `capture-skipped` | Two tests fail; only the first has an `xpingRerun` session (`capture`'s cap) | the second: `noEvidence`, the "didn't re-run it" message |
| `framework-retry` | A JUnit Surefire report: one test fails, a `rerunFailure` child fails, `flakyFailure` children on another test that passed | the first: `failedEveryRerun`, source `frameworkRetry`; the second: no finding |
| `two-assemblies` | Two TRX files for two projects, one FQN; first one fails, then both fail | one failing: shared, no history, `noEvidence`; both failing: `insufficientEvidence`, `indistinct` |
| `ci-attempts` | `run.runAttempt` 1 and 2 of one job, same commit: the test fails in both | `investigate`, `failedEveryRerun`, source `ciRerun` |

### 13.2 Problem 3 (built in code)

In `Xping.Core.Tests/Rules/FailureTriage`, with Spec 025's `BaselineFixtures` and a `TestRun` assembled from sessions built in code, `mode: local` as Spec 007's golden:

- Environment `macos-arm64`; `Billing.Tests.TaxRoundingTests.Rounds_HalfEven` and `Billing.Tests.FeeCalculatorTests.Adds_Surcharge` fail without a signature, no re-runs. The second has no source file.
- `ChangedFiles`: `src/Billing/FeeCalculator.cs` (`Production`). `TestChanges`: empty (no test file changed).
- Baselines only under a CI key `E`: the first test 376 runs, 23 `flaky`, 0 final failures, 6 `flaky` samples in a window of 100; the second 377 runs, 0 failures.

Expected: ``Flaky on `main` (6.1 %), not linked to this change: re-run (history from another environment).`` with `historyConfidence` `{ high, 376 }`, and ``Never failed in 377 runs on `main`, and this change touches it: investigate (history from another environment).`` with `changeLink` `namesChangedFile`, no location and `{ high, 377 }`. No signature, so no `signatureHistory`. Outcome `pass`, exit 0 (Spec 007 `problem3-triage.json`, Spec 019 `FailingTestsAloneDoNotBlock`).

Variants:

- Own environment: the same baselines under the run's key → no suffix.
- 94 `pass` and 6 `flaky` runs (window = lifetime = 100) → `rerun`, `flakyOnMain`, never "never failed" (breakdown, Spec 025's fixture).
- The flaky test linked (`testChanged`), the failure's signature new on main → `investigate`, `flakyButLinked`, "and the failure is new"; the same signature as 4 window failures → `rerun`, "same failure as there".
- The last 3 window samples `fail` → `mainBroken`, with `recentFailures`.
- 23 of 376, no `flaky` sample in the window → `failsOnMain`, "too rare or too long ago".
- 1 final failure in 2 000 runs → `failsOnMain`, "none passed on retry".
- 20 runs → `(low confidence)`; 4 runs → `noEvidence`, "too little history".
- `capture-passed` with flaky history → `rerun`, `passedAloneFlakyOnMain`; with 0 failures in 377 runs → `orderDependent` still.
- A framework retry pass before a later failing step attempt, 0 failures in 377 runs → `investigate`, `newlyFlaky`; 0 in 20 runs → `rerun`, `passedOnRerun`.
- Two environments with candidates (Spec 030 §7.2): one clean, one failing → the failing one is cited; only below-floor failures → nothing cited.

### 13.3 Unit cases

Built in code: sessions with every origin, producer, run attempt and outcome; `Indistinct` attempts; targets present and absent; `TestChange`s with every kind and `ClassUnderTest`; production paths that do and don't match a test class name.

## 14. Tests

- Failing: `ALastStepAttemptFailureFails` / `AFrameworkRescueIsNoFinding` / `ACapturePassStillFails` / `AnEarlierCiFailureThatPassedInRIsNoFinding` / `NoneOutcomesAreIgnored` / `TimeoutsFail` / `OneFindingPerEnvironmentAndTarget`
- Ambiguous: `IndistinctAttemptsGiveIndistinct` / `DemotedCasesSharingOneKeyAreIndistinct` / `TwoFailingAssembliesWithOneKeyAreIndistinct` / `OneFailingAssemblyKeepsItsReRunsButNoHistory` / `ARescuedAssemblyBesideAPassingOneIsNoFinding` / `AnIndistinctGroupHasOneTestFailedPerFailingTest` / `AnIndistinctGroupCitesNoHistory`
- Re-runs: `AMixedCaptureResultIsFlaky` / `UnsignedFailuresOfOneOutcomeAreTheSame` / `CapturesFirstRunRetriesAreFrameworkRetries` / `ACollidedEarlierAttemptIsNoReRun` / `ASecondInitialInTheJobIsAJobRerun` / `SourcesFollowOriginRunAttemptAndProducer` / `SourcesAreInStrengthOrder` / `AnEarlierPassInTheJobCounts` / `HistoryMatchingNeedsASignature` / `NotCapturedNeedsCaptureElsewhere`
- History: `TheOwnEnvironmentWins` / `ALocalRunCitesACiEnvironment` / `AFailingEnvironmentIsNeverHiddenByACleanOne` / `BelowTheFloorFailuresCiteNothing` / `AMissingTargetMatchesAnyTarget` / `FlakyNeedsTheRateAndARecentRecovery` / `TrailingFinalFailuresAreMainBroken` / `OldFinalFailuresAreFailsOnMain` / `SignaturesCompareOnlyWhenComparable`
- Link: `AChangedTestIsLinked` / `AChangedClassIsLinked` / `AnUnchangedTestInAChangedFileIsLinked` / `ASourceFileInTheDiffIsLinked` / `ATestClassNameMatchesAProductionFile` (`FeeCalculatorTests`, `FeeCalculatorTest`, `FeeCalculatorSpec`, `FeeCalculatorTests+WhenNegative`, `FeeCalculatorTests<System.Int32>`; not `FeeCalculatorTestsHelper`, not `Tests`) / `TheNameMatchNeverOverrulesTheFlag` / `AnUnknownFlagIsNoLink` / `MissingInputsLeaveTheLinkUnknown` / `TheLinkDoesNotDependOnChangeOrder`
- Verdict: one test per row of §8, plus `ThisCommitBeatsHistory` / `APassInOrderBeatsAPassAlone` / `NewlyFlakyNeedsMediumConfidence` / `MainBrokenBeatsFailedEveryRerun` / `TheLinkMattersOnlyForFlakyOnMain` / `EveryVerdictNamesItsSource`
- Finding: `TheSubjectIsTheFailureAttempt` / `TheLocationFallsBackToTheTestChange` / `AJUnitTestWithoutAFileHasNoLocation` / `HistoryConfidenceIsTheWeakest` / `EvidenceIsInTheDocumentedOrder` / `MessagesMatchTheExamples` (every §10.3 example) / `ALongBranchNameCutsOnlyTheSuffix` / `NoTextQuotesAFailureMessage` (a session whose `message` and `stackTrace` hold a unique token: no evidence `text`, `data` value or message contains it) / `LocalAndCiFindingsDifferInId`
- Problem 3: §13.2 and its variants; `TheCaptureFixturesGiveTheirVerdicts` (§13.1).
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic` and `AssertHistoryInvariant` over every §13 fixture and unit case. `AssertDeterministic` is the breakdown's restored determinism test: sessions shuffled, assembled again, same findings.
- `Xping.Core.Tests`: `RuleCatalogTests` unchanged (XP005's row stays). `Xping.Cli.Tests`: `TheRuleListMatchesTheCatalog` covers the new entry.

## 15. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules/FailureTriage/` | New: `FailureTriageRule` (`IRule`, descriptor from `RuleCatalog`); internal `FailingGroups` (§4), `RerunEvidence` (§5), `TriageHistory` (§6, with `FlakyRateFloor`), `ChangeLinks` (§7), `TriageVerdicts` (§8), `FailureTriageText` (§10). |
| `Xping.Core/Statistics/Baselines/` | `BaselineText`'s failure phrase without its final period is reachable from the rule (internal, same assembly), as Spec 030 uses it. |
| `Xping.Cli/Rules/CheckRules.cs` | Adds `FailureTriageRule` (Spec 018 §4). |
| `samples/triage/`, `samples/README.md` | §13.1. |
| `tests/Xping.Core.Tests/Rules/FailureTriage/` | §14. |
| `docs/reference/` | Nothing here: rule pages are generated by Spec 046 from the catalog and the rule's guide (`Xping.Core/Rules/Guides`), written from this spec. A PR that changes the rule's behaviour updates its guide and regenerates. The guide lists the verdicts, reasons and `FlakyRateFloor` (a Spec 046 test checks it). |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

## 16. Decisions

| Question | Decision |
|---|---|
| Reuse `Xping.Core/Triage` (Spec 060) | No. XP005 is a pure function of Spec 023's `TestRun`, Spec 025's statistics and the diff. The old engine reads windows of local sessions, the pilot's product; none of its providers, indexes or windows fit those inputs. Spec 060 is left to delete it. |
| Which tests | Groups whose test step failed: the last step attempt failed (§4.1). `capture` passes never rescue (Q30). Framework rescues and earlier CI failures give no finding. |
| Evidence order | This commit before history; a pass before a failure; in order before alone (§8). |
| Passed alone | `orderDependent`, unless main shows the test flaky (§8, rows 4–5). Settles the breakdown's two lines (§18). |
| Flaky on main | Lifetime first-attempt rate ≥ 1 % and a `flaky` run in the window (§6.2). Lifetime for the rate (Problem 3's number), the window for recency. |
| Main broken | Two or more trailing final failures in the window (Spec 025 §5.2). Older final failures are "fails on main". |
| Which environment | Own when it has a confidence; else Spec 030 §7.2's pick over the same key and target in every environment, said in the message (§6.1). Never combined. |
| Signature confidence | `ForRuns(window length)`, as Spec 025 §7 already says. |
| Change link | Spec 018's flag for tests in changed files; a class-name match on changed production files for tests outside (§7). A hint: it decides one row only. |
| Ambiguous tests | Indistinct: one finding, `insufficientEvidence`, no history and no re-runs. Two assemblies with one failing: its own re-runs, no history (§4.2). Collided attempts are never re-runs (§5). |
| Message vs data | The verdict is the message; `triageVerdict` holds `verdict`, `reason` and `source` for agents (Spec 004 §9). |

## 17. Risks

- **Passed alone is ambiguous.** A random flake passes alone too. Without history XP005 says `orderDependent` and the message names both readings. History fixes it over time.
- **`namesChangedFile` is a guess.** `OrderTests` matches a changed `Order.cs` that the failing test may not exercise, and tests named after features match nothing. It moves only the flaky-on-main row and the wording. Coverage-based links are not planned (no coverage input).
- **`FlakyRateFloor` is a judgment call.** A 0.5 % flake that hits this PR reads `failsOnMain` ("too rare to call flaky"). Revisited with the first teams' history.
- **Another environment's history can mislead.** A Windows-only flake cited for a Linux failure. The message says the history is from another environment, and the pick favours the failing one.
- **Lifetime counts are old**, as Spec 030 §16. The window condition (§6.2) keeps stopped flakiness out of `rerun`.
- **Mass failures** give one finding per test (§12). Reporters cap.
- **Two test steps over one test.** A job that runs the tests twice, failing in the first step and passing in the second, gets no finding: §4.1 reads the last step attempt, and Spec 023 can't tell two steps from MTP's retry extension (both one `initial` session per attempt). The job is red with no verdict for that test. Accepted: XP005 is information only, and a pass afterwards is evidence of flakiness anyway.
- **The own environment wins** (§6.1). A new matrix leg with 5 clean runs gives `neverFailsOnMain` at low confidence, though another leg shows the test flaky. Chosen for Q4 (environments are different facts); the message's `(low confidence)` warns.
- **A signature version bump** makes history stop matching until new runs build up (Spec 001 §4). Comparisons become "not comparable", never "new".
- **The 30-run bar for `newlyFlaky`** may be low for a 1 % flake: 0 in 30 runs bounds the rate only below 10 %. The first teams' history can raise it to `high`; Spec 065 has no history.

## 18. Conflicts found while writing this spec

- **Passed alone vs flaky.** The breakdown said a pass when re-run alone is "order-dependent, not flaky", and also that a `capture` fail-then-pass is "flaky". `capture` always re-runs alone (Spec 001 §3.6), so both can't hold. §8 rows 4–5: `orderDependent` without history, `rerun` when main shows the test flaky. Breakdown acceptance and Spec 080's decision updated.
- **Spec 025 §6.2** said XP005 uses only the execution's own environment. A local run's key never equals a CI key (Spec 024 §4.3), so `check --local` and Spec 007's Problem 3 golden (`mode: local`) would have no history. §6.1 adds the fallback; Spec 025 §6.2 updated. Spec 024 §4.3 left the choice to Spec 039; it now points to each rule (Spec 029 §7.1, this §6.1), and Spec 039's breakdown scope does too.
- **Spec 060.** The breakdown made XP005 depend on the repurposed engine. XP005 needs nothing from it (§16); 060's scope now says so and defaults to deleting it, and the breakdown's determinism criterion is met by Spec 004's `AssertDeterministic` over XP005.
- **"Whether the test or its SUT is in the diff."** Spec 018's flag exists only for tests in changed files. §7 adds `namesChangedFile` for the rest.
- **"A test with final failures on main → main is broken"** (breakdown). Read as Spec 025 §5.2's trailing final failures. Older final failures give `failsOnMain` (§6.2).
- **Spec 004 §7.1** said rules use `ClassUnderTest` for wording only. XP005 lets it choose between `rerun` and `investigate` (row 8). That is still wording in effect: XP005 is locked at `info`, and the verdict never gates. Spec 004 §7.1 now says so. Agents should read `changeLink.link` to see how firm the link is.
- **Specs 001 §3.6 and 081 §14** said a pass alone always gives "order-dependent"; both now add "unless history shows it flaky". **Spec 025 §5.1** named `RecoveryRate` as Spec 032's measure; §6.2 uses `flaky` runs in the window instead, and Spec 025 now says so.
- **Spec 004 §4.1** folded only `indistinct` executions. Two assemblies sharing one key fold too (§4.2); updated. Spec 004 §4.3's example message now matches §10.3.
- **Spec 007's Problem 3 golden** gains the reasons, `changeLink` and `ownEnvironment: false`.
- **Breakdown dependencies** listed 004, 025, 060, 024, 080, optional 082 and 017. Now 001, 002, 004, 017, 018, 019, 020, 021 (fixtures), 023, 024, 025; 080 and 082 produce evidence but aren't needed to build it. **Complexity** L → M: no engine to adapt.

## 19. Implementation phases

Built on `feat/spec-032-xp005-failure-triage` off `main`, one branch per phase (`phase/spec-032-xp005-failure-triage/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Results and diff | `1-results` | §3–§5, §7, §8 rows 1, 3, 5, 7, 12, §9, §10 without history items; the `CheckRules` line; §13.1, §13.3. | Failing, ambiguous, re-runs, link, the verdict rows above, finding; the harness. | — (Spec 023 phases 1–2 [`TestRun`, `RunAssembler`, `ResultReader`]; Specs 020 and 021 [importers for §13.1]; Spec 018 phases 1–2) |
| 2. History | `2-history` | §6, §8 rows 2, 4, 6, 8–11, the history items and message parts, §11; §13.2. | History, the remaining verdict rows, Problem 3; the harness with history. | 1 (Spec 025 phases 1–2) |

Phase 1 needs no history and no analyzer: it runs on sessions and hand-built `TestChange`s. Phase 2 carries the Problem 3 acceptance case.
