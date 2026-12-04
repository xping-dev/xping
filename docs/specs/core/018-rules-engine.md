---
spec: "018"
status: in-progress
depends_on: ["004", "011", "016", "017"]
---

# Spec 018: Rules Engine

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-018-rules-engine) (Q7, Q17, Q24, Q26). This file says exactly what to build.
> Contract: `RuleEngine` in `Xping.Core/Rules`, the rule list in `Xping.Cli`, and the class-under-test flag on Spec 004's `TestChange` (§5). Projects: `Xping.Core`, `Xping.Analyzers.CSharp`, `Xping.Cli`. Internal: no public schema. Three diagnostic codes.

## 1. Summary

Spec 004 says what a rule is. This spec runs them. Given a list of rules and the inputs of one run, the engine:

- runs each rule that policy hasn't turned off (§3.2);
- skips a rule whose required input is missing, with a diagnostic (§3.3);
- turns a rule's exception or broken output into a diagnostic, never a crash (§3.4, §3.5);
- returns all findings in one fixed order, and how long each rule took (§3.6, §3.7).

It also computes the **class-under-test flag** (Q17) once per test change, before the rules run (§5): did the class the test exercises change in the same diff? XP001–XP004 use it for message context, XP009 for its two messages. It never changes a level.

Rules of thumb: **one broken rule costs its own findings, nothing else**, and **the same inputs give the same findings in the same order**, whatever the machine.

## 2. Conventions

As Spec 004 §2. Also:

| Term | Meaning |
|---|---|
| Rule list | The `IReadOnlyList<IRule>` the caller passes. Built in one place, `Xping.Cli` (§4). |
| Off | A rule policy resolves to `off` for every finding it could make (§3.2). |
| Engine run | One call of `RuleEngine.Run`: one `check`. |

## 3. Engine

### 3.1 API (`Xping.Core/Rules`)

```csharp
public static class RuleEngine
{
    public static RuleEngineResult Run(
        IReadOnlyList<IRule> rules,
        RuleInputs inputs,
        IReadOnlySet<string> offRuleIds,      // §3.2; empty when policy turns nothing off
        TimeProvider time,                    // §3.7; TimeProvider.System in production
        CancellationToken cancellationToken);
}

public sealed record RuleEngineResult(
    IReadOnlyList<Finding> Findings,          // sorted with FindingOrder (§3.6)
    IReadOnlyList<Diagnostic> Diagnostics,    // XPD029, XPD030, in the order of §3.6
    IReadOnlyList<RuleRun> Runs);             // one per rule, in list order

public sealed record RuleRun(string RuleId, RuleRunState State, TimeSpan Elapsed, int Findings, Exception? Error);
// Error: the exception of a Failed rule that threw, for the verbose log (§3.4); null otherwise.
public enum RuleRunState { Ran, Off, Skipped, Failed }
```

- Pure apart from the clock: no IO, no environment. `time` only measures (§3.7); nothing it returns reaches a finding.
- Two rules with the same `Descriptor.Id` in `rules` is a bug in the caller: `ArgumentException`, before any rule runs. The engine doesn't check the list against `RuleCatalog`: test-only rules outside the catalog run the same way. The `Xping.Cli` list test does (§4).
- `Findings` is the run's findings before policy. Spec 019 resolves levels and suppressions.

### 3.2 Off rules

`offRuleIds` names rules policy turns off for every finding they could make: `off` in the resolved base policy, in every path override, and in the agent overlay whether or not it applies. So the set doesn't depend on authorship (Spec 050), which may not be known yet when the engine runs: a rule off for humans but raised for agents always runs. On a pull request a rule is off only when it is off on **both** sides of Spec 005 §10 (base and head `.xping.yml`), each checked as above: policy is the stricter of both sides, so a PR can't stop a rule from running by turning it off in its own head file. Spec 019 computes the set; until it ships, the caller passes an empty set.

- An off rule doesn't run, gets no diagnostic (the team asked for it) and gets `RuleRunState.Off`.
- A rule that is off for some paths only still runs. Spec 019 drops its findings on those paths.
- A `levelLocked` rule (XP005) is never off (Spec 004 §3.2). The engine runs it even if the set names it.

### 3.3 Input check

Before a rule runs, the engine reads each `RuleInputRequirement` of its descriptor against `inputs` (Spec 004 §6.2):

