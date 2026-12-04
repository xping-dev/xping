---
spec: "017"
status: in-progress
depends_on: ["003", "004", "011"]
---

# Spec 017: Test Change Matcher

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-017-test-change-matcher) (pre-spec §7, §11.2; Q11, Q17). This file says exactly what to build.
> Contract: `TestChangeMatcher` in `Xping.Core/Matching` and the rule-facing `TestChange` of Spec 004 §7.1, which this spec reshapes (§9). Project: `Xping.Core`, plus one diagnostic code. Internal: no public schema.
> No Roslyn. The matcher reads Spec 003 facts only, so Spec 009 (Roslyn spike) doesn't affect it. Its performance targets (§8) are provisional until Spec 038's benchmark.

## 1. Summary

Diff rules compare the old and new version of a test. Before they can, something must say which old test became which new one. If it says nothing, a renamed test reads as one test deleted and one added: XP003 fires on the "deletion", and XP001 never sees the assertions the rename dropped.

This spec builds that step. It takes the change set's facts (Spec 003 §3.1) and returns one `TestChange` per test (Spec 004 §7.1):

- which old and new tests are one test, by fingerprint, then name, then body (§4);
- when one test became several, or several became one (§5);
- what kind of change each pair is (§6);
- what the matcher must not report, because it can't see enough (§3).

Rules of thumb: **a wrong pair is worse than no pair**. A wrong pair compares two different tests, and XP001 or XP007 fires on the difference. No pair at worst gives a "deleted" finding a reviewer can dismiss. And **every score is in the output**, so Spec 065 can tune the thresholds from labelled pairs (Q11).

## 2. Conventions

As Spec 003 §2 and Spec 004 §2. Also:

| Term | Meaning |
|---|---|
| Test | One test declaration on one side of one file (Spec 003 §3.2): live or disabled (§3.8 there). |
| Old, new | A test on the base side, a test on the head side. |
| Pair | One old and one new test the matcher says are the same test. |
| Same file | Both tests come from the same `FileFacts` (one file pair). Not a comparison of `TestVersion.Path`, which is the old path on base: a test in a renamed file (Spec 011 §5) stays in the same file. |
| Shingles | `S(t)`: the shingle set of a test's `body.tokens` exactly as Spec 003 §6.1 builds it: runs of four tokens, and a body of 1–3 tokens is one shingle of all its tokens. Empty when the test has no body or no tokens. |
| Dice | `BodySimilarity.Score`: `2·|S(a)∩S(b)| / (|S(a)|+|S(b)|)`. 0 when either set is empty. |
| Containment | `cont(a in b) = |S(a)∩S(b)| / |S(a)|`: how much of `a` is in `b`. 0 when `S(a)` is empty. Not symmetric. |
| Coverage | `cov(a by B) = |S(a) ∩ ⋃S(b)| / |S(a)|` for a set `B` of tests: how much of `a` the tests in `B` hold together. 0 when `S(a)` is empty. |

**Scores are exact fractions.** Every score above is a ratio of two integers. The matcher compares scores and leads as fractions (cross-multiplying in 64-bit integers), never as doubles. With doubles, `0.9 − 0.8` is just under `0.1`, and a pair exactly at the lead threshold would flip. The model exposes the score as a `double` for output only.

**Constants** (`TestChangeMatcher.Thresholds`, code constants, not `.xping.yml`, Q11 and Spec 005):

| Name | Value | Used for |
|---|---|---|
| `PairScore` | 4/5 (0.8) | Dice for a body pair (§4.3); containment and coverage for split and merge (§5). |
| `Lead` | 1/10 (0.1) | The margin over the runner-up (§4.3, §5). |
| `MaxCandidatePairs` | 1 000 000 | Scored candidate pairs per language (§8). |

`PairScore` and `Lead` are stored as integer ratios, never as doubles, so a score of exactly 4/5 passes. They are Q11's. The dataset study (Spec 065) tunes them. Split and merge reuse them, so there are only two numbers to tune.

## 3. Input and what is left out

```csharp
public static class TestChangeMatcher
{
    // Pure and deterministic: no IO, no clock. Exceptions mean bugs or cancellation.
    public static TestMatch Match(ChangeSetFacts facts, CancellationToken cancellationToken);
}
```

The input is the facts of every changed test file (Spec 003 §3.1). Unchanged files are not in the change set, so their tests are not seen. That is enough: a test that moves always changes the file it moves into.

Before matching, per language (`FileFacts.Language`):

