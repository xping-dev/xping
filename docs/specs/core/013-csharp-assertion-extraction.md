---
spec: "013"
status: done
depends_on: ["003", "009", "012"]
---

# Spec 013: C# Assertion Extraction

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-013-c-assertion-extraction) (Q9, Q17). This file says exactly what to build.
> Contract: the `assertions` and `helperCalls` of Spec 003's facts for C# (§3.3 there), the per-library tables (§5, §6) and the level rules every language follows (§7). Project: `Xping.Analyzers.CSharp`. Internal: no public schema.
> [Spec 009 §11](../foundations/009-roslyn-performance-spike.md#11-decision-record)'s census keeps this spec syntax-only and per file (§4.4).

## 1. Summary

XP001 asks "does this test check less than before?". It needs every assertion in a test with its strength. This spec reads them from Roslyn syntax trees, with no compilation:

- which calls are assertions, and from which library (§4);
- the per-library tables that map a call to a level, a subject, numeric parameters and an expected value (§5, §6);
- the level rules that hold across libraries and languages (§7);
- how the subject is normalized (§8) and how `Assert.True(cond)` is read (§9);
- loops, containers and swallowed assertions (§11);
- helper methods in the same file, one level deep, and calls to helpers it can't see (§12).

Rules of thumb, as in Spec 003: **a fact the analyzer isn't sure of is absent, never guessed**. An unknown call on a known assertion API is an **unrecognized assertion**: it counts, but is never compared by level. And **matching is by name, never by type**: no compilation, no package references (AGENTS.md).

## 2. Conventions

As Spec 003 §2 and Spec 012 §2. Also:

| Term | Meaning |
|---|---|
| Library | One assertion API with its own table: `xunit`, `nunit`, `mstest`, `fluentassertions`, `shouldly`, `moq`, `nsubstitute`, `fakeiteasy`. |
| Entry point | The syntax that marks a call as belonging to a library: a static class (`Assert`), a chain start (`.Should()`), a name prefix (`.ShouldBe…`), a verification member (`.Verify(…)`). |
| Row | One line of a library table: a member, the role of each argument, a level. |
| Matcher | The row's ID, written into `assertion.matcher` (§5.4). |
| Type name | As Spec 012 §2's attribute name, without the `Attribute` rule: `global::`, alias qualifier and namespace dropped (`Xunit.Assert` → `Assert`). |
| Normalized text | The expression's tokens with trivia dropped, joined with nothing between them, except one space between two tokens that are both words (identifier, keyword or literal): `refund.State`, `sut.Pay(invoice)`, `await sut.CountAsync()`. |

## 3. Where assertions are looked for

- The test's body (Spec 012 §8.2), including lambdas, anonymous methods and local functions declared in it. An assertion in a local function counts once, where it is written, however often the function is called.
- The bodies of same-file helpers the test calls (§12), one level deep.
- **Not** in constructors, `[SetUp]`, `[TestInitialize]`, `IAsyncLifetime` methods, fixtures or `Dispose`: they are not part of one test, and a rule can't pair them.
- Under Spec 012 §3.2 (P4), assertions come from the same tree as the test's other facts. A helper is read from the tree the test is read from.
- A side that is `notAnalyzed` has no tests, so no assertions (Spec 003 §3.1).

## 4. Recognizing a call

### 4.1 Order

Each invocation (and each attribute on the test, for MSTest's `[ExpectedException]`) is checked in this order. The first step that applies decides.

1. **A local function of the test**: nothing. Its body is already part of the test (§3).
2. **A same-file helper** (§12.1): followed, or recorded as a helper call when it can't be followed.
3. **A row** of a library in play (§4.2) matches (§5.3): an assertion with that row's facts, or a container (§11.2), or nothing for a row marked `notAnAssertion`.
4. **An entry point** of a library in play matches but no row does, or more than one row does: an **unrecognized assertion** (§4.5).
5. **A library without rows** (§6.10) matches: an unrecognized assertion.
6. **A helper name** (§12.3): a `helperCalls` entry.
7. Anything else: nothing.

Step 2 comes first because C# binds a call to a method of the enclosing type before a `using static` import, and a same-file extension method named like a Shouldly one is the project's own.

### 4.2 Libraries in play

A table's `when` says when its rows apply to a test:

| Library | Applies when |
|---|---|
| `xunit`, `nunit`, `mstest` | The test's `framework` (Spec 012 §4.3) is that framework. A helper uses the framework of the test that calls it. |
| `fluentassertions`, `shouldly`, `fakeiteasy` | Always. Their entry points (`.Should()`, `.ShouldBe…`, `A.CallTo`) are distinctive. |
| `moq`, `nsubstitute` | The file has `using Moq;` or `using NSubstitute;` (also `global using`, and `using` of a sub-namespace). Their entry points (`.Verify(…)`, `.Received()`) are common method names on other types (`signature.Verify(data)`). |

FluentAssertions and AwesomeAssertions have the same API: one table, library `fluentassertions`, for both.

A Moq or NSubstitute call in a file whose `using` is global in another file is not in play. A Moq `Verify…` call then falls through to step 6 and becomes a helper call: the count is unknown (Spec 003 §3.3), which is safe. NSubstitute's `Received(…)` and `DidNotReceive()` start with no helper word: they are silent (§18).

### 4.3 Entry points

| Kind | Form | Libraries |
|---|---|---|
| Static class | `T.M(…)` with `T`'s type name (§2) in the table: `Assert`, `ClassicAssert`, `CollectionAssert`, `StringAssert`, `FileAssert`, `DirectoryAssert`, `Should` | xunit, nunit, mstest, shouldly (`Should.Throw`) |
| Chain | `<subject>.Should().M(…)`, then `.And.M(…)` links | fluentassertions |
| Name prefix | `<subject>.ShouldM(…)` | shouldly |
| Verification | `<mock>.Verify(…)`, `.VerifyGet`, `.VerifySet` (only with a lambda first argument, or no argument: `hasher.Verify(pw, hash)` is not Moq), `.VerifyAll()`, `.VerifyNoOtherCalls()`, static `Mock.Verify(…)`; `<sub>.Received(…).M(…)`, `.DidNotReceive()`, the `…WithAnyArgs` forms, `Received.InOrder(…)`; `A.CallTo(…)` / `A.CallToSet(…)` followed by a `MustHave…` or `MustNotHave…` link | moq, nsubstitute, fakeiteasy |
| Attribute | `[ExpectedException(typeof(T))]` on the test | mstest |

Shouldly's name prefix is the one entry point that can't tell its own members from a project's: `order.ShouldBeValid()` may be a custom extension declared elsewhere. So an unknown `Should…` member is **not** an unrecognized assertion: it falls through to step 6 and is a helper call (Should is a helper prefix, §12.3). Every other entry point with an unknown member is unrecognized (§4.5).

FakeItEasy's `A` is not a static entry point: `A.Fake<T>()`, `A.Dummy<T>()` and `A.CallTo(…).Returns(…)` are setup, not assertions. Only an `A.CallTo…` chain whose next link is `MustHave…` or `MustNotHave…` is a verification; an unknown `Must…` link there is unrecognized. FakeItEasy's argument filters may come before that link and are skipped: `WithAnyArguments`, `WhenArgumentsMatch`, `Where`, `WithReturnType`, `WithNonVoidReturnType`, `WithVoidReturnType`, and `A.CallToSet`'s `To(…)`.

**A recognized call owns its parts.** The invocations inside a matched assertion's own syntax are part of it and are not checked again by §4.1: the `.Should()` of a chain, the `A.CallTo(…)` before a `MustHave…`, the `Received(…)` before the verified member (and the verified member's call itself), a `Times.…` argument, an NUnit constraint expression, and the calls inside a mock verification's lambda arguments (`g => g.Send(It.IsAny<Price>())`, `Received.InOrder(() => …)`): they describe calls, they don't make them. Arguments that are code under test (`sut.Pay(x)` in a `throws` lambda, `calc.Calculate(order)` as a subject) are not parts: a helper call or assertion in them is read as usual.

### 4.4 `using static` and aliases

- `using static Xunit.Assert;` (any namespace, `global using static` too) in **this file** makes an unqualified `Equal(…)` a call through the static entry point `Assert`, when step 2 didn't take it and the imported library has a row (of any kind) for that name. An unqualified name no imported table lists (`SeedAsync()`, `CreateSut()`, inherited from a base in another file) is not routed: it goes on to steps 6–7. Two imported entry points that both have a row for the call make it unrecognized.
- `using XAssert = Xunit.Assert;` in this file makes `XAssert` the entry point `Assert`: an alias reads as its target's type name.
- Imports in other files (a `GlobalUsings.cs`, a project-level `<Using>`) are not seen: `IStaticAnalyzer` reads one file pair (Spec 003 §4). Such calls are silent. Spec 009's census found them rare (§11.4 there): bare assertions through an import from elsewhere at most 0.19 % of tests, Moq or NSubstitute imported from another file at most 0.06 %. The one common case, Shouldly from a csproj `<Using>` (88 % of AutoMapper's tests), is in play anyway (§4.2). So `SourceFilePair` doesn't gain global usings.

### 4.5 Unrecognized assertions

An unrecognized assertion is a fact with `span` and `text` only: no `matcher`, `level`, `subject`, `parameters` or `expected` (Spec 003 §3.3). It has a `site` when one applies. It comes from:

- an entry point member with no row (`Assert.Foo(…)`, `x.Should().BeSomethingNew()`, `mock.Verify(…)` with arguments no row takes);
- a call that more than one row matches (§5.3);
- a library without rows (§6.10);
- an NUnit constraint the constraint table doesn't know (§6.3).

A fluent chain gives one unrecognized fact for the unknown link; known links before it keep their facts. Links after it are not read: the unknown link's result type is unknown.

## 5. Tables

### 5.1 Files

One JSON file per library, embedded in `Xping.Analyzers.CSharp` (`Assertions/xunit.json`, …), loaded once and validated (§5.5). Data, not code, so a reviewer can check a level without reading C#, and Spec 065 can report precision per row (Q9). Rows are added in pull requests like code; there is no user configuration (Spec 005 §6.7).

