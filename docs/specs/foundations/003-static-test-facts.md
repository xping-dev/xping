---
spec: "003"
status: done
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
- the language-neutral helpers every analyzer and rule shares: body hash and similarity, numeric parameter direction, number and string normalization (§6);
- the inline suppression comment (§7);
- hand-written fixtures that prove rules can be built from facts alone (§9).

Rules of thumb behind every choice: **a fact the analyzer isn't sure of is absent or `unknown`, never guessed**, because a guessed fact becomes a false finding. And **facts describe one version**; comparing versions is the matcher's and the rules' job.

## 2. Conventions

| Topic | Rule |
|---|---|
| Names | camelCase properties, camelCase enum values (as Spec 001). |
| Unknown vs absent | Absent means the analyzer didn't produce it (not supported for this language, or not applicable). An explicit `unknown` exists only where "looked and couldn't tell" differs from "didn't look" (`valueOrigin.kind`). Never `""`, `0` or `null` as placeholders. |
| `null` | Writers never write it; readers treat it as absent. |
| Empty and false | An empty list and a `false` flag are never written; absent reads back as empty or `false`. So every flag below (`parameterized`, `partial`, `swallowed`, `inLoop`, `conditional`, `cases`, `literal`, `actedOn`) is `true` or absent. |
| Paths | Repo-relative, `/` separators, as git prints them. |
| Positions | `span { line, column, endLine, endColumn }`, 1-based, columns in UTF-16 code units. The end is **exclusive**: it points one past the last character. Tree-sitter analyzers convert from bytes. |
| Source text | `text` on a fact is the source as written, whitespace runs collapsed to one space; longer than 200 UTF-16 code units, it is cut to its first 200 and a `…` is appended. For messages only; no rule compares it. |
| Order | Deterministic: files by path (ordinal), tests by `span.line`, then `name`, then span end (Spec 012 §8.4), list items that have a `span` by span start, then span end. Lists without one: `parameters` by role in the order §3.3 lists them, then value; `diagnostics` by code, then line, then message, then file; string lists (`concreteClasses`, `suppressions[].rules`) ordinal; `classUnderTest.from` in its fixed order (§3.5). The same input gives byte-identical JSON. |
| Unknown properties | Readers ignore them. |
| Closed and open sets | A **closed** enum (written `a \| b` below without "open set") read with an unknown value is absent. An **open set** (`language`, `framework`, mock `library`, timeout `source`, `matcher`) is a string kept as written, so a value this version doesn't know (`language: go` on an unsupported file) survives a round trip. |

## 3. Model

### 3.1 Change set facts

```
changeSetFacts: factsVersion, files[], diagnostics[]
fileFacts:      path, oldPath?, status, language, old?, new?, diagnostics[]
side:           analysis, notAnalyzedReason?, tests[]
```

