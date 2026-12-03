---
spec: "004"
status: done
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
| Text | `message` and evidence `text` are plain text, one sentence, at most 200 UTF-16 code units. Names and quoted text go in code spans built by `FindingText` (§4.3); everything else is the rule's own wording and numbers. Reporters render code spans as code and escape everything else, so quoted PR text or source can't inject markup. |
| Terms | The **execution key** is the stored `identity.key` of an execution (Spec 002 §3), with any `@` and `#` parts. Spec 002's **method key** (`IdentityKeys.MethodKey`) drops only the `#` part. The **declaration key** (§7.4) drops both. An `fp:` declaration key names one declaration whatever class it ran on and whatever case. An `fqn:` key of an inherited test keeps the concrete class (its run name is `Concrete.Method`), so one declaration has one `fqn:` declaration key per concrete class; `DeclarationKeys.Of` (§7.4) lists them. |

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
- `LevelLocked` means config can't set the level. Loading `.xping.yml` (Spec 005 §8) turns any entry that names the rule or its category into exit 2: per rule, per category, agent overlay and path overrides (Q20, Q25). Entries that don't name it (`policy.default`, an override's `default`) don't apply to it either: a locked rule always resolves to its `DefaultLevel`.
- Docs fields are added by Spec 046 (§3): `Summary` (plain, one or two sentences), `InlineSuppressible`, `SuggestedSuppressionKey`, `RuleCatalog.HelpUri`, and a Markdown guide per rule with the rationale and examples.

### 3.3 The catalog

`RuleCatalog.All` lists one descriptor per rule ID, in ID order. Rule classes take their descriptor from it. It is the single source for docs (Spec 046), SARIF (Spec 037) and config validation (Spec 005). `RuleIds` keeps one constant per ID.

| ID | Slug | Title | Category | Default | Locked | Inputs (required · optional) |
|---|---|---|---|---|---|---|
| XP001 | `assertion-removed` | Assertion removed or weakened | weakening | warn | no | testChanges |
| XP002 | `timeout-loosened` | Timeout loosened | weakening | warn | no | testChanges · baselines, results, changedFiles |
| XP003 | `test-skipped` | Test skipped, disabled or deleted | weakening | warn | no | testChanges · baselines, pullRequestText, changedFiles |
| XP004 | `sut-mocked` | Class under test mocked | weakening | warn | no | testChanges |
| XP005 | `failure-triage` | Failing test triage | triage | info | **yes** | results · baselines, testChanges, changedFiles |
| XP006 | `fingerprint-duplicated` | Fingerprint duplicated | fingerprint | warn | no | testChanges, fingerprintSearch |
| XP007 | `fingerprint-changed` | Fingerprint changed | fingerprint | warn | no | testChanges, fingerprintSearch, changedFiles |
| XP008 | `fingerprint-missing` | Test without a fingerprint | fingerprint | info | no | testChanges |
| XP009 | `expectation-changed` | Expected value changed | review | info | no | testChanges, changedFiles |
| XP010 | `pipeline-weakened` | Test pipeline weakened | pipeline | warn | no | changedFiles |

**Reserved, not in `RuleCatalog`:** XP011 `mutants-survived` (Spec 068, optional, built by demand). It adds the input `mutations` (§6.2, §7) and the evidence source `mutation` (§4.4) when built. No other rule takes the ID. If Spec 068 O1 decides the rule is paid, it takes an ID in XP500–XP999 instead and XP011 is retired.

**Reserved for paid rules:** XP500–XP999 (Spec 075 §10). This catalog never takes them; rules of the paid build `xping-pro` take nothing else.

Titles are sentence case, no final period, at most 60 characters. The catalog tests (§10) check the formats, uniqueness, ID order, and that no rule defaults to `off`.

Pre-spec §11.1 sets the defaults: weakening findings warn, and teams opt in to block. Each rule's own spec may change its row here.

## 4. Finding

```
finding:  id, ruleId, subject, discriminator?, locations[], message, evidence[], confidence, ceiling?, historyConfidence?
subject:  { kind: test, test } | { kind: file, path }
test:     key, origin, name, fingerprint?, caseId?, previousName?
location: path, side, span?, headPath?
evidence: kind, source, data, text
historyConfidence: level, runs
```

A rule returns findings **without a level**. Spec 019 resolves the level and wraps the finding. Spec 007 adds `slug`, `category` and `level` from the descriptor and the policy when it serializes.

### 4.1 Subject

What the finding is about. It feeds the ID (§5) and the "Failing tests" and per-test grouping in reporters.

- **`test`**: one test.
  - `key` is a Spec 002 key, built with `IdentityKeys`:
    - A finding from facts (diff rules) uses the **declaration key** (§2): `IdentityKeys.ForFingerprint(fingerprint, null, null)` when the test version has a fingerprint, else `IdentityKeys.ForRunName(name, null)`. Facts carry no case ID, and a diff finding is about the declaration. One finding for an inherited test covers every concrete class, so no `@` part. To find its history, use `DeclarationKeys` (§7.4): history is stored under execution keys.
    - A finding from results (XP005) uses the execution key, with its case and concrete class.
  - `name`: for a facts finding, the facts `name`, which is the **declaring** name (Spec 003 §3.2). For a results finding, the run name (`IdentityKeys.RunName(fullyQualifiedName, concreteClass)`). `fingerprint` and `caseId` are copied when known.
  - Which version is the subject: the new one when there is one (modified, renamed, moved, split). A deleted test uses its old version. `previousName` is set when the paired old version had another name (rename, move), so a message can say "`A` renamed to `B`". A merge has no single old name, so it never sets `previousName`: every change of one merge gives the same subject, whichever one a rule folds from.
  - `DeclaringName` (C# only, not serialized, not part of the key or ID): the test's name in its declaring class, with no parameters and no case ID. The facts `name` for a facts finding, `identity.fullyQualifiedName` for a results finding. What a config `test` suppression matches (Spec 005 §6.2).
  - `OnHead` (C# only, not serialized, not part of the key or ID): false only for a deleted test's subject (`TestChange.New` is null); true for every results finding. A suppression new in a PR doesn't apply to a test the PR deleted (Spec 005 §6.2).
  - `Version` (C# only, not serialized, not part of the key, ID or equality): the subject's `TestVersion` (`New`, or `Old` for a deleted test), set by `TestSubject.From(TestChange)`; null for a results finding. Spec 019 reads the inline suppressions on it (Spec 019 §6.1).
  - `origin`: `facts | results`, which kind of key it is. `TestSubject.From(TestChange)` sets `facts` and `TestSubject.From(TestExecution)` sets `results`; these are the only constructors, so every rule fills a subject the same way.
- **`file`**: a finding about a file, not a test. Examples: XP010 on a pipeline file, XP009 on a changed snapshot file (always a file finding: a snapshot can't be tied to one test reliably, Spec 085 §6).

**A declaration key can name more than one test.** A copied test keeps its fingerprint. NUnit overloads share an FQN. A merge gives two `TestChange`s with the same `New`. Three rules cover it:

- **Fold.** A rule returns at most one finding per subject and discriminator. Changes that lead to the same test version (a merge) become one finding, with evidence from each.
- **Shared key.** Each `TestChange` has one subject version (§4.1: `New`, or `Old` for a deleted test). When a declaration key belongs to more than one distinct subject version among the context's `TestChange`s, `FindingIds.ForTest` (§5) adds `side|path|name|n` to the discriminator. `side` and `path` are the version's (`TestVersion.Side`, `TestVersion.Path`, §7.1), and `n` is the 1-based position among declarations on that side with that path and name, in source order. A modified test isn't shared with its own old version (one subject version), a merge isn't either (one `New`), but a deleted test and an unpaired added test with one fingerprint are, so a rule that reports both gets two IDs. Only tests in the change set are seen: a fingerprint shared with an unchanged file doesn't count, and doesn't need to, because only two findings in one result can collide. The ID of the original test's finding changes when a copy appears or goes away; accepted.
- **Environment (XP005).** One finding per execution key **per environment key and target**. A test that fails on linux and on windows, or on `net8.0` and `net10.0`, gets one finding each, each with its own verdict, because baselines are kept per environment key and target (Spec 024). Spec 032 may group them in output. Executions marked `indistinct` (Spec 002 §7) share a key though they are different tests: XP005 folds them into one finding, with evidence from each. Two failing assemblies with one key and target fold the same way; one failing assembly beside a passing one is that test's finding, without history (Spec 032 §4.2).

### 4.2 Locations

`locations[]`, the first one primary. Reporters anchor on the primary location and list the rest.

- `path`: repo-relative, `/` separators, not empty, no leading `/`, no `\`, no drive letter (`C:/…`), no empty, `.` or `..` segments (so no `a//b` or trailing `/`). The path on that side: a base location in a renamed file uses the old path (`TestVersion.Path`, §7.1). `FindingLocation` refuses anything else at construction.
- `headPath`: set only on a base location in a file that still exists on head under another name (a renamed file). Policy overrides and path suppressions (Spec 005 §6.1, §6.2) match the primary location's **policy path**, `headPath ?? path`: the file's current place decides who owns it, so a deleted test in `tests/Legacy/A.cs` renamed to `tests/Core/A.cs` is under the `tests/Core/**` policy.
- `side`: `head | base`. A deleted test or a removed pipeline line exists only on `base`. Reporters that need a head line (PR comment anchors, Code Quality) fall back to the file, or to the test's declaration on head when there is one (Spec 036).
- `span`: the Spec 003 span. Absent when only the file is known. A position from a session (`source { file, line }`) becomes `{ line, column: 1, endLine: line + 1, endColumn: 1 }`, the whole line, on `head` (results come from the tested commit). `FindingLocation.FromSession(SourceLocation?)` does it and never throws: no `line` gives a location without a span, and a `file` that isn't a valid repo-relative path (a PDB path the producer couldn't relativize) gives no location (null). A bad path in one session must not fail the whole rule.
- Empty only when nothing is known. Example: XP005 on a JUnit test with no source file. Reporters then show the subject's name. Spec 007 makes `locations` an array that may be empty, not one required `location`.

### 4.3 Message

`message` is the headline: what happened, in one sentence, derived from the evidence data ("Timeout raised 8× on `OrderService_ProcessesBatch_Under250ms`"). The rule title comes from the descriptor, not the finding. For XP005 the message is the verdict ("Flaky on `main` (6.1 %), not linked to this change: re-run.", Spec 032 §10.3). There is no separate `verdict` field: one pipeline, one shape (§9).

`FindingText` builds every `message` and `text`:

- `FindingText.Name(string)` makes a name a code span. Control characters become spaces, so a span stays on one line. A name over 80 UTF-16 code units is cut in the middle (`` `Shop.Tests.Cart…AddsItem` ``), so both ends stay readable.
- `FindingText.Quote(string)` makes untrusted text (PR text, a source line) a code span: whitespace and control characters collapsed to one space, trimmed, cut at 80 code units with `…`.
- **Code spans** follow CommonMark: the fence is one backtick more than the longest backtick run inside, and a space pads both ends when the content starts or ends with a backtick, or starts and ends with a space (CommonMark would strip one). Empty content becomes `` ` ` ``. .NET names contain backticks (`` Box`1.Holds ``, Spec 002 §4), so a plain pair of backticks isn't enough. Text outside code spans comes from the rule, never from input.
- `FindingText.Sentence(string)` cuts a sentence at 200 code units with a trailing `…`. It never cuts inside a code span or a surrogate pair: a span that crosses the limit is dropped whole and the `…` goes before it.
- No cut is needed for normal names: two 80-unit names and the rule's wording fit. The cuts guard the limit, they aren't a layout tool.

### 4.4 Evidence

One item per fact behind the finding. Agents read `data`; people read `text` (Spec 007: "keep all numbers structured").

- `kind`: a camelCase string. Each rule spec lists its kinds and their `data` keys. Open set: readers ignore kinds they don't know (Spec 007).
- `source`: `diff | results | attempts | history | pullRequest | verdict`. Closed. The history check (§8) depends on it.
  - `history`: anything read from baselines. An item that mixes history with other inputs (a re-run rate compared with the rate on main) is `history`.
  - `verdict`: the rule's conclusion drawn from its other items, such as XP005's `triageVerdict`. It may change when history changes (Q7: history may change the verdict text). At most one per finding.
- `data`: a map from camelCase key (`^[a-z][a-zA-Z0-9]*$`) to an `EvidenceValue`: a string, a 64-bit integer, a finite double, a boolean, or a list of one of those types. No nesting: anything nested is a second item. No NaN or infinity: a rule that divides by a count of zero leaves the key out. Keys are kept and written in ordinal order. `Evidence` refuses anything else at construction.
- `text`: one sentence derived from `data`.
- A finding has at least one evidence item whose `source` is neither `history` nor `verdict`. It exists because of the diff or the results (Q7), and that item says what it saw.

Example (XP002):

```json
{ "kind": "timeoutChange", "source": "diff",
  "data": { "change": "raised", "newLine": 13, "newMs": 2000, "newText": "new CancellationTokenSource(TimeSpan.FromSeconds(2))",
            "oldLine": 13, "oldMs": 250, "oldText": "new CancellationTokenSource(TimeSpan.FromMilliseconds(250))",
            "ratio": 8, "source": "cancellationToken" },
  "text": "Timeout raised from 250 ms to 2000 ms (8×)." }
{ "kind": "durationBaseline", "source": "history",
  "data": { "dispersion": 0.12, "p50Ms": 181, "p95Ms": 224, "p99Ms": 236, "quantile": "p99",
            "runs": 412, "samples": 100, "window": 100 },
  "text": "p99 236 ms over the last 100 of 412 runs on `main`." }
```

### 4.5 Confidence and ceiling

Two different things, kept apart:

- **`confidence`**: `high | medium`. How sure the rule is that the pattern is real, decided from the diff and results. Most findings are `high`. XP004's partial-mock replacements and guessed-class signals are `medium` (Q10, Spec 031 §5), and so are XP001's level drops and loosened parameters next to a check XP001 can't see (Spec 028 §7), XP002's removed limits next to a new helper call (Spec 029 §5.2), XP003's conditional skips and ambiguous deletions (Spec 030 §5), and XP010's changed test filters (Spec 086 §5.5). A `medium` finding never gates, so it always carries ceiling `info`; config can't raise it (Spec 005 §6.7). A locked rule's findings are `high`: XP005 is sure the test failed, and how sure the verdict is goes in `historyConfidence`.
- **`historyConfidence`**: how much history backs the history evidence. `level`: `low | medium | high`, and `runs`, the sample size behind it. Spec 025 §7 owns the thresholds and the floor below which history isn't cited; a finding citing several history items takes the weakest. Absent when no history evidence was used. This is the "12 runs: low confidence" of pre-spec §11.9.

**`ceiling`**: `info | warn`, optional. The highest level this finding may reach, set by the rule. Spec 019 takes the lower of the resolved policy level and the ceiling. A ceiling only lowers. Rules use it for signals that must never gate:

- XP004 `medium` findings: ceiling `info` (Q10, Spec 031 §5).
- XP006 when the test already had the duplicated fingerprint before the diff: ceiling `info` (Spec 033 §5.1).
- XP007 when the old fingerprint stays on an established use (a duplicate fix): ceiling `info` (Spec 033 §6.2).
- XP001 `medium` findings: ceiling `info` (Spec 028 §7).
- XP002 `medium` findings: ceiling `info` (Spec 029 §5.2).
- XP003 `medium` findings: ceiling `info` (Spec 030 §5).
- XP010 `testFilterChanged` findings (`medium`): ceiling `info`; a changed filter may run more tests or fewer (Spec 086 §5.5).

A ceiling is set from the rule's other inputs, never from baselines (Q7). `PolicyLevels.ApplyCeiling(level, ceiling)` returns the lower of the two; Spec 019 calls it. XP001–XP004 never set one because production code changed in the same diff (Q17): deleting a test along with the class it tested is not lowered. It only adds context to the message. The one planned exception is XP011 (Spec 068 §7.6, optional, unbuilt): its signal, mutants that survive, can come from production code alone, so it gets `medium` and ceiling `info` when code in the mutation reports changed.

## 5. Finding ID

```
id = "xf_" + hex16( SHA-256( UTF-8( ruleId "\n" anchor "\n" discriminator ) ) )
anchor = subject.test.key | "file:" + subject.path
```

`hex16` is the first 16 lowercase hex characters, as in Spec 001's signature.

- **`discriminator`**: empty by default. It tells two findings of one rule on one anchor apart, and it is stored on the finding so the ID can be checked. It must not contain line numbers, columns or anything else that moves when unrelated lines change. It has two parts, joined with `\n`:
  - The shared-key part from §4.1 (`side|path|name|n`), added by `FindingIds.ForTest` only when the key is shared.
  - The rule's own part. XP005 uses the environment key, plus `\n` and the target when the execution has one (an execution without an `environment` uses the empty string). XP010 uses the pattern ID (its evidence kind), `|`, and the changed line's text with whitespace collapsed (Spec 086 §9.1). Identical lines in one file are **one** finding with one evidence item per occurrence. XP009 on a snapshot file uses nothing.
  - Either part may be empty. With both present, the shared-key part comes first.
- Three builders make both the discriminator and the ID. Rules don't hash by hand:
  - `FindingIds.ForTest(ruleId, TestVersion version, IReadOnlyList<TestChange> changes, string? ruleDiscriminator)`: facts findings. It looks through the distinct subject versions of `changes`, on either side, for another one with the same declaration key (§4.1).
  - `FindingIds.ForExecution(ruleId, string executionKey, string? ruleDiscriminator)`: results findings (XP005). No shared-key part: an execution key is already per case and concrete class.
  - `FindingIds.ForFile(ruleId, path, ruleDiscriminator)`: file findings.
- Each returns a `FindingId(Value, Discriminator)`, which `Finding` takes as is. Its constructor is internal, so only the builders make one. An empty discriminator is stored as absent.
- **Granularity: one finding per rule per subject**, by default. XP001 on a test with three removed assertions is one finding with three evidence items. That matches suppressions, which apply to a whole test (Spec 003 §7) or a path (Spec 005), and keeps PR comments short. A rule that needs more must say so in its spec and set a discriminator.
- A rule must not return two findings with the same ID. The harness checks it (§8).

**What the ID survives**: line moves, reformatting, re-runs of the same commit (Spec 036), the same diff checked locally and in CI (XP005 aside: the environment differs).

**What changes it**: a different subject key. That happens when a test without a fingerprint is renamed (its FQN key changes), or when a fingerprint changes. This is accepted: without a fingerprint, the name is the identity (Spec 002). XP008 exists to close that gap.

**What it's for**: Code Quality `fingerprint` (Spec 036), SARIF `partialFingerprints` (Spec 037), matching a finding across re-runs in the PR comment, and a handle for agents. Not for suppressions (they key on rule ID plus test or path, Q19). Not for a baseline mode either: every finding is about the diff, so there's nothing to baseline (pre-spec §11.1).

### 5.1 Order

`FindingOrder.Compare` sorts findings by:

1. `ruleId`, ordinal;
2. primary location `path`, ordinal; findings without a location come after the ones with one;
3. primary location `side`: `head` before `base`;
4. primary span start line, then column; a location without a span comes first in its file;
5. `id`, ordinal.

The ID breaks every tie, so the order is total. Evidence keeps the order the rule gives it, which must not depend on the order of the inputs (§8).

## 6. Rule contract

### 6.1 `IRule`

```csharp
public interface IRule
{
    RuleDescriptor Descriptor { get; }

    // Pure and deterministic: no IO, no clock, no environment. The same context gives the same
    // findings, whatever the order of the input lists. An exception is a bug (Spec 018 turns it
    // into a diagnostic), except OperationCanceledException for the caller's token, which propagates.
    IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken);
}
```

- The returned list may be in any order. Spec 018 sorts all findings with `FindingOrder` (§5.1). A rule must not depend on the order of `TestChanges` or `ChangedFiles`: the producers don't promise one. `Results` has a fixed order from Spec 023, whatever order the files came in.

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
    TestPairing? PairedBy,        // fingerprint | name | body | containment; absent for added and deleted
    double? Score,                // Dice or containment score, when PairedBy is body or containment
    IReadOnlyList<TestVersion> AmbiguousWith, // added and deleted only (Spec 017 §4.3)
    bool IsPrimary)               // the change a split's group finding goes on (Spec 017 §9)
{
    // Spec 018's class-under-test flag (Q17, Spec 018 §5.1); set after matching, absent when no guess.
    public ClassUnderTestChange? ClassUnderTest { get; init; }

    // The subject version (§4.1): New, or Old for a deleted test.
    public TestVersion Subject { get; }
}

public sealed record TestVersion(FileFacts File, LocationSide Side, TestFacts Test)
{
    // The file's path on this side: File.OldPath ?? File.Path on base, File.Path on head.
    public string Path { get; }

    // 1-based position among declarations on this side of this file with this name, in source
    // order: the n of the shared-key part (§4.1).
    public int Ordinal { get; }
}
```

- `Side` says which version of the file the test is in, so a location and the shared-key check (§4.1) use the right path. `TestVersion` refuses a side the file doesn't have (base of an added file, head of a deleted one) and a test that isn't among that side's `Tests`.
- `TestChange` refuses a shape its kind can't have: only `added` has no `Old`, only `deleted` has no `New`, `Old` is on base and `New` on head. Spec 017 §9 adds the checks for `PairedBy`, `Score` and `AmbiguousWith`, and says what each means.
- `FindingLocation.From(TestVersion)` builds a test's location: the test's span at `Path` on its side, with `headPath` set on a base location in a renamed file (§4.2).
- Split and merged are one `TestChange` per pair: a test split into two gives two changes with the same `Old`. A rule that compares a split as a group reports on its `IsPrimary` change only, so one loss is one finding. "Paired" means every change with both `Old` and `New`, `split` and `merged` included.
- The list holds every test in the change set's analyzed test files, `unchanged` included (XP006 counts an `unchanged` test as a use of its fingerprint, Spec 033 §5.1).
- Tests in a file with a `notAnalyzed` side never appear, on either side (Spec 003 §3.1: "its tests get no findings"). The matcher drops them.
- A test can move into a file that wasn't analyzed. So the matcher reports no `deleted` change for a test while a test file **of the same language** has a `notAnalyzed` head side, and no `added` change while one has a `notAnalyzed` base side. A test can't move across languages, so an unparsable Python file or an unsupported `go` file doesn't hide a C# deletion. A missed finding beats a false "test deleted" (XPD008 already says what wasn't analyzed).
- When one language has more candidate pairs than Spec 017's cap, its tests never appear either (XPD028, Spec 017 §8).
- Ambiguous tests stay `deleted` and `added`, each listing in `AmbiguousWith` every test on the other side it was ambiguous with; there can be several (Spec 017 §4.3).
- A live test that was disabled is a pair, not `deleted`; its `New.Test.Disabled` is set (Spec 017 §6).
- Spec 017 (`TestChangeMatcher`) builds the list. Until it ships, tests build `TestChange` lists by hand from the Spec 003 fixtures.
- `ClassUnderTest` is `ClassUnderTestChange(Type, bool? Changed, Paths)`: the guessed class, whether a changed production file declares it (`null` when unknown, never read as `false`), and those files. Spec 018 §5 sets it; rules use it for wording only. XP005's verdict counts as wording: it is locked at `info` and never gates (Spec 032 §7).

### 7.2 `TestRun` (owner: Spec 023)

```csharp
public sealed record TestRun(IReadOnlyList<TestSession> Sessions, IReadOnlyList<EnvironmentRun> Environments);
```

- The assembled run of Spec 023 §3: sessions merged per environment key, each test once per `(key, target, assembly)`, duplicates across files removed and attempts ordered and numbered across sessions.
- Rules read `Environments[].Tests[].Attempts` for re-run evidence, in that order, never re-sorted. `Indistinct` attempts are not one test's retries (Spec 023 §5.5, §6.1).

### 7.3 `ChangedFile` (owner: Spec 011)

```csharp
public sealed record ChangedFile(SourceFilePair File, FileRole Role);
public enum FileRole { Test, Production, Snapshot, Pipeline, TestConfig, Build, Other }
```

`SourceFilePair` comes from Spec 003 §4. Spec 011 sets `Role` from its classification and the base side's `.xping.yml` (`analysis.*` globs, Spec 011 §6). XP010 reads the text of `Pipeline`, `TestConfig` and `Build` files. XP009 reads `Snapshot` paths. Text is loaded for `Pipeline`, `TestConfig` and `Build` files, and for `Test` and `Production` files in an analyzed language (Spec 011 §7.1). Any other file has `File.Omitted = NotNeeded`; a binary, too large or capped side has its text `null` and `File.Omitted`/`File.OmittedSides` set (Spec 011 §7.2).

### 7.4 `IBaselineSource` (owner: Specs 006, 025)

```csharp
public interface IBaselineSource
{
    // The branch the history was recorded on (the default branch), for messages ("flaky on main").
    // Input like any other: rules put it in text with FindingText.Name.
    string Branch { get; }

    // Null when the test has no history there. testKey is an execution key; target is the
    // execution's target, null when it has none (Spec 024 keys baselines on environment + target).
    TestBaseline? Find(string testKey, string environmentKey, string? target);

    // Every baseline, in every environment and target, whose key's declaration key
    // (IdentityKeys.DeclarationKey) is one of declarationKeys. Ordered by key, environment key,
    // then target (null first), ordinal.
    IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys);
}

public sealed record TestBaseline(
    string TestKey, string EnvironmentKey, string? Target,
    int Runs, int FlakyRuns, int FinalFailures,
    int RunsSinceLastFailure, DateTimeOffset FirstSeen, DateTimeOffset? LastFailure,
    IReadOnlyList<BaselineSample> Window);

// Signature: the first failing attempt's (Spec 001), absent for a pass or when none was written.
// DurationMs: the passing attempt's; null for Fail (Spec 006 §5.2).
public sealed record BaselineSample(RunOutcome Outcome, double? DurationMs, int Attempts, FailureSignature? Signature);
public enum RunOutcome { Pass, Fail, Flaky }
```

`Window` is oldest first. XP005 matches a failure against `Signature` (same `version` and `dialect` only, Spec 001); `FailureSignature` is Spec 001's type from `Xping.Session`.

Diff findings are keyed by declaration, but history is stored under execution keys (`fp:X@Concrete`, `fp:X#case`, `fqn:Concrete.M#case`). Two helpers bridge them:

- `IdentityKeys.DeclarationKey(string key)`, added to Spec 002's `Xping.Session/Identity` next to `MethodKey`: cuts the key at its first unescaped `@` or `#` (`fp:X@C#1` → `fp:X`, `fqn:A.B.M#1` → `fqn:A.B.M`). In an `fqn:` key an `@` is always escaped, so only `#` cuts it.
- `DeclarationKeys.Subject(TestFacts test)` in `Xping.Core/Rules`: the one declaration key a facts subject uses (§4.1), `fp:<fingerprint>` or else `fqn:<name>`. `TestSubject.From(TestChange)` and `FindingIds.ForTest` both call it.
- `DeclarationKeys.Of(TestFacts test)` in `Xping.Core/Rules`. With a fingerprint it returns `[fp:<fingerprint>]`. Without one it returns `fqn:<name>` plus `fqn:<concrete>.<method>` for each of the facts' `concreteClasses`, ordinal and without duplicates, because an unfingerprinted inherited test's execution key uses the concrete class's run name. Every value is built with `IdentityKeys`, so escaping matches. A concrete class in another file isn't in the facts (Spec 003 §3.2), so its history isn't found: the rule just gets less evidence.

XP002 on a parameterized test calls `ForDeclaration(DeclarationKeys.Of(test))` and gets one baseline per case, environment and target. Spec 025 §6 combines the cases of one environment and target; environments and targets are never combined.

The fields are Spec 006's lifetime counters and window (Q14, Q16). Derived numbers (rates, Wilson intervals, quantiles) are Spec 025's pure functions over a `TestBaseline` (`BaselineStatistics`), not fields here; so are the shared history evidence kinds `failureHistory`, `recentFailures` and `durationBaseline` (Spec 025 §8). The runner slowdown factor is Spec 024's `RunnerSlowdown` (§9 there), over the assembled run and these baselines.

### 7.5 `PullRequestText` (owners: Spec 008 for title and description, Spec 011 for commit messages)

```csharp
public sealed record PullRequestText(string? Title, string? Description, IReadOnlyList<string> CommitMessages);
```

Untrusted data (Q28): rules match keywords in it and quote it. They never interpret it. `--local` fills only `CommitMessages`. `CommitMessages` is oldest first, at most 250, first parent only, merges left out, each at most 8 192 UTF-16 code units (Spec 011 §8).

### 7.6 `IFingerprintSearch` (owner: Spec 033)

```csharp
public interface IFingerprintSearch
{
    // Test declarations on head, as the language's reader sees them, with this value in any fingerprint
    // marker (Spec 002 §6.2), the searched test included, in path, then span start, then name order.
    // Rules drop disabled ones (Spec 033 §4.3). May run git, hence the token.
    IReadOnlyList<FingerprintUse> Find(string fingerprint, CancellationToken cancellationToken);
}
public sealed record FingerprintUse(string Path, string TestName, Span Span, bool Resolved);  // Resolved: Spec 033 §4.1
```

- This is the one context member whose implementation reads the repository (`git grep` plus a parse, Q12): the head commit in `check` and batch mode (Spec 027 §5.4), the working tree in `--local`. It is read-only, and for a given commit or working tree it is deterministic, so the rule stays a pure function of its context. Tests use an in-memory fake. Spec 033 §4 builds it (`GitFingerprintSearch`) and says what counts as a use.
- It's named `Search`, not `Lookup`, because Spec 002's `IFingerprintLookup` maps run names to fingerprints at import.

## 8. History never lowers a finding (Q7)

The invariant for every rule: compare a context with no baselines against the same context with any baselines. Both result lists are sorted with `FindingOrder` first. What must stay the same:

- the list of finding IDs, in order;
- for each finding: `ruleId`, `subject`, `discriminator`, `locations`, `confidence`, `ceiling`, and the list of evidence items whose `source` is neither `history` nor `verdict`, in order.

What may differ: `message`, `historyConfidence`, and evidence with `source: history` or `verdict`. History can change wording and the verdict ("6 % flaky on main: re-run"). It can't add, remove, move or lower a finding. XP005's verdict changing is safe: XP005 is locked at `info` (Q20).

`RuleHarness` (in `tests/Xping.Core.Tests/Rules`, next to the rule tests: rules live in `Xping.Core`). Its well-formedness list lives in `Xping.Core/Rules/FindingChecks` (Spec 018 §3.5), so the engine checks every rule's output with the same list at run time:

- `AssertHistoryInvariant(rule, inputs)` runs the rule with `Baselines = null` and with each of the adversarial sources below. The sources answer **any** query, so they need no list of keys: `Find` returns a baseline for every key, environment and target asked; `ForDeclaration` returns, for each declaration key `d`, baselines under `d`, `d#c1` and `d#c2`, in every environment key found in `inputs.Results` (the empty string for a session without an environment, §5) plus one unrelated environment, each without a target and with target `net8.0`. `Branch` is `main`.
  - `Empty`: no baseline for any query.
  - `NeverFails`: 100 000 runs, 0 failures, durations 1 ms.
  - `AlwaysFails`: every run a final failure, with a signature equal to the first failure signature in `inputs.Results`, when there is one.
  - `HalfFlaky`: every other run `flaky`.
  - `Extreme`: durations of `double.MaxValue`, counters at `int.MaxValue`, a window longer than `Runs`, `LastFailure` before `FirstSeen`.
  - `Random(seed)`: seeds 1, 2 and 3. Values come from a small generator in the harness (SplitMix64), not `System.Random`, so they don't change between .NET versions.
- `AssertDeterministic(rule, inputs)` evaluates the rule on `inputs` and on three copies whose `TestChanges` and `ChangedFiles` lists are shuffled and whose `Results` is assembled again (`RunAssembler`, Spec 023 §6.1) from its sessions shuffled (seeds 1, 2, 3). After sorting with `FindingOrder`, every result must equal the first, evidence order included.
- `AssertWellFormed(rule, inputs)` evaluates the rule and checks:
  - unique IDs;
  - each `ruleId` equals `rule.Descriptor.Id`;
  - each ID equals the hash of its `ruleId`, anchor and stored `discriminator` (§5);
  - each subject key starts with `fp:` or `fqn:`; a test subject with `origin: facts` has no `@` or `#` part (its key equals its declaration key);
  - at least one evidence item whose `source` is neither `history` nor `verdict`, and at most one `verdict` item (§4.4);
  - every `message` and evidence `text` is non-empty and at most 200 UTF-16 code units;
  - `ceiling` only `info` or `warn`, and none when `rule.Descriptor.LevelLocked`;
  - `confidence: medium` only with `ceiling: info`, and never on a locked rule (§4.5).
- Path and evidence-value rules are checked when the objects are built (§4.2, §4.4), so a rule can't return a bad one.
- All three take `RuleInputs` and build each `RuleContext` from the rule's own descriptor, so a read of an undeclared input throws and fails the test (§6.2). Test-only rules outside the catalog work the same way. For a rule that doesn't declare `baselines`, `AssertHistoryInvariant` still runs and passes trivially.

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
| Gating `medium` findings (XP004, XP001, XP002; Specs 031, 028, 029) | Never. A `medium` finding has ceiling `info`, and no config raises it (Spec 005 §6.7). A policy key can come later, additively, if teams ask. |
| Finding order | Rules return findings in any order; `FindingOrder` (§5.1) sorts them. Rules must not depend on input order (§6.1, checked by §8). |
| File text in `ChangedFile` | Loaded up front by Spec 011, as `SourceFilePair` holds it, for the roles a stage reads (Spec 011 §7.1); other files carry `Omitted`. Spec 011 may make it lazy if the 30 s benchmark (Spec 038) needs it; the rule-facing shape doesn't change. |

## 10. Tests (`Xping.Core.Tests`)

- `TheCatalogHasOneDescriptorPerRuleId` / `RuleIdsAreSequentialFromXP001` / `SlugsAreUniqueKebabCase` / `TitlesAreShortSentenceCase` / `NoRuleDefaultsToOff`
- `OnlyXP005IsLevelLocked` / `TheCatalogMatchesTheBreakdownTable` (§3.3, as data)
- `AFindingIdIgnoresPositions` (same finding, span moved 40 lines) / `AFindingIdDependsOnRuleSubjectAndDiscriminator`
- `AFactsFindingUsesTheDeclarationKey` (fingerprinted → `fp:…`, none → `fqn:…`, never `@` or `#`) / `AResultsFindingUsesTheExecutionKey`
- `ADeletedTestIsTheSubjectOnBaseAtItsOldPath` (a test deleted from a renamed file: location `base`, `OldPath`) / `ARenamedTestSetsPreviousName`
- `ARenamedUnfingerprintedTestGetsANewId` (documents §5)
- `FindingsOrderByRulePathSideLineThenId` / `FindingsWithoutALocationComeLastInTheirRule` (`FindingOrder`, §5.1)
- `ASessionLineBecomesAWholeLineSpanOnHead` / `ASessionWithoutALineGivesNoSpan` / `AnAbsoluteSessionPathGivesNoLocation`
- `ABaseLocationInARenamedFileHasItsHeadPath` (policy path = head path)
- `ALocationPathMustBeRepoRelative` (`/a`, `a\b`, `./a`, `a/../b`, empty: refused)
- `EvidenceDataIsFlat` (nested data is refused at construction) / `EvidenceKeysAreWrittenInOrdinalOrder` / `EvidenceRefusesNaNAndInfinity` / `EvidenceKeysAreCamelCase`
- `ACeilingOnlyLowers` (`PolicyLevels.ApplyCeiling`, every level × `info`, `warn`, none)
- `ASharedKeyGetsADeclarationDiscriminator` (two tests with one fingerprint; two NUnit overloads) / `AnUnsharedKeyHasNoDeclarationPart` / `AModifiedTestIsNotSharedWithItsOldVersion` / `ADeletedAndAnAddedTestWithOneFingerprintAreShared`
- `XP005FindingsDifferByEnvironmentAndTarget` (`FindingIds.ForExecution` with two environment keys, and with two targets, gives two IDs each)
- `AnUndeclaredInputThrows` / `ADeclaredMissingInputIsNull`
- `ATestVersionRefusesAMissingSide` (base of an added file, head of a deleted one)
- `DeclarationKeyDropsClassAndCase` (in `Xping.Session.Tests`; escaped `\@` and `\#` kept; `fqn:` keys cut only at `#`)
- `DeclarationKeysOfAnUnfingerprintedInheritedTestIncludeEachConcreteClass` / `DeclarationKeysOfAFingerprintedTestAreJustTheFingerprint`
- `NamesAreCutInTheMiddle` / `SentencesAreCutAt200CodeUnits` / `ACutNeverSplitsASurrogatePair` / `ACutNeverSplitsACodeSpan`
- `ANameWithABacktickGetsALongerFence` (`Box`, a backtick, `1.Holds` gets a two-backtick fence and no padding; a name starting with a backtick gets padding) / `AQuoteCollapsesWhitespaceAndControlCharacters`
- Harness self-tests, using test-only rules outside the catalog:
  - `EchoRule` (one finding per changed test, i.e. not `unchanged`; adds a `history` item and `historyConfidence` when baselines are there) passes all three checks.
  - `HistoryLoweringRule` (drops a finding when a baseline says it never fails) fails `AssertHistoryInvariant` with a message naming the finding.
  - `HistoryVerdictRule` (changes only a `verdict` item and its message with history) passes `AssertHistoryInvariant`.
  - `OrderDependentRule` (keeps only the first `TestChange` it sees) fails `AssertDeterministic`.
  - `UndeclaredInputRule` fails every assertion with `UndeclaredRuleInputException`.
  - `DuplicateIdRule` fails `AssertWellFormed`.
  - `LongMessageRule` fails `AssertWellFormed` on its `message`.
  - `HistoryOnlyEvidenceRule` (a finding whose only evidence is `history`) and `UngatedMediumRule` (`medium` without a ceiling) fail `AssertWellFormed`.
  - `CaseKeyFactsRule` (a facts subject with a `#` key) fails `AssertWellFormed`; `EchoResultsRule` (one finding per failing execution, `#` keys) passes.
- `ARuleRunsFromFactsFixturesAlone`: `EchoRule` over a `TestChange` list built from `samples/facts/problem2-hollowed` (Spec 003), paired by name as a stand-in for Spec 017. Both tests count as changed: one lost assertions, the other gained a skip.

## 11. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Findings` | New: `Finding`, `FindingId`, `FindingSubject`, `TestSubject`, `FileSubject`, `FindingLocation`, `LocationSide`, `Evidence`, `EvidenceSource`, `EvidenceValue`, `DetectionConfidence`, `HistoryConfidence`, `FindingIds`, `FindingOrder`, `FindingText`. |
| `Xping.Core/Rules` | `RuleIds` gains XP006–XP010. New: `PolicyLevel`, `PolicyLevels` (`ApplyCeiling`), `RuleCategory`, `RuleDescriptor`, `RuleCatalog`, `RuleInput`, `RuleInputRequirement`, `IRule`, `RuleInputs`, `RuleContext`, `UndeclaredRuleInputException`, `DeclarationKeys`. The `TODO(spec)` remark on `RuleIds` narrows to what is still missing: the rule classes (Specs 028–033, 085, 086), the engine (018) and policy (019). |
| `Xping.Session/Identity` | `IdentityKeys.DeclarationKey` (§7.4), with tests in `Xping.Session.Tests`. `MethodKey` stays as Spec 002 defines it. |
| `Xping.Core/Rules/Inputs` | New: `TestChange`, `TestChangeKind`, `TestVersion`, `TestRun`, `ChangedFile`, `FileRole`, `IBaselineSource`, `TestBaseline`, `BaselineSample`, `RunOutcome`, `PullRequestText`, `IFingerprintSearch`, `FingerprintUse`. |
| `tests/Xping.Core.Tests/Rules` | `RuleHarness`, the adversarial baseline sources and the test-only rules (§8, §10). `TestSubject`'s constructor is `internal` (not private) only so `CaseKeyFactsRule` can build a malformed subject. |
| `Xping.Core/Triage` | Untouched. Its internal `Finding`, `FindingSubject` and `FindingOrder` are different types in another namespace; no file imports both. Spec 060 deletes them. |

No new diagnostic codes, no exit codes, no `schema/` change.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Running rules, sorting, isolation, timing, skip diagnostics (Spec 018).
- Levels after policy, suppressions, exit codes (Spec 019).
- JSON form of findings (Spec 007).
- The producers of every §7 input (Specs 011, 017, 023, 006/025/026, 008, 033).
- The rules themselves (028–033, 085, 086).

## 12. Risks

- **Placeholder inputs drift.** §7 shapes are guesses at specs not yet written. The owning spec edits them in its own PR, updating this file; rule specs built earlier pick up the change at compile time.
- **One finding per test may hide detail** a reviewer wants inline (three removed assertions, three lines). Evidence items carry each span, and Spec 035 can show them. Split only if the dataset study (Spec 065) shows a need.
- **Renaming an unfingerprinted test changes its finding IDs.** Accepted (§5). XP008 nudges teams to add fingerprints.
- **No `deleted` or `added` change while a test file of the same language wasn't analyzed** (§7.1). On a PR over the file cap, or with a same-language file that doesn't parse, a real deletion goes unreported. An author could add such a file on purpose; it shows as XPD008 in the result, and a file that doesn't parse usually doesn't build. Accepted for precision.

## 13. Implementation phases

Built on `feat/spec-004-findings-and-rule-contract` off `main`, one branch per phase (`phase/spec-004-findings-and-rule-contract/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow). Specs 002 and 003 are in `main`.

Spec 005 needs only phase 1 (`PolicyLevel`, `RuleCategory`, `RuleCatalog`), so phase 1 stays small.

| Phase | Branch suffix | Covers | Tests from §10 | Depends on |
|---|---|---|---|---|
| 1. Findings and catalog | `1-findings` | §2–§5: levels, categories, descriptors (with `RuleInput` and `RuleInputRequirement` from §6.2, which they list), `TestSubject.From(TestExecution)`, `RuleCatalog`, `RuleIds` XP006–XP010, the finding model with its construction checks, `FindingLocation.FromSession`, `FindingIds.ForFile` and `ForExecution` and the ID hash, `FindingOrder`, `FindingText`, `PolicyLevels.ApplyCeiling`. | Catalog, ID, order, location, span, evidence, text and ceiling tests; `AResultsFindingUsesTheExecutionKey`; `XP005FindingsDifferByEnvironmentAndTarget`. | — |
| 2. Rule contract and harness | `2-contract` | §6–§8: `IRule`, `RuleInputs`, `RuleContext`, the `Inputs` records, `TestSubject.From(TestChange)`, `FindingIds.ForTest`, `DeclarationKeys`, `IdentityKeys.DeclarationKey`, `RuleHarness` with the adversarial sources. | Declaration-key, subject and shared-key tests, `ATestVersionRefusesAMissingSide`, undeclared-input tests, harness self-tests, `ARuleRunsFromFactsFixturesAlone`. | 1 |
