---
spec: "015"
status: in-progress
depends_on: ["003", "009", "012", "013", "014"]
---

# Spec 015: C# Skip & Disabled-Test Extraction

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-015-c-skip--disabled-test-extraction) (pre-spec §3 XP003, §4 Problem 2; Q28). This file says exactly what to build.
> Contract: the `skip` and `disabled` facts of Spec 003 for C# (§3.7, §3.8 there) and the skip table (§4). Project: `Xping.Analyzers.CSharp`, plus one optional field in `Xping.Core/Facts`. Internal: no public schema.
> This spec is syntax-only and reads only the file pair at hand, as Specs 013 and 014. Where the preprocessor policy matters (§10.3), it follows Spec 012's P4, which [Spec 009 §11](../foundations/009-roslyn-performance-spike.md#11-decision-record) confirmed.

## 1. Summary

XP003 asks "did this test stop running?". A test stops running in two ways that a diff shows:

- it is **skipped**: still a test, but the framework won't run it, always or under a condition (§3–§9);
- it is **disabled**: still in the file, but no longer a test (commented out, compiled out, test attribute removed; §10).

A test that is simply gone is a deletion. That is not a fact of one version: Spec 017 sees it when it can't pair an old test.

This spec reads skips from one reviewable table (§4): attributes, named arguments on test and data attributes, and skip calls in the body. It reads the skip reason verbatim, because XP003 matches flakiness claims in it (Q28). And it finds disabled tests by parsing comments and compiled-out regions as code.

Rules of thumb, as in Specs 003, 013 and 014: **a fact the analyzer isn't sure of is absent, never guessed**. A skip that may not happen is `conditional`, not dropped. And **matching is by name, never by type** (AGENTS.md).

## 2. Conventions

As Spec 003 §2, Spec 012 §2 (attribute name) and Spec 013 §2 (type name, normalized text). Also:

| Term | Meaning |
|---|---|
| Skip | One way the framework doesn't run a test (or some of its cases) while the test stays a test. One `skip` fact per test at most (§8). |
| Candidate | One match of a table row (§4) on a test. A test can have several; §8 picks one. |
| Case skip | A skip on a data attribute (`[InlineData(…, Skip = "…")]`, `[TestCase(…, Ignore = "…")]`): only those cases don't run. |
| Disabled test | Spec 003 §3.8: a declaration that was or looks like a test, but isn't one now. |
| Fragment | Text that isn't live code (a comment's content, a compiled-out region) parsed as type members (§10.2). |

## 3. Where skips are looked for

- The test's own attributes, and the data attributes on it (§5).
- The attributes of the class that **declares** the test, for rows with `on: class` (§4.2). Not enclosing classes, base classes or derived concrete classes, as Spec 014 §6.2.
- The test's body (Spec 012 §8.2), including lambdas, anonymous methods and local functions declared in it.
- The bodies of same-file helpers the test calls, one level deep (§9).
- **Not** in constructors, `[SetUp]`, `[TestInitialize]`, `IAsyncLifetime` methods, fixtures, `[OneTimeSetUp]` or base classes in other files: they are not part of one test (as Spec 013 §3). §17 lists the risk.
- Under Spec 012 §3.2 (P4), skips come from the same tree as the test's other facts.

**Out**: run-time filters (`--filter`, `runsettings`, `[Trait("Category", "Slow")]` excluded by a CI filter: §16), and tests skipped by data built in code (`new TestCaseData(…).Ignore("…")`, xUnit v3 `TheoryDataRow { Skip = "…" }`).

## 4. Skip table

### 4.1 File

One JSON file embedded in `Xping.Analyzers.CSharp` (`Skips/skips.json`), loaded once and validated (§4.5). Its top level has `rows` and `versions`, each framework's major versions the rows are read from (§5; JSON has no comments, so this is the file's header). Data, not code, as Spec 013 §5.1 and Spec 014 §4.1: a reviewer checks a row without reading C#. No user configuration (Spec 005 §6.7).

```json
{
  "rows": [
    { "id": "xunit:Fact.Skip", "how": "attribute", "kind": "namedArgument", "framework": "xunit",
      "attributes": ["test"], "member": "Skip", "value": "reason", "none": ["null", "empty"] },
    { "id": "xunit:Fact.SkipWhen", "kind": "namedArgument", "framework": "xunit",
      "attributes": ["test"], "member": "SkipWhen", "value": "makesConditional", "modifies": ["Skip"] },
    { "id": "xunit:InlineData.Skip", "how": "attribute", "kind": "namedArgument", "framework": "xunit",
      "attributes": ["InlineData", "MemberData", "ClassData"], "scope": "cases",
      "member": "Skip", "value": "reason", "none": ["null", "empty"] },
    { "id": "nunit:Ignore", "how": "attribute", "kind": "attribute", "framework": "nunit",
      "member": "Ignore", "on": ["method", "class"],
      "params": [{ "names": ["reason"], "value": "reason" }],
      "properties": [{ "name": "Until", "value": "makesConditional" }] },
    { "id": "xunit:Assert.SkipWhen", "how": "runtime", "kind": "staticCall", "framework": "xunit",
      "member": "Assert.SkipWhen", "throws": ["SkipException"],
      "params": [{ "names": ["condition"], "value": "skipWhenTrue" }, { "names": ["reason"], "value": "reason" }] },
    { "id": "nunit:IgnoreException", "how": "runtime", "kind": "throw", "framework": "nunit",
      "member": "IgnoreException",
      "throws": ["IgnoreException", "ResultStateException"],
      "params": [{ "names": ["message"], "value": "reason" }, { "names": ["inner"], "value": "ignored", "optional": true }] }
  ]
}
```

### 4.2 Row fields

