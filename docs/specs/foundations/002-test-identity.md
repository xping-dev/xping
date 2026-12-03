---
spec: "002"
status: done
depends_on: ["001"]
---

# Spec 002: Test Identity & Name Builder

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-002-test-identity--name-builder) (Q2, Q13). This file says exactly what to build.
> Contract: the `identity` object of [`schema/session.schema.json`](../../../schema/session.schema.json) (Spec 001 §3.5). Project: `Xping.Session` (`Identity/`), plus three diagnostic codes in `Xping.Core` and one `ImportContext` property in `Xping.Evidence`.

## 1. Summary

One test gets one key, whoever reports it: Roslyn, TRX, a JUnit logger or the SDK. History is grouped by that key, so a wrong key corrupts baselines silently. This spec fixes:

- what each `identity` field holds (§2);
- the key format (§3);
- one canonical fully qualified name (FQN) for every producer (§4);
- the case ID of a parameterized test, and when a display name is too unsafe to use (§5);
- fingerprint values, markers (attributes and the `// xping:fp` comment) and how producers without source get them (§6);
- the run-level pass that demotes unsafe cases to one method key (§7);
- how history keyed by FQN carries over when a test gets a fingerprint (§8).

Rules of thumb behind every choice below: **a coarse key loses precision but never mixes two tests; a wrong fine key mixes them silently.** When in doubt, go coarse. And the key is **stored, never recomputed** (Spec 001 §1): changing a rule here changes future keys only.

## 2. Identity fields

Spec 001 §3.5 lists the fields; this is what each one holds.

| Field | Holds |
|---|---|
| `fullyQualifiedName` | The canonical FQN (§4) of the method **where it is declared**: `Namespace.Class.Method`, no arguments. For an inherited test that is the base class. A producer that can't tell where the method is declared writes the class it ran on. |
| `concreteClass` | The canonical name of the class the test ran on, set only when it differs from the declaring class (inherited tests). Producers that can't tell leave it absent. |
| `fingerprint` | The `[TestFingerprint]` value after §6.1 normalization (trimmed). Absent when missing or blank. |
| `caseId` | The canonical case ID (§5), absent for non-parameterized tests and for cases demoted to the method key (§7). |
| `caseIdSource` | `producer` (exact, from the real arguments, §5.2) or `displayName` (parsed, §5.1). Set exactly when `caseId` is. |
| `displayName` | Raw, as the producer gave it. Never normalized, never used as a key directly. |
| `indistinct` | `true` when two different tests in the session share the key and §7 couldn't split them. Absent otherwise. History ignores such executions. |
| `key`, `keyKind` | §3. |

The **run name** of a test is `concreteClass + "." + method` when `concreteClass` is set, else `fullyQualifiedName`. It is the name the test runner reports, so every producer can build it.

## 3. Key format

```
key      = fpKey | fqnKey
fpKey    = "fp:"  esc(fingerprint) [ "@" esc(concreteClass) ] [ "#" caseId ]
fqnKey   = "fqn:" esc(runName)                                [ "#" caseId ]
esc(s)   = s with "\" → "\\", "@" → "\@", "#" → "\#"
```

- `keyKind` is `fingerprint` for `fp:` keys, `fqn` for `fqn:` keys.
- The prefix keeps the two spaces apart: a hand-written fingerprint `Shop.CartTests.Adds` never keys like the unfingerprinted test of that name.
- `esc` makes the key injective: the first unescaped `@` and `#` are delimiters, and everything after `#` is the case ID verbatim (it is last, so it needs no escaping).
- **Inherited tests.** A fingerprinted test inherited by several classes gets one key per concrete class (`@`). An unfingerprinted one is keyed by its run name, which already names the concrete class. A test that runs on its declaring class has no `@` part.
- **Parameterized tests.** One key per case (`#`), unless §7 demotes the method.
- **No assembly in the key.** Not every producer knows it (most JUnit), and a key that depends on the producer splits history when a team switches from JUnit to TRX. Two test projects with the same FQN share FQN-keyed history; fingerprints don't have that problem.
- Keys compare ordinal, case-sensitive.
- Replaces the interim rule of Spec 001 §3.5 (`fingerprint ?? fqn` + `#case:`), the pilot's `fingerprint:parameterHash` mixing and the FQN-hash fallback.

Examples:

| Test | Key |
|---|---|
| Fingerprinted | `fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93` |
| Fingerprinted, inherited, run on `Shop.Tests.SqlCartTests` | `fp:3f2b9c1e-…@Shop.Tests.SqlCartTests` |
| Fingerprinted, one case | `fp:3f2b9c1e-…#10.5,"EUR"` |
| No fingerprint | `fqn:Shop.Tests.CartTests.AddsItem` |
| No fingerprint, one case | `fqn:Shop.Tests.CartTests.AddsItem#10.5,"EUR"` |

The schema's `identity.key` description states this format (no shape change).

## 4. Canonical fully qualified name

Every .NET producer already agrees on the shape below (checked against real TRX, JunitXml.TestLogger, xUnit and NUnit output, §10). The name builder writes it from source, and the result parser reads it back from reports.

### 4.1 Shape

```
fqn       = [ namespace "." ] typeChain "." method
typeChain = type { "+" type }          outermost first
type      = name [ "`" arity ]         open generic: Base`1
          | name "<" args ">"          closed generic, as a runner reports it: GenericFixture<Int32>