- A **required** input that is `null` → the rule doesn't run: `RuleRunState.Skipped`.
- An **optional** input that is `null` → the rule runs and sees `null` (Spec 004 §7). A rule with history as an optional input runs diff-only.
- An empty list is present, not missing: no changed tests is still an answer.

Skips are reported as one **XPD029** (info) per missing input, naming the rules it skipped, in ID order: "No test results: skipped XP005." Inputs go in `RuleInput` order. An off rule (§3.2) is never in one.

### 3.4 Isolation

Each rule runs in `try`/`catch` with its own `RuleContext` (Spec 004 §7).

- Any exception → `RuleRunState.Failed`, the rule's findings are dropped, and one **XPD030** (warning) names the rule and the exception's type only: "XP001 failed (InvalidOperationException); its findings are left out." Not its message: a message can quote untrusted input (PR text, source) of any length or carry a secret, and XPD030 reaches the PR comment. The exception itself goes in `RuleRun.Error`, and the CLI writes its message and stack trace to the verbose log (§3.7), which Spec 007's scrubbing doesn't cover but CI secret masking does, as for any log line today.
- **History can't make a rule fail its way out of a finding (Q7).** When a rule that declares `Baselines` as **optional** fails (exception or §3.5) while `inputs.Baselines` is not null, the engine runs it once more with `Baselines = null` and keeps that run's findings, if it succeeds. The XPD030 then says "XP002 failed with history (OverflowException); its findings are shown without history evidence." A poisoned baseline can then remove history evidence, never a finding.
  - Retry succeeds: `State` is `Ran`, `Elapsed` covers both runs, `Error` is the first run's exception (null for malformed output), one XPD030 with the "with history" wording.
  - Retry fails too: `State` is `Failed`, findings dropped, `Error` is the retry's exception (else the first run's), one XPD030 worded as a plain failure, naming the retry's cause.
  - A rule with a required `Baselines` input is never retried: it would see `null`, which §3.3 promises it won't.
- `UndeclaredRuleInputException` is a rule bug like any other (Spec 004 §6.2).
- `OperationCanceledException` when `cancellationToken` is cancelled propagates: the run stops (Spec 004 §6.1). One thrown while the token is not cancelled is a rule failure.
- The next rule runs either way. XPD030 is a warning, so the exit code is unchanged: Spec 007 §6 takes the outcome from findings, and only an input error or an internal error makes it `error`.
- A failing input implementation (`IFingerprintSearch` reads the repository: the head commit, or the working tree in `--local`, Spec 033 §4) surfaces inside the rule that called it, and is that rule's failure.

### 3.5 Output check

A rule that returns broken findings is treated like one that throws: `Failed`, findings dropped, one XPD030 naming the first problem ("XP004 returned malformed findings: xf_… is medium confidence without ceiling info; its findings are left out."). After a §3.4 retry that succeeds: "XP004 returned malformed findings with history: xf_… is medium confidence without ceiling info; its findings are shown without history evidence." A `null` list or element is "the list is null" or "the list holds a null finding".

- Order, so the first problem doesn't depend on input order: a `null` list or `null` element is checked first; then the findings are sorted with `FindingOrder` and checked in that order.
- A problem string holds the finding ID and a fixed problem name only. It never quotes a message, evidence, subject key or rule ID from the finding: those can carry untrusted text of any length, and XPD030 reaches the PR comment. The harness prints the same strings.

The checks are Spec 004 §8's `AssertWellFormed` list, moved from the test harness into `Xping.Core/Rules/FindingChecks.Problems(RuleDescriptor, IReadOnlyList<Finding>)`. The harness keeps its assertion and calls the same method, so tests and production check one list. A `null` list or a `null` element is a problem too.

Why drop the whole output and not just the bad finding: a rule that breaks its contract may also be wrong about the findings that look fine. Some checks protect policy, not just shape: a `medium` finding without ceiling `info` could block, which Q10 forbids.

### 3.6 Order