- `status`: `added | modified | deleted | renamed` (Spec 011's file status; a copy is `added`, Spec 011 §5).
- `language`: `csharp | java | python | javascript | typescript`. Open set: a new analyzer adds its value.
- `old` is absent for an added file, `new` for a deleted one.
- **`analysis: analyzed | notAnalyzed`**, per side. `notAnalyzedReason`: `parseError | fileCap | tooLarge | unsupportedLanguage | analyzerFailed`. A side that wasn't analyzed has no tests, and **the matcher must not read its tests as deleted or added**: the file's tests are unknown, so no rule fires on them. Each one gives XPD008 (§8).
- `diagnostics` hold analyzer diagnostics for the file (XPD007 from Spec 002, XPD026 for a non-literal fingerprint from Spec 012, XPD008 for a side that wasn't analyzed).
- **Diagnostic JSON**: `Xping.Core/Diagnostics/Diagnostic` written as `{ code, severity, message, file?, line? }`, severity `info | warning | error`. In `fileFacts.diagnostics`, `file` is never written: it is the file's `path`. `changeSetFacts.diagnostics` holds diagnostics not tied to one file, and writes `file` when there is one.

### 3.2 Test facts

One entry per test **declaration** in one version of one file.

| Field | Holds |
|---|---|
| `name` | The canonical name of the method where it is declared: Spec 002 §4 for .NET (`Namespace.Class.Method`, open generics in arity form), Spec 002 §4.5 for other languages (the run name as that language's JUnit reporters print it). The analyzer builds it with `TestNames.Build` or its language's equivalent; nothing here is language-specific. |
| `concreteClasses` | For a test in an abstract or base class: the classes it runs on that are **declared in the same file**, each as the class part of a run name (`Acme.Tests.DerivedA`, `IntTests`; Spec 002 §4.3–§4.4; generic concrete classes are left out, since their run names carry type arguments the analyzer doesn't evaluate, Spec 012 §8.1), without the method. Spec 004's `DeclarationKeys` appends `.<method>` (the analyzer sees one file pair, §4). Absent when there are none. Cross-file resolution belongs to Spec 012's identity scan, which reads every test file; no diff rule needs it. |
| `fingerprint` | The value after Spec 002 §6.1 and §6.2 (`FingerprintMarkers.Resolve`). Absent when missing, blank, in conflict with no native marker, when two native markers disagree, or when a native marker is not a plain literal (Spec 012 §6). |
| `parameterized` | `true` when the test takes cases (theory, `TestCase`, `DataRow`, `parametrize`, `it.each`). Absent otherwise. |
| `framework` | `xunit | nunit | mstest | junit4 | junit5 | pytest | unittest | jest | vitest | mocha`. Open set. |
| `span` | The whole declaration, attributes and marker comments (`xping:fp`, `xping:ignore` in the comment block directly above) included; Spec 012 §8.1 for C#. Findings without an assertion point here (Spec 036). |
| `disabled` | §3.8. Absent for a live test. |
| `skip` | §3.7. Absent when the test isn't skipped. |
| `assertions` | §3.3, in source order. |
| `helperCalls` | §3.3: calls that may assert but whose target isn't in this file. |
| `timeouts` | §3.6. |
| `mocks`, `constructions` | §3.4, §3.5. |
| `classUnderTest` | §3.5. |
| `suppressions` | §7. |
| `body` | `{ hash, tokens }`, §6.1. |

No `attributes` list: no rule reads raw attributes, and the facts each one feeds (framework, skip, timeout, fingerprint) have their own fields. Traits and categories are out of scope (Spec 015).

### 3.3 Assertion

```
assertion: matcher?, level?, subject?, parameters[], expected?, valueOrigin?, site?, span, text
subject:   root, aspect?
parameter: role, value
expected:  fingerprint, literal?, resolved?
site:      swallowed?, inLoop?, viaHelper?
```

- **`matcher`**: the row of the per-library table that recognized it (Spec 013): `<library>:<member or chain>`, e.g. `xunit:Assert.Equal`, `xunit:Assert.Equal(tolerance)`, `fluentassertions:Should().BeApproximately`, `moq:Verify(Times.Exactly)`, `jest:toBe`; a qualifier in parentheses tells apart rows that share a member (Spec 013 §5.4). Spec 065 reports precision per row from it.
- **`level`** (Q9): `trivial | shape | bounded | exact`, ordered, compared only between assertions on the same subject. Spec 013 §7 holds the level rules every language follows (negative checks, `Exception` throws, not-empty and at-least-once spellings). **Absent `matcher` and `level` means unrecognized**: the call looked like an assertion (Spec 013 says when) but no table row matched. It counts for "assertions removed" and is never compared by level.
- **`subject`**: what the assertion checks, so two versions can be compared.
  - `root` is the checked expression, normalized: whitespace and comments removed, `this.`/`self.` dropped, local names **kept** (two versions that rename a local are not comparable; unclear means not comparable).
  - `aspect`: `value | count | throws | calls`. **A count is an aspect of its collection, not a subject of its own**: `Assert.Equal(3, items.Count)`, `items.Length`, `items.Count()`, `Assert.Single(items)`, `Assert.NotEmpty(items)` and `expect(items).toHaveLength(3)` all have root `items`, aspect `count`. So Q9's "count → not empty" compares on one subject.
  - For boolean asserts the root is the compared operand (`Assert.True(fee > 0)` → `fee`), and a numeric literal on the other side becomes a bound parameter: `>`/`>=` a `lowerBound`, `<`/`<=` an `upperBound` (the operand order is normalized, so `0 < fee` is the same). A `>` ↔ `>=` change alone is not recorded. For `throws` it is the throwing call (`sut.Pay()`). For `calls` (mock verification) it is `<mock variable>.<member>` (`gateway.Send`).
  - Rules compare `root` only, ordinal: two assertions are comparable when their roots are equal. `aspect` is for messages ("count check on `items`"), and XP001 uses it to pick which assertions on one root to compare (Spec 028 §7).
  - Absent when the analyzer can't tell; such an assertion still counts.
- **`parameters`**: numeric parameters as JSON numbers, with a `role` that says which way is looser (§6.2): `tolerance` (`BeApproximately(x, 0.5)`, `Assert.Equal(a, b, tolerance: 0.001)`), `precision` (decimal places), `exactCount` (`Times.Exactly(2)`, `Times.Once` = 1), `minCount` (`Times.AtLeast(n)`, `AtLeastOnce` = 1), `maxCount`, `lowerBound`, `upperBound` (`Assert.InRange(x, 1, 10)`, `toBeGreaterThan(0)`, the boolean comparisons above).
- **`expected`**: the expected value, for XP009 (Q17). `fingerprint` is the normalized expression: numeric literals through §6.3; string and char literals by their **decoded value** in one canonical form (§6.4), so `'abc'`, `"abc"` and `@"abc"` agree; any other expression as its tokens, comments and whitespace dropped, **local names kept** (as in `subject.root`), joined with one space. Not the body's `$` placeholders: an unrelated local added elsewhere in the test must not change it. `literal` is `true` when the expression is a single literal (XP009 shows old and new values only then). `resolved`: when the expression is a simple name or `T.N` that the language's constant lookup folds to one literal (C#: Spec 014 §5.2's, written by Spec 014 §8.5), that literal normalized as above; absent otherwise, and always on a setup's `returns` (§3.4). It lets XP009 see `var want = 42.50m;` become `40.00m` while `fingerprint` stays `want` (Spec 085 §5.2). An analyzer without the lookup leaves it absent. The raw text for messages is the assertion's `text`. Absent when the matcher has no expected argument.
- **`valueOrigin`** (Q10), where the subject's value comes from, inside the test method and the same-file helpers it calls, one level (Spec 016 §3, §8):
  - `{ kind: mockReturn, mock }`: a member of the mock held in variable `mock` that the test configures with a setup (§3.4);
  - `{ kind: realCall }`: a call or construction whose value isn't traced to a mock's handle or setup (a mock passed in as a dependency doesn't count);
  - `{ kind: literal }`;
  - `{ kind: unknown }`: looked, couldn't tell.
  - Absent: not computed (an analyzer without Spec 016's data flow), and always for an assertion without a subject or with aspect `throws` or `calls` (Spec 016 §8.1). An analyzer with the data flow writes one for every `value` and `count` subject.
- **`site`** (absent when none of these apply):
  - `swallowed: true` when a `catch` around it catches the assertion's exception (or everything) and doesn't rethrow. A weakening in itself (XP001).
  - `inLoop: true` inside a loop. Counted once.
  - `viaHelper`: the name of a helper method in the same file that holds this assertion. A helper's assertions appear **once per call site** in the calling test, each with `viaHelper`, so moving assertions into a helper (Spec 028) keeps the count. Their `subject`, `expected` and parameters are written in the caller's terms: each helper parameter is replaced by the call's argument (Spec 013 §12.2).
- **`helperCalls[] { name, span }`**: calls from the test to a method **not declared in this file** whose name marks it as a possible assertion helper (Spec 013 owns the list per language; for C#, §12.3 there: a name starting with the word `Assert`, `Verify`, `Expect`, `Check`, `Ensure` or `Should`), and calls to a helper **in this file** that may assert but that the analyzer doesn't follow (deeper than one level, or one of several overloads; Spec 013 §12.1). The analyzer doesn't look into them (§4). A new helper call on the new side tells XP001 that missing assertions may have moved there: the rule treats the count as unknown and doesn't report "assertions removed" (Spec 028).

### 3.4 Mocks

```
mock:  variable, library, type, partial?, setups[], span, text
setup: member, returns?, span
```

- One entry per mock the test creates and holds in a variable (an inline mock with no variable is not written, Spec 016 §5.1), and per mock held in a member or parameter the test uses, read from its declaration only (Spec 016 §5.3). `variable` is the local, member or parameter name.
- `library`: `moq | nsubstitute | fakeiteasy | jest | unittest.mock | mockito`. Open set.
- `type`: the mocked type as written, namespace and `global::` dropped, generic arguments kept (`IFeeCalculator`, `IRepository<Order>`). Matching against a construction is exact, with an optional `I` prefix, never a substring: `TypeNames.Matches` (Q10, Spec 016 §9.5).
- `partial: true` for `CallBase = true`, `Substitute.ForPartsOf<T>()`, `jest.spyOn` on a real object.
- `setups[].member`: the configured member (`Calculate`). A setup that makes the member run the real code (Moq `.CallBase()`) is not a setup; it makes the mock `partial`. `returns`: the configured return as an `expected` object (§3.3), absent when it isn't configured or can't be read.

### 3.5 Constructions and class under test

```
construction:   type, variable?, via, actedOn?, span
classUnderTest: type, confidence, from[]
```

- `via`: `new` (`new FeeCalculator(...)`), `factory` (`fixture.Create<FeeCalculator>()`) or `declared` (a local, parameter or member named like the system under test, `_sut`, with a declared type; Spec 016 §7.3). `variable` is the variable that holds it, when there is one. Constructions held in members the test uses count, as mocks do.
- `actedOn: true` when an acting call of the test (Spec 016 §9.3) runs on this construction. Written by analyzers that compute acting calls (C#, Spec 016); others leave it absent, even where their `classUnderTest.from` has `actingCall`. XP004's "real replaced by mock" counts only such a construction (Spec 031 §5.1); one that is only passed into another is a dependency.
- `classUnderTest` is the weak guess of Q10: `confidence` `high | medium | low`, `from` a subset of `name | construction | actingCall`, in that order. Absent when there is no guess. The rules (candidates, acting calls, ties) are Spec 016 §9. XP004's high-confidence signals never need it (Spec 031); Spec 018 uses it for the "class under test changed" flag.

### 3.6 Timeouts

```
timeout: source, value, subject?, span, text
value:   { kind: declared, ms } | { kind: infinite } | { kind: unresolved }
```

- `source`: `frameworkAttribute | cancellationToken | waitAsync | wait | delayRace | elapsedAssertion | polling`. Open set. `wait` is a blocking wait with a limit (`WaitOne(1000)`), `polling` a retry limit (NUnit `.After`); Spec 014 owns the C# patterns.
- `subject`: for an `elapsedAssertion` read from an assertion's upper bound, the elapsed operand's root (normalized as an assertion's `subject.root`), so XP001 can leave that bound to XP002 (Spec 014 §8.4). Absent otherwise.
- `ms` is a JSON number of milliseconds (`TimeSpan.FromSeconds(2)` → `2000`).
- `infinite`: the code sets an explicit unbounded limit. Which values mean that depends on the API (`Timeout.Infinite` to a `CancellationTokenSource`, `Timeout = 0` on xUnit's `Fact`); Spec 014 §5.4 has the C# rules.
- `unresolved`: a limit is set but its value couldn't be folded (a constant from another file, config). XP002 never compares it.
- **No timeout is an empty list.** "Timeout removed" is the rule's view: old version has one, new has none. That settles Spec 014's open question.

### 3.7 Skip

```
skip: how?, conditional?, cases?, reason?, span
```

`how` is optional only so that a value this version doesn't know reads as absent (§5) while the test stays skipped; writers always write it. The same holds for `disabled.how` (§3.8) and `subject.aspect` (§3.3).

- `how`: `attribute` (`[Fact(Skip = …)]`, `[Ignore]`, `@Disabled`, `pytest.mark.skip`, `it.skip`), `explicit` (NUnit `[Explicit]`, xUnit v3 `Explicit = true`), `runtime` (`Assert.Skip`, `pytest.skip()`), `inconclusive` (`Assert.Inconclusive`).
- `conditional: true` when it depends on a condition (`SkipWhen`, `skipif`, `Assume`, a skip call under an `if`).
- `cases: true` when only some cases of a parameterized test are skipped (a skip on a data attribute: `[InlineData(…, Skip = …)]`, `[TestCase(…, Ignore = …)]`, `pytest.param(…, marks=skip)`). Written only when no skip applies to the whole test.
- `reason`: verbatim, untrimmed except for the language's own quoting. XP003 matches flakiness keywords in it (Q28).
- One `skip` per test. When several apply, the analyzer writes one: whole-test unconditional first, then whole-test conditional, then case skips; source order within each (Spec 015 §8).

### 3.8 Disabled tests

A test that stopped being a test but is still in the file. It has `disabled { how? }`, `name`, `span`, and the facts that help pair and suppress it when the analyzer can read them: `fingerprint`, `suppressions`, `body` (Spec 015 §10.1). No other field: empty lists are absent (§2), so a disabled test's missing assertions would read as "none". **Only XP003 reads a disabled test**; every other rule ignores every disabled test, paired or not (no XP008 for a commented-out WIP test). A disabled declaration with the same `name` as a live test on the same side is not written.

| `how` | When |
|---|---|
| `commentedOut` | A comment block that parses as a test declaration. |
| `preprocessor` | A test declaration inside a region whose condition is false under every symbol assignment (`#if false`, `#if A && !A`; Spec 012 §3.2). |
| `attributeRemoved` | The method is still there without its test attribute, and the **old side** of the same file had it as a test with the same `name`. Also a test whose class lost a marker the framework needs to run it (MSTest's `[TestClass]`; Spec 015 §10.4). |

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

- **One file pair per call**, so the caller can run files in parallel and time each one. The change set applies the file cap (Q24, Spec 011 §7.3) through `Omitted`. The caller assembles `ChangeSetFacts` and orders it (§2).
- `SourceFilePair` is defined here so analyzers can be built before the change set exists. Spec 011 produces it from its change set; it may add fields, not remove these. Spec 011 §5 adds `bool SameContent` (both blob ids equal; a working-tree head's id is computed from the disk bytes, Spec 011 §5), and §7.2 adds `ContentOmitted? Omitted` (`notNeeded | binary | tooLarge | fileCap`) and `OmittedSides` (`old | new | both`): the omitted side's text is `null` and `Status` says which sides exist. `StaticAnalysis.ForOmitted`, which `Run` calls first, makes the omitted side(s) `notAnalyzed` (`tooLarge` → `tooLarge`, `fileCap` → `fileCap`, `binary` → `parseError`, `notNeeded` → `unsupportedLanguage`).
- An analyzer that throws for one file: the caller records that side as `notAnalyzed`/`analyzerFailed` with XPD008 and goes on (as Spec 018 isolates rules). The exception is an `OperationCanceledException` for the caller's own token: it propagates and the run stops. `StaticAnalysis.Run(analyzer, file, token)` does exactly this, so every caller isolates files the same way; `StaticAnalysis.NotAnalyzed(file, reason)` builds a file whose sides weren't analyzed (no old side for an added file, no new side for a deleted one), with one XPD008 per side.
- Analyzers receive test files only (Spec 011 classifies). Production files are never analyzed.

## 5. JSON form and version

- `factsVersion` is an integer, `1`. **Internal**: no file in `schema/`, no compatibility promise. Any change that renames, removes or changes the meaning of a field bumps it and regenerates every fixture in the same PR. Adding an optional field doesn't. Neither does making a field's meaning precise before any analyzer writes it: until then the only files are the hand-written fixtures, corrected in the same change (Spec 016 §13).
- `FactsJson` (System.Text.Json) reads and writes the form of §2, in canonical form: fixed property order (the order this spec lists them), no nulls, no empty lists or `false`, the §2 ordering, two-space indent, `\n` line ends and a trailing newline, and no `\uXXXX` escaping of printable characters in the Basic Multilingual Plane (facts quote source). A character outside it (an emoji) is written as an escaped surrogate pair (`\uD83C\uDF89` for 🎉, uppercase hex), as System.Text.Json's encoders do; that is still deterministic. A file whose `factsVersion` isn't the current one is refused with a `NotSupportedException` naming both versions (tooling, not users, reads these files). The writer refuses a `notAnalyzed` side with tests; the reader drops them.
- **An unknown closed enum value** (§2) is dropped from where it is optional (`level`, `notAnalyzedReason`, `subject.aspect`, `skip.how`, `disabled.how`, an item of `classUnderTest.from`). Where the value is required, what happens to its owner is chosen so no rule fires on a guess: an unknown `analysis` reads as `notAnalyzed` (its tests are dropped); an unknown timeout value `kind` reads as `unresolved` (dropping the timeout would read as "timeout removed"); a file with an unknown `status`, a parameter with an unknown `role`, a construction with an unknown `via`, a diagnostic with an unknown `severity` are dropped; a `valueOrigin` with an unknown `kind` and a `classUnderTest` with an unknown `confidence` are absent.
- Facts **never leave the machine** on their own: history doesn't store them (Spec 006), batch mode writes them locally (Spec 027). Reporters may quote `text` and `reason` in PR comments; that is the repo's own source, posted on its own PR, escaped by the reporter (Spec 030).

## 6. Shared helpers (`Xping.Core/Facts`)

### 6.1 Body tokens, hash and similarity (Q11)

**Tokens** (the analyzer produces them): the test's body only, from its opening to its closing delimiter (`{ … }`, an expression body, a Python block). Signature, attributes, decorators and marker comments are not in it, so adding a fingerprint or renaming the test doesn't change it. Comments and whitespace dropped. Type names, member names, keywords, punctuation and literals kept as written. **Every local and every parameter of the test** becomes the one token `$`, so renaming a local doesn't change the body, and adding one doesn't shift the tokens around it (numbering by first appearance would change every later shingle). A disabled test (§3.8) gets the tokens of its commented or compiled-out body.

**`BodyHash.Of(tokens)`**: SHA-256 over the UTF-8 of the tokens, each written `<length in UTF-16 code units>:<token>` so no token runs into the next; first 16 lowercase hex characters (as Spec 001's signature). Equal hash means equal body.

**`BodySimilarity.Score(a, b)`**: Dice score of the **sets** of 4-token shingles (overlapping runs of four consecutive tokens): `2·|A∩B| / (|A| + |B|)`, from 0 to 1. A body of 1–3 tokens is one shingle of all its tokens. A body with no tokens scores 0 against anything (nothing to pair on). Symmetric. Spec 017 owns the thresholds (0.8, 0.1 lead).

**`BodySimilarity.Containment(a, b)`** and **`BodySimilarity.Coverage(a, bs)`** (added by Spec 017 for split and merge, §2 and §13 there, with an exact-fraction form of all three for its threshold checks): `|A∩B| / |A|`, and `|A ∩ ⋃Bᵢ| / |A|` over the same shingle sets; 0 when `a` has no tokens. Not symmetric.

### 6.2 Numeric parameter direction

`NumericParameters.Compare(role, oldValue, newValue)` returns a `direction` (`same | looser | tighter | changed`) and, where it is meaningful, a `ratio`: how many times looser the new value is. XP001 compares ratios the same way XP002 does.

1. Equal values are `same`, ratio 1, checked first (`0` → `0` is `same`).
2. Otherwise, by role:

| Role | Looser when | Ratio |
|---|---|---|
| `tolerance`, `maxCount` | larger | `new / old` |
| `minCount` | smaller | `old / new` |
| `precision` (decimal places) | smaller | `10^(old − new)` |
| `lowerBound` | smaller | none |
| `upperBound` | larger | none |
| `exactCount` | — | none; direction `changed`: a different exact count is a changed expectation (XP009), not a looser one |

- Bounds have no ratio: they can be zero or negative, and `fee > 100` → `fee > 0` isn't "N times" anything. The rule reports the direction and both values.
- A ratio whose denominator is zero (tolerance `0` → `0.5`, `minCount` `1` → `0`) is absent; the direction is still `looser`. The rule says "was exact" instead of a number.
- Example: tolerance 0.001 → 0.5 is `looser`, ratio 500.
- A `tighter` value gets the same ratio formula, so it is below 1 (tolerance 0.5 → 0.25: ratio 0.5).

### 6.3 Number normalization

`ExpectedValues.Number(string digits)` canonicalizes a numeric literal **after** the analyzer drops its language suffix (`m`, `d`, `f`, `L`, `n`, `u`): digit separators (`_`) removed, a leading `+` dropped, hex/binary converted to decimal, trailing fractional zeros and a trailing `.` removed, exponent folded (`1e3` → `1000`, `1.5e-2` → `0.015`), `-0` → `0`, leading integer zeros dropped. The arithmetic is exact (big integers, no floating point). A folded form longer than 40 characters stays as `<integer>e<exponent>` with trailing zeros moved into the exponent (`1e300`). `42.50m` and `42.5` both become `42.5`. Text that isn't a number is returned unchanged.

### 6.4 String normalization

`ExpectedValues.String(string decoded)` and `ExpectedValues.Char(string decoded)` write a literal's **decoded** value (the analyzer undoes its language's quoting, verbatim and raw strings, escapes and implicit concatenation of adjacent literals) in one form: `"…"` for strings, `'…'` for chars, with `\` and the quote escaped and control characters as `\n`, `\r`, `\t`, `\uxxxx` in lowercase hex (Spec 002 §5.2's quoting). One implementation: `CaseIds`' private quoting moves to a public `QuotedText.Append(StringBuilder, string, char quote)` in `Xping.Session/Identity`, and both `CaseIds` and `ExpectedValues` call it, so the two forms can't drift. Python and JavaScript have no char type: their one-character strings are strings. A literal the analyzer can't decode (an interpolated string with holes) is not a literal: it falls back to tokens (§3.3).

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
- `InlineSuppressions.Parse(string commentText)` is the one parser. Like `FingerprintMarkers.ParseComment` (Spec 002 §6.2) it takes the whole comment, delimiter included (`// xping:ignore …`), and accepts the same line comment starts (`//`, `#`, `--`). It returns an `InlineSuppression(Rules, Reason)` (rules as written, reason trimmed, null when empty), or null when the comment isn't a suppression; a malformed rule ID (`XP1`, `all`) makes the comment not a suppression. Which comments sit above or inside a test is each analyzer's job.
- A deleted test has no new version to carry a comment: suppressing XP003 for a deletion goes in `.xping.yml` (Spec 005). Findings not tied to a test (XP010) likewise.

## 8. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD008 | `FileNotAnalyzed` | warning | One side of a test file wasn't analyzed (§3.1). Names the file, the side and the reason. Its tests get no findings. |

Added to `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md`. XPD005–XPD007 belong to Spec 002; the non-literal fingerprint diagnostic is XPD026, Spec 012's.

## 9. Fixtures (`samples/facts/`)

Each fixture is a folder with the source it describes and `facts.json`, one `changeSetFacts`. A one-file fixture has `old.<ext>` and/or `new.<ext>` (only one for an added or deleted file); a several-file fixture has a subfolder per file, named after the file's name without its extension (`helper-moved/AssertionHelpers/new.cs`). A side that is `notAnalyzed` for a reason other than `parseError` needs no source; no other file may sit in a fixture.

What the hand-written spans cover, for Specs 012–016 to keep or correct: a test, from its first attribute or marker comment to its closing `}` (a call-based test such as Jest's `it(…)`, to its `;`); an assertion, a helper call, a timeout, a mock, a setup and a construction, the expression alone, without a statement's `;`; a skip, the attribute (without `[]`), the skip call or `it.skip`; a suppression, the comment. Body tokens are those between the body's delimiters, the delimiters excluded. A Jest test's `name` is jest-junit's default, the `describe` titles and the test's title joined by spaces (`Cart totals sums the item prices`); Spec 074 confirms it against real reports. Written by hand now; Specs 012–016 and 074 use them as golden outputs and correct them where the hand-written facts were wrong (code that diverges updates the fixture and this spec, AGENTS.md).

| Folder | Shows | Read by |
|---|---|---|
| `problem1-timeout` | Pre-spec §4 Problem 1: `OrderService_ProcessesBatch_Under250ms`, `CancellationTokenSource(250ms)` → `2s`. | 029 |
| `problem2-hollowed` | Problem 2: three assertions removed from one test; another test skipped with reason "flaky"; `FeeCalculator` constructed in old, `Mock<IFeeCalculator>` in new, with `fee` traced to the mock's setup. | 028, 030, 031 |
| `q9-exact-to-positive` | `Assert.Equal(42.50m, fee)` → `Assert.True(fee > 0)`: root `fee`, `exact` → lower. | 028 |
| `q9-count-to-not-empty` | `Assert.Equal(3, items.Count)` → `Assert.NotEmpty(items)`: root `items`, aspect `count`, `exact` → `shape`. | 028 |
| `q9-throws-to-throwsany` | `Assert.Throws<InvalidOperationException>(…)` → `Assert.ThrowsAny<Exception>(…)`: aspect `throws`, `exact` → `shape`. | 028 |
| `q9-tolerance` | `BeApproximately(x, 0.001)` → `0.5`: `tolerance` 500× looser. | 028 |
| `bound-loosened` | `Assert.True(fee > 100)` → `Assert.True(fee > 0)`; `Assert.InRange(x, 1, 10)` → `InRange(x, 0, 1000)`: same root and level, `lowerBound`/`upperBound` looser. | 028 |
| `helper-moved` | Three assertions moved from the test into `AssertionHelpers.AssertRefund(…)` in another file: no assertions left, one `helperCalls` entry. | 028 |
| `q17-expected-changed` | `Assert.Equal(42.50m, fee)` → `Assert.Equal(40.00m, fee)`: same level, `expected.fingerprint` `42.5` → `40`, both literal. | 085 |
| `expectation-unchanged` | Must not fire XP009: a string expectation whose quoting changed (`"a\\b"` → `@"a\b"`), and `Assert.Equal(want, fee)` with an unrelated local added earlier in the test. Same `expected.fingerprint` on both sides. | 085 |
| `expected-local-changed` | Must fire XP009: `var want = 42.50m; … Assert.Equal(want, fee)` → `40.00m` (`fingerprint` `want` on both sides, `resolved` `42.5` → `40`); a `private const string Currency = "EUR"` → `"USD"` used as `Assert.Equal(Currency, invoice.Currency)` (`resolved` `"EUR"` → `"USD"`). | 085 |
| `equal-strength-rewrite` | `Assert.Equal(42.50m, fee)` → `fee.Should().Be(42.50m)`: same root, level and expected fingerprint. Must not fire. | 028 |
| `q10-dependency-mocked` | `FeeCalculatorTests` mocking `IFeeCalculatorRepository`; a partial mock of `FeeCalculator`. | 031 |
| `renamed-reformatted` | A test renamed and reformatted, a local renamed, same body hash. A second test renamed with one local added at its top: different hash, only the shingles around the new line change. | 017 |
| `disabled` | One test commented out, one under `#if false`, one with its `[Fact]` removed. | 030 |
| `suppressed` | An `xping:ignore` above one test and inside another; one without a reason. | 019 |
| `not-analyzed` | A modified file whose new side doesn't parse: `notAnalyzed`, `parseError`, XPD008, no tests on that side. | 017 |
| `catalog` | No reader: several small files (one per subfolder) so every closed enum value has a fixture: added, deleted and renamed files; every `notAnalyzedReason`; `infinite` and `unresolved` timeouts, and an `elapsedAssertion` timeout with `subject` (Spec 014 §12.2); every skip `how`; a case skip (`cases`); every parameter role; every `valueOrigin.kind`; `via: factory` and `declared` (Spec 016 §11.2); every `confidence`; `swallowed`, `inLoop`, `viaHelper`; `concreteClasses`; an `other` file (Spec 011 §6.1) kept as `unsupportedLanguage`. | — |
| `jest-weakened` | **The non-C# review** (breakdown risk): a Jest file, nested `describe`, `// xping:fp` marker, `expect(total).toBe(42)` → `expect(total).toBeDefined()`, `expect(items).toHaveLength(3)` → `expect(items.length).toBeGreaterThan(0)`, an `it.skip`. | 028, 030, 074 |

Pre-spec Problem 3 (flaky or broken) has no facts fixture: it is decided from results and history, not source.

## 10. Tests (`Xping.Core.Tests`)

- `FactsRoundTripLosslessly` / `EveryFixtureReadsAndWritesBackByteForByte` (canonical form, §5)
- `AnotherFactsVersionIsRefused`
- `NullsAndPlaceholdersAreNeverWritten`
- `ListsWithoutASpanHaveAFixedOrder` (parameters, diagnostics, string lists written in shuffled order come out the same)
- `ANotAnalyzedSideHasNoTests`
- `TheFixturesUseEveryField`: every property and every **closed** enum value of the model appears in at least one fixture, so a field added without a fixture fails the build. Open-set values (§2) are not enumerated. Two exceptions, both covered by the in-test documents: `changeSetFacts.diagnostics` (no diagnostic is tied to the change set rather than one file yet) and the diagnostic `severity` values (analyzers report warnings only).
- `EveryFixtureTheSpecListsExists`: the folders of `samples/facts/` are exactly §9's.
- `AnOpenSetValueSurvivesARoundTrip` (`language: go`) / `AnUnknownClosedEnumValueReadsAsAbsent`
- `CancellationStopsTheRunInsteadOfFailingAFile`
- `EveryFixtureMatchesItsSource`: each fixture's spans fall inside its source files and each `text` is the source at that span after §2's collapsing and cut; each suppression's span parses to its `rules` and `reason`; each `body.hash` is `BodyHash.Of` its tokens; every source file in the folder is one a side reads
- `IdenticalBodiesHashAlike` / `TokenBoundariesChangeTheHash` (`["ab","c"]` vs `["a","bc"]`)
- `IdenticalTokensScoreOne` / `ShinglesAreRunsOfFour` / `AShortBodyIsOneShingle` / `AnEmptyBodyScoresZero` / `TheScoreIsSymmetric` / `RepeatedShinglesCountOnce`
- `DirectionFollowsTheRole` (every row of §6.2; tolerance 0.001 → 0.5 is looser, ratio 500) / `AnUnchangedValueIsSameEvenAtZero` (tolerance and `minCount` 0 → 0) / `ALoosenedZeroToleranceHasNoRatio` / `BoundsHaveADirectionButNoRatio` / `AChangedExactCountIsChangedNotLooser`
- `StringsNormalizeByValue` (`"a\\b"` = `@"a\b"`, `'abc'` = `"abc"` for Python and JS, adjacent literals joined; an escaped quote and a control character) / `ACharIsNotAString` (C# `'a'` ≠ `"a"`)
- `NumbersNormalize` (`42.50` = `42.5`, `1_000` = `1000`, `0x10` = `16`, `+1` = `1`, `-0` = `0`, `1e3` = `1000`, `abc` unchanged)
- `ASuppressionCommentIsReadInEveryCommentStyle` / `ASuppressionCanNameSeveralRules` / `ASuppressionWithoutAReasonIsReadWithoutOne` / `XpingDashIgnoreIsNotASuppression` / `ABlockCommentIsNotASuppression`
- Per fixture, that it encodes what its reader needs (a check on the JSON, no rule involved): `TheQ9FixturesShowALevelDropOnOneRoot`, `TheToleranceFixtureIs500TimesLooser`, `TheExpectationFixtureKeepsTheLevelAndChangesTheFingerprint`, `TheEqualStrengthRewriteKeepsRootLevelAndExpectation`, `TheUnchangedExpectationsKeepTheirFingerprint`, `TheLocalExpectationFixtureKeepsTheFingerprintAndChangesResolved` (Spec 085), `TheBoundFixtureIsLooserOnTheSameRoot`, `TheHelperFixtureRecordsTheHelperCall`, `TheProblem2FixtureHasAllThreeSignals`, `TheRenamedFixtureKeepsItsBodyHash`, `TheJestFixtureNeedsNoNewConcepts` (it reads with the model as is), `TheProblem1FixtureLoosensTheTimeoutEightTimes`, `TheQ10FixtureMocksADependencyAndPartlyMocksTheClass`, `TheDisabledFixtureHasEveryWayToDisableATest`, `TheSuppressedFixtureHasASuppressionAboveInsideAndWithoutAReason`, `TheNotAnalyzedFixtureHasNoTestsOnItsNewSide`
- The existing diagnostics sync tests cover XPD008.

## 11. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Facts` | New: the model of §3 (`ChangeSetFacts`, `FileFacts`, `FactsSide`, `TestFacts`, `AssertionFact`, …), `Span` (§2; Spec 004's locations and `FingerprintUse` use it), `IStaticAnalyzer`, `SourceFilePair`, `FileChangeStatus`, `StaticAnalysis` (§4), `FactsJson`, `BodyHash`, `BodySimilarity`, `NumericParameters`, `ExpectedValues`, `InlineSuppressions`. |
| `Xping.Core/Diagnostics` | XPD008; `docs/reference/diagnostics.md`. |
| `Xping.Session/Identity` | `QuotedText`, taken out of `CaseIds` (§6.4). No behaviour change; the `CaseIds` tests cover it. |
| `Xping.Analyzers.CSharp`, `.TreeSitter` | The static stub classes become sealed classes implementing `IStaticAnalyzer`, `Languages` `["csharp"]` and `[]`, returning `notAnalyzed`/`unsupportedLanguage` until Specs 012 and 072–074 land. `FileExtensions` is deleted: mapping extensions to languages is Spec 011's. Their tests change to match. |
| `samples/facts/` | §9; `samples/README.md` lists them. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Any extraction (Specs 012–016, 072–074); the assertion tables (Spec 013).
- Pairing old and new tests and the thresholds (Spec 017).
- The change set and file classification (Spec 011), beyond `SourceFilePair`.
- What a suppression does in policy (Spec 019).

## 12. Open questions and risks

- **Hand-written facts may not match what an analyzer can produce.** Spans, subjects and tokens written by hand are a guess at Spec 013–016 output. Those specs correct the fixtures (Spec 013 §14.2 and Spec 016 §11.2 list their corrections; the Jest fixture's not-empty check is Spec 074's); a correction that changes a field's meaning bumps `factsVersion`, unless no analyzer has written that field yet (§5).
- **Subject roots keep local names**, so a refactor that renames the asserted local makes the old and new assertions not comparable; XP001 falls back to counting (Spec 028). Chosen over normalizing locals in roots, which would compare `a` in one test with `b` in another.
- **Helper calls are found by name** (§3.3). A cross-file helper with another name (`AssertRefund` vs `RefundLooksRight`) still reads as "assertions removed". The analyzer sees one file pair, so following calls into other files would mean a repo-wide index; Spec 013 can widen the name list instead.
- **The count aspect is a fixed list** (`Count`, `Length`, `Count()`, `LongCount()`, `length`, `len(x)`, `size()`): a custom collection property isn't folded and stays its own root. Spec 013 owns the list per language.
- **Type names without namespaces** (§3.4): two `FeeCalculator` types in different namespaces look alike. Accepted until Spec 071 (semantic types).
- **One non-C# fixture (Jest) is the whole review** against tree-sitter languages. Pytest fixtures (dependency injection by parameter name) and Java's AssertJ chains aren't covered; Specs 072 and 073 may add optional fields.

## 13. Implementation phases

Built on `feat/spec-003-static-test-facts` off `main`, one branch per phase (`phase/spec-003-static-test-facts/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow). No code depends on Spec 002's implementation: identity arrives as strings.

| Phase | Branch suffix | Covers | Tests from §10 | Depends on |
|---|---|---|---|---|
| 1. Model and helpers | `1-model` | §2–§8: the model, `IStaticAnalyzer`, `SourceFilePair`, `FactsJson`, the §6 helpers, `InlineSuppressions`, XPD008; the analyzer stubs. | Round-trip (on in-test documents), version, nulls, order, open sets, cancellation, not-analyzed, hash, similarity, direction, numbers, strings, suppressions, diagnostics sync. | — |
| 2. Fixtures | `2-fixtures` | §9: every folder in `samples/facts/` with sources and facts. | `EveryFixtureReadsAndWritesBackByteForByte`, `TheFixturesUseEveryField`, `EveryFixtureMatchesItsSource`, the per-fixture checks. | 1 |

Phase 2 carries the most risk: the fixtures are the contract the rule specs build against, so review them as closely as the model.
