---
spec: "028"
status: in-progress
depends_on: ["003", "004", "013", "014", "017", "018"]
---

# Spec 028: Rule XP001 — Assertion Removed or Weakened

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-028-rule-xp001--assertion-removed-or-weakened) (pre-spec §3, §4 Problem 2; Q9, Q17). This file says exactly what to build.
> Contract: the rule class `AssertionRemovedRule` in `Xping.Core/Rules/AssertionRemoved`, its evidence kinds and messages (§9), and the shared `ChangeGroups` helper in `Xping.Core/Rules` (§4). Project: `Xping.Core`, plus one line in `Xping.Cli`. Internal: no public schema. Evidence kinds reach Spec 007's check result, where readers ignore kinds they don't know.
> No new diagnostic, exit code, config key or package. The rule reads Spec 003 facts only, so Spec 009 (Roslyn spike) doesn't affect it.

## 1. Summary

XP001 is the headline rule: it flags a test that checks less than before. It compares the old and new version of each paired test (Spec 017) and reports:

- **assertions removed**: fewer assertions that can fail than before (§6);
- **level dropped**: an assertion on the same subject got weaker (Q9: `exact` → `bounded` → `shape`) (§7);
- **parameter loosened**: a tolerance, precision, call count or bound got looser on the same subject (§8);
- **assertion swallowed**: an assertion moved inside a `catch` that hides its failure (§5, §6.3).

All four come from one comparison of the two versions' assertion facts. One finding per test (Spec 004 §5), with one evidence item per signal.

Rules of thumb, as in Specs 003 and 017: **a comparison XP001 isn't sure of is not made**. An unrecognized assertion counts but is never compared by level. A subject that can't be matched falls back to counting. A new call to a helper XP001 can't see makes the count unknown. And **history never decides**: XP001 reads no history (§3).

## 2. Conventions

As Spec 004 §2. Also:

| Term | Meaning |
|---|---|
| Group | The old and new test versions XP001 compares as one: a pair, a split or a merge (§4). |
| Side | The old versions of a group (base) or its new versions (head). |
| Root | An assertion's `subject.root` (Spec 003 §3.3). Compared ordinal. |
| Aspect | An assertion's `subject.aspect`; absent reads as `value`. |
| Live assertion | An assertion that can fail the test: not `swallowed` and not `trivial` (§5). |
| Recognized | An assertion with a `level` (Spec 003 §3.3). |
| Strength | The order of levels: `trivial < shape < bounded < exact`. |

## 3. Descriptor and inputs

The catalog row stays as Spec 004 §3.3 has it: `XP001`, slug `assertion-removed`, title "Assertion removed or weakened", category `weakening`, default `warn`, not locked, inputs `testChanges` (required). No other input:

- **No history.** Pre-spec §3 says history "improves" XP001, but nothing in history tells whether an assertion was worth keeping. No baseline is read, so Spec 004 §8's history check passes trivially. A later spec can add `baselines` as an optional input (e.g. "this assertion caught 3 regressions"); not v1.
- **No changed files.** Whether a helper sits in the same diff isn't visible from facts: the analyzer reads one file pair, and a helper file's facts hold no assertions (Spec 003 §4, §12). §6.2 decides without it.
- **Class under test.** Read from `TestChange.ClassUnderTest` (Spec 018 §5) for wording only (Q17). It never changes whether a finding exists or its level.

## 4. Groups (`Xping.Core/Rules/ChangeGroups`)

```csharp
public sealed record ChangeGroup(
    TestChange Primary,                       // the change the finding goes on (Spec 017 §9)
    IReadOnlyList<TestVersion> Old,           // base versions, ordered by path, then span start
    IReadOnlyList<TestVersion> New);          // head versions, same order

public static class ChangeGroups
{
    // Pure. Every change with both Old and New is in exactly one group; added and deleted are in none.
    public static IReadOnlyList<ChangeGroup> Of(IReadOnlyList<TestChange> changes);
}
```

- A `split`: every change of kind `split` with the same `Old` is one group; `Primary` is the one with `IsPrimary`. `New` holds every piece.
- A `merged`: every change of kind `merged` with the same `New` is one group; `Old` holds every source. `Primary` is the first of its changes in `Old` order (they share one subject, Spec 004 §4.1).
- Any other change with both versions (`unchanged`, `modified`, `renamed`, `moved`): a group of one.
- "Same version" is record equality of `TestVersion`.
- Groups are returned ordered by the primary change's subject version (path, span start, span end), so a rule that walks them doesn't depend on input order (Spec 004 §6.1).