1. **Unanalyzed files are dropped.** A file with a `notAnalyzed` side contributes no test from either side (Spec 004 §7.1). Its tests are unknown, and XPD008 already says so.
2. **The same-language guard.** A language with a `notAnalyzed` **head** side in any file reports no `deleted` change: an old test may have moved into that file. A language with a `notAnalyzed` **base** side reports no `added` change. Those tests still pair by fingerprint and name (§4.1, §4.2; rule 4 skips the rest); only the unpaired result is not reported. A test can't move across languages, so an unparsable Python file doesn't hide a C# deletion.
3. **Languages never mix.** Pairing, split and merge compare tests of one language only.
4. **No body pairing next to an unanalyzed file.** A language with a `notAnalyzed` side in any file skips §4.3 and §5: a test's real counterpart may sit in that file, where it can't compete as a runner-up, so a body pair could join two different tests. Fingerprint and name pairs (§4.1, §4.2) still hold, and the cap (§8) isn't counted, since nothing is scored. The cost is a split missed in such a PR (§15).

## 4. Pairing

Three stages, in this order. Each stage sees only the tests earlier stages left unpaired. Disabled tests take part like live ones (Spec 015 §10.1 gives them a fingerprint, a name and a body).

### 4.1 By fingerprint

For each fingerprint value, take the unpaired old tests and the unpaired new tests that carry it. When there is **exactly one of each**, they are a pair. Any other count (a copied fingerprint on either side) pairs nothing here; those tests go on to §4.2.

A fingerprint is the test's identity (pre-spec §7), so this needs no other check: the name, the file and the body may all differ. That is how a rename or move with its fingerprint kept costs no heuristics.

### 4.2 By name

Steps 1–3 run for each `name`, on the unpaired old and new tests with that name. Step 4 is a separate pass after steps 1–3 have run for every name.

1. **Same file, one each.** For each file where exactly one old and one new test have the name, they are a pair.
2. **One each left.** If exactly one old and one new test with the name remain, they are a pair (a test moved to another file under the same name: a partial class, or a class moved between files).
3. **Equal bodies.** Of the rest, an old and a new test with the same `body.hash` are a pair. Several with one hash pair in order: by path, then span start, on each side.

4. **Same member name, same file** (separate pass). Only for a language that defines a **member name**: for C#, the part of `name` after its last `.` (the method). Specs 072–074 define one for their languages or leave the step out; Jest and pytest names can hold dots (`rounds 1.5 up`), so there is no default. For each file where exactly one old and one new test left unpaired by steps 1–3 have the same member name, and their Dice score is at least `PairScore`, they are a pair. No lead is needed: the name already ties them. The score check keeps two unrelated tests that share a method name (`FooTests.Create` deleted, an unrelated `BarTests.Create` added) apart. This keeps a class or namespace rename (`FooTests` → `BarTests`) out of body pairing, where near-copy tests would come out ambiguous and read as deleted.

Anything left goes on to §4.3. Overloads (NUnit allows them; their names are equal) mostly pair in step 3 or by body.

Same name with a new fingerprint is a pair here, whatever the bodies: Q11 says that is XP007 without a similarity check. When the old fingerprint is on another new test, §4.1 has already paired those two, and the test that kept the name is new.

### 4.3 By body

The **body pool** is what is left: old tests that would be deleted and new tests that would be added. Only tests in the pool can pair here. For a candidate pair `(o, n)`, both in the pool:

- `score` is its Dice score;
- `runnerUp` is the highest Dice score of `o` against any **other** new test of the language, or of `n` against any other old test of the language, **in the pool or not** (a test paired by fingerprint or name competes too); 0 when there is none;
- `lead` is `score − runnerUp`. It can be negative.

Outcomes:

| Outcome | When | Result |
|---|---|---|
| `paired` | `score ≥ PairScore` and `lead ≥ Lead` | A pair. |
| `ambiguous` | `score ≥ PairScore` and `0 ≤ lead < Lead` | No pair. Both tests stay deleted and added and list each other in `AmbiguousWith` (§9). No XP007 (Q11). |
| `outscored` | `score ≥ PairScore` and `lead < 0` | No pair, and not ambiguous: one of the two tests is closer to another test. |
| `belowThreshold` | `score < PairScore` | No pair. |

One pass, no iteration: pairs made here don't change other candidates' runner-ups. A paired candidate is the only one at its tests' best score, so no test gets two pairs, and the result doesn't depend on the order of the pool.

Tests in one class are often near-copies. Two cases this guards:

- A test deleted next to a near-copy that was renamed: the renamed copy pairs with its old self at 1.0 only if the deleted one scores at least 0.1 lower against it.
- A test deleted while a new copy of an untouched sibling is added: the sibling paired by name, so it is not in the pool, but it still counts as the copy's runner-up. The copy is closer to its sibling than to the deleted test, so the candidate is `outscored`: the deleted test stays deleted (XP003) and the copy stays added. Tests in files outside the change set can't compete (§15).

## 5. Split and merge

After §4, one-to-one pairing is done. Split and merge are one-to-many relations on top of it. They exist so that a test broken into two doesn't read as "assertions removed" in the half that kept the name, and so that two tests folded into one don't read as a deletion.

The pool for both is every **live** old and new test of the language after §4, paired or not. Disabled tests are left out: only XP003 reads them (§6), so a disabled piece would make the group's comparison wrong or hide it. Also left out is a test with an `ambiguous` candidate (§4.3). Left-out tests still count as runner-ups in rule 2's lead (as in §4.3) but get no containment candidate of their own (§7). For ambiguous tests: §4.3 has already said which test it came from can't be told, and a split or merge must not undo that. Without this, an ambiguous rename among near-copies (`A` and `B` both deleted, `A'` added) would come back as a merge of `A` and `B`. A test whose §4 pair is left out (a live test paired with its commented-out self) can't be the old test of a split or the new test of a merge either: its group would have a disabled piece.

### 5.1 Split: one old test, several new ones

An old test `o`, with its paired new test `s` (its successor) or none, is **split** when all hold:

1. **It lost content.** `s` is absent, or `cov(o by {s}) < PairScore`.
2. **The parts came from it.** `P` is the set of new tests left unpaired by §4 where `cont(n in o) ≥ PairScore`, and `cont(n in o)` leads `cont(n in o')` for every other old test `o'` of the language by at least `Lead`. `P` is not empty.
3. **There are at least two pieces.** `s` is present, or `P` has at least two tests.
4. **The pieces hold it.** `cov(o by {s} ∪ P) ≥ PairScore`.

Then `o → s` (when present) and `o → n` for each `n` in `P` are changes of kind `split`.

Rule 1 keeps a copy-paste new test out: a test copied from `o` and edited, while `o` itself is unchanged, has high containment in `o`, but `o` lost nothing. Rule 4 keeps an unrelated new test out: a new test that came from `o` but doesn't carry what `o` lost doesn't make `o` whole again. The lead in rule 2 means a part belongs to at most one old test, so splits never compete.

### 5.2 Merge: several old tests, one new one

A new test `n` that is not in a split, with its paired old test `p` (its predecessor) or none, is **merged** when all hold:

1. **It gained content.** `p` is absent, or `cov(n by {p}) < PairScore`.
2. **The sources went into it.** `M` is the set of old tests left unpaired by §4 and not the old test of a split, where `cont(o in n) ≥ PairScore`, and `cont(o in n)` leads `cont(o in n')` for every other new test `n'` of the language by at least `Lead`. `M` is not empty.
3. **There are at least two pieces.** `p` is present, or `M` has at least two tests.
4. **The pieces make it.** `cov(n by {p} ∪ M) ≥ PairScore`.

Then `p → n` (when present) and `o → n` for each `o` in `M` are changes of kind `merged`.

Rule 1 and rule 4 keep a deleted near-copy from hiding: deleting `B` next to its near-copy `A`, while `A` gains one assertion, gives `A` new content that `B` doesn't hold, so rule 4 fails and `B` stays deleted (XP003).

### 5.3 Why not Dice for one-to-many, and why two pieces

A one-to-one pair below `PairScore` is not a pair (Q11). Rule 3 keeps split and merge from going around that: one old test and one new test with high containment but a Dice score under 0.8 (a test renamed and doubled in size) stay deleted and added. Only the one-to-one rule pairs two tests.

A merge into a parameterized test (`[Fact]`s folded into one `[Theory]`) usually fails rule 2: the literals become parameters, which the body tokens write as `$`. Those tests read as deleted. Accepted for v1 (§13).

## 6. Kinds

Every test of the input, after §3's drops, appears in at least one change, and in more than one only as the shared `Old` of a split or the shared `New` of a merge. The exceptions: an unpaired test the guard (§3 rule 2) leaves unreported, and every test of a language over the cap (§8).

| Kind | When | `Old` | `New` |
|---|---|---|---|
| `unchanged` | A pair from §4 in the same file, with the same `name`, whose two `TestFacts` are equal once every `span` and `text` is ignored (§6.1). | yes | yes |
| `modified` | A pair from §4 in the same file with the same `name`, not `unchanged`. | yes | yes |
| `renamed` | A pair from §4 in the same file with another `name`. | yes | yes |
| `moved` | A pair from §4 in another file, whatever the name. | yes | yes |
| `split` | §5.1. One change per piece; all share `Old`. | yes | yes |
| `merged` | §5.2. One change per piece; all share `New`. | yes | yes |
| `deleted` | An old test with no pair, not in a split or merge, unless §3's guard drops it. | yes | — |
| `added` | A new test with no pair, not in a split or merge, unless §3's guard drops it. | — | yes |

A split or merge overrides the kind its pair had from §4. A pair's `PairedBy` (§9) still says how §4 found it.

**Disabled tests have no kind of their own.** A live test that was commented out is a pair like any other (usually `modified`: its facts lost their assertions), with `New.Test.Disabled` set. XP003 reads that; every other rule ignores a change with a disabled side (Spec 003 §3.8). The kind says where the test went; `disabled` and `skip` say whether it still runs. A live → disabled pair is never `deleted`.

### 6.1 Unchanged

"Equal" is equality of the canonical JSON (Spec 003 §5) of the two tests with every `span` and `text` property removed. A test reformatted in place, or moved down by lines added above it, is `unchanged`. A test whose attributes changed is not, even with the same body: a skip, a timeout or a fingerprint change shows up in the facts, and rules must see it.

## 7. Output

```csharp
public sealed record TestMatch(
    IReadOnlyList<TestChange> Changes,
    IReadOnlyList<PairingCandidate> Candidates,
    IReadOnlyList<Diagnostic> Diagnostics);

public sealed record PairingCandidate(
    TestVersion Old, TestVersion New,
    PairingMeasure Measure,      // dice | containment
    double Score, double RunnerUp,
    CandidateOutcome Outcome);   // paired | ambiguous | outscored | belowThreshold | split | merged | rejected

public enum PairingMeasure { Dice, Containment }
public enum CandidateOutcome { Paired, Ambiguous, Outscored, BelowThreshold, Split, Merged, Rejected }
```

- `Changes`: one per pair, split piece and merge piece, plus one per deleted and added test. Ordered by the subject version (Spec 004 §4.1: `New`, else `Old`): path, then span start, then span end, then side (base first); then a change without `Old` first; then `Old`'s path, span start and span end. Rules don't rely on it (Spec 004 §6.1); output does.
- `Candidates`: what Spec 065 needs to tune the thresholds (Q11), and nothing more, so it stays linear in the pool:
  - for each test in the body pool (§4.3), its best Dice candidate among the **pool's** tests (none when no pool test shares a shingle; a closer test outside the pool shows up as `RunnerUp`), with `RunnerUp` and its §4.3 outcome, listed once when two tests are each other's best;
  - for each new test left unpaired by §4, its best containment candidate for split (§5.1 rule 2), with outcome `split` when it became a part and `rejected` otherwise; the same for each old test left unpaired, for merge;
  - none for tests paired by fingerprint or name: they had no score.
  A tie for best is broken by the other test's path, then span start, then span end, so the listed candidate doesn't depend on input order. Candidates are ordered by `Old` (path, span start, span end), then `New` the same way.
- `Diagnostics`: XPD028 (§8), at most one per language.
- The CLI puts `Changes` into `RuleInputs.TestChanges` (Spec 004 §7). Batch mode (Spec 027) writes `Candidates` with its facts dump; the check result (Spec 007) doesn't carry them.

## 8. Cost and the cap

The body pool and the split and merge pools are scored pair by pair. A typical PR (Q24: 15 test files, a few hundred tests) has a pool of tens of tests, since most tests pair by fingerprint or name. A large rename without fingerprints can put thousands in it.

- **Index.** Shingle sets are built once per test. Each delimited shingle (`BodyHash.Delimited`) is interned to an integer id per language, keyed by its text, so two shingles share an id exactly when their text is equal: no hash collision can join them. An inverted index from shingle id to tests finds candidates; a pair with no shared shingle scores 0 and is never scored.
- **Cap.** After §4.2, the matcher counts the candidate pairs it may have to score in one language: pairs that share a shingle in (body-pool old tests × every new test) ∪ (every old test × body-pool new tests). That covers §4.3's scores and runner-ups and every containment §5 can need, since §5's unpaired tests are a subset of the body pool. Counting stops as soon as it passes `MaxCandidatePairs`, so it is a bound, not an exact figure, and never walks more posting lists than the cap allows (boilerplate shingles are in nearly every test). When the count exceeds `MaxCandidatePairs`, the language is treated as **not analyzed**: no change for any of its tests, as for a file with a `notAnalyzed` side (§3 rule 1). **XPD028** says so. Keeping only the fingerprint and name pairs isn't safe: without §5, a test split in two with one half keeping its name reads as `modified` with assertions removed (false XP001). A missed finding beats a wave of false ones.
- **Targets** (provisional, until Spec 038's benchmark): under 50 ms for a typical PR; under 2 s at the cap. The matcher counts in the analysis stage (Spec 038).

## 9. `TestChange` (Spec 004 §7.1, reshaped)

```csharp
public sealed record TestChange(
    TestChangeKind Kind,              // unchanged | modified | renamed | moved | split | merged | added | deleted
    TestVersion? Old,                 // absent for added
    TestVersion? New,                 // absent for deleted
    TestPairing? PairedBy,            // how §4 or §5 found the pair; absent for added and deleted
    double? Score,                    // the Dice or containment score, when PairedBy is body or containment
    IReadOnlyList<TestVersion> AmbiguousWith, // added and deleted only: the other side's tests it was ambiguous with
    bool IsPrimary)                   // true for every change but the non-primary pieces of a split (below)
{
    // Added by Spec 018 phase 2 (§5.1), not by this spec; the matcher leaves it absent.
    public ClassUnderTestChange? ClassUnderTest { get; init; }
}

public enum TestPairing { Fingerprint, Name, Body, Containment }
```

- Replaces Spec 004's `double? Similarity` with `PairedBy` and `Score`. Spec 033 needs to know *how* a pair was made: XP007 fires on a pair whose fingerprint changed when `PairedBy` is `name` (same name, Q11, or same member name after a class rename, §4.2 step 4) or `body` (Q11). Never on `containment`: a split part or merge source with a new fingerprint is correct, since a new test gets a new fingerprint. An ambiguous candidate is not a pair, so no XP007 (Q11).
- `Score` for `body` is the pair's Dice score; for `containment`, `cont(n in o)` for a split part and `cont(o in n)` for a merge source. For a split's `o → s` and a merge's `p → n`, `PairedBy` stays what §4 found and `Score` with it.
- `AmbiguousWith`: for a `deleted` or `added` test, the tests on the other side it had an `ambiguous` candidate with (§4.3), in path then span order. XP003 can then say "deleted, or renamed to one of `A`, `B`" instead of a bare deletion. Empty for every other kind.
- `ClassUnderTest`: Spec 018 §5 sets it after matching (Q17: the class under test is in the change set), with the class name and the production files, not a bare `bool`. The breakdown's "by file set" variant is dropped: Q17 defines "together" by the class under test only.
- `TestChange` keeps its checks (Spec 004 §7.1) and adds: `PairedBy` is absent exactly for `added` and `deleted`; `Score` is present exactly for `body` and `containment` and lies in `(0, 1]`; `AmbiguousWith` is empty except for `added` (all on base) and `deleted` (all on head).

What the rules do with a split or merge (Specs 028–031, 033, 085):

- **A pair is any change with both `Old` and `New`**: `unchanged`, `modified`, `renamed`, `moved`, `split` and `merged`. A rule that reads "paired tests" reads all six. A new skip or timeout on a split's successor is still XP003 or XP002.
- The changes of one split share `Old`, those of one merge share `New`. A rule that compares versions compares the **group**: XP001 counts the old test's assertions against those of all its pieces together, and a merge's old tests together against the new one.
- A group finding goes on the group's **primary change**: for a split, `o → s` when there is a successor, else the first piece in `Changes` order; for a merge, any of its changes (they share `New`, so Spec 004 §4.1's fold makes them one subject). `TestChange.IsPrimary` says which, so every rule picks the same one and a split's loss is one finding, not one per piece. A rule that judges each piece on its own (XP003 for a skip added to one piece) reads every change as usual.

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD028 | `TestPairingLimited` | warning | One language had more candidate pairs than the cap (§8). Names the language and the pool sizes. No test of that language gets a change, so no diff rule reports on it. |

Added to `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md`.

## 11. Fixtures

### 11.1 Unit fixtures (phase 1)

Built in code in `Xping.Core.Tests/Matching` with a small builder (`file`, `name`, `fingerprint`, `tokens`), so a test reads as its case. Tokens are short synthetic words (`["arrange", "sut", "=", …]`), chosen so each score is easy to check by hand. No Roslyn.

Also read from `samples/facts/` (Spec 003 §9):

- `renamed-reformatted`: two `renamed` changes, scores 1.0 and 6/7 (≈ 0.857), paired by body.
- `not-analyzed`: no change for any test of the file.
- `problem2-hollowed`: every test pairs by name and is `modified`.

### 11.2 Source fixtures (phase 2, `samples/matching/`)

Each folder has `old/` and `new/` trees of C# test files and `expected.txt`: one line per change in `Changes` order, `<kind> <old path>:<old name> -> <new path>:<new name> <pairedBy> <score>`, `-` for an absent side or value, scores to three decimals, enum values in their camelCase JSON form. Then ` old-disabled` or ` new-disabled` when that side's test is disabled, and ` ambiguousWith <path>:<name>,…` when `AmbiguousWith` isn't empty. Each path under `old/` or `new/` is one file of the change set (added, deleted or modified); a file equal on both sides is left out, as an unchanged file is (§3). Run through `CSharpTestAnalyzer` (Spec 012) and the matcher, so the tokens are real. A failing case writes its changes and its `Candidates` (with scores and runner-ups) under `artifacts/matching/` to review.

| Folder | Shows |
|---|---|
| `rename-in-place` | A test renamed, no fingerprint: `renamed`, body. |
| `move-to-file` | A test moved to another file, no fingerprint: `moved`, by name. |
| `move-with-fingerprint` | A test renamed and moved, fingerprint kept, body rewritten: `moved`, fingerprint. |
| `reformatted` | Whitespace, line breaks and comments changed in a renamed test: score 1.0. |
| `split` | One test broken into two, one keeping the name: two `split` changes, one by name, one by containment. |
| `merge` | Two tests folded into one: two `merged` changes. |
| `delete-and-add-same-body` | A test deleted and one with the same body added under a new name in another file: `moved`, body, 1.0. |
| `near-copies` | Three near-copy tests, each scoring below 0.9 against the others: one deleted, one renamed, one unchanged. The renamed one pairs (1.0, a lead over both siblings, the unchanged one included); the deleted one is `deleted`. A second case where two candidates score within 0.1: both `deleted` and `added`, `AmbiguousWith` filled. |
| `copy-paste-new-test` | A test copied and edited into a new one, the original unchanged: `unchanged` and `added`, no split. |
| `deleted-near-copy` | `B` deleted, its near-copy `A` gains an assertion: `A` is `modified`, `B` `deleted`, no merge. |
| `commented-out` | A test commented out unchanged: `modified`, `New.Test.Disabled` set; never `deleted`. |
| `name-kept-new-fingerprint` | Same name, new fingerprint, body rewritten: `modified`, by name. |
| `skip-added` | Same body, a `Skip` added: `modified`, not `unchanged`. |

## 12. Tests

`Xping.Core.Tests/Matching` (phase 1):

- Stages: `AClassRenamePairsByMemberName` / `AMemberNamePairNeedsTheScore` / `AMemberNameIsOnlyCSharps` / `MemberNamePairingRunsAfterEveryName` / `NoBodyPairingNextToAnUnanalyzedFile` / `AFingerprintPairsWhateverTheNameFileOrBody` / `ACopiedFingerprintPairsNothingByFingerprint` / `TheSameNameInTheSameFilePairs` / `TheOnlyTestLeftWithANamePairsAcrossFiles` / `OverloadsPairByEqualBodies` / `SameNameWithANewFingerprintPairsByName` / `AFingerprintMovedToAnotherTestWinsOverTheName`
- Body: `ACandidateLosingToAPairIsOutscoredNotAmbiguous` / `ATestPairedByNameStillCompetesAsRunnerUp` / `TiesForBestAreBrokenByPath` / `ABodyPairNeedsTheScore` (0.8 pairs, just under doesn't) / `ABodyPairNeedsTheLead` (lead exactly 0.1 pairs, 9/10 against 8/10: the exact-fraction case) / `TheLeadCountsBothSides` (a new test with two old candidates) / `AnAmbiguousPairIsDeletedAndAddedWithEachOther` / `AnEmptyBodyNeverPairs` / `TheRenamedFixtureGivesTwoRenames`
- Split and merge: `AnAmbiguousTestIsNeverSplitOrMerged` / `ADisabledTestIsNeverAPiece` / `ATestSplitInTwoIsTwoSplits` / `ASplitWithoutASuccessorNeedsTwoParts` / `ACopiedTestIsNotASplitPart` / `APartNeedsALeadOverOtherOldTests` / `TestsFoldedIntoOneAreMerged` / `ADeletedNearCopyIsNotMerged` / `OneToOneContainmentIsNotAPair` (rule 3)
- Kinds: `EveryKindHasItsShape` / `AReformattedTestIsUnchanged` / `AChangedAttributeIsModified` / `ATestInARenamedFileIsNotMoved` / `ACommentedOutTestIsAPairNotADeletion` / `SplitAndMergeOverrideTheKindButKeepPairedBy`
- Guard: `TestsOfANotAnalyzedFileNeverAppear` / `ANotAnalyzedHeadSideHidesDeletionsInItsLanguageOnly` / `ANotAnalyzedBaseSideHidesAdditions` / `LanguagesNeverPair`
- Cap: `OverTheCapIsXPD028AndTheLanguageHasNoChanges` (cap lowered through an internal overload) / `TheCapIsCountedBeforeBodyPairing`
- Output: `TheResultDoesNotDependOnInputOrder` (files and tests shuffled, seeds 1–3; same changes and candidates) / `EveryBodyPoolTestHasItsBestCandidate` / `PairsByFingerprintOrNameHaveNoCandidate` / `ChangesAreOrderedBySubject`
- `TestChange`: `ASplitHasOnePrimaryChange` / `PairedByIsAbsentExactlyForAddedAndDeleted` / `ScoreGoesWithBodyAndContainment` / `AmbiguousWithOnlyOnAddedAndDeleted` (Spec 004's shape tests extended)
- Helpers: `ContainmentIsNotSymmetric` / `CoverageUnitesTheSet` / `AnEmptyBodyContainsNothing` / `TheExactFormsAreFractions` (Spec 003's `BodySimilarity` tests)
- Fixtures: `TheRenamedFixtureGivesTwoRenames` (above) / `TestsOfANotAnalyzedFileNeverAppear` (above) / `EveryTestOfTheHollowedFixturePairsByNameAndIsModified`
- The existing diagnostics sync tests cover XPD028.

`Xping.Analyzers.CSharp.Tests` (phase 2): `EveryMatchingFixtureGivesItsExpectedChanges` over `samples/matching/`, and `EveryFixtureTheSpecListsExists` for §11.2's folders.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Matching` | New: `TestChangeMatcher`, `TestMatch`, `PairingCandidate`, `PairingMeasure`, `CandidateOutcome`, the thresholds (§2), the shingle index (§8). |
| `Xping.Core/Rules/Inputs/TestChange.cs` | §9: `PairedBy`, `Score`, `AmbiguousWith` replace `Similarity`; `TestPairing`; the new shape checks; the `TestChangeKind` doc comments follow §6 (`unchanged` is equal facts, not just an equal body; `modified` includes a new skip or timeout on the same body). Its tests change to match. It drops `ClassUnderTestChanged` (parameter and property); Spec 018 phase 2 adds `ClassUnderTest` and its record. |
| `Xping.Core/Facts/BodySimilarity.cs` | Add `Containment(a, b)` and `Coverage(a, IReadOnlyList<…> b)` on token lists, and an exact-fraction form of all three for the matcher. `Score` is unchanged. Spec 003 §6.1 lists them. |
| `Xping.Core/Diagnostics` | XPD028; `docs/reference/diagnostics.md`. |
| `samples/matching/` | §11.2 (phase 2); `samples/README.md` lists it. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- The class-under-test flag (Spec 018).
- Fingerprint integrity findings (Spec 033); the matcher gives them `PairedBy`, `Score` and `AmbiguousWith`.
- What each rule does with a pair, split or merge (Specs 028–033, 085).
- Writing candidates to a file (Spec 027).

## 14. Decisions

- **Fingerprint pairs need no check** (§4.1). A fingerprint is identity; checking the body would bring back the heuristic it exists to replace. A copied fingerprint (more than one test on a side) pairs nothing by fingerprint, so a copy can't steal its original's pair; name and body then decide.
- **Name before body** (§4.2). Same name with a new fingerprint is a pair (Q11). A new fingerprint on the old name is the case XP007 exists for.
- **Lead counted on both sides, one pass** (§4.3). Iterating (pair the best, remove it, recompute leads) would let a removed near-copy turn an ambiguous candidate into a pair. One pass keeps "ambiguous" meaning what Q11 says, and makes the result independent of order.
- **Split and merge by containment, at least two pieces** (§5). Dice can't see them: half a test scores about 0.67 against the whole. Containment can. The two-piece rule and the content rules keep this from becoming a second, looser one-to-one pairing. It is an addition to Q11, not a change: Q11's one-to-one rule is still the only way two single tests pair.
- **No kind for disabled** (§6). Disabled is a state of a version, like a skip. The breakdown's "live → disabled is 'disabled', not 'deleted'" now reads: it is a pair, and XP003 reads `disabled` on its new side.
- **Unchanged ignores spans and text only** (§6.1). Comparing body hashes alone would call a test with a new `Skip` unchanged.
- **The class-under-test flag is Spec 018's** (§9). The breakdown listed it in both specs. Spec 004 §7.1, Spec 011 §7.1 and Spec 018 already put it in Spec 018.
- **A cap that hides, not one that floods** (§8). Over the cap the language is treated as unanalyzed. Keeping only the fingerprint and name pairs would still give false XP001 on splits.
- **Runner-ups come from the whole language, pairs only from the pool** (§4.3). A deleted test must not pair with a copy of a sibling that paired by name. A candidate that loses to another test is `outscored`, not ambiguous, so it doesn't fill `AmbiguousWith` or block a split.

## 15. Risks

- **Wrong pairs on large refactors give false XP001** (breakdown). The lead and the two-piece rule are the guard; Spec 065 measures and tunes `PairScore` and `Lead` from `Candidates`.
- **Split and merge thresholds are borrowed** from one-to-one pairing. Containment and coverage may want their own numbers. Spec 065 reports them separately (`Measure: containment`); splitting the constants is a one-line change.
- **Facts into a parameterized test** read as deletions (§5.3). XP003 then fires on a legitimate refactor. A future rule could compare the old literals with the new data rows; not in v1.
- **Short near-copies share syntax, not just content.** On real tokens, a deleted near-copy `B` can pass §5.2 when the assertion `A` gained is written like one of `B`'s: with `Assert.Equal("SKU-1", cart.Lines[0].Sku)` added to `A` and `B` asserting `cart.Lines[0].Quantity`, `cont(B in A')` was 0.841 and the shared `cart.Lines[0].` shingles carried coverage over 0.8, so `B` read as merged into `A`. The `deleted-near-copy` fixture adds an assertion `B` doesn't share. Spec 065 measures how often this happens.
- **Tiny bodies.** A body of a few tokens scores 1.0 against any other with the same tokens. The lead rule usually makes those ambiguous. No minimum size, so Q11's rule stays as decided; Spec 065 shows whether one is needed.
- **Tests outside the change set don't compete** (§4.3). A deleted test can pair with a new copy of a sibling in an unchanged file. Reading unchanged files would make the cost grow with the repo; Spec 065 shows whether it matters.
- **Splits missed next to an unanalyzed file** (§3 rule 4). A PR with an unparsable test file in the same language gets no body pairs, splits or merges. A split whose successor kept its name reads as `modified` with assertions removed. XPD008 already says the PR has a file Xping couldn't read.
- **Member-name pairing** (§4.2 step 4) can join two different tests in one file that happen to share a method name when one class is deleted and another added. It needs exactly one of each in the file.
- **Names repeat across projects** (the same `Acme.Tests.FooTests.Bar` in a `net48` and a `net8.0` folder). §4.2 step 1 pairs within each file first, so they don't cross.

## 16. Conflicts found while writing this spec

- **Class-under-test flag**: the breakdown's Spec 017 scope listed it ("by SUT and by file set"); Spec 018, Spec 004 §7.1 and Spec 011 §7.1 give it to Spec 018, and Q17 drops the file-set variant. Removed from Spec 017's scope; Spec 009 §4's reference fixed.
- **"Disabled" as a classification**: the breakdown called a live → disabled pair "disabled". `TestChangeKind` has no such value, and adding one would hide the rename or move. Kept as a pair with `Disabled` on the new side (§6); breakdown updated.
- **`Similarity`** in Spec 004 §7.1 couldn't tell XP007 how a pair was made. Replaced (§9); Spec 004 updated.
- **Split and merge** are in the breakdown's classification list, but Q11 says "one-to-one". Read as: Q11 governs pairing; split and merge are a separate step with their own guards (§5, §14).

## 17. Implementation phases

Built on `feat/spec-017-test-change-matcher` off `main`, one branch per phase (`phase/spec-017-test-change-matcher/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Matcher | `1-matcher` | §2–§10: the matcher, `TestChange` reshaped, `BodySimilarity` helpers, XPD028; §11.1. | All of `Xping.Core.Tests/Matching`, the `TestChange` and helper tests, diagnostics sync. | — (Specs 003, 004 [built]) |
| 2. Source fixtures | `2-source-fixtures` | §11.2: `samples/matching/` through the C# analyzer. | `EveryMatchingFixtureGivesItsExpectedChanges`, `EveryFixtureTheSpecListsExists`. | 1 (Spec 012 built) |

Phase 1 is the contract the rule specs build on; Spec 028 can start on it. Phase 2 is where real tokens meet the thresholds, so review its scores as closely as the code.