- Rules run **sequentially**, in list order (§9).
- `Findings` is sorted with `FindingOrder.Compare` (Spec 004 §5.1). The order is total, so the same inputs give the same list, byte for byte once serialized, whatever the list order or the input order (rules don't depend on input order, Spec 004 §6.1).
- `Diagnostics`: every XPD029 first (§3.3 order), then each XPD030 in list order. Spec 007's builder sorts all diagnostics of the run anyway.
- `Runs`: list order.

### 3.7 Timing

`Elapsed` is measured with `time.GetTimestamp()` around the input check and the rule (zero for `Off`). It is never compared with a limit:

- **No per-rule timeout.** A timeout would make findings depend on machine speed, which breaks §3.6. Going over budget never fails the check (Q24); Spec 038 prints the stage timings instead.
- The whole engine run is Spec 038's `rules` stage (2 s target). Spec 038's benchmark fails past 1.5× that.
- The CLI writes `Runs` to the verbose log, one line per rule: `XP001 ran 14 ms, 2 findings`, plus the stack trace of `Error` for a failed rule. They are not in the check result: Spec 007's `timing.stages[]` has the stage only. A per-rule array can be added later as a minor (Q22) if someone needs it.

## 4. Rule list (`Xping.Cli/Rules/CheckRules.cs`)

```csharp
internal static class CheckRules
{
    // The only place rules are listed (Q26). A paid build has its own composition root with its own list.
    public static IReadOnlyList<IRule> All { get; } = [ /* XP001…XP010 as Specs 028–033, 085, 086 land */ ];
}
```

- A static list. No reflection scan, no assembly loading, no `IRule` discovery.
- Empty until the first rule spec ships. Each rule spec adds one line.
- Rules are stateless singletons: `Evaluate` keeps nothing between calls.
- Test (`Xping.Cli.Tests`): `TheRuleListMatchesTheCatalog`: IDs unique and in ID order, and each rule's `Descriptor` is the `RuleCatalog.All` entry for its ID (same reference). Once all ten rules are in, Spec 038 adds that every catalog entry is listed.
- Spec 027's `CheckEvaluation` passes `CheckRules.All` to the engine, for `check` (Spec 038) and batch mode (`analyze`) alike. Nothing else references it; the commands call `CheckEvaluation`.

## 5. Class-under-test flag (Q17)

"Test and production changed together" means: the class the test exercises is declared in a production file this diff changes. Q17 drops the "same file set" variant (Spec 017 §16).

### 5.1 Shape (Spec 004 §7.1, reshaped)

`TestChange.ClassUnderTestChanged` (`bool?`) becomes:

```csharp
public ClassUnderTestChange? ClassUnderTest { get; init; }   // absent when neither version has a guess

public sealed record ClassUnderTestChange
{
    public ClassUnderTestChange(string type, bool? changed, IReadOnlyList<string> paths);  // checks the shape
    public string Type { get; }                  // the guessed type, as in the facts (Spec 003 §3.5)
    public bool? Changed { get; }                // true | false | null (unknown, §5.4)
    public IReadOnlyList<string> Paths { get; }  // when Changed is true: the changed production files declaring it; else empty
}
```

- A bare `bool` couldn't say *which* class. XP009's messages name it ("no change to `FeeCalculator`"), and so do XP001–XP004's ("`FeeCalculator` also changed").
- `Paths` are `ChangedFile.File.Path` values (head path, base path for a deleted file), ordinal, distinct.
- The constructor checks the shape: `Type` not empty; `Paths` not empty exactly when `Changed` is true; ordinal and distinct. Get-only properties, as `TestChange`, so `with` can't skip the check. Equality compares `Paths` by value.
- Spec 017's matcher leaves it absent. `init`, so §5.3 sets it with `with` and the matcher's constructor stays as Spec 017 §9 has it, minus the old parameter.

### 5.2 Declared types

A changed production file says which types it declares. Spec 011 §7.1 already loads the text of `Production` files in an analyzed language for this; `IStaticAnalyzer` never sees them (Spec 003 §4), so a second, smaller interface reads them:

```csharp
// Xping.Core/Facts
public interface IDeclaredTypeReader
{
    IReadOnlyList<string> Languages { get; }
    // Simple names of the types the text declares, nested ones included; ordinal, distinct.
    // Pure. An exception is a bug.
    IReadOnlyList<string> Read(string text, CancellationToken cancellationToken);
}

// Xping.Core/Rules
public sealed record ProductionTypes(string Path, string Language, IReadOnlyList<string> Types, bool Complete);

public static class DeclaredTypes
{
    public static (IReadOnlyList<ProductionTypes> Files, IReadOnlyList<Diagnostic> Diagnostics) Read(
        IReadOnlyList<ChangedFile> files, IReadOnlyList<IDeclaredTypeReader> readers, CancellationToken cancellationToken);
}
```

`DeclaredTypes.Read` takes every `ChangedFile` with `Role: Production`, in path order:

- It reads each side that has text and unions the names. A deleted file still declares what it declared: deleting `FeeCalculator.cs` changed `FeeCalculator`.
- A renamed or copied file whose two sides have the same text is left out: a pure move is no edit. Spec 011 already drops mode-only changes.
- `Complete` is false when a side that exists has no text (`FileCap`, `TooLarge`, `Binary`, Spec 011 §7.2) or the reader threw on it.
- A reader exception: that side counts as unread, one **XPD031** (warning) names the file, and the next file goes on. `OperationCanceledException` for the token propagates.
- `Other` files are left out. With `analysis.production` set, the team said they aren't production (Spec 011 §6.3), and they have no text. A class in one reads as not changed (§10).
- A file in a language no reader reads is listed with no types and `Complete: false`. It only touches tests of its own language (§5.3 step 3), so a TypeScript file changes nothing for C# tests, and a language with an analyzer but no reader yet gets `null`, never a false `false`.

It runs in the analysis stage (Spec 038), as Spec 009 measured ("production files' declared types").

**C# reader** (`Xping.Analyzers.CSharp/CSharpDeclaredTypeReader`): parses with Spec 012 §3's `CSharpParser`, both trees of the two-pass union, and lists the identifier of every `class`, `struct`, `record`, `record struct` and `interface` declaration, nested ones included. Enums and delegates are left out: they aren't a class under test. Names without type parameters (`Repository<T>` → `Repository`). Unlike test facts (Spec 012 §3.1), a tree with syntax errors is still read: only names matter, not where they sit, and nothing gates on the flag.

### 5.3 Matching

`ClassUnderTestFlags.Apply(IReadOnlyList<TestChange> changes, IReadOnlyList<ProductionTypes> production)` returns the list with `ClassUnderTest` set on each change, same order. Pure. For each change:

1. **Guesses**: the subject version's `ClassUnderTest` (Spec 004 §4.1: `New`, or `Old` for a deleted test), then the other version's when its name (step 2) differs. Any confidence counts: the flag is context, and a `low` guess is often just the test class name, which is what a reviewer reads too. No guess on either side → `ClassUnderTest` absent.
2. **Name** of a guess: its `Type` with every `<…>` group removed (nesting counted, so `Cache<Dictionary<K, V>>.Entry` → `Cache.Entry`), then trailing `?`, `*` and array ranks (`[]`, `[,]`), stripped repeatedly in any order (`FeeCalculator?[]` → `FeeCalculator`), then the part after the last `.` or `::` (`global::Billing.FeeCalculator` → `FeeCalculator`, `Cache<TKey>.Entry` → `Entry`, `FeeCalculator?` → `FeeCalculator`). A name left empty (`<T>`) matches nothing: through the interface prefix it would match a type named `I`. A guess whose `Type` is empty is no guess.
3. **Match**: a production file of the test's language (`TestVersion.File.Language`) whose `Types` holds a type `t` with `TypeNames.Matches(name, t)`. So a changed `IFeeCalculator` counts for `FeeCalculator` (Q10's interface prefix). Namespaces are ignored (Spec 003 §12).
4. **Result**:
   - Some guess matches → `Changed: true`, `Type` the first guess that matches, `Paths` every file that matches that guess.
   - None matches, and some listed file of the test's language is not `Complete` → `Changed: null`, `Type` the first guess. The class may be in the file that wasn't read (Spec 011 §7.3: capped production files are unknown).
   - Otherwise → `Changed: false`, `Type` the first guess.