`ChangeGroups` is shared: Specs 029–031 compare groups the same way (Spec 017 §9). XP001 is the first user.

XP001 skips a group when:

- the primary change is `unchanged` (equal facts, Spec 017 §6.1);
- any version in it is `disabled`: only XP003 reads a disabled test (Spec 003 §3.8).

A skipped test (`skip` set) is compared as usual: XP003 reports the skip, XP001 what the test checks.

## 5. Assertions of one side

Each side's assertions are the `assertions` of its versions, concatenated in group order. Each assertion is one of:

| Class | When | Counts | Compared |
|---|---|---|---|
| Swallowed | `site.swallowed` | no | no; see §6.3 |
| Trivial | `level: trivial` | no | no |
| Live, recognized | otherwise, with a `level` | yes | by level and parameters |
| Live, unrecognized | otherwise, no `level` | yes | no |

- **Swallowed and trivial assertions don't count.** Neither can fail the test, so replacing `Assert.Equal(42, fee)` with `Assert.True(true)` or with the same assertion inside `try { … } catch { }` reads as a removal.
- `inLoop` changes nothing: the fact is counted once (Spec 003 §3.3). A helper's assertions count once per call site (`viaHelper`).
- An assertion without a subject counts and is matched by matcher only (§6.1).
- **Repeated checks across pieces count once.** On the side of a group that holds several tests (a split's new side, a merge's old side), live assertions that are equal across those tests (same matcher, root, aspect, expected value (`fingerprint` and `resolved`) and parameters) count once. A merge usually keeps one `Assert.NotNull(result)` of two, and a split usually repeats it in each piece; neither is a change in what is checked. Helper calls the same way: on that side, a name's count is its highest count in any one of the tests, not their sum (§6.2).

## 6. Assertions removed

### 6.1 Matching

The live assertions of the old side are matched one to one with the new side's, to name what was removed. Six passes, each in source order on both sides, each on what earlier passes left. Passes 0–4 need a root on both assertions; an absent root never equals another.

0. old **swallowed** assertions against new swallowed ones with the same root and matcher, so an assertion swallowed on both sides is left out of pass 2;
1. same root, aspect and matcher, against a new live assertion;
2. same root and matcher, against a new **swallowed** assertion pass 0 left: that pair is a **swallow** (§6.3). It runs before the looser live passes, so a new unrelated check on the same root can't hide it;
3. same root and aspect, live;
4. same root, live;
5. both without a root, same matcher, live (two unrecognized assertions without a root match).

Passes 1 and 3 each run in three rounds, each in source order: first only pairs that also have the same level, the same expectation (`AssertionPairs.SameExpectation`, Spec 085 §5.1) and equal parameters (every role and value), then only pairs with the same level, then the pass as stated. So `Contains("a", s); Contains("b", s)` → `Contains("b", s)` keeps `b` and names `a` removed, and `Assert.True(fee == 42); Assert.True(fee > 0)` → `Assert.True(fee > 0)` is one removal, not also a level drop (§7 reads only kept assertions), and `Assert.True(fee > 10); Assert.True(fee > 0)` → `Assert.True(fee > 0)` is one removal, not also a loosened bound. The rounds change which assertions pair, never how many, so the counts of §6.2 don't move. The matching lives in `Xping.Core/Rules/AssertionPairs` (Spec 085 §4), shared with XP009, which reads the pairs of passes 1 and 3 at the same level.

Old live assertions left after pass 5 (pass 0 pairs only swallowed ones) are **unmatched**. The live passes consume the same number from each side, so the count drop `d = oldCount − newCount` (live assertions) is `s + unmatched old − unmatched new`, where `s` is the number of swallows. `removed = d − s`.

### 6.2 When it fires

XP001 reports a removal when `removed > 0` (a swallow is reported as such, §6.3, not again as a removal) and the new side has **no new helper call**.

- A **new helper call** is a `helperCalls` name that occurs more often on the new side than on the old side (Spec 003 §3.3). The assertions may have moved into it, so the count is unknown, and XP001 doesn't report a removal. This answers the breakdown's question ("assertions moved to a new helper"): not a weakening, whether or not the helper is in the diff, because facts can't see into it. The `helper-moved` fixture is this case.
- A helper call that disappears is not counted: what it checked is unknown (§14).
- Whole-test removal is the case `newCount = 0`, `oldCount > 0`, no swallow. Same rule, own message (§9.3).