```

- Namespace segments are joined with `.`, nested types with `+`. This is `Type.FullName`'s form and what every .NET runner writes (`Acme.Shop.Tests.Outer+Inner+Deeper`).
- `method` is the bare method name: no arguments, no generic type arguments (`GenericMethod<Int32>` → `GenericMethod`; JunitXml already drops them, the others don't).
- Ordinal, case kept, no other changes.

### 4.2 From source (`TestNames.Build`)

Input: the enclosing namespace declarations outermost first (nested blocks, or one file-scoped namespace; joined with `.`), the containing types outermost first with their generic arity (`ContainingType(Name, Arity)`), and the method name. A verbatim identifier's `@` is dropped, as metadata has it. Partial classes need nothing special: every part declares the same type. Used by Spec 012 and the SDK for declaring names (open generics in arity form).

**Run names in the SDK.** The SDK must write the run class exactly as the runner prints it in TRX: it takes the class name the framework reports for the test (xUnit `TestClass.Class.Name`, NUnit `ITest.ClassName`, MSTest `TestContext.FullyQualifiedTestClassName`), never `Type.FullName`, which writes closed generics as ``GenericFixture`1[[System.Int32, …]]``. Spec 061 adds an SDK report to every `cases.json` entry that has a TRX one, and the entries must agree.

### 4.3 From results (`TestNames.FromResult`)

Input: the class name and the method name as the report gives them, and the writer's escaping (§5.1; xUnit's own JUnit writers put the escaped display name in `testcase name`). Output: the run name (canonical FQN of the class the test ran on) and whether the method name was recovered (`ResultName(RunName, MethodRecovered)`).

| Report | Class | Method |
|---|---|---|
| TRX | `TestMethod className` | `TestMethod name` |
| JUnit | `testcase classname` | `testcase name` |

