---
spec: "003"
status: draft
depends_on: ["002"]
---

# Spec 003: Static Test Facts Contract

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-003-static-test-facts-contract) (Q9, Q10, Q11, Q17). This file says exactly what to build.
> Contract: the C# model in `Xping.Core/Facts` and its JSON form (§2–§5). Internal: not in `schema/`, not a public contract. Project: `Xping.Core`, plus one diagnostic code.

## 1. Summary

Analyzers read test source; rules never do. Between them sits one language-neutral model: the **static facts** of one version of one test. The C# analyzer (Specs 012–016) and the tree-sitter analyzers (Specs 072–074) write it; the matcher (Spec 017) and the diff rules (Specs 028–033, 085) read it. Rules can then be tested from hand-written JSON, and batch mode (Spec 027) can dump what the engine saw.

This spec fixes:

- the model of one test version, one file pair and one change set (§3);
- the analyzer contract (§4);
- the JSON form and its version (§5);
- three language-neutral helpers every analyzer and rule shares: body hash and similarity, numeric parameter direction, number normalization (§6);
- the inline suppression comment (§7);
- hand-written fixtures that prove rules can be built from facts alone (§9).

Rules of thumb behind every choice: **a fact the analyzer isn't sure of is absent or `unknown`, never guessed**, because a guessed fact becomes a false finding. And **facts describe one version**; comparing versions is the matcher's and the rules' job.

## 2. Conventions

| Topic | Rule |
|---|---|
| Names | camelCase properties, camelCase enum values (as Spec 001). |
| Unknown vs absent | Absent means the analyzer didn't produce it (not supported for this language, or not applicable). An explicit `unknown` exists only where "looked and couldn't tell" differs from "didn't look" (`valueOrigin.kind`). Never `""`, `0` or `null` as placeholders. |
| `null` | Writers never write it; readers treat it as absent. |
| Paths | Repo-relative, `/` separators, as git prints them. |
| Positions | `span { line, column, endLine, endColumn }`, 1-based, columns in UTF-16 code units. Tree-sitter analyzers convert from bytes. |
| Source text | `text` on a fact is the source as written, whitespace runs collapsed to one space, cut at 200 UTF-16 code units with a trailing `…`. For messages only; no rule compares it. |
| Order | Deterministic: files by path (ordinal), tests by `span.line` then `name`, list items by `span`. The same input gives byte-identical JSON. |
| Unknown properties | Readers ignore them. An unknown enum value is read as absent. |

## 3. Model

### 3.1 Change set facts

```
changeSetFacts: factsVersion, files[], diagnostics[]
fileFacts:      path, oldPath?, status, language, old?, new?, diagnostics[]
side:           analysis, notAnalyzedReason?, tests[]
```