```json
{
  "library": "xunit",
  "when": { "framework": "xunit" },
  "entryPoints": [{ "static": "Assert" }],
  "exceptions": ["XunitException"],
  "rows": [
    { "member": "Assert.Equal",
      "params": [{ "name": "expected", "role": "expected" }, { "name": "actual", "role": "subject" }],
      "level": "exact" },
    { "member": "Assert.Equal", "qualifier": "precision",
      "params": [{ "name": "expected", "role": "expected" }, { "name": "actual", "role": "subject" },
                 { "name": "precision", "role": "precision", "accepts": ["int", "other"] }],
      "level": "bounded" },
    { "member": "Assert.Single", "params": [{ "name": "collection", "role": "subject" }],
      "aspect": "count", "expected": "1", "level": "exact" },
    { "member": "Assert.All", "kind": "container", "perElement": true,
      "params": [{ "name": "collection", "role": "ignored" }, { "name": "action", "role": "body" }] },
    { "member": "Assert.Skip", "kind": "notAnAssertion", "params": [{ "name": "reason", "role": "ignored" }] }
  ]
}
```

### 5.2 Row fields

| Field | Meaning |
|---|---|
| `member` | What the call looks like, as the matcher writes it: `Assert.Equal`, `Should().BeApproximately`, `ShouldBe`, `Verify`, `Received`, `MustHaveHappened`, `ExpectedException`. |
| `qualifier` | Tells apart rows that share a `member`: one base row may have none, every other row has one. Part of the matcher (§5.4). |
| `typeArgs` | `none` (default: the call writes no type argument), `any` (written or inferred; the row ignores them: `Equal<T>`, `Raises<T>`), or `expected` (exactly one written, and it is the expected value: `Throws<T>`, `IsType<T>`). A generic member's rows are `any` or `expected`, so `Assert.Throws<T>(…)` can't also match the `typeof` row. |
| `params` | The parameters in declaration order: `name` (the library's parameter name, for named arguments), `role` (below), `accepts` (argument classes, §5.3; default all), `optional` (may be left out; only for `ignored` roles), `params` (`true` for a `params` array: takes the rest), `strict` (on a `lowerBound` or `upperBound`: `true` for `>`/`<`, absent for `>=`/`<=`; §7.2 rule 3 reads it). |
| `aspect` | `value` (default), `count`, `throws`, `calls` (Spec 003 §3.3). |
| `level` | `exact`, `bounded`, `shape`. No row is `trivial`: that comes from the subject (§7.3). Absent on a row whose level comes from a `condition`, `constraint` or `times` parameter. |
| `expected` | A constant expected value the call implies (`Single` → `1`, `Empty` → `0`, `Null` → `null`), written as source text and normalized like any other (§10.2). |
| `implied` | Numeric parameters the call implies without an argument: `[{ "role": "lowerBound", "value": 0, "strict": true }]` for `Positive`. `role` is a numeric role, `value` a number, `strict` only on a bound. They are added before the parameters read from arguments, so §7.2 rule 3 reads them. |
| `lambdaCalls` | On a row with a `lambda` parameter: the row matches only when that lambda's body calls one of these members (`["Excluding", "Including", "ExcludingMissingMembers"]`). A row of the same member without it matches only when the body calls none of them. |
| `kind` | `assertion` (default), `container` (§11.2), `notAnAssertion` (skips, `Assert.Pass`, `Assume`: Spec 015 reads those). A `container` with a `level` (`Assert.Collection`, `SatisfyRespectively`) is also an assertion; on the `count` aspect its expected value is the number of `body` arguments. |
| `perElement` | On a container: its body runs once per element, so assertions in it are `inLoop` (§11.1). |

Roles: `subject`, `condition` (§9), `expected`, `throws` (the code that should throw: a lambda, anonymous method or delegate local, §8.3), `calls` (the verified mock member, §8.4), `body` (a container's lambdas), the numeric roles of Spec 003 §3.3 (`tolerance`, `precision`, `exactCount`, `minCount`, `maxCount`, `lowerBound`, `upperBound`), `times` (Moq's `Times`, §6.7), `constraint` (NUnit, §6.3), `ignored` (messages, comparers, format arguments, options that don't change strength).

Library-level fields: `library`, `versions` (the major versions the rows cover, e.g. `["2", "3"]`: the header §6 asks for), `when` (§4.2; one of `{ "framework": "xunit" }`, `{ "always": true }`, `{ "using": "Moq" }`), `entryPoints` (§4.3: `{ "static": "Assert" }`, `{ "chain": "Should" }`, `{ "prefix": "Should" }`, `{ "attribute": "ExpectedException" }`, and for the mock libraries `{ "verification": "Verify" }` (Moq's `<mock>.Verify(…)`, one entry per verification member), `{ "received": "Received" }` (NSubstitute's `<sub>.Received(…).<member>`) and `{ "callTo": "A.CallTo" }` (FakeItEasy's `A.CallTo(…).<link>`, written `T.M`); a chain row's `member` is `Should().<link>`, a prefix row's the method name, a verification or received row's the verification member, a call-to row's the link's name (`MustHaveHappened`, `Then`), and the first parameter of each takes the receiver, as an extension method's `this` does: `subject`, `condition` or `throws` for the chain's or call's receiver, `calls` for a mock (or the call-to argument) that is the verified root, `ignored` where the receiver isn't the subject (`WithMessage`, a container, a Moq mock whose member comes from the lambda); an attribute entry point's arguments bind to that member's rows like a call's, with named property assignments such as `AllowDerivedTypes = true` left out), `exceptions` (the library's own assertion exception types, §11.3), and the sub-tables `constraints` (NUnit) and `times` (any library: Moq's `Times.…`, FakeItEasy's `Times.Exactly`/`OrMore`/`OrLess` with the count argument it qualifies).

A `times` sub-row is keyed by its path (`Times.Exactly`) and has a `level`; its parameters are counts or `ignored`. They bind to the `times` argument's own arguments when it is a call (`Times.Exactly(2)`); when it isn't (Moq's `Times.Once` method group, FakeItEasy's `Times.Exactly`), to the owning call's arguments of the parameters with the same name (`MustHaveHappened(2, Times.Exactly)`: the owning row's `numberOfTimes` is `ignored`, the sub-row's is the count). A sub-row's own ID uses the first member with a `times` parameter (`moq:Verify(Times.Exactly)`); a fact's matcher uses the member that read it (`moq:VerifyGet(Times.Exactly)`), as an NUnit constraint's forms do.

### 5.3 Matching a call to a row

A call matches a row when its member matches and its arguments bind to the row's parameters as C# binds them: positional arguments in order, then named arguments by `name`, a `params` parameter taking the rest. Every parameter that isn't `optional` or `params` must be bound. No argument may be left over. An `await` around the call, a `.ConfigureAwait(…)` after it and a `!` are ignored.

Overloads that differ only by a parameter's type (xUnit's `Equal` with `int precision`, `double tolerance` or a comparer) are told apart by the **argument class**:

| Class | Argument |
|---|---|
| `int` | An integer literal (decimal, hex or binary, any `u`/`l` suffix), with an optional `-` |
| `real` | A real literal, with an optional `-`: by the token's kind, as Roslyn parses it (its value is `float`, `double` or `decimal`), never by looking for letters, so `0x1F` and `0xFD` are `int` |
| `string` | A string literal, verbatim, raw or interpolated |
| `true`, `false` | The keyword |
| `lambda` | A lambda or anonymous method |
| `timeSpan` | `TimeSpan.<member>…` or `new TimeSpan(…)` |
| `constraint` | An expression that starts with `Is.`, `Has.`, `Does.`, `Throws.` or `Contains.` |
| `times` | An expression that starts with `Times.` |
| `creation` | Any other `new` expression |
| `other` | Anything else: a name, a member access, a call. Its type is unknown. |

A row's `accepts` lists the classes it takes; `other` is listed wherever the parameter's type could hold a value of unknown type. A **message** parameter (`message`, `userMessage`, `because`, `failMessage`) accepts only `string`, so `Assert.That(actual, Is.EqualTo(x))` and `Verify(expr, Times.Exactly(2))` don't also match the message rows. A **delegate-typed** parameter (a filter, an inspector, an action) accepts only `lambda`: a predicate passed as a variable is rare, and letting it accept `other` would make the common `Assert.Contains(item, items)` ambiguous with `Contains(items, filter)`. **When more than one row matches a call, it is unrecognized.** So `Assert.Equal(a, b, 2)` is `precision`, `Assert.Equal(a, b, 0.5)` is `tolerance`, `Assert.Equal(a, b, new OrdinalComparer())` is the comparer row, and `Assert.Equal(a, b, digits)` matches all three and is unrecognized. A named argument settles it only where the name is unique to one row (`tolerance:`, `comparer:`); `precision:` is shared with the `DateTime` row. A loosening flag set to `false` (`ignoreCase: false`) binds as `ignored` on the base row, so the call stays exact. Unrecognized is the safe answer: it counts, and is never compared.

### 5.4 Matcher IDs

`<library>:<member>`, plus `(<qualifier>)` when the row has one: `xunit:Assert.Equal`, `xunit:Assert.Equal(precision)`, `fluentassertions:Should().BeApproximately`. A sub-table row is the qualifier: `nunit:Assert.That(Is.EqualTo)`, `nunit:Assert.That(Is.EqualTo.Within)`, `moq:Verify(Times.Exactly)`. IDs are unique across all tables. Spec 065 reports XP001 precision per ID.

### 5.5 Validation

The loader refuses a table (a test failure, never a user error: the tables are embedded) when: a field or role is unknown; `versions` is not an array of major version numbers written as strings; two rows share a matcher ID; more than one row of a `member` has no `qualifier` (one base row may go without; every other row of that member needs one); a `kind: assertion` row has no `level` and no `condition`, `constraint` or `times` parameter (those take the level from §9, §6.3 or §6.7, and must not have one), or more than one parameter with a `subject`, `condition`, `throws` or `calls` role (none is allowed: `Assert.Fail`, `WithMessage`, `Raises` have no subject); a `container` has no `body`; `typeArgs: expected` is set on a row that also has an `expected` parameter; a chain, prefix, verification, received or call-to row has no parameter for the receiver; in a table with one of those entry points, a row belongs to none of its entry points; a `callTo` entry point is not `T.M`.

A `times` sub-table is refused when: no member has rows with a `times` parameter; a sub-row has a `qualifier`, or two share a path; a sub-row is not `kind: assertion`, has no `level`, is `trivial`, has `typeArgs` or an `expected` value, or a parameter that is neither a count nor `ignored`, `optional`, `params` or `strict`.

A `constraints` sub-table is refused when: no member, or more than one, has rows with a `constraint` parameter (that member owns the sub-table, so its rows' IDs are `nunit:Assert.That(<path>)`); a sub-row has a `qualifier` (the path is the key, and two sub-rows share one); a sub-row is not `kind: assertion`, is `trivial`, has a `subject`, `condition`, `throws`, `calls`, `body`, `constraint` or `times` parameter, or an `optional` or `params` parameter. A sub-row with no `level` is a condition row (`Is.True`, `Is.False`: §9 reads `actual`) and has no parameters, `expected`, `implied` or `typeArgs`.

## 6. Libraries

The tables below are the content the data files must cover, grouped. Each file lists every public assertion member of its library's current major version(s) (named in the file's header), as a row, a `notAnAssertion` row, or not at all (then unrecognized). Levels follow §7. "Negative" members (§7.2) are `shape`.

### 6.1 xUnit (`xunit`, v2 and v3)

| Members | Level | Notes |
|---|---|---|
| `Equal`, `StrictEqual`, `Equivalent`, `Same`, `Null` | exact | `Null`: expected `null`. `Equivalent(…, strict)` is exact either way. |
| `Equal` with `precision` (int) / `tolerance` (real) / `DateTime` precision (`timeSpan`) | bounded | The `timeSpan` form has no parameter (not a number). |
| `Equal` with `ignoreCase`, `ignoreLineEndingDifferences`, `ignoreWhiteSpaceDifferences`, `ignoreAllWhiteSpace` set to `true` | bounded | One row per flag. |
| `True`, `False` | §9 | Role `condition`. `Assert.True(false)` reads as `Fail` (§7.3). |
| `Empty`, `Single`, `Collection` | exact, count | Expected `0`, `1`, and the number of inspectors; `Collection`'s inspectors are a container `body` (§11.2). |
| `NotEmpty` | shape, count | |
| `Contains`, `StartsWith`, `EndsWith`, `Matches`, `Subset`, `Superset`, `ProperSubset`, `ProperSuperset`, `Single(collection, predicate)`, `Distinct` | bounded | |
| `InRange` | bounded | `lowerBound`, `upperBound`. |
| `NotEqual`, `NotStrictEqual`, `NotSame`, `NotNull`, `DoesNotContain`, `DoesNotMatch`, `NotInRange`, `IsNotType`, `IsNotAssignableFrom` | shape | |
| `IsType`, `IsAssignableFrom` | shape | Type argument is the expected value. |
| `Throws`, `ThrowsAsync`, `ThrowsAny`, `ThrowsAnyAsync` | exact, throws | Type argument is the expected value; `shape` for `Exception` (§7.2). Q9's `ThrowsAny<Exception>` is shape by that rule. |
| `Raises`, `RaisesAsync`, `RaisesAny`, `RaisesAnyAsync`, `PropertyChanged`, `PropertyChangedAsync` | exact | Subject absent (an event, not a value). |
| `Fail` | exact | No subject. |
| `All`, `AllAsync` | container, per element | |
| `Multiple` | container | |
| `Skip`, `SkipWhen`, `SkipUnless` | notAnAssertion | Spec 015. |

### 6.2 NUnit classic (`nunit`, v3 and v4)

`Assert.*` (v3) and `ClassicAssert.*` (v4) each have their own rows, with the same levels (`nunit:Assert.AreEqual`, `nunit:ClassicAssert.AreEqual`), so every ID is one row.

| Members | Level | Notes |
|---|---|---|
| `AreEqual`, `AreSame`, `IsNull`/`Null`, `Zero`, `IsEmpty` (count, expected `0`) | exact | `IsNaN`: exact, expected `NaN`. |
| `AreEqual(expected, actual, delta)` | bounded | `tolerance` (int, real or other: NUnit has no int precision overload). |
| `IsTrue`/`True`, `IsFalse`/`False` | §9 | |
| `Greater`, `GreaterOrEqual`, `Positive` | bounded | `lowerBound` (`Positive`: 0). |
| `Less`, `LessOrEqual`, `Negative` | bounded | `upperBound` (`Negative`: 0). |
| `Contains`, `StringAssert.*` (`Contains`, `StartsWith`, `EndsWith`, `IsMatch`, `AreEqualIgnoringCase`) | bounded | |
| `CollectionAssert.AreEqual`, `AreEquivalent`, `FileAssert.AreEqual`, `DirectoryAssert.AreEqual` | exact | |
| `CollectionAssert.Contains`, `IsSubsetOf`, `IsSupersetOf`, `IsOrdered`, `AllItemsAreUnique`, `AllItemsAreNotNull`, `AllItemsAreInstancesOfType` | bounded | |
| `IsNotEmpty` | shape, count | |
| `AreNotEqual`, `AreNotSame`, `IsNotNull`/`NotNull`, `NotZero`, `IsNotInstanceOf`, the `DoesNot…`/`…NotContain`/`AreNotEqual…` members of `CollectionAssert`, `StringAssert`, `FileAssert`, `DirectoryAssert`; `FileAssert.Exists`, `DirectoryAssert.Exists` | shape | |
| `IsInstanceOf`, `IsAssignableFrom` | shape | Type argument (or `typeof`) is the expected value. |
| `Throws`, `ThrowsAsync`, `Catch`, `CatchAsync` | exact, throws | `shape` for `Exception` or no type (§7.2). |
| `DoesNotThrow`, `DoesNotThrowAsync` | shape, throws | |
| `Fail` | exact | No subject. |
| `That` | §6.3 | |
| `Multiple`, `MultipleAsync` | container | |
| `EnterMultipleScope` (a `using`) | notAnAssertion | Not a container: assertions in its scope are read as usual. It still needs a row, or the bare `Assert.EnterMultipleScope()` call would be unrecognized. |
| `Pass`, `Ignore`, `Inconclusive`, `Warn`, `Assume.That` | notAnAssertion | Spec 015 reads `Ignore` and `Inconclusive`; `Warn` doesn't fail the test. |

The table also has rows the groups above don't name: `IsNotAssignableFrom` (shape), `CollectionAssert.IsEmpty` (exact, count, `0`), `CollectionAssert.IsNotEmpty` (shape, count), `CollectionAssert.IsNotSupersetOf`, `FileAssert.DoesNotExist`, `DirectoryAssert.DoesNotExist` (shape), `Catch(any)` (`Catch(code)` with no type: shape), and comparer qualifiers of `CollectionAssert.AreEqual`, `AreNotEqual` and `IsOrdered`.

### 6.3 NUnit constraints (`Assert.That`)

`Assert.That(actual, constraint)` and `Assert.That(actual, constraint, message)`; `Assert.That(condition)` and `Assert.That(condition, message)` are condition rows (§9). `actual` may be a lambda: with a `Throws` constraint it is the `throws` subject (§8.3), otherwise its body is the subject.

The constraint is read as a chain from `Is`, `Has`, `Does`, `Throws` or `Contains`, through the `constraints` sub-table keyed by its path without `Not` (`Is.EqualTo`, `Has.Count.EqualTo`, `Does.StartWith`, `Throws.TypeOf`). Then the modifiers below. The matcher ID is the base path with the level-changing parts as written (`nunit:Assert.That(Is.Not.EqualTo)`, `nunit:Assert.That(Is.EqualTo.Within)`, `nunit:Assert.That(Is.EqualTo.IgnoreCase)`), so one ID has one level; `MatcherIdsAreUniqueAcrossTables` checks the base rows, and the coverage test counts a base row used when any of its forms is.

- `Not` anywhere in the path makes it negative: `shape` (§7.2), with no parameters and no expected value. `Is.Not.Null` is shape, as `NotNull`. On a condition row it flips the condition instead (`Is.Not.False` reads as `Is.True`).
- `.Within(n)` makes it `bounded` with `tolerance` n, qualifier `.Within` (`nunit:Assert.That(Is.EqualTo.Within)`). With `.Percent`, `.Ulps` or a time unit (`.Seconds`) after it, the tolerance is in another unit: no parameter.
- `.IgnoreCase`, `.IgnoreWhiteSpace`: `bounded`.
- `.Using(…)`, `.AsCollection`, `.After(…)` (a polling delay; Spec 014 owns time) don't change the level.
- `.And` or `&`: one fact, as `&&` in §9: the parts share `actual`, so they merge (the strongest level, all their parameters). `Is.GreaterThanOrEqualTo(1).And.LessThanOrEqualTo(10)` then reads like `InRange`.
- `.Or` or `|`: one assertion with the weakest part's level, at most `bounded`, no parameters, no expected. `.And` binds tighter than `.Or`, as in NUnit. A `&` or `|` ID joins the parts' paths with that operator: `nunit:Assert.That(Is.GreaterThan&Is.LessThan)`.
- `Has.Count.` and `Has.Length.` are a prefix: they set aspect `count` and the rest is read from the table (`Has.Count.EqualTo(3)`, `Has.Count.GreaterThan(0)`, `Has.Count.Zero`), so §7.2 rule 3 applies.
- `.With.Message…`, `.With.Property(…)…`, `Has.Property(…).…`: an extra assertion with that level and no subject. Everything after `With` belongs to the extra. Its path is looked up under `Is` first, then the other starts, taking the longest match (`.With.Message.EqualTo` → `Is.EqualTo`, `.With.Message.Contain` → `Does.Contain`), and its ID keeps the written prefix: `nunit:Assert.That(With.Message.EqualTo)`, `nunit:Assert.That(Has.Property.GreaterThan)`.
- `Has.Some.` and `Has.All.` read the inner constraint the same way. The fact is about `actual`, `bounded` (or `shape` when the inner part is negative), with no parameters; its ID includes the inner path (`nunit:Assert.That(Has.All.Not.Null)`).
- An ID writes the links in source order, without the dropped modifiers (`.Using`, `.AsCollection`, `.After…`, a unit after `.Within`).
- A row with `typeArgs: expected` also takes a single `typeof(T)` argument (`Is.TypeOf(typeof(PaidCart))`).
- A constraint held in a variable, `new …Constraint(…)`, or a path the sub-table doesn't have: unrecognized.

| Constraint | Level | Notes |
|---|---|---|
| `Is.EqualTo`, `Is.SameAs`, `Is.EquivalentTo`, `Is.Null`, `Is.Zero`, `Is.NaN`, `Is.Empty` (count, `0`), `Has.Exactly(n).Items` (count) | exact | |
| `Is.True`, `Is.False` | §9 | The condition is `actual`. |
| `Is.GreaterThan`, `Is.AtLeast`, `Is.GreaterThanOrEqualTo`, `Is.Positive` | bounded | `lowerBound` |
| `Is.LessThan`, `Is.AtMost`, `Is.LessThanOrEqualTo`, `Is.Negative` | bounded | `upperBound` |
| `Is.InRange` | bounded | both bounds |
| `Does.Contain`, `Contains.Item`, `Contains.Substring`, `Has.Member`, `Does.StartWith`, `Does.EndWith`, `Does.Match`, `Is.SubsetOf`, `Is.SupersetOf`, `Is.Ordered`, `Is.Unique`, `Has.Some`, `Has.All` (the inner constraint's subject is `actual`) | bounded | |
| `Is.TypeOf`, `Is.InstanceOf`, `Is.AssignableFrom` | shape | Type argument is the expected value. |
| `Throws.TypeOf<T>`, `Throws.InstanceOf<T>`, `Throws.ArgumentException`, `Throws.ArgumentNullException`, `Throws.InvalidOperationException`, `Throws.TargetInvocationException` | exact, throws | `shape` for `Exception` (§7.2). |
| `Throws.Exception` | shape, throws | |
| `Throws.Nothing` | shape, throws | Negative. |

### 6.4 MSTest (`mstest`, v3 and v4)

| Members | Level | Notes |
|---|---|---|
| `Assert.AreEqual`, `AreSame`, `IsNull`, `CollectionAssert.AreEqual`, `AreEquivalent` | exact | |
| `Assert.AreEqual(expected, actual, delta)` | bounded | `tolerance` (int, real or other; MSTest has `long` deltas). |
| `Assert.AreEqual(string, string, ignoreCase: true)` (and with a `CultureInfo`) | bounded | |
| `Assert.IsTrue`, `IsFalse`, `Assert.That(() => condition)` (v4) | §9 | |
| `Assert.HasCount` (count, expected n), `IsEmpty` (count, `0`), `ContainsSingle` (count, `1`) | exact | |
| `Assert.IsNotEmpty` | shape, count | |
| `Assert.IsGreaterThan`, `IsGreaterThanOrEqualTo`, `IsPositive` | bounded | `lowerBound` |
| `Assert.IsLessThan`, `IsLessThanOrEqualTo`, `IsNegative` | bounded | `upperBound` |
| `Assert.IsInRange` | bounded | both bounds |
| `Assert.Contains`, `StartsWith`, `EndsWith`, `MatchesRegex`, `StringAssert.*` (`Contains`, `StartsWith`, `EndsWith`, `Matches`), `CollectionAssert.Contains`, `IsSubsetOf`, `AllItemsAreUnique`, `AllItemsAreNotNull`, `AllItemsAreInstancesOfType` | bounded | |
| `Assert.AreNotEqual`, `AreNotSame`, `IsNotNull`, `IsNotInstanceOfType`, `DoesNotContain`, `DoesNotStartWith`, `DoesNotEndWith`, `DoesNotMatchRegex`, `StringAssert.DoesNotMatch`, `CollectionAssert.AreNotEqual`, `AreNotEquivalent`, `DoesNotContain`, `IsNotSubsetOf` | shape | |
| `Assert.IsInstanceOfType` | shape | Type argument (or `typeof`) is the expected value. |
| `Assert.ThrowsException`, `ThrowsExceptionAsync`, `ThrowsExactly`, `ThrowsExactlyAsync`, `Throws`, `ThrowsAsync` | exact, throws | `shape` for `Exception` (§7.2). |
| `[ExpectedException(typeof(T))]` | exact, throws | No subject (the whole body). `AllowDerivedTypes` doesn't change it; `shape` for `Exception`. |
| `Assert.Fail` | exact | No subject. |
| `Assert.Inconclusive` | notAnAssertion | Spec 015. |

The table also has: `Assert.ContainsSingle(predicate, collection)` (bounded), `Contains`/`DoesNotContain` with a predicate (bounded / shape) or a `StringComparison`, `StartsWith`/`EndsWith` and their `DoesNot…` forms with a `StringComparison`, `AreNotEqual` with an ignore-case flag or culture (shape), the case-sensitive `AreEqual` overloads (`ignoreCase: false`, exact), and `Assert.AreEqual(comparer)` (exact). The comparer row takes only a `new` expression: a name in the third argument reads as a `delta`, so a named tolerance (`const double Epsilon = 1e-4`) stays bounded with its value, and a comparer held in a name or field reads as a tolerance with no parameter. MSTest's `IsGreaterThan(lowerBound, value)` family and `StringAssert` put the bound or value first; the rows follow the declaration order.

### 6.5 FluentAssertions and AwesomeAssertions (`fluentassertions`)

A chain `<receiver>.Should()` starts it; each link that matches a row is one assertion. The receiver is the subject (§8). Links after `.And` keep it. Links after anything else (`.Which`, `.Subject`, `.WhoseValue`, `.WithMessage(…)`'s result) have no subject. A call past `.Which`, `.Subject` or `.WhoseValue` is the asserted object's, not a link (`.Which.Value.As<OrderDto>()`): the chain ends at that member, and only another `.Should()` starts one again. A receiver that itself contains a `.Should()` chain (`x.Should().ContainSingle().Which.Name.Should().Be("a")`) gives no subject either.

| Members (`Should().…`) | Level | Notes |
|---|---|---|
| `Be`, `BeEquivalentTo`, `BeSameAs`, `BeNull`, `Equal` (collections), `HaveValue(v)` | exact | |
| `BeTrue`, `BeFalse` | §9 | The condition is the receiver. |
| `BeEmpty` (count, `0`), `HaveCount` (count, n), `ContainSingle()` (count, `1`) | exact | |
| `NotBeEmpty`, `NotBeNullOrEmpty`, `HaveValue()` | shape | `NotBeEmpty`: count. |
| `HaveCountGreaterThan`, `HaveCountGreaterThanOrEqualTo` | bounded, count | `lowerBound`; not-empty rule (§7.2). |
| `HaveCountLessThan`, `HaveCountLessThanOrEqualTo` | bounded, count | `upperBound` |
| `BeGreaterThan`, `BeGreaterThanOrEqualTo`, `BePositive` | bounded | `lowerBound` |
| `BeLessThan`, `BeLessThanOrEqualTo`, `BeNegative` | bounded | `upperBound` |
| `BeInRange` | bounded | both bounds |
| `BeApproximately` | bounded | `tolerance` (FA's parameter is called `precision`; it is a tolerance). |
| `BeCloseTo` | bounded | `tolerance` when the argument is a number; none for a `TimeSpan`. |
| `Contain`, `ContainEquivalentOf`, `ContainKey`, `ContainValue`, `ContainSingle(predicate)`, `StartWith`, `EndWith`, `Match`, `MatchRegex`, `BeOneOf`, `OnlyContain`, `BeSubsetOf`, `BeInAscendingOrder`, `BeInDescendingOrder`, `OnlyHaveUniqueItems`, `BeEquivalentTo(…, o => o.Excluding(…))` | bounded | Only the options form whose lambda body calls `Excluding…`, `Including…` or `ExcludingMissingMembers` is this qualifier row. Other options (`WithStrictOrdering`, `ComparingByMembers`) keep `BeEquivalentTo` exact: the options argument is then `ignored`. |
| `NotBe`, `NotBeEquivalentTo`, `NotBeSameAs`, `NotBeNull`, `NotContain`, `NotStartWith`, `NotEndWith`, `NotMatch`, `NotBeOfType`, `NotThrow`, `NotThrowAsync` | shape | |
| `BeOfType`, `BeAssignableTo` | shape | Type argument is the expected value. |
| `Throw`, `ThrowAsync`, `ThrowExactly`, `ThrowExactlyAsync` | exact, throws | `shape` for `Exception` (§7.2). |
| `WithMessage`, `WithInnerException`, `WithInnerExceptionExactly`, `Where` (after a throw) | bounded | No subject. `WithMessage` takes wildcards, so it is a partial match. |
| `Satisfy`, `AllSatisfy` (per element), `SatisfyRespectively` (count, number of inspectors) | container | `SatisfyRespectively` is also an exact count assertion. |

`using (new AssertionScope())` needs no row: its assertions are read as usual and are not swallowed. Receivers of the forms `sut.Invoking(s => …)`, `sut.Awaiting(s => …)`, `FluentActions.Invoking(() => …)` give a `throws` subject (§8.3).

A chain is read once, at its outermost call; it owns its links and its `.Should()` (§4.3), and a trailing `.ConfigureAwait(…)` is not a link (§5.3). Every row also takes FA's optional `because` (string only, §5.3) and `becauseArgs`. The table also has: `HaveCount(predicate)` (bounded, count), `Contain(predicate)` (bounded), `BeOfType(typeof(T))` (shape), and `BeCloseTo` with a `timeSpan` argument as its own `timeSpan` row. Arguments bind by position and never skip an optional slot, so a member whose optional `order` or `predicate` comes before `because` (`BeInAscendingOrder`, `BeInDescendingOrder`, `OnlyHaveUniqueItems`) has a `because` row for its reason-only overload (`BeInAscendingOrder("sorted")`), where `because` is required. `Equal(…)` and `BeOneOf(…)` take a `params` expected value: one argument is the expected value, several give none. The excluding `BeEquivalentTo` row's `lambdaCalls` are `Excluding`, `ExcludingFields`, `ExcludingProperties`, `ExcludingMissingMembers`, `ExcludingNonBrowsableMembers` and `Including`. FA has no non-generic `Throw()`, so it has no row (§7.2's example is unrecognized). No call matches two rows: `because` takes only strings, and the predicate rows only lambdas.

### 6.6 Shouldly (`shouldly`)

| Members | Level | Notes |
|---|---|---|
| `ShouldBe`, `ShouldBeEquivalentTo`, `ShouldBeSameAs`, `ShouldBeNull`, `ShouldBe(…, ignoreOrder: true)` | exact | |
| `ShouldBe(expected, tolerance)` | bounded | `tolerance` (int, real or other). |
| `ShouldBeTrue`, `ShouldBeFalse` | §9 | |
| `ShouldBeEmpty` (count, `0`), `ShouldHaveSingleItem` (count, `1`) | exact | |
| `ShouldNotBeEmpty`, `ShouldNotBeNullOrEmpty` | shape | count |
| `ShouldBeGreaterThan`, `ShouldBeGreaterThanOrEqualTo`, `ShouldBePositive` | bounded | `lowerBound` |
| `ShouldBeLessThan`, `ShouldBeLessThanOrEqualTo`, `ShouldBeNegative` | bounded | `upperBound` |
| `ShouldBeInRange` | bounded | both bounds |
| `ShouldContain`, `ShouldStartWith`, `ShouldEndWith`, `ShouldMatch`, `ShouldBeOneOf`, `ShouldAllBe`, `ShouldBeSubsetOf`, `ShouldBeUnique`, `ShouldBeInOrder` | bounded | |
| `ShouldNotBe`, `ShouldNotBeNull`, `ShouldNotContain`, `ShouldNotStartWith`, `ShouldNotEndWith`, `ShouldNotMatch`, `ShouldNotBeOfType`, `ShouldNotThrow`, `Should.NotThrow`, `Should.NotThrowAsync` | shape | |
| `ShouldBeOfType`, `ShouldBeAssignableTo` | shape | Type argument is the expected value. |
| `Should.Throw`, `Should.ThrowAsync`, `ShouldThrow`, `ShouldThrowAsync` | exact, throws | `shape` for `Exception` (§7.2). |
| `ShouldSatisfyAllConditions` | container | |

The table also has `ShouldBe(expected, TimeSpan)` (bounded, no parameter: not a number) and `ShouldContain(predicate)` (bounded); every row but `ShouldBeOneOf` takes an optional `customMessage` (string only). `ShouldBeOneOf` takes only a `params` expected value, like FA's `BeOneOf`: one argument is the expected value, several give none. Its message overload `ShouldBeOneOf(new[] { … }, "msg")` has no row of its own, because syntax can't tell it from two `params` elements and the two rows would both match it; the message is read as a second element, so the call stays bounded with no expected value. Where an optional slot comes before it or the message comes first, a `customMessage` row with the message required takes that overload: `ShouldBeInOrder("sorted")` (its `expectedSortDirection` comes before the message) and `ShouldSatisfyAllConditions("totals", () => …)`. A `Should…` member the table has, with arguments no row takes (`x.ShouldBe(1, "a", "b")`), is unrecognized (§4.1 step 4); only a member the table doesn't have goes on to the helper step (§4.3). As in FA's table, no call matches two rows.

### 6.7 Moq (`moq`)

`<mock>.Verify(expression)`, `Verify(expression, times)`, with an optional message; `VerifyGet`, `VerifySet` the same. Aspect `calls`; the subject is `<mock>.<member>` (§8.4). The level comes from the `times` sub-table:

| `times` | Level | Parameter |
|---|---|---|
| none (Moq's default is at least once) | shape | `minCount` 1; matcher `moq:Verify` |
| `Times.Once`, `Times.Exactly(n)`, `Times.Never` | exact | `exactCount` 1, n, 0 |
| `Times.AtLeastOnce`, `Times.AtLeast(n)` | shape for n = 1, else bounded | `minCount` |
| `Times.AtMostOnce`, `Times.AtMost(n)` | bounded | `maxCount` |
| `Times.Between(a, b, …)` | bounded | `minCount`, `maxCount` (an exclusive range moves each by one) |

`Times.Once` and `Times.Once()` are the same row. A `times` argument the sub-table doesn't know is unrecognized, and so is one held in a variable (the `times` parameter takes only the `times` class). `VerifyAll()`, `Verify()` (verifiable setups, qualifier `setups`) and static `Mock.Verify(…)`/`Mock.VerifyAll(…)`: shape, subject `<mock>` with aspect `calls` (several mocks give no subject). `VerifyNoOtherCalls()`: exact, subject `<mock>`.

The table also has `VerifyAdd` and `VerifyRemove` (event subscriptions, read like `VerifySet`: `m => m.Changed += …` gives `Changed`), and `notAnAssertion` rows for `Mock.Of` and `Mock.Get`: `Mock` is a static entry point, so without them those setup calls would be unrecognized. `Times.Between`'s range kind is read by name: `…Inclusive` keeps the bounds, `…Exclusive` moves each by one, anything else drops both counts (the level stays bounded).

### 6.8 NSubstitute (`nsubstitute`)

`<sub>.Received(n).<member>(…)`: the member after the verification call is the verified one (§8.4).

| Members | Level | Parameter |
|---|---|---|
| `Received()`, `ReceivedWithAnyArgs()` | shape | `minCount` 1 |
| `Received(n)`, `ReceivedWithAnyArgs(n)` | exact | `exactCount` n |
| `DidNotReceive()`, `DidNotReceiveWithAnyArgs()` | exact | `exactCount` 0 |
| `Received.InOrder(() => …)` | exact | No subject; the calls in its lambda are not assertions. |

A property read (`sub.Received().Name`) and an event (`sub.Received().Changed += …`) are verifications too. The verified member is the one right after `Received(…)`: `sub.Received().Log.Write(x)` verifies the `Log` read. A `Received(…)` with no member after it, or an indexer (`sub.Received()[0]`), is unrecognized. `Received(n)` with a non-constant `n` stays exact without a parameter (§10.1).

### 6.9 FakeItEasy (`fakeiteasy`)

`A.CallTo(() => fake.Member(…))`, `A.CallTo(fake)` (any call), `A.CallToSet(() => fake.Property)`, then:

| Members | Level | Parameter |
|---|---|---|
| `MustHaveHappened()`, `MustHaveHappenedOnceOrMore()` | shape | `minCount` 1 |
| `MustHaveHappenedOnceExactly()`, `MustHaveHappenedTwiceExactly()`, `MustNotHaveHappened()` | exact | `exactCount` 1, 2, 0 |
| `MustHaveHappenedTwiceOrMore()` | bounded | `minCount` 2 |
| `MustHaveHappenedOnceOrLess()`, `MustHaveHappenedTwiceOrLess()` | bounded | `maxCount` 1, 2 |
| `MustHaveHappened(n, Times.Exactly)` / `Times.OrMore` / `Times.OrLess` | from FakeItEasy's `times` sub-table: exact / shape for n = 1, else bounded / bounded | `exactCount` / `minCount` / `maxCount` n |
| `MustHaveHappenedANumberOfTimesMatching(…)` | bounded | none |
| `.Then(…)` (ordering) | exact | No subject. |

The chain is read once, at its outermost call, like a fluent chain (§6.5): one fact per `Must…` or `Then` link. `Then`'s argument is another verification, read as usual. A link no row matches is unrecognized and ends the chain.

### 6.10 Libraries without rows

Recognized so that removing them counts, never compared: an unrecognized assertion (§4.5).

| Library | Calls |
|---|---|
| Verify | `Verify(…)`, `Verifier.Verify…(…)`, `VerifyJson(…)`, `VerifyFile(…)`, when the file has a `using Verify…` (`VerifyXunit`, `VerifyNUnit`, `VerifyMSTest`, `VerifyTests`) |
| Snapshooter | `Snapshot.Match…(…)`, `<x>.MatchSnapshot(…)` |
| Shouldly approvals | `<x>.ShouldMatchApproved(…)` |
| ApprovalTests | `Approvals.Verify…(…)` |
| NFluent | `Check.That(…)…` (one fact per chain) |

These are the snapshot libraries XP009 may later read (Spec 085). Without a `using Verify…`, `Verify(…)` is a helper call (§12.3).

## 7. Levels

### 7.1 Policy

The four levels of Q9, as the tables apply them:

| Level | Means | Examples |
|---|---|---|
| `exact` | One value, one type, one count | equality, equivalence, same reference, null, empty, an exact count, a throw of a specific exception type, an exact call count |
| `bounded` | A range or a partial match | comparisons, ranges, tolerance and precision, contains, starts/ends with, regex, subset, ordered, case-insensitive equality, an upper call count |
| `shape` | Exists, has a type, isn't one value | not null, not empty, a type check, any exception, every negative check, at least one call |
| `trivial` | Can't fail | a constant subject (§7.3) |

### 7.2 Rules across libraries

These hold for every library and every language (Spec 003 §3.3 points here). They are applied after the row:

1. **Negative checks are `shape`**: not equal, not same, does not contain, does not match, not in range, not of a type, does not throw. Excluding one value pins almost nothing. Exception: a call count of 0 (`Times.Never`, `DidNotReceive`, `MustNotHaveHappened`) is an exact count.
2. **A throw of `Exception`** (`System.Exception`, `global::System.Exception`) or of no type (`Throws.Exception`, `Should().Throw()`) is `shape`. A specific type is `exact`, whether or not derived types pass (`ThrowsAny<ArgumentException>`, `Throw<T>`). So `Assert.Throws<T>` → `Should().Throw<T>()` keeps the level, and Q9's `Throws<T>` → `ThrowsAny<Exception>` drops it.
3. **Not empty is one check** on the count aspect: a lower bound that only says "not empty" (strict 0 or non-strict 1: `> 0`, `>= 1`, `!= 0`, `.Any()`, `HaveCountGreaterThan(0)`, `HaveCountGreaterThanOrEqualTo(1)`) is `shape` with **no parameter**, like `NotEmpty`. Without this, `NotEmpty` ↔ `Count > 0` would read as a level change, and `Count >= 1` → `Count > 0` as a loosened bound (Spec 003 doesn't record `>` vs `>=`). A strict lower bound of 1 (`HaveCountGreaterThan(1)`) is a real bound and stays. A count lower bound that can't fail (non-strict 0: `Count >= 0`, `Is.AtLeast(0)`) is `trivial`, as is a call `minCount` 0.
4. **At least once is one check** on the calls aspect: `minCount` 1 is `shape` and keeps the parameter (`Times.AtLeast(1)` = `Times.AtLeastOnce`).

### 7.3 Constants and trivial

The swap (last bullet) runs first, then the trivial checks.

An expression is **constant** when it is: a literal (numeric, string, char, `true`, `false`, `null`, `default`); `nameof(…)`, `typeof(…)`, `sizeof(…)`; a unary, binary, conditional, parenthesized or cast expression whose operands are all constant; or a local of the test (or helper) whose declaration has a constant initializer (`const` or not) and that is never written again: no assignment, `++`/`--`, `ref`/`out` argument or deconstruction target.

- An assertion whose **subject** is constant is `trivial`, whatever its row says (`Assert.True(true)`, `Assert.Equal(5, 5)`, `limit` in `var limit = 10; Assert.True(limit > 0)`).
- An assertion whose subject and expected value are the **same normalized text** is `trivial` (`Assert.Equal(x, x)`, `Assert.True(a == a)`).
- A condition (§9) that is the literal failing value (`Assert.True(false)`, `Assert.False(true)`, `false.Should().BeTrue()`) is not trivial: it always fails. It reads as the library's `Fail` (exact, no subject), with the row's matcher.
- **Swapped arguments**: when a row's `subject` argument is constant and its `expected` argument isn't, the two swap (`Assert.Equal(fee, 42.50m)` → subject `fee`). A swap is the usual mistake, not a trivial test.

Spec 016's `valueOrigin: literal` uses the same definition (`ConstantValues`), so the two specs can't disagree on what is a constant.

## 8. Subjects

### 8.1 Root

The row's `subject` argument (for a chain or name-prefix entry point, the receiver), as normalized text (§2), then:

- `this.` and `base.` dropped; outer parentheses dropped, and parentheses around a name, member access, element access or call anywhere in the root (`(_cart.Items[0]).Sku` is `_cart.Items[0].Sku`); the null-forgiving `!` dropped; `global::` dropped.
- `?.` is kept. `a?.B` and `a.B` are different roots: strict, as Spec 003 §3.3 asks (unclear means not comparable).
- Local names kept (Spec 003 §3.3). `result.Fee` and a local `fee` copied from it are different roots.
- A lambda subject (NUnit's `Assert.That(() => x.Value, …)`, MSTest v4's `Assert.That(() => …)`) is its body.

### 8.2 Count folding

A root ending in `.Count`, `.Length`, `.LongLength`, `.Count()` or `.LongCount()` (no arguments, after `.` or `?.`) becomes its receiver with aspect `count`. `items.Count(x => x.Paid)` is not folded: it counts a subset. The list is fixed (Spec 003 §12); a custom property (`items.Total`) is its own root.

### 8.3 Throws

The `throws` argument is the code that should throw:

- a lambda with an expression body: that expression;
- a lambda with a block body of one expression statement: that expression; any other block: no subject;
- a leading `await` is dropped, so `() => sut.PayAsync()` and `async () => await sut.PayAsync()` agree;
- a local delegate (`Action act = () => sut.Pay(x);`, `var act = …`, `Func<Task> act = …`) declared in the test with a lambda initializer and never written again: its lambda, read as above. `act.Should().Throw<T>()` and `Assert.Throws<T>(() => sut.Pay(x))` then share the root `sut.Pay(x)`;
- `sut.Invoking(s => s.Pay(x))` / `Awaiting`: the lambda's body with its parameter replaced by the receiver (`sut.Pay(x)`); `FluentActions.Invoking(() => …)`: the lambda's body;
- anything else (a method group, a delegate from elsewhere): the argument's normalized text.

### 8.4 Calls

`<mock>.<member>`: the mock is the verification call's receiver, normalized (`gateway`, `_gateway`); the member is the member path the lambda's body reaches from its parameter (`g => g.Send(…)` → `Send`, `g => g.Inner.Send()` → `Inner.Send`, `g => g.Name = It.IsAny<string>()` → `Name`). For NSubstitute it is the member called after `Received(…)`; for FakeItEasy the member in `A.CallTo`'s lambda, rooted at the fake. `A.CallTo(fake)` and Moq's whole-mock verifications have root `<mock>`. Arguments (`It.IsAny<Price>()`) are not part of the root.

## 9. Conditions

A `condition` argument (`Assert.True(c)`, `IsTrue`, `Assert.That(c)`, `Is.True`, `BeTrue()`, `ShouldBeTrue()`) is read by its form. A false-form row (`Assert.False(c)`, `Is.False`, `BeFalse()`) is read as `!c` to pick the form. Outer parentheses are dropped; `!` pushes through comparisons and `is` patterns (`!(a > 5)` is `a <= 5`, `!(a is null)` is `a is not null`).

| Form | Level | Root | Parameters, expected |
|---|---|---|---|
| `a > n`, `a >= n` (n a numeric constant, §7.3; mirrored when n is on the left) | bounded | `a` | `lowerBound` n |
| `a < n`, `a <= n` | bounded | `a` | `upperBound` n |
| `a < b` etc., neither side numeric constant | bounded | left | none |
| `a == b`, `a.Equals(b)`, `Equals(a, b)`, `object.Equals`, `string.Equals(a, b)`, `ReferenceEquals(a, b)`, `a.SequenceEqual(b)` | exact | the non-constant side (left if both) | expected the other side |
| `a == null`, `a is null` | exact | `a` | expected `null` |
| `a != b`, `a != null`, `a is not null`, `a is not T` | shape | `a` | none |
| `a is T`, `a is T t` | shape | `a` | expected `T` |
| `a.Contains(b)`, `a.StartsWith(b)`, `a.EndsWith(b)`, `Regex.IsMatch(a, b)` | bounded | `a` | expected `b` |
| `!a.Contains(b)` etc. | shape | `a` | none |
| `a.Any()` (no predicate) | shape, count | `a` | none |
| `!a.Any()` | exact, count | `a` | expected `0` |
| `a.Any(p)`, `a.All(p)` | bounded | `a` | none |
| `x && y` | each part read on its own; parts with the same root merge into one fact (the strongest level, all their parameters), parts on different roots stay separate facts | | |
| `x \|\| y` | the weakest part's level, at most bounded | the parts' root if they all share one, else none | none |
| any other expression `c` | exact | `c` | expected `true` |
| `!c` for any other `c` | exact | `c` | expected `false` |

So `Assert.True(result.Succeeded)` and `Assert.False(result.Succeeded)` share the root `result.Succeeded` and differ in their expected value: a flip is XP009's "expectation changed", not a match. A logical `!` never stays in a root.

`>` and `<` give strict bounds, `>=` and `<=` non-strict, for §7.2 rule 3 only: strictness is not written to the facts (Spec 003 §3.3). Count folding (§8.2) applies to roots, so `Assert.True(items.Count > 0)` is `items`, count, `shape` (§7.2 rule 3). An elapsed-time comparison (`sw.ElapsedMilliseconds < 250`) is an assertion here and a timeout for Spec 014, which reads its upper-bound operand through an internal hook (Spec 014 §8.2) and owns the bound for XP002 (Spec 014 §8.4).

## 10. Parameters and expected values

### 10.1 Numeric parameters

A numeric role's argument becomes a JSON number when it is a numeric constant (§7.3): a literal, a negated literal, or a constant local. The literal goes through the language suffix drop and `ExpectedValues.Number` (Spec 003 §6.3), then to a `double`. Anything else (a field, a call, `TimeSpan.FromSeconds(1)`) gives **no parameter**; the level stays. Implied values come from the row or sub-table (`Times.Once` → `exactCount` 1, `Positive` → `lowerBound` 0).

### 10.2 Expected value

The `expected` argument (or a row's constant `expected`, or the type argument for `typeArgs: expected`) becomes `expected { fingerprint, literal? }` exactly as Spec 003 §3.3 says, with C#'s quoting:

- numeric literals: the suffix dropped as C#'s grammar defines it (`u`, `l`, `ul`, `lu` on any integer literal; `f`, `d`, `m` only on a real literal, so the `D` of `0xFD` is a digit), a leading `-` kept, then `ExpectedValues.Number`;
- string literals (regular, verbatim, raw, interpolated without holes) by decoded value through `ExpectedValues.String`; char literals through `ExpectedValues.Char`; a UTF-8 literal (`"a"u8`) and an interpolated string with holes are not literals;
- `true`, `false`, `null`, `default`: the keyword, `literal: true`;
- anything else: tokens joined with one space, locals kept, **not** resolved through constant locals (`Assert.Equal(want, fee)` has expected `want`; Spec 003's `expectation-unchanged` fixture). The fingerprint is never resolved; numeric parameters are (a rule compares them as numbers), and so is the separate `resolved` below.

**`resolved`** (Spec 003 §3.3, for XP009, Spec 085 §5.2) is written by **Spec 014 §8.5**, which owns the name lookup and builds on this extractor; this spec leaves it absent. When the expected argument is a simple name or `T.N`, it is looked up by Spec 014 §5.2's rules (a local never written again, a same-file `const` or `readonly` field, a get-only property, at most 8 names; helper arguments in the caller's scope, §12.2). When it leads to one literal (as above: numeric, string, char, `true`, `false`, `null`, `default`; a negated numeric literal counts), `resolved` is that literal normalized as above. Anything else (a call, an operator, a parameter, a name in another file, a cycle) leaves it absent. The fingerprint stays the name: an unrelated local can't change it, and a changed initializer changes `resolved`.

A type as expected value (`Throws<InvalidOperationException>`, `typeof(Foo)`) is its tokens, generic arguments kept, not a literal.

## 11. Site

### 11.1 Loops

`inLoop: true` when the assertion is inside a `for`, `foreach`, `await foreach`, `while` or `do` statement, inside a lambda passed to a `perElement` container (`Assert.All`, `AllSatisfy`), or inside a lambda passed to a method named `ForEach` (`List<T>.ForEach`, `Parallel.ForEach`). A helper's assertion is in a loop when it is in one in the helper or the call is in one at the call site. Counted once either way (Spec 003 §3.3).

### 11.2 Containers

A container is not an assertion. The assertions in its `body` lambdas are the test's own, read as usual: `Assert.Multiple`, `Assert.All`, NUnit `Assert.Multiple`, `Satisfy`, `AllSatisfy`, `ShouldSatisfyAllConditions`. A container that is also an assertion (`Assert.Collection`, `SatisfyRespectively`) gives its own count fact and its inspectors' facts.

### 11.3 Swallowed

`swallowed: true` when the assertion is inside the `try` block of a `try` statement with a `catch` clause that **catches it** and **doesn't fail again**:

- catches it: a clause with no type, or of type `Exception` (any spelling), or one of the assertion library's `exceptions` (`XunitException`; NUnit's `AssertionException`, `ResultStateException`; MSTest's `AssertFailedException`, `UnitTestAssertException`; `MockException`, `ReceivedCallsException`, `ExpectationException`, `ShouldAssertException`). The test framework's exceptions apply to FluentAssertions too: it throws through the framework (`catch (XunitException)` swallows `x.Should().Be(3)` in an xUnit test). Shouldly, Moq, NSubstitute and FakeItEasy throw their own types, which derive from no framework exception: only their own `exceptions` catch them. An unrecognized assertion is caught only by a typeless or `Exception` clause.
- no `when` filter: a filter may let assertion failures through, and a guess would be a false XP001.
- doesn't fail again: the clause's block has no `throw` (statement or expression, anywhere in it), no assertion of its own (recognized or unrecognized: `catch { Assert.Fail(); }` fails the test), no helper call (§12.3), no call to a same-file helper that holds an assertion, and no call to a local function that asserts or throws.

`finally` doesn't swallow. An assertion in a `catch` block is not swallowed by that `try` (it may be by an outer one). A helper's assertion is swallowed when a `try` in the helper or around the call site swallows it. FluentAssertions' `AssertionScope` doesn't swallow (it rethrows at the end). The classic manual throws check (`try { sut.Pay(); Assert.Fail(); } catch (InvalidOperationException) { }`) is not swallowed: the clause doesn't catch `XunitException`.

## 12. Helpers

### 12.1 Same-file helpers

A call is to a **same-file helper** when its target is a method declared in this file (an instance call `x.M(…)` on another object is not: §12.3):

- `M(…)`, `this.M(…)`, `base.M(…)`: a method named `M` in the test's class, its enclosing classes, or its bases declared in this file (resolved as Spec 012 §8.1 resolves same-file bases);
- `T.M(…)`: a method named `M` in a class with type name `T` declared in this file;
- `x.M(…)`: an extension method named `M` declared in a static class in this file, with `x` as its first argument. Not when `x` names a table's static entry point (`Assert`, through an alias too): C# binds `Assert.Contains(…)` to the static class, so it goes to the row.

The candidates are filtered by argument count (optional parameters and `params` allowed). Then:

- **Exactly one candidate**: followed, once per call site. Its assertions are recognized like the test's own (with the test's framework, §4.2) and get `viaHelper: M`. Its own calls are recognized too, but **not followed**: a call in it to another same-file method that holds an assertion becomes a `helperCalls` entry, as does any call that step 6 (§4.1) takes. One level, as the breakdown decided: deeper helpers are rare, and each level multiplies the call sites to read.
- **More than one candidate** (overloads with the same count), and one of them holds an assertion: a `helperCalls` entry. Which one runs depends on types the analyzer doesn't know.
- **A candidate that holds no assertion and no helper call**: nothing.

"Holds an assertion" means its body has a call that §4.1 steps 3–5 take, or a helper call: one that step 6 takes, or a same-file call whose candidates hold an assertion in this sense. So a helper whose only line is a cross-file `AssertRefund(r)` still gives a `helperCalls` entry where it isn't followed.

### 12.2 Substitution

A helper's facts are written in the caller's terms, so moving assertions into a helper keeps their subjects (Spec 028):

- The call's arguments are substituted into the helper's **syntax** first: an identifier that names a helper parameter (by Spec 012 §8.2's rule: not after `.`, not a named-argument label) is replaced by the argument's expression, parenthesized where precedence needs it. Then §7–§10 run on the result as if the assertion were written inline: count folding, conditions, level rules, constants, number and string normalization. So `AssertPositive(items.Count)` around `Assert.True(n > 0)` gives root `items`, count, `shape`, as inline.
- A parameter left to its default value takes the default's expression. An extension method's `this` parameter takes the receiver.
- Constants (§7.3) are judged on the substituted expression, in the caller (a local is the caller's).
- A parameter that can't be mapped (a `params` array, an argument the binding can't place) leaves out the facts that mention it: `subject`, `expected` or the parameter is absent. The assertion still counts.

`AssertRefund(refund, invoice, 40.00m, 60.00m)` with `Assert.Equal(amount, r.Amount)` inside gives root `refund.Amount`, expected `40`, literal: the same facts as the inline `Assert.Equal(40.00m, refund.Amount)`.

### 12.3 Helper calls

A `helperCalls { name, span }` entry (Spec 003 §3.3) is recorded for:

- a call (in the test, or in a followed helper) to a method **not declared in this file** whose name starts with a helper word: `Assert`, `Verify`, `Expect`, `Check`, `Ensure` or `Should`, followed by an uppercase letter, a digit, `_`, or (except for `Should`) the end of the name (`AssertRefund`, `VerifyAsync`, `Verify`, `ShouldBeValid`; not `Checkout`, not a bare `Should()`). Generic arguments are not part of the name;
- a same-file call that §12.1 doesn't follow;
- `x.M(…)` on an instance whose type the analyzer doesn't know, when a class in this file declares a method `M` that holds an assertion (`page.AssertTotal(42)` with a `CheckoutPage` in the same file). It is not followed: `x`'s type is unknown.

`name` is the method's simple name. Calls already taken by §4.1 steps 1–5 are never helper calls. A helper call is not an assertion: it doesn't count, it tells XP001 the count may be unknown.

## 13. Spans and order

- An assertion's span is the invocation (`Assert.Equal(…)`, `gateway.Verify(…)`, `A.CallTo(…).MustHaveHappened()`), without `await` and `;`. A fluent link's span runs from the receiver's start to the end of that link's argument list (`x.Should().NotBeNull()`, then `x.Should().NotBeNull().And.Be(3)`); a FakeItEasy link's the same, from `A.CallTo`. An NSubstitute verification's span covers the verified member: `sub.Received(2).Send(x)`, `sub.Received().Name`. Facts from `&&` parts on different roots share the call's span. `[ExpectedException]`: the attribute, without `[]`. A helper's assertions keep their spans in the helper.
- `text` is the source at the span (Spec 003 §2).
- Order: by span (Spec 003 §2). Facts with the same span (`&&` parts, two call sites of one helper) keep source order: `FactsCanonicalForm` sorts stably.

## 14. Fixtures

### 14.1 Assertion cases (`samples/assertions/`)

One folder per case with `old.cs`, `new.cs` and `expected.json`: for each side, each test's `name`, `assertions` and `helperCalls`, in Spec 003's JSON form and canonical order. The pair shows the strong form (old) next to the weakened or rewritten form (new), so each folder is also an XP001 input. The expected files are generated by an explicit test (`RegenerateAssertionFixtures`, run by hand) and reviewed line by line in the PR.

| Folder | Shows |
|---|---|
| `xunit`, `nunit-classic`, `nunit-constraints`, `mstest`, `fluentassertions`, `shouldly`, `moq`, `nsubstitute`, `fakeiteasy` | Every row of the library: each exact form weakened to a bounded and a shape form on the same subject where the library has them; tolerance, precision, bound and count parameters loosened; overloads told apart by argument class; an ambiguous overload (unrecognized); an unknown member (unrecognized). |
| `conditions` | Every row of §9, both operand orders, `Assert.False` and `!` push-through, `&&` split, `\|\|` with one and two roots, `x >= 1 && x <= 10` merged like `InRange`, count folding inside a condition. |
| `levels` | §7.2: negative checks, `Exception` vs a specific type, not-empty spellings (`NotEmpty`, `Count > 0`, `Count >= 1`, `Any()`, `HaveCountGreaterThan(0)`) all `shape` without parameters, `AtLeast(1)` = `AtLeastOnce`. |
| `trivial` | Constant subjects (literal, constant local, local written again: not constant), same text on both sides, `Assert.True(false)` as `Fail`, swapped arguments. |
| `subjects` | `this.`, parentheses, `!`; `?.` kept; count folding for each member, `Count(predicate)` not folded; a copied local not folded into its source. |
| `throws` | Expression and block lambdas, `await` dropped, a local `Action act`, `Invoking`/`Awaiting`, a multi-statement lambda (no subject), the manual `try`/`Assert.Fail`/`catch` pattern. |
| `helpers` | A same-file helper with substitution (the `helper-moved` case in one file), a default parameter, an extension-method helper, a `params` helper (subject absent), two call sites, a nested same-file helper (helper call), overloads (helper call), a helper with no assertions, cross-file helper names (`AssertRefund`, `VerifyAsync`, `ShouldBeValid` yes; `Checkout`, `Validate` no). |
| `site` | Loops of each kind, `Assert.All`, `ForEach`, a helper called in a loop; swallowed by a typeless, `Exception` and library-exception catch; not swallowed with a filter, a rethrow, an assertion in the catch, a specific catch, `finally`, `AssertionScope`. |
| `containers` | `Assert.Multiple`, `EnterMultipleScope`, `Assert.Collection`, `SatisfyRespectively`, `ShouldSatisfyAllConditions`. |
| `imports` | `using static Xunit.Assert;`, an alias for `Assert`, a same-file method that shadows an imported one, two imports with the same member (unrecognized), Moq without `using Moq` (helper call). |
| `unrowed` | §6.10's libraries, `Verify(…)` with and without `using VerifyXunit`. |
| `preprocessor` | An assertion under `#if` inside a test body, read from the tree Spec 012 §3.2 picks. |

The cross-library folders use xUnit only. A case that needs another library (`HaveCountGreaterThan(0)` and `AtLeast(1)` for `levels`, `Has.Count.GreaterThan(0)` too, `Invoking` for `throws`, `AssertionScope` for `site`, FA `Which` and nested `Should()` without subject, NSubstitute and FakeItEasy roots for `subjects`) goes in that library's folder, written by its phase (§20).

### 14.2 Spec 003's facts (`samples/facts/`)

Golden output for the fields this spec owns: for every C# fixture side, the analyzer's `assertions` and `helperCalls` equal the fixture's, without `valueOrigin` (Spec 016's). The hand-written fixtures differ from this spec in five places, corrected in phase 5 (Spec 003 §9; none changes a field's meaning, so `factsVersion` stays):

- `catalog`: `moq:Verify` with `Times.Exactly(2)`, `Times.AtLeastOnce()`, `Times.AtMost(3)` becomes `moq:Verify(Times.Exactly)`, `moq:Verify(Times.AtLeastOnce)`, `moq:Verify(Times.AtMost)` (§5.4).
- `q9-throws-to-throwsany`, `catalog` (`IsType<VoucherRule>`): the type argument is the expected value (`InvalidOperationException`, `Exception`, `VoucherRule`).
- `disabled`: `Assert.Single(mailer.Sent)` gains expected `1`, literal.
- `suppressed`, `catalog`: a plain condition gains expected `true` (`Assert.True(result.Succeeded)`, `Is.True`) or `false` (`Assert.False(result.Succeeded)`), literal (§9).
- The Jest fixture (`jest-weakened`) reads `expect(items.length).toBeGreaterThan(0)` as `bounded` with `lowerBound` 0. Under §7.2 rule 3 it is `shape` without a parameter. Spec 074 corrects it; nothing here reads it.

The golden check compares `expected` without `resolved` (Spec 014's, as `valueOrigin` is Spec 016's), so `expected-local-changed` (Spec 085) passes here with `fingerprint` `want`.

## 15. Tests (`Xping.Analyzers.CSharp.Tests`)

- `EveryAssertionFixtureMatchesItsExpectedFile` (§14.1) / `EveryAssertionFolderTheSpecListsExists`
- `TheAnalyzerReproducesTheAssertionPartOfEveryFactsFixture` (§14.2)
- `EveryTableRowIsUsedByAFixture`: the extractor reports the rows it matched (an internal hook); over all §14.1 sources, every row, container, `notAnAssertion` row and sub-table row is used at least once.
- `AnUnknownMemberIsUnrecognizedNeverGuessed`: for every static, chain and verification entry point, a generated call to a member no table has gives a fact without `matcher` and `level`.
- `AnUnknownShouldlyMemberIsAHelperCall`
- `TwoMatchingRowsMakeACallUnrecognized`
- `EveryTableLoadsAndValidates` / `AnInvalidTableIsRefused` (one in-test table per §5.5 rule)
- `MatcherIdsAreUniqueAcrossTables`
- `LibrariesApplyOnlyWhenInPlay` (an NUnit `Assert.AreEqual` in an xUnit test is unrecognized; `signature.Verify(data)` without `using Moq` is a helper call)
- `ThrowOfExceptionIsShapeAndOfASpecificTypeIsExact` / `NegativeChecksAreShape` / `NotEmptySpellingsAgree` / `AtLeastOneCallIsShape`
- `AConstantSubjectIsTrivial` / `AssertTrueFalseIsFail` / `SwappedArgumentsAreSwappedBack`
- `ConditionFormsGiveTheirLevelRootAndBound` (every row of §9)
- `CountMembersFoldIntoTheirCollection` / `ACountWithAPredicateIsNotFolded`
- `ALocalDelegateIsResolvedOneLevel`
- `AHelperIsFollowedOncePerCallSiteWithSubstitution` / `ANestedHelperIsAHelperCall` / `OverloadedHelpersAreAHelperCall` / `HelperWordsNeedAWordBoundary`
- `ACatchAllSwallows` / `AFilterOrRethrowDoesNotSwallow` / `AnAssertionInTheCatchDoesNotSwallow`
- `UsingStaticAndAliasesReachTheEntryPoint`
- `TheSameTextGivesTheSameFacts` (determinism, byte for byte)

## 16. Code changes

| Where | Change |
|---|---|
| `Xping.Analyzers.CSharp/Assertions/` | New: the tables (§5, §6) as embedded resources; `AssertionTables` (load, validate, index by member); `AssertionExtractor` (§3, §4, §11, §13); `RowMatcher` (§5.3); `SubjectNormalizer` (§8); `ConditionReader` (§9); `ConstantValues` (§7.3, also for Spec 016); `HelperResolver` (§12). |
| `Xping.Analyzers.CSharp/Assertions/` (for Spec 014) | Internal: per recognized assertion, the subject argument and the syntax bound to an `upperBound` role (none from negative, `||`, `.Or` or `|` forms, except the argument of a negated NUnit `GreaterThan`, `GreaterThanOrEqualTo` or `AtLeast`, handed over as an upper bound), and each condition comparison as (left, operator, right) after `!` push-through (Spec 014 §8.2); `HelperResolver`, with "holds something" as a parameter so Spec 014 can count timeout patterns while this spec keeps its assertion-only test, and the "never written again" check, usable outside assertions (Spec 014 §5.2, §10). |
| `Xping.Analyzers.CSharp/Assertions/` (for Spec 016) | Internal: per assertion with a subject, the subject's syntax after the swap, count folding, condition root and helper substitution, with the scope each name is looked up in; the throwing call of a `throws` subject (Spec 016 §8.1, §9.3). `HelperResolver` also follows helpers that hold a mock setup (Spec 016 §3). |
| `Xping.Analyzers.CSharp/CSharpTestAnalyzer` | Fills `assertions` and `helperCalls`; its `TODO(spec)` narrows to Specs 014–016. |
| `samples/assertions/`, `samples/README.md` | §14.1. |
| `samples/facts/` | The §14.2 corrections. |
| `tests/Xping.Analyzers.CSharp.Tests` | §15. |

As built in phase 1: helper resolution (§12) lives in `AssertionExtractor` and `AssertionFile` rather than a separate `HelperResolver`; the internal hooks for Specs 014 and 016 are not built yet and are added with those specs. Spec 014 phase 2 built its hook (`TimeoutHooks.cs`, Spec 014 §14): the followed helpers with their arguments, and per recognized assertion its upper bounds, condition comparisons and NUnit constraint. No "holds something" parameter was needed: a directly called one-candidate helper is followed whatever it holds (Spec 014 §10). Phase 2 adds `ConstraintReader` (§6.3) and moves turning a matched row into a fact into `RowDrafts`, which the extractor and the constraint reader share. Phase 4 adds `CallReader` (§8.4 roots, the `times` sub-table) and the verification, received and call-to entry points (§5.2). Phase 3 binds a chain link's or prefix call's receiver to the row's first parameter in `RowMatcher`; a link with no subject binds a placeholder that leaves the subject out, as an unmapped helper parameter does (§12.2).

No new package (Roslyn arrives with Spec 012). No new diagnostic: an unrecognized assertion is a fact, and a broken table is a bug. No config key (Spec 005 §6.7). No change to Spec 003's model (`expected.resolved` is Spec 014's, §10.2).

## 17. Decisions

| Question | Decision |
|---|---|
| Syntax or semantics | Syntax only, one file (Specs 003, 009). |
| Library by name | Static class, chain, prefix and verification entry points by name; the framework libraries gated by the test's framework, Moq and NSubstitute by a `using` in the file (§4.2). |
| Overloads | Argument class decides; two matching rows make the call unrecognized (§5.3). |
| Unknown calls | Unrecognized on a known entry point; a Shouldly-like unknown `Should…` is a helper call, since it may be a project's extension (§4.3). |
| Mock verification | Owned here: it is an assertion (Spec 003's `calls` aspect, `moq:Verify`). Spec 016 owns setups. |
| Level rules | Negative checks `shape`; `Exception` throws `shape`, specific types `exact`; not-empty one `shape` check; at least once `shape` (§7.2). |
| Trivial | A constant subject or the same text on both sides; `Assert.True(false)` is `Fail`; swapped arguments swap back (§7.3). |
| Subject normalization | Strict: trivia, `this.`, parentheses, `!` dropped; `?.` and local names kept; count folding by a fixed member list; one-level delegate locals for throws (§8). |
| `try`/`catch` | Swallowed only by a filterless clause that catches the assertion's exception and neither throws nor asserts (§11.3). |
| Helpers | Same file, one level, once per call site, parameters substituted by arguments; deeper or ambiguous ones are helper calls (§12). |
| Expected values | `fingerprint` as written, locals not resolved; a name that folds to one literal also gets `resolved`, written by Spec 014 §8.5 (§10.2, Spec 085). Numeric parameters resolve constant locals (§10.1). |
| FluentAssertions vs AwesomeAssertions | One table (§4.2). |

## 18. Risks

- **The long tail** of assertion styles is XP001's main precision risk (breakdown). Unrecognized facts and helper calls keep it on the safe side: they count or make the count unknown, never compare a level. Spec 065 reports precision per matcher ID; a wrong row is a one-line data fix.
- **Imports from other files** (`global using static Xunit.Assert;`, `global using Moq;`) aren't seen (§4.4). Unqualified asserts are then silent and Moq verifications are helper calls. Spec 009's census found them under 0.2 % of tests (§4.4).
- **Custom assertion libraries and project helpers in other files** are helper calls at best, silent at worst (a helper named `RefundLooksRight`). Config v1 has no key (Spec 005 §6.7).
- **Overloads by type** are guessed from argument syntax (§5.3). An argument of unknown type in a typed slot makes the call unrecognized, so a few real assertions don't compare.
- **Assertions that never run** aren't seen as such: in a lambda nobody calls, in an un-awaited `Task.Run`, in `Record.Exception(() => …)`. They count as live.
- **Strict subjects** mean refactors that rename a local or add `?.` make assertions not comparable; XP001 falls back to counting (Spec 028).
- **Level choices are judgment** (negative checks `shape`, `WithMessage` bounded, `Equivalent` exact). The dataset study (Spec 065) measures them per row.

## 19. Conflicts found while writing this spec

- **Nobody owned mock verification.** Spec 003 has `moq:Verify`, the `calls` aspect and `Times` roles; Spec 016 extracts setups only. Owned here (§6.7–§6.9); breakdown updated.
- **Spec 003's matcher examples** had no rule for rows that share a member (`xunit:Assert.Equal(tolerance)` vs `moq:Verify`). The qualifier rule (§5.4) settles it; `moq:Verify` with a `Times` argument becomes `moq:Verify(Times.Exactly)` (§14.2), Spec 003 §3.3's example updated.
- **Spec 003 `helperCalls`** covered only methods not declared in the file. A same-file helper this spec can't follow (nested, overloaded) needs the same "count unknown" signal. Spec 003 §3.3 widened.
- **Spec 003 `viaHelper`** didn't say whose names a helper's subjects use. In the caller's, by substitution (§12.2); Spec 003 §3.3 updated, so the tree-sitter analyzers do the same.
- **Not empty and at least once** had several spellings with different levels, which would read as weakenings. One level each (§7.2); Spec 003 §3.3 points to §7 for every language, and the Jest fixture is corrected by Spec 074.
- **Q9 lists `ThrowsAny` as shape** without saying why. It is the `Exception` type that makes it shape (§7.2 rule 2), or `Assert.Throws<T>` → `Should().Throw<T>()` would read as a weakening.
- **Spec 016's `literal` origin** and this spec's trivial level both need "constant". One definition (§7.3); breakdown's Spec 016 entry updated.

## 20. Implementation phases

Built on `feat/spec-013-csharp-assertions` off `main`, one branch per phase (`phase/spec-013-csharp-assertions/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Spec 012's phase 2 (facts analyzer) must be merged into `main` before phase 1 starts.

| Phase | Branch suffix | Covers | Tests from §15 | Depends on |
|---|---|---|---|---|
| 1. Engine and xUnit | `1-engine-xunit` | §3–§5, §7–§13: table format and loader, row matching, levels, subjects, conditions, parameters, site, helpers, helper calls, imports, unrowed libraries; the xUnit table; the cross-library folders of §14.1 (xUnit cases) and the `xunit` folder. | All but the per-library ones for phases 2–4 and the §14.2 test. | — |
| 2. NUnit and MSTest | `2-nunit-mstest` | §6.2–§6.4: classic tables, the constraint reader, MSTest including `[ExpectedException]`. | `nunit-classic`, `nunit-constraints`, `mstest` folders; row coverage. | 1 |
| 3. Fluent libraries | `3-fluent` | §6.5–§6.6: chains, `And`/`Which`, `Invoking`, name-prefix entry point. | `fluentassertions`, `shouldly` folders; row coverage. | 1 |
| 4. Mock verification | `4-mocks` | §6.7–§6.9: `times` sub-table, call roots, `using` gating. | `moq`, `nsubstitute`, `fakeiteasy` folders; row coverage. | 1 |
| 5. Facts fixtures | `5-facts` | §14.2: the corrections to `samples/facts/` and the golden check. The fixtures mix xUnit, NUnit, FluentAssertions and Moq, so this needs every table. | `TheAnalyzerReproducesTheAssertionPartOfEveryFactsFixture` | 2, 3, 4 |

Phases 2–4 can run in parallel. `EveryTableRowIsUsedByAFixture` runs per table over the folders that exist, so each phase is green on its own. Phase 1 carries the most risk: the level rules and subjects decide XP001's precision for every library, so review its fixtures as closely as the code.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
