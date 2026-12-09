---
spec: "085"
status: in-progress
depends_on: ["003", "004", "005", "011", "013", "014", "017", "018", "028", "046"]
---

# Spec 085: Rule XP009 — Expectation Changed

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-085-rule-xp009--expectation-changed) (pre-spec §3, §11 "Legitimate test changes"; Q17, Q19). This file says exactly what to build.
> Contract: the rule class `ExpectationChangedRule` in `Xping.Core/Rules/ExpectationChanged`, its evidence kinds and messages (§7), and `AssertionPairs` in `Xping.Core/Rules`, the assertion pairing XP001 and XP009 share (§4). Projects: `Xping.Core`, plus one line in `Xping.Cli`; `SameContent` is Spec 011's and the analyzer side of `resolved` Spec 014 §8.5's (§11 says when phase 1 adds them). Internal: no public schema. Evidence kinds reach Spec 007's check result, where readers ignore kinds they don't know.
> No new diagnostic, exit code, config key or package. Two new fields: `expected.resolved`, optional, in the facts (Spec 003 §3.3, §5.2 here), and `SourceFilePair.SameContent`, a `bool` defaulting to `false`, owned by Spec 011 (§5; §6 here).

## 1. Summary

XP009 shows reviewers every expected value and snapshot a change moved, so "the code changed and the test was edited to match" gets a human look (Q17). It is not a weakening: the assertion keeps its strength, only what it expects moves. Default `info`; teams can raise it.

It reports, per paired test (Spec 017):

- **expected value changed**: an assertion on the same subject, at the same level, expects something else: `Assert.Equal(42.50m, fee)` → `Assert.Equal(40.00m, fee)`, `Assert.True(ok)` → `Assert.False(ok)`, `Throws<A>` → `Throws<B>` (§5);
- **exact count changed**: `Times.Once` → `Times.Exactly(2)` (§5.3);

and, per changed file, a **snapshot changed**: a modified `*.verified.*`, `__snapshots__/**` or `*.snap` file (§6).

The message depends on Spec 018's class-under-test flag: production changed too ("Behaviour change …: confirm it's intended"), only the test changed ("… with no change to `FeeCalculator`: was the old value wrong?"), or unknown (neutral). The flag never changes whether a finding exists or its level.

The boundary with XP001 is one sentence: **a lower level or a looser parameter on a kept assertion is XP001's; a same-aspect pair at the same level whose expectation changed is XP009's.** Both rules read one pairing (§4), so they never disagree on which assertion became which.

## 2. Conventions

As Spec 004 §2 and Spec 028 §2 (group, side, root, aspect, live, recognized, strength). Also:

| Term | Meaning |
|---|---|
| Pair | An old and a new assertion that `AssertionPairs` matched in any pass, 0–5 (§4). Passes 0 and 2 involve swallowed ones; XP001 reads them, XP009 doesn't. |
| Same-aspect pair | A pair from pass 1 or 3: same root and aspect (Spec 028 §6.1). Narrower than Spec 028 §7's "kept", which also takes pass 4. |
| Expectation | An assertion's `expected` and its `exactCount` parameter. Other parameters are bounds and tolerances: XP001's. |
| Effective value | `expected.resolved` when present, else `expected.fingerprint` (§5.1). |
| Shown | Both effective values are literal and at most 40 UTF-16 code units, so the message prints them (§7.3). |

## 3. Descriptor and inputs

The catalog row stays as Spec 004 §3.3 has it: `XP009`, slug `expectation-changed`, title "Expected value changed", category `review`, default `info`, not locked, inputs `testChanges`, `changedFiles` (both required). Already in `RuleCatalog`.

- **`testChanges`**: the pairs (§4, §5) and, on each change, `ClassUnderTest` (Spec 018 §5) for the message.
- **`changedFiles`**: the `Snapshot` files (§6). Their role comes from `analysis.snapshots` on the base side (Spec 005, Spec 011 §6). XP009 reads paths, status and `SameContent`, and text only for Jest and Vitest `.snap` files (§6.1).
- **No history.** Nothing in history says whether the new value is right. Spec 004 §8's history check passes trivially.
- **Never confidence `medium`, never a ceiling.** Every signal is a visible change in the diff. A team that raises XP009 to `warn` or `block` gets every finding at that level.

## 4. Groups and pairs