| Field | Meaning |
|---|---|
| `id` | Unique. Not written to the facts (Spec 003's `skip` has no matcher); the coverage test (§14) reports rows by it. |
| `how` | Spec 003 §3.7's `how` (`attribute`, `explicit`, `runtime`, `inconclusive`), written to the fact. Absent on a **modifier** row: it changes the skip that the rows named in `modifies` give on the same attribute, and gives nothing alone. |
| `modifies` | On a modifier row: the `member`s of the `namedArgument` rows whose skip it changes (`SkipWhen` modifies `Skip`; NUnit `TestCase.Until` and `Reason` modify `Ignore`, `IgnoreReason` and `Explicit`). Properties of an `attribute` row (`Ignore(…, Until = …)`) change that row's own skip and need no `modifies`. |
| `throws` | On a `staticCall` or `throw` row: the exception type names (type name, Spec 013 §2) a `catch` can catch the skip by, besides `Exception` and a typeless clause: the thrown type and its bases below `Exception` (`IgnoreException`, `ResultStateException`). §7 reads it. |
| `kind` | `attribute` (an attribute named `member`), `namedArgument` (the named argument `member` on an attribute listed in `attributes`), `staticCall` (`T.M(…)`, `T` by type name), `throw` (`throw new T(…)` with `member` `T`, or `throw T.M(…)` with `member` `T.M`, as a statement or a throw expression; the same syntax not thrown gives nothing). |
| `framework` | The test's framework (Spec 012 §4.3) the row applies to. Required: every row is framework-specific. |
| `attributes` | For `namedArgument`: attribute names (Spec 012 §2). `"test"` stands for every test attribute of the row's framework (Spec 012 §4.2). |
| `on` | For `attribute` and `namedArgument`: `method`, `class` or both. Default `method`. |
| `scope` | `test` (default) or `cases` (§8.2). |
| `conditional` | `true` when every match is conditional (`[Platform]`, MSTest's `[OSCondition]`). |
| `params` | Positional and named constructor or call arguments, in declaration order: `names`, `value` (below), `optional`, `params` (`true` for a `params` array: takes every remaining positional argument, zero or more), `accepts` (argument classes of Spec 013 §5.3; default all). |
| `properties` | Named property arguments on an attribute: `name`, `value`. A named argument the row doesn't list is ignored. |
| `value` | What the argument means. On a `namedArgument` row, it is the row's own field (the argument is `member`). See §4.3. |
| `none` | For a `reason` value: folded values that mean "not skipped" for this API: `null`, `empty` (`""`). Absent: every value skips. |

### 4.3 Values

| `value` | The argument … |
|---|---|
| `reason` | is the reason (§6). The row gives a skip unless the argument folds to a value in `none`. On a row with `none`, a **bare name or member access that doesn't fold** (a constant from another file) gives **no skip**, as for `flag`: it may be the `null` that means "run" (`Skip = TestConstants.SkipIntegration`). Other unfolded arguments can't be null or empty (`nameof(…)`, an interpolation, a `+` with a non-empty literal): they skip, `reason` absent. On a row without `none`, every value skips; an unfolded one leaves `reason` absent. |
| `reasonOnly` | is the reason, but gives no skip alone (NUnit `TestCase.Reason`, which explains an `Explicit`). |
| `flag` | is a `bool`. The row gives a skip when it folds to `true` (a literal, or a same-file constant by Spec 014 §5.2's lookup). Anything else gives nothing: an attribute argument is a compile-time constant, so a value from another file is the only unknown, and a guess would be a false XP003. |
| `skipWhenTrue`, `skipWhenFalse` | is a condition. A literal `true` (`false` for `skipWhenFalse`) makes the skip unconditional; the other literal means no skip; anything else makes it conditional (§7). |
| `makesConditional` | makes the skip conditional when present and not the literal `null`. On a modifier row, alone it gives nothing. On a row with `how`, presence alone is a conditional skip (xUnit v3 `SkipExceptions`, NUnit `TestCase.ExcludePlatform`). |
| `ignored` | doesn't matter (a message format argument, an inner exception). |

### 4.4 Matching

An attribute, named argument, call or `throw` matches a row when its kind and member match, the test's framework is the row's, and its arguments bind to `params` as C# binds them: positional in order, then named by any of `names`. Every parameter that isn't `optional` or `params` must be bound; no argument may be left over. A `params` parameter (`Assert.Inconclusive(format, args)`) takes every remaining positional argument, zero or more. An argument binds to a parameter only when its class (Spec 013 §5.3) is in the parameter's `accepts`, so overloads with the same argument count are told apart by syntax (`Assume.That(c, "msg")` vs `Assume.That(x, Is.Not.Null)`). An `await` around a call and a `.ConfigureAwait(…)` after it are ignored.

On **one attribute**, every row with `how` that gives a skip is its own candidate, with its own `how`, reason and conditions (its `properties` included). A modifier row applies only to the candidates of the rows it `modifies`: it makes them conditional (`makesConditional`) or gives them a reason when they have none (`reasonOnly`). A modifier whose targets gave no skip does nothing. §8.1 then picks among the candidates, so `[Fact(Skip = "flaky", SkipExceptions = …)]` is an unconditional skip, and `[Fact(Explicit = true, SkipWhen = …)]` is an unconditional explicit one. A call or `throw` matches at most one row (§4.5 rule).

A call that matches no row gives nothing. There is no "unrecognized skip": a missed skip costs one XP003 finding, a guessed one costs a false one.

### 4.5 Validation

The loader refuses the table (a test failure, never a user error) when: a field, `kind`, `how`, `scope`, `on` or `value` is unknown; two rows share an `id`; a row has no `framework`; a `namedArgument` row has no `attributes` or has `params`; an `attribute` row has no `member`; `none` is set on a value other than `reason`; a `namedArgument` row with `how` has a `reasonOnly` or `ignored` value (it could never give a skip); a modifier row is not a `namedArgument` row (an `attribute`, `staticCall` or `throw` row has `how`), or has no `modifies`, or names a `member` no `namedArgument` row of its framework has; a row with `how` has `modifies`; a `staticCall` or `throw` row has no `throws`, has `attributes`, `value` or `properties`, or is read `on` a class; an `attribute` row has `attributes`, `value` or `throws`; two `staticCall` or `throw` rows with the same `member` and `framework` can bind the same call: their argument-count ranges (required parameters to all parameters, unbounded with `params`) overlap, and at every position both can bind, their `accepts` overlap.

## 5. Patterns

The tables below are the content `skips.json` must cover. Each framework's current major versions are named in the file's header. The fixtures (§13) pin each behaviour.

### 5.1 xUnit (`xunit`, v2 and v3; Xunit.SkippableFact)

| Syntax | `how` | Notes |
|---|---|---|
| `Skip = r` on a test attribute (`[Fact]`, `[Theory]` and every xUnit attribute of Spec 012 §4.2) | attribute | `none: null, empty`. xUnit v2 skips only on a non-empty reason; v3's documentation names only `null`. Treating `""` as no skip in v3 is provisional: it can only miss a skip, never invent one. |
| `SkipWhen = …`, `SkipUnless = …` on the same attribute | modifier | Makes `Skip` conditional. Alone, nothing: v3 needs `Skip` for the reason. `SkipType` is ignored. |
| `SkipExceptions = …` on a test attribute | attribute | `makesConditional` with `how`: listed exceptions skip the test instead of failing it (v3). No reason. |
| `Explicit = true` on a test attribute | explicit | v3. `flag`. |
| `Skip = r`, `Explicit = true`, `SkipWhen`, `SkipUnless` on `InlineData`, `MemberData`, `ClassData` | attribute, explicit, modifiers | `scope: cases`. |
| `Assert.Skip(r)` | runtime | v3. |
| `Assert.SkipWhen(c, r)`, `Assert.SkipUnless(c, r)` | runtime | `skipWhenTrue`, `skipWhenFalse`. |
| `Skip.If(c)`, `Skip.If(c, r)`, `Skip.IfNot(c)`, `Skip.IfNot(c, r)` | runtime | Xunit.SkippableFact. `skipWhenTrue`, `skipWhenFalse`. |
| `throw new SkipException(r)`, `throw SkipException.ForSkip(r)` | runtime | Xunit.SkippableFact's and v3's; both `throw` rows. |

### 5.2 NUnit (`nunit`, v3 and v4)

| Syntax | `how` | Notes |
|---|---|---|
| `[Ignore(r)]` on the method or class | attribute | `Until = …` is `makesConditional`: no clock is read (AGENTS.md, deterministic), so a dated ignore is conditional. |
| `[Explicit]`, `[Explicit(r)]` on the method or class | explicit | |
| `[Platform(…)]` on the method or class | attribute | `conditional: true`. `Reason = r` is the reason. |
| `[TestFixture(…, Ignore = r)]`, `IgnoreReason = r`, `Explicit = true`, `Reason = r` on the class | attribute, explicit | `on: class`. With more than one `[TestFixture]` on the class, a skip on one skips only that fixture's instance: a case skip (§8.2). This count rule is code in `SkipExtractor`, not a row field. |
| `[TestCase(…, Ignore = r)]`, `IgnoreReason = r`, `Explicit = true`, `Reason = r` (`reasonOnly`), `Until = …` (modifier), `IncludePlatform = …`, `ExcludePlatform = …` (`makesConditional` with `how: attribute`) | attribute, explicit | `scope: cases`. |
| `Assert.Ignore()`, `Assert.Ignore(r)`, `throw new IgnoreException(r)` | runtime | |
| `Assert.Inconclusive()`, `Assert.Inconclusive(r)`, `throw new InconclusiveException(r)` | inconclusive | |
| `Assume.That(c)`, `Assume.That(c, message…)` | inconclusive | `skipWhenFalse` on `c`: an assumption that fails makes the test inconclusive. The message accepts `string` only, and is the reason. |
| `Assume.That(actual, constraint, …)` | inconclusive | The constraint accepts `constraint` only (Spec 013 §5.3). Always conditional: the constraint isn't evaluated. No reason (the message is about the constraint). |

### 5.3 MSTest (`mstest`, v3 and v4)

| Syntax | `how` | Notes |
|---|---|---|
| `[Ignore]`, `[Ignore(r)]` on the method or class; `IgnoreMessage = r` | attribute | |
| `[OSCondition(…)]`, `[CICondition(…)]`, `[ArchitectureCondition(…)]`, `[ExecutableCondition(…)]`, `[MemberCondition(…)]` on the method or class | attribute | `conditional: true`; `IgnoreMessage = r` is the reason. MSTest 3.10+ and 4. |
| `[DataRow(…, IgnoreMessage = r)]`, `[DynamicData(…, IgnoreMessage = r)]` | attribute | `scope: cases`. `IgnoreMessage` is a `reason` with `none: null`: setting it is what ignores the row. |
| `Assert.Inconclusive()`, `Assert.Inconclusive(r)`, `Assert.Inconclusive(r, args)`, `throw new AssertInconclusiveException(r)` | inconclusive | |

## 6. Reasons

`reason` is the argument's **decoded string value** (Spec 003 §3.7: verbatim, untrimmed, the language's quoting undone):

- a string literal (regular, verbatim, raw, or interpolated without holes), escapes decoded;
- `+` of such literals, joined;
- a name that Spec 014 §5.2's lookup folds, unchanged (locals never written again, `const` and `readonly` fields, get-only properties), when the value it reaches is one of the above.

Anything else (an interpolation with holes, `nameof`, a constant from another file, a resource lookup) leaves `reason` absent; the skip stays, except on a row with `none` (§4.3). `""` is no reason (Spec 003 §2: never `""` as a placeholder), so it is absent too, unless the row's `none` says `""` means no skip at all. `null` folds to `null` for `none`; it is never a reason.

A format string (`Assert.Inconclusive("down: {0}", host)`) is the reason as written; its arguments are `ignored`.

## 7. Conditional

A skip is `conditional: true` when any of these holds:

1. The row says so (`conditional: true`), or a `makesConditional` argument of the row itself, or of a modifier that `modifies` it, is present (§4.3).
2. A `skipWhenTrue` or `skipWhenFalse` argument isn't a literal `true` or `false` (§4.3).
3. A call or `throw` is not **reached on every run** of the body: one of its ancestors, up to the body (the block or the `=>` expression of the test, helper or local function), is anything other than a block, the `=>` clause itself, the `try` block or `finally` block of a `try` statement, a `using`, `lock`, `fixed`, `checked`, `unchecked`, `unsafe` or labeled statement, an expression statement, a `throw` statement, an `await` around the call, or a `.ConfigureAwait(…)` on it. So `if`, `else`, `switch`, loops, `catch` clauses, lambdas, anonymous methods, local functions, `?:`, `&&`, `||`, `??` and call arguments all make it conditional.

   A `try` block counts as reached only when no `catch` clause of that `try` can catch the skip: a clause with no type, of type `Exception` (any spelling), or of a type in the row's `throws` (§4.2). Such a clause without a `when` filter and without a `throw` in it swallows the skip: **no skip** (the test runs). Any other clause that can catch it makes the skip conditional. Clauses are read in order, up to and including the first one without a `when` filter that can catch the skip: C# hands the exception to the first matching clause only, so the clauses after it see neither the skip nor its rethrow (`catch (IgnoreException) { throw; } catch (Exception) { }` is conditional, not swallowed). This mirrors Spec 013 §11.3.
4. For a helper's skip (§9): rule 3 applies in full at the call site and inside the helper. A swallowing `catch` at either place means no skip (`try { SkipIfDown(); } catch (Exception) { }`); otherwise, any condition at either place makes it conditional. An `async` helper throws into the Task it returns, never at its call site, so an `async void` helper, or an `async` helper whose Task is dropped (the call, in parentheses or with `.ConfigureAwait(…)`, is a statement of its own, `_ = …`, or the whole `=>` body of a `void` or `async` test), means no skip (`IgnoreSandboxAsync();`, `public void T() => IgnoreSandboxAsync();`). A plain `Task`-returning `=>` body (`public Task T() => IgnoreSandboxAsync();`) hands the Task to the runner, so the skip stands.

A `skipWhen…` literal is read after helper substitution, so `SkipOn(true)` around `Skip.If(flag, …)` reads as an unconditional skip.

Code after the skip, statements that return before it, and exceptions thrown before it are not considered.

## 8. One skip per test

### 8.1 Picking

Spec 003 has one `skip` per test. When a test has several candidates, the analyzer writes one, in this order:

1. whole-test, unconditional;
2. whole-test, conditional;
3. case skips, unconditional before conditional.

Within a group, the earliest in source order wins: a class attribute before the test's attributes, attributes before the body, a helper's skip at its call site's position. So XP003 sees "skipped" whenever any unconditional skip exists, and a second skip added next to one that was already there changes nothing.

### 8.2 Case skips

A case skip sets the new optional flag `cases: true` on the fact (Spec 003 §3.7, updated). `how`, `conditional` and `reason` come from the data attribute as usual; its span is that attribute. It is written only when no whole-test skip applies. Which or how many cases are skipped is not recorded: a case's identity is Spec 002's job at run time, not a static fact.

## 9. Helpers

Same-file helpers are found and followed as Spec 013 §12.1–§12.2 says: one level, once per call site, the call's arguments substituted into the helper's syntax. A helper "holds something" (the parameter Spec 014 §10 added to the shared resolver) when it has a skip call or `throw` from the table. Its skip is a candidate of the calling test, with its span in the helper (as Specs 013 and 014). A helper this spec doesn't follow (deeper, overloaded, in another file) gives nothing.

As built, as Spec 014 §10 found: Spec 013's extractor follows every same-file helper a test calls directly with one candidate, whatever it holds, so the shared resolver needs no parameter. `SkipExtractor` reads the bodies of the helpers Spec 013 followed (its hook hands them over with each parameter's argument), one per call site. Substitution happens when a value is read: a reason folds a helper parameter as its call's argument in the caller's scope (Spec 014 §10's `FoldScope`), and a `skipWhen…` or `makesConditional` argument that names a parameter is read as the argument's syntax (a parameter the helper writes again, or one that can't be mapped, stays as written). §7 rule 4's reach is read twice: from the skip up to the helper's body, and from the call site up to the test's body. An `async` helper that isn't awaited gives nothing (§7 rule 4): an `async void` one, or one whose call drops the Task it returns.

## 10. Disabled tests

### 10.1 Facts

A disabled test (Spec 003 §3.8) has these fields, and no others:

| Field | Value |
|---|---|
| `name` | The declaring name (Spec 012 §5), built from the namespaces and containing types at the declaration's position in the file, plus the namespaces and types the fragment's run itself declares around it (a whole file commented out keeps its `namespace`). |
| `fingerprint` | Spec 012 §6 on the declaration (native markers and the attached comment block), so Spec 017 can pair it first by fingerprint. No XPD007 or XPD026: those are for live tests. |
| `span` | §11. |
| `disabled` | `{ how }`. |
| `suppressions` | Spec 012 §8.3 on the declaration, so `// xping:ignore XP003: moved to the integration suite` above a commented-out test applies. |
| `body` | Spec 012 §8.2 on the declaration, so a test commented out unchanged keeps its body hash. |

Not written: `framework`, `parameterized`, `concreteClasses`, `skip`, `assertions` and the other extracted lists. Spec 003 §2 writes an empty list as absent, so a disabled test's missing assertions look like "none": **only XP003 reads a disabled test**; every other rule ignores every disabled test, paired or not (a commented-out WIP test gets no XP008; Spec 003 §3.8, updated). The identity scan (Spec 012 §9) ignores disabled tests: they don't run, so no result needs their key.

A disabled declaration whose `name` equals a **live test's** `name` on the same side is not written: the live test is the test, and the old copy left in a comment or an `#if false` next to it is not a second one. Two disabled declarations with the same name are both written, like overloads.

### 10.2 Commented out (`commentedOut`)

**Where.** Only comments outside the `Span` of every member declaration other than a type or namespace declaration (methods, constructors, properties, fields, events, …), and outside every attribute list. Leading trivia counts as outside: Roslyn attaches a comment between two members to the next one's first token. So: between the members of a type, between the members of a namespace, at file level. Comments inside a method body are commented-out statements, not tests (Spec 013 sees what's left).

**Runs.** A run is a maximal sequence of lines that each hold only a `//` comment (leading whitespace allowed). A line whose comment starts with exactly three slashes (`///` not followed by `/`) ends a run: it is a doc comment, not commented code. `////` (a commented `//` line) is part of the run. Blank lines between two comment lines join the run (VS Code leaves blank lines uncommented). A `/* … */` comment that starts its line is a run of its own (a comment the parser reads, not a `/*` line inside a multi-line string, which is skipped); its delimiters, and whatever shares their lines outside the comment, become spaces.

**Not a live test's markers.** The lines of a kept commented-out member (below), from its first line (its own markers included) to its last, are that member's. Spec 012 §6.2's attached-block walk for a live declaration below stops at the member's last line, not at the end of the run, so the live test's own markers between the two stay its own. Otherwise `// xping:ignore XP003: …` kept above a commented-out test directly above a live one would suppress the live one too (Spec 012 §6.2 updated).

**Text.** Each `//` line loses its first `//` (written as two spaces, so columns map back unchanged), except a line whose comment `FingerprintMarkers.ParseComment` or `InlineSuppressions.Parse` reads as a marker: it stays a comment, so a marker above the commented test stays attached to it (Spec 012 §6.2's rules apply to the result). A line that was `// // xping:ignore …` becomes `// xping:ignore …` and attaches the same way. A block comment loses `/*` and `*/`. Positions map back to the file line by line.

**Fragments.** Runs are read only when their text holds a test attribute name of Spec 012 §4.2 as the last dotted segment of a name after a `[` or `,` and optional whitespace (`[Fact`, `[ Xunit.Fact`, `, Test`; an ordinal text search), so license headers and prose cost nothing. In such a run, an attempt starts at each line whose text (trimmed) is a kept marker comment or begins with `[` or a C# modifier or type keyword (`public`, `private`, `internal`, `protected`, `static`, `async`, `abstract`, `sealed`, `partial`, `class`, `record`, `void`). A line that begins with `namespace` is not parsed as a member: it sets the namespace (block or file-scoped) for the attempts after it in that run, as in a file. From there the analyzer parses **one member declaration** with Spec 012 §3.1's options (P4 for any `#if` inside it) and keeps it when it parses **without error diagnostics**. After a kept member, the next attempt starts at the first start line after it; after a failed one, at the next start line. Prose lines (`// TODO: re-enable after #123`) are never a start, so they are skipped, not fatal, and a marker line starts the attempt so it stays in the member's attached block. In an attempt that starts at a marker, the prose lines between the markers and the member's first start line stay comments, so the markers stay attached across them as for a live test (Spec 012 §6.2).

A kept member that is a method with a test attribute (Spec 012 §4.2), in a class (Spec 012 §4.1: the declaration's position or a type in the fragment), is a disabled test. A kept member that is a type declaration gives one disabled test per test method in it (a whole test class commented out).

**Not disabled**: a run that holds only `// [Fact]` above a live method (the method is the question: §10.4); a member that doesn't parse cleanly (a half-commented test is unknown; it reads as deleted, which XP003 also reports); a method outside any class.

### 10.3 Compiled out (`preprocessor`)

**Constant-false regions.** For each branch of each `#if` group, its condition is: `C` for `#if C`, `C ∧ ¬(earlier conditions)` for `#elif C`, `¬(earlier conditions)` for `#else`, all conjoined with the conditions of the branches it is nested in. The branch is **constant-false** when the condition is false for every assignment of the symbols it names (`true` and `false` are literals). Evaluated by enumeration up to 12 distinct symbols; with more, the branch is not treated as constant-false (when it is inactive in both P4 trees, it is a lost region, Spec 012 §3.2). So `#if false`, `#if A && !A`, a branch nested in one of those, and the `#else` of `#if true` are constant-false; `#if DISABLED` is not.

**Fragments.** Only the **outermost** constant-false branches are regions: a branch nested in one is read as part of it, so its tests aren't written twice. A region's text, from the line after its directive to the line before the next directive of its group (nested directives included), is parsed as a sequence of type members (the body of a class written around it) with Spec 012 §3.1's options and P4 for nested `#if`s. If it has no error diagnostics and the class it was written into ends where the region does, every test method in it (and in types declared in it) is a disabled test. A region that doesn't parse as members (it starts or ends inside a method) gives nothing.

A marker comment above the `#if` line is not attached: Spec 012 §6.2 stops at a directive. A suppression for a compiled-out test goes inside the region, above it.

Spec 009 kept P4 (§11.5 there), so a region under a symbol no configuration defines (`#if DISABLED`) is live, not compiled out. Such symbols guard at most 0.07 % of tests in its five repos.

### 10.4 Attribute removed (`attributeRemoved`)

A method on the **new side** is a disabled test when all hold:

- the old side was analyzed and had a live test with the same declaring `name`;
- on the new side, no live test has that name, and exactly one method declaration in a class has it (overloads: none, the old test may have become any of them);
- no identifier equal to the method's simple name appears in the new side outside its own declaration (an invocation `M(…)`, `this.M(…)`, `x.M(…)`, a method group, `nameof(M)`). A former test now called by another test is a helper, not a disabled test.

For MSTest, a test whose class had `[TestClass]` (or `[STATestClass]`) in this file on the old side and has none on any part in this file on the new side, that is not `abstract`, whose old side had a live test with the same `name`, and from which no class in this file with a marker derives (Spec 012 §7.2: a base needs no marker), is also `attributeRemoved`: MSTest runs no test in a class without the marker. It is written as disabled instead of live.

"Old side" is the pair's old text, so a renamed file compares with its old path (Spec 011). An added file has no `attributeRemoved` tests.

## 11. Spans and order

| Fact | Span |
|---|---|
| attribute skip (whole test, case, class) | The attribute without `[]` (`Fact(Skip = "flaky")`, `Ignore("reason")`), as Spec 003's fixtures use. A `namedArgument` skip spans its whole attribute too, not the argument. |
| runtime skip | The invocation without `await` and `;` (`Assert.Ignore("sandbox down")`); for `throw`, the `throw` expression or statement without `;`. A helper's skip keeps its span in the helper. |
| `commentedOut` | From the start of the `//` of the line where the declaration's span (Spec 012 §8.1: first attribute or attached marker) starts, to one past the declaration's last character, mapped back. In a block comment, from the declaration's first character. |
| `preprocessor`, `attributeRemoved` | Spec 012 §8.1's span of the declaration. |

Tests, live and disabled, are ordered as Spec 012 §8.4 says.

## 12. Spec 003's facts (`samples/facts/`)

Golden output for the fields this spec owns: for every C# fixture side, the analyzer's `skip` of every live test, and every field of every disabled test, equal the fixture's. The hand-written facts already match this spec: `problem2-hollowed` (`Fact(Skip = "flaky")`, the whole attribute), `catalog/SkipTests` (`Ignore`, `Explicit` in a shared attribute list, `Assert.Ignore` under an `if` as conditional, a lone `Assert.Inconclusive`), `disabled` (a `//` run with `//` blank lines, `#if false`, `[Fact]` removed). One addition: `catalog/SkipTests` gains a `[TestCase(…, Ignore = "…")]` test, so `TheFixturesUseEveryField` covers `cases` (§15).

## 13. Fixtures (`samples/skips/`)

One folder per case with `old.cs`, `new.cs` and `expected.json`: for each side, each live test's `name` and `skip`, and every disabled test in full, in Spec 003's JSON form and canonical order. The pair shows the running form (old) next to the skipped or disabled form (new), so each folder is also an XP003 input. The expected files are generated by an explicit test (`RegenerateSkipFixtures`, run by hand) and reviewed line by line in the PR.

| Folder | Shows |
|---|---|
| `xunit` | `Skip` on `Fact` and `Theory`; `Skip = ""` and `null` (nothing); a same-file `const` reason, a concatenation, an interpolation with a hole and `nameof(…)` (skipped, reason absent); a bare name from another file (`Skip = TestConstants.Off`: nothing); `SkipWhen`, `SkipUnless` with `Skip` (conditional) and alone (nothing); `SkipExceptions`; `Explicit = true` and `false`; `Assert.Skip`; `Assert.SkipWhen(true, …)`, `(false, …)`, `(cond, …)`; `SkipUnless`; `Skip.If`, `Skip.IfNot`; `throw new SkipException(…)`, `throw SkipException.ForSkip(…)`; `SkipException.ForSkip(…)` stored in a local and thrown later (nothing: only a `throw` of the expression itself matches); a `[Fact(Skip = …, SkipExceptions = …)]` (unconditional). |
| `nunit` | `Ignore` on the method and the class; `Ignore(…, Until = …)`; `Explicit`, `Explicit(r)`, class `Explicit`; `Platform` with `Reason`; `TestFixture(Ignore = …)` with one and with two fixtures; `Assert.Ignore`, `Assert.Inconclusive`, `throw new IgnoreException`, `InconclusiveException`; `Assume.That(cond)`, `Assume.That(cond, "msg")`, `Assume.That(false)`, `Assume.That(x, Is.Not.Null)`; `TestFixture` with `IgnoreReason`, `Explicit` and `Reason`; `Assert.Ignore()` and `Assert.Inconclusive()` without a reason; `try { Assert.Ignore(…); } catch (IgnoreException) { }` (no skip). |
| `mstest` | `Ignore`, `Ignore(r)`, `Ignore(IgnoreMessage = r)`, class `Ignore`; `OSCondition`, `CICondition`, `ArchitectureCondition`, `ExecutableCondition`, `MemberCondition` with and without `IgnoreMessage`; a `[TestClass]` removed from a base whose same-file derived class keeps one (live); `Assert.Inconclusive` with a format string; `throw new AssertInconclusiveException`. |
| `case-skips` | `InlineData`, `MemberData`, `ClassData` with `Skip`; v3 `InlineData(Explicit = true)`, `InlineData(Skip = …, SkipWhen = …)` and `SkipUnless`; `TestCase` with `Ignore`, `IgnoreReason`, `Explicit` with `Reason`, `Until`, `ExcludePlatform`; `DataRow` and `DynamicData` with `IgnoreMessage`; a whole-test skip next to a case skip (the whole-test one wins). |
| `reach` | Runtime skips at the top of the body, in a `try` block, `finally`, `using`; under `if`, `else`, `switch`, a loop, `catch`, a lambda, a local function, `?:`, `&&` (each conditional); a same-file helper with a top-level skip, one with a skip under `if`, a helper call under `if`, a literal argument substituted into `Skip.If(flag, …)`; a helper call in `try { … } catch (Exception) { }` (no skip); `await SkipAsync().ConfigureAwait(false)` (unconditional); a nested helper (nothing); an expression-bodied test `=> Assert.Ignore(…)` (unconditional); `try { Assert.Ignore(…); } catch (Exception) { }` (no skip), the same with a `when` filter (conditional). |
| `precedence` | A class `[Ignore]` and a method `[Explicit]` (the class one); a conditional attribute and an unconditional runtime skip (the runtime one); two runtime skips. |
| `not-skips` | `Assert.Pass`; `[Trait("Category", "Slow")]`, `[Category("Slow")]`, `[TestCategory("Slow")]`; an NUnit `[Ignore]` in an xUnit test (wrong framework); `Assert.Ignore` in `[SetUp]` and `Skip.If` in a constructor; a same-file method named `Skip`. |
| `commented-out` | A `//` run with blank lines in it (VS Code), with `//` on blank lines, with a `// TODO` line above, with an `xping:ignore` marker above, with a `// // xping:fp` inside; a `/* */` block; a whole commented class; a whole commented file with its `namespace`; `// [Xunit.Fact]` and `//// xping:fp …`; a `///` doc comment above; a commented copy next to a live test of the same name (not written); a half-commented test (nothing); commented statements inside a body (nothing); only `// [Fact]` above a live method; a commented test with an `xping:ignore` marker directly above a live test (the live test keeps no suppression). |
| `preprocessor` | `#if false`; `#if A && !A`; `#if false` with a nested `#if X` (one disabled test, not two); the `#else` of `#if true`; `#if DISABLED` (live under P4); a middle `#elif` (lost); a region that starts inside a method (nothing); a marker above the `#if` (not attached) and inside it (attached). |
| `attribute-removed` | `[Fact]` removed; `[Fact]` replaced by `[IntegrationFact]` (attributeRemoved: the custom attribute is unknown, §17); a former test now called by another test (nothing); overloads (nothing); `[TestClass]` removed (every test of the class). A renamed file and an added file (nothing) need a pair status a folder doesn't have: `ARemovedAttributeNeedsTheOldTest` covers them. |

## 14. Tests (`Xping.Analyzers.CSharp.Tests`)

- `EverySkipFixtureMatchesItsExpectedFile` (§13) / `EverySkipFolderTheSpecListsExists`
- `TheAnalyzerReproducesTheSkipAndDisabledPartOfEveryFactsFixture` (§12)
- `TheProblem2SkipKeepsItsFlakyReason`: `Fact(Skip = "flaky")` reads `reason: "flaky"`, so XP003's claim check has its input.
- `EverySkipRowIsUsedByAFixture`: the extractor reports the rows it matched (an internal hook); over all §13 sources, every row is used at least once.
- `TheSkipTableLoadsAndValidates` / `AnInvalidSkipTableIsRefused` (one in-test table per §4.5 rule)
- `AnEmptyXunitSkipIsNotASkip` / `AFlagOnlyCountsWhenTrue` / `AModifierAloneIsNothing`
- `ReasonsAreDecodedVerbatim` / `AReasonFromAnotherFileIsAbsentButTheSkipStays`
- `ASkipUnderABranchIsConditional` / `ASkipInATryBlockIsNot` / `ASwallowedSkipIsNoSkip` / `AnExpressionBodiedSkipIsUnconditional` / `AssumeOverloadsAreToldApartByArgumentClass` / `ALiteralConditionDecides` / `ADatedIgnoreIsConditional`
- `AWholeTestSkipWinsOverACaseSkip` / `AnUnconditionalSkipWinsOverAConditionalOne`
- `AClassSkipAppliesToTheTestsItDeclares`
- `AHelperSkipIsConditionalWhenItsCallIs`
- `ACommentedOutTestKeepsItsBodyHashAndFingerprint` / `AProseLineAboveACommentedTestIsSkipped` / `AMarkerAboveACommentedTestStaysAttached` / `AHalfCommentedTestIsNothing` / `ACommentedCopyOfALiveTestIsNotWritten`
- `OnlyConstantFalseRegionsAreCompiledOut` / `ANestedConstantFalseBranchIsReadOnce` / `MoreThanTwelveSymbolsIsNotConstantFalse`
- `ARemovedAttributeNeedsTheOldTest` / `ACalledMethodIsAHelperNotADisabledTest` / `ARemovedTestClassDisablesItsTests`
- `TheSameTextGivesTheSameFacts` (determinism, byte for byte)

`Xping.Core.Tests`: the round-trip and `TheFixturesUseEveryField` tests cover `cases` once the catalog has it.

## 15. Code changes

| Where | Change |
|---|---|
| `Xping.Analyzers.CSharp/Skips/` | New: `skips.json` (§4, §5) as an embedded resource; `SkipPatterns` (load, validate, index); `SkipExtractor` (§3, §4.4, §6–§9, §11); `PreprocessorRegions` (§10.3: branch conditions, constant-false); `CommentFragments` (§10.2: comment runs and fragments, read by discovery so the attached-block walk can stop at them); `DeclarationScope` (§10.1: the namespaces and types at a position); `DisabledTests` (§10: compiled-out regions parsed, attribute removed, the disabled declarations). |
| `Xping.Analyzers.CSharp/Assertions/`, `Timeouts/` | Reuse: Spec 013's `HelperResolver` (§9) and Spec 014's name lookup (§6), moved out of `TimeValues` into `Timeouts/NameLookup` so Spec 014's time values and this spec's `Skips/ArgumentValues` (strings, `null`, `bool`) share it. Internal. |
| `Xping.Analyzers.CSharp/CSharpTestDiscovery` | Exposes the per-member discovery (test attribute, name, fingerprint, span, body, suppressions) for a fragment parsed at a given position, so §10 reuses Spec 012's code instead of copying it. Its attached-block walk (Spec 012 §6.2) stops at the last line of a commented-out member (§10.2), in the facts and the scan alike (§17, parse cost). |
| `Xping.Analyzers.CSharp/CSharpTestAnalyzer` | Fills `skip`; adds disabled tests; drops a disabled declaration with a live test's name (§10.1); its `TODO(spec)` narrows to the specs still open. |
| `Xping.Core/Facts/TestFacts.cs`, `FactsJson` | `SkipFact.Cases` (§8.2), written after `conditional`; `SkipHow.Explicit`'s doc names xUnit v3's `Explicit` too. |
| `samples/skips/`, `samples/README.md` | §13. |
| `samples/facts/catalog/SkipTests` | A case skip (§12). |
| `tests/Xping.Analyzers.CSharp.Tests` | §14. |

No new package. No new diagnostic: a fragment that doesn't parse is not a fact, and a broken table is a bug. No config key (Spec 005 §6.7). Spec 003's model gains one optional flag (`skip.cases`), which doesn't bump `factsVersion` (Spec 003 §5).

## 16. Decisions

| Question | Decision |
|---|---|
| Syntax or semantics | Syntax only, one file pair (Specs 003, 009, 013, 014). |
| Pattern catalogue | One reviewable JSON table (§4), as Specs 013 and 014. Reach (§7), swallowing catches, precedence (§8), NUnit's several-fixtures rule (§5.2) and disabled tests (§10) are code. |
| Category exclusion (`[Trait("Category", …)]` plus a CI filter) | Out of scope in v1, as the breakdown proposed: the attribute alone skips nothing, and the filter is pipeline config, which XP010 (Spec 086) reads. Noted in §17. |
| Case skips | In, as a skip with `cases: true` (§8.2), only when no whole-test skip applies. |
| Several skips on one test | One fact: unconditional whole-test first, then conditional, then cases; source order within (§8.1). |
| Conditional | By the row, by a non-literal condition, or by where a runtime skip sits (§7). A dated NUnit ignore is conditional: no clock. |
| Reasons | Decoded literals and same-file constants; otherwise absent, the skip kept (§6). |
| Unknown calls | Nothing. No "unrecognized skip" (§4.4). |
| Commented-out tests | Comment runs outside members, parsed member by member from attribute or keyword lines; clean parses only (§10.2). |
| Compiled-out tests | Constant-false branches only, by enumeration up to 12 symbols; P4 (§10.3, Spec 009). |
| Attribute removed | Needs the old test's name, one candidate method, and no reference to it; MSTest's `[TestClass]` removal counts (§10.4). |
| Disabled facts | Name, fingerprint, span, suppressions, body; only XP003 reads them; a copy next to a live test of the same name is dropped (§10.1). |
| Helpers | Spec 013's: same file, one level, arguments substituted (§9). |

## 17. Risks

- **Skips this spec can't see**: in `[SetUp]`, constructors, fixtures, base classes in other files, deeper helpers, data built in code, CI filters and `runsettings`. Such a test reads as live. A `[Trait]`/`[Category]` added together with an existing CI filter that excludes it skips the test silently; XP010 (Spec 086) sees filter changes, not this.
- **`#if SYMBOL` with a symbol nobody defines** reads as live under P4 (§10.3), so wrapping a test in `#if DISABLED` is missed. Spec 009 found at most 0.07 % of tests under such symbols, under its 1 % trigger for P2, so P4 stays (§11.5 there).
- **Early exits are not skips**: `return;` or `Assert.Pass()` before the assertions leaves them in the source; Spec 013 still counts them. A later spec could read unreachable assertions.
- **Other ways to stop a test running** are not read: making it `private` (xUnit v2 ignores non-public tests), making its class `abstract` with no concrete class, a custom test attribute (Spec 012 §4.2). Replacing `[Fact]` with an unknown custom attribute reads as `attributeRemoved`, a false XP003 when the custom attribute really runs it; Spec 012's risk (custom attributes) is the same root cause.
- **Commented-out code is parsed by heuristics** (§10.2): a commented test with an unusual first line (a `#region` marker, an attribute on the same line as a comment) is missed and reads as deleted. Both are XP003; only the wording differs.
- **Framework semantics** (xUnit v3's empty `Skip`, NUnit's `Until`, MSTest's condition attributes) are read from each framework's current source and documentation; the fixtures pin them. A framework that changes them changes a row.
- **`[TestClass]` moved to another partial part** of the same class in another file reads as removed (§10.4): a false XP003 for tests that still run. Rare; the analyzer sees one file pair.
- **`Skip.If` in a plain `[Fact]`** fails the test in xUnit v2 instead of skipping it. It still reads as a skip: harmless, since the test then fails in CI.
- **Parse cost**: comment runs and constant-false regions add parses beyond Spec 012's P4. In the changed files, the text pre-filter (§10.2) keeps it to runs that name a test attribute. The identity scan (Spec 012 §9) parses only runs that pass the pre-filter and end directly above a live declaration's attached block, since only those can cut a walk; that cost counts against Spec 012 §9.5's budget, and Spec 009's benchmark measures it. If it misses, the scan falls back to stopping the walk at such a run without parsing it.

## 18. Conflicts found while writing this spec

- **The breakdown's title said "Deletion".** Deletion is out of scope (Spec 017 sees it); what this spec reads is disabled tests. Renamed to "Skip & Disabled-Test Extraction"; breakdown updated.
- **Spec 003 had no way to say "only some cases are skipped".** `[InlineData(…, Skip = "flaky")]` is a common way to skip a flaky case. Added `skip.cases` (optional flag, no version bump); Spec 003 §2, §3.7 and §9 (`catalog`) updated.
- **Spec 003 didn't say which skip wins** when a test has several. §8.1; Spec 003 §3.7 points here.
- **A disabled test's missing assertions read as "none"** (Spec 003 §2 drops empty lists), so XP001 could report "assertions removed" next to XP003. Only XP003 reads a disabled test, paired or not; Spec 003 §3.8 and the breakdown's Spec 017 and 030 entries updated.
- **Spec 003 §3.8 didn't say which fields a disabled test has.** Fixed (§10.1): `fingerprint` and `suppressions` added to "usually name and body", so pairing by fingerprint and `xping:ignore XP003` work.
- **`attributeRemoved` missed MSTest's class marker**: removing `[TestClass]` stops every test in the class. Covered (§10.4); Spec 003 §3.8 updated.
- **Markers of a commented-out test leaked to the live test below it** through Spec 012 §6.2's attached-block walk, which reads every `//` line above a declaration. The walk now stops at the last line of a commented-out member (§10.2); Spec 012 §6.2 updated.
- **Dependencies.** The breakdown listed 003 and 012. Helpers reuse Spec 013's resolver and reasons reuse Spec 014's name lookup. Breakdown dependencies, complexity (S → M: disabled tests are half the work) and stream A updated.

## 19. Implementation phases

Built on `feat/spec-015-csharp-skips` off `main`, one branch per phase (`phase/spec-015-csharp-skips/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Spec 012 must be merged into `main` before phase 1 starts.

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Skips | `1-skips` | §3–§8, §11 (skips): the table and loader, attributes, named arguments, case skips, runtime calls in the body, reasons, reach, precedence, `SkipFact.Cases` with the catalog case skip (§12; `TheFixturesUseEveryField` needs it in the same PR); the `xunit`, `nunit`, `mstest`, `case-skips`, `precedence`, `not-skips` folders and the `reach` cases without helpers. | All skip tests but the helper ones. | — (Spec 012) |
| 2. Disabled tests | `2-disabled` | §10, §11 (disabled), §12: comment runs and fragments, constant-false regions, attribute removed; the `commented-out`, `preprocessor`, `attribute-removed` folders; the golden check. | Disabled tests, §12. | 1 |
| 3. Helpers | `3-helpers` | §9: helper skips through Spec 013's resolver; the helper cases of `reach`. | `AHelperSkipIsConditionalWhenItsCallIs`. | 1 (Spec 013 merged into `main`) |

If Spec 014's phase 1 is merged before phase 1 starts, phase 1 reuses its name lookup for reasons; otherwise phase 1 builds it and Spec 014 reuses it. `EverySkipFolderTheSpecListsExists` checks the folders of the phases merged so far, and `EverySkipRowIsUsedByAFixture` runs over the rows and folders that exist, so each phase is green on its own (as Spec 014 §18). Phase 2 carries the most risk: the comment heuristics decide whether a commented-out test reads as disabled or deleted, so review its fixtures as closely as the code.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
