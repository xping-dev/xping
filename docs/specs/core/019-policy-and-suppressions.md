---
spec: "019"
status: in-progress
depends_on: ["003", "004", "005", "007", "046"]
---

# Spec 019: Policy & Suppressions

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-019-policy--suppressions) (Q7, Q17, Q18, Q19, Q20, Q25, Q30). This file says exactly what to build.
> Contract: `PolicyEngine` in `Xping.Core/Policy`. It fills Spec 007's `ResolvedFinding` and `PolicySummary` and defines no output shape of its own. Project: `Xping.Core`. Internal: no public schema. One diagnostic code.

## 1. Summary

Rules return findings without a level (Spec 004 §4). This spec turns them into what the check reports. Given the engine's findings, the two config sides and the PR's authorship, it:

- resolves each finding's level from `.xping.yml`, the stricter of base and head, raised by the agent overlay on agent PRs (§4); once Spec 076 is built, an org policy floor is a third side that only raises (Spec 076 §5.3);
- drops findings at `off`, and tells the engine beforehand which rules are off everywhere, so they don't run (§5);
- applies inline and config suppressions, keeps suppressed findings, and marks the ones new in the change (§6);
- says which policy it applied and why (§7).

Spec 005 §6.1 and §6.2 define what the keys mean. Spec 005 §8 has already refused every file this spec could misread: locked rules named, an overlay below the root, a config suppression without a reason. This spec implements the meaning; it doesn't check the file again.

Rules of thumb: **a pull request can't lower the policy that checks it**, and **a suppression is never silent**.

## 2. Conventions

As Spec 004 §2. Also:

| Term | Meaning |
|---|---|
| Policy side | One `XpingConfig` of `ConfigSides.PolicySides` (Spec 005 §11): base then head, or one when both are the same file. |
| Policy path | The finding's primary location's `headPath ?? path` (Spec 004 §4.2, `FindingLocation.PolicyPath`). Absent when the finding has no location. |
| Agent run | Spec 050's verdict is `agent` (or `check --local --agent`, Spec 039). `human` and `unknown` are not. |
| Subject version | For a facts finding, the `TestVersion` its subject was built from: `TestChange.New`, or `Old` for a deleted test (Spec 004 §4.1). |

## 3. API (`Xping.Core/Policy`)

```csharp
public static class PolicyEngine
{
    // §5. The rules the engine (Spec 018 §3.2) doesn't run.
    public static IReadOnlySet<string> OffRuleIds(ConfigSides sides);

    // §6.1, phase 2. Rules inline comments can't reach (XP005, XP010).
    // Derived from the catalog: the rules whose RuleDescriptor.InlineSuppressible is false (Spec 046 §3.1).
    public static IReadOnlySet<string> InlineUnreachableRuleIds { get; }

    // §4–§7. Pure: no IO, no clock, no environment.
    public static PolicyResult Resolve(
        IReadOnlyList<Finding> findings,          // the engine's (Spec 018), before policy
        ConfigSides sides,                        // Spec 005 §10
        bool hasDiffBase,                         // false: no base, so no "added in change" (§6.4)
        IReadOnlyList<TestChange>? testChanges,   // the engine's input; null when there are no facts
        AuthorshipVerdict authorship);            // Spec 050

    // §4.1. One side, one rule, one policy path. LevelOn is Decide(…).Level.
    public static PolicyLevel LevelOn(XpingConfig side, RuleDescriptor rule, string? policyPath, bool agentRun);

    // §4.1, with the entry that set the level. Spec 086 (XP010) compares sides with it.
    public static PolicyDecision Decide(XpingConfig side, RuleDescriptor rule, string? policyPath, bool agentRun);
}

// EntryPath: the key that set Level, dotted, with list indexes: `policy.rules.XP001`,
// `overrides[2].policy.default`, `policy.agents.categories.weakening`. Null for the catalog default and
// for a locked rule. The overlay's entry only when it raised the level (max took it).
public sealed record PolicyDecision(PolicyLevel Level, string? EntryPath);

public sealed record PolicyResult(
    IReadOnlyList<ResolvedFinding> Findings,      // Spec 007 §5; never Off; FindingOrder
    PolicySummary Summary,                        // Spec 007 §5
    IReadOnlyList<Diagnostic> Diagnostics);       // XPD032 (§6.5)

// Spec 050's output (Spec 050 §5, §8); the shape stays here, in Xping.Core/Policy.
public sealed record AuthorshipVerdict(Authorship Authorship, IReadOnlyList<PolicySignal> Signals)
{
    public static AuthorshipVerdict Unknown { get; }   // unknown, no signals: no change set, a push or a merge queue (Spec 050 §3.3), or before Spec 050 ships
}
```