Every change gets it, `unchanged` included, so XP009 and the fingerprint rules read one field. The cost is one set lookup per guess.

### 5.4 Unknown is not false

A rule reads `Changed: null` as "can't say", never as "only the test changed". XP009's "only the test changed: was the old value wrong?" needs `false`; with `null` it uses a neutral message (Spec 085). No rule's level depends on the flag (Q17; Spec 004 §4.5).

### 5.5 Where it runs

Spec 038 calls, in its analysis stage: Spec 017's matcher → `DeclaredTypes.Read` → `ClassUnderTestFlags.Apply`, and puts the result in `RuleInputs.TestChanges`. Rule tests build `TestChange`s with `ClassUnderTest` set by hand.

## 6. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD029 | `RuleSkipped` | info | A required input of one or more rules is missing (§3.3). One per input; names the input and the rules. |
| XPD030 | `RuleFailed` | warning | A rule threw or returned malformed findings (§3.4, §3.5). Names the rule and the exception or the first problem. Its findings are left out. |
| XPD031 | `DeclaredTypesFailed` | warning | The declared-type reader threw on a production file (§5.2). Names the file. The class-under-test flag of tests in its language may be unknown. |

Added to `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md`. XPD028 is Spec 017's; these are the next free codes.

## 7. Tests

