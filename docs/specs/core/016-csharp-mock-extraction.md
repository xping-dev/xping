---
spec: "016"
status: in-progress
depends_on: ["003", "009", "012", "013", "014"]
---

# Spec 016: C# Mock, Construction & Value-Origin Extraction

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-016-c-mock-construction--value-origin-extraction) (Q10, Q17). This file says exactly what to build.
> Contract: the `mocks`, `constructions`, `classUnderTest` and `assertion.valueOrigin` of Spec 003's facts for C# (§3.3–§3.5 there), the mock table (§4) and the shared type matching (§9.5). Project: `Xping.Analyzers.CSharp`, plus one enum value and one helper in `Xping.Core/Facts`. Internal: no public schema.
> This spec is syntax-only and reads only the file at hand, as Specs 013–015. [Spec 009 §11](../foundations/009-roslyn-performance-spike.md#11-decision-record)'s census (C2) keeps it per file.

## 1. Summary

XP004 asks "does this test still test the real class?" (Q10). Its two high-confidence signals need facts, not a guess about the class:

- **real replaced by mock**: the old test constructs `X`, the new one mocks `X` or its interface. It needs every **mock** (§5) and every **construction** (§7) with its type;
- **asserting the mock's own return**: an assertion checks a value the test's own mock was told to return. It needs each assertion's **value origin** (§8), traced back through the test's locals to a mock **setup** (§6).

The weak extra is a **class-under-test guess** from the test class name, constructions and the acting call (§9). It only gives info findings (Spec 031) and the "class under test changed" flag (Spec 018).

Rules of thumb, as in Specs 003 and 013: **a fact the analyzer isn't sure of is absent or `unknown`, never guessed**. A wrong `mockReturn` is a false XP004 at its policy level, so that kind needs a setup the analyzer can see; everything less certain is `unknown`. And **matching is by name, never by type**: no compilation, no package references (AGENTS.md).

## 2. Conventions

As Spec 003 §2, Spec 012 §2 and Spec 013 §2 (type name, normalized text). Also:

| Term | Meaning |
|---|---|
| Library | One mocking or fixture API with its own rows: `moq`, `nsubstitute`, `fakeiteasy`, `autofixture`. |
| Mock | A test double created by a library (§5). Spec 003 §3.4's `mock`. |
| Wrapper | Moq's `Mock<T>` and FakeItEasy's `Fake<T>`: the mock is configured through it, and used through `.Object` / `.FakedObject`. |
| Handle | The object code under test calls: `m.Object` of a wrapper, or the variable itself for `Substitute.For`, `A.Fake` and `Mock.Of`. |
| Setup | A configured member of a mock (§6). Spec 003 §3.4's `setup`. |
| Holder | A name (local, parameter, member of the test class) whose value the analyzer knows: a mock, a wrapper, or a construction. |
| Type text | A type as written, each name in it with its namespace, `global::` and alias qualifier dropped, generic arguments kept, as normalized text (Spec 013 §2): `IFeeCalculator`, `IRepository<Order>`, `IDictionary<string,Order>`. |
| Name lookup | Spec 014 §5.2's lookup: the nearest declaration of a name, of any kind, through the test (or followed helper), then the test's class, its enclosing classes and same-file bases. What each kind of declaration gives is this spec's (§5.3, §8.2). |

## 3. Where facts are looked for

- The test's body (Spec 012 §8.2), including lambdas, anonymous methods and local functions declared in it.
- The bodies of same-file helpers the test calls, one level deep, with the call's arguments substituted (Spec 013 §12.1–§12.2): a setup in `ArrangeCalculator(calc, 42.50m)` is the test's setup on `calc`. A helper gives setups and partial marks (`m.CallBase = true;`) on the test's mocks only; its own creations, constructions and members are not listed (a helper that builds the class under test is the factory of §9.3, not a construction).
- **Declarations** of the test's parameters and of the members of its class (and enclosing classes and same-file bases) that the test **uses** by name (§5.3, §7.3). Only the declaration is read (type, initializer): never a constructor, `[SetUp]`, `[TestInitialize]`, `IAsyncLifetime` method or fixture body. Reading a declared type is not data flow; following an assignment into another method is, and the breakdown keeps that out.
- Under Spec 012 §3.2 (P4), facts come from the same tree as the test's other facts.
- A side that is `notAnalyzed` has no tests, so none of these facts.

## 4. Mock table

### 4.1 File

One JSON file embedded in `Xping.Analyzers.CSharp` (`Mocks/mocks.json`), loaded once and validated (§4.4). Data, not code, as Specs 013–015: a reviewer checks a row without reading C#. No user configuration (Spec 005 §6.7).

```json
{
  "libraries": [
    { "library": "moq", "when": { "using": "Moq" } },
    { "library": "nsubstitute", "when": { "using": "NSubstitute" } },
    { "library": "fakeiteasy", "when": "always" },
    { "library": "autofixture", "when": { "using": "AutoFixture" } }
  ],
  "rows": [
    { "id": "moq:new Mock", "library": "moq", "kind": "creation", "form": "new", "type": "Mock",
      "mocked": "typeArg", "handle": "wrapper", "partialWhen": { "initializer": "CallBase" } },
    { "id": "moq:Mock.Of", "library": "moq", "kind": "creation", "form": "static", "member": "Mock.Of",
      "mocked": "typeArg", "handle": "self", "predicate": 0 },
    { "id": "nsubstitute:Substitute.ForPartsOf", "library": "nsubstitute", "kind": "creation", "form": "static",
      "member": "Substitute.ForPartsOf", "mocked": "typeArg", "handle": "self", "partial": true },
    { "id": "moq:Setup", "library": "moq", "kind": "setup", "form": "wrapperCall", "member": "Setup",
      "target": { "lambda": 0 } },
    { "id": "moq:Returns", "library": "moq", "kind": "link", "member": "Returns", "returns": 0 },
    { "id": "moq:CallBase()", "library": "moq", "kind": "link", "member": "CallBase", "callsBase": true },
    { "id": "autofixture:Create<Mock>", "library": "autofixture", "kind": "creation", "form": "call", "member": "Create",
      "mocked": "typeArgInner", "type": "Mock", "makes": "moq", "handle": "wrapper" },
    { "id": "autofixture:Create", "library": "autofixture", "kind": "factory", "form": "call", "member": "Create", "mocked": "typeArg" }
  ]
}
```

### 4.2 Row fields

| Field | Meaning |
|---|---|
| `id` | `<library>:<form as written>`. Unique. The coverage test (§12) counts rows by it. |
| `library` | The library; its `when` gates every row of it (§4.3). |
| `kind` | `creation` (makes a mock, §5.1), `partial` (marks a mock partial after creation, §5.1), `setup` (starts a setup, §6.1), `link` (a call chained after a setup, §6.3), `factory` (an AutoFixture construction, §7.2). |
| `form` | `new` (`new T<…>(…)`, or a target-typed `new(…)` whose declaration writes `T<…>`), `static` (`T.M<…>(…)`; also a `setup` form, `A.CallTo(…)`, which needs no type argument), `call` (`x.M<…>(…)` on any receiver: AutoFixture's creations and factories), `wrapperCall` (`w.M(…)` on a Moq or FakeItEasy wrapper), `handleCall` (`h.M(…)` on a mock's handle, `M` an extension), `receiverCall` (`<call on a handle>.M(…)`: NSubstitute's `sub.Calculate(x).Returns(…)`), `option` (a call inside a creation's options lambda: a `partial` row of the creation's library), `assignment` (`w.P = true;` on a wrapper: a `partial` row). A `link` has no form: it is always `.M(…)` chained on its setup. |
| `type`, `member` | The type name of a `new` (for `typeArgInner`, of the outer type argument: `Mock`), or the member as written (`Mock.Of`, `Setup`, `Returns`). |
| `mocked` | Where the mocked type (for a `factory`, the constructed type) comes from: `typeArg` (the first type argument: `Mock<T>`, `Fake<T>`, `Create<T>`), `typeArgInner` (`Freeze<Mock<T>>`: the inner argument; the call takes no arguments and one type argument whose type name is the row's `type`). |
| `handle` | `wrapper` (the variable holds a wrapper; the handle is its `Object` or `FakedObject` member) or `self` (the variable is the handle). |
| `makes` | On a creation: the library of the mock it makes, when it isn't the row's own (`autofixture:Freeze<Mock>` makes a `moq` mock, §4.3). |
| `partial` | `true`: this creation is always partial. |
| `partialWhen` | On a creation: `{ "initializer": "CallBase" }`, an object initializer member set to `true` that makes it partial. Option calls (`CallsBaseMethods`, `Wrapping`) are `partial` rows with form `option`. |
| `predicate` | On `Mock.Of`: the argument index of the LINQ-to-mocks predicate (§6.1). |
| `target` | On a setup: where the configured member is: `{ "lambda": i }` (argument `i`'s lambda body) or `"receiver"` (the call or member access the row is chained on). |
| `returns` | On a link or setup: the argument index of the configured return. `restMany: true` on an index row means more arguments after it are further values, so the call reads as `many` (NSubstitute's `Returns(a, b)` and `ReturnsForAnyArgs(a, b)`); without it they are options and the index still holds the value (Moq's `ReturnsAsync(value, delay)`), `"none"` (configures no return: `Throws`, `DoesNothing`, `Callback`, `Verifiable`), `"many"` (several values: `SetupSequence`, `ReturnsNextFromSequence`), or `"null"` (configures a `null` return: `ReturnsNull`). On a setup, links after it still apply; any `many` makes the fact's `returns` absent. |
| `callsBase` | On a link: the member runs the real code (§6.4). |
| `restMany` | On an index `returns` row: arguments after the index are further values (see `returns`). |
| `needsLink` | On a setup: it is one only when a link of its library follows it (FakeItEasy's `A.CallTo(…)` and `CallsTo(…)`, NSubstitute's `When(…)`); calls between it and the link that no row matches are skipped (`.WithAnyArguments()`). |
| `until` | On a factory: the call that ends its chain (`Build<T>()…Create()`); the construction is that call. |

### 4.3 Matching

- A library's rows apply when its `when` holds: the file has `using <ns>;` or a `using` of a sub-namespace (`global using` too), as Spec 013 §4.2 gates Moq and NSubstitute. FakeItEasy's `A.Fake` and `A.CallTo` are distinctive, so it always applies. A `using` in another file is not seen (§15, Spec 009 C2).
- A row matches by its form and name, as Spec 013 §4.3 matches entry points: type names (Spec 013 §2) for `new` and `static`, the member name for calls. An `await`, a `.ConfigureAwait(…)` and a `!` are ignored.
- A `wrapperCall`, `handleCall` or `receiverCall` matches only when its receiver resolves (§5.3, §8.2) to a mock of the row's library. `signature.Returns(x)` on an unknown receiver is nothing.
- AutoFixture's `Create<Mock<T>>` and `Freeze<Mock<T>>` match both a creation row and a factory row: the creation row wins (§7.2). The creation row is AutoFixture's (gated by `using AutoFixture`), but the mock it makes is a Moq mock (`library: moq`), so Moq's setup rows read it when Moq is in play too. No other call may match two rows; the coverage fixtures check it.
- Moq's `MockRepository` is out of scope in v1: a `Create<T>()` whose receiver resolves to a holder of `new MockRepository(…)` is nothing, neither a mock nor a factory construction (§15).
- A call no row matches is nothing. There is no "unrecognized mock": a missed setup only makes a value origin `unknown`.

### 4.4 Validation

The loader refuses the table (a test failure; the table is embedded) when: a field, kind or form is unknown; two rows share an `id`; a row's library (or `makes`) isn't declared; a `creation` has no `mocked` or `handle`; a `setup` has no `target`; a `link` has neither `returns` nor `callsBase`; a row's form doesn't fit its kind (§4.2's `form`).

## 5. Mocks

### 5.1 Creations

| Library | Creation | Handle | Partial |
|---|---|---|---|
| `moq` | `new Mock<T>(…)`, `new Mock<T>(…) { … }`, `Mock<T> m = new(…)` | wrapper (`m.Object`) | `CallBase = true` in the initializer, or `m.CallBase = true;` in the test or a followed helper |
| `moq` | `Mock.Of<T>()`, `Mock.Of<T>(predicate)` | self | never |
| `nsubstitute` | `Substitute.For<T>(…)`, `Substitute.For<T1, T2, …>(…)` (type `T1`) | self | never |
| `nsubstitute` | `Substitute.ForPartsOf<T>(…)`, `Substitute.ForTypeForwardingTo<TI, TC>(…)` (type `TI`) | self | always |
| `fakeiteasy` | `A.Fake<T>()`, `A.Fake<T>(options)` | self | options lambda calls `CallsBaseMethods()` or `Wrapping(…)` |
| `fakeiteasy` | `new Fake<T>(…)` | wrapper (`f.FakedObject`) | as `A.Fake` |
| `moq` (row in `autofixture`) | `fixture.Freeze<Mock<T>>()`, `fixture.Create<Mock<T>>()` | wrapper | as `new Mock<T>` (no initializer) |

A mock is a fact only when it has a **variable**: the local it initializes, the simple name or `this.` member it is assigned to, or the member or parameter it is declared as (§5.3). A mock created inline as an argument (`new FeeCalculator(Mock.Of<IRepo>())`) has no handle the test can call again, so no setup or value can be traced to it: it is not written (§15).

`type` is the mocked type's type text (§2). `partial: true` also when a setup's link or a FakeItEasy call configures the base method for one member (§6.4): some real code then runs on the mock.

### 5.2 Mock of a type parameter

`new Mock<TService>()` in a generic test: the type text is `TService`. It is kept, as Spec 003's catalog keeps a construction of `TRule`; §9.1 drops type parameters from the class-under-test guess.

### 5.3 Members and parameters

A name that the test (or a followed helper) uses and that resolves by name lookup (§2) to a declaration outside the body is a mock when:

| Declaration | Mock? |
|---|---|
| A field, auto-property or test parameter whose **declared type** is `Mock<T>` or `Fake<T>` (Moq or FakeItEasy in play) | Yes, a wrapper of `T`, however it is assigned: the type says it is a mock. Partial only when its initializer says so. |
| A field or auto-property whose **initializer** is a creation of §5.1, and that is never assigned in the file outside its declaration (Spec 014 §5.2's rule for `readonly` fields) | Yes, as that creation. |
| Anything else (an interface-typed field assigned `Substitute.For<T>()` in the constructor) | No: the analyzer would have to follow the constructor. |

The mock's `variable` is the member or parameter name, `this.` dropped. Each test that uses it lists it; one that doesn't, doesn't. A member's setups in a constructor or `[SetUp]` are not read (§3), so the test lists only the setups it makes itself.

## 6. Setups

### 6.1 Forms

| Library | Setup | Member | Returns |
|---|---|---|---|
| `moq` | `w.Setup(m => …)`, `w.SetupGet(m => …)` with its links | the lambda body's member path (§6.2) | the `Returns`/`ReturnsAsync` link's argument |
| `moq` | `w.SetupSequence(m => …)` with its links | as above | `many` |
| `moq` | `w.SetupProperty(m => m.P, value)` | `P` | `value` |
| `moq` | `Mock.Get(h).Setup(…)`, where `h` resolves to a Moq handle | as `Setup` | as `Setup` |
| `moq` | `Mock.Of<T>(m => m.A == x && m.B(…) == y)` | one setup per `==` part whose left side is a member path of `m` | the right side |
| `nsubstitute` | `h.M(…).Returns(v)`, `h.P.Returns(v)`, `.ReturnsForAnyArgs(v)`, `.ReturnsNull()`, `h.Configure().M(…).Returns(v)` | the member path between `h` (or `Configure()`) and `Returns` | `v`; `null` for `ReturnsNull`; `many` for `Returns(a, b, …)`; a lambda gives none |
| `nsubstitute` | `….Throws(…)`, `.ThrowsAsync(…)`, `.ThrowsForAnyArgs(…)` (`NSubstitute.ExceptionExtensions`); `h.When(x => x.M(…)).Do(…)`, `WhenForAnyArgs` | as above; for `When`, the lambda's member path | none |
| `fakeiteasy` | `A.CallTo(() => h.M(…))` with a `Returns`, `ReturnsLazily`, `Throws`, `DoesNothing`, `Invokes` or `ReturnsNextFromSequence` link | the lambda's member path | `Returns(v)`: `v`; `ReturnsNextFromSequence`: `many`; others none |
| `fakeiteasy` | `f.CallsTo(m => …)` on a `Fake<T>` wrapper, with the same links | as `A.CallTo` | as `A.CallTo` |

A setup belongs to the mock its receiver (or lambda body's root) resolves to. One that resolves to no mock is nothing. `A.CallTo(…)` followed by `MustHave…`/`MustNotHave…` is a verification: Spec 013 §6.9 owns it, and it is not a setup. Moq's `Verify…`, NSubstitute's `Received…` likewise (Spec 013 §6.7–§6.8). `SetupSet`, `SetupAllProperties`, `Protected().Setup(…)` and `A.CallToSet` configure no readable return: nothing.

### 6.2 Member path

As Spec 013 §8.4: the member path the lambda body reaches from its parameter (`c => c.Calculate(It.IsAny<Order>())` → `Calculate`; `c => c.Inner.Rate` → `Inner.Rate`), or from the handle for NSubstitute and FakeItEasy (`calc.Calculate(order)` → `Calculate`). Arguments and generic arguments are not part of it. Overloads share a member path (§15).

### 6.3 Returns

`returns` is written exactly as Spec 013 §10.2 writes an expected value (fingerprint, `literal`), so `Returns(42.50m)` and `Assert.Equal(42.50m, fee)` have the same fingerprint `42.5`. Locals are not resolved (`Returns(expected)` has fingerprint `expected`). Absent when the setup configures no return, configures `many`, or the argument is a lambda or method group (a simple name that is no local, parameter or member but a method or local function declared in this file: `Returns(ComputeFee)`). `ReturnsAsync(v)` reads `v`. `Returns(Task.FromResult(v))` reads its tokens, `Task.FromResult(v)`: only `ReturnsAsync` is a row that unwraps a task.

### 6.4 Not setups

A setup whose link (Moq `.CallBase()`, FakeItEasy `.CallsBaseMethod()`) or option makes the member run the real code is **not** a setup: its value comes from real code. It makes the mock `partial` (§5.1).

## 7. Constructions

### 7.1 `new`

Every object creation in the places of §3 is a construction with `via: new`, except:

- a mock creation (§5.1): `new Mock<T>()`, `new Fake<T>()`. By its form, whether or not its library is in play: without `using Moq`, `new Mock<T>()` is neither a mock nor a construction;
- an array (`new T[…]`, `new[] { … }`), an anonymous object (`new { … }`), a `with` expression, a delegate creation;
- a target-typed `new(…)` whose type isn't written in the same declaration (`FeeCalculator calc = new(…)` and a field `private readonly FeeCalculator _calc = new(…)` give `FeeCalculator`; `Pay(new(…))` gives nothing).

Exception creations, collections and value types are constructions too: the list is not filtered, so nothing is guessed. They only matter when they win the guess (§9), which needs a name or an acting call, and for Spec 031's "real replaced by mock", which counts only an old construction that receives an acting call (§9.3): a construction that is only passed into another one is a dependency, and mocking a dependency doesn't fire.

### 7.2 `factory`

With AutoFixture in play (§4.3): `<receiver>.Create<T>()`, `<receiver>.Freeze<T>()` (one type argument, no arguments), and a `<receiver>.Build<T>()…Create()` chain are constructions of `T` with `via: factory`. Except:

- `T` is `Mock<U>`: a Moq mock of `U` (§5.1);
- `T`'s last name is an interface name (`I` then an uppercase letter): AutoFixture only builds an interface through an auto-mocking customization, so the object is likely a mock. Nothing is written; a guess either way would be wrong half the time.

`CreateMany<T>()` makes a collection: nothing.

### 7.3 `declared`

A local, a test parameter or a used member (§5.3) **named** `sut`, `subject` or `systemUnderTest` (ignoring case and one leading `_`) with a **declared type** is a construction of that type with `via: declared`, unless:

- its declared type is `var`, `Mock<…>` or `Fake<…>`;
- its initializer is already a construction (`via: new` or `factory`) or a mock: that fact wins. So does a construction or mock the test assigns to it (`sut = new FeeCalculator(…);`): any construction or mock whose holder it is;
- its initializer traces (§8.2) to a mock's `wrapper` or `handle` (`IFeeCalculator sut = mock.Object;`), or §5.1/§5.3 make it a mock holder wherever the mock is assigned (`_sut = Substitute.For<IFeeCalculator>();` in the test): it is the mock;
- it is a test parameter whose declared type's last name is an interface name: AutoFixture's auto-mocking fills it with a mock, as §7.2 says.

The name is the author saying "this is the real object under test", so `private readonly IFeeCalculator _sut;` set in a constructor counts. It is the one case where a value set outside the test is trusted, and only by name.

### 7.4 Variable

`variable` is the local the construction initializes, the simple or `this.` name it is assigned to, or the member or parameter it is declared as. A construction nested in an argument or initializer has none (`new FeeCalculator(new InMemoryFeeRepository(…))`: the repository has no variable).

## 8. Value origin

### 8.1 Which assertions

Every assertion (Spec 013) with a `subject` of aspect `value` or `count` gets a `valueOrigin`. The **traced expression** is the subject's syntax after Spec 013's own steps: the swap of §7.3 there, count folding (§8.2 there: `items.Count` is traced as `items`), the condition's root (§9 there) and helper substitution (§12.2 there, names looked up in the scope they came from). Spec 013 exposes it (§13).

No `valueOrigin` for an assertion without a subject, or with aspect `throws` or `calls`: those check behaviour, not a value (Spec 003 §3.3's "absent" means "not computed" there).

### 8.2 Trace

The trace gives each expression one **state**; the first row that applies decides. Parentheses, casts, `!`, `await` and `.ConfigureAwait(…)` are looked through.

| Expression | State |
|---|---|
| A constant (Spec 013 §7.3, `ConstantValues`) | `literal` |
| A name: a type declared in this file (a builder, a nested fake) | `static` |
| A name: a holder of a mock (§5.1, §5.3) that is written only once (a local: by its declaration or one assignment, never again; a member: as §5.3 says) | `wrapper(m)` or `handle(m)`, by the row's `handle`; `m` is the mock's `variable` |
| A name: a holder of a construction (§7), written only once in the same sense; or a `declared` holder (§7.3), however it is assigned | `real` |
| A name: a local with an initializer, never written again (Spec 013 §7.3), or a `using` variable | its initializer's state |
| A name: a `foreach` variable | the collection's state, but `unknown` for `literal` |
| A name: a pattern variable (`x is Foo f`) | the tested expression's state, but `unknown` for `literal` |
| A name: a deconstructed local (`var (a, b) = e`) | `e`'s state (for a tuple literal, the matching element's), but `unknown` for `literal` |
| A name: anything else found by lookup (a holder or local written again, an `out var`, a `catch` variable, a lambda parameter, a test parameter that holds no construction or mock, any other member) | `unknown` |
| A name not found in this file | `static`: a type, or a member declared in another file |
| `w.Object` / `w.FakedObject` with `w` in state `wrapper(m)` | `handle(m)` |
| `Mock.Get(h)` (Moq in play) with `h` in state `handle(m)` | `wrapper(m)` |
| `x.Object` / `x.FakedObject` with `x` in any other state | `unknown`: it looks like a mock the analyzer can't see |
| A member chain from a handle, `h.P1.….Pn` or `h.P1.….Pn(…)`, with `h` in state `handle(m)` | `mockReturn(m)` for the shortest prefix `h.P1.….Pk` whose path `P1.….Pk` is a setup's member path (§6.2) on `m`, the rest of the chain read by the rows below (`c.Inner.Rate` set up reads `calc.Object.Inner.Rate` as `mockReturn`); `unknown` when no prefix is set up |
| `r.P` (no call) with `r` in state `mockReturn(m)` | `mockReturn(m)`: a member of the configured return |
| `r.M(…)` with `r` in state `mockReturn(m)` | `unknown`: a method on the returned object may be real code |
| `r.P`, `r[i]` with `r` in state `real` | `real` |
| `r.M(…)` with `r` in state `real`, `literal` or `static` | `real` |
| `r.P`, `r[i]` with `r` in state `static` | `static` |
| An object creation that is not a mock creation | `real` |
| A mock creation not held by a name (inline) | `unknown` |
| `M(…)` without a receiver (a method of the test class, a local function, a `using static` import) | `unknown` |
| `?.` | as `.` |
| Anything else (arithmetic, interpolation, `?:`, `switch`, a lambda, a tuple, a collection expression) | `unknown` |

`literal` comes only from the first row, so it agrees with Spec 013's trivial level (§7.3 there). A constant reached through a `foreach`, pattern or deconstruction row (`var (a, b) = (1, 2)`, `foreach (var c in "abc")`) is `unknown`: Spec 013 doesn't call such a name constant.

Only a setup that **configures a return** counts: its row (or link) has a `returns` index or `many`, whatever the fact's `returns` field shows (`Returns(x => …)` counts; `Throws`, `Callback`, `When(…).Do(…)`, `Invokes`, `DoesNothing` don't, since on a partial mock the real member may still run). For a full mock, such a setup counts wherever it is in the test or a followed helper: a full mock never runs real code. For a partial mock, it counts only when (a) it starts before the traced member access or call in source order (before the setup, the real member ran), and (b) the setup's arguments are all "any" matchers (`It.IsAny<T>()`, `Arg.Any<T>()`, `A<T>.Ignored`, `A<T>._`, `…WithAnyArgs`) and as many as the call's: a call that doesn't match an argument-specific setup, or another overload, runs the real member. A setup in a followed helper is placed at the helper's call site in the test. A `Mock<T>`/`Fake<T>`-typed member whose creation isn't seen (§5.3) is treated as partial for this rule: its `CallBase` may be set where the analyzer doesn't look. A name may lead through at most 8 names (Spec 014 §5.2's limit); a cycle or a ninth name is `unknown`.

### 8.3 From a state to a fact

| Final state | `valueOrigin` |
|---|---|
| `literal` | `{ kind: literal }` |
| `mockReturn(m)` | `{ kind: mockReturn, mock: m }`, `m` the mock's `variable` |
| `real` | `{ kind: realCall }` |
| `static`, `unknown`, `wrapper(m)`, `handle(m)` | `{ kind: unknown }` |

`realCall` means "a call or construction whose value isn't traced to a mock's handle or setup". A mock passed in as a dependency (`new FeeCalculator(repo.Object)`) doesn't count: the value still comes from the real class. A base-class mock from another file reads as `static`, so calls on it read `realCall`. No rule fires on `realCall` (Spec 031 reads only `mockReturn`), so the error is safe. A static member read without a call (`Sandbox.RatesAge`) stays `unknown`: no code was seen to run.

### 8.4 Examples

| Test | Asserted | Origin |
|---|---|---|
| `var calc = new FeeCalculator(TaxTable.Default); var fee = calc.Calculate(order);` | `fee` | `realCall` |
| `var calc = new Mock<IFeeCalculator>(); calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m); var fee = calc.Object.Calculate(order);` | `fee` | `mockReturn`, `calc` |
| `var calc = new Mock<FeeCalculator>(…) { CallBase = true }; calc.Setup(c => c.DiscountFor(…)).Returns(0.10m); var fee = calc.Object.Calculate(order);` | `fee` | `unknown` (partial, `Calculate` not set up) |
| `var repo = new Mock<IRepo>(); repo.Setup(…); var calc = new FeeCalculator(repo.Object); var fee = calc.Calculate(order);` | `fee` | `realCall` (the mock is a dependency) |
| `var sub = Substitute.For<IFeeCalculator>(); sub.Calculate(Arg.Any<Order>()).Returns(42.50m);` then `sub.Calculate(order).Should().Be(42.50m)` | `sub.Calculate(order)` | `mockReturn`, `sub` |
| `var limit = 10; Assert.True(limit > 0);` | `limit` | `literal` |
| `foreach (var price in Catalog.Load().Prices) Assert.True(price.Amount > 0);` | `price.Amount` | `realCall` |

## 9. Class under test

### 9.1 Candidates

A **candidate** is a type with the signals Spec 003 §3.5 lists, in its fixed order:

- `name`: the test class name says so (§9.2);
- `construction`: the test has a construction of it (§7, any `via`);
- `actingCall`: an acting call (§9.3) runs on a holder of it: a construction, or a **partial** mock. A full mock runs no real code, so it is never a candidate.

Candidates are grouped by type text without generic arguments (`Repository<Order>` and `Repository<Invoice>` are one candidate). A type parameter of the test's class or method (`TRule`) is never a candidate.

### 9.2 Name

The test's declaring class, or the nearest enclosing class, whose name ends with `Tests`, `Test`, `Specs`, `Spec`, `Should` or `Fixture` (ordinal, longest first) gives the name `N`: the class name without the suffix (`FeeCalculatorTests` → `FeeCalculator`). No name when `N` is empty, when that class is generic (`PriceRuleTests<TRule>` names a family; the class under test is its type argument), or when neither `N` nor `I` + `N` is a token of the test's body (Spec 012 §8.2 tokens, so a local named `N` doesn't count) or of the declared type of a member or parameter the test uses (§5.3, §7.3; `private readonly IFeeCalculator _sut;`): `SiteTests` with no `Site` in its body names nothing.

`N` gets the `name` signal on every candidate whose type matches it by `TypeNames.Matches` (§9.5) after `WithoutTypeArguments`, so a `declared` `IFeeCalculator _sut` in `FeeCalculatorTests` gets it. When none does, `N` is a candidate of its own.

### 9.3 Acting calls

The calls the test acts through:

1. For each assertion of §8.1, the first invocation its trace (§8.2) reaches, where "first" means the one that runs first: the innermost, since a call's receiver is traced before the call. For each assertion with aspect `throws`, the throwing call (Spec 013 §8.3) when it is an invocation. So `var fee = calc.Calculate(order); Assert.Equal(42.50m, fee);` acts through `calc.Calculate(order)`, `Assert.Throws<T>(() => sut.Pay(x))` through `sut.Pay(x)`, and `var number = generator.Next(); Assert.Equal("INV-000001", number.ToString());` through `generator.Next()` (Spec 003's `renamed-reformatted`), not `number.ToString()`. A factory call of §7 is a construction, not an acting call on its receiver: `fixture.Create<FeeCalculator>().Calculate(order)` acts through `Calculate`. Without `using AutoFixture`, `fixture.Create<T>()` is a plain call, and acts on `fixture`.
2. When step 1 gives none: the last top-level statement of the body, before its first assertion or helper call (Spec 013 §12.3), that is an invocation (awaited or not) as an expression statement or a local's initializer, and is not a setup, verification, assertion, helper call, or a bare construction or factory call (an invocation on one, `new FeeCalculator(t).Calculate(o);`, counts). So `publisher.Publish(…); gateway.Verify(…);` acts through `publisher.Publish(…)`, and `var refund = service.Refund(…); AssertionHelpers.AssertRefund(refund, …);` through `service.Refund(…)`.

The call's receiver is followed leftwards, looking through `ConfigureAwait(…)` and `WaitAsync(…)` (task wrappers), and through names by §8.2 (a local whose initializer is a name or member access is followed to it; `var sut = calculator;` leads to `calculator`). It stops at the first of:

- a construction of §7: an object creation or factory call, or a name that holds one (§8.2's holder rows, or a `declared` holder). The call runs on it. So `new FeeCalculator(table).Calculate(order)` and `fixture.Create<FeeCalculator>().Calculate(order)` run on that construction, never on `fixture`, and `var rule = fixture.Create<TRule>(); rule.Apply(p)` runs on `rule`'s;
- any other invocation, inline or as a local's initializer: a call on `builder.Build()` runs on no construction. Under step 1's innermost rule, `builder.Build().Calculate(o)` and `var calc = builder.Build(); calc.Calculate(o)` both act through `builder.Build()`, which runs on `builder`. Both forms of one test give one answer;
- a name that leads nowhere further: the call runs on that name, as before (`importer.ImportAsync(…).WaitAsync(…)` runs on `importer`). Static receivers (`Catalog.Load()`) give no signal: a type name and another file's member look alike.

Every construction an acting call runs on, directly or through its holder, is written with `actedOn: true` (Spec 003 §3.5). Spec 031's "real replaced by mock" reads it (Spec 031 §5.1; this spec's §7.1): the guess writes one winner or none, and that signal must not depend on it.

### 9.4 Pick and confidence

1. Drop candidates that have neither `name` nor `actingCall`: a construction alone is usually test data (`new Order(…)`).
2. Keep those with the most signals. If more than one is left, keep the one with `name`. If still more than one, there is no guess (`classUnderTest` absent).
3. `confidence` is `high` for three signals, `medium` for two, `low` for one.
4. `type` is the type text of its construction or partial mock (the first by span), else `N`.

| Test | Guess |
|---|---|
| `FeeCalculatorTests`: `new FeeCalculator(…)`, `calc.Calculate(order)` asserted | `FeeCalculator`, high, name + construction + actingCall |
| Same class, `new Mock<IFeeCalculator>()`, `calc.Object.Calculate(order)` asserted | `FeeCalculator`, low, name |
| Same class, `new Mock<FeeCalculator>(…) { CallBase = true }`, `calc.Object.Calculate(…)` asserted | `FeeCalculator`, medium, name + actingCall |
| `ParameterTests`: `new CurrencyConverter(…)`, `converter.ConvertToUsd(…)` asserted | `CurrencyConverter`, medium, construction + actingCall |
| `PriceRuleRegistryTests`: `Assert.NotEmpty(PriceRuleRegistry.Default.Rules)` | `PriceRuleRegistry`, low, name |
| `SiteTests`: `var catalog = Catalog.Load();` | none |

### 9.5 Type matching (`Xping.Core/Facts/TypeNames`)

Q10 decided "exact, with an optional interface prefix, never a substring". One language-neutral helper, used here and by Spec 031:

- `TypeNames.Matches(a, b)`: `a == b`, or `a == "I" + b`, or `b == "I" + a`, ordinal, on the whole type text (generic arguments included). `IFeeCalculator` ↔ `FeeCalculator` match; `IRepository<Order>` ↔ `Repository<Order>` match; `IFeeCalculatorRepository` ↔ `FeeCalculator` don't; `IRepository<Order>` ↔ `Repository<Invoice>` don't.
- `TypeNames.WithoutTypeArguments(t)`: the text before the first `<` (§9.1 grouping, §9.2).

Same-named types in different namespaces match (Spec 003 §12).

## 10. Spans and order

| Fact | Span |
|---|---|
| Mock | The creation (`new Mock<IFeeCalculator>()`, with its object initializer; `Substitute.For<IFoo>()`; `fixture.Freeze<Mock<IFoo>>()`). For a member or parameter without a creation, its declarator (a property: its name, to the end of its initializer if it has one) or the parameter without attributes. |
| Setup | The whole chain, from its receiver to its last link, without `;` (`calculator.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m)`). A `Mock.Of` predicate part: the `==` expression. |
| Construction | The creation; for `factory`, the factory invocation (`fixture.Create<TRule>()`, `new Fixture().Create<PriceRuleRegistry>()`); for `declared`, the declarator or parameter. |

A mock's `text` is the source at its span (Spec 003 §2). Order is by span (Spec 003 §2). A member's facts keep their span in the member's declaration, outside the test, as a helper's assertions do. These match the spans of Spec 003's hand-written fixtures (`problem2-hollowed`, `q10-dependency-mocked`, `catalog`).

## 11. Fixtures

### 11.1 Mock cases (`samples/mocks/`)

One folder per case with `old.cs`, `new.cs` and `expected.json`: for each side, each test's `name`, `mocks`, `constructions`, `classUnderTest`, and for each assertion its `span` and `valueOrigin`, in Spec 003's JSON form and canonical order. Phase 1 writes `name`, `mocks` and `constructions`; phase 2 adds the rest and regenerates the phase 1 folders. The pair shows the real form (old) next to the mocked form (new), so each folder is also an XP004 input. Generated by an explicit test (`RegenerateMockFixtures`, run by hand) and reviewed line by line in the PR.

| Folder | Shows |
|---|---|
| `moq` | Every Moq row: `new Mock<T>` with and without `CallBase = true`, `m.CallBase = true;`, `Mock.Of<T>` with a predicate (and a nested `m.A.B == x` part), `Mock.Get(h).Setup`, `repository.Create<T>()` on a `MockRepository` (nothing); a nested setup `c => c.Inner.Rate`; `Setup`, `SetupGet`, `SetupSequence`, `SetupProperty`, `Mock.Get(h).Setup`; `Returns(literal)`, `Returns(local)`, `Returns(lambda)` (no returns), `ReturnsAsync`, `Throws`, `Callback(…).Returns(…)`; `.CallBase()` (no setup, partial); `SetupSet` (nothing). |
| `nsubstitute` | `For`, `For<T1, T2>`, `ForPartsOf`, `ForTypeForwardingTo`; `Returns`, `ReturnsForAnyArgs`, `ReturnsNull`, `Returns(a, b)` (no returns), `Returns(lambda)`, a property setup, `Configure()`, `When(…).Do(…)`, `Throws`; `Received()` (not a setup). |
| `fakeiteasy` | `A.Fake<T>()`, with `CallsBaseMethods()` and `Wrapping(…)`; `new Fake<T>()` with `CallsTo`; `A.CallTo(…)` with each link; `CallsBaseMethod()` (no setup, partial); `MustHaveHappened()` (not a setup). |
| `autofixture` | `Create<T>`, `Freeze<T>`, `Build<T>()…Create()`, `Create<Mock<T>>`, `Freeze<Mock<T>>`, `Create<IFoo>` (nothing), `CreateMany<T>` (nothing), a `Setup` on a frozen `Mock<T>` (a Moq setup), the same calls without `using AutoFixture` (nothing). |
| `constructions` | `new` with arguments and an initializer, nested (no variable), target-typed with and without a written type; arrays, anonymous objects, `with` (nothing); a mock creation (a mock, not a construction); `declared` for a local, a parameter and a field named `sut`, `_sut`, `Subject`, `systemUnderTest`; `var sut = CreateSut();` (nothing); `IFoo sut = mock.Object;` and an `IFoo sut` test parameter (nothing). |
| `members` | A `Mock<T>` field assigned in the constructor; a field with a `Substitute.For` initializer; one also assigned in a method (not a mock); a construction initializer; a member of a same-file base; a `Mock<T>` test parameter (AutoFixture `[Frozen]`); a member the test doesn't use (not listed). |
| `value-origin` | Every row of §8.2 and each example of §8.4: literal and constant local; a mock return through zero, one and two locals; `var h = m.Object;` then `h.M()`; a property setup; `Mock.Of`; a full and a partial mock without a setup for the member (`unknown`); a property and a method on a mock return; a static call and a static property; a construction asserted itself; `foreach`, a pattern variable, deconstruction, `out var`; a local written again; a mock local reassigned to a real object (`unknown`); a partial mock set up after the call (`unknown`) and before it (`mockReturn`), with an argument-specific setup and with another overload (`unknown`), from a helper called after the call (`unknown`); a `Mock<T>` field assigned in the constructor and set up after the call (`unknown`); `When(…).Do(…)` and `Throws` setups (`unknown`); a same-file type's static call; a constant through deconstruction, `foreach` and a pattern (`unknown`); a ninth name; a test parameter; arithmetic; a helper with substitution; a setup in a same-file helper; a count subject; `throws` and `calls` assertions (no `valueOrigin`). |
| `class-under-test` | Each row of §9.4's table; every suffix; a nested test class; a generic test class; a name not in the body; a construction alone (no guess); a tie (no guess); a tie broken by the name; a type parameter; the fallback acting call; a static acting call (no signal). |
| `imports` | Moq and NSubstitute without their `using` (nothing); a `using` of a sub-namespace; FakeItEasy without one (read). |
| `negative` | The breakdown's negative cases: `FeeCalculatorTests` mocking `IFeeCalculatorRepository` (a mock, no type match with the guessed `FeeCalculator`); a mocked dependency of a real `FeeCalculator` (`realCall`, high guess); a partial mock of the class (`partial: true`, medium guess). |

### 11.2 Spec 003's facts (`samples/facts/`)

Golden output for the fields this spec owns: for every C# fixture side, the analyzer's `mocks`, `constructions`, `classUnderTest` and each assertion's `valueOrigin` equal the fixture's. Problem 2 (`problem2-hollowed`) is the acceptance case: the old test has a `FeeCalculator` construction and `realCall` origins; the new one has `Mock<IFeeCalculator>` and `fee` traced to its setup. The hand-written fixtures differ from this spec in six places, corrected in phase 2 (§17; none changes a field's meaning, so `factsVersion` stays):

- `catalog`, `PriceRuleRegistryTests.Find_KnownName_ReturnsTheRule`: `rule` comes from `registry.Find(…)` on the factory-built `registry`, an acting call (§9.3). The guess becomes `high` with `name`, `construction`, `actingCall`.
- `catalog`, `Default_HasRules`: `Assert.NotEmpty(PriceRuleRegistry.Default.Rules)` has a `count` subject and gains `valueOrigin: unknown` (a static property, §8.2).
- `disabled` (old side, all three tests) and `not-analyzed` (old side): `Receipt.For(…)` and `TaxTable.Default` name the class in the body, so each test gains `classUnderTest` `Receipt` / `TaxTable`, `low`, from `name` (§9.2), as `Default_HasRules` already has.
- `problem1-timeout` (both sides): `using var cts = new CancellationTokenSource(…)` is a construction (§7.1: the list is not filtered), so each side gains `CancellationTokenSource`, variable `cts`, `via: new`. The guess is unchanged (a construction alone).
- `catalog`: a new `ParameterTests` test with a `_sut` field gives a `via: declared` construction, so every closed enum value keeps a fixture (Spec 003 §9).
- Every C# fixture: each construction an acting call runs on gains `actedOn: true` (§9.3). Spec 031 phase 1 may add these first (Spec 031 §10.1); this phase then checks them.

## 12. Tests (`Xping.Analyzers.CSharp.Tests`)

- `EveryMockFixtureMatchesItsExpectedFile` (§11.1) / `EveryMockFolderTheSpecListsExists`
- `TheAnalyzerReproducesTheMockPartOfEveryFactsFixture` (§11.2)
- `TheProblem2FixtureTracesFeeToTheMockSetup`: old `realCall` with a `FeeCalculator` construction; new `mockReturn` on `calculator`, with the setup's return `42.5`.
- `EveryMockRowIsUsedByAFixture`: the extractor reports the rows it matched (an internal hook); over all §11.1 sources, every row is used at least once.
- `TheMockTableLoadsAndValidates` / `AnInvalidMockTableIsRefused` (one in-test table per §4.4 rule)
- `LibrariesApplyOnlyWhenInPlay` / `ACallOnAnUnknownReceiverIsNotASetup`
- `AMockWithoutAVariableIsNotWritten` / `AMockTypedMemberIsAMockHoweverItIsAssigned` / `AMemberAssignedOutsideItsDeclarationIsNotRead`
- `CallBaseMakesAMockPartial` / `ACallBaseSetupIsNotASetup`
- `AnInterfaceFromAutoFixtureIsNotAConstruction` / `ASutNamedDeclarationIsADeclaredConstruction`
- `MockReturnNeedsASetupForThatMember` / `APartialMockWithoutASetupIsUnknown` / `AMethodOnAMockReturnIsUnknown` / `ADependencyMockGivesRealCall` / `AStaticPropertyIsUnknown` / `ANinthNameIsUnknown`
- `ThrowsAndCallsAssertionsHaveNoValueOrigin` / `EveryValueOrCountSubjectHasAValueOrigin`
- `TheLiteralOriginAndTheTrivialLevelAgree`: over every §11.1 and Spec 013 §14.1 source, an assertion is `trivial` because of a constant subject exactly when its origin is `literal`.
- `ActedOnMarksTheConstructionsActingCallsRunOn` (through a holder, a `declared` member and an inline creation; never a construction only passed as an argument) / `AConstructionAloneIsNoGuess` / `AFullMockIsNeverACandidate` / `AGenericTestClassNamesNothing` / `ANameNotInTheBodyNamesNothing` / `ATieIsNoGuess`

`Xping.Core.Tests`: `TypeNamesMatchExactlyOrWithAnInterfacePrefix` (§9.5's examples, both directions, generic arguments, no substring), and the round-trip and `TheFixturesUseEveryField` tests cover `via: declared` once the catalog has it.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Analyzers.CSharp/Mocks/` | New: `mocks.json` (§4, §5, §6, §7.2) as an embedded resource; `MockPatterns` (load, validate, index); `MockFile` (per tree: libraries in play, creation and factory matching, writes per name); `MockScope` (per test: locals, used members, holders, §8.2's name rows); `TypeText` (§2); `MockExtractor` (§3, §5, §6, §10); `ConstructionExtractor` (§7); `ValueOriginTracer` (§8); `ClassUnderTestGuesser` (§9). |
| `Xping.Analyzers.CSharp/Assertions/` | Spec 013's extractor exposes, per assertion with a subject, the traced expression of §8.1 (after swap, count folding, condition root and helper substitution, with the scope of each name) and the throwing call; its `HelperResolver` follows helpers for setups too ("holds something" as Spec 014 §10 already parameterizes it); `ConstantValues` and the "never written again" check are shared. Internal. |
| `Xping.Analyzers.CSharp/Timeouts/` | Spec 014's name lookup (§5.2 there) is shared, with the per-kind result left to the caller. Internal. |
| `Xping.Analyzers.CSharp/CSharpTestAnalyzer` | Fills `mocks`, `constructions`, `classUnderTest` and `valueOrigin`; its `TODO(spec)` narrows to the specs still open. |
| `Xping.Core/Facts/MockFact.cs`, `AssertionFact.cs`, `FactsJson` | `ConstructionVia.Declared` (`declared`); `ConstructionFact.ActedOn` (§9.3), if Spec 031 hasn't added it; the docs of `MockFact` and `ConstructionFact` say "creates or uses" (§5.3, §7.3), `MockFact.Span` says "the creation, or the declarator or parameter" (§10); the `ValueOriginKind` docs follow §8.3 (`MockReturn`: a member with a setup that configures a return; `RealCall`: a call or construction not traced to a mock). |
| `Xping.Core/Facts/TypeNames.cs` | New: §9.5. |
| `samples/mocks/`, `samples/README.md` | §11.1. |
| `samples/facts/` | The §11.2 corrections. |
| `tests/Xping.Analyzers.CSharp.Tests`, `tests/Xping.Core.Tests` | §12. |

No new package. No new diagnostic: a missed pattern only makes an origin `unknown`, and a broken table is a bug. No config key (Spec 005 §6.7). Spec 003's model gains one closed enum value (`via: declared`), which doesn't bump `factsVersion`. Spec 003's text for `realCall`, `mocks`, `constructions` and when `valueOrigin` is written is made precise here (§16), which Spec 003 §5 would count as a change of meaning. No bump all the same: no analyzer has written these fields yet, and the only files that hold them are the hand-written fixtures, which already follow these meanings apart from the §11.2 corrections made in the same phase. A bump protects readers of files written under the old meaning; there are none.

## 14. Decisions

| Question | Decision |
|---|---|
| Syntax or semantics | Syntax only, one file (Specs 003, 009, 013). |
| Pattern catalogue | One reviewable JSON table (§4), as Specs 013–015. The trace (§8) and the guess (§9) are code. |
| Library gating | Moq, NSubstitute and AutoFixture by a `using` in the file, as Spec 013 §4.2; FakeItEasy always. |
| How far the data flow goes | Through the test's names by Spec 014 §5.2's lookup: locals never written again, `foreach`, pattern and deconstruction variables, at most 8 names; member access on a known value. Calls stop it: a call on a real object is `realCall`, a method on a mock's return is `unknown`. Never across methods, except same-file helpers with substitution (Spec 013 §12). The breakdown proposed one level of locals; Spec 003's own fixture (`price` → `catalog` → `Catalog.Load()`) needs two, and 8 is the limit Spec 014 already uses. |
| When `mockReturn` | Only on a member the test configures with a setup the analyzer sees (§6), on a mock it can see. A full or partial mock without a setup for that member, and a mock from a constructor or another file, give `unknown`. |
| `literal` | Spec 013's `ConstantValues`, so a trivial assertion and a literal origin can't disagree. |
| Members and fields | Declarations only: a `Mock<T>`/`Fake<T>`-typed member is a mock however assigned; a member with a creation initializer that is never assigned elsewhere is that creation; a `sut`-named one with a declared type is a `declared` construction. Constructors and setup methods are never read. |
| `_sut` and `subject` | A construction with a new `via: declared` (§7.3), so a test class with a `_sut` field and a test that then mocks that type can fire XP004's first signal. |
| Constructions | Every non-mock `new` and AutoFixture factory, unfiltered; interfaces from AutoFixture are left out (§7.2). |
| Class under test | Signals `name`, `construction`, `actingCall`; a guess needs `name` or `actingCall`; most signals wins, then `name`, else none; confidence by signal count (§9). |
| Type matching | `TypeNames.Matches` in `Xping.Core`: exact or `I` prefix, whole text, never a substring (§9.5). |

## 15. Risks

- **Mocks set up outside the test** (constructor, `[SetUp]`, base class in another file) give `unknown`, not `mockReturn`: XP004's second signal stays silent for them (Spec 031's risk). The constructor style is common in xUnit; Spec 065's dataset study measures how much is missed. Following the test class's constructor is the next step if it matters, not a v1 change.
- **`MockRepository`** mocks are not read (§4.3). Rare in current code; a row when Spec 065 finds them.
- **Inline mocks** (`Assert.Equal(5, Mock.Of<ICalc>(c => c.Get() == 5).Get())`) have no variable and are not written. Rare in practice.
- **Overloads share a member path** (§6.2): on a full mock, a setup of `Calculate(Order)` makes `Calculate(Order, Currency)` a `mockReturn` too; a full mock runs no real code either way. On a partial mock the real overload would run, so §8.2's partial rule requires any-matcher arguments of the same count.
- **A property on a mock's return** is `mockReturn` (§8.2). A computed getter on a real object returned by the mock runs real code. Judged rare next to `result.Total` on a configured DTO; Spec 065 measures it.
- **`using` in another file** (`global using Moq;`) hides Moq and NSubstitute: no mocks, origins `unknown` or `realCall`. Spec 009's census found it for at most 0.06 % of tests, so `SourceFilePair` doesn't gain global usings (Spec 013 §4.4).
- **Same-named types** in different namespaces match (§9.5). Accepted until Spec 071.
- **`realCall` can be wrong** when a mock lives in another file (§8.3). No rule fires on it.
- **The guess is weak by design** (Q10): a test named after one class that acts on another, or a helper that builds the object (`CreateSut()`), gives a low or no guess. XP004's high signals don't use it.

## 16. Conflicts found while writing this spec

- **The breakdown said "one level of local variables"**, but Spec 003's `catalog` fixture traces `price` through two (`foreach` over `catalog.Prices`, `catalog = Catalog.Load()`). Up to 8 names, as Spec 014 §5.2 (§14 here); breakdown updated.
- **Spec 003 §3.5 had no `via` for `_sut`**, which the breakdown names and which is usually a field. New closed value `declared` (§7.3); Spec 003 §3.5 updated.
- **Spec 003 §3.4 and §3.5 said "the test creates"**. Mocks and constructions held in members the test uses count too (§5.3, §7.3); Spec 003 updated.
- **Spec 003 didn't say which assertions get a `valueOrigin`.** Every one with a `value` or `count` subject; none for `throws`, `calls` or no subject (§8.1). Spec 003 §3.3 updated, and one `catalog` assertion corrected (§11.2).
- **The hand-written class-under-test guesses disagreed with each other**: `Default_HasRules` guesses from the name alone, `ReceiptTests` and `TaxTableTests` don't, and `Find_KnownName_ReturnsTheRule` skips an acting call. One rule (§9), fixture corrections in §11.2.
- **Dependencies.** The breakdown listed 003, 012, 013, 009. The trace reuses Spec 014's name lookup; breakdown dependencies and stream A updated (value origin needs Spec 013 merged, so it is phase 2).
- **Spec 031 needs the construction an acting call runs on**, which the guess doesn't record (it writes one winner or none). Constructions gain `actedOn` (§9.3), and a receiver chain that ends at a construction (`new` or factory) acts on it. Spec 003 §3.5 updated.
- **Nobody owned the type-matching rule** Q10 decided. It is `TypeNames` in `Xping.Core` (§9.5), so Spec 031 and the tree-sitter analyzers use the same one; breakdown's Spec 031 entry points here.

## 17. Implementation phases

Built on `feat/spec-016-csharp-mocks` off `main`, one branch per phase (`phase/spec-016-csharp-mocks/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Spec 012 must be merged into `main` before phase 1 starts.

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Mocks and constructions | `1-mocks` | §4–§7, §10 for the test's own body and declarations (no helpers): the table and loader, creations, partial marks, setups, members and parameters, constructions (`new`, `factory`, `declared`); the name part of §8.2 (lookup, written once, `.Object`, `Mock.Get`), which §4.3 and §7.3 need; `ConstructionVia.Declared`, `TypeNames`; the `moq`, `nsubstitute`, `fakeiteasy`, `autofixture`, `constructions`, `members`, `imports` folders. | All but value origin, the guess, helpers and the §11.2 check. | — (Spec 012) |
| 2. Value origin and guess | `2-origin` | §3's helpers (setups and partial marks in same-file helpers, through Spec 013's `HelperResolver`); §8, §9: the rest of the tracer through Spec 013's hook, acting calls, the guess; the `value-origin`, `class-under-test`, `negative` folders; §11.2's corrections and golden check. | The rest. | 1 (Spec 013 merged into `main`) |

Spec 014's name lookup is needed from phase 1 (members, §5.3), and so is Spec 013's expected-value writer (§10.2 there) for `setups[].returns` (§6.3). If either spec isn't merged when phase 1 starts, phase 1 builds that part in a shared place and the other spec reuses it. This is what Spec 014 §18 does with Spec 013's "never written again" check. `EveryMockFolderTheSpecListsExists` checks the folders of the phases merged so far, and `EveryMockRowIsUsedByAFixture` runs over the folders that exist, so each phase is green on its own. Phase 2 carries the XP004 risk: a wrong `mockReturn` is a false finding at policy level, so review its fixtures as closely as the code.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
