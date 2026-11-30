---
spec: "004"
status: draft
depends_on: ["001", "002", "003"]
---

# Spec 004: Findings Model & Rule Contract

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-004-findings-model--rule-contract) (Q7, Q10, Q17, Q19, Q20). This file says exactly what to build.
> Contract: the C# model in `Xping.Core/Findings` and `Xping.Core/Rules`. Internal: not in `schema/`. Spec 007 serializes findings into the public check result. Project: `Xping.Core`.

## 1. Summary

A rule is a small class that reads inputs and returns findings. This spec fixes:

- the rule catalog: IDs, slugs, categories, default levels (§3);
- the finding: subject, locations, message, evidence, confidence, and a stable ID (§4–§5);
- the rule contract and the inputs a rule can read (§6–§7);
- how history may touch a finding, and the harness that checks it for every rule (§8).

Rules of thumb behind every choice: **a rule decides from the diff and the current results whether a finding exists and how high it can go; history only adds evidence** (Q7). And **every input a rule reads is an in-memory value**, so a rule test needs no git, no files and no CI.

Several inputs come from specs that aren't written yet (017, 011, 023, 006/025, 008, 033). This spec defines the smallest shape each rule needs, in `Xping.Core/Rules/Inputs`, as Spec 003 did with `SourceFilePair`. The owning spec builds the producer and may add fields; it changes these shapes freely if its design needs it (nothing is released), updating this spec in the same PR.

## 2. Conventions

As Spec 003 §2: camelCase names, absent instead of placeholders, paths repo-relative with `/`, spans 1-based with an exclusive end, ordinal string compare.

| Topic | Rule |
|---|---|
| Purity | Rules don't do IO and don't read the clock, the environment or `.xping.yml`. Anything config-driven reaches a rule already applied (e.g. snapshot globs become a file role, §7.3). |
| Culture | Every number in text is formatted with the invariant culture. |
| Text | `message` and evidence `text` are plain text, one sentence, at most 200 UTF-16 code units. Code and names go in backticks. Reporters escape everything else, so quoted PR text or source can't inject markup. Rules build text with `FindingText` (§4.3), which keeps it inside the limit. |

## 3. Rule catalog

### 3.1 Levels and categories

```
level:    off | info | warn | block       (ordered)
category: weakening | triage | fingerprint | review | pipeline
```

- `level` is the policy level a finding ends up with (Spec 019). `off` drops the finding; `info` and `warn` report it; `block` also fails the check (exit 1). Spec 005 uses the same values in `.xping.yml`.
- Both are closed sets. A new value is an addition (Spec 007 minor bump).

### 3.2 Descriptor

```csharp
public sealed record RuleDescriptor(
    string Id,              // "XP001"
    string Slug,            // "assertion-removed"
    RuleCategory Category,
    string Title,           // "Assertion removed or weakened"
    PolicyLevel DefaultLevel,
    bool LevelLocked,
    IReadOnlyList<RuleInputRequirement> Inputs);   // §6.2
```