1. Undo the writer's escaping in the method text, then trim both. If the method text starts with `<class>.`, drop that prefix (xUnit writes the full name into the display name).
2. Drop a trailing argument list (§5.1 finds it) from the method text. An unbalanced list (§5.1 `unparsable`) is still an argument list: when the text before its first `(` reads as a method name (an identifier, optionally with `<…>`, or the `Type{+Type}.Identifier` shape below, with whitespace allowed before the `(`), cut there, so `Strings(1, "a)` gives `Strings` like its siblings and §7 can demote the method. Otherwise (`Smile :)`) the text stays whole as a custom name. If what is left matches `Type{+Type}.Identifier`, where `Type` is an identifier with an optional `<…>` and the `.` is outside `<…>`, the class text stopped short (JunitXml splits NUnit's `GenericFixture<Int32>.GenericFixtureTest` after the namespace): the class becomes `class + "." + Type{+Type}` and the method `Identifier`. Any other `.` (a display name such as `Adds 1.5 items`) leaves both as they are.
3. Drop the whitespace before the argument list (MSTest writes `Multi (1,"two",3.5)`), then generic type arguments.
4. If what is left is a C# identifier, it is the method (**recovered**). Otherwise it is a custom display name: whitespace is collapsed and the text is used as the method name as it is (**not recovered**). Such a test gets a run name nobody can join to source (no fingerprint lookup, §6.3), and a renamed display name gives it a new key. Seen in real output: NUnit `TestName` through VSTest and JunitXml, MSTest `DisplayName` through JunitXml. TRX `TestMethod name` keeps the method for xUnit, MSTest and NUnit under MTP.
5. A method read from a display name can be wrong: `[Fact(DisplayName = "Checkout (happy path)")] void Foo()` reads as method `Checkout`, case `happy path`. Usually that gives a key no real test has (`fqn:…Checkout#happy path`), so it mixes nothing. To keep such a result off another test's fingerprint, the lookup (§6.3) joins a result **with** a case ID only to a parameterized method, and a result **without** one only to a method without parameters. An `unparsable` result has no case ID but did have an argument list, so the importer passes it as having one (`hasCaseId: true`): it never takes a parameterless method's fingerprint (`Strings()` beside `Strings(int, string)`), and §7 demotes the parameterized method it joins. That rule can't catch a custom name that reads as a real method of the same class with the right shape: NUnit `TestName = "{m}_qty{a}"` on `PricedItem` prints `PricedItem_qty(2,"b")`, and if the class also has a parameterized `PricedItem_qty`, the result takes that method's fingerprint and key and the two histories mix. The lookup sees only the run name and whether there is a case ID, so it can't tell; accepted (§13).

`TestNames.Open(runName)` rewrites closed generic types to arity form (`GenericFixture<Int32>` → ``GenericFixture`1``, nested `<…>` counted at the top level). The fingerprint lookup and the declaring FQN use the open form; the run name, and so `concreteClass` and the key, keep the closed one, so `GenericFixture<Int32>` and `GenericFixture<String>` stay two tests.

### 4.4 Inheritance

Every runner reports the class the test ran on, never the declaring class (`DerivedA.InheritedTest`, `IntTests.GenericBaseTest`). The declaring class comes only from source (§6.3) or the SDK. With it, `fullyQualifiedName` is the declaring FQN and `concreteClass` the run class; without it, `fullyQualifiedName` is the run name and `concreteClass` is absent. Either way the run name is the same, so the FQN key doesn't depend on whether the lookup was available.

### 4.5 Other languages

§4.1–§4.4 and §5.1 are the .NET rules. The key format (§3), fingerprints (§6), the run-level pass (§7) and aliases (§8) hold for every language. Each later analyzer spec (072 Java, 073 Python, 074 JS/TS) adds its language here with one rule: **its run name is built exactly as that language's JUnit reporters print it** (jest-junit's `classname`/`name` from the `describe`/`it` titles, pytest's `tests.test_cart.TestCart.test_total`, Surefire's `pkg.Class.method`; Python's names are taken as pytest prints them from the repository root, and names printed from another pytest root are mapped to them, Spec 073 §7), proven with real-report fixtures as in §10. Otherwise the fingerprint lookup can't join source to results. Until a language's spec lands, its JUnit results outside a .NET suite are read as one whole name, `classname.name`, with no case ID (Spec 020 §5.1); the language rule then starts new keys once for that language.

## 5. Case ID

### 5.1 From the display name (`CaseIds.FromDisplayName`)

Input: the raw display name and its escaping. Output: a case ID, nothing (not parameterized), or unsafe with a reason.

**Escaping.** xUnit's own writers (in-process runner, its MTP reports, the v2 console) escape the display name once more with backslashes (`sku: \"a\"`, `say \\\"hi\\\"`). The importer knows the writer and passes `DisplayNameEscaping.Backslash`; the parser undoes one level first: `\"` → `"` and `\\` → `\`, the only two the writers add. Everything else is `None`.

**Argument list.** The display name's argument list is the parenthesized text that ends it: scanning left to right outside literals, the depth-0 `(` whose matching `)` is the last character. Brackets are `()`, `[]` and `{}`. Literals are `"…"` (with `\"` and `\\` inside) and character literals `'…'`; a `'` starts a literal only when a character literal follows (`'a'`, `'\n'`, `'A'`), so an apostrophe in a custom name (`Customer's cart`) is plain text. No such list, or `()`, means no case ID: the test is not parameterized, or every case has its own custom name (MSTest `DataRow DisplayName`, NUnit `TestName`), which §7 then handles if two cases share one key. The text before the list is ignored, so a custom prefix (`Priced item(qty: 1, sku: "a")`) still gives the argument text. Unbalanced quotes or brackets → unsafe, `unparsable`.

**Canonical text.**

1. **Named arguments** (xUnit: the list starts with `<identifier>: `). Split at depth-0 `, <identifier>: ` and drop each name. xUnit v2 under VSTest writes `???` for an overload's parameter it can't name (`Overloaded(???: 1)`, where its console writes `Overloaded(x: 1)`), so `???` counts as a name. Outside literals, a `,` directly between two digits is a decimal comma (xUnit separates with `, `, never `,`), so it becomes `.`: de-DE `c: 3,5` → `3.5`. Inside a literal it stays: `"3,5"` and `"3.5"` are two cases.
2. **Unnamed arguments** (NUnit, MSTest). Taken as written. NUnit formats invariantly (its de-DE fixtures print the same names as en-US). MSTest formats with the current culture **and** separates with a bare `,`, so `Multi (1,"two",3,5)` can't be split back: its case IDs are per culture (§13).
3. Outside literals, whitespace runs are removed, except that one space stays between two identifier or digit characters. Inside literals, nothing changes: all three frameworks write `"say \"hi\""` and `"line1\nline2"` the same way.
4. Arguments are joined with `,`.

Examples (real output, §10):

| Display name | Case ID |
|---|---|
| `Acme.Shop.Tests.ParamTests.Multi(a: 1, b: "two", c: 3.5)` | `1,"two",3.5` |
| `Multi(a: 1, b: "two", c: 3,5)` (xUnit, de-DE) | `1,"two",3.5` |
| `Priced item(qty: 1, sku: \"a\")` (xUnit in-process JUnit) | `1,"a"` |
| `Multi(1,"two",3.5d)` (NUnit) | `1,"two",3.5d` |
| `Multi (1,"two",3.5)` (MSTest) | `1,"two",3.5` |
| `Customers(value: Customer { Id = 7, Name = "Ann" })` | `Customer{Id=7,Name="Ann"}` |
| `Strings(value: "3,5")` | `"3,5"` |
| `CheckoutWorks`, `Checkout works` | none |

Case IDs are compared within one framework only. They don't try to agree across frameworks (NUnit `3.5d`, xUnit `0.10000000000000001`, MSTest `0.1`): a test lives in one framework.

### 5.2 From the producer (`CaseIds.FromArguments`)

The SDK sees the real arguments and writes an exact case ID (`caseIdSource: producer`), which always wins (Q13). Format, invariant culture: `null`; `true`/`false`; integers and `decimal` as written; `double` `G17` and `float` `G9`, with `NaN`, `Infinity`, `-Infinity` and `-0` spelled out (.NET Framework prints negative zero as `0`); strings and chars quoted like §5.1 (`"…"`, `'…'`, `\` and the quote escaped, control characters as `\n`, `\r`, `\t`, `\uxxxx` in lowercase hex); `DateTime`/`DateTimeOffset` ISO 8601 round-trip (`O`); `Guid` `D`; enums by name; collections `[a,b]`; anything else `ToString()`, with the invariant culture when it is `IFormattable`. An argument whose `ToString()` is its type's full name (not overridden) is unsafe, `typeNameOnly`. This format needn't match any runner's display name: moving from JUnit to the SDK may split per-case history once (§13).

`G17`/`G9`, not `R`: `Xping.Session` is netstandard2.0, so the SDK may run it on .NET Framework, where `R` doesn't always round-trip and prints other digits than .NET Core 3.0+. `G17`/`G9` round-trip and print the same digits on both, so one test project targeting `net48` and `net8.0` gets the same case IDs.

### 5.3 Unsafe display names

Checked outside literals, at any depth:

| Reason | When | Seen in |
|---|---|---|
| `truncated` | `···` (U+00B7 ×3), `…` or `...` | xUnit cuts strings after 50 characters (`"pppp…"···`) and arrays after 5 items (`[1, 2, 3, 4, 5, ···]`); NUnit arrays (`[1, 2, 3, 4, 5, ...]`) |
| `typeNameOnly` | An argument or element that reads as `Type.ToString()`: dotted identifiers (`.` or `+`), an arity on any segment (`` Ns.Box`1+Item ``), generic arguments after the last (`` List`1[System.Int32] ``, nested), then array suffixes (`[]`, `[][]`, `[,]`). The outer name is dotted or carries an arity. Except `double.`/`float.`/`decimal.` constants (NUnit `double.NaN`) | MSTest `Customers (Acme.Shop.Tests.Customer)`, NUnit `Customers([Acme.Shop.Tests.Customer])` |
| `unparsable` | Unbalanced quotes or brackets in the argument list | — |

A bare undotted name (`Red`, `True`) is an enum or a bool, not a type name. A type in the global namespace without a `ToString()` override can't be told apart; that is accepted.

### 5.4 Carrying the unsafe reason to §7

The schema has no field for it, and §7 runs on built `TestExecution` records. So `TestIdentity` gets an **internal** `CaseIdUnsafe` property (`CaseIdUnsafeReason?`: `Truncated`, `TypeNameOnly`, `Unparsable`), never serialized (`[JsonIgnore]`). `TestIdentityBuilder` sets it from §5.1 or §5.2, keeping whatever case ID it parsed (none for `unparsable`). `TestSessionBuilder.Build()` reads it in §7 and every identity it returns has it cleared, so a built session never carries it and a session read from disk can't have it. Only the two builders touch it, both in `Xping.Session`.

## 6. Fingerprints

### 6.1 Values

- New fingerprints are random GUIDs (v4), lowercase hyphenated (`3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93`). `xping fingerprint add` (Spec 042) is the only writer; it takes an `IFingerprintGenerator` so its tests are reproducible.
- Readers treat a value as an **opaque string**: trimmed, then compared ordinal. Hand-written slugs and the pilot SDK's values (`login-happy-path-v1`) key a test like a GUID does. No format check, no case folding: `ABC` and `abc` are two fingerprints.
- Empty or whitespace counts as missing.
- A fingerprint is the test's identity, not the case's: the pilot SDK's `<fingerprint>:<parameters>` form is gone. Cases are the `#` part of the key.

### 6.2 Fingerprint markers

A test carries its fingerprint in a **marker**. There are two kinds, read in this order.

**1. Native marker** (attribute, annotation, decorator), where the language has one.

- **.NET:** an attribute matched by name, never by type (no SDK reference). After dropping a `global::` prefix and any namespace or alias qualifier, the name must be one of `TestFingerprint`, `TestFingerprintAttribute`, `XpingFingerprint`, `XpingFingerprintAttribute` (the SDK's), ordinal. Its value is the first constructor argument, a plain string literal (Spec 012 §6.1). `FingerprintAttributes.IsMatch(string)` is the one implementation; Spec 012 (Roslyn), Spec 070 (metadata) and the SDK call it.
- Java annotations and Python decorators are defined by their analyzer specs (072, 073), matched by name the same way.

**2. Comment marker**, the fallback for every language. It needs no code at run time, so it also suits languages with no native marker (JS/TS, Go, Ruby) and teams that don't want one.

```js
// xping:fp 3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93
it('adds an item to the cart', () => { … });
```

- **Syntax:** a line comment in the language's own style (`//`, `#`, `--`) whose text, trimmed, is `xping:fp` followed by whitespace and the value. Ordinal, lowercase `xping:fp`. The value follows §6.1 (trimmed, opaque; empty means missing). Block comments don't count.
- **Placement:** directly above the test declaration. Only other comments, attributes, annotations or decorators may stand between the marker and the test. A blank line or any other code breaks the link, so a comment a formatter or refactor separated from its test reads as "no fingerprint", never as another test's.
- **Readers:** `FingerprintMarkers.ParseComment(string commentText)` is the one parser for the comment text. It takes the whole comment, delimiter included (`// xping:fp …`), and returns the normalized value or null. Which syntax node is "the test" (`it(…)`, `test(…)`, `def test_…`, `func Test…`, a C# method) is each analyzer's job (Specs 012, 072–074).
- **Runtime:** the SDK can't see comments. In .NET prefer the attribute: a comment-only .NET test is keyed by fingerprint in TRX and JUnit results (through the source scan, §6.3), but by name in SDK results, which are keyed when written and never re-keyed. A team that reports one such test through both splits its history.

**Precedence.** The native marker wins. A test with markers that disagree (a native and a comment marker with different values, or two comment markers with different values) keeps the native value, or none when there is no native one, and gets XPD007 (§9). Two native markers with different values are a conflict with no fingerprint, whatever the comments say (Spec 012 §6.3). The same value written twice is not a conflict. `FingerprintMarkers.Resolve(natives, comments)` implements this, so every analyzer applies it alike. It returns `FingerprintResolution(string? Fingerprint, bool Conflict)`.

**Writers.** `xping fingerprint add` (Spec 042) writes the native marker where the language has one and it compiles (the file already uses one, or the project declares the attribute class), and the comment marker otherwise (Spec 042 §6.2).

### 6.3 Producers without source

TRX and JUnit carry no fingerprints. Importers get them from an optional **fingerprint lookup** on the import context:

```csharp
public interface IFingerprintLookup
{
    // runName: the canonical FQN the result reported (§4); implementations compare its open form
    // (TestNames.Open). hasCaseId: whether the result gave a case ID (§5).
    // Null when the test isn't known or the join is unsafe; an entry's Fingerprint is null when the test has none.
    FingerprintEntry? Find(string runName, bool hasCaseId);
}

public sealed record FingerprintEntry(string? Fingerprint, string DeclaringFullyQualifiedName, bool IsParameterized);
```

- `Fingerprint` is null for a test without one. Producers give entries for **every** test, fingerprinted or not (Spec 012 §9.4): otherwise a run name declared twice, once without a fingerprint, would look unambiguous and lend the fingerprint to both. An entry without one still gives the result its declaring name.

- **An ambiguous run name gets no fingerprint.** The scan covers the whole repo and the key has no assembly, so one run name can have several entries: two test projects with the same FQN, or NUnit overloads. `Find` then returns null and the test is FQN-keyed (which those tests share anyway, §3). A wrong fingerprint would mix two histories; no fingerprint only loses the rename-proofing.
- `hasCaseId` guards the join (§4.3 step 5): an entry whose `IsParameterized` differs from it gives null.
- **`FingerprintLookup`** is the one implementation: an immutable in-memory map built from `(runName, FingerprintEntry)` pairs (`FingerprintLookup.From(...)`). It keys by the open form, keeps every entry per run name, and applies both rules above. Spec 012 (source scan) and Spec 070 (DLL metadata) only produce the pairs, so the ambiguity and parameter rules exist once. The same pair given twice counts once; ambiguity is checked before the parameter rule, so NUnit overloads with and without parameters get no fingerprint either way.
- **`ResultIdentities.Builder(ResultName, displayName, escaping, lookup, parseCase = true)`** in `Xping.Evidence` is where importers apply this (`parseCase: false`, for JUnit results outside a .NET suite, sets no case and skips the lookup, Spec 020 §5.1): it parses the case (§5.1), passes `hasCaseId` (true for an `unparsable` list, §4.3 step 5), looks up only a result whose method was recovered (a custom display name joins nothing, §4.3 step 4), and sets the fingerprint, `fullyQualifiedName` and `concreteClass` as below. The importer adds the assembly and source.

- `ImportContext` gains `IFingerprintLookup? Fingerprints` (null: none known; every test gets an FQN key).
- `DeclaringFullyQualifiedName` differs from the run name for inherited tests; the importer then sets `fullyQualifiedName` to it and `concreteClass` to the run name's class (§2).
- `record` and `check` build the lookup by scanning the test sources once (Spec 012; Q12 amended 2026-11-30), so TRX and JUnit executions get fingerprint keys whenever the source has them. Test DLL metadata (Spec 070) is the fallback. The scan reads identities only; integrity rules (Spec 033) keep their targeted lookup.
- Without a lookup (`null`), e.g. an import outside a checkout, every test gets an FQN key and XPD005.
- The SDK knows the fingerprint and the declaring type itself (`MethodInfo.DeclaringType` vs the test class) and needs no lookup.

## 7. Run-level case resolution

Some problems only show across a whole session, so `TestSessionBuilder.Build()` makes one pass over its executions after they are added. Every producer builds sessions with it, so every producer applies the same pass. Sessions read from disk are not resolved again: their keys are stored.

1. Group executions by method: the key **without** its `#` part.
2. A case is **unsafe** when:
   - its `CaseIdUnsafe` (§5.4) is set: a display name that §5.3 marked unsafe (cut short, an argument shown only as a type name, unbalanced), or a producer argument that §5.2 marked `typeNameOnly`; or
   - **collision:** two executions share the full key, the same `target`, the same `assembly` and the same `attempt` (`number` and `origin`); an absent `target` or `assembly` counts as one more value. A producer numbers attempts per test, so two first attempts of one key are two different cases that printed the same way. `target` and `assembly` are part of it because one session can hold the same test twice legitimately: one job running a project for `net8.0` and `net10.0`, or one TRX holding two test projects with the same FQN (which share FQN-keyed history, §3, but are not each other's cases). (A JUnit file that repeats one testcase inside the same `testsuite` element, with the same `file` attribute, is read as retries by Spec 020 §7.2; such a collision can't be seen and is a known risk, §13. The same text in two suite elements is two attempt-1 executions, so it is a collision here when their target and assembly also match.)
3. If any case of a method is unsafe, **every** execution of that method loses its `caseId` and `caseIdSource`, and its key is rebuilt without `#`. All cases then share one method-level history. A key that holds only some of the cases would mean something different in every run.
4. **A collision on a key with no `#` part** can't be fixed by demotion: there is nothing to drop. It happens when cases have only custom names (MSTest `DataRow(…, DisplayName = …)` read through TRX, where the method is the bare `TestMethod name`). Every execution with that key gets `identity.indistinct: true` (a new optional schema field). Rules and reports still see their outcomes; history keeps no record of them (Spec 006), so two tests' runs are never counted as one test's attempts. Executions marked unsafe in step 2 don't count here: an `unparsable` case has no case ID either, but it had an argument list, so demotion is the answer. Executions that share the method key only because step 3 demoted them are not a collision either; that is what demotion means. A fingerprinted test copied into two classes of one project (XP006) is such a collision too, and is marked indistinct.
5. Each demoted or indistinct method yields one note (`IdentityNote`, exposed as `TestSessionBuilder.IdentityNotes` after `Build()`): the method key, the run name, the reason (`truncated`, `typeNameOnly`, `unparsable`, `collision`, `indistinct`) and an example display name. One reason per method: `indistinct` first (it costs the method its history), then the first unsafe case's reason, then `collision`. `Xping.Evidence` turns notes into XPD006 (§9).

A method demoted in one run and not in the next has two histories (per case and per method). That loses precision, never mixes.

This pass runs within one session. Across sessions (two files of one run), Spec 023 §5.5 applies the same caution: two executions in one attempt slot are one test's reruns only on positive signs; otherwise the test is indistinct for that run.

## 8. History continuity at adoption

When a test gets a fingerprint, its key changes from `fqn:…` to `fp:…`. Its earlier history carries over through an **alias**:

- Every fingerprinted execution implies one alias: the FQN key it would have had without a fingerprint (`fqn:` + run name + the same `#` part) → its key. `IdentityAliases.Of(TestIdentity)` computes it (a `(From, To)` pair; null for an FQN-keyed execution).
- `IdentityAliases.Collect(IReadOnlyList<IReadOnlyList<TestSession>> runsInOrder)` (each run a list of sessions; changed by Spec 006, which also lists the code change) returns `IdentityAlias(string From, string To, int FirstSeen)`: `FirstSeen` is the index of the first run that implies it. `IdentityAlias.Covers(int position)` is true for run positions before `FirstSeen`. Executions marked `indistinct` imply no alias.
- In history, "recorded before" means earlier in Spec 006's run order (run start time, then path; Spec 006 §7.1), not push order, so a backfilled run lands in place; callers of `Collect` pass sessions in that order. `record` writes each alias with the run where it was first seen (Spec 006 maps `FirstSeen` to that run); `compact` re-keys only FQN-keyed runs **recorded before** that run, using `Covers` (Spec 006 owns the file shape and the merge into `stats/`). A later run under the old FQN key is a new test that took the name, and keeps its own history.
- **First pair wins.** Two aliases conflict when they share an FQN key with different fingerprint keys, or a fingerprint key with different FQN keys. One that conflicts with an alias first seen in an **earlier run** is **superseded** and not applied: a fingerprinted test renamed, a fingerprint changed (XP007), or a fingerprint copied after adoption (XP006).
- Superseded is decided first; among the aliases left, conflicting ones first seen in the **same run** are **ambiguous** and none applies (a superseded alias can't make another ambiguous): two tests renamed into each other's names, or a fingerprint copied in the change that adds it. The old histories stay under their FQN keys. They never mix.
- `Collect` takes runs, each a list of sessions, so it can tell the two cases apart (Spec 006 §8.2).
- A test renamed in the same change that gives it a fingerprint aliases its new name only; the history under the old name stays there.
- No reverse alias. Removing a fingerprint starts a fresh FQN history (and XP007 reports it).

## 9. Diagnostics

Three codes in `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md`:

| Code | Name | Severity | When |
|---|---|---|---|
| XPD005 | `TestsWithoutFingerprint` | info | Once per imported file: N tests have no fingerprint and are keyed by name. Names the first five run names. One per file, not per test: a suite without fingerprints would otherwise print thousands of lines. |
| XPD006 | `CaseIdUnsafe` | warning | Once per demoted or indistinct method (§7): the run name, the reason and an example display name. |
| XPD007 | `FingerprintConflict` | warning | A test's fingerprint markers disagree (§6.2). File and line of the test; which value was kept. Emitted by the analyzers. |

## 10. Fixtures (`samples/identity/`)

| Path | Content |
|---|---|
| `samples/identity/<sources>/src/*.cs`, `samples/identity/Common.cs` | The test source the reports came from, one folder per source set (`xunit`, shared by xUnit v2 and v3 as in the capture, `#if XUNITV3` marking the v3-only test; `nunit4`; `mstest4`), plus the helpers all three linked: block and file-scoped namespaces, nested and doubly nested classes, partial classes, generic fixtures and bases, abstract and concrete base classes, display names, parameterized cases (numbers, strings with quotes, commas, `)`, newlines, empty and long strings, null, char, enum, arrays of 3 and 30, dates, GUIDs, objects with and without `ToString`, long strings differing only in the tail), generic methods. |
| `samples/identity/<framework>/<writer>[-de].{trx,xml}` | Excerpts of real reports (`xunit-v2`, `xunit-v3`, `nunit4`, `mstest4`): VSTest TRX (`vstest.trx`) and JunitXml.TestLogger (`vstest-junit.xml`) for every framework; MTP TRX (`mtp.trx`) for xUnit v3 and NUnit; xUnit's own JUnit (`xunit-junit.xml`: v3 in-process, v2 console). An excerpt keeps every result's identity attributes verbatim, nothing else: TRX `UnitTestResult testName` with the `TestMethod className`/`name` of the `UnitTest` it points to, JUnit `testcase classname`/`name`; results in source order. `-de` (xUnit v3 in-process, NUnit VSTest TRX and JunitXml, MSTest VSTest TRX): the culture-sensitive cases of the same run in de-DE. NUnit's de-DE names are identical to its en-US ones. Paths are replaced with `/home/runner/work/acme/acme/…`. |
| `samples/identity/cases.json` | The fixture table. `reports` lists every report file with its `writer`, `escaping` and `culture`. `cases` has one entry per test case and way of reporting it, `{ name, framework, edge, source: { file, line }, expected: { fullyQualifiedName, runName, caseId \| null, unsafe \| null }, reports: [{ files, className, displayName }] }`; a report group names the records (TRX `testName`, JUnit `name`) that print alike in several files, and the method name comes from the record. Every record of one entry must give the same run name and case ID, and every record in every file belongs to exactly one entry. A case some writers report by method and others only by its custom display name is two entries, since the run names differ (§4.3 step 4). `edge` names the pre-spec §7 case it covers (`displayName`, `inherited`, `parameterized`, `partialOrNested`), `cultureConvertedArgument` for an argument the culture itself changed, or null. |
| `samples/identity/history/` | Sessions for the alias test (§8), `run-1.json` … `run-6.json` in record order: five FQN-keyed runs of one test, then one run where it has a fingerprint. A second test stays FQN-keyed throughout and implies no alias. |

Versions used to capture them: xunit.v3 4.0.3, xunit 2.9.3, NUnit 4.6.1 with NUnit3TestAdapter 6.3.1, MSTest 4.5.3, Microsoft.NET.Test.Sdk 18.12.0, JunitXml.TestLogger 8.1.0, Microsoft.Testing.Extensions.TrxReport 2.5.3, .NET 10 SDK. `samples/README.md` lists them. Specs 020 and 021 reuse the reports.

## 11. Tests

**`Xping.Session.Tests`**
- `AFingerprintKeysTheTest` / `ATestWithoutAFingerprintIsKeyedByItsRunName`
- `AFingerprintSurvivesARename`
- `AnInheritedFingerprintedTestGetsOneKeyPerConcreteClass`
- `AnInheritedTestKeysTheSameWithOrWithoutTheLookup` (FQN key)
- `KeyPartsAreEscapedSoNoTwoIdentitiesShareAKey` (fingerprints and classes with `@`, `#`, `\`)
- `AHandWrittenFingerprintNeverKeysLikeAName`
- `NonGuidFingerprintsAreReadAndJoinedLikeGuids` / `AFingerprintIsTrimmedButNotCaseFolded` / `ABlankFingerprintIsMissing`
- `NewFingerprintsAreLowercaseHyphenatedGuids`
- `EveryAttributeSpellingIsMatchedByName` (with `global::`, namespaces, aliases; `MyTestFingerprint` is not)
- `ACommentMarkerIsReadInEveryCommentStyle` (`//`, `#`, `--`; extra spaces; `xping:fpx`, `XPING:FP`, a block comment and a marker with no value are not markers)
- `TheNativeMarkerWinsOverAComment` / `DisagreeingMarkersAreAConflict` / `TheSameValueTwiceIsNotAConflict`
- `TheNameBuilderWritesNestedGenericAndFileScopedNames`
- `EveryReportOfOneTestGivesTheSameRunName` / `EveryReportOfOneCaseGivesTheSameCaseId` (from `cases.json`)
- `EveryFixtureReportAppearsInItsFile` (keeps `cases.json` honest)
- `AGermanXunitOrNunitRunGivesTheSameCaseIdsAsAnEnglishOne`
- `TheNameBuilderGivesEveryFixtureCaseItsNameFromSource` (each `cases.json` entry's `fullyQualifiedName` from the namespace and types around its source line)
- `ACustomDisplayNameIsNotRecoveredAsAMethod`
- `ClosedGenericFixturesAreTwoTestsButOneDeclaration`
- `TruncatedNamesAreUnsafe` / `TypeNameOnlyArgumentsAreUnsafe` / `UnbalancedArgumentListsAreUnsafe`
- `AnUnbalancedArgumentListStillYieldsItsMethod` / `AnUnbalancedCustomNameStaysWhole`
- `AnyUnsafeCaseDemotesTheWholeMethod`
- `AProducerTypeNameOnlyArgumentDemotesTheMethod`
- `ABuiltSessionCarriesNoUnsafeReason` (and the serialized session has no trace of it)
- `TwoCasesThatPrintAlikeCollideAndDemoteTheMethod` / `RetriesOfOneCaseAreNotACollision` / `CustomNamedCasesSharingAKeyAreIndistinct` / `AnUnsafeCaseDoesNotHideABareCollision`
- `OneTestRunForTwoTargetsIsNotACollision` / `TwoProjectsWithTheSameNameInOneFileAreNotACollision`
- `AnAmbiguousRunNameGetsNoFingerprint` / `ADisplayNameCaseNeverJoinsAMethodWithoutParameters` / `ACaseWithoutAnIdNeverJoinsAParameterizedMethod` / `TheLookupMatchesClosedGenericRunNamesToTheirOpenForm` (all on `FingerprintLookup`)
- `ACommaInsideAStringIsNotADecimalComma`
- `NoTwoDistinctFixtureCasesShareAKey` (all frameworks, all reports, after §7)
- `AProducerCaseIdWins` / `ProducerCaseIdsAreInvariant` (`G17`/`G9` digits, de-DE current culture, an `IFormattable` argument)
- `ASessionReadFromDiskIsNotResolvedAgain`
- `AFingerprintedRunAliasesItsFqnKey` / `AnAmbiguousAliasIsNotApplied`
- `AnAliasCoversOnlyRunsRecordedBeforeIt` / `ACopiedFingerprintMakesTheAliasAmbiguous` (copied in the same run) / `ALaterConflictingAliasIsSuperseded`
- `TheFixtureHistoryYieldsOneAliasForItsFqnRuns` (from `samples/identity/history/`: `Collect` gives the one alias, and it covers the five FQN runs). The merge into one baseline with six runs is Spec 006's acceptance test, on the same fixture.

**`Xping.Evidence.Tests`**
- `AnImporterKeysATestFromTheFingerprintLookup` (fake importer)
- `TestsWithoutAFingerprintGiveOneXPD005PerFile`
- `ADemotedMethodGivesXPD006`

**`Xping.Core.Tests`**: the existing diagnostics sync tests cover the new codes.

## 12. Code changes

| Where | Change |
|---|---|
| `schema/session.schema.json` | `identity.key` description: the §3 format. `fingerprint` description: trimmed, opaque (§6.1), not "as written". `fullyQualifiedName`, `concreteClass`, `caseId` descriptions per §2. New optional `identity.indistinct` (boolean, `true` only; not sensitive). |
| `Xping.Session/Identity` | New: `IdentityKeys` (§3; `MethodKey` cuts a key at its first unescaped `#`, §7), `TestNames` (§4), `CaseIds` (§5), `CaseIdUnsafeReason` (§5.4), `CaseResolution` (internal) + `IdentityNote` + `IdentityNoteReason` (§7), `IdentityAliases` + `IdentityAlias` (§8), `FingerprintAttributes`, `FingerprintMarkers` (§6.2), `Fingerprints` (trim), `IFingerprintGenerator` + `RandomFingerprintGenerator`, `IFingerprintLookup` + `FingerprintEntry` + `FingerprintLookup` (§6.3). Delete `ITestIdentityGenerator` and `TestIdentityGenerator`: the builder takes arguments directly. |
| `Xping.Session/Models/Executions` | `TestIdentity`: internal `CaseIdUnsafe`, `[JsonIgnore]` (§5.4); `Indistinct`. |
| `Xping.Session/Models/Builders` | `TestIdentityBuilder`: §3 key (a concrete class equal to the declaring class is dropped, §2), `WithCaseArguments(IReadOnlyList<object?>)` (§5.2), `WithDisplayNameCase(string, DisplayNameEscaping)` (§5.1), both setting `CaseIdUnsafe`; a producer case wins whatever the call order (`WithCaseId(caseId, source)` stays for an already canonical ID); drops the interim rule and `CaseSeparator`. `TestSessionBuilder.Build()` runs §7, clears `CaseIdUnsafe` and exposes its notes (`IdentityNotes`). |
| `Xping.Core/Triage` | Rename the internal `TestNames` (short display names for findings) to `ShortNames`, so it isn't confused with `Xping.Session.Identity.TestNames`. |
| `Xping.Session` fixtures | `samples/sessions/v1/*.json` keys rewritten to §3 (the files are examples, not history). |
| `Xping.Evidence` | `ImportContext.Fingerprints`; `ResultIdentities.Builder` (§6.3); `ImportDiagnostics.CaseIdUnsafe` (notes → XPD006) and `ImportDiagnostics.TestsWithoutFingerprint` (the XPD005 summary; counts tests by run name, so retries and cases count once). XPD007 is only defined here; the analyzers (Spec 012) emit it. |
| `Xping.Core/Diagnostics` | XPD005, XPD006, XPD007; `docs/reference/diagnostics.md`. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Reading fingerprints and building the lookup from source (Spec 012) or DLLs (Spec 070).
- The importers (Specs 020, 021) beyond the fake one; they call `TestNames.FromResult` and `CaseIds.FromDisplayName`.
- The alias file shape and the merge into `stats/` (Spec 006); integrity rules (Spec 033); the codemod (Spec 042).

## 13. Open questions and risks

- **Decided 2026-11-30:** TRX and JUnit runs get fingerprints from a source scan in `record`/`check` (§6.3, Q12 amendment).
- **The §4 and §5 grammar is proven against `samples/identity/`** (phase 2). The captures changed three rules: xUnit v2's `???` argument name (§5.1), apostrophes in custom names (§5.1) and the escaping `TestNames.FromResult` needs (§4.3). The committed reports are excerpts (§10); Specs 020 and 021 capture full reports if their parsers need more than the identity attributes.
- **xUnit v3 converts an argument with the current culture before printing it.** `[InlineData("10.5")]` for a `decimal` parameter is `10.5` in en-US and `105` in de-DE: a different argument, so a different case. Nothing to fix in the name rules.
- **The fingerprint lookup trusts Spec 012** to resolve inherited tests syntax-only (one entry per concrete class, base classes found by name across files). Two base classes with the same name in different namespaces must give no entry rather than a guessed one; Spec 012 §7.3 owns that rule.
- The lookup joins on the run name, so a test whose results show only a custom display name (no recoverable method name) can't be joined and stays FQN-keyed by whatever §4 recovers.
- A JUnit file that repeats one testcase in one suite element for two distinct cases reads as retries (Spec 020 §7.2); §7 can't see that collision.
- **MSTest outside the invariant culture.** MSTest formats numbers and dates with the current culture and separates arguments with a bare `,`, so a de-DE run (`Doubles (10,5)`) can't be read back to the en-US case (`Doubles (10.5)`). Its case IDs are per culture: a culture change splits per-case history once. Worse, within one non-invariant culture two cases can print alike: de-DE `(1.5, 2)` and `(1, 5.2)` are both `(1,5,2)`. In one run that is a collision (§7, demoted); if one case is removed and the other added between runs, their histories mix. Accepted: it needs adjacent numeric arguments, a non-invariant culture and that exact swap; teams can avoid it by running MSTest under the invariant culture or with the SDK. The coarse alternative (demote every MSTest method with digits on both sides of a `,`) would cost per-case history for most MSTest data rows, en-US included. xUnit (named arguments) and NUnit (always invariant) are not affected.
- The same test through two xUnit v3 writers isn't always printed alike: a `decimal` from a string is `"10.5"` under MTP and `10.5` in-process. A team that switches writers gets new case keys for such cases once.
- NUnit `TestName` templates such as `{m}_qty{a}` give `PricedItem_qty(2,"b")`: a valid identifier that isn't the method. The run name is stable while the template is. Usually it joins to nothing in source; but if the class also has a parameterized method `PricedItem_qty`, the result joins to it (§4.3 step 5), takes its fingerprint and key, and the two tests' histories mix. Accepted: it needs a template that starts with an identifier and a real parameterized method with exactly that name in the same class; the SDK, which knows the real method, avoids it.
- Moving a suite from JUnit/TRX to the SDK changes case IDs (§5.2), so per-case history splits once at that switch. Method and fingerprint keys don't change.

## 14. Implementation phases

Built on `feat/spec-002-test-identity` off `main`, one branch per phase (`phase/spec-002-test-identity/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Keys and fingerprints | `1-keys` | §2, §3, §6.1, §6.2, §8: `IdentityKeys`, `Fingerprints`, `FingerprintAttributes`, `FingerprintMarkers`, the generator, `IdentityAliases`; the builder's new key; delete `ITestIdentityGenerator`; rename `Xping.Core.Triage.TestNames` to `ShortNames`; schema descriptions; session samples re-keyed. | §11, `Xping.Session.Tests`: keys (`AFingerprintKeysTheTest` … `KeyPartsAreEscapedSoNoTwoIdentitiesShareAKey`, except the lookup test), fingerprints and markers (`AHandWrittenFingerprintNeverKeysLikeAName` … `TheSameValueTwiceIsNotAConflict`), aliases (`AFingerprintedRunAliasesItsFqnKey` … `ACopiedFingerprintMakesTheAliasAmbiguous`). | — |
| 2. Names and case IDs | `2-names` | §4, §5: `TestNames`, `CaseIds`; the `samples/identity/` reports, sources and `cases.json`. | §11, `Xping.Session.Tests`: names and case IDs (`TheNameBuilderWritesNestedGenericAndFileScopedNames` … `AnUnbalancedCustomNameStaysWhole`), `ACommaInsideAStringIsNotADecimalComma`, `AProducerCaseIdWins` / `ProducerCaseIdsAreInvariant`. | 1 |
| 3. Run-level resolution and diagnostics | `3-resolution` | §5.4, §6.3, §7, §9: `CaseIdUnsafe`, `CaseResolution` in `TestSessionBuilder`, `identity.indistinct`, `IFingerprintLookup` + `FingerprintLookup`, `ImportContext.Fingerprints`, XPD005, XPD006, XPD007; the alias history fixture. | §11, `Xping.Session.Tests`: `AnInheritedTestKeysTheSameWithOrWithoutTheLookup`, demotion, collisions and the lookup (`AnyUnsafeCaseDemotesTheWholeMethod` … `TheLookupMatchesClosedGenericRunNamesToTheirOpenForm`), `NoTwoDistinctFixtureCasesShareAKey`, `ASessionReadFromDiskIsNotResolvedAgain`, `TheFixtureHistoryYieldsOneAliasForItsFqnRuns`; all `Xping.Evidence.Tests`; the `Xping.Core.Tests` diagnostics sync. | 2 |

Phase 2 carries the most risk: the display-name grammar has to hold for every captured report. Capture the reports first and fix §4/§5 against them before writing the parsers (§13).