`Xping.Core.Tests/Rules/Engine` (test-only rules from Spec 004 §10 and a few new ones: `ThrowingRule`, `CancellingRule`, `CountingRule`):

- `AThrowingRuleBecomesADiagnostic` (XPD030, state `Failed`, `Error` set, other rules' findings kept) / `ARuleFailureIsOnlyAWarning` (XPD030's severity is `warning`, so Spec 007 §6 can't turn it into `error`) / `XPD030NamesTheExceptionTypeNotItsMessage`
- `ARuleThatFailsOnlyWithHistoryKeepsItsDiffFindings` (a rule that throws on the `Extreme` source, and one that returns malformed findings on it: findings equal the no-history run's, XPD030 says "with history") / `ARuleThatFailsWithoutHistoryIsNotRetried` / `ARuleThatFailsBothTimesIsFailedOnce` (one XPD030, retry's cause) / `ARequiredBaselinesRuleIsNotRetried` / `ProblemsNeverQuoteFindingText` (a crafted 10 000-character subject key: the problem names only the ID) / `TheFirstProblemDoesNotDependOnOrder`
- `OffMeansOffOnBothSides` (head turns XP001 off, base doesn't: in Spec 019's tests, XP001 not in the set)
- `AMalformedOutputIsARuleFailure` (`DuplicateIdRule`, `UngatedMediumRule`, a `null` list) / `AnUndeclaredInputReadIsARuleFailure`
- `CancellationPropagates` / `AnOperationCanceledWithoutCancellationIsARuleFailure`
- `AMissingRequiredInputSkipsTheRule` (XPD029, state `Skipped`, the rule never called) / `OneSkipDiagnosticPerMissingInput` (two rules, one input) / `AnEmptyListIsNotMissing`
- `AMissingOptionalInputRunsTheRuleWithNull` (a rule with optional baselines runs diff-only)
- `AnOffRuleDoesNotRunAndIsNotReported` / `ALockedRuleRunsEvenWhenListedOff`
- `FindingsAreInFindingOrder` / `TheSameInputsGiveTheSameFindingsWhateverTheRuleOrder` (list reversed, inputs shuffled; the finding lists are equal element by element, `Finding` equality, evidence order included)
- `RunsAreInListOrderWithTheirState` / `ElapsedComesFromTheTimeProvider` (`FakeTimeProvider`)
- `TwoRulesWithOneIdAreRefused`
- `TheEngineIsHistoryInvariant` (`EchoRule` and `HistoryVerdictRule` through the engine with each adversarial source of Spec 004 §8: same IDs, levels and non-history evidence)
- `FindingChecksMatchTheHarness` (each harness self-test rule of Spec 004 §10 fails or passes `FindingChecks.Problems` as it does `AssertWellFormed`)

`Xping.Core.Tests/Rules/ClassUnderTest`:

- `AChangedProductionFileDeclaringTheGuessSetsChanged` (Q17 `FeeCalculator` fixture) / `NoMatchingFileIsFalse` / `AnIncompleteFileOfTheLanguageMakesItUnknown` / `AnIncompleteFileOfAnotherLanguageDoesNot`
- `TheInterfacePrefixMatches` / `ASubstringDoesNotMatch` (`FeeCalculatorRepository`) / `QualifiedAndGenericGuessesMatchBySimpleName`
- `ADeletedProductionFileCounts` / `ADeletedTestUsesItsOldGuess` / `TheOtherVersionsGuessIsTried` (old version guesses `FeeCalculator`, the new one, moved to `PricingTests`, guesses `PricingService`; only `FeeCalculator.cs` changed: `true`, `Type` `FeeCalculator`)
- `OtherFilesAreNotRead` (`analysis.production` set, a changed `tools/Gen.cs`: `false`, not `null`) / `NestedTypesInGenericOuterTypesMatchByTheirOwnName` (`Cache<TKey>.Entry` ↔ `Entry`) / `ANullableOrArrayGuessMatches` (`FeeCalculator?`, `FeeCalculator[]`, `FeeCalculator?[]`) / `APureRenameIsNotAChange`
- `PathsAreTheChosenGuessesFiles` (both guesses match different changed files: `Paths` holds only the first guess's) / `AClassUnderTestChangeChecksItsShape`
- `NoGuessLeavesItAbsent` / `UnchangedTestsGetItToo` / `TheListOrderIsKept`
- `AReaderExceptionIsXPD031AndTheFileIsIncomplete`

`Xping.Analyzers.CSharp.Tests/DeclaredTypes`:

- `ClassesStructsRecordsAndInterfacesAreListed` / `EnumsAndDelegatesAreNot` / `NestedTypesAreListed` / `TypeParametersAreDropped`
- `TypesUnderIfAreReadFromBothTrees` (Spec 012 §3.2) / `AFileWithSyntaxErrorsStillListsItsTypes`

`Xping.Cli.Tests`: `TheRuleListMatchesTheCatalog` (§4).

Diagnostics sync: the existing `DiagnosticCodesMatchTheReferencePage` covers XPD029–XPD031.

## 8. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules` | New: `RuleEngine`, `RuleEngineResult`, `RuleRun`, `RuleRunState`, `FindingChecks` (moved from the harness), `ProductionTypes`, `DeclaredTypes`, `ClassUnderTestFlags`. |
| `Xping.Core/Rules/Inputs/TestChange.cs` | `ClassUnderTest` (`init`) and the `ClassUnderTestChange` record (§5.1). `ClassUnderTestChanged` and its constructor parameter go (here, or in Spec 017 phase 1 if it lands first). |
| `Xping.Core/Facts` | New: `IDeclaredTypeReader`. `TypeNames` if Spec 016 hasn't built it yet (as Spec 016 §9.5 defines it). |
| `Xping.Core/Diagnostics`, `docs/reference/diagnostics.md` | XPD029, XPD030, XPD031. |
| `Xping.Analyzers.CSharp` | New: `CSharpDeclaredTypeReader` (§5.2). |
| `Xping.Cli/Rules/CheckRules.cs` | New (§4). The verbose log line for `Runs` (§3.7) is Spec 038's, which owns the `check` pipeline. |
| `tests/Xping.Core.Tests/Rules/RuleHarness.cs` | `AssertWellFormed` calls `FindingChecks.Problems`. |
| `Xping.Core/Rules/RuleIds.cs` | The `TODO(spec)` remark drops the engine. |

`Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`) in `Xping.Core.Tests` only, if not already referenced; test projects ship nothing.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Policy, suppressions, exit codes, computing `offRuleIds` (Spec 019).
- The rules (Specs 028–033, 085, 086) and their messages using the flag.
- Wiring into `check`, the stage timings and the verbose log line (Spec 038).
- Declared-type readers for other languages (Specs 072–074 add one each; until then their flags are `null`, §5.2).

## 9. Decisions

| Question | Decision |
|---|---|
| Sequential vs parallel (breakdown) | Sequential, in list order. Rules are small (2 s stage target for all of them), so parallel buys little. Sequential keeps `Runs`, diagnostics and the verbose log in one order, and inputs such as `IFingerprintSearch` don't have to be thread-safe. Findings would be sorted either way; revisit only if Spec 038's benchmark shows the rules stage over target. |
| Per-rule timeout | None (§3.7). Determinism first; going over budget prints timings, never fails (Q24). |
| Broken output | Same as an exception: the whole rule's output is dropped with XPD030 (§3.5). The checks are one list, shared with the test harness. |
| A rule that fails only with history | Re-run once without baselines (§3.4). Otherwise poisoned history could drop a block finding by crashing the rule, against Q7. |
| What XPD030 shows | The exception type, not its message (§3.4): the message may quote untrusted input and reaches the PR comment. |
| "Enabled rules" | The caller passes the set of rules that are off everywhere, agent overlay included whether or not it applies (§3.2). The engine doesn't read config or authorship. A rule off on some paths still runs. |
| Skip diagnostics | One XPD029 per missing input, not per rule, so a run without results gives one line, not one per results rule. |
| Per-rule timing in output | Verbose log only (§3.7). The check result keeps stage timings (Spec 007 §3.4). |
| Class-under-test flag shape | A record with the type and the files, not a `bool?` (§5.1): XP009's messages need the name. |
| What "changed" means | A changed production file of the test's language declares a type that matches the guess (§5.3). Any edit counts, whitespace included: it is context only. |
| Which guess | Both versions' guesses, subject first, any confidence (§5.3 step 1). |
| Unknown | `null` when no match and a production file of the language wasn't fully read (§5.4). Never read as `false`. |
| Who reads declared types | A new `IDeclaredTypeReader` per language, not `IStaticAnalyzer` (Spec 003 §4 keeps that to test files). |

## 10. Risks

- **A crafted input that crashes a rule hides its findings.** A PR author who finds an input that makes XP001 throw gets XPD030 instead of a block. The exit code doesn't change by design (breakdown acceptance criterion). Mitigation: Spec 035 shows XPD030 in the PR comment, rule specs fuzz their rules over the facts fixtures, and analyzers already isolate per file the same way (XPD008). Revisit if a fail-closed option is asked for.
- **Simple-name matching** joins same-named types in different namespaces or projects: `Order` in `Shop` and in `Billing`. The flag then says "changed" wrongly; only wording changes. Accepted, as in Spec 003 §12.
- **A stack overflow in a rule ends the process**, as anywhere in .NET; `catch` can't contain it. Rules must not recurse over input depth without a bound; the rule specs' fuzz fixtures include deep nesting. An `OutOfMemoryException` from one large allocation is caught like any other exception (XPD030). The catch-all needs a CA1031 suppression, with the reason: isolation is the point (§3.4).
- **A guess that is wrong** (a helper class named like the test class) gives wrong context. Same: wording only.
- **Languages without a reader**: a changed production file in that language makes its tests' flags `null` (§5.2). When none changed, `false` is right.
- **Classes declared elsewhere read as not changed**: in an `Other` file (outside `analysis.production`), in another .NET language (a C# test over an F# library), or in a `#if` region Spec 012 §3.2's two-pass union loses. Only XP009's wording is affected ("no change to `FeeCalculator`"); levels never are. Counting them as unknown would make the flag `null` in most PRs of teams that use `analysis.production` or mix languages.

## 11. Conflicts found while writing this spec

- **`bool? ClassUnderTestChanged`** (Spec 004 §7.1, Spec 017 §9) can't name the class XP009's messages need. Reshaped (§5.1); Specs 004 and 017 updated.
- **Breakdown dependencies** listed 004 only. The flag needs Spec 011 (production files and their text), Spec 016 (the guess, `TypeNames`) and Spec 017 (`TestChange`). Updated.
- **Spec 004 §8's well-formedness checks** lived only in the test harness. The engine needs them at run time (§3.5); moved to `Xping.Core`, harness unchanged in behaviour.
- **Off rules**: the breakdown says "run all enabled rules" but no spec said who decides "enabled". Spec 019 computes the set (§3.2); its breakdown scope updated.

## 12. Implementation phases

Built on `feat/spec-018-rules-engine` off `main`, one branch per phase (`phase/spec-018-rules-engine/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §7 | Depends on |
|---|---|---|---|---|
| 1. Engine | `1-engine` | §3, §4, §6 (XPD029, XPD030): `RuleEngine`, `FindingChecks` moved, `CheckRules`. | `Rules/Engine`, `TheRuleListMatchesTheCatalog`, diagnostics sync. | — (Spec 004 [built]) |
| 2. Flag | `2-flag` | §5.1, §5.3–§5.5, §5.2's Core part, XPD031: `TestChange` reshaped, `IDeclaredTypeReader`, `DeclaredTypes`, `ClassUnderTestFlags`; `TypeNames` if missing. | `Rules/ClassUnderTest`. | 1 (Spec 017 phase 1 or not [whichever lands second rebases `TestChange`]) |
| 3. C# reader | `3-csharp-reader` | §5.2's `CSharpDeclaredTypeReader`. | `DeclaredTypes` in `Xping.Analyzers.CSharp.Tests`. | 2 (Spec 012 phase 1 [`CSharpParser`]) |

Phase 1 is what the rule specs need to run end to end. Phases 2 and 3 can wait until the first rule that reads the flag (XP009, Spec 085).