Evidence:

- one `assertionCount` item;
- when no new assertion is unmatched (`unmatched new = 0`), the unmatched old ones are exactly the removed ones: one `assertionRemoved` item each;
- otherwise the test was partly rewritten and which ones went is unclear: one `assertionUnmatched` item per unmatched old assertion.

### 6.3 Swallowed

A swallow from §6.1 pass 2 fires on its own, even when `d` is 0 because another assertion was added, and even with a new helper call: the old check is still visible and now can't fail. An assertion that was already swallowed on the old side is never reported.

## 7. Level dropped

Only **kept** old assertions take part: live recognized ones that §6.1 matched in a live pass (1, 3 or 4). An unmatched one is already a removal and a swallowed one a swallow; neither is reported twice. For each root `r` and aspect `a` with a kept old assertion:

1. **Old strength**: the highest level among kept old assertions on `(r, a)`.
2. **New strength**: the highest level among live recognized new assertions on `(r, a)`; when there is none, the highest on `r` with any aspect (`Assert.Equal(3, items.Count)` → `Assert.NotNull(items)` compares count `exact` with value `shape`).
3. **Not compared** when the new side has no live recognized assertion on `r`.
4. **Fires** when the new strength is lower than the old one. One `levelDropped` item per `(r, a)`, naming the strongest assertion of each side (first in source order on a tie).

So `Assert.Equal(42, fee); Assert.True(fee > 0)` → `Assert.True(fee > 0)` is one removal, not also a level drop: the `Equal` is unmatched, and the kept `True` didn't change.

Aspect picks which assertions on a root to compare; the root alone decides comparability (Spec 003 §3.3). Comparing per root only would miss `count exact → count shape` next to an unchanged `value bounded` on the same collection.

Expected values are never compared: `Equal(42.50m, fee)` → `Equal(40.00m, fee)` is XP009 (Q17, Spec 085). So is a flip like `Assert.True(x)` → `Assert.False(x)` (same level, other expected value, Spec 013 §9).

**Next to an unseen check** the strong check may live where XP001 can't compare it. An unseen check is a new helper call (§6.2), or a new live unrecognized assertion that §6.1 pass 5 left unmatched: it has no root (Spec 013 §4.5), so it can't be tied to `r`, and it may be the strong one (`Assert.Equal(expected, result)` → `Assert.NotNull(result); AssertMatches(result, expected)`, or `fee.Should().NotBeNull(); fee.Should().BeSomethingNew(42)`). A level drop in such a group has confidence `medium` (§9.1), which means ceiling `info`: shown, never gating. The same holds for a loosened parameter (§8).

## 8. Parameter loosened

For each root `r`, each parameter `role`, compare when all hold:

- exactly one **kept** old assertion on `r` (§7: matched in a live pass) has a parameter with that role, and exactly one live recognized new one does. A removed or swallowed old assertion is reported once, as such;
- the two have the same level (a level drop is §7's; a rise isn't a weakening);
- the elapsed-time rule below doesn't take it.

`NumericParameters.Compare(role, old, new)` (Spec 003 §6.2) gives the direction. It **fires** when the direction is `looser` and:

| Role | Fires when |
|---|---|
| `tolerance`, `precision`, `minCount`, `maxCount` | `ratio ≥ LooserRatio` (2), or the ratio is absent because its denominator is 0 (Spec 003 §6.2: old tolerance or `maxCount` 0, new `minCount` 0). A new `minCount` 0 is `trivial` (Spec 013 §7.2), so it never gets here; tolerance and `maxCount` from 0 do (`Times.AtMost(0)` → `AtMost(5)`) |
| `lowerBound`, `upperBound` | always (bounds have no ratio) |
| `exactCount` | never: `changed` is a changed expectation (XP009) |