- `status`: `added | modified | deleted | renamed | copied` (Spec 011's file status).
- `language`: `csharp | java | python | javascript | typescript`. Open set: a new analyzer adds its value.
- `old` is absent for an added file, `new` for a deleted one.
- **`analysis: analyzed | notAnalyzed`**, per side. `notAnalyzedReason`: `parseError | fileCap | tooLarge | unsupportedLanguage | analyzerFailed`. A side that wasn't analyzed has no tests, and **the matcher must not read its tests as deleted or added**: the file's tests are unknown, so no rule fires on them. Each one gives XPD008 (§8).
- `diagnostics` hold analyzer diagnostics for the file (XPD007 from Spec 002, the non-literal fingerprint diagnostic from Spec 012).

### 3.2 Test facts

One entry per test **declaration** in one version of one file.

| Field | Holds |
|---|---|
| `name` | The canonical name of the method where it is declared: Spec 002 §4 for .NET (`Namespace.Class.Method`, open generics in arity form), Spec 002 §4.5 for other languages (the run name as that language's JUnit reporters print it). The analyzer builds it with `TestNames.Build` or its language's equivalent; nothing here is language-specific. |
| `concreteClasses` | For a test in an abstract or base class: the run names of the classes it runs on, as far as the analyzer could resolve them (Spec 012 owns the rule). Absent for a test that runs only on its declaring class. |
| `fingerprint` | The value after Spec 002 §6.1 and §6.2 (`FingerprintMarkers.Resolve`). Absent when missing, blank, in conflict with no native marker, or not a literal (Spec 012). |
| `parameterized` | `true` when the test takes cases (theory, `TestCase`, `DataRow`, `parametrize`, `it.each`). Absent otherwise. |
| `framework` | `xunit | nunit | mstest | junit4 | junit5 | pytest | unittest | jest | vitest | mocha`. Open set. |
| `span` | The whole declaration, attributes and marker comments included. Findings without an assertion point here (Spec 036). |
| `disabled` | §3.8. Absent for a live test. |
| `skip` | §3.7. Absent when the test isn't skipped. |
| `assertions` | §3.3, in source order. |
| `timeouts` | §3.6. |
| `mocks`, `constructions` | §3.4, §3.5. |
| `classUnderTest` | §3.5. |
| `suppressions` | §7. |
| `body` | `{ hash, tokens }`, §6.1. |

No `attributes` list: no rule reads raw attributes, and the facts each one feeds (framework, skip, timeout, fingerprint) have their own fields. Traits and categories are out of scope (Spec 015).

### 3.3 Assertion

```
assertion: matcher?, level?, subject?, parameters[], expected?, valueOrigin?, site, span, text
subject:   root, aspect
parameter: role, value
expected:  fingerprint, literal
site:      swallowed?, inLoop?, viaHelper?
```

- **`matcher`**: the row of the per-library table that recognized it (Spec 013): `<library>:<member or chain>`, e.g. `xunit:Assert.Equal`, `fluentassertions:Should().BeApproximately`, `moq:Verify`, `jest:toBe`. Spec 065 reports precision per row from it.
- **`level`** (Q9): `trivial | shape | bounded | exact`, ordered, compared only between assertions on the same subject. **Absent `matcher` and `level` means unrecognized**: the call looked like an assertion (Spec 013 says when) but no table row matched. It counts for "assertions removed" and is never compared by level.
- **`subject`**: what the assertion checks, so two versions can be compared.
  - `root` is the checked expression, normalized: whitespace and comments removed, `this.`/`self.` dropped, local names **kept** (two versions that rename a local are not comparable; unclear means not comparable).
  - `aspect`: `value | count | throws | calls`. **A count is an aspect of its collection, not a subject of its own**: `Assert.Equal(3, items.Count)`, `items.Length`, `items.Count()`, `Assert.Single(items)`, `Assert.NotEmpty(items)` and `expect(items).toHaveLength(3)` all have root `items`, aspect `count`. So Q9's "count → not empty" compares on one subject.
  - For boolean asserts the root is the compared operand (`Assert.True(fee > 0)` → `fee`). For `throws` it is the throwing call (`sut.Pay()`). For `calls` (mock verification) it is `<mock variable>.<member>` (`gateway.Send`).
  - Rules compare `root` only, ordinal. `aspect` is for messages ("count check on `items`").
  - Absent when the analyzer can't tell; such an assertion still counts.
- **`parameters`**: numeric parameters as JSON numbers, with a `role` that says which way is looser (§6.2): `tolerance` (`BeApproximately(x, 0.5)`, `Assert.Equal(a, b, tolerance: 0.001)`), `precision` (decimal places), `exactCount` (`Times.Exactly(2)`, `Times.Once` = 1), `minCount` (`Times.AtLeast(n)`, `AtLeastOnce` = 1), `maxCount`.
- **`expected`**: the expected value, for XP009 (Q17). `fingerprint` is the normalized expression: numeric literals through §6.3, strings and chars verbatim with their quotes, any other expression as its body tokens (§6.1) joined with one space. `literal` is `true` when the expression is a single literal (XP009 shows old and new values only then). The raw text for messages is the assertion's `text`. Absent when the matcher has no expected argument.
- **`valueOrigin`** (Q10), where the subject's value comes from, inside the test method only (Spec 016):
  - `{ kind: mockReturn, mock }`: a configured return of the mock held in variable `mock`;
  - `{ kind: realCall }`: a call on a real object;
  - `{ kind: literal }`;
  - `{ kind: unknown }`: looked, couldn't tell.
  - Absent: not computed (an analyzer without Spec 016's data flow).
- **`site`**:
  - `swallowed: true` when a `catch` around it catches the assertion's exception (or everything) and doesn't rethrow. A weakening in itself (XP001).
  - `inLoop: true` inside a loop. Counted once.
  - `viaHelper`: the name of a helper method in the same file that holds this assertion. A helper's assertions appear **once per call site** in the calling test, each with `viaHelper`, so moving assertions into a helper (Spec 028) keeps the count.

### 3.4 Mocks

```
mock:  variable, library, type, partial?, setups[], span, text
setup: member, returns?, span
```

- `library`: `moq | nsubstitute | fakeiteasy | jest | unittest.mock | mockito`. Open set.
- `type`: the mocked type as written, namespace and `global::` dropped, generic arguments kept (`IFeeCalculator`, `IRepository<Order>`). Matching against a construction is exact, with an optional `I` prefix (Q10, Spec 016); never a substring.
- `partial: true` for `CallBase = true`, `Substitute.ForPartsOf<T>()`, `jest.spyOn` on a real object.
- `setups[].member`: the configured member (`Calculate`). `returns`: the configured return as an `expected` object (§3.3), absent when it isn't configured or can't be read.

### 3.5 Constructions and class under test

```
construction:   type, variable?, via, span
classUnderTest: type, confidence, from[]
```

- `via`: `new` (`new FeeCalculator(...)`) or `factory` (`fixture.Create<FeeCalculator>()`). `variable` is the variable that holds it, when there is one.
- `classUnderTest` is the weak guess of Q10: `confidence` `high | medium | low`, `from` a subset of `name | construction | actingCall`, in that order. Absent when there is no guess. XP004's high-confidence signals never need it (Spec 031); Spec 018 uses it for the "class under test changed" flag.

### 3.6 Timeouts

```
timeout: source, value, span, text
value:   { kind: declared, ms } | { kind: infinite } | { kind: unresolved }
```

- `source`: `frameworkAttribute | cancellationToken | waitAsync | delayRace | elapsedAssertion`. Open set.
- `ms` is a JSON number of milliseconds (`TimeSpan.FromSeconds(2)` → `2000`).
- `infinite`: the code sets an explicit unbounded limit (`Timeout.Infinite`, `Timeout.InfiniteTimeSpan`).
- `unresolved`: a limit is set but its value couldn't be folded (a constant from another file, config). XP002 never compares it.
- **No timeout is an empty list.** "Timeout removed" is the rule's view: old version has one, new has none. That settles Spec 014's open question.

### 3.7 Skip

```
skip: how, conditional?, reason?, span
```

- `how`: `attribute` (`[Fact(Skip = …)]`, `[Ignore]`, `@Disabled`, `pytest.mark.skip`, `it.skip`), `explicit` (NUnit `[Explicit]`), `runtime` (`Assert.Skip`, `pytest.skip()`), `inconclusive` (`Assert.Inconclusive`).
- `conditional: true` when it depends on a condition (`SkipWhen`, `skipif`, `Assume`).
- `reason`: verbatim, untrimmed except for the language's own quoting. XP003 matches flakiness keywords in it (Q28).

### 3.8 Disabled tests

A test that stopped being a test but is still in the file. It has `disabled { how }` and whatever facts the analyzer could still read (usually `name` and `body`, so the matcher can pair it).

| `how` | When |
|---|---|
| `commentedOut` | A comment block that parses as a test declaration. |
| `preprocessor` | A test declaration inside a region compiled out (`#if false`, an undefined symbol the analyzer knows is never defined). |
| `attributeRemoved` | The method is still there without its test attribute, and the **old side** of the same file had it as a test with the same `name`. |

`attributeRemoved` is the one fact that needs the other version: the analyzer gets the file pair (§4) for this reason. Everything else is read from one side.

## 4. Analyzer contract (`Xping.Core/Facts`)

```csharp
public interface IStaticAnalyzer
{
    // Languages this analyzer reads, as in fileFacts.language.
    IReadOnlyList<string> Languages { get; }

    // Pure and deterministic: no IO, no clock, no environment. A parse error is a notAnalyzed
    // side with a diagnostic, never an exception. Exceptions mean bugs or cancellation.
    FileFacts Analyze(SourceFilePair file, CancellationToken cancellationToken);
}

public sealed record SourceFilePair(
    string Path, string? OldPath, FileChangeStatus Status, string Language,
    string? OldText, string? NewText);
```

- **One file pair per call**, so the caller can run files in parallel, apply the file cap (Q24) and time each one. The caller assembles `ChangeSetFacts` and orders it (§2).
- `SourceFilePair` is defined here so analyzers can be built before the change set exists. Spec 011 produces it from its change set; it may add fields, not remove these.
- An analyzer that throws for one file: the caller records that side as `notAnalyzed`/`analyzerFailed` with XPD008 and goes on (as Spec 018 isolates rules).
- Analyzers receive test files only (Spec 011 classifies). Production files are never analyzed.

## 5. JSON form and version

- `factsVersion` is an integer, `1`. **Internal**: no file in `schema/`, no compatibility promise. Any change that renames, removes or changes the meaning of a field bumps it and regenerates every fixture in the same PR. Adding an optional field doesn't.
- `FactsJson` (System.Text.Json) reads and writes the form of §2, in canonical form: fixed property order, no nulls, the §2 ordering. A file whose `factsVersion` isn't the current one is refused with a clear error (tooling, not users, reads these files).
- Facts **never leave the machine** on their own: history doesn't store them (Spec 006), batch mode writes them locally (Spec 027). Reporters may quote `text` and `reason` in PR comments; that is the repo's own source, posted on its own PR, escaped by the reporter (Spec 030).

## 6. Shared helpers (`Xping.Core/Facts`)

### 6.1 Body tokens, hash and similarity (Q11)

**Tokens** (the analyzer produces them): the test's body only, from its opening to its closing delimiter (`{ … }`, an expression body, a Python block). Signature, attributes, decorators and marker comments are not in it, so adding a fingerprint or renaming the test doesn't change it. Comments and whitespace dropped. Type names, member names, keywords, punctuation and literals kept as written. **Locals and the test's parameters** become `$1`, `$2`, … in order of first appearance, so renaming a local doesn't change the body. A disabled test (§3.8) gets the tokens of its commented or compiled-out body.

**`BodyHash.Of(tokens)`**: SHA-256 over the UTF-8 of the tokens, each written `<length in UTF-16 code units>:<token>` so no token runs into the next; first 16 lowercase hex characters (as Spec 001's signature). Equal hash means equal body.

**`BodySimilarity.Score(a, b)`**: Dice score of the **sets** of 4-token shingles (overlapping runs of four consecutive tokens): `2·|A∩B| / (|A| + |B|)`, from 0 to 1. A body of 1–3 tokens is one shingle of all its tokens. A body with no tokens scores 0 against anything (nothing to pair on). Symmetric. Spec 017 owns the thresholds (0.8, 0.1 lead).

### 6.2 Numeric parameter direction

`NumericParameters.Looseness(role, oldValue, newValue)` returns how many times looser the new value is (`> 1` looser, `< 1` tighter, `1` equal), so XP001 compares ratios the same way XP002 does:

| Role | Looser when | Looseness |
|---|---|---|
| `tolerance`, `maxCount` | larger | `new / old` |
| `minCount` | smaller | `old / new` |
| `precision` (decimal places) | smaller | `10^(old − new)` |
| `exactCount` | — | `1` if equal, else absent: a different exact count is a changed expectation (XP009), not a looser one |

A zero denominator (tolerance `0` → anything) is infinitely looser: `double.PositiveInfinity`. Example: tolerance 0.001 → 0.5 is 500× looser.

### 6.3 Number normalization

`ExpectedValues.Number(string digits)` canonicalizes a numeric literal **after** the analyzer drops its language suffix (`m`, `d`, `f`, `L`, `n`, `u`): digit separators (`_`) removed, a leading `+` dropped, hex/binary converted to decimal, trailing fractional zeros and a trailing `.` removed, exponent folded when the result is exact (`1e3` → `1000`), `-0` → `0`. `42.50m` and `42.5` both become `42.5`. Text that isn't a number is returned unchanged.

## 7. Inline suppressions

```csharp
// xping:ignore XP001: requirement changed, see #123
// xping:ignore XP001, XP002: moved to the integration suite
[Fact]
public void Refunds() { … }
```

- **Syntax**: a line comment in the language's style whose text, trimmed, is `xping:ignore`, whitespace, one or more rule IDs (`XPnnn`) separated by `,` and optional whitespace, then `:` and the reason. Lowercase `xping:ignore`, like `xping:fp` (Spec 002 §6.2); the pre-spec's `xping-ignore` is renamed. Block comments don't count.
- **Placement**: directly above the test declaration (only comments, attributes, annotations or decorators between, as for `xping:fp`), or anywhere inside the test's body. Either way it applies to the **whole test**. Placed elsewhere, it is not a suppression.
- **Fact**: `suppressions[] { rules[], reason?, span }`. `reason` is absent when the comment has none; Spec 019 then rejects the suppression with a diagnostic (the reason is mandatory, pre-spec §11), but the fact is still recorded so the rejection can point at it.
- `InlineSuppressions.Parse(string commentText)` is the one parser; which comments sit above or inside a test is each analyzer's job.
- A deleted test has no new version to carry a comment: suppressing XP003 for a deletion goes in `.xping.yml` (Spec 005). Findings not tied to a test (XP010) likewise.

## 8. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD008 | `FileNotAnalyzed` | warning | One side of a test file wasn't analyzed (§3.1). Names the file, the side and the reason. Its tests get no findings. |

Added to `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md`. XPD005–XPD007 belong to Spec 002; the non-literal fingerprint diagnostic is allocated by Spec 012.

## 9. Fixtures (`samples/facts/`)

Each fixture is a folder with the source it describes (`old.<ext>`, `new.<ext>`) and `facts.json`, one `changeSetFacts` with one file. Written by hand now; Specs 012–016 and 074 use them as golden outputs and correct them where the hand-written facts were wrong (code that diverges updates the fixture and this spec, AGENTS.md).

| Folder | Shows | Read by |
|---|---|---|
| `problem1-timeout` | Pre-spec §4 Problem 1: `OrderService_ProcessesBatch_Under250ms`, `CancellationTokenSource(250ms)` → `2s`. | 029 |
| `problem2-hollowed` | Problem 2: three assertions removed from one test; another test skipped with reason "flaky"; `FeeCalculator` constructed in old, `Mock<IFeeCalculator>` in new, with `fee` traced to the mock's setup. | 028, 030, 031 |
| `q9-exact-to-positive` | `Assert.Equal(42.50m, fee)` → `Assert.True(fee > 0)`: root `fee`, `exact` → lower. | 028 |
| `q9-count-to-not-empty` | `Assert.Equal(3, items.Count)` → `Assert.NotEmpty(items)`: root `items`, aspect `count`, `exact` → `shape`. | 028 |
| `q9-throws-to-throwsany` | `Assert.Throws<InvalidOperationException>(…)` → `Assert.ThrowsAny<Exception>(…)`: aspect `throws`, `exact` → `shape`. | 028 |
| `q9-tolerance` | `BeApproximately(x, 0.001)` → `0.5`: `tolerance` 500× looser. | 028 |
| `q17-expected-changed` | `Assert.Equal(42.50m, fee)` → `Assert.Equal(40.00m, fee)`: same level, `expected.fingerprint` `42.5` → `40`, both literal. | 085 |
| `equal-strength-rewrite` | `Assert.Equal(42.50m, fee)` → `fee.Should().Be(42.50m)`: same root, level and expected fingerprint. Must not fire. | 028 |
| `q10-dependency-mocked` | `FeeCalculatorTests` mocking `IFeeCalculatorRepository`; a partial mock of `FeeCalculator`. | 031 |
| `renamed-reformatted` | A test renamed and reformatted, a local renamed, same body hash. | 017 |
| `disabled` | One test commented out, one under `#if false`, one with its `[Fact]` removed. | 030 |
| `suppressed` | An `xping:ignore` above one test and inside another; one without a reason. | 019 |
| `not-analyzed` | A modified file whose new side doesn't parse: `notAnalyzed`, `parseError`, XPD008, no tests on that side. | 017 |
| `jest-weakened` | **The non-C# review** (breakdown risk): a Jest file, nested `describe`, `// xping:fp` marker, `expect(total).toBe(42)` → `expect(total).toBeDefined()`, `expect(items).toHaveLength(3)` → `expect(items.length).toBeGreaterThan(0)`, an `it.skip`. | 028, 074 |

Pre-spec Problem 3 (flaky or broken) has no facts fixture: it is decided from results and history, not source.

## 10. Tests (`Xping.Core.Tests`)

- `FactsRoundTripLosslessly` / `EveryFixtureReadsAndWritesBackByteForByte` (canonical form, §5)
- `AnotherFactsVersionIsRefused`
- `NullsAndPlaceholdersAreNeverWritten` / `UnknownEnumValuesReadAsAbsent`
- `ANotAnalyzedSideHasNoTests`
- `TheFixturesUseEveryField`: every property and every enum value of the model appears in at least one fixture, so a field added without a fixture fails the build
- `EveryFixtureMatchesItsSource`: each fixture's spans fall inside its source files and each `text` is the source at that span (§2)
- `IdenticalBodiesHashAlike` / `TokenBoundariesChangeTheHash` (`["ab","c"]` vs `["a","bc"]`)
- `IdenticalTokensScoreOne` / `ShinglesAreRunsOfFour` / `AShortBodyIsOneShingle` / `AnEmptyBodyScoresZero` / `TheScoreIsSymmetric` / `RepeatedShinglesCountOnce`
- `LoosenessFollowsTheRole` (all four rows of §6.2; tolerance 0.001 → 0.5 is 500) / `AZeroToleranceLoosenedIsInfinitelyLooser` / `AChangedExactCountHasNoLooseness`
- `NumbersNormalize` (`42.50` = `42.5`, `1_000` = `1000`, `0x10` = `16`, `+1` = `1`, `-0` = `0`, `1e3` = `1000`, `abc` unchanged)
- `ASuppressionCommentIsReadInEveryCommentStyle` / `ASuppressionCanNameSeveralRules` / `ASuppressionWithoutAReasonIsReadWithoutOne` / `XpingDashIgnoreIsNotASuppression` / `ABlockCommentIsNotASuppression`
- Per fixture, that it encodes what its reader needs (a check on the JSON, no rule involved): `TheQ9FixturesShowALevelDropOnOneRoot`, `TheToleranceFixtureIs500TimesLooser`, `TheExpectationFixtureKeepsTheLevelAndChangesTheFingerprint`, `TheEqualStrengthRewriteKeepsRootLevelAndExpectation`, `TheProblem2FixtureHasAllThreeSignals`, `TheRenamedFixtureKeepsItsBodyHash`, `TheJestFixtureNeedsNoNewConcepts` (it reads with the model as is)
- The existing diagnostics sync tests cover XPD008.

## 11. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Facts` | New: the model of §3 (`ChangeSetFacts`, `FileFacts`, `FactsSide`, `TestFacts`, `AssertionFact`, …), `IStaticAnalyzer`, `SourceFilePair`, `FileChangeStatus`, `FactsJson`, `BodyHash`, `BodySimilarity`, `NumericParameters`, `ExpectedValues`, `InlineSuppressions`. |
| `Xping.Core/Diagnostics` | XPD008; `docs/reference/diagnostics.md`. |
| `Xping.Analyzers.CSharp`, `.TreeSitter` | The static stubs implement `IStaticAnalyzer`, returning `notAnalyzed`/`unsupportedLanguage` until Specs 012 and 072–074 land. |
| `samples/facts/` | §9; `samples/README.md` lists them. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Any extraction (Specs 012–016, 072–074); the assertion tables (Spec 013).
- Pairing old and new tests and the thresholds (Spec 017).
- The change set and file classification (Spec 011), beyond `SourceFilePair`.
- What a suppression does in policy (Spec 019).

## 12. Open questions and risks

- **Hand-written facts may not match what an analyzer can produce.** Spans, subjects and tokens written by hand are a guess at Spec 013–016 output. Those specs correct the fixtures; a correction that changes a field's meaning bumps `factsVersion`.
- **Subject roots keep local names**, so a refactor that renames the asserted local makes the old and new assertions not comparable; XP001 falls back to counting (Spec 028). Chosen over normalizing locals in roots, which would compare `a` in one test with `b` in another.
- **The count aspect is a fixed list** (`Count`, `Length`, `Count()`, `LongCount()`, `length`, `len(x)`, `size()`): a custom collection property isn't folded and stays its own root. Spec 013 owns the list per language.
- **Type names without namespaces** (§3.4): two `FeeCalculator` types in different namespaces look alike. Accepted until Spec 071 (semantic types).
- **One non-C# fixture (Jest) is the whole review** against tree-sitter languages. Pytest fixtures (dependency injection by parameter name) and Java's AssertJ chains aren't covered; Specs 072 and 073 may add optional fields.

## 13. Implementation phases

Built on `feat/spec-003-static-test-facts` off `main`, one branch per phase (`phase/spec-003-static-test-facts/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow). No code depends on Spec 002's implementation: identity arrives as strings.

| Phase | Branch suffix | Covers | Tests from §10 | Depends on |
|---|---|---|---|---|
| 1. Model and helpers | `1-model` | §2–§8: the model, `IStaticAnalyzer`, `SourceFilePair`, `FactsJson`, the four helpers, `InlineSuppressions`, XPD008; the analyzer stubs. | Round-trip (on in-test documents), version, nulls, not-analyzed, hash, similarity, looseness, numbers, suppressions, diagnostics sync. | — |
| 2. Fixtures | `2-fixtures` | §9: every folder in `samples/facts/` with sources and facts. | `EveryFixtureReadsAndWritesBackByteForByte`, `TheFixturesUseEveryField`, `EveryFixtureMatchesItsSource`, the per-fixture checks. | 1 |

Phase 2 carries the most risk: the fixtures are the contract the rule specs build against, so review them as closely as the model.
