---
spec: "031"
status: in-progress
depends_on: ["003", "004", "016", "017", "018", "027", "028"]
---

# Spec 031: Rule XP004 — Class Under Test Mocked

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-031-rule-xp004--class-under-test-mocked) (pre-spec §3, §4 Problem 2; Q10, Q17). This file says exactly what to build.
> Contract: the rule class `SutMockedRule` in `Xping.Core/Rules/SutMocked`, its evidence kinds and messages (§8), and one optional facts flag, `construction.actedOn` (§6). Project: `Xping.Core`, plus one line in `Xping.Cli`. Internal: no public schema. Evidence kinds reach Spec 007's check result, where readers ignore kinds they don't know.
> No new diagnostic, exit code, config key or package. The rule reads Spec 003 facts only, so Spec 009 (Roslyn spike) doesn't affect it.

## 1. Summary

XP004 asks "does this test still test the real class?" (Q10). It reads Spec 016's mocks, constructions and value origins and reports four signals:

- **replaced** (`high`): the old test acted on a real `X`; the new one mocks `X` or its interface instead (§5.1);
- **mock return asserted** (`high`): an assertion checks a value the test's own mock was set up to return (§5.2);
- **replaced by a partial mock** (`medium`): as "replaced", but the mock still runs some real code (§5.1);
- **guessed class mocked** (`medium`): a mock matches the class guessed from names, constructions or the acting call (§5.3).

Pre-spec §4 Problem 2 is the bar: `FeeCalculator` mocked in its own test, and the test asserts the value the mock returns.

Rules of thumb, as in Specs 016 and 028: **a fact XP004 isn't sure of doesn't fire at policy level**. The two `high` signals need no guess about the class. The guess only gives `medium` findings, which carry ceiling `info` (Spec 004 §4.5). **XP004 reports what the diff introduced**: a mock or a mock-return assertion that was already there is not reported again (§5.4). And **history never decides**: XP004 reads no history (§3).

## 2. Conventions

As Spec 004 §2 and Spec 028 §2 (group, side). Also:

| Term | Meaning |
|---|---|
| Acted-on construction | A construction with `actedOn` (§6): an acting call (Spec 016 §9.3) runs on it. The real object the test exercises. |
| Match | `TypeNames.Matches(a, b)` (Spec 016 §9.5): equal, or equal with an `I` prefix on one side, on the whole type text. Never a substring. |
| Loose match | `Match` on `TypeNames.WithoutTypeArguments` of both sides. Used only against a class-under-test guess, which Spec 016 §9.1 groups without type arguments. |
| Mock of an assertion | For an assertion whose `valueOrigin` is `{ kind: mockReturn, mock: m }`: the mock fact of the same version whose `variable` is `m`. |

## 3. Descriptor and inputs

The catalog row stays as Spec 004 §3.3 has it: `XP004`, slug `sut-mocked`, title "Class under test mocked", category `weakening`, default `warn`, not locked, inputs `testChanges` (required). No other input:

- **No history.** Nothing in history says whether a mock replaced the class under test. No baseline is read, so Spec 004 §8's history check passes trivially.
- **No changed files.** Whether the production class changed is the class-under-test flag (Spec 018 §5), already on `TestChange`.
- **Class under test.** `TestChange.ClassUnderTest` (Spec 018 §5) is read for wording only (Q17), as Spec 028 §3. It never changes whether a finding exists or its level. The guess XP004 matches mocks against (§5.3) is the facts' own `classUnderTest` on each version, not the flag.

## 4. Changes XP004 reads