- `Authorship`, `PolicySignal`, `ResolvedFinding`, `PolicySummary` and `ReportedSuppression` are Spec 007's (`Xping.Core/Results`).
- Each finding's descriptor comes from `RuleCatalog`. A finding whose rule isn't in the catalog is a bug in the caller: `ArgumentException`, as Spec 007's `CheckResults.Build`.
- `Resolve` returns its findings sorted with `FindingOrder` (Spec 004 §5.1), whatever the input order.

## 4. Levels

### 4.1 One side

`LevelOn` is Spec 005 §6.1's resolution, exactly:

```
if rule is locked:  return rule.DefaultLevel                   (Q20; no key applies)
L = rule.DefaultLevel
L = policy.default, then policy.categories[c], then policy.rules[r]   (each if set)
o = the last override whose paths match the policy path      (none without a path)
L = o.policy.default, then o.policy.categories[c], then o.policy.rules[r]   (each if o and set)
if agentRun:  A = agents.rules[r] ?? agents.categories[c] ?? agents.default
              L = max(L, A)                                    (if A is set)
return L
```

- The overlay is `max`, never a replacement. Spec 005 §8 refuses an overlay entry below the root, but `max` holds even for a config built in code that skipped that check: the overlay can't lower a level at run time.
- On a run that isn't an agent run, `agents` is never read.
- `Decide` walks the same steps and returns, with the level, the **entry path** of the last step that set it: `policy.default`, `policy.categories.<c>`, `policy.rules.<r>`, `overrides[<i>].policy.…` (the matching override's zero-based index in document order of that side's file), or `policy.agents.…` when the overlay raised the level (strictly; a tie keeps the base entry). Null when no key set it (the catalog default) and for a locked rule. `LevelOn` is `Decide(…).Level`.

### 4.2 Both sides

On a pull request the level is the **stricter of the two sides** (Spec 005 §10):

```
level = max over policy sides s of LevelOn(s, rule, policyPath, agentRun)
level = PolicyLevels.ApplyCeiling(level, finding.Ceiling)    (Spec 004 §4.5)
```

- Each side applies its own overlay. Head can add or raise an overlay at once; base's overlay still applies if head removes it.
- `max` over sides commutes with the ceiling (Spec 005 §10), so the order doesn't matter. The ceiling only lowers.
- A finding that ends at `off` is dropped: it is in neither `findings[]` nor `suppressed[]` (Spec 007 §3.1).

### 4.3 What a level never depends on

- **History** (Q7). `Resolve` reads a finding's rule, subject, ceiling and primary location only. Its `message`, `evidence`, `confidence` and `historyConfidence` don't change the level. A test checks it (§9).
- **Test outcomes** (Q30, Q20). `Resolve` has no results input. A failing test is the test step's gate. XP005 is locked at `info`, so failing tests alone give `pass` (Spec 007 §6).
- **The class-under-test flag** (Q17). "Test and production changed together" never lowers a finding; it only adds words to messages (Spec 018 §5). `Resolve` doesn't read `TestChange.ClassUnderTest`.

## 5. Off rules

`OffRuleIds` gives Spec 018 the rules that are off for every finding they could make (Spec 018 §3.2). A rule `r` is **off on a side** when all of these are `off`:

- its root level: `LevelOn(side, r, policyPath: null, agentRun: false)`;
- its level under each override: the root resolution with that override applied, for every override, whether or not a later one hides it;
- its agent overlay entry, when one decides `r` (`agents.rules[r] ?? agents.categories[c] ?? agents.default`). Read whether or not the run is an agent run, so the set doesn't depend on authorship.

