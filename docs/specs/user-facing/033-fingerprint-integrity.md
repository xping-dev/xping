---
spec: "033"
status: done
depends_on: ["002", "003", "004", "011", "012", "017", "018", "027", "028"]
---

# Spec 033: Fingerprint Integrity Rules (XP006–XP008)

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-033-fingerprint-integrity-rules-xp006xp008) (pre-spec §3, §7; Q1, Q11, Q12, Q19). This file says exactly what to build.
> Contract: the rule classes `FingerprintDuplicatedRule`, `FingerprintChangedRule` and `FingerprintMissingRule` in `Xping.Core/Rules/Fingerprints`, their evidence kinds and messages (§8); the fingerprint search `GitFingerprintSearch` in `Xping.Core/Changes` and its marker reader contract `IFingerprintMarkerReader` in `Xping.Core/Facts` (§4). Projects: `Xping.Core`, `Xping.Analyzers.CSharp` (one reader), `Xping.Cli` (wiring). Internal: no public schema. Evidence kinds reach Spec 007's check result, where readers ignore kinds they don't know.
> No new diagnostic, exit code, config key or package. One catalog change: XP007 requires `changedFiles` (§3). One contract change: `IFingerprintSearch.Find` takes a `CancellationToken`, and `FingerprintUse` gains `Resolved` (§4.1).

## 1. Summary

A fingerprint is a test's identity: history is keyed by it (Spec 002). Three rules keep it trustworthy:

- **XP006 fingerprint duplicated**: a test in the diff carries a fingerprint another test also carries (§5);
- **XP007 fingerprint changed**: a test kept its identity (same name, or paired by body) but its fingerprint changed or was removed (§6);
- **XP008 fingerprint missing**: a test added or changed in the diff has no fingerprint (§7).

Agents may add a fresh fingerprint to a test that has none. They must never change or copy one (Spec 002, pre-spec §7). XP007 and XP006 check exactly that.

Rules of thumb: **the diff decides who is reported, the repo decides what counts as a duplicate**. A test is judged only when the diff added or changed it (Q1). Whether its value is used elsewhere is answered by a targeted lookup on head, never a registry (Q12, §4). **A pre-existing problem never gates**: a duplicate this test already had, and a fingerprint change that fixes a duplicate, carry ceiling `info`. **No history**: none of the three reads baselines.

## 2. Conventions

As Spec 004 §2. Also:

| Term | Meaning |
|---|---|
| Live | A test version without `disabled` (Spec 003 §3.8). |
| Judged version | A live head version `v` that is the `New` of at least one change whose kind is not `unchanged`. An `unchanged` test has equal facts on both sides (Spec 017 §6.1), so the diff didn't touch it. |
| Its change | For a judged version, the change with `New == v`. For a merge (several, all `IsPrimary`), the one that is an identity pair (below) when there is one, else the first in Spec 017 §7's `Changes` order. |
| Identity pair | A change with both sides live whose `PairedBy` is `fingerprint`, `name` or `body`. Not `containment`: a split part or merge source is a new test and may have a new fingerprint (Spec 017 §9). |
| Kept | `v`'s fingerprint is **kept** when some identity pair into `v` has an `Old` with the same fingerprint (ordinal). Otherwise it is **introduced**: an added test, a test that gained or changed its fingerprint, a split part. |
| Use | A live test on head with a fingerprint marker holding a value (§4.3). |
| Other uses of `v` | The uses of `v`'s value (§5.1) minus `v` itself: every use with the same path and name as `v` counts as `v`. |
| Established use | A use whose test is **keyed** by the value (`Resolved`, §4.1; in-diff: its facts `fingerprint`) and that isn't an introduced judged version: a use in a file outside the change set (no `ChangedFile` with its path), an `unchanged` test, or a judged version whose value is kept. A search use in a changed file whose test isn't in `context.TestChanges` (a capped or unanalyzed side, a test the matcher's guard left out) is never established: the diff may have made it. A value only in a losing marker (a comment next to a native marker with another value) is a use but never established: adding such a comment changes no facts. |
| Use name | How a message names another test: for C#, the last two `.`-separated parts of its name (`CartTests.AddsItem`), so a copy into another class doesn't read as the test itself; the whole `name` elsewhere. |

## 3. Descriptors and inputs

The catalog rows are Spec 004 §3.3's, with one more required input for XP007:

| ID | Slug | Title | Category | Default | Locked | Inputs |
|---|---|---|---|---|---|---|
| XP006 | `fingerprint-duplicated` | Fingerprint duplicated | fingerprint | warn | no | testChanges, fingerprintSearch |
| XP007 | `fingerprint-changed` | Fingerprint changed | fingerprint | warn | no | testChanges, fingerprintSearch, changedFiles |
| XP008 | `fingerprint-missing` | Test without a fingerprint | fingerprint | info | no | testChanges |

- **`changedFiles` is required** for XP007 (new): an established use must lie outside the change set or be a test the rule sees (§2). `check` with a diff and batch mode always have it.
- **`fingerprintSearch` is required** for XP006 and XP007. XP006 can't see a duplicate outside the diff without it. XP007 can't tell a duplicate fix from a change, and would gate a fix. Without it, Spec 018 skips both with XPD029.
- **No history.** A fingerprint's history can't say whether a change was right. Spec 004 §8's check passes trivially. A later spec can add `baselines` as optional evidence ("412 runs stay under the old fingerprint"); not v1.
- **Class under test**: not read. Fingerprints don't depend on production code.

## 4. Fingerprint search

### 4.1 Contract (Spec 004 §7.6, changed)

```csharp
public interface IFingerprintSearch
{
    // Test declarations on head (as the language's reader sees them) whose fingerprint markers hold this
    // value, in path, then span start, then name order. The test that carries the value in the diff is in
    // the list too. A reader sees one file, so a test disabled through another file can be listed: the
    // rules drop those (§4.3). Throws FingerprintTooCommonException for a value over the cap (§4.4).
    IReadOnlyList<FingerprintUse> Find(string fingerprint, CancellationToken cancellationToken);
}

// Resolved: the value is the test's resolved fingerprint (Spec 002 §6.2), not only a raw marker value.
public sealed record FingerprintUse(string Path, string TestName, Span Span, bool Resolved);
```

`Find` gains a `CancellationToken`: it may run git (§4.4). Rules pass their own. `fingerprint` is a normalized value (Spec 002 §6.1); a blank one is a bug (`ArgumentException`).

### 4.2 Markers on head (`Xping.Core/Facts`)

```csharp
public interface IFingerprintMarkerReader
{
    // Languages this reader reads, as in fileFacts.language.
    IReadOnlyList<string> Languages { get; }

    // Pure. The live test declarations of one file, each with every marker value it carries.
    // Empty for a file that doesn't parse.
    IReadOnlyList<MarkedTest> Read(SourceFile file, CancellationToken cancellationToken);
}

public sealed record MarkedTest(string Name, Span Span, string? Fingerprint, IReadOnlyList<string> Values);
```

- `SourceFile` is Spec 012 §9.3's. `Name` and `Span` are the facts' `name` and `span` for that test (Spec 012 §8.1), so a use and a facts test compare.
- `Fingerprint`: the resolved value (Spec 012 §6.3), null when none. It sets `FingerprintUse.Resolved`.
- `Values`: every **raw** marker value (native and comment, including both sides of a conflict, Spec 012 §9.7), normalized, blanks dropped, without repeats, ordinal order. Not the resolved fingerprint: a value in any marker of a test is a use, because someone put it on that test. A non-literal native marker has no value (Spec 012 §6.1).
- `CSharpFingerprintMarkerReader` (`Xping.Analyzers.CSharp`) wraps `CSharpTestDiscovery.Discover(path, text)` (Spec 012 §9.7). Specs 072–074 add one reader per language.
- A value only in another comment, a string or a non-test method is not in `Values` (Q12).

### 4.3 What counts as a use

A use is a `MarkedTest` whose `Values` hold the value. Read from:

- the **repo at head** through `git grep` (§4.4): every `Test` file (Spec 011 §6) of a language with a reader;
- for `--local`, the **working tree**, untracked files that aren't ignored included.

The rules add the **head versions in `context.TestChanges`** (§5.1). For C# they are the same tests the search finds. For a language without a reader they are the only uses seen. A search use whose path and name match a **disabled** head version in `context.TestChanges` is dropped: the reader sees one file, so it can't tell that a method lost its `[TestClass]` (Spec 015 §10.4).

### 4.4 `GitFingerprintSearch` (`Xping.Core/Changes`)

```csharp
public sealed class GitFingerprintSearch : IFingerprintSearch
{
    public static GitFingerprintSearch ForCommit(GitRunner git, string repoRoot, string commitSha,
        ClassificationOptions classification, IReadOnlyList<IFingerprintMarkerReader> readers);
    public static GitFingerprintSearch ForWorkingTree(GitRunner git, string repoRoot,
        ClassificationOptions classification, IReadOnlyList<IFingerprintMarkerReader> readers);

    // One lookup for many values (§4.5). Values already looked up are skipped.
    public void Prefetch(IReadOnlyCollection<string> fingerprints, CancellationToken cancellationToken);

    // A value not prefetched is looked up on its own, then cached.
    public IReadOnlyList<FingerprintUse> Find(string fingerprint, CancellationToken cancellationToken);

    // Files read and parsed so far, for tests and the verbose log.
    public int FilesParsed { get; }
}
```

One lookup for a set of values:

1. **Grep.** `git grep -F -l -z -I --no-color --no-recurse-submodules -e <v1> -e <v2> … <sha> -- <pathspecs>` through `GitRunner` (Spec 011 §9). Working tree: no `<sha>`, plus `--untracked`. `<pathspecs>` are `:(glob,icase)**/*.<ext>` for every extension `FileClassifier.LanguageOf` (Spec 011 §6.1) maps to a language with a reader, so git reads only those files. `icase` because `LanguageOf` ignores case (`Foo.CS` is C#). Exit 1 means no match, not an error, unless git wrote an `error:` or `fatal:` line to stderr: it reports a blob it can't read (one missing from a partial clone with lazy fetch off, Spec 038 §3) there and still exits 0 or 1, so such a line fails the search. A `warning:` alone (an unreadable global attributes file) doesn't. Each value goes after its own `-e`, so a value starting with `-` is a pattern. Values are split over several calls so no call's arguments pass 24 000 characters (Windows' limit is 32 767). A value is grepped as it is, with no escaped forms: a native marker counts only as a literal without escapes (Spec 012 §6.1), and a comment marker is plain text, so a file holding the value holds it verbatim.
2. **Read.** Matched paths (commit: the `<sha>:` prefix dropped) are sized in one `git cat-file --batch-check` process (`<sha>:<path>` per line; a path holding a newline is skipped), then the blobs of at most 1 MiB are read in one `git cat-file --batch` process (by object id), so a larger file is never loaded; for the working tree, from disk after a size check. As Spec 012 §9.2: a file over 1 MiB, binary or missing is skipped. Decoded as Spec 011 §7.4 (BOM, UTF-8, CRLF → LF).
3. **Classify and parse.** Each matched path is classified with the command's `ClassificationOptions` (Spec 011 §6, as the identity scan does, Spec 012 §9.2); only role `Test` is kept, so a source file the classifier doesn't call a test (production code, a `*.verified.cs` snapshot) never counts. A kept file goes to the reader for its language. A file is parsed once per search, whatever value matched it.
4. **Index.** For every requested value, its uses (§4.3) in all parsed files, sorted as §4.1 says.

- `ForCommit` is used by `check` in CI (the change set's head commit, Spec 011) and by batch mode (the tuple's head, Spec 027 §5.4). `ForWorkingTree` by `check --local` (Spec 039), where facts come from the working tree too.
- The cost grows with the values and the files that hold them, not the repo (Q12); the 5 000-file bound caps it. Files that hold no value are never read or parsed.
- **Errors.** Any exception in `Prefetch` but cancellation (a git failure or timeout, Spec 011 §9; an IO error reading a working-tree file; a reader bug) is kept, not thrown: every later `Find` for those values throws it. So it surfaces as an XPD030 failure of XP006 or XP007 (Spec 018 §3), not as a failed check. Cancellation propagates.
- **Common values.** Spec 002 §6.1 allows any value, so a hand-written `Test` would match nearly every file. When one lookup matches more than 1 000 files, it is split into one grep per value. A value that alone matches more than 1 000 files is **too common**: `Find` for it throws `FingerprintTooCommonException`. One search parses at most 5 000 files in all; a value whose files would pass that is too common too. A GUID never comes near either bound.
- **Too common in the rules.** The rules catch `FingerprintTooCommonException` per value, so one test can't switch them off. XP006 skips that test (it can't tell). XP007 treats the old value as having no uses at all (`others` 0, none cited, not even the ones in the diff): the change gates, and a team that wants a slug fingerprint changed picks a unique one.
- Deterministic for one commit or working tree. Rules call it from the engine's one thread (Spec 018 §9), so it needs no locking.

### 4.5 Prefetch

The CLI calls `Prefetch(FingerprintValues.Of(testChanges), cancellationToken)` after matching, inside the `analysis` stage (Spec 038): one grep for all values. `FingerprintValues.Of` (`Xping.Core/Rules/Fingerprints`) is every fingerprint on either side of every change that isn't `unchanged`, without repeats, ordinal order. That covers every value the rules ask for: a judged version's value (XP006) and an identity pair's old value (XP007). A test checks it with a fake search that fails on any other value.

Target: under 1 s for a diff with 20 fingerprinted tests on a 20 000-test repo (Spec 009's repo, measured by Spec 038's benchmark).

## 5. XP006 fingerprint duplicated

### 5.1 When it fires

For each judged version `v` with a fingerprint `F`, in subject order (path, span start, span end):

1. **Uses of `F`**: `search.Find(F)`, plus every live head version in `context.TestChanges` (any kind, `unchanged` included) whose fingerprint is `F` (`Resolved`), without repeats by path and name (a use seen both ways is `Resolved` when either says so).
2. **Other uses**: those minus `v` (§2: same path and name).
3. Fires when there is at least one other use. `high`.

- **Ceiling `info` when `F` is kept on `v`** (§2). The diff didn't put `F` on this test, so the duplicate either existed before or was made by another test in the diff, which is introduced and gets its own `warn` finding. A copied test (added with `F`) fires at `warn`; its untouched original stays silent; its original, if also edited, gets `info`.
- A merge folds into one subject (Spec 004 §4.1); a split part is judged on its own and is usually introduced.
- Twins: one method declared in two `#if` branches (Spec 012 §3.2) has one path and name, so it is one test, not a duplicate.

### 5.2 Not reported

- `unchanged` tests, even when they share a value (Q1). Pre-existing duplicates in untouched tests are `xping fingerprint add --check`'s (Spec 042).
- A value only in comments, strings or non-test code (§4.2).
- Disabled tests, on either side.
- An inherited test: one declaration, many concrete classes, one marker.

## 6. XP007 fingerprint changed

### 6.1 When it fires

For each change `c` with both sides live, kind not `unchanged`, and `PairedBy` `name` or `body`, where `c.Old` has a fingerprint `F` and `c.New`'s fingerprint is absent or not `F` (ordinal):

- **changed**: `c.New` has `G ≠ F`;
- **removed**: `c.New` has none. The history stays under `F`, and the test starts a fresh FQN history (Spec 002 §8). A value that no longer reads (a non-literal marker, XPD026; a conflict that leaves no fingerprint, XPD007: two native markers, or two comments without a native one) counts as removed too.

`high`. One finding per `c.New` (at most one identity pair by name or body leads to a version, Spec 017 §4).

- `PairedBy` `name` covers both Q11 cases: the same name (§4.2 steps 1–3) and the same member name after a class rename (step 4).
- `body` is Q11's renamed test with a new fingerprint.
- `fingerprint` pairs can't fire: both sides hold the same value.
- `containment` never fires: a split part or merge source is a new test (Spec 017 §9).
- An `ambiguous` candidate is not a pair (Spec 017 §4.3), so no XP007 (Q11).
- **Old without a fingerprint** never fires: adding one is adoption, which agents may do (Spec 002 §8 carries the history over).

### 6.2 Duplicate fix

The uses of `F` are `search.Find(F)` plus live head versions in `context.TestChanges` with `F`, minus `c.New` (§2). When at least one of them is **established** (§2), `F` stays on a test that had it before or that this diff didn't touch: this change most likely fixes a duplicate (the copy got a new value, the original kept `F`). Ceiling `info` (Spec 004 §4.5). Other uses are cited as §8.2 says, established ones first.

Uses that are all introduced judged versions don't count: that is `F` moved onto a test the diff made or changed (base `A(F)`, `B(F)`; head `A(H)`, `B(G)` and a new `C(F)`). XP007 then gates on `A` and `B`, since `C`'s copy of `F` is not a reason to trust the change. A move with a single original (base `A(F)`; head `A(G)` and a new `C(F)`) is paired by fingerprint and is not seen (§9).

## 7. XP008 fingerprint missing

For each judged version `v` without a fingerprint, in subject order: fires, `high`, default level `info`.

- **Except** when an identity pair into `v` by `name` or `body` has an old version with a fingerprint: that is XP007's "removed" (§6.1), reported once. This covers a split's successor and a merge result with a predecessor.
- A split part (in `P`, Spec 017 §5.1) or a merge result without a predecessor fires, whatever its sources had: it is a new identity.
- Skipped tests are judged. Disabled tests are not.
- A test with a non-literal native marker, or a conflict that leaves no fingerprint (Spec 012 §6.3), fires next to its XPD026 or XPD007 warning, which says why. A native marker with a disagreeing comment keeps the native value and doesn't fire.

XP008 fires only in the diff (Q1): a repo of 1 800 unfingerprinted tests gets findings only for the ones a PR touches.

## 8. Findings

### 8.1 Shape

All three:

- **Subject**: `TestSubject.From(change)`, the change of §2 (XP006, XP008) or `c` (XP007). **ID**: `FindingIds.ForTest(ruleId, change.Subject, changes, null)`; no rule discriminator. Two copies of one fingerprint share a declaration key; `ForTest`'s shared-key part tells their findings apart (Spec 004 §4.1).
- **Confidence**: `high`. **Ceiling**: XP006 kept (§5.1), XP007 duplicate fix (§6.2); none otherwise.
- **Locations** (built with `FindingLocation.From` for a version; a use as `path`, side `head`, its span):
  - XP006: `v`'s span; then each cited other use (§8.2).
  - XP007: `c.New`'s span; then `c.Old`'s span on base; then each cited use.
  - XP008: `v`'s span.
- **Evidence source**: `diff` for every item. A use found outside the diff is still read from the checked commit, not from results or history; Spec 004's closed set has no other fit.

### 8.2 Evidence kinds

| Kind | Rule | `data` keys |
|---|---|---|
| `fingerprintDuplicated` | XP006 | `fingerprint`, `others` (count of other uses), `kept` |
| `fingerprintUse` | XP006, XP007 | `fingerprint`, `name`, `path`, `line`, `inDiff` |
| `fingerprintChanged` | XP007 | `change` (`changed`, `removed`), `oldFingerprint`, `newFingerprint`?, `others` (count of other uses of the old value), `duplicateFix`, `oldLine`, `newLine` |
| `testPaired` | XP007 | `pairedBy` (`name`, `body`), `score`? (body), `previousName`? (when names differ) |
| `fingerprintMissing` | XP008 | `change` (the change's kind, camelCase), `line` |

- Cited uses: other uses in §4.1 order (XP007's duplicate fix: established uses first, then the rest, each in §4.1 order), at most 10. `others` counts all of them. `inDiff` is `true` when the use is a judged version (§2); an `unchanged` test in a touched file is not in the diff.
- Evidence order: XP006 `fingerprintDuplicated`, then `fingerprintUse` items; XP007 `fingerprintChanged`, `testPaired`, then `fingerprintUse` items.
- Lines are span start lines on that side. Fingerprints go through `FindingText.Quote` (they are source text), names and paths through `FindingText.Name` (Spec 004 §4.3).

Item texts:

| Item | Text |
|---|---|
| `fingerprintDuplicated` | "Fingerprint `F` is also on 2 other tests." / kept: "… other tests; this test had it before this change." (`1 other test` for one) |
| `fingerprintUse` | "`CartTests.AddsItem` in `tests/CartTests.cs` line 42 has the same fingerprint." (use name, §2) |
| `fingerprintChanged` | "Fingerprint changed from `F` to `G`." / "Fingerprint `F` removed." |
| `testPaired` | `name`, same name: "Same test name as before." / `name`, other name: "Paired with `OldTests.AddsItem` by method name after a class rename." / `body`: "Paired with `AddsItem` by body, 92 % similar." (`score` × 100, rounded down, invariant culture) |
| `fingerprintMissing` | "Added without a fingerprint." / other kinds: "Changed without a fingerprint." |

### 8.3 Messages

One sentence each (Spec 004 §4.3), the test not named. `FindingText.Sentence` cuts at 200.

| Rule | Case | Message |
|---|---|---|
| XP006 | introduced | ``Fingerprint `F` is also on `AddsItem`[ (and N more)].`` |
| XP006 | kept | ``Fingerprint `F` is also on `AddsItem`[ (and N more)]; this test already had it.`` |
| XP007 | changed | ``Fingerprint changed from `F` to `G`: the test's history stays under the old one.`` |
| XP007 | removed | ``Fingerprint `F` removed: the test's history stays under it.`` |
| XP007 | changed, duplicate fix | ``Fingerprint changed from `F` to `G`, fixing a duplicate: `F` stays on `AddsItem`[ (and N more)].`` |
| XP007 | removed, duplicate fix | ``Fingerprint `F` removed, fixing a duplicate: it stays on `AddsItem`[ (and N more)].`` |
| XP008 | — | ``No fingerprint, so a rename loses this test's history; run `xping fingerprint add`.`` |

`AddsItem` stands for the first cited use's use name (§2, §8.2); `N` counts the rest (`others − 1`, from `fingerprintDuplicated` or `fingerprintChanged`).

## 9. What the rules don't report

- Untouched tests (`unchanged`, or in files outside the change set), on any rule (Q1).
- A fingerprint moved to another test, by a swap (`A` takes `B`'s value and `B` takes `A`'s) or by a move with a single original (`A(F)` becomes `A(G)` plus a new `C(F)`): Spec 017 §4.1 pairs by fingerprint, so the test that took the value reads as renamed, and the one that kept the name as added (§14).
- Deleted tests: XP003's. A test deleted with its fingerprint is not a change of fingerprint.
- Adoption: a fingerprint added to a test that had none (§6.1).
- Markers in languages without a reader, outside the diff (§4.3).

## 10. Fixtures

### 10.1 Spec 003 fixtures

Through `TestChangeMatcher` (or `RuleSamples.PairByName` until Spec 017 ships, as Spec 028 §11.1), with an in-memory search built from the fixture's live head tests (`InMemoryFingerprintSearch.FromHead(facts)`; disabled tests left out):

| Fixture | Expected |
|---|---|
| `catalog`, `jest-weakened` | No XP006 or XP007: each fingerprint is on one test, kept on both sides (`jest-weakened`'s pairs by fingerprint). |
| every `samples/facts` fixture | XP008 on each judged version without a fingerprint, nothing else. The test lists the subjects per fixture. |

### 10.2 Unit cases (`Xping.Core.Tests/Rules/Fingerprints`)

Built in code with Spec 028's facts builder (`fingerprint` added) and hand-made `TestChange` lists with `PairedBy` and `Score`, so a case doesn't depend on the matcher's thresholds. `InMemoryFingerprintSearch` takes uses directly and records the values asked.

### 10.3 Search fixtures (`samples/fingerprints/`)

One folder per case with the repo's files and `expected.json` (value → uses; files parsed). The test commits the folder into a `TempGitRepo` (Spec 011) and runs both `ForCommit` and `ForWorkingTree`. It lives in `Xping.Analyzers.CSharp.Tests` (`FingerprintSearchFixtureTests`), since it needs the real C# reader, which `Xping.Core.Tests` can't reference. `expected.json` holds the inputs too: `values` (prefetched together, then each looked up), `untracked` (paths written after the commit), `generated` (bulk, binary and over-1 MiB files the test writes, so they aren't committed here), then `commit` and `workingTree` (`filesParsed`, uses per value or `tooCommon`). A file named `gitignore` becomes the repo's `.gitignore`: a real one would apply to this repository.

| Folder | Shows |
|---|---|
| `marker-kinds` | Attribute, `// xping:fp` comment, both with one value, a conflict (both values are uses), the same value in two classes and two files. |
| `text-only` | The value in a string literal, a plain comment, a block comment, a non-test method's attribute, and a marker cut off by a blank line: no use. |
| `prefix-value` | Values `abc` and `abcdef`: each finds only its own tests. |
| `unrelated-files` | Adding 50 test files without the value doesn't change `FilesParsed`. |
| `roles-and-case` | `tests/FooTests.CS` with the value: a use. `src/Helpers.cs` (production) with a `[Fact]` and the marker, and `tests/Snapshots/Foo.verified.cs`: no use. |
| `common-value` | Value `Test` in 1 001 test files: `Find("Test")` throws; a GUID prefetched with it is still found. |
| `other-languages` | A `.ts` file with `// xping:fp` and no reader: never read. A `.txt` file with the value: never read. |
| `skipped-files` | A binary file and a file over 1 MiB holding the value: skipped. |
| `untracked` | A new untracked file and an ignored one: `ForWorkingTree` reads the first only; `ForCommit` neither. |

### 10.4 Batch fixtures (phase 3)

Spec 027 §12's `samples/batch/` gets one folder per acceptance case, through the real analyzer, matcher and search:

| Folder | Expected |
|---|---|
| `xp006-copy-paste` | A test copied with its fingerprint into another file: XP006 `warn` on the copy; the original unchanged and silent. |
| `xp007-edited-in-place` | Same name, fingerprint edited: XP007 `warn`. |
| `xp007-q11-rename` | The Q11 example: test renamed, new GUID, timeout 250 ms → 2 s; paired by body: XP007 and XP002. |
| `xp007-duplicate-fix` | Two tests share a fingerprint on base; the copy gets a new GUID, the original keeps the old one: XP007 `info` only. |
| `xp007-ambiguous` | A renamed test with a new GUID among near-copies, `ambiguous` (Spec 017 §4.3): no XP007 (XP003 reports the deletion). |
| `xp008-new-test` | A new test without a fingerprint: XP008 `info`. |

Adding XP008 to `CheckRules` adds `info` findings to other batch goldens that touch unfingerprinted tests. Phase 1 regenerates them and the PR lists which changed.

## 11. Tests

- Judged: `AnUnchangedTestIsNeverJudged` / `ADisabledTestIsNeverJudged` / `ASkippedTestIsJudged` / `AMergeIsOneFinding` / `ResultsDoNotDependOnInputOrder`
- XP006: `ACopiedTestFiresAtWarn` / `ItsUntouchedOriginalIsSilent` / `AnEditedOriginalFiresAtInfo` / `APreExistingDuplicateOnAnEditedTestIsInfo` / `ADuplicateOutsideTheDiffIsFound` (search only) / `ADuplicateInTheDiffIsFoundWithoutTheSearch` (a language with no reader) / `ASplitPartCopyingTheFingerprintFiresAtWarn` / `TwinDeclarationsAreOneTest` / `AnUnchangedTestCountsAsAUse` / `ADisabledTestIsNotAUse` / `AtMostTenUsesAreCited`
- XP007: `SameNameNewFingerprintFires` / `AClassRenameWithANewFingerprintFires` (member name) / `ABodyPairWithANewFingerprintFires` / `ARemovedFingerprintFires` / `AContainmentPairNeverFires` / `AFingerprintPairNeverFires` / `AddingAFingerprintIsAdoption` / `AnAmbiguousCandidateNeverFires` / `ADuplicateFixIsInfo` / `AUseInAnUnseenChangedFileIsNotEstablished` / `ATooCommonValueGatesXP007AndSkipsXP006` / `ALosingCommentMarkerIsNoFix` / `TheFixNamesAnEstablishedUse` / `AUseOfADisabledHeadTestIsDropped` / `AValueMovedOnlyToIntroducedTestsIsNoFix` / `ACopyThatKeepsTheOldValueIsStillXP006` / `ADisabledSideIsIgnored`
- XP008: `AnAddedTestWithoutAFingerprintFires` / `AModifiedTestWithoutAFingerprintFires` / `ARemovalIsReportedOnlyByXP007` (a renamed test, a split successor, a merge with a predecessor) / `ASplitPartWithoutAFingerprintFires` / `AMergeWithoutAPredecessorFires` / `ATestWithAFingerprintIsSilent`
- Finding: `MessagesMatchTheExamples` (every §8.3 row) / `TwoCopiesGetTwoIds` / `FingerprintsAreQuoted` (a hand-written value with backticks and control characters) / `TheScoreIsRoundedDown`
- Prefetch: `FingerprintValuesCoverEveryValueTheRulesAsk` (fake search fails on any other value, over every §10 case)
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic`, `AssertHistoryInvariant` over every §10.1–§10.2 case.
- Search fixtures (`Xping.Analyzers.CSharp.Tests`, phase 2, §10.3): `EveryFingerprintFixtureMatchesItsExpectedFile` (both modes) / `EveryFingerprintFolderTheSpecListsExists`
- Search (`Xping.Core.Tests/Changes`, phase 2, with a line-based fake reader): `AnUpperCaseExtensionIsSearched` / `AFileThatIsNotATestIsNoUse` / `ACommonValueFailsOnlyItself` / `AReaderOrIoErrorFailsOnlyFind` / `AValueStartingWithADashIsAPattern` / `ManyValuesSplitIntoSeveralCalls` / `AFileIsParsedOnceForManyValues` / `AGitFailureFailsOnlyFind` / `NoMatchIsAnEmptyList`
- Reader (`Xping.Analyzers.CSharp.Tests`, phase 2): `TheReaderListsEveryRawMarkerValue` (Spec 012's `marker-conflicts`) / `TheReaderMatchesTheFactsNameAndSpan`
- `Xping.Cli.Tests`: the existing `TheRuleListMatchesTheCatalog` covers the new entries.

## 12. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules/Inputs/IFingerprintSearch.cs` | `Find(string, CancellationToken)`; `FingerprintUse.Resolved`; `FingerprintTooCommonException`; doc comments per §4.1. |
| `Xping.Core/Rules/RuleCatalog.cs` | XP007 declares `changedFiles` (required). |
| `Xping.Core/Facts` | New: `IFingerprintMarkerReader`, `MarkedTest` (§4.2). |
| `Xping.Core/Changes` | New: `GitFingerprintSearch` (§4.4). |
| `Xping.Core/Rules/Fingerprints/` | New: `FingerprintDuplicatedRule`, `FingerprintChangedRule`, `FingerprintMissingRule`; internal `FingerprintUses` (§5.1, §6.2: search plus in-diff uses, minus self), `FingerprintText` (§8); public `FingerprintValues` (§4.5). |
| `Xping.Analyzers.CSharp` | New: `CSharpFingerprintMarkerReader` (§4.2). |
| `Xping.Cli/Rules/CheckRules.cs` | Adds XP008 (phase 1), XP006 and XP007 (phase 2). |
| `Xping.Cli/Analysis` | `DiffAnalysis` (Spec 027 §9) gains `Classification` (the `ClassificationOptions` it loaded the change set with). `FingerprintSearches.Create(diff, git, repoRoot, readers, time, ct)` reads it, the head commit and the `TestChanges`: `ForCommit` on the head commit or `ForWorkingTree` for `WorkingTree` mode, then `Prefetch`. It returns the search and the prefetch time (`PreparedSearch`); the caller adds the time to the `analysis` entry of `DiffAnalysis.Stages` (`FingerprintSearches.WithPrefetchTime`) before passing them on (Spec 027 §5.4). The readers are `CheckAnalyzers.MarkerReaders`, carried on `AnalyzerSet.MarkerReaders`. `check` (Spec 038) and `analyze` (Spec 027) pass it to `CheckEvaluation`; `analyze` does from phase 2, `check` when Spec 038 runs the diff pipeline. |
| `Xping.Core/Changes/FileClassifier.cs` | `ExtensionsOf(language)`: the extensions `LanguageOf` maps to a language, for the search's pathspecs (§4.4). |
| `Xping.Analyzers.CSharp/CSharpTestAnalyzer.cs` | The facts' span computation is shared as `DeclarationSpan`, so the reader's spans are the facts' (§4.2). |
| `tests/Xping.Core.Tests/Rules/Fingerprints/`, `…/Changes/` | §11, with `InMemoryFingerprintSearch`. |
| `samples/fingerprints/`, `samples/batch/`, `samples/README.md` | §10.3 (phase 2), §10.4 (phase 3). `.gitattributes` keeps `samples/fingerprints/` at LF, so spans don't move. |
| `docs/reference/` | Nothing here: rule pages are generated by Spec 046 from the catalog and the rule's guide (`Xping.Core/Rules/Guides`), written from this spec. A PR that changes the rule's behaviour updates its guide and regenerates. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

## 13. Decisions

| Question | Decision |
|---|---|
| "A test in the diff takes part" (breakdown) | Judged versions: live head versions of changes that aren't `unchanged` (§2). Uses come from the whole head, `unchanged` tests included. |
| Pre-existing duplicate on an edited test | Reported, ceiling `info` (§5.1). The diff didn't make it, so it never gates; the test was touched, so it is worth saying. A copy made in the diff is `introduced` and gates. No base-side search needed. |
| Duplicate fix (breakdown: "reported as info") | XP007 with ceiling `info` (§6.2), as Spec 004 §4.5 already says, but only when the old value stays on an established test. Not an XP006 finding: the test no longer carries the duplicate. |
| Which files are searched | `Test` files by the command's classification, as the identity scan (§4.4). A fixture the config excludes isn't a test. |
| Removed fingerprint | XP007 "removed" (§6.1): history is lost just as with a change (Spec 002 §8). XP008 stays silent on it. |
| What a use is | Any raw marker value on a live test (§4.2), not only the resolved fingerprint. A value written on two tests was copied, whichever marker wins. |
| Lookup cost | One `git grep` for all values, limited to extensions with a reader, then one `cat-file` and one parse per matched file (§4.4). Prefetched in the analysis stage (§4.5). |
| A git failure | Fails XP006 and XP007 only (XPD030), never the check (§4.4). |
| Non-C# languages | Uses in the diff come from facts (§4.3); uses outside the diff need a reader, which Specs 072–074 add. |
| Confidence | `high` for all three. Q11 decided that a body pair with a new fingerprint is XP007 without more checks. |
| Evidence source for uses outside the diff | `diff` (§8.1): read from the checked commit. No new source value. |

## 14. Risks

- **Fingerprint swaps and moves** (§9): `A` and `B` exchange values, or `A`'s value moves to a new `C` while `A` gets a fresh one. Spec 017 pairs by fingerprint, so they read as renames and XP007 is silent; XP001 may then compare unrelated tests. It takes a deliberate edit, not a copy. A later rule could flag a fingerprint pair whose old name still exists on head.
- **NUnit overloads** sharing a copied value have one name in one file, so they read as twins (§5.1). Missed.
- **A copy in a file the analyzer couldn't read** (a `notAnalyzed` side, a capped file, Spec 011 §7.2) isn't judged. Its original, if edited, gets only `info`. The search finds the copy only when the file parses.
- **UTF-16 files**: `git grep -I` treats them as binary and a UTF-8 pattern can't match them, so their tests are never uses, though the analyzer reads them (Spec 011 §7.4). A copy of a test in a UTF-16 file is missed; a duplicate fix whose other half is there gates. Rare in C# repos.
- **Slug fingerprints that are too common** (§4.4) are skipped by XP006 and always gate in XP007. Hand-written values are rare; `xping fingerprint add` writes GUIDs.
- **A copy in a capped or unanalyzed changed file** is a use for XP006 but never established for XP007 (§2), so a real duplicate fix whose other half is in such a file gates.
- **A matched file that doesn't parse** gives no uses. XP007 then fires at `warn` on a duplicate fix whose other half is in that file. Rare: such a file fails the build.
- **Partial clones**: `git grep` on a commit reads every matched-extension blob. In CI a partial clone fetches them lazily (slow). `--local` greps the working tree, and batch refuses partial clones (XPD047, Spec 027 §5.1). Spec 038's benchmark measures grep on a commit; if it misses the target, `check` in CI can grep the working tree when it is clean and at the head commit.
- **Body pairs can be wrong** (Spec 017 §15). A wrong body pair between a deleted test and an unrelated new one with its own fingerprint fires a false XP007 `warn`. Spec 065 measures it.
- **XP008 volume**: a PR that adds 200 tests without fingerprints gets 200 `info` findings. Reporters (Specs 034–036) group by rule.

## 15. Conflicts found while writing this spec

- **XP007's inputs** didn't include `changedFiles`; it needs them to tell an unseen changed file from an untouched one (§2, §3). Spec 004 §3.3 updated.
- **Spec 004 §4.5** listed XP007's ceiling as "the old fingerprint is still in use elsewhere" and no XP006 ceiling. Narrowed to an established use (§6.2); XP006 kept added (§5.1). Spec 004 updated.
- **Spec 018 §3.4** said the search reads the checkout. It reads the head commit, or the working tree in `--local`. Spec 018 updated.
- **Spec 027 §9's `DiffAnalysis`** had no classification options for the search. It gains `Classification`. Spec 027 updated.
- **Spec 004 §7.6** said `Find` returns "tests on head" with no token, and didn't say whether the searched test is in the list or what counts as a marker. `Find` takes a token; the list holds every live test with the value in any marker, the searched one included, each saying whether the value is its resolved fingerprint (§4.1). Spec 004 updated.
- **Spec 004 §7.1** said "XP006 and XP008 look at tests whose body didn't change". XP008 doesn't judge `unchanged` tests (Q1); XP006 counts them as uses only. Spec 004 updated.
- **Spec 012 §9.7** had Spec 033 call `CSharpTestDiscovery.Discover` directly, which `Xping.Core` can't reference. It goes through `IFingerprintMarkerReader` (§4.2). Spec 012 updated.
- **Spec 027 §5.4** said the search is `null` until Spec 033 ships, with one grep per value. It is `GitFingerprintSearch.ForCommit`, prefetched with one grep for all values (§4.4). Spec 027 updated.
- **The breakdown** didn't say whether a pre-existing duplicate on an edited test gates, or what a removed fingerprint gives. Ceiling `info` (§5.1) and XP007 "removed" (§6.1). Breakdown updated.
- **Pre-spec §7** says duplicate detection "needs a repo-wide registry". Superseded by Q12 (targeted lookup); the pre-spec isn't edited.
- **Breakdown dependencies** listed 002, 004, 012, 017. The rules also need 003 (facts), 011 (`GitRunner`, language map, decoding), 018 (rule list), 027 (batch search, fixtures) and 028 (facts builder). Updated.

## 16. Implementation phases

Built on `feat/spec-033-fingerprint-integrity` off `main`, one branch per phase (`phase/spec-033-fingerprint-integrity/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Rules | `1-rules` | §2, §3, §5–§9: the three rules, `FingerprintValues`, `IFingerprintSearch.Find`'s token, `InMemoryFingerprintSearch`; the XP008 `CheckRules` line and regenerated goldens; §10.1, §10.2. | Judged, XP006, XP007, XP008, finding, prefetch; the harness. | — (Spec 028 phase 1 [facts builder]; Spec 017 phase 1; Spec 018 phases 1–2) |
| 2. Search | `2-search` | §4: `IFingerprintMarkerReader`, `CSharpFingerprintMarkerReader`, `GitFingerprintSearch`, `FingerprintSearches` in the CLI; the XP006 and XP007 `CheckRules` lines; §10.3. | Search, reader. | 1 (Spec 011 phase 2 [`GitRunner`]; Spec 012 phase 1 [`Discover`]; Spec 027 phase 1 [`CheckEvaluation`]) |
| 3. Batch fixtures | `3-batch` | §10.4. | The batch goldens. | 2 (Spec 027 phase 1; Specs 012, 014, 017 phase 2 built) |

Phase 1 runs on hand-written facts and an in-memory search. Review §5.1's kept/introduced split and §6.2's duplicate fix as closely as the code: they decide what can gate.