XP009 walks `ChangeGroups.Of(context.TestChanges)` (Spec 028 §4) and skips a group exactly as Spec 028 §4 says: an `unchanged` primary change (equal facts, so no expectation moved) or any `disabled` version (XP003's). A skipped test is compared as usual.

Each side's assertions are built as Spec 028 §5 builds them (versions concatenated in group order; repeated checks across pieces count once, `resolved` part of the key, so a split piece with another local value is kept). They are matched by **`AssertionPairs`**: Spec 028 §6.1's six passes, moved out of `AssertionRemoved` into `Xping.Core/Rules/AssertionPairs.cs` (internal), so both rules read the same pairs.

```csharp
internal sealed record AssertionPair(int OldIndex, int NewIndex, AssertionFact Old, AssertionFact New, int Pass);   // Pass 0–5

internal sealed record AssertionPairing(
    IReadOnlyList<AssertionPair> Pairs,          // every pass, swallows included; in old-side source order
    IReadOnlyList<int> UnmatchedOld,             // indices of unmatched live assertions
    IReadOnlyList<int> UnmatchedNew);

internal static class AssertionPairs
{
    public static AssertionPairing Match(IReadOnlyList<AssertionFact> old, IReadOnlyList<AssertionFact> @new);
    public static bool SameExpectation(AssertionFact a, AssertionFact b);   // §5.1
}
```

One change to Spec 028 §6.1, so a pair is the right one when several assertions share a root: **passes 1 and 3 each run in three rounds**, every round in source order on both sides:

1. also the same level, the same expectation (`SameExpectation`) and equal parameters (every role and value), so an unchanged assertion pairs with itself even when its neighbours differ only in a bound or tolerance;
2. also the same level;
3. as the pass states.

So `Contains("a", s); Contains("b", s)` → `Contains("b", s)` pairs `b` with `b`: XP001 names `a` as removed (before, it named `b`), and XP009 sees no change. And `Contains("a", s); Contains("b", s)` → `Contains("a", s); Contains("c", s)` pairs `b` with `c`: XP009 reports `b` → `c`. The rounds don't change XP001's counts: each pass still consumes the same number from both sides.

XP009 reads only **same-aspect pairs at the same level**:

- pass 1 or 3 (same root and aspect; pass 3 lets `Assert.Equal(42, fee)` → `fee.Should().Be(40)` compare across libraries);
- both recognized, with equal `level`.

Pairs from passes 0 and 2 (swallowed), 4 (another aspect) and 5 (no root) are XP001's only. Unmatched assertions are removals or additions, never a changed expectation.

## 5. Expectations

### 5.1 Same expectation

`SameExpectation(a, b)` holds when both hold:

- **expected**: both absent; or both present and
  - both have `resolved`: the two `resolved` are equal (ordinal);
  - otherwise: the effective values are equal, or the fingerprints are equal, or either side is a single identifier without `resolved` (not comparable: a renamed local, a theory parameter, a local XP009 can't read).
  In a pair of `throws` assertions the expected value is a type, so a single identifier there is the value itself and is compared: `Throws<A>` → `Throws<B>` is a change (§8).
- **exactCount**: both absent, or both present with equal values.

Why the two-step rule:

| Old → new | Equal? | Why |
|---|---|---|
| `42.5` → `40` (literals) | no | Effective values and fingerprints differ. |
| `want` (resolved `42.5`) → `want` (resolved `40`) | no | Both resolved, values differ: `var want = 42.50m;` became `40.00m`. |
| `42.5` → `want` (resolved `42.5`) | yes | A literal moved into a local. |
| `want` (resolved `42.5`) → `want` (not resolved) | yes | Same text; one side can't be read. A comparison XP009 isn't sure of is not made. |
| `want` → `expected` (neither resolved) | yes | Not comparable: most likely a renamed local, as a renamed subject root is (§8). |
| `42.5` → `expected` (a theory parameter, or a tree-sitter analyzer without `resolved`) | yes | Not comparable: the value may have moved into case data or a local. |
| `Quotes.Standard().Fee` → `Quotes.Premium().Fee` | no | Another expression. Not shown (§7.3). |

### 5.2 `expected.resolved` (Spec 003 §3.3, new optional field)

The common way to write an expected value is a local: `var expected = 42.50m; … Assert.Equal(expected, fee);`. Its fingerprint is `expected` on both sides (Spec 013 §10.2: locals kept, not resolved, so an unrelated local can't change it), and a change to the initializer would go unseen.

`resolved` closes that gap without changing `fingerprint`: when the expected expression is a simple name or `T.N`, and that name folds through the language's constant lookup to **one literal**, `resolved` is that literal's normalized form (Spec 003 §6.3, §6.4; a negated numeric keeps its `-`; `true`, `false`, `null`, `default` as the keyword). Absent otherwise: a call, an expression with operators, a parameter (a `Theory` value), a name declared in another file, a literal already (`literal: true` needs nothing more).

- For C#, Spec 014 §8.5 writes it with Spec 014 §5.2's lookup (it owns the lookup and builds on Spec 013's extractor): a local never written again, a same-file `const` or `readonly` field, a get-only property, at most 8 names. Helper substitution first (Spec 013 §12.2), so `AssertRefund(refund, want)` resolves `want` in the caller.
- Analyzers without the lookup (tree-sitter, Specs 072–074) leave it absent. XP009 then compares fingerprints only.
- Only on an assertion's `expected`. A setup's `returns` (Spec 003 §3.4) doesn't get it: no rule reads it.
- Optional field, so no `factsVersion` bump (Spec 003 §5). `FactsJson` writes it after `literal`.

A shared constant changes every test that uses it: `const string Currency = "EUR"` → `"USD"` gives one finding per test using it. That is correct, and Spec 035 groups them by class.

### 5.3 What fires

For each same-aspect pair at the same level (§4):

- **`expectedChanged`**: both have `expected` and the expected parts are not equal (§5.1). One side with an `expected` and the other without is not compared.
- **`exactCountChanged`**: both have an `exactCount` parameter with different values. `NumericParameters.Compare` gives `changed` (Spec 003 §6.2); Spec 028 §8 leaves it here.

A pair can give both items. A pair whose expectation changed *and* whose tolerance got 2× looser also gives XP001's `parameterLoosened`: two edits, two rules, as intended.

Bounds (`lowerBound`, `upperBound`) are never XP009's. A looser bound is XP001's; a tighter one is a stronger test and nobody needs to look. Tolerance, precision, `minCount` and `maxCount` likewise.

## 6. Snapshots

For each `ChangedFile` with `Role: Snapshot`, in path order:

| Status | Fires |
|---|---|
| `Modified` | yes; a Jest or Vitest file only when an entry changed (§6.1) |
| `Renamed`, `File.SameContent` false | yes |
| `Renamed`, `File.SameContent` true (an exact rename: the test was renamed) | no |
| `Added` (a new test, or a new case of an old one) | no: nothing was expected before |
| `Deleted` | no: the test went too (XP003), or the next run fails without it |

- **`SourceFilePair.SameContent`** (Spec 011 §5, new): `true` when both sides exist and their blob ids are equal; a working-tree head's id is computed from the disk bytes. `false` otherwise. Snapshot text is not loaded (Spec 011 §7.1; `.snap` aside, §6.1), so the blob ids are the only way to tell an exact rename. In local mode a zero head blob id is settled by comparing content (Spec 011 §5), so a stat-dirty or exactly renamed snapshot stays silent there too.
- **A file finding**, always. A snapshot can't be tied to a `TestChange` reliably: Jest keeps many tests in one `.snap`, and the test's source file is often not in the diff. Subject `{ kind: file, path }` with the head path; ID `FindingIds.ForFile("XP009", path, null)` (Spec 004 §5: no discriminator). Location: the head path, no span; for a rename also the base path, `side: base`, `headPath` set.
- **Class under test, for grouping only**: the file name's first `.`-separated part, when it ends with one of Spec 016 §9.2's test-class suffixes (`Tests`, `Test`, `Specs`, `Spec`, `Should`, `Fixture`; ordinal, longest first) and is longer than it, without that suffix. Verify's and Snapshooter's default names start with the test class: `FeeCalculatorTests.Calculate_StandardOrder.verified.txt` → `FeeCalculator`. Jest's `cart.test.js.snap` gives none. It only feeds Spec 035's grouping: whether that class changed is unknown (Spec 018 computes the flag per test change), so the message is always neutral.
- Suppressed only by a config `path` suppression (Spec 019 §6.1: file findings have no inline form).

### 6.1 Files that hold many tests

Jest and Vitest keep every snapshot of a test file in one `__snapshots__/<file>.snap`, so adding a test modifies that file. A `.snap` file whose first line is `// Jest Snapshot v1` or `// Vitest Snapshot v1` is read as entries: each `exports[`<key>`] = `<value>`;` statement, key and value as written (Spec 011 §7.1 loads `*.snap` text). It fires only when a key on both sides has a different value. Added keys (new tests or cases) and removed keys (deleted tests) don't. `snapshotChanged` then carries `entries`, the changed keys (ordinal, at most 20) and `entryCount`. A renamed file that isn't an exact rename is read the same way. Line ends don't count. A `.snap` file without that header (Snapshooter's one-test JSON), without text (over 1 MiB, binary) or whose entries can't be read follows the table above.

## 7. Finding

### 7.1 Shape

**Test findings** (§5):

- **Subject**: `TestSubject.From(group.Primary)`. **ID**: `FindingIds.ForTest("XP009", Primary.Subject, changes, null)`. One finding per test (Spec 004 §5), one evidence item per signal.
- **Confidence** `high`, no ceiling (§3).
- **Locations**, in this order, without duplicates: (1) the head span of the new assertion of the first change item (§7.3 picks the message from it); (2) the head test span; (3) each change item's old assertion span on base, with `headPath` as `FindingLocation.From` sets it (Spec 004 §4.2).
- **Evidence order**: change items (`expectedChanged`, `exactCountChanged`) by the old assertion's position in old-side order, `expectedChanged` first on a tie; then `classUnderTest` when the primary change has a guess. All `source: diff`.

**Snapshot findings** (§6): one `snapshotChanged` item, then `classUnderTest` when the file name gives one.

### 7.2 Evidence kinds

| Kind | When | `data` keys |
|---|---|---|
| `expectedChanged` | §5.3 | `root`, `aspect`, `level`, `oldExpected`, `newExpected` (fingerprints), `oldResolved`?, `newResolved`?, `oldMatcher`?, `newMatcher`?, `oldText`, `newText`, `oldLine`, `newLine` |
| `exactCountChanged` | §5.3 | `root`, `oldCount`, `newCount`, `oldMatcher`?, `newMatcher`?, `oldText`, `newText`, `oldLine`, `newLine` |
| `snapshotChanged` | §6 | `path`, `oldPath`? (a rename), `entries`? and `entryCount`? (§6.1) |
| `classUnderTest` | a guess exists (Spec 018 §5.3; §6 for a snapshot) | `classUnderTest` (the type's name as Spec 018 §5.3 step 2 makes it, then a leading `I` before an uppercase letter dropped, as `TypeNames.Matches` treats it: `IFeeCalculator` and `Repository<Order>` group as `FeeCalculator` and `Repository`, like the snapshot guess), `changed`? (`true`/`false`; absent when unknown and for a snapshot), `paths`? (when `changed` is `true`) |

- `?` keys are left out when there is no value. `aspect` is written as `value` when the fact has none. `text` values are the facts' `text` (Spec 003 §2). Lines are the span's start line on that side. Counts are integers.
- `classUnderTest` is the key Spec 035 §5.3 groups by: "the `classUnderTest` string in the `data` of the finding's first evidence item that has one". It sits on its own context item, last, as XP001's `classUnderTestChanged` does (Spec 028 §9.2). Context only: it never makes a finding.
- Item `text` is built with `FindingText` (Spec 004 §4.3): roots, values, source text and paths through `FindingText.Quote` or `FindingText.Name` (they are untrusted), the type through `FindingText.Name`. Numbers in invariant culture, shortest round-trip form. Item texts: the §7.3 phrase as a sentence (`expectedChanged`, `exactCountChanged`); ``Snapshot `<path>` changed.`` or ``Snapshot `<oldPath>` renamed to `<path>` and changed.``; ``Class under test `FeeCalculator` also changed.`` / ``… didn't change.`` / ``Class under test `FeeCalculator`; whether it changed is unknown.`` / ``Class under test `FeeCalculator`, guessed from the file name.``

### 7.3 Messages

One message per finding (Spec 004 §4.3), from the **first change item** in evidence order, then ` (and N more)` when the finding has other change items (`N` of them). `FindingText.Sentence` cuts it. The test is not named: the subject carries it.

The phrase `p` of a change item:

| Item | Phrase |
|---|---|
| `expectedChanged`, shown (§2) | ``expected value on `fee` changed from `42.5` to `40` `` |
| `expectedChanged`, not shown | ``expected value of `Assert.Equal(want, fee)` changed`` (the new `text`); for aspect `throws`, ``expected exception of `Assert.Throws<ArgumentException>(…)` changed`` |
| `exactCountChanged` | ``exact call count on `gateway.Send` changed from 1 to 2``; for an aspect other than `calls`, "exact count on" |

- Shown values: the aspect picks the noun, `value` (and `calls`) "expected value on", `count` "expected count of". A `throws` expectation is a type, never a literal, so it is never shown and always reads "expected exception of `<text>` changed".
- A shown value is the **effective value** as normalized (Spec 003 §6.3, §6.4): `42.50m` shows as `42.5`, a string with its quotes (`"EUR"`), `true`/`false`/`null`/`default` as keywords. Literal means `literal: true` or `resolved` present. The breakdown's "42.50 → 40.00" was the source text; facts keep only the normalized form, and the source is in the evidence `text`.

The sentence around it, by `Primary.ClassUnderTest` (`P` is `p` capitalized, `S` the ` (and N more)` suffix, `T` the `classUnderTest` value of §7.2 through `FindingText.Name`; no name left counts as no guess):

| Class under test | Message |
|---|---|
| `Changed: true` | ``Behaviour change in `T`: <p><S>. Confirm it's intended.`` |
| `Changed: false` | ``<P><S> with no change to `T`. Was the old value wrong?`` |
| `Changed: null`, or no guess | ``<P><S>.`` |
| Snapshot (§6) | ``Snapshot `<path>` changed.`` |

`Changed: null` never gets the "no change" wording (Spec 018 §5.4). The `q17-expected-changed` fixture reads: ``Behaviour change in `FeeCalculator`: expected value on `fee` changed from `42.5` to `40`. Confirm it's intended.`` and, without the production change, ``Expected value on `fee` changed from `42.5` to `40` with no change to `FeeCalculator`. Was the old value wrong?``

### 7.4 Reporters

Nothing new: Spec 034 §4.1 and Spec 035 §5.3 put XP009 at `info` in "Expectations changed", grouped by `classUnderTest` and capped (5 per class, 25 in all); raised to `warn` or `block`, it sits with the gating findings. SARIF and Code Quality take it like any rule.

## 8. Boundary with XP001

| Edit | XP001 | XP009 |
|---|---|---|
| `Assert.Equal(42.50m, fee)` → `Assert.Equal(40.00m, fee)` | — | expected value changed |
| `Assert.Equal(42.50m, fee)` → `fee.Should().Be(40m)` | — | expected value changed (pass 3) |
| `var want = 42.50m;` → `40.00m;`, `Assert.Equal(want, fee)` kept | — | expected value changed (`resolved`) |
| `Assert.True(ok)` → `Assert.False(ok)` | — | `true` → `false` |
| `Throws<InvalidOperationException>` → `Throws<ArgumentException>` | — | expected exception changed, not shown |
| `Times.Once` → `Times.Exactly(2)` | — | exact count changed |
| `Assert.Equal(42.50m, fee)` → `Assert.True(fee > 0)` | level dropped | — (levels differ) |
| `Throws<T>` → `ThrowsAny<Exception>`, `Times.Once` → `Times.AtLeastOnce` | level dropped | — |
| `BeApproximately(x, 0.001)` → `0.5` | parameter loosened | — |
| `BeApproximately(108.25, 0.001)` → `BeApproximately(110, 0.5)` | parameter loosened | expected value changed (two edits) |
| `InRange(x, 1, 10)` → `InRange(x, 1, 20)` / `InRange(x, 2, 10)` | bound loosened / — | — (bounds are never XP009's) |
| one of two assertions removed, the other's value changed | removal | expected value changed |
| `Assert.Equal(42, fee)` → `Assert.Equal(40, result)` (local renamed) | — (count kept) | — (roots differ: not comparable, Spec 013 §8) |
| a `.verified.txt` modified | — | snapshot changed |

What XP009 doesn't report:

- Whether the new value is right: no deterministic way.
- Case data: `[InlineData(42.50)]` → `[InlineData(40.00)]` with `Assert.Equal(expected, fee)`. The expected value is a parameter, not resolved (§5.2). See §13.
- Values from other files (`FeeTable.Standard` declared in production code): not resolved, so the fingerprint doesn't change when the constant does. That is a production change, and the test follows it.
- Added and deleted tests, added and deleted snapshots (§6).
- Expected values inside a helper XP009 can't see (`helperCalls`, Spec 013 §12.3): `AssertFee(fee, 40m)` in another file has no facts.

## 9. Fixtures

### 9.1 Spec 003 fixtures

Run through `RuleSamples.PairByName` until Spec 017 ships, then through `TestChangeMatcher` (as Spec 028 §11.1). `ClassUnderTest` is set by hand (Spec 018 §5.5).

| Fixture | Expected |
|---|---|
| `q17-expected-changed` | One finding, one `expectedChanged` (`42.5` → `40`, `exact`, `xunit:Assert.Equal`). With `Changed: true` (`FeeCalculator`, `src/Billing/FeeCalculator.cs`): the "Behaviour change" message and a `classUnderTest` item with `changed: true` and `paths`. With `Changed: false`: the "no change to `FeeCalculator`" message. With `null` or no guess: ``Expected value on `fee` changed from `42.5` to `40`.`` |
| `expected-local-changed` (new, §9.3) | Two findings: `want` → ``Expected value on `fee` changed from `42.5` to `40`.``; the const field → ``Expected value on `invoice.Currency` changed from `"EUR"` to `"USD"`.`` |
| `expectation-unchanged`, `equal-strength-rewrite`, `renamed-reformatted` | None. |
| `q9-*`, `bound-loosened`, `problem2-hollowed`, `helper-moved`, `jest-weakened`, `problem1-timeout`, `disabled`, `suppressed` | None from XP009 (levels drop, values kept, or nothing to pair). |

### 9.2 Unit cases (`Xping.Core.Tests/Rules/ExpectationChanged`)

Built in code with Spec 028's facts builder, plus `expected` (`fingerprint`, `literal`, `resolved`) and `ChangedFile` snapshots. No Roslyn.

### 9.3 New facts fixture

`samples/facts/expected-local-changed`, hand-written, listed in Spec 003 §9 and `samples/README.md`. Two tests in `InvoiceTests`: `var want = 42.50m; … Assert.Equal(want, fee);` → `40.00m` (`fingerprint` `want`, `resolved` `42.5` → `40`); and `private const string Currency = "EUR";` → `"USD"`, `Assert.Equal(Currency, invoice.Currency)` (`resolved` `"EUR"` → `"USD"`). Spec 013 §14.2 checks it against the analyzer without `resolved`; Spec 014 §13's `TheAnalyzerReproducesTheResolvedValuesOfEveryFactsFixture` checks `resolved`.

### 9.4 Batch fixtures (phase 2)

Spec 027 §12's `samples/batch/` gets:

- `xp009-fee-calculator`: `FeeCalculator.cs` and its test changed together (the breakdown's acceptance case, through Spec 018's real flag);
- `xp009-test-only`: the same test change alone;
- `xp009-snapshots`: a modified `FeeCalculatorTests.Calculate.verified.txt` (fires, grouped under `FeeCalculator`), an added snapshot for a new test (silent), an exact rename (silent), a deleted one (silent), a Jest `.snap` with one new test (silent) and one changed entry (fires).

## 10. Tests

- Pairs (`Xping.Core.Tests/Rules/AssertionPairsTests`): `SameExpectationAndParametersArePreferredWithinAPass` / `AnUnchangedBoundIsNotPairedWithAChangedNeighbour` / `SameLevelIsPreferredBeforeAnyOther` / `RoundsKeepXP001sCounts` / `AResolvedValueDecidesWhenBothSidesHaveOne` / `ARenamedUnresolvedLocalIsNotAChange` / `ALiteralMovedToATheoryParameterIsNotAChange` / `ALiteralMovedToAConstantLocalIsTheSame` / `AnUnresolvedSideFallsBackToTheFingerprint` / `ExactCountIsPartOfTheExpectation`
- Values: `AChangedLiteralFires` / `AChangedConstantLocalFires` / `AChangedConstFieldFires` / `AFlippedConditionFires` / `AChangedExceptionTypeFiresWithoutValues` (``Expected exception of `…` changed.``) / `AChangedExactCountFires` / `ADifferentLibraryAtTheSameLevelIsCompared` (pass 3) / `ALevelDropIsNotXP009` / `ALevelRiseIsNotXP009` / `AnotherAspectIsNotCompared` (pass 4) / `ASwallowedPairIsNotCompared` / `ARootlessPairIsNotCompared` / `BoundsAreNeverXP009` (looser and tighter) / `ALooserToleranceWithAChangedValueFiresBothRules` / `ARemovedAssertionIsNotAChange` / `AnAddedAssertionIsNotAChange` / `OneSideWithoutExpectedIsNotCompared`
- Groups: `AnUnchangedTestIsNotCompared` / `ADisabledVersionSkipsTheGroup` / `ASplitThatRepeatsTheValueIsSilent` / `ASplitThatKeepsTheValueInOnePieceIsSilent` / `ASplitWhoseOnlyPieceWithTheRootChangesTheValueFires` / `AMergeIsComparedAgainstAllItsSources`
- Snapshots: `AModifiedSnapshotFires` / `AnAddedSnapshotIsSilent` / `ADeletedSnapshotIsSilent` / `AnExactRenameIsSilent` / `ARenameWithChangesFires` / `ASnapshotIsAFileFinding` / `TheClassIsGuessedFromAVerifyFileName` / `AJestSnapshotHasNoClass` / `ANewJestTestInAnExistingSnapFileIsSilent` / `AChangedJestEntryFires` / `ARemovedJestEntryIsSilent` / `AnUnreadableSnapFileFollowsTheStatus` / `ASnapshotMessageIsAlwaysNeutral` / `OnlySnapshotRoleFilesAreRead`
- Finding: `OneFindingPerTestWithOneItemPerChange` / `ThePrimaryLocationIsTheFirstChangesNewLine` / `TheMessageFollowsTheClassUnderTestFlag` (true, false, null, absent) / `UnknownIsNeverOnlyTheTestChanged` / `ValuesAreShownOnlyWhenBothAreShortLiterals` (41 code units: not shown) / `MoreChangesAddTheSuffix` / `TheClassUnderTestItemComesLast` / `TheFlagNeverChangesExistenceOrLevel` / `ConfidenceIsAlwaysHigh` / `SourceTextIsQuoted` (a value with backticks and control characters)
- XP001 (Spec 028 §12, added): `MatchingPrefersTheSameExpectation` (`Contains("a", s); Contains("b", s)` → `Contains("b", s)` names `a` removed).
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic` and `AssertHistoryInvariant` over every §9.1 fixture and every unit case.
- Facts: `FactsJson` round-trips `resolved` (Spec 003 §10's `FactsRoundTripLosslessly` and `EveryFixtureReadsAndWritesBackByteForByte`, on the new fixture).
- `Xping.Cli.Tests`: the existing `TheRuleListMatchesTheCatalog` covers the new rule.

## 11. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules/AssertionPairs.cs` | Built by Spec 028 phase 1 with the rounds (§4). Phase 1 adds `resolved` to `SameExpectation` (§5.1). Phase 1 starts after Spec 028 phase 1 (§15). |
| `Xping.Core/Rules/AssertionRemoved/` (Spec 028 §5) | The repeated-check key includes `resolved`. |
| `Xping.Core/Rules/ExpectationChanged/` | New: `ExpectationChangedRule` (`IRule`, descriptor from `RuleCatalog`); internal `ExpectationComparison` (§5), `SnapshotChanges` (§6), `ExpectationChangedText` (§7.3). |
| `Xping.Core/Facts/AssertionFact.cs`, `FactsJson` | `ExpectedValue.Resolved` (`string?`), written after `literal` (§5.2, Spec 003 §3.3). |
| Owned elsewhere | `SourceFilePair.SameContent` and its computation: Spec 011 (§5, §15). `resolved` in the C# analyzer: Spec 014 §8.5. If either spec is already built when phase 1 starts, phase 1 adds the missing part in that spec's project (`Xping.Core/Changes`, `Xping.Core/Facts`, `Xping.Analyzers.CSharp`), as that spec describes it. |
| `Xping.Cli/Rules/CheckRules.cs` | Adds `ExpectationChangedRule` (Spec 018 §4). |
| `Xping.Core/Rules/Guides/XP009.md`, `docs/reference/rules/xp009.md` | The guide rewritten from this spec (§1, §5, §6, §8), then the page regenerated (Spec 046 §3.4, §7). |
| `samples/facts/expected-local-changed`, `samples/README.md` | §9.3. |
| `samples/batch/` | §9.4 (phase 2). |
| `tests/Xping.Core.Tests/Rules/` | §10. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

## 12. Decisions

| Question | Decision |
|---|---|
| How to tell XP001 and XP009 apart | One pairing (§4). Same level and a different expectation is XP009; a lower level or a looser parameter is XP001. One pair gives both only when it has both edits. |
| How to pair several assertions on one root | Spec 028 §6.1's passes, with rounds that prefer the same expectation, then the same level (§4). One change to Spec 028, which also makes XP001 name the right removed assertion. |
| Expected values in locals | New optional `expected.resolved` (§5.2): the literal a name folds to, same lookup as timeouts (Spec 014 §5.2). `fingerprint` stays as written, so Spec 003's `expectation-unchanged` stays silent. |
| Exact counts | XP009's: a different exact count is neither looser nor tighter (Spec 003 §6.2, Spec 028 §8). |
| Bounds, tolerance, precision | Never XP009's. Looser is XP001; tighter needs no review. |
| Values in the message | Normalized form (`42.5`), only when both are literal and ≤ 40 code units; else the assertion is named. Facts don't keep the literal's source spelling. |
| Snapshot subject | Always a file (§6). A test can't be named reliably from a snapshot path. The class is guessed from the file name for grouping only. |
| Exact snapshot renames | Silent, through `SourceFilePair.SameContent` (§6). Snapshot text stays unloaded, except Jest and Vitest `.snap` files (§6.1). |
| Added and deleted snapshots | Silent (§6). Added: nothing was expected before. Deleted: the test went too, or the next run fails. In a Jest or Vitest `.snap`, the same per entry (§6.1). |
| Confidence | Always `high`, no ceiling (§3): every signal is a visible change. |
| Class-under-test context | Its own last evidence item with `classUnderTest`, `changed`, `paths` (§7.2), as XP001's context item. Spec 035 already reads "the first item that has one". |

## 13. Risks

- **Noise when many expectations change on purpose** (breakdown): a pricing change touching 40 tests. Spec 035 groups by class and caps the list; the section is collapsed.
- **Case data is missed** (§8): `[InlineData(42.50)]` → `[InlineData(40.00)]` changes the expectation of a parameterized test and XP009 says nothing. Facts don't carry case values (Spec 003 §3.2). A follow-up can compare case data of paired parameterized tests.
- **Strict roots** (Spec 013 §8): a renamed local or added `?.` makes two assertions not comparable; a changed value on them is missed.
- **Pairing guesses with several changes on one root.** Old `a`, `b` → new `c`, `d` reads as `a` → `c`, `b` → `d` in source order. Both are changes either way; only the pairing in the message may be wrong.
- **Snapshot class guess** is a name convention. A custom Verify file name (`UseFileName`) gives a wrong or no class: grouping only, never a level.
- **A deleted snapshot with an auto-accepting setup** (Verify's `AutoVerify` in CI) lets the next run accept any output. Not reported in v1 (§6), and not by XP010 either: `AutoVerify` is set in test code, not in a pipeline or config file (Spec 086 §10).

## 14. Conflicts found while writing this spec

- **Spec 013 §10.2 and §17** said expected values are never resolved through locals. The fingerprint still isn't; the new optional `resolved` is (§5.2), written by Spec 014 §8.5, which owns the lookup and already builds on Spec 013 (the reverse order would make Spec 013 wait for Spec 014). Specs 003 §3.3, 013 §10.2, §14.2, §17 and 014 §8.5, §13, §14, §18 updated.
- **Spec 028 §6.1** matched assertions in source order only, so with two assertions on one root it could pair the wrong ones and name a kept assertion as removed. Rounds added (§4); `AssertionMatcher` moved to `AssertionPairs`. Spec 028 §6.1, §12, §13 updated.
- **Spec 004 §4.1** said XP009 is a file finding on "a changed snapshot whose test can't be named", implying a test finding otherwise. Always a file finding (§6); updated.
- **Spec 011 §7.1** loaded no snapshot text, but a Jest `.snap` holds many tests, so a new test would read as a changed snapshot. `*.snap` text is now loaded (§6.1).
- **Spec 011** had no way to tell an exact rename of a file whose text isn't loaded. `SourceFilePair.SameContent` added (§6); In local mode a stat-dirty snapshot (same bytes, new mtime) would have read as modified, since snapshot text isn't loaded: Spec 011 §5 now compares such files by content too. Spec 011 §5, §14, §15 updated.
- **The breakdown** said `classUnderTest` sits in the first evidence item's `data`. Spec 035 §5.3 reads the first item that has one; it sits on a context item, last (§7.2). The breakdown's "42.50 → 40.00" is "`42.5` → `40`" (§7.3). Dependencies gain 005, 028 and 046. Updated.

## 15. Implementation phases

Built on `feat/spec-085-xp009-expectation-changed` off `main`, one branch per phase (`phase/spec-085-xp009-expectation-changed/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §10 | Depends on |
|---|---|---|---|---|
| 1. Rule | `1-rule` | §3–§8: `AssertionPairs`, `ExpectedValue.Resolved`, the rule, its texts, the `CheckRules` line, the guide; §9.1–§9.3. | All but §9.4. | — (Spec 028 phase 1 [`ChangeGroups`, the matcher, the facts builder]; Spec 017 phase 1; Spec 018 phases 1–2 [`ClassUnderTest`]) |
| 2. Batch fixtures | `2-batch` | §9.4. | The batch goldens. | 1 (Spec 027 phase 1; Specs 011, 012, 013, 014 phase 2 [`resolved`], 017 phase 2 and 018 phase 3 built) |

Phase 1 needs no analyzer: it runs on hand-written facts. The analyzer side (`resolved` in Spec 014 §8.5, `SameContent` in Spec 011) is built with those specs; if either is already built when this spec starts, phase 1 adds it there. As built: Spec 011 already had `SameContent`; phase 1 added `resolved` to the C# analyzer (`Assertions/ResolvedExpectations.cs`) with Spec 014 §13's tests.