A rule is in the set when it is off on **every** policy side. A head file can't stop a rule from running that base still wants (Spec 018 §3.2). A locked rule is never in the set. The set holds catalog rule IDs only.

So the set is safe, not exact: every finding of a rule in it would resolve to `off` under §4 anyway, but a rule off for every path can be left out (an override that sets `warn` and is always hidden by a later `off` one). Such a rule just runs and its findings are dropped. The set only saves work; a test checks the safe direction (§9).

## 6. Suppressions

A finding that resolves above `off` is checked against suppressions, in this order. The **first** that matches is the finding's `Suppression`; the finding then goes to `suppressed[]` with the level it would have had (Spec 007 §4.3).

1. Inline suppressions on its subject version (§6.1), in span order.
2. Config suppressions, `ConfigSides.Suppressions`, in head's order (§6.2).

A suppressed finding never counts toward the outcome (Spec 007 §6). Diagnostics are never suppressed (Q19).

### 6.1 Inline

An `xping:ignore` comment (Spec 003 §7) is a `SuppressionFact` on a test version. It suppresses a finding when all hold:

- the finding's subject is a `TestSubject` with a subject version (§2), and that version is on **head**. A deleted test has no head version, so its inline comments on base don't count (Spec 003 §7: a deletion is suppressed in `.xping.yml`);
- the comment is in that version's `Test.Suppressions`;
- the comment names the finding's rule ID;
- the comment has a reason, non-empty after §6.6's cleaning (`: \u0007` or `: \u200B` is no reason). A comment without one suppresses nothing (§6.5).

How a finding reaches its version: `TestSubject` gains `Version` (§11), set by `TestSubject.From(TestChange)` to the change's subject version. Rules already build every facts subject with it (Spec 004 §4.1), so no matching by key or position is needed, and a key shared by two tests (Spec 004 §4.1) can't pick the wrong one.

- **Results findings** (XP005) have no subject version: inline comments never apply to them. A config `test` suppression does (Spec 005 §6.2). XP005 is `info` and never gates, so this only affects noise.
- **File findings** (XP009 on a snapshot, XP010) have no test: only a config `path` suppression applies (Spec 005 §6.2).
- So a comment naming XP005 or XP010 can never suppress anything; it gets XPD032 (§6.5) rather than failing silently. `PolicyEngine` keeps the two IDs in one list, `InlineUnreachableRuleIds` (§3), derived from `RuleDescriptor.InlineSuppressible` (Spec 046 §3.1) so the rule pages say the same. XP009 is not in it: on a test it is a facts finding.
- **A comment naming several rules** applies to each named rule. Rule IDs the catalog doesn't know are ignored (§6.5); the known ones still apply.

The reported suppression (Spec 007 §4.3): `source: inline`, `rules` the catalog rule IDs the comment names (distinct, sorted; unknown IDs left out, as §6.5 ignores them), `reason` (§6.6), `file` the version's `Path`, `line` the comment's span line. No `test` or `path`.

### 6.2 Config

`ConfigSides.Suppressions` already applies Spec 005 §10: narrow (`test`) ones from head, wide (`path`) ones only when in both sides. This spec adds one rule from Spec 005 §6.2: an `AppliedSuppression` with `InBase` false doesn't apply to a finding whose subject has `OnHead` false. A PR can't delete a test and silence XP003 in one go.

`Suppression.Matches(finding)` (Spec 005 §11) decides the rest: rule listed, target matches the subject or policy path.

The reported suppression: `source: config`, `rules` the entry's rule IDs (distinct, sorted), `reason` (§6.6) and `line` head's, `file` `.xping.yml` (the root file, Spec 005 §3), `test` or `path` as written.

### 6.3 Locked rules

Suppressing XP005 is allowed in config (Spec 005 §6.2); inline comments can't reach it (§6.1). A suppression isn't a level: the finding stays in the result, in `suppressed[]`.

### 6.4 Added in this change

`addedInChange` (Spec 007 §4.3) marks a suppression the change itself brought in. Reporters show it prominently: it is how a reviewer sees an agent silencing Xping (§12).