- **Paired**: `ChangeGroups.Of(context.TestChanges)` (Spec 028 §4). XP004 skips a group whose primary change is `unchanged`. Disabled versions are dropped, not the whole group, because each new version is judged on its own: a disabled new version is not judged, and disabled old versions are left out of `O` (§5). A new version whose old versions are all disabled is a re-enabled test and is not judged, as in Specs 028 and 030: disabled facts hold no mocks (Spec 003 §3.8), so nothing can tell what this diff added. A skipped test (`skip` set) is read as usual.
- In any other group, **each new version** is judged on its own against all the group's old versions, as Spec 030 §4 does. A split piece that mocks the class is that piece's finding, even when another piece kept the real class. A new version's change is the group's change whose `New` is that version; for a merge, all changes share it and the primary change is used.
- **Added**: every change of kind `added` whose `New` is not `disabled`, judged with no old versions. A new test that only checks its own mock is hollow from the start.
- `deleted` changes are ignored. A deleted test is XP003's.

Each judged version yields at most one finding (Spec 004 §5). Added versions are walked in subject order (path, span start, span end) after the groups, so findings don't depend on input order.

## 5. Signals

`v` is the judged new version; `O` its group's live old versions in group order (empty for an added test).

### 5.1 Replaced

For each mock `m` of `v`, in span order: find the first acted-on construction `c` of `O` (versions in group order, constructions by span) with `Match(c.type, m.type)`. It is a **replacement** when all hold:

1. such a `c` exists;
2. **instead**: `v` has no acted-on construction that matches `c.type`, and `v.classUnderTest` doesn't loosely match `c.type` with both `construction` and `actingCall` in its `from`. The guess check is skipped when `v` has a partial mock that matches `c.type`: Spec 016 §9.1 gives `actingCall` to a partial mock too. A test that still acts on a real `FeeCalculator` and also mocks `IFeeCalculator` for something else still tests the real class. The guess check is a second look for when `v`'s `actedOn` is missing (§14); it can only silence;
3. **new**: `m` is a new mock (§5.4). A mock the old test already had (a decorator's inner mock) is not what replaced the class, even when `v` now builds the real object in a helper (`CreateSut()`) the analyzer can't see.

- `m` full: **replaced**, `high`.
- `m` partial (Spec 003 §3.4): **replaced by a partial mock**, `medium`. A partial mock runs the real code for every member without a setup. Whether the member the test checks is one of them, facts can't say (Q10).

A construction that no acting call runs on is a dependency or test data: mocking it never fires. That is the Q10 case `q10-dependency-mocked`: `new InMemoryFeeRepository(…)` passed into `new FeeCalculator(…)`, replaced by `Mock<IFeeCalculatorRepository>`.

Every `via` counts. A `declared` `_sut` field (Spec 016 §7.3) the old test acted on, and a new test that mocks its type, is a replacement. Spec 016 trusts the name without reading the constructor, so this can be a false `high` (§14).

### 5.2 Mock return asserted

For each assertion `a` of `v` with `valueOrigin.kind` `mockReturn`, in span order: it fires unless it is **pre-existing** (§5.4). Spec 016 §8 already makes `mockReturn` strict: a setup the analyzer sees, on a mock it sees, and on a partial mock only a setup that surely applies. So it is `high` on a full and on a partial mock alike. A `mockReturn` origin without a `mock` variable, or on an assertion without a `subject`, is a facts bug: §8.1's `mockVariable` and `root` would be missing, so it reads as `unknown`.

The assertion **expects the setup's return** when one of its mock's setups has a `returns` whose `fingerprint` equals `a.expected.fingerprint` (Spec 016 §6.3 writes both alike). Facts don't say which setup the value came from, so a setup is cited (§8.1) only when it is the only one on that mock with that fingerprint; otherwise none is named. Problem 2's `Returns(42.50m)` and `Assert.Equal(42.50m, fee)` share fingerprint `42.5`. This adds words, not confidence: the assertion checks the mock either way.

### 5.3 Guessed class mocked

The **guesses** are `v.classUnderTest`, then each `O` version's `classUnderTest` in group order, any confidence, without repeats by `WithoutTypeArguments(type)`. For each mock `m` of `v`, in span order, that gave no replacement item (§5.1) and loosely matches no acted-on construction of `v` or `O`: it fires for the first guess `g` with a loose match of `g.type` and `m.type`, unless it is not new (§5.4). `medium`.

- A mock that loosely matches an acted-on construction is left to §5.1, which decides it exactly. A test that still acts on a real `FeeCalculator` and adds a `Mock<IFeeCalculator>` for a decorator is silent; so is `Repository<Order>` → `IRepository<Invoice>`, another type.

This covers what §5.1 can't see: the old test got its object from a helper (`var sut = CreateSut();` is no construction, Spec 016 §7.3), an added test in `FeeCalculatorTests` that mocks `IFeeCalculator`, and a partial mock of the guessed class. The guess is weak by design (Spec 016 §15), so it never gates.

### 5.4 New in this diff

XP004 reports what the diff introduced:

- A mock `m` of `v` is **new** unless some `O` version has a mock that matches `m.type` (loosely, for §5.3) and is full, or is partial like `m`. An old full mock covers a new partial one; an old partial mock doesn't cover a new full one, since the test stopped running any real code. §5.1 and §5.3 use this one rule.
- **Replaced** needs an old version that acted on the real class, and a new mock (§5.1).
- A `mockReturn` assertion is **pre-existing** when some `O` version has a `mockReturn` assertion with the same `subject.root` (ordinal) whose mock matches its mock's type. When either mock fact is missing (a facts bug), the variables are compared instead of the types. A new hollow assertion can't hide behind another, older one on the same mock type. A test that already asserted on an `IFeeCalculator` mock's return, and is edited for another reason, is not reported. A paired test whose `fee` used to come from a real call and now comes from the mock is.
- **Guessed class mocked** needs a new mock (§5.3).
- An added test has no old versions, so all its signals are new.

The breakdown's "a test asserting on a mock's return in an otherwise unchanged test fires" reads as: a paired test whose only change is that an assertion now checks the mock's return. A Spec 017 `unchanged` test is never read (§4).

## 6. Facts: `construction.actedOn`

Spec 016 §7.1 says "real replaced by mock" counts only an old construction that receives an acting call. Spec 003's facts don't say which construction that is: `classUnderTest.from` says some candidate got an acting call, but only the winning candidate is written, and a tie writes none. XP004's `high` signal must not depend on the guess (Q10). So constructions gain one optional flag:

```
construction: type, variable?, via, actedOn?, span
```

- `actedOn: true` when an acting call of the test (Spec 016 §9.3) runs on this construction: the call's receiver chain ends at its holder (through the names of Spec 016 §8.2), or at the construction itself (`new FeeCalculator(table).Calculate(order)`, `fixture.Create<FeeCalculator>().Calculate(order)`). Absent otherwise, as every flag (Spec 003 §2).
- Adding an optional field doesn't bump `factsVersion` (Spec 003 §5).
- An analyzer without acting calls never writes it. XP004's "replaced" then never fires for that language: with no old acted-on construction, §5.1 has nothing to replace.
- Missing on the old side, it hides a finding. Missing on the new side, it can make one: "instead" would read the new version as no longer acting on the real class. §5.1's guess check and its newness condition narrow this; §14 lists what is left.

Spec 016 §9.3 writes it, and its fixtures carry it (§10.1).

## 7. Finding

- **Subject**: `TestSubject.From(change)`, the change of §4. **ID**: `FindingIds.ForTest("XP004", change.Subject, changes, null)`; no rule discriminator (one finding per test, Spec 004 §5).
- **Confidence**: `high` when any item is `high` (replaced, mock return asserted); else `medium` with ceiling `info`. Production code changing in the same diff never lowers it (Q17, Spec 004 §4.5).
- **Locations**, in this order, without duplicates:
  1. primary: the primary signal's head span (§8.2): the mock's span for a replacement or a guessed-class item, the assertion's span for a mock-return item;
  2. the head test span;
  3. the old construction's span on base, for each replacement item.
  Built with `FindingLocation.From`, as Spec 028 §9.1 does (`headPath` for a base location in a renamed file).
- **Evidence order**: `mockReplacedReal` items (by mock span), `mockReturnAsserted` items (by assertion span), `guessedClassMocked` items (by mock span), then `classUnderTestChanged`. All `source: diff`.

## 8. Evidence and messages

### 8.1 Evidence kinds

| Kind | When | `data` keys |
|---|---|---|
| `mockReplacedReal` | §5.1, full or partial | `type`, `via`, `oldVariable`?, `oldLine`, `mockType`, `mockVariable`, `library`, `partial`, `mockText`, `newLine` |
| `mockReturnAsserted` | §5.2 | `root`, `text`, `newLine`, `mockVariable`, `mockType`?, `library`?, `expectsSetupReturn`, `member`?, `returns`?, `setupLine`? |
| `guessedClassMocked` | §5.3 | `type`, `guessConfidence`, `guessFrom`, `guessSide`, `mockType`, `mockVariable`, `library`, `partial`, `mockText`, `newLine` |
| `classUnderTestChanged` | as Spec 028 §9.2 | `type`, `paths` |

- `mockReplacedReal`: `type`, `via`, `oldVariable` and `oldLine` are the old construction's (`via` as Spec 003 writes it: `new`, `factory`, `declared`); the `mock…` keys and `newLine` are the new mock's. `partial` is always written.
- `mockReturnAsserted`: `root` is `subject.root`, `text` the assertion's `text`, `newLine` its line. `mockType` and `library` come from the mock of the assertion, left out when that fact is missing. `expectsSetupReturn` is always written (§5.2); `returns` (the matching fingerprint) when it is `true`; `member` and `setupLine` only when one setup is cited (§5.2).
- `guessedClassMocked`: `type` and `guessConfidence` (`high`, `medium`, `low`) are the guess's, `guessFrom` its `from` list in Spec 003's order, `guessSide` `head` when it came from `v`, else `base`.
- `?` keys are left out when there is no value. Lines are the span's start line on that side. Types and variables go through `FindingText.Name`; source text, roots and `returns` through `FindingText.Quote` (Spec 004 §4.3). `library` lets Spec 065 report precision per mocking library.

Item texts:

| Item | Text |
|---|---|
| `mockReplacedReal` | "Real `FeeCalculator` replaced by a mock of `IFeeCalculator`: `new Mock<IFeeCalculator>()`." / partial: "… replaced by a partial mock of `FeeCalculator`: `…`." The "of `T`" part names `mockType`, always. |
| `mockReturnAsserted` | "`Assert.Equal(42.50m, fee)` checks `fee`, which comes from mock `calculator`." / with `expectsSetupReturn`: "… from mock `calculator`, and expects what its setup returns: `42.5`." |
| `guessedClassMocked` | "Mock `calc` of `IFeeCalculator` matches `FeeCalculator`, the class under test guessed from the test class name." The source is `guessFrom` in words, joined with "and": `name` "the test class name", `construction` "a construction", `actingCall` "an acting call". |
| `classUnderTestChanged` | As Spec 028: "`FeeCalculator` also changed in this diff." |

### 8.2 Signals

A **signal** is one `mockReplacedReal`, `mockReturnAsserted` or `guessedClassMocked` item; `classUnderTestChanged` is context. Priority:

1. `high` before `medium`;
2. replaced, then mock return asserted (`high`); replaced by a partial mock, then guessed class mocked (`medium`);
3. evidence order within a kind.

The first is the **primary signal**. When it is a full replacement and a `mockReturnAsserted` item has the same `mockVariable`, the first such item joins it: together they are the primary signal (Problem 2's shape).

### 8.3 Message

One sentence (Spec 004 §4.3), the test not named (Spec 028 §9.3):

```
<signal>[ (and N more)].[ <type> also changed.]
```

The signal texts below are listed without their final period; the template adds it.

```
Real `FeeCalculator` replaced by a partial mock (and 1 more). `FeeCalculator` also changed.
```

| Primary signal | Text |
|---|---|
| Replaced, with its mock's return asserted | ``Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return`` |
| Replaced | ``Real `FeeCalculator` replaced by a mock of `IFeeCalculator` `` |
| Mock return asserted | ``Assertion on `fee` checks the value mock `calculator` was set up to return`` |
| Replaced by a partial mock | ``Real `FeeCalculator` replaced by a partial mock`` |
| Guessed class mocked | ``Mocks `IFeeCalculator`, which looks like the class under test `FeeCalculator` `` |

- `N` counts the signals outside the primary signal (§8.2). A `mockReturnAsserted` item that joined it is not counted: Problem 2 has no `(and N more)`. `<type> also changed.` when `classUnderTestChanged` is there.
- `FindingText.Sentence` cuts it at 200, so the class suffix goes first when space runs out.

Problem 2 reads: ``Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return.``

## 9. What XP004 doesn't report

- A mocked dependency: a construction no acting call ran on (§5.1).
- Mocks, setups and assertions that were already there (§5.4). An `unchanged` test (§4).
- Mocks set up outside the test (constructor, `[SetUp]`, a base class in another file): their value origin is `unknown` (Spec 016 §15). Inline mocks with no variable (Spec 016 §5.1).
- Hand-written fakes (`class FakeFeeCalculator : IFeeCalculator`): a construction of another type, not a mock (§14).
- Mock verification (`Verify`, `Received`, `MustHaveHappened`): an assertion with aspect `calls`, XP001's (Spec 013, Spec 028).
- Removed assertions: XP001. Problem 2's first test gets both XP001 and XP004. Deleted, disabled or skipped tests: XP003.
- Tests in languages whose analyzer writes no mocks, `actedOn` or value origins: nothing fires (§6).

## 10. Fixtures

### 10.1 Spec 003 fixtures

Through `RuleSamples.PairByName` until Spec 017 ships, then `TestChangeMatcher` (as Spec 028 §11.1). Phase 1 adds `actedOn: true` to every hand-written construction an acting call runs on (Spec 016 §9.3), in every C# `samples/facts` fixture, so the fixtures stay one consistent golden for Spec 016. Non-C# fixtures (`jest-weakened`) get none: no tree-sitter analyzer writes it yet (§6). For example `catalog`'s `PricePublisher` (`publisher.Publish(…)`), and in the two fixtures where XP004 has findings: `FeeCalculator` on both old tests of `q10-dependency-mocked` and on its new `Calculate_UsesTheStoredRate`; `FeeCalculator` on both old tests and the new skipped test of `problem2-hollowed`. Never `InMemoryFeeRepository`.

| Fixture | Expected |
|---|---|
| `problem2-hollowed` | One finding on `Calculate_StandardOrder_AppliesFeeAndTax`: `mockReplacedReal` (`FeeCalculator`, `via: new`, variable `calculator` → `IFeeCalculator`, `moq`, not partial), `mockReturnAsserted` (`fee`, mock `calculator`, `expectsSetupReturn`, member `Calculate`, returns `42.5`). Message as §8.3. `high`. The skipped test: none (it still acts on the real class). |
| `q10-dependency-mocked` | One finding on `Calculate_AppliesTheDiscount`: `mockReplacedReal` with `partial: true`, ``Real `FeeCalculator` replaced by a partial mock.``, `medium`, ceiling `info`. `Calculate_UsesTheStoredRate`: none (a mocked dependency; `fee` is `realCall`). |
| every other `samples/facts` fixture | None. `catalog`'s `Publish_SendsEveryPrice` mocks `IPriceGateway`, which matches no guess (`PricePublisher`). |

### 10.2 Unit cases (`Xping.Core.Tests/Rules/SutMocked`)

Built in code with Spec 028's facts builder, extended with mocks (variable, type, partial, setups), constructions (type, variable, via, `actedOn`), `valueOrigin` and `classUnderTest`. No Roslyn.

### 10.3 Batch fixtures (phase 2)

Spec 027 §12's `samples/batch/` gets `xp004-problem2` and `xp004-mocks` (one repo from Spec 016's `samples/mocks/` pairs, `negative` included), so a change that moves an XP004 finding shows up as a golden diff through the real analyzer and matcher.

- `xp004-problem2`: `problem2-hollowed` (as `xp001-problem2`, which already carries Problem 2's XP004) plus `q10-dependency-mocked` in its own folder and namespace (`Acme.Fees.Tests`), so the case adds the partial-mock `medium` finding and the silent mocked dependency, not a copy.
- `xp004-mocks`: one file per pair, namespace `Acme.<Case>Mocks.Tests`, so the ten `FeeCalculatorTests` classes keep distinct identities. The `class-under-test` and `value-origin` pairs don't keep their old tests' names, so the golden also holds their XP003 `deleted` findings and XP004 reads the new tests as added.

## 11. Tests

- Changes: `AnUnchangedTestIsNotRead` / `ADisabledPieceDoesNotSilenceTheOthers` / `AReEnabledTestIsNotJudged` / `ASkippedTestIsStillRead` / `EachSplitPieceIsJudgedOnItsOwn` / `AMergeIsOneFinding` / `AnAddedTestIsJudgedWithoutOldVersions` / `ADeletedTestIsIgnored` / `ChangesDoNotDependOnInputOrder`
- Replaced: `TheProblem2FixtureFiresWithBothHighSignals` / `AMockedDependencyIsSilent` (`q10-dependency-mocked`) / `AConstructionNotActedOnIsNeverReplaced` / `TheInterfacePrefixMatchesBothWays` / `ASubstringNeverMatches` (`IFeeCalculatorRepository` vs `FeeCalculator`) / `TypeArgumentsMustMatch` (`Repository<Order>` vs `IRepository<Invoice>`) / `ATestStillActingOnTheRealClassIsSilent` / `ADeclaredSutReplacedByAMockFires` / `AFactoryConstructionReplacedByAMockFires` / `APartialMockIsMediumWithCeilingInfo` / `AMockTheOldTestAlreadyHadIsNoReplacement` / `AGuessWithConstructionAndActingCallMeansStillReal`
- Mock return: `APairedTestNowAssertingAMockReturnFires` / `AnAddedTestAssertingItsMockReturnFires` / `APreExistingMockReturnAssertionIsSilent` / `ANewMockReturnOnAnotherMockTypeFires` / `AMockReturnOnAPartialMockIsHigh` / `TheExpectedSetupReturnIsCited` / `TwoSetupsWithTheSameReturnCiteNone` / `AnOlderMockReturnOnTheSameTypeDoesNotHideANewOne` / `RealCallAndUnknownOriginsAreSilent` / `AMissingMockFactFallsBackToTheVariable`
- Guessed: `AnAddedTestMockingItsNamedClassIsMedium` / `AMockOfTheOldGuessIsMedium` (old `CreateSut()`, no construction) / `AGuessIsMatchedWithoutTypeArguments` / `AMockTheOldTestAlreadyHadIsSilent` / `APartialMockMadeFullIsNew` / `AMockNextToARealActedOnClassIsSilent` / `AReplacementMockIsNotAlsoGuessed` / `NoGuessIsSilent`
- Finding: `OneFindingPerTest` / `HighWinsOverMedium` / `ThePrimaryLocationIsTheSignalsLine` / `AReplacementPointsAtTheOldConstruction` / `TheReplacedMocksReturnJoinsThePrimarySignal` / `MessagesMatchTheExamples` (every §8.3 row) / `TheClassUnderTestIsContextOnly` (`Changed: true` adds the item and suffix; level and existence equal either way) / `SourceTextIsQuoted` (a root and a mock text with backticks and control characters)
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic` and `AssertHistoryInvariant` over every §10 fixture and unit case.
- Facts (`Xping.Core.Tests`): the round-trip and `TheFixturesUseEveryField` tests cover `actedOn`.
- `Xping.Cli.Tests`: the existing `TheRuleListMatchesTheCatalog` covers the new entry.

## 12. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Facts/MockFact.cs`, `FactsJson` | `ConstructionFact.ActedOn` (`bool`, written only when `true`), in Spec 003 §3.5's property order (§6). |
| `Xping.Core/Facts/TypeNames.cs` | Spec 016 §9.5, if Spec 016 or 018 hasn't built it yet. |
| `Xping.Core/Rules/SutMocked/` | New: `SutMockedRule` (`IRule`, descriptor from `RuleCatalog`); internal `MockSignals` (§4, §5), `SutMockedText` (§8). |
| `Xping.Cli/Rules/CheckRules.cs` | Adds `SutMockedRule` (Spec 018 §4). |
| `samples/facts/` | `actedOn` on the constructions acting calls run on (§10.1). |
| `tests/Xping.Core.Tests/Rules/SutMocked/` | §11, with the extended facts builder. |
| `samples/batch/`, `samples/README.md` | §10.3 (phase 2). |
| `docs/reference/` | Nothing here: rule pages are generated by Spec 046 from the catalog and the rule's guide (`Xping.Core/Rules/Guides`), written from this spec. A PR that changes the rule's behaviour updates its guide and regenerates. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

## 13. Decisions

| Question | Decision |
|---|---|
| Which construction is "the real class" | One an acting call ran on: new facts flag `actedOn` (§6). Not the class-under-test guess: Q10's high signals need no guess, and the guess writes one winner or none. |
| "Instead" | The new version acts on no real object of the matched type, by `actedOn` or by a guess with `construction` and `actingCall`; and its mock is one no old version had (§5.1). |
| Disabled versions | Dropped one by one, not the whole group (§4), so disabling one split piece can't hide another. |
| Partial mocks | `medium`, ceiling `info`, whether they replace an acted-on construction or match a guess (§5.1, §5.3). A `mockReturn` on a partial mock is still `high`: Spec 016 §8.2 already requires a setup that surely applies. |
| "Otherwise unchanged test" (breakdown) | A paired test whose assertion now checks a mock return. XP004 reports only what the diff introduced (§5.4); Spec 017's `unchanged` tests are never read. |
| Added tests | Read. A mock-return assertion there is `high`; a mock of the guessed class `medium` (§4). |
| Split pieces | Judged one by one, as Spec 030 §4 (§4). |
| Guess matching | Loose match (no type arguments), against both versions' guesses, any confidence (§5.3). Replacement and mock-return checks use the exact `Match`. |
| History | Not read (§3). |

## 14. Risks

- **Mocks set up outside the test** (breakdown): a constructor or `[SetUp]` setup gives `unknown`, so the mock-return signal stays silent. The constructor style is common in xUnit. Spec 065 measures how much is missed.
- **A real class mutating a mock's return** reads as `mockReturn` (Spec 016 §15): `var order = repo.Object.Find(1); service.Process(order); Assert.True(order.Processed)` checks a property of the returned object, which real code set. A false `high`. Judged rare; Spec 065 measures it.
- **Hand-written fakes** (`FakeFeeCalculator : IFeeCalculator`) are not mocks, so replacing the real class with one is silent. An agent can avoid XP004 this way. A later spec could treat a new construction whose type implements the class's interface, or is named `Fake…`/`Stub…`, as a `medium` signal; not v1 (Q10: exact matching).
- **A test moved one level up** (old acts on `FeeCalculator`, new acts on `OrderService` with `IFeeCalculator` mocked) fires `high`. True: the test no longer exercises the real `FeeCalculator`. A suppression with a reason accepts it.
- **Same-named types** in different namespaces match (Spec 016 §9.5). Accepted until Spec 071.
- **A `declared` `_sut` set to a mock in the constructor** (`_sut = new Mock<IFeeCalculator>().Object;`) reads as real (Spec 016 §7.3 trusts the name). If a later test switches to a local mock of that type, XP004 fires a false `high`. Accepted: the name is the author's claim, and the constructor isn't read.
- **A renamed local** (`fee` → `result`) on an assertion that already checked a mock's return re-reports it (§5.4 matches by root). A false `high`, but on a test that was already hollow.
- **Acting calls are a heuristic** (Spec 016 §9.3). A missed one on the old side hides a replacement. A missed one on the new side (a holder written twice, the real object from a helper) can make a false `high` when the new version also adds a mock of that type and its guess lacks `construction` + `actingCall` (§5.1). Spec 065 measures it.
- **Objects from a call** (`builder.Build()`, `svc.GetCalculator()`) are acted on by nobody: Spec 016 §9.3 stops a receiver chain at an invocation. A replacement of such an object is missed; only §5.3's guess can see it.
- **Guessed-class findings on added tests** are info noise when a test legitimately mocks the class it is named after (a decorator test). Spec 065 measures it.

## 15. Conflicts found while writing this spec

- **Facts didn't say which construction got the acting call.** Spec 016 §7.1 requires it for "replaced", but only `classUnderTest.from` carries `actingCall`, for the winning candidate only. New optional flag `actedOn` (§6). Spec 003 §2 and §3.5 and Spec 016 §9.3, §11.2, §12 and §13 updated.
- **Spec 016 §9.3 followed a receiver chain "to its leftmost name"**, so `new FeeCalculator(t).Calculate(o)` acted on nothing. A chain that ends at a construction (`new` or factory) now acts on it, and step 2 no longer drops an invocation on one (§6). Spec 016 updated.
- **The breakdown's "otherwise unchanged test"** could read as Spec 017's `unchanged`, which no diff rule reads. Read as "only the assertion changed" (§5.4); breakdown updated.
- **Q10 said partial mocks give info only.** XP004 reads that as partial *replacements* (§5.1). A mock-return assertion on a partial mock is `high` (§5.2): Spec 016 §8.2 gives `mockReturn` there only for a setup that surely applies, so the assertion checks configured data either way. The Q10 row is updated to say so.
- **Spec 004 §4.5** named only XP004's guessed-class signals as `medium`. Partial replacements are too (§5.1). Spec 004 updated.
- **Spec 007's Problem 2 golden** named XP004 without its items. It now lists `mockReplacedReal` and `mockReturnAsserted`.
- **Breakdown dependencies** listed 004, 016, 017. XP004 also needs 003 (`actedOn`), 018 (rule list, class-under-test flag), 027 (batch fixtures, phase 2) and 028 (`ChangeGroups`, facts builder). Updated.

## 16. Implementation phases

Built on `feat/spec-031-xp004-sut-mocked` off `main`, one branch per phase (`phase/spec-031-xp004-sut-mocked/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Rule | `1-rule` | §3–§9: `ActedOn` and its fixture marks, the rule, its texts, the `CheckRules` line; §10.1–§10.2. | All but §10.3. | — (Spec 028 phase 1 [`ChangeGroups`, facts builder]; Spec 017 phase 1; Spec 018 phases 1–2) |
| 2. Batch fixtures | `2-batch` | §10.3. | The batch goldens. | 1 (Spec 027 phase 1; Spec 016 phase 2 and Spec 017 phase 2 built) |

Phase 1 needs no analyzer: it runs on hand-written facts. If Spec 016 phase 2 lands first, it writes `actedOn` and marks the fixtures; phase 1 then only checks them. Review the §5.1 and §5.4 cases as closely as the code: they decide whether XP004 can block.