- `Id` matches `^XP\d{3}$`. It is the only key in config and suppressions (Q19). Never reused or renumbered. A dropped rule leaves a gap.
- `Slug` is lowercase kebab-case. It shows up in output and docs only, never as a key.
- `LevelLocked` means config can't set the level. Spec 019 turns any entry that names the rule or its category into exit 2: per rule, per category, agent overlay and path overrides (Q20, Q25). Entries that don't name it (`policy.default`, an override's `default`) don't apply to it either: a locked rule always resolves to its `DefaultLevel`.
- Docs fields (rationale, examples) are added by Spec 046.

### 3.3 The catalog

`RuleCatalog.All` lists one descriptor per rule ID, in ID order. Rule classes take their descriptor from it. It is the single source for docs (Spec 046), SARIF (Spec 037) and config validation (Spec 005). `RuleIds` keeps one constant per ID.

| ID | Slug | Category | Default | Locked | Inputs (required · optional) |
|---|---|---|---|---|---|
| XP001 | `assertion-removed` | weakening | warn | no | testChanges |
| XP002 | `timeout-loosened` | weakening | warn | no | testChanges · baselines, results |
| XP003 | `test-skipped` | weakening | warn | no | testChanges · baselines, pullRequestText |
| XP004 | `sut-mocked` | weakening | warn | no | testChanges |
| XP005 | `failure-triage` | triage | info | **yes** | results · baselines, testChanges, changedFiles |
| XP006 | `fingerprint-duplicated` | fingerprint | warn | no | testChanges, fingerprintSearch |
| XP007 | `fingerprint-changed` | fingerprint | warn | no | testChanges, fingerprintSearch |
| XP008 | `fingerprint-missing` | fingerprint | info | no | testChanges |
| XP009 | `expectation-changed` | review | info | no | testChanges, changedFiles |
| XP010 | `pipeline-weakened` | pipeline | warn | no | changedFiles |

Pre-spec §11.1 sets the defaults: weakening findings warn, and teams opt in to block. Each rule's own spec may change its row here.

## 4. Finding

```
finding:  id, ruleId, subject, discriminator?, locations[], message, evidence[], confidence, ceiling?, historyConfidence?
subject:  { kind: test, test } | { kind: file, path }
test:     key, name, fingerprint?, caseId?, previousName?
location: path, side, span?
evidence: kind, source, data, text
historyConfidence: level, runs
```

A rule returns findings **without a level**. Spec 019 resolves the level and wraps the finding. Spec 007 adds `slug`, `category` and `level` from the descriptor and the policy when it serializes.

### 4.1 Subject

What the finding is about. It feeds the ID (§5) and the "Failing tests" and per-test grouping in reporters.

- **`test`**: one test.
  - `key` is a Spec 002 key, built with `IdentityKeys`:
    - A finding from facts (diff rules) uses the **method key**: `IdentityKeys.ForFingerprint(fingerprint, null, null)` when the test version has a fingerprint, else `IdentityKeys.ForRunName(name, null)`. Facts carry no case ID, and a diff finding is about the declaration. One finding for an inherited test covers every concrete class, so no `@` part. To find its history, use `MethodKeys` (§7.4): history is stored under the execution keys.
    - A finding from results (XP005) uses the execution's stored `identity.key`, with its case and concrete class.
  - `name`: for a facts finding, the facts `name`, which is the **declaring** name (Spec 003 §3.2). For a results finding, the run name. `fingerprint` and `caseId` are copied when known.
  - Which version is the subject: the new one when there is one (modified, renamed, moved, split). A deleted test uses its old version. `previousName` is set when the paired old version had another name (rename, move), so a message can say "`A` renamed to `B`".
- **`file`**: a finding about a file, not a test. Examples: XP010 on a pipeline file, XP009 on a changed snapshot whose test can't be named.

**A method key can name more than one test.** A copied test keeps its fingerprint. NUnit overloads share an FQN. A merge gives two `TestChange`s with the same `New`. Three rules cover it:

- **Fold.** A rule returns at most one finding per subject and discriminator. Changes that lead to the same test version (a merge) become one finding, with evidence from each.
- **Shared key.** When a key belongs to more than one test version on the same side of the change set, `FindingIds.ForTest` (§5) adds `path|name|n` to the discriminator. `n` is the 1-based position among declarations with that path and name, in source order. It changes only when same-named overloads are reordered.
- **Environment (XP005).** One finding per execution key **per environment key**. The environment key is the discriminator. A test that fails on linux and on windows gets two findings, each with its own verdict. Spec 032 may group them in output.

### 4.2 Locations

`locations[]`, the first one primary. Reporters anchor on the primary location and list the rest.

- `side`: `head | base`. A deleted test or a removed pipeline line exists only on `base`. Reporters that need a head line (PR comment anchors, Code Quality) fall back to the file, or to the test's declaration on head when there is one (Spec 036).
- `span`: the Spec 003 span. Absent when only the file is known. A position from a session (`source { file, line }`) becomes `{ line, column: 1, endLine: line + 1, endColumn: 1 }`, the whole line.
- Empty only when nothing is known. Example: XP005 on a JUnit test with no source file. Reporters then show the subject's name.

### 4.3 Message

`message` is the headline: what happened, in one sentence, derived from the evidence data ("Timeout raised 8× on `OrderService_ProcessesBatch_Under250ms`"). The rule title comes from the descriptor, not the finding. For XP005 the message is the verdict ("Flaky on main (6.1 %), unrelated to this change: re-run"). There is no separate `verdict` field: one pipeline, one shape (§9).

`FindingText` builds every `message` and `text`:

- `FindingText.Name(string)` quotes a name in backticks. A name over 80 UTF-16 code units is cut in the middle (`` `Shop.Tests.Cart…AddsItem` ``), so both ends stay readable.
- `FindingText.Quote(string)` quotes untrusted text (PR text, a source line): whitespace collapsed, cut at 80 code units with `…`.
- `FindingText.Sentence(string)` cuts a sentence at 200 code units with a trailing `…`, without splitting a surrogate pair.

### 4.4 Evidence

One item per fact behind the finding. Agents read `data`; people read `text` (Spec 007: "keep all numbers structured").

- `kind`: a camelCase string. Each rule spec lists its kinds and their `data` keys. Open set: readers ignore kinds they don't know (Spec 007).
- `source`: `diff | results | attempts | history | pullRequest`. Closed. The history check (§8) depends on it.
- `data`: a map from camelCase key to a scalar (string, number, boolean) or a list of scalars. No nesting: anything nested is a second item. Keys are written in ordinal order.
- `text`: one sentence derived from `data`.

Example (XP002):

```json
{ "kind": "timeoutChange", "source": "diff",
  "data": { "newMs": 2000, "oldMs": 250, "ratio": 8 },
  "text": "Timeout raised from 250 ms to 2000 ms (8×)." }
{ "kind": "durationBaseline", "source": "history",
  "data": { "p99Ms": 236, "runs": 412, "window": 100 },
  "text": "p99 236 ms over the last 100 of 412 runs on main." }
```

### 4.5 Confidence and ceiling

Two different things, kept apart:

- **`confidence`**: `high | medium`. How sure the rule is that the pattern is real, decided from the diff and results. Most findings are `high`. XP004's guessed-class signals are `medium` (Q10).
- **`historyConfidence`**: how much history backs the history evidence. `level`: `low | medium | high`, and `runs`, the sample size behind it. Spec 025 owns the thresholds. Absent when no history evidence was used. This is the "12 runs: low confidence" of pre-spec §11.9.

**`ceiling`**: `info | warn`, optional. The highest level this finding may reach, set by the rule. Spec 019 takes the lower of the resolved policy level and the ceiling. A ceiling only lowers. Rules use it for signals that must never gate:

- XP004 `medium` findings: ceiling `info` (Q10).
- XP007 when the old fingerprint is still in use elsewhere (a duplicate fix): ceiling `info` (Spec 033).

A ceiling is set from the diff and the results only, never from history (Q7). XP001–XP004 never set one because production code changed in the same diff (Q17): deleting a test along with the class it tested is not lowered. It only adds context to the message.

## 5. Finding ID

```
id = "xf_" + hex16( SHA-256( UTF-8( ruleId "\n" anchor "\n" discriminator ) ) )
anchor = subject.test.key | "file:" + subject.path
```

`hex16` is the first 16 lowercase hex characters, as in Spec 001's signature.

- **`discriminator`**: empty by default. It tells two findings of one rule on one anchor apart, and it is stored on the finding so the ID can be checked. It must not contain line numbers, columns or anything else that moves when unrelated lines change. It has two parts, joined with `\n`:
  - The shared-key part from §4.1 (`path|name|n`), added by `FindingIds.ForTest` only when the key is shared.
  - The rule's own part. XP005 uses the environment key. XP010 uses the pattern ID plus the changed line's text with whitespace collapsed. Identical lines in one file are **one** finding with one evidence item per occurrence. XP009 on a snapshot file uses nothing.
- `FindingIds.ForTest(ruleId, TestVersion version, IReadOnlyList<TestChange> changes, string? ruleDiscriminator)` (it looks through `changes` for other versions on the same side with the same method key) and `FindingIds.ForFile(ruleId, path, ruleDiscriminator)` build both the discriminator and the ID. Rules don't hash by hand.
- **Granularity: one finding per rule per subject**, by default. XP001 on a test with three removed assertions is one finding with three evidence items. That matches suppressions, which apply to a whole test (Spec 003 §7) or a path (Spec 005), and keeps PR comments short. A rule that needs more must say so in its spec and set a discriminator.
- A rule must not return two findings with the same ID. The harness checks it (§8).

**What the ID survives**: line moves, reformatting, re-runs of the same commit (Spec 036), the same diff checked locally and in CI.

**What changes it**: a different subject key. That happens when a test without a fingerprint is renamed (its FQN key changes), or when a fingerprint changes. This is accepted: without a fingerprint, the name is the identity (Spec 002). XP008 exists to close that gap.

**What it's for**: Code Quality `fingerprint` (Spec 036), SARIF `partialFingerprints` (Spec 037), matching a finding across re-runs in the PR comment, and a handle for agents. Not for suppressions (they key on rule ID plus test or path, Q19). Not for a baseline mode either: every finding is about the diff, so there's nothing to baseline (pre-spec §11.1).

## 6. Rule contract

### 6.1 `IRule`

```csharp
public interface IRule
{
    RuleDescriptor Descriptor { get; }

    // Pure and deterministic: no IO, no clock, no environment. The same context gives the same
    // findings in the same order. An exception is a bug (Spec 018 turns it into a diagnostic),
    // except OperationCanceledException for the caller's token, which propagates.
    IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken);
}
```

- Rules are listed in one place in `Xping.Cli` (Spec 018). No reflection, no plugins (Q26).
- Rules return findings only. A rule that can't judge a test stays silent. The *why* goes in its spec's tests, not in output. The engine reports skipped rules and rule failures (Spec 018).

### 6.2 Inputs

```csharp
public enum RuleInput { TestChanges, ChangedFiles, Results, Baselines, PullRequestText, FingerprintSearch }
public sealed record RuleInputRequirement(RuleInput Input, bool Required);
```

This replaces the yes/no "needs history" flag. No rule needs history to run, but several use it when it's there.

- **Required** input missing → the engine skips the rule with a diagnostic (Spec 018).
- **Optional** input missing → the rule runs and sees `null`.
- A rule reads only inputs it declares. `RuleContext` (§7) enforces it: reading an undeclared input throws `UndeclaredRuleInputException`, in production and in tests. Spec 018 reports it like any rule exception.

## 7. Rule context (`Xping.Core/Rules`)

```csharp
// Everything available in this run. Built once by the CLI.
public sealed record RuleInputs(
    IReadOnlyList<TestChange>? TestChanges,
    IReadOnlyList<ChangedFile>? ChangedFiles,
    TestRun? Results,
    IBaselineSource? Baselines,
    PullRequestText? PullRequestText,
    IFingerprintSearch? FingerprintSearch);

// What one rule sees. Built per rule by the engine (Spec 018) or the harness.
public sealed class RuleContext
{
    public RuleContext(RuleDescriptor rule, RuleInputs inputs);

    // Each getter throws UndeclaredRuleInputException when the rule doesn't declare that input.
    public IReadOnlyList<TestChange>? TestChanges { get; }
    public IReadOnlyList<ChangedFile>? ChangedFiles { get; }
    public TestRun? Results { get; }
    public IBaselineSource? Baselines { get; }
    public PullRequestText? PullRequestText { get; }
    public IFingerprintSearch? FingerprintSearch { get; }
}
```

`null` means not available in this run (no results given, no history fetched, `--local` without PR text). Types live in `Xping.Core`, so `Xping.Core` stays free of providers and history (module boundaries). The CLI fills them from Specs 008, 011, 017, 023, 026.

### 7.1 `TestChange` (owner: Spec 017)

```csharp
public sealed record TestChange(
    TestChangeKind Kind,          // unchanged | modified | renamed | moved | split | merged | added | deleted
    TestVersion? Old,             // absent for added
    TestVersion? New,             // absent for deleted
    double? Similarity,           // when paired by body similarity
    bool? ClassUnderTestChanged); // Spec 018's flag (Q17); absent when unknown

public sealed record TestVersion(FileFacts File, TestFacts Test);
```

- Split and merged are one `TestChange` per pair: a test split into two gives two changes with the same `Old`.
- Tests on a `notAnalyzed` side never appear (Spec 003 §3.1). The matcher drops them.
- An ambiguous pairing gives one `deleted` and one `added` (Spec 017).
- Until Spec 017 ships, tests build `TestChange` lists by hand from the Spec 003 fixtures.

### 7.2 `TestRun` (owner: Spec 023)

```csharp
public sealed record TestRun(IReadOnlyList<TestSession> Sessions);
```

- The sessions of this logical run: imported files and `capture` attempts. Spec 023 replaces this record with the assembled run.
- Rules group executions by `identity.key` and read `attempt` for re-run evidence (Spec 001 §3.6).

### 7.3 `ChangedFile` (owner: Spec 011)

```csharp
public sealed record ChangedFile(SourceFilePair File, FileRole Role);
public enum FileRole { Test, Production, Snapshot, Pipeline, TestConfig, Build, Other }
```

`SourceFilePair` comes from Spec 003 §4. Spec 011 sets `Role` from its classification and `.xping.yml` (`analysis.*` globs). XP010 reads the text of `Pipeline`, `TestConfig` and `Build` files. XP009 reads `Snapshot` paths.

### 7.4 `IBaselineSource` (owner: Specs 006, 025)

```csharp
public interface IBaselineSource
{
    // Null when the test has no history in that environment. testKey is an execution key.
    TestBaseline? Find(string testKey, string environmentKey);

    // Every baseline, in every environment, whose key's method key (IdentityKeys.MethodKeyOf)
    // is one of methodKeys. Ordered by key, then environment key.
    IReadOnlyList<TestBaseline> ForMethod(IReadOnlyList<string> methodKeys);
}

public sealed record TestBaseline(
    string TestKey, string EnvironmentKey,
    int Runs, int FirstAttemptFailures, int FlakyRuns, int FinalFailures,
    int RunsSinceLastFailure, DateTimeOffset FirstSeen, DateTimeOffset? LastFailure,
    IReadOnlyList<BaselineSample> Window);

public sealed record BaselineSample(RunOutcome Outcome, double DurationMs, int Attempts);
public enum RunOutcome { Pass, Fail, Flaky }
```

Diff findings are keyed by method, but history is stored under execution keys (`fp:X@Concrete`, `fp:X#case`, `fqn:Concrete.M#case`). Two helpers bridge them:

- `IdentityKeys.MethodKeyOf(string key)`, added to Spec 002's `Xping.Session/Identity`: drops the `@` and `#` parts at the first unescaped delimiter (`fp:X@C#1` → `fp:X`, `fqn:A.B.M#1` → `fqn:A.B.M`).
- `MethodKeys.Of(TestFacts test)` in `Xping.Core/Rules`. With a fingerprint it returns `[fp:<fingerprint>]`. Without one it returns `fqn:<name>` plus `fqn:<concrete>.<method>` for each of the facts' `concreteClasses`, because an unfingerprinted inherited test's execution key uses the concrete class's run name. A concrete class in another file isn't in the facts (Spec 003 §3.2), so its history isn't found: the rule just gets less evidence.

XP002 on a parameterized test calls `ForMethod(MethodKeys.Of(test))` and gets one baseline per case and environment. Spec 025 says how to combine them.

The fields are Spec 006's lifetime counters and window (Q14, Q16). Derived numbers (rates, Wilson intervals, quantiles, runner slowdown) are Spec 025's pure functions over a `TestBaseline`, not fields here.

### 7.5 `PullRequestText` (owner: Spec 008)

```csharp
public sealed record PullRequestText(string? Title, string? Description, IReadOnlyList<string> CommitMessages);
```

Untrusted data (Q28): rules match keywords in it and quote it. They never interpret it. `--local` fills only `CommitMessages`.

### 7.6 `IFingerprintSearch` (owner: Spec 033)

```csharp
public interface IFingerprintSearch
{
    // Tests on head whose fingerprint marker holds this value (Spec 002 §6.2), in path then line order.
    IReadOnlyList<FingerprintUse> Find(string fingerprint);
}
public sealed record FingerprintUse(string Path, string TestName, Span Span);
```

- This is the one context member whose implementation reads the checkout (`git grep` plus a parse, Q12). It is read-only, and for a given checkout it is deterministic, so the rule stays a pure function of its context. Tests use an in-memory fake.
- It's named `Search`, not `Lookup`, because Spec 002's `IFingerprintLookup` maps run names to fingerprints at import.

## 8. History never lowers a finding (Q7)

The invariant for every rule: compare a context with no baselines against the same context with any baselines. What must stay the same:

- the list of finding IDs, in order;
- for each finding: `ruleId`, `subject`, `locations`, `confidence`, `ceiling`, and every evidence item whose `source` isn't `history`.

What may differ: `message`, `historyConfidence`, and evidence with `source: history`. History can change wording ("6 % flaky on main"). It can't add, remove, move or lower a finding.

`RuleHarness` (in `tests/Xping.Core.Tests/Rules`, next to the rule tests: rules live in `Xping.Core`):

- `AssertHistoryInvariant(rule, inputs)` runs the rule with `Baselines = null` and with each of the adversarial sources below, for every test key in the context and a few unrelated keys:
  - `Empty`: no baseline for any key.
  - `NeverFails`: 100 000 runs, 0 failures, durations 1 ms.
  - `AlwaysFails`: every run a final failure.
  - `HalfFlaky`: every other run `flaky`.
  - `Extreme`: durations of `double.MaxValue`, counters at `int.MaxValue`, a window longer than `Runs`, `LastFailure` before `FirstSeen`.
  - `Random(seed)`: three fixed seeds.
- `AssertDeterministic(rule, inputs)` evaluates twice, including on a context whose input lists are shuffled before the canonical order is restored. It asserts the same findings in the same order.
- `AssertWellFormed(rule, inputs)` evaluates the rule and checks:
  - unique IDs;
  - each ID equals the hash of its `ruleId`, anchor and stored `discriminator` (§5);
  - every location path is repo-relative;
  - every `message` and evidence `text` is at most 200 UTF-16 code units;
  - no `ceiling` when `rule.Descriptor.LevelLocked`.
- All three take `RuleInputs` and build each `RuleContext` from the rule's own descriptor, so a read of an undeclared input throws and fails the test (§6.2). Test-only rules outside the catalog work the same way.

Every rule spec (028–033, 085, 086) runs all three over its fixtures. That's the breakdown's "history-invariance test, run for every rule". The adversarial histories are in-memory `TestBaseline`s, so this spec doesn't wait for Spec 006's file format.

## 9. Decisions

| Question (breakdown) | Decision |
|---|---|
| XP005: finding or a separate verdict? | A finding. The verdict is its `message`, plus an evidence item `kind: triageVerdict` with `data.verdict`: `rerun \| investigate \| orderDependent \| mainBroken \| insufficientEvidence` (Spec 032 owns the values). Reporters pick out XP005 by rule ID for "Failing tests" (Q20). |
| Stable finding ID | §5: rule + subject key + an optional discriminator; no positions. |
| Confidence | Two fields (§4.5): detection `confidence` (`high \| medium`) and `historyConfidence` (level + runs). The old `EvidenceLevel` stays in `Triage` until Spec 060. |
| "Needs history" | Per-input required/optional (§6.2). Spec 018 skips a rule only for a missing *required* input. |
| Per-finding level | `ceiling` (§4.5). Replaces the "severity hint". |
| "Verdict text vs evidence data" | `message` + `evidence[].text` vs `evidence[].data`. |

## 10. Tests (`Xping.Core.Tests`)

- `TheCatalogHasOneDescriptorPerRuleId` / `RuleIdsAreSequentialFromXP001` / `SlugsAreUniqueKebabCase`
- `OnlyXP005IsLevelLocked` / `TheCatalogMatchesTheBreakdownTable` (§3.3, as data)
- `AFindingIdIgnoresPositions` (same finding, span moved 40 lines) / `AFindingIdDependsOnRuleSubjectAndDiscriminator`
- `AFactsFindingUsesTheMethodKey` (fingerprinted → `fp:…`, none → `fqn:…`, never `@` or `#`) / `AResultsFindingUsesTheExecutionKey`
- `ARenamedUnfingerprintedTestGetsANewId` (documents §5)
- `FindingsOrderByRuleThenPathThenLineThenId` (`FindingOrder`)
- `ASessionLineBecomesAWholeLineSpan`
- `EvidenceDataIsFlat` (nested data is refused at construction) / `EvidenceKeysAreWrittenInOrdinalOrder`
- `ACeilingOnlyLowers` (the helper Spec 019 will call: `min(level, ceiling)`)
- `ASharedKeyGetsADeclarationDiscriminator` (two tests with one fingerprint; two NUnit overloads) / `AnUnsharedKeyHasNoDeclarationPart`
- `XP005FindingsDifferByEnvironment` (`FindingIds` with two environment keys gives two IDs)
- `AnUndeclaredInputThrows` / `ADeclaredMissingInputIsNull`
- `MethodKeyOfDropsClassAndCase` (escaped `\@` and `\#` kept) / `MethodKeysOfAnUnfingerprintedInheritedTestIncludeEachConcreteClass`
- `NamesAreCutInTheMiddle` / `SentencesAreCutAt200CodeUnits` / `ACutNeverSplitsASurrogatePair`
- Harness self-tests, using two test-only rules outside the catalog:
  - `EchoRule` (one finding per added test) passes all three checks.
  - `HistoryLoweringRule` (drops a finding when a baseline says it never fails) fails `AssertHistoryInvariant` with a message naming the finding.
  - `UndeclaredInputRule` fails every assertion with `UndeclaredRuleInputException`.
  - `DuplicateIdRule` fails `AssertWellFormed`.
  - `LongMessageRule` fails `AssertWellFormed` on its `message`.
- `ARuleRunsFromFactsFixturesAlone`: `EchoRule` over a `TestChange` list built from `samples/facts/problem2-hollowed` (Spec 003).

## 11. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Findings` | New: `Finding`, `FindingSubject`, `TestSubject`, `FindingLocation`, `LocationSide`, `Evidence`, `EvidenceSource`, `EvidenceValue`, `DetectionConfidence`, `HistoryConfidence`, `FindingIds`, `FindingOrder`, `FindingText`. |
| `Xping.Core/Rules` | `RuleIds` gains XP006–XP010. New: `PolicyLevel`, `RuleCategory`, `RuleDescriptor`, `RuleCatalog`, `RuleInput`, `RuleInputRequirement`, `IRule`, `RuleInputs`, `RuleContext`, `UndeclaredRuleInputException`, `MethodKeys`. The `TODO(spec)` remark on `RuleIds` narrows to what is still missing: the rule classes (Specs 028–033, 085, 086), the engine (018) and policy (019). |
| `Xping.Session/Identity` | `IdentityKeys.MethodKeyOf` (§7.4), with tests in `Xping.Session.Tests`. |
| `Xping.Core/Rules/Inputs` | New: `TestChange`, `TestChangeKind`, `TestVersion`, `TestRun`, `ChangedFile`, `FileRole`, `IBaselineSource`, `TestBaseline`, `BaselineSample`, `RunOutcome`, `PullRequestText`, `IFingerprintSearch`, `FingerprintUse`. |
| `tests/Xping.Core.Tests/Rules` | `RuleHarness` and the adversarial baseline sources (§8). |
| `Xping.Core/Triage` | Untouched. Its internal `Finding` is a different type; Spec 060 deletes or adapts it. |

No new diagnostic codes, no exit codes, no `schema/` change.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Running rules, isolation, timing, skip diagnostics (Spec 018).
- Levels after policy, suppressions, exit codes (Spec 019).
- JSON form of findings (Spec 007).
- The producers of every §7 input (Specs 011, 017, 023, 006/025/026, 008, 033).
- The rules themselves (028–033, 085, 086).

## 12. Open questions and risks

- **Placeholder inputs drift.** §7 shapes are guesses at specs not yet written. Mitigation: the owning spec edits them in its own PR; rule specs built earlier pick up the change at compile time.
- **One finding per test may hide detail** a reviewer wants inline (three removed assertions, three lines). Evidence items carry each span, and Spec 035 can show them. Split only if the dataset study (Spec 065) shows a need.
- **No way to gate on `medium` XP004 findings.** The breakdown's "unless `.xping.yml` raises it" (Spec 031) has no config shape. A ceiling is hard. Add a policy key later if teams ask (additive).
- **Renaming an unfingerprinted test changes its finding IDs.** Accepted (§5). XP008 nudges teams to add fingerprints.
- **Spec 007 lists `location` as a generic field on every finding.** XP005 on a JUnit test without a source file has none (§4.2). Spec 007 must make it optional, with the subject name as the fallback.
- **`ChangedFile` carries file text** for every changed file. Spec 011 may make the text lazy if memory shows up in the 30 s benchmark (Spec 038).

## 13. Implementation phases

Built on `feat/spec-004-findings-and-rule-contract` off `main`, one branch per phase (`phase/spec-004-findings-and-rule-contract/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow).

Phase 2 uses Spec 003's `FileFacts`, `TestFacts`, `SourceFilePair` and fixtures, and Spec 002's `IdentityKeys`, so it starts only after Specs 002 and 003 are merged into `main`. Phase 1 needs neither: subject keys are strings.

| Phase | Branch suffix | Covers | Tests from §10 | Depends on |
|---|---|---|---|---|
| 1. Findings and catalog | `1-findings` | §3–§5: levels, categories, descriptors, `RuleCatalog`, `RuleIds` XP006–XP010, the finding model, `FindingIds.ForFile` and the ID hash, `FindingOrder`, `FindingText`, the ceiling helper. | Catalog, ID, order, span, evidence, text and ceiling tests; `XP005FindingsDifferByEnvironment`. | — |
| 2. Rule contract and harness | `2-contract` | §6–§8: `IRule`, inputs, `RuleInputs`, `RuleContext`, the `Inputs` records, `FindingIds.ForTest`, `MethodKeys`, `IdentityKeys.MethodKeyOf`, `RuleHarness` with the adversarial sources. | Method/execution key tests, shared-key and method-key tests, undeclared-input tests, harness self-tests, `ARuleRunsFromFactsFixturesAlone`. | 1; Specs 002, 003 on `main` |