- `LooserRatio` is a code constant, `AssertionRemovedRule.LooserRatio = 2`, not config (Spec 005 §6.7). Below it (tolerance 0.01 → 0.015) is noise more often than weakening. Spec 065 tunes it from labelled findings. `precision` drops by at least one decimal place give 10×, so they always fire.
- A role on one side only is not compared. A numeric argument that isn't a constant has no parameter (Spec 013 §10.1), so `InRange(x, 1, 10)` → `InRange(x, 1, max)` must not read as "upper bound removed". The cost: `x > 1 && x < 10` → `x > 1` on one fact is missed (§14).
- **Elapsed time is XP002's** (Spec 014 §8.4). An `upperBound` comparison is skipped when, on **each** side, the assertion holding it has the same `span` as an `elapsedAssertion` timeout of that side's version whose `subject` equals `r` and whose value is `declared` or `infinite`. When either side's timeout is `unresolved` or absent, XP002 can't compare it and XP001 keeps the bound. Other bounds in the same call stay XP001's. The assertion still counts for §6.

One `parameterLoosened` item per fired `(r, role)`.

## 9. Finding

### 9.1 Shape

- **Subject**: `TestSubject.From(group.Primary)`. **ID**: `FindingIds.ForTest("XP001", Primary.Subject, changes, null)`; no rule discriminator (one finding per test, Spec 004 §5).
- **Confidence**: `high` when a removal (§6.2) or a swallow fired, or a level drop or loosened parameter with no unseen check (§7); else `medium` with ceiling `info` (only level drops and loosened parameters next to an unseen check, §7). Never a ceiling otherwise. Production code changing in the same diff never lowers it (Q17, Spec 004 §4.5).
- **Locations**, in this order, without duplicates:
  1. primary: the head span of the new assertion named by the item the message is built from (§9.3), when it is a swallow, level drop or parameter item, so a PR comment lands on the line the message talks about; else the primary change's head test span;
  2. the head test span when not already first;
  3. each removed or unmatched old assertion's span, on base.
  Each on its version's `Path` and side, with `headPath` set as `FindingLocation.From` sets it for a base location in a renamed file (Spec 004 §4.2).
- **Evidence order**: `assertionCount`; then `assertionRemoved`, `assertionUnmatched`, `assertionSwallowed`, `levelDropped`, `parameterLoosened` items, each kind in old-side source order, then by role in Spec 003 §3.3's order, then aspect (`value`, `count`, `throws`, `calls`), so the two bounds of one `InRange` have a fixed order; then `unseenCheck` (§9.2) and `classUnderTestChanged`. All `source: diff`.

### 9.2 Evidence kinds

| Kind | When | `data` keys |
|---|---|---|
| `assertionCount` | §6.2 fires | `oldCount`, `newCount` (live), `newSwallowed`, `newTrivial` (counts on the new side, 0 written) |
| `assertionRemoved` | §6.2, all unmatched old are removed | `text`, `oldLine`, `matcher`?, `level`?, `root`?, `aspect`? |
| `assertionUnmatched` | §6.2, partly rewritten | as `assertionRemoved` |
| `assertionSwallowed` | §6.3 | `root`, `text`, `oldLine`, `newLine`, `matcher`? |
| `levelDropped` | §7 | `root`, `oldAspect`, `newAspect`, `oldLevel`, `newLevel`, `oldMatcher`?, `newMatcher`?, `oldText`, `newText`, `oldLine`, `newLine` |
| `parameterLoosened` | §8 | `root`, `role`, `oldValue`, `newValue`, `ratio`?, `matcher`?, `oldText`, `newText`, `oldLine`, `newLine` |
| `unseenCheck` | a `medium` item is reported | `helperNames` (the new helper call names, ordinal, distinct; left out when none), `unrecognized` (the number of new unmatched unrecognized assertions) |
| `classUnderTestChanged` | the finding exists and `Primary.ClassUnderTest.Changed` is `true` | `type`, `paths` |

- `?` keys are left out when the fact has no value. `text` values are the facts' `text` (Spec 003 §2: collapsed, cut at 200). Lines are the span's start line on that side. `ratio` is absent for bounds and for a zero denominator (Spec 003 §6.2), and rounded to three significant digits as in the text. `matcher` on `parameterLoosened` is the new assertion's. `matcher` keys let Spec 065 report precision per assertion-table row (Q9).
- Item `text` is built with `FindingText` (Spec 004 §4.3): roots, source text and helper names through `FindingText.Quote` (they are untrusted source), the type through `FindingText.Name`. Numbers in invariant culture, shortest round-trip form; a ratio rounded to three significant digits (`500×`, `2.5×`).
- `classUnderTestChanged` is context only, never the reason for a finding (§3). `Changed: false` or `null` adds nothing.

