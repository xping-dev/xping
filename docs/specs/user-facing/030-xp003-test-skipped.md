---
spec: "030"
status: in-progress
depends_on: ["002", "003", "004", "008", "011", "015", "017", "018", "019", "025", "027", "028"]
---

# Spec 030: Rule XP003 — Test Skipped or Deleted

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-030-rule-xp003--test-skipped-or-deleted) (pre-spec §3, §4 Problem 2; Q7, Q16, Q17, Q25, Q28). This file says exactly what to build.
> Contract: the rule class `TestSkippedRule` in `Xping.Core/Rules/TestSkipped`, its evidence kinds and messages (§9), and the flakiness keywords (§6). Project: `Xping.Core`, plus one line in `Xping.Cli`. Internal: no public schema. Evidence kinds reach Spec 007's check result, where readers ignore kinds they don't know.
> No new diagnostic, exit code, config key or package. One catalog change: XP003 also declares `changedFiles` as an optional input (§3).

## 1. Summary

XP003 flags a test that stopped running. It reads Spec 017's test changes and reports three signals:

- **skipped**: a paired test gained a skip, or its skip got wider (§5.1);
- **disabled**: a paired test is no longer a test: commented out, compiled out, or its test attribute removed (§5.2, Spec 015 §10);
- **deleted**: an old test with no new version (§5.3).

It then checks a **flakiness claim** (Q28). When the skip reason, the PR title or description, or a commit message says the test is flaky (§6), XP003 compares that with history (§7). Pre-spec §4 Problem 2 is the bar:

> Test skipped as flaky, but 0 failures in 380 runs on `main`.

Rules of thumb, as in Specs 028 and 029: **a test missing from the results is "not run", never skipped or deleted** (Q25). XP003 reads source, not results. **A claim is evidence, not a reason**: it adds words, never a finding, a level or a confidence (Q28). And **history never decides** (Q7, Spec 004 §8).

## 2. Conventions

As Spec 004 §2 and Spec 028 §2 (group, side). Also:

| Term | Meaning |
|---|---|
| Live | A test version without `disabled` (Spec 003 §3.8). |
| Scope | A skip's reach: `test` (the whole test), or `cases` when `skip.cases` is set (Spec 003 §3.7). `cases` < `test`. |
| Firmness | `conditional` when `skip.conditional` is set, else `unconditional`. `conditional` < `unconditional`. |
| Claim source | One text a claim can come from: the new skip's `reason`, the PR title, the PR description, or one commit message (§6). |
| Short name | For C#, Spec 017 §4.2 step 4's member name: the part of `name` after its last `.`. Spec 017 defines no member name for other languages, so there it is the whole `name` until Specs 072–074 define one. |
| History versions | The old versions XP003 reads history for (§7.1). |

## 3. Descriptor and inputs

The catalog row is Spec 004 §3.3's, with one more optional input: `XP003`, slug `test-skipped`, title "Test skipped, disabled or deleted", category `weakening`, default `warn`, not locked, inputs `testChanges` (required) · `baselines`, `pullRequestText`, `changedFiles` (optional).

- **`changedFiles`** is new. The breakdown says a deletion together with its production code "names the deleted class" (Q17). `ClassUnderTest` (Spec 018 §5.1) says the class changed, not that its file was deleted. XP003 reads `ChangedFile.File.Status` for the `Paths` it lists (§8.2). Spec 004's row and `RuleCatalog` gain it.
- **`pullRequestText`** feeds only the claim (§6). Spec 008 fills title and description; Spec 011 fills commit messages. `--local` has commit messages only. ADO without a token has no title or description. Null: claims come from skip reasons only.
- **`baselines`** feed only the history evidence and the verdict (§7). Without them XP003 is diff-only: same findings, same levels.
- **Not read**: `results`. A test that a partial run didn't execute (a monorepo job that ran one project, Q25) has no effect on XP003. Spec 006 records it as not run.

## 4. Changes XP003 reads

XP003 reads every change of `context.TestChanges`, in two parts:

- **Paired**: `ChangeGroups.Of(context.TestChanges)` (Spec 028 §4). A group whose primary change is `unchanged` is skipped: its facts are equal, so no skip or disabled state changed. In any other group, **each new version** is judged on its own (Spec 017 §9: a skip added to one split piece is that piece's). A new version's **change** is the group's change whose `New` is that version. For a merge, all the group's changes share it, and the primary change is used.
- **Deleted**: every change of kind `deleted`. Merge sources and split parents are never `deleted` (Spec 017 §6), so they are not reported here.
- `added` changes are ignored. A new test that is skipped or disabled never ran.

Each new version or deleted change yields at most one signal, so one finding per subject (Spec 004 §5). A merge's versions fold into one subject (Spec 004 §4.1).

## 5. Signals

### 5.1 Skipped

For a **live** new version `v` with `skip` set, compare it with each **live** old version `o` of its group. `v` **widens** `o` when:

- `o` has no `skip`; or
- `v`'s scope ≥ `o`'s scope and `v`'s firmness ≥ `o`'s firmness, and at least one of them is strictly greater.

It fires when `v` widens at least one old version. The **compared old version** is the first such `o` in group order. A group whose old versions are all disabled is a re-enabled test: nothing fires.

| Old `skip` | New `skip` | Result |
|---|---|---|
| none | any | **added** |
| `cases` | `test`, same or firmer | **widened** (scope) |
| `conditional` | `unconditional`, same scope | **widened** (firmness) |
| `test`, `conditional` | `cases`, `unconditional` | nothing: one is narrower, one is firmer |
| equal scope and firmness | — | nothing, whatever the `how` or `reason` |
| any | none | nothing: the test runs again |

- `how` is not compared. `attribute`, `explicit`, `runtime` and `inconclusive` all stop the test from running in CI. A change from `[Ignore]` to `[Explicit]` is not a new skip.
- A case skip that skips one more case is not seen: Spec 015 §8.2 doesn't record which cases (§15).
- A skip that Spec 015 doesn't see (`[SetUp]`, base classes, CI filters) reads as live (Spec 015 §17).

**Confidence**: `high` when `v`'s skip is unconditional; `medium` with ceiling `info` when it is conditional. A conditional skip may never fire in CI (`Skip.If(!OperatingSystem.IsWindows())`), and the facts can't tell.

### 5.2 Disabled

A new version `v` with `disabled` set fires when its group has at least one **running** old version: live, and without an unconditional whole-test skip. The compared old version is the first running one in group order.

- Old disabled and new disabled: nothing. The test wasn't running before.
- Old skipped (unconditional, whole test) and new disabled: nothing, for the same reason. An old conditional or case skip still ran in part, so disabling it fires.
- Old disabled and new live: nothing. The test runs again.
- In practice the group is a pair: Spec 017 §5 keeps disabled tests out of splits and merges.

**Confidence**: `high`, for every `how`. Replacing `[Fact]` with an unknown custom attribute reads as `attributeRemoved` (Spec 015 §17): a false XP003 at `high` when the custom attribute still runs the test. Accepted (§16): XP003 can't see attributes on a disabled test, and removing `[Fact]` is a common way to silence one.

### 5.3 Deleted

A `deleted` change whose `Old` is running (§5.2) fires. A deleted disabled test, or one with an unconditional whole-test skip, wasn't running: nothing. Deleting dead tests is cleanup.

- **Ambiguous**: `AmbiguousWith` is not empty (Spec 017 §4.3). The test may have been renamed to one of them. The message names them (§9.3).
- **Confidence**: `high` when `AmbiguousWith` is empty; `medium` with ceiling `info` when it isn't.

Deleted tests the matcher hides (a `notAnalyzed` head side in the same language, the cap: Spec 017 §3, §8) are never seen. A test folded into a parameterized test reads as deleted (Spec 017 §15); §16 lists it.

## 6. Flakiness claims

### 6.1 Keywords

`FlakinessClaims.Keywords`, a code constant, not config (Spec 005 §6.7):

```
flaky, flake, flakiness, intermittent, unstable, randomly fail
```

The breakdown's five, plus `flakiness`, which no other keyword's prefix matches. Spec 065 measures them.

A keyword **matches** a text at a position when:

- the text at that position equals the keyword, compared per UTF-16 code unit with `char.ToLowerInvariant` on both sides, where any run of whitespace (`char.IsWhiteSpace`) other than `\n` and `\r` in the text matches the one space in `randomly fail`, so a match never spans two lines;
- the position is the start of the text or follows a code unit that isn't a letter, digit or `_` (as §6.2's word rule), so identifiers like `retry_flaky_tests` are not claims.

Anything may follow, so `flakes`, `flakey`, `intermittently` and `randomly failing` match. `unflaky` and `snowflake` don't. No negation is read: "not flaky" is a claim (§16). The match is linear in the text, and no regex runs over untrusted text.

### 6.2 Sources

A claim source matches when any keyword matches anywhere in it. Sources, in **source order**:

1. the new skip's `reason` (skipped signals only; Spec 015 §6 keeps it verbatim);
2. `PullRequestText.Title`;
3. `PullRequestText.Description`;
4. `PullRequestText.CommitMessages`, oldest first.

Sources 2–4 are **PR sources**. A PR source **names** a test when it holds the test's short name, compared ordinal and case-sensitive, with no letter, digit or `_` directly before or after it. `RefundsOrder` names `Acme.Tests.OrderTests.RefundsOrder`; `refundsorder` and `RefundsOrderTwice` don't.

### 6.3 Which claim a finding gets

PR text is about the whole PR, and XP003 can't tell which test it means. So:

- A finding's **own claim** is its skip reason, when it matches.
- A matching PR source is **naming** when it names the subject test of any change in `context.TestChanges` (not only XP003's findings: "fix flaky OrderSync" is about `OrderSync` even when it was only modified). Otherwise it is **general**.
- A finding gets every naming source that names its own test. When none names it, it gets every general source.
- `targeted` (§9.2) is true when the run has at least one naming source.

So a title "Skip flaky tests on CI" still reaches `TaxTests` when a commit names only `RefundsOrder`.

The **cited claim** is the finding's own claim when it has one. Otherwise it is the first PR source that applies, in source order. A finding cites one claim, and one `flakinessClaim` item (§9.2) holds it.

So "Skip RefundsOrder, it's flaky" in a PR that skips `RefundsOrder` and deletes `LegacyExport` gives the claim to `RefundsOrder` only. "Skipping flaky tests" in a PR with two skips gives it to both.

### 6.4 Excerpt

The claim's **excerpt** is the line of its source (split on `\n`, `\r` dropped) that holds its first match. When the match starts more than 40 code units into the line, the excerpt starts 30 code units before the match, moved one back if it would split a surrogate pair, with a leading `…`. In text it goes through `FindingText.Quote` (code span, collapsed, cut at 80). In `data` it is the same string with whitespace and control characters collapsed and trimmed, cut as `Quote` cuts it, without the code span.

Markdown, HTML and mentions in PR text stay inert. They sit inside a code span, and reporters render code spans as code (Spec 004 §2). The `hostile-claim` case (§12.3) pins this for every reporter (Specs 034–037).

## 7. History

Only when `context.Baselines` is not null. Everything here is `source: history` or `verdict` (Spec 004 §4.4), so it changes text only (§10).

### 7.1 History version and groups

- **History versions**: the old versions the signal compared against: for a skip, every old version it widens (§5.1); for a disabled test, every running old version (§5.2); `Old` for a deletion. A merge can have several, so a flaky source can't hide behind a clean one. History was recorded under the old tests' keys, so a renamed test without a fingerprint still finds it.
- **Baselines**: per history version, `Baselines.ForDeclaration(DeclarationKeys.Of(version.Test))`, then `BaselineStatistics.Group`, then `Combine` per group (Spec 025 §6.1: cases summed, runs from the largest case). A **group** below is one history version in one environment key and target. Groups are ordered by history version (group order), then `Group` order.
- **Groups with a confidence**: those whose `failureHistory` builder doesn't return null (Spec 025 §7: at least 5 runs). None: no history evidence and no verdict, and the message reads as diff-only.

XP003 doesn't read results, so all environments count. A flaky test is flaky wherever it ran.

### 7.2 Cited group

Spec 025 §6.2's rule, made exact:

- **Clean**: every group, with a confidence or not, has 0 first-attempt failures (`flaky` + `fail`, Q16). The cited group is the one with a confidence and the most `Runs`.
- **Failing**: some group with a confidence has first-attempt failures. The cited group is the one, among groups with a confidence, with the most first-attempt failures, then the highest first-attempt rate.
- **Unclear**: only groups below the floor have failures. No group is cited: no history evidence, no verdict, and the message reads as diff-only. Citing "0 failures in 380 runs" next to 3 failures in 4 Windows runs would hide them, and 4 runs are too few to cite (Spec 025 §7).
- Ties go to the first group in §7.1's order (history version, then environment key, then target).

So 6 `flaky` runs in 380 is not "0 failures" (Q16). A clean Linux history never hides a Windows group that fails, however few its runs.

### 7.3 Verdict

Only when the finding has a cited claim (§6.3) and a cited group:

| Verdict | When | Meaning |
|---|---|---|
| `notFlaky` | Clean | History doesn't back the claim. |
| `flaky` | Failing, and the cited group has `flaky` runs (failed, then passed on retry) | History backs the claim. The message asks for an issue link. |
| `failedNotFlaky` | Failing, with only final failures in the cited group | History shows failures, but none passed on retry: a breakage, not flakiness. No issue-link advice. |

The level is the same either way (Q7, Q28). `notFlaky` doesn't raise it, and `flaky` doesn't lower it. A flaky test that is skipped still stops running, and the suppression with a reason is how a team accepts it (Spec 019).

Without a claim there is no verdict. The `failureHistory` item is still cited, so a reviewer sees "0 failures in 380 runs" next to any skip, disable or deletion.

### 7.4 Cited evidence

- `failureHistory` (Spec 025 §8.1) for the cited group.
- `flakinessVerdict` (§9.2) when there is a verdict.

**`historyConfidence`**: the cited `failureHistory`'s confidence, `ForRuns(Runs)` (Spec 025 §7). Problem 2 (380 runs) gets `{ high, 380 }`.

## 8. Finding

### 8.1 Shape

- **Subject**: `TestSubject.From(change)`, the change of §4. **ID**: `FindingIds.ForTest("XP003", change.Subject, changes, null)`; no rule discriminator.
- **Confidence**: from the signal (§5). A claim, history or production code changing in the same diff never changes it (Q7, Q17, Q28).
- **Locations**, in this order, without duplicates:
  - skipped: the new skip's `span` on head; then the head test span.
  - disabled: the head span of the disabled declaration; then the compared old version's test span on base.
  - deleted: the old test span on base; then the head test span of each `AmbiguousWith` version, in its order.
  Built with `FindingLocation.From`, as Spec 028 §9.1 does (`headPath` for a base location in a renamed file).
- **Evidence order**: the signal item (`testSkipped`, `testDisabled` or `testDeleted`); `flakinessClaim`; `classUnderTestChanged`; `failureHistory`; `flakinessVerdict`.

### 8.2 Class under test

As Spec 028 §9.2: a `classUnderTestChanged` item when `change.ClassUnderTest.Changed` is `true`. XP003 adds one key: `deletedPaths`, the paths in `ClassUnderTest.Paths` whose `ChangedFile` in `context.ChangedFiles` has `File.Status` `Deleted`, in `Paths` order. Left out when `ChangedFiles` is null or none was deleted. The message then names the deleted files, not "the class was deleted": `Paths` match by simple name and the `I` prefix (Spec 018 §5.3), so a deleted `IFeeCalculator.cs` doesn't mean `FeeCalculator` is gone.

Deleting a test with its class is not lowered (Q17, Spec 004 §4.5). The suffix tells a reviewer why the test went.

Inline suppressions come from the subject version on head only (Spec 019 §6.1). A skipped test takes `// xping:ignore XP003: …` like any test. A disabled test carries its own suppressions (Spec 015 §10.1), so a comment above a commented-out test applies. A deleted test has no head version: it is suppressed in `.xping.yml`, and a `test` entry new in the PR doesn't apply to it until merged (Spec 005 §6.2).

## 9. Evidence and messages

### 9.1 Numbers

Spec 025 §8.4 (invariant culture, percentages with at most one decimal, `<0.1 %` and `>99.9 %`). 1 of 2000 is 0.05 %, which rounds half away from zero to "0.1 %"; "<0.1 %" is for rates below 0.05 %.

### 9.2 Evidence kinds

| Kind | Source | When | `data` keys |
|---|---|---|---|
| `testSkipped` | `diff` | §5.1 | `change` (`added`, `widened`), `how`?, `scope` (`test`, `cases`), `conditional`, `reason`?, `oldScope`?, `oldConditional`?, `newLine` |
| `testDisabled` | `diff` | §5.2 | `how`?, `oldLine`, `newLine` |
| `testDeleted` | `diff` | §5.3 | `oldLine`, `fileDeleted`, `ambiguousWith`? (facts `name`s, in `AmbiguousWith` order) |
| `flakinessClaim` | `diff` for a skip reason, `pullRequest` otherwise | §6.3 | `from` (`skipReason`, `title`, `description`, `commitMessage`), `keyword`, `excerpt`, `namesTest`, `targeted` |
| `classUnderTestChanged` | `diff` | §8.2 | `type`, `paths`, `deletedPaths`? |
| `failureHistory` | `history` | §7.4 | Spec 025 §8.1, plus `environmentKey`, `target`? and `test` (the history version's facts `name`), so `data` says where the numbers come from with or without a verdict |
| `flakinessVerdict` | `verdict` | §7.3 | `verdict` (`notFlaky`, `flaky`, `failedNotFlaky`), `firstAttemptFailures`, `runs`, `caseRuns`?, `environmentKey`, `target`? |

- `?` keys are left out when there is no value: `how` when the fact has none (Spec 003 §5), `reason` when the skip has none (an empty reason counts as none, in text too), `oldScope` and `oldConditional` for `added`, `ambiguousWith` when empty, `deletedPaths` when empty, `target` when the group has none.
- `keyword` is the keyword of the source's first match by position, the one the excerpt shows (§6.4); at one position, the first in §6.1's list. `namesTest` says whether the source names this test (§6.2); it is always `false` for a skip reason. `targeted` says whether PR claims were targeted in this run (§6.3).
- `flakinessVerdict` uses Spec 025 §8.1's keys with their meaning: `runs` is the largest case's `Runs`, `caseRuns` is `Trials` and is written only when cases were combined, and `firstAttemptFailures` counts over `caseRuns` when it is there. The cited `failureHistory` item and the verdict always agree.
- Lines are the start line of a span on that side: `testSkipped.newLine` is the skip's span (a runtime skip sits inside the body), `testDisabled.newLine` the disabled declaration's, and every `oldLine` the old test's. Source text, reasons, excerpts and names go through `FindingText` (Spec 004 §4.3): reasons and excerpts with `Quote`, test and type names with `Name`.

Item texts:

| Item | Text |
|---|---|
| `testSkipped` added | "Skip added by an attribute: `flaky`." / by `how`: "by an attribute", "as explicit", "at run time", "as inconclusive"; none: "Skip added." Conditional: "… under a condition …". Cases: "Skip added to some cases …". Without a `reason` the text ends after the `how` part: Spec 015 §6 leaves `reason` absent both when there is none and when it can't be read (a constant from another file), so XP003 never says "no reason". |
| `testSkipped` widened | "Skip widened from some cases to the whole test." / "Skip no longer depends on a condition." (scope wins when both changed) |
| `testDisabled` | "Test commented out." / "Test compiled out by a constant-false `#if`." / "Test attribute removed: the method no longer runs as a test." / none: "Test disabled." |
| `testDeleted` | "Test deleted." / "Test deleted along with its file." / ambiguous: "Test deleted; it may have been renamed to `B`." (one name) / "… to one of `A`, `B` and 2 more." Both: "Test deleted along with its file; it may have been renamed to `B`." Short names (§2), as in the message. |
| `flakinessClaim` | "The skip reason says flaky: `flaky`." / "The PR title says flaky: `…`." / "The PR description says flaky: `…`." / "A commit message says flaky: `…`." The keyword phrase is always "says flaky". |
| `classUnderTestChanged` | "`FeeCalculator` also changed in this diff." / with `deletedPaths`: "`FeeCalculator` also changed in this diff: `src/Billing/FeeCalculator.cs` deleted." (first path; ` and 2 more` when more) |
| `flakinessVerdict` `notFlaky` | "History doesn't back the claim: 0 failures in 380 runs on `main`." |
| `flakinessVerdict` `flaky` | "History backs the claim: 23 of 380 runs on `main` failed first time (6.1 %), so link an issue to track it." |
| `flakinessVerdict` `failedNotFlaky` | "History shows failures but no retry passes: 1 of 2000 runs on `main` failed first time (0.1 %)." |

### 9.3 Message

One sentence (Spec 004 §4.3), the test not named (Spec 028 §9.3):

```
<change>[ as flaky][: <reason>][ (or renamed to <names>)][<history>][ (low confidence)].[ <type> also changed[: <path> deleted].]
```

| Part | Text |
|---|---|
| change (skipped) | ``Test skipped`` / ``Test made explicit`` (`explicit`) / ``Test made inconclusive`` (`inconclusive`); conditional: ``… under a condition``; cases: ``Some cases skipped`` and so on; widened: ``Skip widened to the whole test`` / ``Skip made unconditional``; scope wins when both changed |
| change (disabled) | ``Test commented out`` / ``Test compiled out`` / ``Test attribute removed`` / ``Test disabled`` |
| change (deleted) | ``Test deleted`` |
| `as flaky` | when there is a cited claim |
| `: <reason>` | skipped only, when the skip has a `reason` and there is no cited claim: the reason, quoted. With a cited claim it is left out: the claim says why. |
| `(or renamed to <names>)` | ambiguous deletion: one name, ``one of `A`, `B` ``, or ``one of `A`, `B` and 2 more``. Each is the candidate's short name (§2) through `FindingText.Name`; `data` keeps the full names. |
| history, clean, with a claim | ``, but 0 failures in 380 runs on `main` `` |
| history, failing, with a claim | `flaky`: ``; 23 of 380 runs on `main` failed first time (6.1 %): link an issue``; `failedNotFlaky`: ``; 1 of 2000 runs on `main` failed first time (0.1 %), none passed on retry`` |
| history, no claim | ``; 0 failures in 380 runs on `main` `` / ``; 23 of 380 runs on `main` failed first time (6.1 %)`` |
| `(low confidence)` | when `historyConfidence.level` is `low` (Spec 025 §7: 5–29 runs) |
| `<type> also changed[: <path> deleted].` | when `classUnderTestChanged` is there (§8.2); the deleted part names the first of `deletedPaths` (` and N more`) |

The history phrase is Spec 025 §8.1's first clause without its final period: "0 failures in 380 runs on `main`", "23 of 380 runs on `main` failed first time (6.1 %)", and for cases "0 failures in 1900 runs of 5 variants on `main`". The retry and streak clauses stay in the `failureHistory` item.

`FindingText.Sentence` cuts it at 200, so the class suffix goes first when space runs out.

Examples:

- Problem 2: ``Test skipped as flaky, but 0 failures in 380 runs on `main`.``
- Without history: ``Test skipped as flaky.`` The same for a skip without a reason whose claim comes from the PR title.
- Confirmed: ``Test skipped as flaky; 23 of 380 runs on `main` failed first time (6.1 %): link an issue.``
- No reason, no claim, no history: ``Test skipped.``
- No claim: ``Test skipped: `waiting for the tax service sandbox`; 0 failures in 380 runs on `main`.``
- ``Test commented out.`` / ``Test deleted (or renamed to `RefundsOrder_Partial`).`` / ``Test deleted. `LegacyExporter` also changed: `src/Legacy/LegacyExporter.cs` deleted.``

## 10. History and claim invariance

Spec 004 §8 holds by construction: findings, subjects, locations, confidence and ceiling come from the facts only (§4, §5, §8). `failureHistory` is `history`, `flakinessVerdict` is `verdict`, and only the message tail and `historyConfidence` depend on them. `AssertHistoryInvariant` runs over every fixture and unit case.

The claim holds the same way for Q28. `PullRequestText` changes only the `flakinessClaim` item, the `flakinessVerdict` item and the message. `TheClaimNeverChangesALevel` runs every unit case with and without PR text and compares everything else.

Spec 018 §3.4's retry covers a hostile baseline: if XP003 throws with history, it runs again without.

## 11. What XP003 doesn't report

- A test missing from the results: "not run" (Q25). XP003 doesn't read results (§3).
- A skip removed, a skip's reason or `how` changed, a narrower skip, one more skipped case (§5.1).
- Added tests that are skipped or disabled; a disabled test deleted, kept disabled, or re-enabled.
- Skips Spec 015 can't see: setup, fixtures, base classes in other files, data built in code, `runsettings`, CI filters (Spec 015 §17). Filter changes in pipelines and test configs are XP010's (Spec 086).
- Tests in a file with a `notAnalyzed` side, and deletions next to one in the same language (Spec 017 §3).
- What a skipped test checks: XP001 and XP002 still compare it (Spec 028 §4, Spec 029 §4). A disabled test is XP003's alone (Spec 003 §3.8).

## 12. Fixtures

### 12.1 Spec 003 fixtures

Through `RuleSamples.PairByName` until Spec 017 ships, then `TestChangeMatcher` (as Spec 028 §11.1). The stand-in pairs only by name and ignores `notAnalyzed`, so it would report deletions the matcher doesn't: `renamed-reformatted` (two renames) and `not-analyzed` run only through `TestChangeMatcher`, and the test skips them until Spec 017 phase 1 is merged. The stand-in also marks a pair `unchanged` without comparing `skip.cases` or `skip.conditional`, so widening is covered by §12.3's hand-built changes, not by fixtures.

| Fixture | Expected |
|---|---|
| `problem2-hollowed` | One finding on `Calculate_CrossBorderOrder_AddsSurcharge`: `testSkipped` added, `how` `attribute`, reason `flaky`; `flakinessClaim` from `skipReason`, keyword `flaky`; message ``Test skipped as flaky.`` `high`. |
| `disabled` | Three findings on `ReceiptTests`: `commentedOut`, `preprocessor` and `attributeRemoved`; messages ``Test commented out.``, ``Test compiled out.``, ``Test attribute removed.``. All `high`. |
| `jest-weakened` | One finding on the voucher test: ``Test skipped.`` |
| `catalog` | None: its skips are on added tests, and `LegacyTests.cs` has no test facts. |
| every other `samples/facts` fixture | None, `renamed-reformatted` and `not-analyzed` included (through the matcher). |

### 12.2 Problem 2 with history

Built in code (`Xping.Core.Tests/Rules/TestSkipped`), with Spec 025's `BaselineFixtures`:

- the `problem2-hollowed` facts;
- a baseline for the skipped test's key in environment `E`: 380 runs, 0 flaky, 0 final failures, a window of 100 passes.

Expected: message ``Test skipped as flaky, but 0 failures in 380 runs on `main`.``; `failureHistory` with Spec 025's text "0 failures in 380 runs on `main`."; `flakinessVerdict` `notFlaky`; `historyConfidence` `{ high, 380 }`. That is the breakdown's acceptance criterion and Spec 007's `problem2-hollowed.json` golden.

Variants of it:

- 6 `flaky` runs of 380 → `flaky`, ``Test skipped as flaky; 6 of 380 runs on `main` failed first time (1.6 %): link an issue.`` Never "0 failures" (Q16).
- 1 final failure, 0 `flaky` runs of 2000 → `failedNotFlaky`, no issue-link advice.
- 20 runs → `(low confidence)`; 4 runs → diff-only.
- A second environment with failures, next to a clean one → the failing one is cited.
- The skip reason changed to `waiting on #123`, PR description "Skip Calculate_CrossBorderOrder_AddsSurcharge, it's flaky" (the short name) → the claim is the description's, `namesTest: true`. The same text in a commit message → the claim is the commit's. Without PR text → no claim, ``Test skipped: `waiting on #123`; 0 failures in 380 runs on `main`.`` Level and confidence are equal in all three.

### 12.3 Unit cases

Built in code with Spec 028's facts builder (tests with skip, disabled, name, span; changes of every kind, `AmbiguousWith`, `ClassUnderTest`). No Roslyn.

`hostile-claim`: a PR description holding `` ` ``, `<script>`, `[x](http://…)`, `@team`, `**bold**`, a newline and a control character next to "flaky". The rule's text holds it in one code span (Spec 004 §4.3). Specs 034–037 render this finding in their goldens, and their acceptance checks it comes out as code, escaped.

### 12.4 Batch fixtures (phase 3)

Spec 027 §12's `samples/batch/` gets `xp003-disabled` (from Spec 015's `commented-out`, `preprocessor` and `attribute-removed` sources) and `xp003-deleted` (Spec 017's `near-copies` and `merge` sources: a deleted test, two ambiguous ones among near-copies, and two tests folded into one: a merge, no finding), so a change that moves an XP003 finding shows up as a golden diff through the real analyzer and matcher. Problem 2 has no case of its own: Spec 028's `xp001-problem2` is the same repo (the `problem2-hollowed` sources) and its golden already holds the XP003 finding next to the XP001 one; a copy would only be a second golden to update.

## 13. Tests

- Changes: `AnUnchangedTestIsNotRead` / `EachSplitPieceIsJudgedOnItsOwn` / `AMergeIsOneFinding` / `AMergeSourceIsNotDeleted` / `AnAddedSkippedTestIsSilent` / `ChangesDoNotDependOnInputOrder`
- Skipped: `ASkipAddedFires` / `ACaseSkipAddedFires` / `ACaseSkipWidenedToTheTestFires` / `AConditionalSkipMadeUnconditionalFires` / `ANarrowerOrSidewaysSkipIsSilent` / `AChangedHowOrReasonIsSilent` / `ARemovedSkipIsSilent` / `AConditionalSkipIsMediumWithCeilingInfo` / `AnUnconditionalCaseSkipIsHigh` / `ASkipOnAReEnabledTestIsSilent`
- Disabled: `EveryDisabledHowFires` / `AnAlreadyDisabledTestIsSilent` / `AReEnabledTestIsSilent` / `ADisabledTestIsHigh`
- Deleted: `ADeletedTestFires` / `ADeletedDisabledTestIsSilent` / `ADeletedOrDisabledSkippedTestIsSilent` (an old conditional or case skip still fires) / `AnAmbiguousDeletionNamesItsCandidatesAtMedium` / `ADeletedFileIsSaid`
- Claims: `KeywordsMatchAtAWordStart` (`flakes`, `Flaky`, `intermittently`, `randomly  failing` match; `snowflake`, `unflaky`, `randomly\nfail` don't) / `ASkipReasonIsItsOwnClaim` / `APrClaimNamingATestIsTargeted` / `AnUntargetedPrClaimAppliesToEveryFinding` / `AGeneralClaimReachesTestsNoSourceNames` / `NamingAModifiedTestIsNaming` / `AnUnderscoreIsAWordCharacter` / `AShortNameIsMatchedAsAWholeWord` / `TheCitedClaimFollowsSourceOrder` / `ACommitMessageClaimWorksWithoutTitleOrDescription` (`--local`) / `NoPullRequestTextLeavesSkipReasonsOnly` / `TheExcerptStartsNearTheMatch` / `AHostileClaimIsQuoted`
- History: `TheProblem2ClaimIsNotFlaky` (§12.2) / `SixFlakyIn380IsFlaky` / `OnlyFinalFailuresAreNotFlaky` / `AFailingEnvironmentIsNeverHiddenByACleanOne` / `ACleanHistoryCitesTheMostRuns` / `AFlakyMergeSourceIsNotHiddenByACleanOne` / `FailuresBelowTheFloorGiveNoHistory` / `NoClaimMeansNoVerdictButHistoryIsCited` / `BelowTheFloorTheMessageIsDiffOnly` / `LowConfidenceIsWorded` / `ARenamedTestFindsItsOldHistory` / `ADeletedTestFindsItsHistory` / `CasesCombineWithTheirTrials`
- Finding: `OneFindingPerTest` / `TheSkipSpanIsPrimary` / `ADeletionPointsAtTheOldTestAndItsCandidates` / `CandidatesUseShortNamesInTextAndFullNamesInData` / `ANewLineIsTheSkipsLine` / `TheClassUnderTestIsContextOnly` / `ADeletedFileOfTheClassIsNamed` (a deleted `IFeeCalculator.cs` names that file, never "`FeeCalculator` deleted") / `MessagesMatchTheExamples` (every §9.3 example) / `TheClassSuffixIsCutFirst`
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic` and `AssertHistoryInvariant` over every §12 fixture and unit case; `TheClaimNeverChangesALevel` (§10).
- `Xping.Core.Tests`: `RuleCatalogTests.TheCatalogMatchesTheBreakdownTable`'s XP003 row gains `changedFiles`; `Xping.Cli.Tests`: `TheRuleListMatchesTheCatalog` covers the new entry.

## 14. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules/RuleCatalog.cs` | XP003 also declares `ChangedFiles`, optional (§3). |
| `Xping.Core/Rules/TestSkipped/` | New: `TestSkippedRule` (`IRule`, descriptor from `RuleCatalog`); internal `SkipComparison` (§5.1), `FlakinessClaims` (§6, with `Keywords`), `FlakinessHistory` (§7), `TestSkippedText` (§9). |
| `Xping.Core/Statistics/Baselines/` | `BaselineText`'s failure phrase without its final period is reachable from the rule (internal, same assembly) for §9.3. |
| `tests/Xping.Core.Tests/Rules/RuleCatalogTests.cs` | XP003's row: `baselines, pullRequestText, changedFiles`. |
| `Xping.Cli/Rules/CheckRules.cs` | Adds `TestSkippedRule` (Spec 018 §4). |
| `tests/Xping.Core.Tests/Rules/TestSkipped/` | §13. |
| `samples/batch/`, `samples/README.md` | §12.4 (phase 3). |
| `docs/reference/` | Nothing here: rule pages are generated by Spec 046 from the catalog and the rule's guide (`Xping.Core/Rules/Guides`), written from this spec. A PR that changes the rule's behaviour updates its guide and regenerates. The guide lists `FlakinessClaims.Keywords` (a Spec 046 test checks it). |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

## 15. Decisions

| Question | Decision |
|---|---|
| Which skips fire | A new skip, or one wider in scope or firmness (§5.1). `how` is not compared. |
| Conditional skips | Reported, `medium`, ceiling `info` (§5.1): they may never fire in CI. |
| Case skips | Reported like whole-test skips. Unconditional is `high`: some cases surely stop running. |
| Disabled tests | Always `high`, every `how` (§5.2). |
| Ambiguous deletion | Reported, `medium`, ceiling `info`, naming the candidates (§5.3). It may be a rename. |
| Deleted with its class (Q17) | Not lowered. The message names the class and its deleted files (§8.2); needs `changedFiles`. |
| Already skipped, then deleted or disabled | Silent when the old test had an unconditional whole-test skip: it wasn't running (§5.2, §5.3). |
| Keywords | The breakdown's five plus `flakiness`; prefix match at a word start, case-insensitive (§6.1). Code constant. |
| PR text and which test it means | A source that names a changed test goes only to the findings it names; a source that names none goes to every finding no source names (§6.3). |
| History without a claim | Cited (`failureHistory`), no verdict (§7.3). The stability of what stopped running is useful on its own. |
| Which environment | Every one; "0 failures" only when every group is clean, below the floor included; else the group with a confidence and the most first-attempt failures; none when only groups below the floor failed (§7.2, Spec 025 §6.2). |
| Merge history | Every compared old version, so a flaky source isn't hidden (§7.1). Spec 029 cites one version because it needs one old limit; XP003 asks whether any source was flaky. |
| Verdict and level | Never linked (Q7, Q28). `flaky` asks for an issue link; it doesn't lower the finding. Only final failures give `failedNotFlaky`: a breakage doesn't back a flakiness claim. |

## 16. Risks

- **Deleted tests for deleted features** (breakdown): every test of a removed feature fires at `warn`. The deleted-file suffix tells a reviewer why. A team that sets XP003 to `block` can't silence such a deletion from the same PR: a suppression new in head doesn't apply to a deleted test (Spec 005 §6.2, by design). It lands the suppression or a policy change first. Spec 065 measures how many deletions come with their class.
- **Tests folded into a parameterized test** read as deleted (Spec 017 §15). A `[Theory]` replacing three `[Fact]`s gives three findings.
- **Keyword matching reads no meaning**: "this is not flaky", "fix unstable ordering" and a `flake8` mention are claims. A claim only adds evidence, so the cost is a wrong "as flaky" in the message. Untargeted PR text can attach a claim to a test it wasn't about.
- **Short names are short** in some suites (`Add`, `Get`), so a PR text can name a test by accident. The match is case-sensitive and whole-word, which keeps most prose out.
- **Non-C# tests are rarely named**: a Jest short name is the whole name (`Cart totals applies the voucher`), which PR prose seldom repeats, so its claims stay untargeted. Specs 072–074 can define a member name; §2 then follows it.
- **Failures below the floor** make a finding diff-only (§7.2): a test that failed 3 of 4 Windows runs gets no "0 failures" line from Linux, and no history at all.
- **`attributeRemoved` with a custom attribute** (Spec 015 §17) is a false `high` finding. A suppression with a reason is the answer until Spec 012 reads custom test attributes.
- **Conditional skips gate nothing**: an agent can wrap a skip in `if (true || …)` and get `info`. Spec 015 §7 reads literal conditions only.
- **One more skipped case** isn't seen (§5.1).
- **Lifetime counts are old**: "0 failures in 380 runs" may cover a test that started failing last week. The `failureHistory` streak clause and Spec 025's window kinds are the place to refine this; not v1.

## 17. Conflicts found while writing this spec

- **The breakdown said a deletion with its class "names the deleted class"**, but `ClassUnderTest` can't say "deleted". XP003 now declares `changedFiles` (optional) and reads file status (§3, §8.2). Spec 004 §3.3 updated.
- **The breakdown's scope sentence on "not run"** put Q25's rule and the claim check in one clause. Read as two rules: XP003 doesn't read results (§3), and claims are checked for every signal (§6).
- **`medium` was XP001, XP002 and XP004's.** XP003 adds conditional skips and ambiguous deletions. Spec 004 §4.5 and Spec 005 §6.7 updated.
- **Spec 025 §6.2** said "cite the group with the most first-attempt failures" without a tie-break or a group for the clean case. §7.2 adds both; Spec 025 §6.2 updated.
- **Spec 007's Problem 2 golden** listed only `failureHistory`. It now lists `testSkipped`, `flakinessClaim` and `flakinessVerdict` too.
- **Spec 025 §8.1's `failureHistory`** has no environment or test keys. XP003 adds `environmentKey`, `target` and `test` to its items (§9.2); readers ignore keys they don't use.
- **Reporters**: the breakdown's "PR text quoted escaped in every reporter" is a reporter check. Specs 034–037's acceptance criteria in the breakdown gain it (§12.3).
- **Breakdown complexity** was S. Claims, targeting and history make it M. Updated.
- **Breakdown dependencies** listed 004, 015, 017 and 025. XP003 also needs 002 (`DeclarationKeys`), 003, 008 and 011 (PR text), 018 (rule list, class-under-test flag), 019 (inline suppressions on disabled tests), 027 (batch fixtures, phase 3) and 028 (`ChangeGroups`). Updated.

## 18. Implementation phases

Built on `feat/spec-030-xp003-test-skipped` off `main`, one branch per phase (`phase/spec-030-xp003-test-skipped/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §13 | Depends on |
|---|---|---|---|---|
| 1. Detection | `1-detection` | §3–§6, §8, §9 without history, §11; the catalog and `CheckRules` lines; §12.1, §12.3. | Changes, skipped, disabled, deleted, claims, finding; the harness. | — (Spec 028 phase 1 [`ChangeGroups`, facts builder]; Spec 017 phase 1; Spec 018 phases 1–2) |
| 2. History | `2-history` | §7, §9's history parts, §10; §12.2. | History; the harness with history. | 1 (Spec 025 phases 1–2) |
| 3. Batch fixtures | `3-batch` | §12.4. | The batch goldens. | 1 (Spec 027 phase 1; Specs 012, 015, 017 phase 2 built) |

Phase 1 needs no analyzer and no history: it runs on hand-written facts. Phase 2 carries the Problem 2 acceptance case.