| Source | `addedInChange` |
|---|---|
| inline | `false` only when **every** base version paired with the subject version has a comment, with a reason, naming the same rule. The base versions are the `Old` of every `TestChange` whose `New` is the subject version: one for a modified, renamed or moved test, several for a merge, none for an added test (`true`). So a merge that carries one old test's suppression over the others' code is marked. |
| config | `!AppliedSuppression.InBase`. |
| either, `hasDiffBase` false | absent. |

Inline suppressions exist only with a diff base (facts come from the change set), so an inline one always has the field. A base comment without a reason didn't suppress anything, so adding the reason in the change counts as new.

### 6.5 Inline suppressions ignored

Config errors stop the check (exit 2). A bad inline comment doesn't: it is a warning, so one comment can't fail the run (Spec 005 §6.2).

**XPD032 `InlineSuppressionIgnored`** (warning), one per comment, at the comment (`file`, `line`, `column` from its span on head), for the first problem:

| Problem | Message |
|---|---|
| No reason | `` `xping:ignore` has no reason, so it suppresses nothing; add one after ':' `` |
| A rule ID the catalog doesn't know | `` `xping:ignore` names XP099, which this Xping doesn't know; that ID is ignored `` (the first unknown ID). Once Spec 075 is built, an unknown ID in the paid range XP500–XP999 is ignored without XPD032 (Spec 075 §10.2). |
| A rule inline comments can't reach (§6.1) | `` `xping:ignore` can't suppress XP005: its findings aren't tied to a test's source; add a `test` entry to `.xping.yml` `` (XP010: the same with `path`). One text for every such rule; the key is the descriptor's `SuggestedSuppressionKey` (Spec 046 §3.1), not chosen by ID. |

Which comments are checked: only comments on **head** versions in `testChanges` (a deleted test's base comments are never read, §6.1), and of those, the ones that are **new in the change** (no paired base version has a comment naming the same rule IDs, as a set; the reason doesn't matter, as for the suppression key of Spec 005 §6.2), or that name the rule of a finding whose subject version carries them and that resolves above `off` (§4.2). A comment on a rule policy has turned off there can't matter, so it isn't reported. An old, untouched broken comment in a file the PR edits isn't reported on every PR; one that would have mattered is. Each comment is reported once, by path and span: the versions of a merge share one `New`.

### 6.6 Reason text

A reason is untrusted text from the PR (an inline comment, or head's `.xping.yml`) and reaches the JSON and the PR comment. `SuppressionReasons.Clean` runs **before** the "has a reason" check (§6.1, and Spec 005's config check): control (Cc) and format (Cf) characters and runs of whitespace become one space, and the result is trimmed. Empty after that means no reason. The cleaned text is what `ReportedSuppression.reason` holds, cut to 499 UTF-16 code units plus `…` when longer than 500, never inside a surrogate pair, so it is at most 500 code units (Spec 007 §4.3). Config's 500-character limit (Spec 005 §6.2) counts characters, so a long astral-heavy config reason can be cut here too; harmless. It stays plain text, not a code span: reporters escape it for their medium (Spec 004 §2, Spec 007 §2), and Spec 051 neutralizes mentions and links.

## 7. Policy summary

`PolicySummary` (Spec 007 §5):

- `authorship`: the verdict's.
- `applied`: `agent` when the run is an agent run and **any** policy side has `policy.agents`; else `base`. On an agent run without an overlay, the base policy applies and `applied` says so.
- `signals`: the verdict's, as given. Spec 050 owns their kinds and builds each `text` with `FindingText` from catalog values only (Spec 050 §5.3). `--local --agent` passes one signal, kind `agentFlag` (Spec 039).

Reporters render it: "agent policy: `Co-authored-by: Claude` in 3 commits" (Specs 034, 035).

## 8. Outcome and exit code

Not computed here. `CheckResults.Build` (Spec 007 §12) takes `PolicyResult.Findings` and sets `outcome` and `exitCode` with `CheckOutcomes` (Spec 007 §6): `1` when any unsuppressed finding is at `block`, else `0`. No new exit codes. `docs/reference/exit-codes.md` stays as is.

## 9. Tests (`Xping.Core.Tests/Policy`)

Table-driven: each row a config (YAML text, through `ConfigLoader.Parse`), a finding (rule, path, ceiling), an authorship and the expected level. Suppression tests build `TestChange` lists by hand (as Spec 004 §7.1 allows until Spec 017 ships); one end-to-end case reads `samples/facts/suppressed` (Spec 003 §9). Rows:

- Resolution order: `CatalogDefaultApplies` / `DefaultThenCategoryThenRule` / `AnOverrideDefaultBeatsARootRule` (`legacy/**: default: info`, root `XP001: block` → `info` under `legacy/`) / `TheLastMatchingOverrideWins` / `AFindingWithoutALocationGetsTheRootPolicy` / `ABaseLocationUsesItsHeadPath` (a deleted test in a renamed file falls under the head path's override) / `DecideNamesTheDecidingEntry` (each step of §4.1, an override by index, the overlay only when it raised, null for the catalog default and a locked rule) / `LevelOnIsDecidesLevel`
- Agents: `TheOverlayRaisesWarnToBlockOnAnAgentRun` / `HumanAndUnknownGetTheBasePolicy` / `TheOverlayNeverLowers` (a config built in code with an overlay below the root: `max` keeps the root) / `TheOverlayAppliesAfterOverrides` / `AnOverlayThatLowersIsAConfigError` (through `ConfigLoader.Parse`: exit 2, Spec 005 §8; this spec never sees the file)
- Sides: `TheStricterSideWins` (head lowers XP001 to `info`, base `block` → `block`; head raises to `block`, base `warn` → `block`) / `EachSideAppliesItsOwnOverlay` / `OneSideWhenBothAreTheSameFile`
- Ceiling and off: `ACeilingCapsTheResolvedLevel` (XP004 `medium`, policy `block` → `info`) / `OffFindingsAreDropped` (in neither list)
- Locked: `ALockedRuleIgnoresEveryDefault` (`policy.default: block`, an override's `default: off`, an agents `default: block`: XP005 stays `info`) / `ALockedRuleIsNeverOff`
- Off set: `ARuleOffEverywhereIsInTheSet` / `ARuleOnUnderOneOverrideIsNotInTheSet` / `ARuleRaisedByTheOverlayIsNotInTheSet` (whatever the authorship) / `OffMeansOffOnBothSides` (head turns XP001 off, base doesn't: not in the set; Spec 018 §7) / `TheOffSetIsSafe` (for each sample config, every rule in the set resolves to `off` for every path in a fixed list, no path, and both authorships) / `AHiddenOverrideKeepsARuleOutOfTheSet` (root `XP001: off`, `a/**: XP001: warn`, then `**: XP001: off`: not in the set, documents §5)
- Inline: `AnInlineSuppressionAppliesToTheWholeTest` / `ACommentWithoutAReasonSuppressesNothing` (finding kept, XPD032) / `ACommentNamingTwoRulesSuppressesBoth` / `AnUnknownRuleIdIsIgnoredWithAWarning` (the known one still applies) / `ADeletedTestsBaseCommentDoesNotApply` / `ASharedKeyFindsItsOwnVersion` (two tests with one fingerprint, a comment on one: only its finding is suppressed) / `AResultsFindingIsNotInlineSuppressed` / `TheSuppressedFixtureEndToEnd` (`samples/facts/suppressed`: the comment above and the one inside each suppress their test; the one without a reason gives XPD032)
- Config: `ANewTestSuppressionDoesNotApplyToADeletedTest` / `ANewTestSuppressionAppliesToAResultsFinding` / `APathSuppressionMatchesTheHeadPath` / `ALockedRuleCanBeSuppressed`
- Order and marking: `AnOffFindingIsNeverReportedAsSuppressed` / `InlineWinsOverConfig` / `TheFirstConfigSuppressionInHeadOrderWins` / `SuppressedFindingsKeepTheirLevel` / `ANewInlineSuppressionIsAddedInChange` (added test; modified test whose base had none; base had one without a reason) / `AnInlineSuppressionOnBaseIsNotAddedInChange` (a reason edited still counts as on base) / `AMergeIsAddedUnlessEveryOldVersionHadIt` / `NoDiffBaseMeansNoAddedInChange`
- Reasons: `AnInlineReasonIsCollapsedAndCut` (a 10 000-character reason with newlines and control characters: one line, at most 500 code units ending in `…`) / `AConfigReasonIsCollapsed` / `AReasonOfOnlyControlOrFormatCharactersIsNoReason` (inline `\u0007`, `\u200B`: not applied, XPD032; config: exit 2) / `UnknownIdsAreLeftOutOfTheReportedRules`
- XPD032 scope: `ACommentNamingXP005OrXP010IsReported` / `ADeletedTestsBaseCommentIsNeverReported` / `ACommentOnAnOffRuleIsNotReported` / `AnOldBrokenCommentIsNotReported` (a reason reworded on an old comment naming XP099 is still old) / `AnOldBrokenCommentThatWouldHaveMatteredIsReported` / `EachCommentIsReportedOnce` (a merge)
- Summary: `AppliedIsAgentOnlyWithAnOverlay` / `SignalsArePassedThrough` / `UnknownIsTheDefaultVerdict`
- Invariants: `HistoryNeverChangesALevel` (each finding with its history evidence, `historyConfidence` and message replaced: same levels and suppressions) / `TheOutputIsInFindingOrder` (inputs shuffled) / `AnUnknownRuleIdIsABug`
- Exit codes: `ExitCodesFollowThePolicy` (resolved findings through `CheckOutcomes`: a `block` gives `ExitCodes.Blocked`, `warn` and `info` give `Success`, matching `docs/reference/exit-codes.md`; phase 2 adds: a suppressed `block` gives `Success`) / `FailingTestsAloneDoNotBlock` (only XP005 findings, `policy.default: block`: exit 0)

Diagnostics sync: the existing `DiagnosticCodesMatchTheReferencePage` covers XPD032.

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD032 | `InlineSuppressionIgnored` | warning | An `xping:ignore` comment without a reason, naming a rule ID the catalog doesn't know, or naming XP005 or XP010, which inline comments can't reach (§6.5). Names the problem; located at the comment. |

Added to `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md`. XPD031 is Spec 018's; this is the next free code.

## 11. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Policy` | New: `PolicyEngine`, `PolicyResult`, `AuthorshipVerdict`, `SuppressionReasons` (§6.6). |
| `Xping.Core/Config`, Spec 005 §6.2 | The config `reason` check uses `SuppressionReasons.Clean`: a reason empty after cleaning is a missing reason (exit 2). |
| `Xping.Core/Findings/FindingSubject.cs`, Spec 004 §4.1 | `TestSubject.Version` (`TestVersion?`): the subject version for a facts subject, null for a results one. Set by `TestSubject.From(TestChange)`. C# only: not serialized, not part of the key or ID. Not part of equality either: `TestSubject` gets a hand-written `Equals`/`GetHashCode` over its other members, so a subject compares the same with or without it. |
| `Xping.Core/Diagnostics`, `docs/reference/diagnostics.md` | XPD032. |
| `Xping.Core/Rules/RuleIds.cs` | The `TODO(spec)` remark drops policy. |
| Spec 007 §4.3 | Inline `addedInChange`: false only when every paired base version has a reasoned comment naming the rule (§6.4); `rules` holds catalog IDs only; `reason` at most 500 code units (§6.6). |

`check` calls `OffRuleIds` before the engine and `Resolve` after it (Spec 038 wires both). No CLI change here, no new package, no `schema/` change.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Authorship detection (Spec 050). Until it ships, `check` passes `AuthorshipVerdict.Unknown`: the base policy.
- Loading and validating `.xping.yml`, choosing sides (Spec 005).
- Writing and rendering the result (Specs 007, 034–037).
- Reporting the PR's own policy changes as findings (Spec 086).
- Wiring into `check` (Spec 038).

## 12. Decisions

| Question | Decision |
|---|---|
| Suppression scope (breakdown) | Rule ID plus test or path, never the finding ID (Q19). Inline applies to the whole test (Spec 003 §7). |
| Overlay on a PR | Each side resolves with its own overlay; the stricter side wins (§4.2). |
| `applied` | `agent` when the run is an agent run and any side has an overlay (§7). |
| Finding → inline comments | Through `TestSubject.Version` (§6.1), not by key or position: a shared key or a merge can't confuse it. |
| Inline on results findings | Not applied (§6.1). Results findings aren't tied to facts in general; XP005 never gates. A config `test` entry covers it. |
| Inline on a deleted test | Not applied. Base comments of a deleted test don't count (Spec 003 §7). |
| Unknown rule ID inline | Ignored with XPD032; the comment's known IDs still apply. Config is strict (exit 2); a comment is not (§6.5). |
| Inline comment naming XP005 or XP010 | XPD032, pointing to `.xping.yml` (§6.1, §6.5). A parsed comment that can't work must not look like it does. A comment the Spec 003 parser doesn't read as a suppression (`xp001`, `XP1`, not above or inside a test) gets nothing in v1 (§13). |
| Off set exact or safe | Safe (§5): every override counts, hidden or not. Exact would need glob intersection; a rule left out only runs. |
| Two matching suppressions | Inline first, then config in head's order; the first one is reported (§6). |
| Suppressions added by the change (breakdown risk) | Applied, marked `addedInChange`, shown prominently (§6.4). Spec 005 §6.2 decided a PR can always add an inline comment for a test it keeps. |
| Outcome and exit code | Spec 007's `CheckOutcomes`, not repeated here (§8). |
| Unused config suppressions | Not reported in v1. Teams can find them by reading the file; add a diagnostic later if asked. |

## 13. Risks

- **An agent adds `xping:ignore` with a plausible reason.** The finding moves to `suppressed[]` and the check doesn't block. It is never silent: `addedInChange: true` and the comment line show in the PR comment (Spec 035) and the JSON. A stricter option (new suppressions don't lift a `block` on agent runs) is an open product question, not v1.
- **A suppression keyed on the declaring name follows a rename only if updated.** Renaming an unfingerprinted test drops its config `test` suppression, and XP003 or XP001 fires again. Visible and safe; XP008 nudges teams to add fingerprints.
- **Malformed `xping:ignore` comments are silent.** A comment the Spec 003 parser rejects (`xp001`, `XP1`, misplaced) suppresses nothing and gets no diagnostic. The finding stays visible, so this fails safe. A diagnostic for near-miss comments needs the analyzers to report them; add if teams trip on it.
- **The off set saves work only.** If it disagreed with §4, a rule would be skipped that should have reported. §5 reuses §4.1's steps per override rather than one shared call, so `TheOffSetIsSafe` checks the set against `LevelOn` over many paths.

## 14. Conflicts found while writing this spec

- **Nothing linked a finding to its inline comments.** Spec 004's subject carries a key, not the facts. `TestSubject.Version` added (§6.1); Spec 004 §4.1 updated.
- **Breakdown: "outcome → exit code" in 019.** Spec 007 §6 already owns it (`CheckOutcomes`). This spec only supplies levels and suppressions (§8); breakdown updated.
- **`addedInChange` for a reasonless base comment** wasn't defined (Spec 007 §4.3). It counts as new (§6.4); Spec 007 updated.
- **The authorship input** had no shape (Spec 050 wasn't written). `AuthorshipVerdict` here, with `Unknown` until 050 ships (§3); Spec 050 kept the shape and fills it.

## 15. Implementation phases

Built on `feat/spec-019-policy` off `main`, one branch per phase (`phase/spec-019-policy/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Spec 005 is in `main`. Both phases need Spec 007 phase 1 (`ResolvedFinding`, `PolicySummary`, `ReportedSuppression`, `CheckOutcomes`).

| Phase | Branch suffix | Covers | Tests from §9 | Depends on |
|---|---|---|---|---|
| 1. Levels | `1-levels` | §3, §4, §5, §7, §8: `PolicyEngine` without suppressions, `AuthorshipVerdict`. | Resolution, agents, sides, ceiling and off, locked, off set, summary, invariants, exit codes. | — (Spec 007 phase 1) |
| 2. Suppressions | `2-suppressions` | §6, §10: `TestSubject.Version`, inline and config suppressions, `addedInChange`, XPD032. | Inline, config, order and marking, XPD032 scope; `HistoryNeverChangesALevel` extended to suppressions. | 1 (Spec 046 phase 1 [`InlineSuppressible`, `SuggestedSuppressionKey`]) |

Phase 1 is what Spec 018 needs to receive the off set, and what the first rule needs to reach an exit code.