### 9.3 Messages

One sentence (Spec 004 §4.3), from the highest-priority signal, then ` (and N more)` when other signals fired. A signal is the removal (all its `assertionCount`, `assertionRemoved` and `assertionUnmatched` items together, summarized by one message), one swallow, one level drop or one loosened parameter; the context kinds are not signals. `N` counts the other signals, then ` <type> also changed.` when `classUnderTestChanged` is there. `FindingText.Sentence` cuts it. The test is not named: the subject carries it and reporters show it.

Priority: removal, swallow, level drop, parameter; `high` items before `medium` ones. Within a kind, the evidence order (§9.1).

| Case | Message |
|---|---|
| Whole test: `newCount = 0` and no swallow | ``All 4 assertions removed.`` (``The assertion `Assert.Equal(…)` removed.`` for one) |
| Removed, named | ``3 assertions removed: `Assert.Equal(8.93m, breakdown.Tax)` and 2 more.`` / ``Assertion removed: `…`.`` (the number is `removed`) |
| Unmatched | ``2 assertions removed while the test was rewritten.`` / ``1 assertion removed while the test was rewritten.`` (`removed`) |
| Swallowed | ``Assertion on `fee` is now inside a catch that swallows its failure.`` |
| Level dropped | ``Exact value → lower bound 0 on `fee`.`` (phrases below) |
| Tolerance, ratio | ``Tolerance on `x` 500× looser (0.001 → 0.5).`` |
| Tolerance or `maxCount` from 0 | ``Tolerance on `x` was exact, now 0.5.`` / ``Maximum call count on `gateway.Send` raised from 0 to 5.`` |
| Precision | ``Precision on `x` cut from 3 to 1 decimal places.`` |
| `minCount` / `maxCount` | ``Minimum call count on `gateway.Send` lowered from 5 to 2.`` (`AtLeast(n)` stays `bounded` only for n > 1, Spec 013 §6.7; to `AtLeastOnce` is a level drop) / ``Maximum call count on `gateway.Send` raised from 1 to 5.`` ("count" without "call" when the new assertion's aspect isn't `calls`) |
| `lowerBound` / `upperBound` | ``Lower bound on `fee` lowered from 100 to 0.`` / ``Upper bound on `x` raised from 10 to 1000.`` |

Level phrases, by level and that side's aspect:

| Level | `value` | `count` | `throws` | `calls` |
|---|---|---|---|---|
| `exact` | exact value | exact count | exact exception type | exact call count |
| `bounded` | lower bound 0 (only parameter `lowerBound` 0; facts don't say whether it is `>` or `>=`); range check (any other bound); approximate value (`tolerance` or `precision`); partial match (no parameter) | count range; not-empty check (only `lowerBound` 0) | partial exception check | call count range |
| `shape` | shape check | weak count check (not empty, `!=` and other negative checks look alike in facts) | any exception (with an `expected` type, `ThrowsAny<Exception>`); weak exception check (without one: `Throws.Exception`, and `DoesNotThrow`, which facts can't tell apart) | at-least-once check |

The first phrase is capitalized. A `shape` assertion covers negative checks too (Spec 013 §7.2), and facts don't mark them, so the `shape` phrases stay neutral. The four Q9 examples read: ``Exact value → lower bound 0 on `fee`.``, ``Exact count → weak count check on `items`.``, ``Exact exception type → any exception on `sut.Pay(invoice)`.``, ``Tolerance on `x` 500× looser (0.001 → 0.5).``

## 10. What XP001 doesn't report

- Expected values changed at the same level, a flipped condition, a changed exact count: XP009 (Spec 085).
- Deleted, disabled or skipped tests: XP003 (Spec 030). Added tests: nothing to compare.
- Moves and renames as such: the matcher pairs them (Spec 017); XP001 compares the pair like any other.
- Elapsed-time upper bounds owned by XP002 (§8).
- A mock replacing the class under test: XP004 (Spec 031). Problem 2's first test gets both XP001 (three assertions removed) and XP004.
- Assertions outside the test and its same-file helpers (setup, fixtures, other files): not in the facts (Spec 013 §3).

## 11. Fixtures

### 11.1 Spec 003 fixtures

Run through a pair-by-name stand-in for Spec 017 (`RuleSamples.PairByName`, as Spec 004 §10) until the matcher ships, then through `TestChangeMatcher`:

| Fixture | Expected |
|---|---|
| `problem2-hollowed` | One finding on `Calculate_StandardOrder_AppliesFeeAndTax`: `assertionCount` 4 → 1, three `assertionRemoved`, message ``3 assertions removed: `Assert.Equal(8.93m, breakdown.Tax)` and 2 more.`` None on the skipped test. |
| `q9-exact-to-positive` | ``Exact value → lower bound 0 on `fee`.`` |
| `q9-count-to-not-empty` | ``Exact count → weak count check on `items`.`` |
| `q9-throws-to-throwsany` | ``Exact exception type → any exception on `sut.Pay(invoice)`.`` The hand-written facts lack the type argument as `expected`; Spec 013 §14.2 adds it, and phase 1 makes that correction to the fixture itself (`InvalidOperationException`, `Exception`), since it runs before Spec 013 phase 5. |
| `q9-tolerance` | ``Tolerance on `x` 500× looser (0.001 → 0.5).`` |
| `bound-loosened` | Two findings: lower bound 100 → 0 on `fee`; lower and upper bound on `x` (one finding, two items, ``(and 1 more)``). |
| `jest-weakened` | `sums the item prices`: exact value → shape check on `total`; `lists every item`: exact count → not-empty check on `items` with the hand-written `bounded` and `lowerBound` 0, exact count → weak count check after Spec 074's correction to `shape`). The voucher test: none. |
| `helper-moved` | None (new helper call). |
| `equal-strength-rewrite`, `q17-expected-changed`, `expectation-unchanged`, `renamed-reformatted`, `disabled`, `suppressed` | None from XP001. (`suppressed` has no weakening; Spec 019 owns its suppressions.) |
| `problem1-timeout` | None: the limit is a `CancellationTokenSource`, not an assertion. |

### 11.2 Unit cases (`Xping.Core.Tests/Rules/AssertionRemoved`)

Built in code with a small facts builder (test, assertion with matcher, level, root, aspect, parameters, site; helper calls; timeouts), so each test reads as its case. No Roslyn.

### 11.3 Batch fixtures (phase 2)

Spec 027 §12's `samples/batch/` gets `xp001-problem2`, `xp001-q9` (the four Q9 examples as one repo), `xp001-helper-moved` and `xp001-equal-strength`, from the sources of the `samples/facts` folders, so a change that moves an XP001 finding shows up as a golden diff through the real analyzer and matcher.

## 12. Tests

- Groups: `APairIsAGroupOfOne` / `ASplitIsOneGroupOnItsPrimaryChange` / `AMergeIsOneGroupWhateverItsChangeOrder` / `AddedAndDeletedAreInNoGroup` / `GroupsDoNotDependOnInputOrder`
- Skips: `AnUnchangedTestIsNotCompared` / `ADisabledVersionSkipsTheGroup` / `ASkippedTestIsStillCompared`
- Count: `TheProblem2FixtureReportsThreeRemovedAssertions` / `AllAssertionsRemovedIsOneFinding` / `ARewrittenTestReportsUnmatchedNotRemoved` / `AMergeCountsASharedCheckOnce` / `ASplitThatRepeatsAHelperStillReportsARemoval` / `AnAlwaysSwallowedTwinIsNotANewSwallow` / `MatchingPrefersTheSameAspect` (the removed count check is named, not the kept value check) / `MatchingPrefersTheSameExpectation` (§6.1's rounds) / `RootlessAssertionsMatchByMatcherOnly` / `AnAddedAssertionOffsetsARemovedOne` (no count finding) / `ANewHelperCallHidesARemoval` (`helper-moved`) / `ARepeatedHelperCallCountsAsNew` / `ARemovedHelperCallIsNotCounted` / `AnUnrecognizedAssertionCountsButIsNotCompared` / `ATrivialReplacementIsARemoval` (`Assert.True(true)`, `Assert.Equal(x, x)`) / `ALoopedAssertionCountsOnce` / `AHelperAssertionCountsPerCallSite`
- Split and merge: `ATestSplitInTwoWithAllAssertionsKeptIsSilent` / `ASplitThatLostAnAssertionIsOneFinding` / `AMergeIsComparedAgainstAllItsSources`
- Swallow: `AnAssertionMovedIntoASwallowingCatchIsReported` (even with another assertion added) / `AnAlreadySwallowedAssertionIsNotReported` / `ASwallowIsReportedWithANewHelperCall` / `ASwallowIsFoundNextToANewUnrecognizedCheck` / `AWholeTestMessageNeverCountsASwallow`
- Levels: `TheFourQ9ExamplesFireWithTheirMessages` / `AnEqualStrengthRewriteIsSilent` / `AnExpectedValueChangeIsNotXP001` / `AFlippedConditionIsNotXP001` / `ALevelRiseIsSilent` / `AspectPicksTheComparedAssertions` (count `exact` → `shape` next to an unchanged `value bounded` on the same root fires) / `AnotherAspectIsTheFallback` (`Equal(3, items.Count)` → `NotNull(items)`) / `ADifferentRootIsNotCompared` (a renamed local: count only) / `ALevelDropNextToANewHelperCallIsMediumWithCeilingInfo` / `ANewUnrecognizedAssertionMakesALevelDropMedium` / `ARemovedStrongerAssertionIsNotAlsoALevelDrop` (`Equal(42, fee)` and `True(fee > 0)` → `True(fee > 0)`) / `ASwallowIsNotAlsoALevelDrop` / `ARemovedAspectIsNotAlsoALevelDrop` (`Equal(3, items.Count)` and `Equal(expected, items)` → `NotEmpty(items)`: one removal, one count drop)
- Parameters: `ToleranceFiresFromTwiceLooser` (2× fires, 1.5× doesn't) / `AZeroToleranceLoosenedHasNoRatio` / `AMaxCountFromZeroFires` / `APrecisionDropAlwaysFires` / `AnyLooserBoundFires` / `ARemovedAssertionsBoundIsNotAlsoLoosened` / `AChangedExactCountIsNotXP001` / `ARoleOnOneSideOnlyIsNotCompared` / `TwoAssertionsWithTheRoleAreNotCompared` / `ATighterParameterIsSilent` / `ALoosenedParameterNextToANewHelperCallIsMedium`
- Elapsed: `AnElapsedUpperBoundIsLeftToXP002` / `AnUnresolvedElapsedTimeoutKeepsTheBound` (either side) / `TheOtherBoundOfAnElapsedInRangeStaysXP001` / `ARemovedElapsedAssertionStillCounts`
- Finding: `OneFindingPerTestWithOneItemPerSignal` / `ThePrimaryLocationIsTheMessagesLine` / `TwoBoundsOfOneAssertionHaveAFixedOrder` / `ARemovalPointsAtTheTestAndTheOldLines` / `MessagesFollowThePriority` / `RemovedItemsAreOneSignalInTheSuffix` (Problem 2 has no `(and N more)`) / `TheClassUnderTestIsContextOnly` (`Changed: true` adds the item and suffix; `false`, `null` don't; level and existence equal either way) / `EvidenceCarriesTheMatcher` / `SourceTextIsQuoted` (a root with backticks and control characters)
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic` and `AssertHistoryInvariant` over every §11.1 fixture and every unit case.
- `Xping.Cli.Tests`: the existing `TheRuleListMatchesTheCatalog` covers the new entry.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules/ChangeGroups.cs` | New: `ChangeGroup`, `ChangeGroups.Of` (§4). |
| `Xping.Core/Rules/AssertionPairs.cs` | New: §6.1's matching with its rounds, internal, shared with XP009 (Spec 085 §4). Pairs carry both indices and unmatched lists are indices, so a rule can find each assertion's version. `SameExpectation` compares fingerprints until Spec 085 adds `expected.resolved` (`TODO(spec)`). |
| `Xping.Core/Rules/AssertionRemoved/` | New: `AssertionRemovedRule` (`IRule`, descriptor from `RuleCatalog`), `LooserRatio`; internal `AssertionSide` (§5), `LevelComparison` (§7), `ParameterLoosening` (§8; not `ParameterComparison`, which `Xping.Core.Facts` already has for `NumericParameters.Compare`), `AssertionRemovedText` (§9.3 phrases and messages). |
| `Xping.Cli/Rules/CheckRules.cs` | Adds `AssertionRemovedRule` (Spec 018 §4). |
| `tests/Xping.Core.Tests/Rules/AssertionRemoved/` | §12, with the facts builder. |
| `samples/facts/q9-throws-to-throwsany` | The type argument as `expected` on both sides (§11.1), as Spec 013 §14.2 has it. |
| `samples/batch/`, `samples/README.md` | §11.3 (phase 2). |
| `docs/reference/` | Nothing here: rule pages are generated by Spec 046 from the catalog and the rule's guide (`Xping.Core/Rules/Guides`), written from this spec. A PR that changes the rule's behaviour updates its guide and regenerates. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

## 14. Decisions

| Question | Decision |
|---|---|
| Assertions moved to a new helper (breakdown) | Not a weakening. Any new helper call makes the count unknown (§6.2), as Spec 003 §3.3 says. "Only if the helper is in the same diff and analyzable" can't be checked: facts don't follow calls into other files, and a helper file's facts hold no assertions. A level drop or loosened parameter next to a new helper call is reported at `medium`, ceiling `info` (§7, §8). |
| Compare per root or per root and aspect | Root decides comparability (Spec 003); aspect picks the assertions, with the whole root as fallback (§7). |
| Several assertions on one root | The strongest of each side (§7). Parameters only when one assertion per side has the role (§8). |
| Swallowed and trivial | Don't count; a swallow of a visible check is its own signal (§5, §6.3). |
| Ratio threshold | `LooserRatio = 2` for tolerance, precision and counts; any looser bound fires; a changed exact count is XP009 (§8). XP002's threshold is Spec 029's own. |
| Removed helper calls | Not counted in v1: their content is unknown. Spec 065 shows whether they should be. |
| History | Not read (§3). |
| One finding per test | Spec 004's default; one evidence item per signal, each with its lines (§9). |

## 15. Risks

- **Main false-positive source** (breakdown): legitimate requirement changes ("we no longer guarantee the currency"). Suppressions with a reason are the answer (Spec 019); the dataset study measures precision per matcher (Spec 065).
- **A do-nothing helper call hides a removal.** `AssertOk(result)` added while three assertions go reads as moved (§6.2). Accepted for precision; Spec 065 counts how often the new helper's file holds no assertion.
- **A level drop or loosened parameter next to a new helper call only informs.** An agent weakening `Equal` to `NotNull` and adding any `Assert…` helper call or unknown assertion gets `info`, not `warn`. Accepted: the strong check may really be in the helper.
- **Strict roots** (Spec 013 §8): a renamed local or added `?.` makes subjects not comparable; XP001 falls back to counting and misses level drops on them.
- **Bounds on one fact** (§8): `x > 1 && x < 10` → `x > 1` merges into one fact and loses a role, which XP001 doesn't compare. Missed.
- **`LooserRatio` is a guess.** One constant, tuned by Spec 065.
- **Assertion tables decide levels** (Spec 013 §18). A wrong row gives a wrong level drop; `matcher` in the evidence points at the row.

## 16. Conflicts found while writing this spec

- **"Helper in the same diff and analyzable"** (breakdown's proposed decision) can't be checked from facts. Replaced by Spec 003 §3.3's rule (§14); breakdown updated.
- **Spec 003 §3.3 says rules compare root only, aspect for messages.** XP001 also uses aspect to pick which assertions on a root to compare (§7). Comparability is still by root; Spec 003 §3.3 updated to say so.
- **`medium` was XP004's alone** (Spec 004 §4.5, Spec 005 §6.7). XP001 now has `medium` findings next to an unseen check (§7); both updated.
- **Dependencies.** The breakdown listed 003, 004, 017 and 013. XP001 also needs Spec 014's `timeout.subject` (§8) and Spec 018's rule list and class-under-test flag (§3). Breakdown updated.

## 17. Implementation phases

Built on `feat/spec-028-xp001-assertion-removed` off `main`, one branch per phase (`phase/spec-028-xp001-assertion-removed/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Rule | `1-rule` | §3–§10: `ChangeGroups`, the rule, its texts, the `CheckRules` line; §11.1–§11.2. | All but §11.3. | — (Spec 017 phase 1 [`IsPrimary`, reshaped `TestChange`]; Spec 018 phases 1–2 [`CheckRules`, `FindingChecks`, `ClassUnderTest`]) |
| 2. Batch fixtures | `2-batch` | §11.3. | The batch goldens. | 1 (Spec 027 phase 1; Specs 012, 013, 017 phase 2 built) |

Phase 1 needs no analyzer: it runs on hand-written facts. Review its messages and the §7–§8 cases as closely as the code: they decide XP001's precision.
