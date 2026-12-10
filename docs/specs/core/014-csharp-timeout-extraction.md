---
spec: "014"
status: done
depends_on: ["003", "009", "012", "013"]
---

# Spec 014: C# Timeout Extraction

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-014-c-timeout-extraction) (pre-spec §4 Problem 1). This file says exactly what to build.
> Contract: the `timeouts` of Spec 003's facts for C# (§3.6 there) and the pattern table (§4). Project: `Xping.Analyzers.CSharp`. Internal: no public schema.
> [Spec 009 §11](../foundations/009-roslyn-performance-spike.md#11-decision-record)'s census keeps this spec syntax-only and per file: timeouts that aren't literals or same-file constants are at most 4.9 % of tests (aspnetcore, nearly all a no-argument `.DefaultTimeout()` helper), so they stay `unresolved` and §5 doesn't change.

## 1. Summary

XP002 asks "did this test give itself more time?". It needs every time limit a test sets, with its value in milliseconds. This spec reads them from Roslyn syntax trees, with no compilation:

- where limits are looked for (§3);
- the pattern table: framework attributes, cancellation sources, waits (§4, §6, §7);
- how a value is folded to milliseconds: literals, `TimeSpan` forms, arithmetic, same-file constants (§5);
- `Task.Delay` races (§7.4), elapsed-time assertions and completion checks (§8), polling constraints (§9);
- same-file helpers, one level deep (§10).

The slow-runner case of pre-spec §4 is the bar: `new CancellationTokenSource(TimeSpan.FromMilliseconds(250))` → `TimeSpan.FromSeconds(2)` reads as 250 → 2000.

Rules of thumb, as in Specs 003 and 013: **a fact the analyzer isn't sure of is absent, never guessed**. A pattern that matched but whose value can't be folded is `unresolved`: XP002 never compares it. And **matching is by name, never by type** (AGENTS.md).

## 2. Conventions

As Spec 003 §2, Spec 012 §2 and Spec 013 §2 (type name, normalized text). Also:

| Term | Meaning |
|---|---|
| Limit | A time after which the test fails, stops waiting, or is cancelled. One `timeout` fact each. |
| Pattern | One row of the table (§4): the syntax that sets a limit and which argument holds it. |
| Fold | Turn an expression into a value (§5): a number, a duration, or `unresolved`. |
| Duration | A folded `TimeSpan`, kept in milliseconds as a `double`. |

Every integer limit in the BCL and test framework APIs this spec reads is in milliseconds. So a folded number is milliseconds, and a folded duration is converted to milliseconds. Two exceptions: NUnit's `.After(n)` with a unit link (§9), and a number compared with a scaled elapsed value (`sw.Elapsed.TotalSeconds < 2`, §8.1).

## 3. Where limits are looked for

- The test's body (Spec 012 §8.2), including lambdas, anonymous methods and local functions declared in it.
- The test's own attributes (§6).
- For NUnit, the attributes of the class that declares the test (§6.2).
- The bodies of same-file helpers the test calls, one level deep (§10).
- **Not** in constructors, `[SetUp]`, `[TestInitialize]`, `IAsyncLifetime` methods, fixtures, field initializers or `Dispose`: they are not part of one test (as Spec 013 §3).
- Under Spec 012 §3.2 (P4), limits come from the same tree as the test's other facts.

**Out**: values read at run time (config files, environment variables, `runsettings`, `xunit.runner.json`); assembly-level attributes (another file); timeouts set on the code under test (`client.Timeout = …`, `options.RequestTimeout = …`): they configure the product, not the test's own limit; polling helpers of the project (`Eventually(…, TimeSpan)`), which are calls into code this spec can't see.

## 4. Pattern table

### 4.1 File

One JSON file embedded in `Xping.Analyzers.CSharp` (`Timeouts/timeouts.json`), loaded once and validated (§4.4). Data, not code, as Spec 013 §5.1: a reviewer checks a pattern without reading C#, and rows are added in pull requests. No user configuration (Spec 005 §6.7).

```json
{
  "rows": [
    { "id": "xunit:Timeout", "source": "frameworkAttribute", "kind": "testAttributeArgument",
      "framework": "xunit", "member": "Timeout", "infinite": "nonPositive" },
    { "id": "nunit:Timeout", "source": "frameworkAttribute", "kind": "attribute",
      "framework": "nunit", "member": "Timeout", "on": ["method", "class"],
      "params": [{ "names": ["timeout"], "role": "limit" }], "infinite": "nonPositive" },
    { "id": "bcl:CancellationTokenSource", "source": "cancellationToken", "kind": "creation",
      "member": "CancellationTokenSource",
      "params": [{ "names": ["millisecondsDelay", "delay"], "role": "limit" },
                 { "names": ["timeProvider"], "role": "ignored", "optional": true }],
      "infinite": "minusOne" },
    { "id": "bcl:WaitAsync", "source": "waitAsync", "kind": "instanceCall", "member": "WaitAsync",
      "params": [{ "names": ["millisecondsTimeout", "timeout"], "role": "limit", "ifUnknown": "token" },
                 { "names": ["timeProvider", "cancellationToken"], "role": "ignored", "optional": true },
                 { "names": ["cancellationToken"], "role": "ignored", "optional": true }],
      "infinite": "minusOne" }
  ]
}
```

### 4.2 Row fields

| Field | Meaning |
|---|---|
| `id` | Unique. Not written to the facts (Spec 003's `timeout` has no matcher); the coverage test (§13) reports rows by it. |
| `source` | Spec 003 §3.6's `source`, written to the fact. |
| `kind` | `testAttributeArgument` (a named argument on the attribute that made the method a test, Spec 012 §4.2), `attribute` (its own attribute), `creation` (`new T(…)`, and target-typed `new(…)` where the declared type is written as `T`), `instanceCall` (`<any receiver>.M(…)`), `staticCall` (`T.M(…)`, `T` by type name). |
| `excludeReceivers` | For `instanceCall`: receivers that make the call not match, compared by the receiver's last identifier (so `System.Threading.Monitor` and `global::…Monitor` match too), because they are static classes with a method of the same name (`Monitor` for `Monitor.Wait(obj, 1000)`). |
| `framework` | The test's framework (Spec 012 §4.3) the row applies to. Absent: every framework. |
| `member` | The attribute name (Spec 012 §2), the created type name, the method name (`instanceCall`), `T.M` with `T`'s type name (`staticCall`: `Task.WaitAll`, `WaitHandle.WaitAll`, `Should.CompleteIn`), or the named argument (`testAttributeArgument`). |
| `on` | For `attribute`: `method`, `class` or both (§6.2). Default `method`. |
| `params` | The parameters in declaration order: `names` (every name the overloads the row covers give that position, for named arguments: `millisecondsDelay` and `delay`), `role` (`limit` or `ignored`), `optional`, `ifUnknown` (§7.3). |
| `infinite` | Which folded values mean "no limit" for this API: `minusOne` (the BCL's `-1` ms), `nonPositive` (zero or less), `maxInt` (`2147483647`, MSTest's `TestTimeout.Infinite`), or a list of these. Absent: none. |
| `unresolvedAt` | Folded values the API doesn't treat as a limit of its own: `nonPositive` for MSTest, which falls back to the run settings' timeout. Absent: none. |

### 4.3 Matching

A call, creation or attribute matches a row when its kind and member match, the framework applies, and its arguments bind to the row's `params` as C# binds them: positional in order, then named by any of a parameter's `names`. Every parameter that isn't `optional` must be bound; no argument may be left over. On an attribute, only constructor arguments bind: a named property argument (`CooperativeCancellation = true`) is ignored, except the one a `testAttributeArgument` row names. An `await` around the call and a `.ConfigureAwait(…)` after it are ignored. A match gives one fact; the `limit` argument is folded (§5) and judged (§5.4).

Unlike Spec 013, overloads need no argument classes: the limit is at the same position in every overload a row covers, and the fold tells an `int` from a `TimeSpan`. A call that matches no row gives nothing. There is no "unrecognized timeout": a missed limit costs one XP002 finding, a guessed one costs a false one.

A node that both a row and §8 or §9 would read (an FA `CompleteWithin` link is a row and an assertion) gives one fact, from the row. Otherwise every match is a fact: two upper-bound operands of one assertion give two, and a helper's pattern gives one per call site (§10).

### 4.4 Validation

The loader refuses the table (a test failure, never a user error) when: a field, `kind`, `role`, `ifUnknown` or `infinite` value is unknown; two rows share an `id`; a row has no `limit` parameter or more than one (a `testAttributeArgument` row has none: its `member` is the argument); an `attribute` or `testAttributeArgument` row has no `framework`; two rows with the same `kind`, `member` and `framework` can bind the same argument count.

## 5. Values

### 5.1 Fold

| Expression | Result |
|---|---|
| A numeric literal, its C# suffix dropped as Spec 013 §10.2 says | number |
| `int.MaxValue`, `Int32.MaxValue` | number `2147483647` |
| `-x` | the negation of `x` (`-1` is minus one) |
| `+x`, `(x)`, a cast to a numeric type | as `x`; a cast to an integer type truncates toward zero |
| `a + b`, `a - b`, `a * b`, `a / b` on numbers | number; `/` truncates when both sides are integers, as C# does |
| `TimeSpan.FromDays`, `FromHours`, `FromMinutes`, `FromSeconds`, `FromMilliseconds`, `FromMicroseconds`, `FromTicks` with a number | duration. The .NET 9 integer overloads (`FromSeconds(1, 500)`): each extra argument is the next smaller unit down to microseconds; named arguments (`days`, `hours`, `minutes`, `seconds`, `milliseconds`, `microseconds`) by name. |
| `new TimeSpan(ticks)`, `new TimeSpan(h, m, s)`, `(d, h, m, s)`, `(d, h, m, s, ms)`, `(d, h, m, s, ms, µs)` | duration |
| `TimeSpan.Zero` | duration 0 |
| `n.Milliseconds()`, `n.Seconds()`, `n.Minutes()`, `n.Hours()`, `n.Days()`, `n.Ticks()` on a number (FluentAssertions.Extensions, Humanizer) | duration |
| `a + b`, `a - b` on durations; `d * n`, `n * d`, `d / n` | duration |
| `d.TotalMilliseconds`, `TotalSeconds`, `TotalMinutes`, `TotalHours`, `TotalDays`, `TotalMicroseconds`, `d.Ticks` on a duration | number in that unit (real; `Ticks` integer) |
| `Timeout.Infinite`, `Timeout.InfiniteTimeSpan`, `TestTimeout.Infinite` (any qualifier, `global::` dropped) | their values: number `-1`, duration `-1`, number `2147483647`. The row's `infinite` decides what they mean (§5.4): `TestTimeout.Infinite` is a real 24.8-day delay to a `CancellationTokenSource`. |
| A name | §5.2 |
| Anything else (a call, `TimeSpan.Parse(…)`, a `Theory` parameter, an interpolated value, a duration where a number is needed or back) | `unresolved` |

A number is an integer or a real: a literal by its token kind, a name by its declared type when written (`double`, `float`, `decimal` are real; integer types are integer), else by its initializer; a cast sets it. Arithmetic is in `double`. A result that isn't finite is `unresolved`. Ticks are 100 ns (`FromTicks(10_000)` is 1 ms).

### 5.2 Names

A simple name or `T.N` folds through its declaration when it is found in this file. C#'s lookup is approximated by syntax, nearest first; two candidates at the same step make the name `unresolved`. **Lookup stops at the nearest declaration of the name, of any kind**: a local, a parameter of the test, lambda or local function, a `foreach`, `catch`, `using`, `out var` or pattern variable. If that declaration doesn't fold under the rule for its kind, the name is `unresolved`; a field of the same name further out is never tried.

1. A local of the test (or followed helper, after substitution, §10) whose declaration has an initializer and that is **never written again**: no assignment, `++`/`--`, `ref`/`out` argument or deconstruction target (Spec 013 §7.3's rule; `const` locals too). Its initializer, folded.
2. A member of the test's class, its enclosing classes or its same-file bases (resolved as Spec 013 §12.1 does); for `T.N`, a member of the class with type name `T` declared in this file. It folds when it is:
   - a `const` field;
   - a `readonly` or `static readonly` field with an initializer and no assignment anywhere in the file outside its declaration;
   - a get-only property with an expression body (`=> expr`) or a `get` whose body is only `return expr;`;
   - a get-only auto-property with an initializer and no assignment in the file.
   A `virtual`, `abstract` or `override` property is `unresolved`: the value that runs may be a derived class's. Its initializer or expression is folded in the scope of the class that declares it.
3. Anything else, including a parameter of the test (a `Theory` or `TestCase` value) and a name declared in another file: `unresolved`.

After helper substitution (§10), names that came in with the caller's argument are looked up in the caller's scope, and the helper's own names in the helper's, as Spec 013 §12.2 does ("a local is the caller's"). A helper local can't capture a caller's name.

A value may pass through at most 8 names. A cycle, or a ninth name, is `unresolved`.

Same-file constants are in, as Spec 009's C4 assumes. A constant shared by many tests in the file changes every test's fact when it changes; that is correct (each test got more time). Spec 029 §8 keeps one finding per test, so suppressions stay per test; reporters may group them.

### 5.3 Why fields and not just locals

The breakdown named "simple local constants". Test classes often keep limits in a field (`private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);`), and raising that field is the same weakening as raising a literal. Reading only locals would make it `unresolved`, so XP002 would miss it. The field rules above are the ones C# itself guarantees for a value no other code in the file changes.

### 5.4 From a folded value to a fact

| Folded | Fact `value` |
|---|---|
| a number or duration the row's `infinite` names (`-1` for `minusOne`, `≤ 0` for `nonPositive`, `2147483647` for `maxInt`) | `{ kind: infinite }` |
| a value the row's `unresolvedAt` names | `{ kind: unresolved }` |
| any other negative number or duration | `{ kind: unresolved }`: the API throws on it |
| any other number or duration, zero included | `{ kind: declared, ms }`, `-0` written as `0` |
| `unresolved` | `{ kind: unresolved }` |

`ms` is a JSON number (Spec 003 §3.6). `TimeSpan.FromSeconds(1.5)` → `1500`, `FromTicks(5)` → `0.0005`.

## 6. Framework attributes (`frameworkAttribute`)

### 6.1 Rows

| Framework | Syntax | `infinite` |
|---|---|---|
| `xunit` (v2, v3) | `Timeout = n` on the test attribute (`[Fact(Timeout = 250)]`, `[Theory(…)]`, and every xUnit attribute of Spec 012 §4.2) | `nonPositive`: xUnit runs a test with `Timeout` ≤ 0 without a limit |
| `nunit` | `[Timeout(n)]`, `[CancelAfter(n)]` (NUnit 4), on the method or its class | `nonPositive` |
| `nunit` | `[MaxTime(n)]`, method only. It doesn't stop the test, it fails it afterwards: still a limit | `nonPositive` |
| `mstest` | `[Timeout(n)]`, `[Timeout(TestTimeout.Infinite)]`, method only; `CooperativeCancellation = …` is ignored | `maxInt`; `unresolvedAt: nonPositive` |

MSTest's `Timeout(0)` or a negative value falls back to the run settings' timeout, which this spec doesn't read: it is `unresolved`, not infinite (§5.4). The fixtures pin each framework's behaviour; §16 lists the risk.

### 6.2 NUnit class attributes

A `[Timeout]` or `[CancelAfter]` on the class that **declares** the test applies to the test when the method has no attribute of the same name; the method's wins, as NUnit does. The fact's span is the class's attribute. Attributes on enclosing classes, on base classes and on derived concrete classes are not read: NUnit applies a fixture's attributes to its own tests, and the analyzer can't see which concrete class runs an inherited test in another file.

## 7. Cancellation and waits

### 7.1 Cancellation sources (`cancellationToken`)

| Syntax | Limit |
|---|---|
| `new CancellationTokenSource(limit)`, `new CancellationTokenSource(limit, timeProvider)`; target-typed `CancellationTokenSource cts = new(limit)` | `limit` |
| `<x>.CancelAfter(limit)` | `limit` |

`infinite`: `minusOne`. `new CancellationTokenSource()` alone sets no limit; a later `CancelAfter` does. `CancellationTokenSource.CreateLinkedTokenSource(…)` sets none.

### 7.2 Waits (`waitAsync`, `wait`)

| Source | Syntax | Limit |
|---|---|---|
| `waitAsync` | `<x>.WaitAsync(limit)`, `WaitAsync(limit, cancellationToken)`, `WaitAsync(limit, timeProvider)`, `WaitAsync(limit, timeProvider, cancellationToken)` (`Task`, `Task<T>`, `SemaphoreSlim`) | first argument, `ifUnknown: token` |
| `wait` | `<x>.Wait(limit)`, `Wait(limit, cancellationToken)` (`Task`, `SemaphoreSlim`, `ManualResetEventSlim`, `CountdownEvent`) | first argument, `ifUnknown: token`; `excludeReceivers: ["Monitor"]` (`Monitor.Wait(obj, 1000)` takes the lock first) |
| `wait` | `<x>.WaitOne(limit)`, `WaitOne(limit, exitContext)` | first argument |
| `wait` | `Task.WaitAll(tasks, limit)`, `Task.WaitAny(tasks, limit)`, the same with a trailing `cancellationToken`; `WaitHandle.WaitAll(handles, limit)`, `WaitHandle.WaitAny(handles, limit)`, with a trailing `exitContext` | second argument, `ifUnknown: skip` |

`infinite`: `minusOne`. A blocking wait with a limit returns `false` instead of failing; the test then asserts on it (`Assert.True(evt.WaitOne(1000))`). The limit is what an agent raises, so it is a timeout here and the `Assert.True` is an assertion in Spec 013.

### 7.3 Unknown arguments (`ifUnknown`)

`WaitAsync(x)` and `Wait(x)` take a limit or a `CancellationToken` in the same position, and `Task.WaitAll(a, b)` passes tasks where a limit could be. When the limit argument folds to `unresolved`, `ifUnknown` decides:

- `unresolved` (default): the fact is `unresolved`.
- `token`: if the argument is `CancellationToken.None` (any qualifier), `default` or `default(CancellationToken)`, or a name whose declaration §5.2 finds and whose type is written as `CancellationToken`, or whose dotted name's last identifier ends with `Token` (ordinal, ignoring case) or is `ct`, it is a token: no fact. Otherwise the fact is `unresolved`. So `WaitAsync(cts.Token)`, `WaitAsync(TestContext.Current.CancellationToken)` and `WaitAsync(ct)` give nothing, and `WaitAsync(Settings.ImportTimeout)` gives an unresolved `waitAsync` (Spec 003's `catalog` fixture).
- `skip`: no fact. The argument may be a task (`params Task[]`).

A declared type written as `TimeSpan`, `int`, `long` or `double` makes the argument a limit, folded or `unresolved`, whatever its name.

### 7.4 Delay races (`delayRace`)

`Task.WhenAny(…)` with a `Task.Delay(limit)` or `Task.Delay(limit, cancellationToken|timeProvider)` among its tasks: an argument, an element of an array creation or a collection expression passed as its argument, or a local whose initializer is such a `Task.Delay` call and that is never written again. One fact per such `Task.Delay`; its span is the `Task.Delay(…)` call. `infinite`: `minusOne`.

`Task.Delay` anywhere else is a pause, not a limit: no fact. `Thread.Sleep` neither.

## 8. Elapsed-time assertions and completion (`elapsedAssertion`)

### 8.1 Elapsed subjects

An expression is **elapsed** when its normalized text (Spec 013 §2) has one of these forms, `<x>` any receiver:

| Form | Unit of a number compared with it |
|---|---|
| `<x>.Elapsed`, `Stopwatch.GetElapsedTime(…)`, `<x>.ExecutionTime()`, `<x>.ExecutionTimeOf(…)` (FluentAssertions) | none: compared with a duration |
| `<x>.ElapsedMilliseconds`, `<d>.TotalMilliseconds` | ms |
| `<d>.TotalSeconds`, `TotalMinutes`, `TotalHours`, `TotalDays`, `TotalMicroseconds`, `<d>.Ticks` | that unit, converted to ms |
| `<x>.ElapsedTicks` | Stopwatch ticks: no fixed unit, always `unresolved` |
| a local whose initializer is one of the above and that is never written again | as its initializer |

`<d>` is any form of the first row (`sw.Elapsed.TotalSeconds`, `Stopwatch.GetElapsedTime(start).TotalMilliseconds`). `<x>.Elapsed` matches any object, not only a `Stopwatch`: matching is by name, and a property named `Elapsed` is a duration in practice.

### 8.2 Upper bounds

For each assertion Spec 013 recognizes with a row (not unrecognized), its extractor hands this spec (an internal hook, Spec 013 §16; no change to the facts):

- the row's subject argument and the argument bound to an `upperBound` role (`Assert.InRange(e, 0, 250)`, `BeLessThan`, `BeLessThanOrEqualTo`, `ShouldBeLessThan`, `Is.LessThan`, `Is.AtMost`, `Assert.Less`, `IsLessThan`, …);
- for a condition (Spec 013 §9), each comparison in each `&&` part as a triple (left operand, operator, right operand), after `!` push-through and before any mirroring. This spec then mirrors itself: `b > a` and `b >= a` read as `a < b` and `a <= b` whichever side is constant. The upper-bound operand is `b` when `a` is elapsed.

None from a negative row or constraint (Spec 013 §7.2 rule 1: `NotInRange`, `Is.Not.LessThan(250)` is a lower bound), nor from `||`, NUnit `.Or` or `|`: neither is a limit. One exception, so it agrees with `!` in a condition: the hook also hands over the argument of NUnit `Is.Not.GreaterThan(n)`, `Is.Not.GreaterThanOrEqualTo(n)` and `Is.Not.AtLeast(n)` as an upper bound `n` (`Assert.False(e > 250)` is one too). Spec 013 makes them `shape` without a parameter, so XP001 doesn't compare them either way.

When the row's subject (or `a`) is elapsed, each upper-bound operand gives one fact, with `subject`: the elapsed operand itself (`a`, or the row's subject argument), normalized as Spec 013 §8.1 does a root. In an `&&` with parts on other roots, it is still the elapsed part's root, so a rule can tell which bound it is. The operand is folded (§5) and read in the subject's unit: a number for a ms or scaled subject, a duration for a duration subject. A mismatch is `unresolved`. No row `infinite`. `<` and `<=` are not told apart (Spec 003 §3.3).

Lower bounds, exact checks and negative checks on elapsed time are no limit: they stay assertions only.

### 8.3 Completion checks

| Syntax | Limit |
|---|---|
| `<x>.Should().CompleteWithin(limit)`, `CompleteWithinAsync(limit)` (FluentAssertions) | `limit` |
| `Should.CompleteIn(action, limit)`, `Should.CompleteIn(action, limit, message)` (Shouldly) | `limit` |

These are rows (§4), source `elapsedAssertion`. Spec 013 has no row for them, so they are also unrecognized assertions there.

### 8.4 Overlap with XP001

`Assert.True(sw.ElapsedMilliseconds < 250)` is an assertion with `upperBound` 250 (Spec 013 §9) and a timeout here, with the **same span** (§11). Raising 250 to 2000 would otherwise give XP001 "bound loosened" and XP002 "timeout raised 8×" on one line. XP002 owns it: Spec 028 doesn't report an `upperBound` change on an assertion whose span **and** `subject.root` equal an `elapsedAssertion` timeout's span and `subject`, when that timeout is `declared` or `infinite` on both sides (breakdown updated). When either side is `unresolved` (`ElapsedTicks`, a unit mismatch), XP002 can't compare, so XP001 keeps the bound. Other bounds in the same call stay XP001's: the lower bound of `Assert.InRange(sw.ElapsedMilliseconds, 100, 250)`, and `result.Count <= 10` in `Assert.True(sw.ElapsedMilliseconds < 250 && result.Count <= 10)` (a separate fact on another root with the same span, Spec 013 §13). The assertion still counts for "assertions removed".

### 8.5 Expected values (`expected.resolved`)

For XP009 (Spec 085 §5.2), this spec also fills Spec 013's `expected.resolved` (Spec 003 §3.3), since it owns the name lookup. When an assertion's expected argument is a simple name or `T.N`, it is looked up by §5.2 (after helper substitution, in the caller's scope, §10). When the lookup ends at **one literal** (numeric, a negated numeric, string, char, `true`, `false`, `null`, `default`), `resolved` is that literal normalized as Spec 013 §10.2 normalizes it. A call, an operator, a parameter, a name in another file, a cycle or a ninth name leave it absent. No arithmetic folding: §5.1 folds time values, not expectations. Spec 013 exposes the expected argument's syntax and scope through the same internal hook as §8.2.

## 9. Polling (`polling`)

A polling limit says how long to retry before failing. Spec 013 §6.3 leaves it here.

| Syntax | Limit |
|---|---|
| NUnit, in an `Assert.That` constraint: `.After(n)`, `.After(n, pollingInterval)`, followed by an optional unit link `.Minutes`, `.Seconds` or `.MilliSeconds` (default ms), then optional `.PollEvery(…)` | `n` in that unit |
| FluentAssertions: `<x>.Should().NotThrowAfter(waitTime, pollInterval)`, `NotThrowAfterAsync(…)` | `waitTime` |

NUnit's row applies to `nunit` tests only. `pollingInterval` and `PollEvery` are not limits.

## 10. Helpers

Same-file helpers are found and followed exactly as Spec 013 §12.1–§12.2 says: one level, once per call site, the call's arguments substituted into the helper's syntax before §5 folds. Two differences: for this spec a helper counts as holding something (Spec 013 §12.1) when it holds a timeout pattern too, and a parameter that can't be mapped (Spec 013 §12.2) makes a limit that mentions it `unresolved`, not absent: the pattern matched, only the value is unknown.

As built: Spec 013's extractor follows every same-file helper a test calls directly with one candidate, whatever it holds; "holds something" only decides its `helperCalls` for deeper and overloaded calls, which this spec doesn't follow. So the shared resolver needs no parameter: this spec reads the helpers Spec 013 followed (the hook hands them over with each parameter's argument), and Spec 013's `helperCalls` keep their assertion-only test. Substitution happens at fold time: a helper parameter folds as its argument, in the caller's scope (a default value in the helper's class), unless the helper writes it again (§5.2: assigned, incremented, passed by `ref` or `out`), which makes it `unresolved`, so names stay attached to the tree and a caller's field is still found. So `RunWithin(TimeSpan.FromMilliseconds(250), …)` around `new CancellationTokenSource(limit)` gives a declared 250, and raising the argument at the call site reads as a raised timeout. A helper's facts keep their spans in the helper.

A helper this spec doesn't follow (deeper, overloaded, in another file) gives nothing; Spec 003 has no "timeout may be elsewhere" signal. §16 lists the risk.

## 11. Spans and order

| Fact | Span |
|---|---|
| `testAttributeArgument` | The named argument (`Timeout = Timeout.Infinite`). |
| `attribute` | The attribute without `[]` (`Timeout(250)`); for a class attribute, the class's. |
| `creation` | The object creation (`new CancellationTokenSource(TimeSpan.FromMilliseconds(250))`). |
| `instanceCall` | From the member name to the closing `)` (`WaitAsync(Settings.ImportTimeout)`): the receiver is code under test. |
| `staticCall` | From the type name to the closing `)` (`Task.WaitAll(tasks, 1000)`). |
| delay race | The `Task.Delay(…)` call. |
| inside an assertion (§8, §9, and §8.3's rows) | The assertion's span as Spec 013 §13 gives it, so §8.4 can match the two. This wins over the kind's span above. |

`text` is the source at the span (Spec 003 §2). Facts are ordered by span (Spec 003 §2); a class attribute's span comes before the test's, so it sorts first. Facts with the same span (two upper bounds of one assertion, two call sites of one helper) keep source order.

These follow the spans Spec 003's hand-written fixtures already use (`problem1-timeout`, `catalog`).

## 12. Fixtures

### 12.1 Timeout cases (`samples/timeouts/`)

One folder per case with `old.cs`, `new.cs` and `expected.json`: for each side, each test's `name` and `timeouts`, in Spec 003's JSON form and canonical order. The pair shows the strict form (old) next to the loosened or removed form (new), so each folder is also an XP002 input. The expected files are generated by an explicit test (`RegenerateTimeoutFixtures`, run by hand) and reviewed line by line in the PR.

| Folder | Shows |
|---|---|
| `slow-runner` | Pre-spec §4 Problem 1 (250 ms → 2 s), and the same raise through a `const` field, a `static readonly TimeSpan` field and a local. |
| `framework-attributes` | xUnit `Timeout =` on `Fact` and `Theory`, `0` and `Timeout.Infinite`; NUnit `Timeout`, `CancelAfter`, `MaxTime`, a class `[Timeout]`, a method attribute that overrides it; MSTest `Timeout(n)`, `Timeout(n, CooperativeCancellation = true)`, `TestTimeout.Infinite`, `Timeout(0)` and `Timeout(Timeout.Infinite)` (unresolved); an NUnit `[Timeout]` in an xUnit test (nothing). |
| `cancellation` | `new CancellationTokenSource(millisecondsDelay: 250)`, `(TestTimeout.Infinite)` (declared); `new CancellationTokenSource(int)`, `(TimeSpan)`, with a `TimeProvider`, target-typed `new(…)`; `CancelAfter`; `-1`; `new CancellationTokenSource()` alone (nothing); a linked source. |
| `waits` | `WaitAsync(CancellationToken.None)`, `Wait(default)` (nothing); `WaitOne(0)` and `WaitAsync(TimeSpan.Zero)` (declared 0); `WaitAsync(AuthToken.RefreshTimeout)` (unresolved); `WaitAsync` with a limit, with a limit and a token, with a token only (nothing), with an unknown name (unresolved); `Wait`, `WaitOne`, `Task.WaitAll` with a limit and with tasks only (nothing); `Assert.True(evt.WaitOne(1000))`. |
| `delay-race` | `Task.WhenAny(work, Task.Delay(250))`, an array argument, a delay local; a bare `await Task.Delay(100)` (nothing). |
| `elapsed` | `TimeSpan.FromMilliseconds(250) > sw.Elapsed` and `MaxMs > sw.ElapsedMilliseconds` (mirrored); `Is.Not.LessThan` and an `\|\|` (nothing); `Is.Not.GreaterThan` and `Assert.False(e > 250)` (upper bounds); `sut.ExecutionTimeOf(…)`; an `&&` with a bound on another root; each subject form of §8.1 with each upper-bound form of §8.2 (xUnit condition and `InRange`, NUnit `Is.LessThan`, FluentAssertions `BeLessThan` on `Elapsed` and `ExecutionTime()`, Shouldly `ShouldBeLessThan`), a mirrored condition, an `&&` with a lower bound, `ElapsedTicks` (unresolved), a lower bound alone (nothing). |
| `completion` | `CompleteWithin`, `CompleteWithinAsync`, `Should.CompleteIn`. |
| `polling` | NUnit `.After(n)` with and without each unit link, with `PollEvery`; FluentAssertions `NotThrowAfter`. |
| `values` | Every row of §5.1, `-1` and `(int)TimeSpan.FromSeconds(1).TotalMilliseconds` among them; a `double` constant divided (real, not truncated); a `virtual` property overridden in the file (unresolved); a `Theory` parameter named like a `const` field (unresolved); .NET 9 overloads with named arguments; FA extensions; arithmetic (`2 * 1000`, `TimeSpan.FromSeconds(1) * 2`); §5.2 locals, fields, properties; a local written again, a field assigned in a constructor, a `Theory` parameter, a name from another file (each unresolved); a cycle; zero and a negative value. |
| `helpers` | A helper with a CTS from its parameter, two call sites (two facts), a helper local named like the caller's argument, a `params` helper (unresolved), a nested helper (nothing). |
| `not-limits` | `Monitor.Wait(obj, 1000)`, `System.Threading.Monitor.Wait(obj)`, `client.Timeout = …`, `Thread.Sleep`, a timeout in a constructor or `[SetUp]`, a field initializer `CancellationTokenSource`. |
| `preprocessor` | A timeout under `#if` inside a test body, read from the tree Spec 012 §3.2 picks. |

### 12.2 Spec 003's facts (`samples/facts/`)

Golden output for the field this spec owns: for every C# fixture side, the analyzer's `timeouts` equal the fixture's. The hand-written timeouts (`problem1-timeout`: a declared 250 → 2000 `cancellationToken`; `catalog`: an xUnit `Timeout = Timeout.Infinite` and an unresolved `WaitAsync(Settings.ImportTimeout)`) already match this spec: no correction. Phase 2 adds one test to `catalog`'s `SiteTests` (`Search_IsFast`, `Assert.True(stopwatch.ElapsedMilliseconds < 250)`), so a fixture holds a `timeout.subject`: an `elapsedAssertion` with the same span and root as the assertion's (§8.4).

## 13. Tests (`Xping.Analyzers.CSharp.Tests`)

- `EveryTimeoutFixtureMatchesItsExpectedFile` (§12.1) / `EveryTimeoutFolderTheSpecListsExists`
- `TheAnalyzerReproducesTheTimeoutPartOfEveryFactsFixture` (§12.2)
- `TheSlowRunnerTimeoutIsRaisedEightTimes`: Problem 1 reads 250 → 2000.
- `EveryPatternRowIsUsedByAFixture`: the extractor reports the rows it matched (an internal hook); over all §12.1 sources, every row is used at least once.
- `ThePatternTableLoadsAndValidates` / `AnInvalidPatternTableIsRefused` (one in-test table per §4.4 rule)
- `EveryTimeSpanFormFoldsToMilliseconds` (every row of §5.1)
- `SameFileConstantsFoldAndOthersAreUnresolved` / `AFieldAssignedOutsideItsDeclarationIsUnresolved` / `ACycleIsUnresolved`
- `NamedPropertyArgumentsOnAnAttributeAreIgnored` / `ZeroIsADeclaredLimitForWaits`
- `InfiniteValuesFollowTheirApi` (`-1` for the BCL, `≤ 0` for xUnit and NUnit, `TestTimeout.Infinite` for MSTest) / `ANegativeValueIsUnresolved`
- `NamedArgumentsBindByEveryOverloadsName` / `MonitorWaitIsNotATimeout` / `AVirtualPropertyIsUnresolved`
- `ATokenArgumentIsNotATimeout` / `AnUnknownWaitArgumentIsUnresolved` / `WaitAllWithTasksOnlyIsNothing`
- `AClassTimeoutAppliesUnlessTheMethodHasItsOwn`
- `ADelayIsARaceOnlyInsideWhenAny`
- `AnElapsedUpperBoundIsATimeoutWithTheAssertionsSpanAndSubject` / `ANegatedOrOredElapsedBoundIsNotATimeout` / `ALowerBoundOnElapsedIsNotATimeout` / `ElapsedUnitsConvertToMilliseconds`
- `PollingUnitLinksScaleTheLimit`
- `AConstantLocalExpectedIsResolved` / `AConstFieldExpectedIsResolved` / `AHelperArgumentIsResolvedInTheCaller` / `AParameterExpectedIsNotResolved` / `ANonLiteralInitializerIsNotResolved` / `ALiteralHasNoResolved` (§8.5)
- `TheAnalyzerReproducesTheResolvedValuesOfEveryFactsFixture` (`expected-local-changed`, Spec 085)
- `AHelperTimeoutIsFoldedWithTheCallersArgument` / `AnUnmappedHelperParameterMakesTheTimeoutUnresolved`
- `TheSameTextGivesTheSameFacts` (determinism, byte for byte)

## 14. Code changes

| Where | Change |
|---|---|
| `Xping.Analyzers.CSharp/Timeouts/` | New: `timeouts.json` (§4, §6–§9 rows) as an embedded resource; `TimeoutPatterns` (load, validate, index by kind and member); `TimeoutExtractor` (§3, §4.3, §7.3, §7.4, §11); `TimeValues` (§5); `ElapsedReader` (§8.1, §8.2, §9's NUnit chain). |
| `Xping.Analyzers.CSharp/Assertions/` | Spec 013's extractor exposes the upper-bound operands (§8.2) and its `HelperResolver` (§10) to this spec. Internal. The "never written again" check is shared with Spec 013's `ConstantValues` (§5.2). |
| `Xping.Analyzers.CSharp/CSharpTestAnalyzer` | Fills `timeouts`; its `TODO(spec)` narrows to the specs still open. |
| `Xping.Analyzers.CSharp/Assertions/` (§8.5) | Spec 013's extractor exposes each expected argument's syntax and scope; this spec writes `expected.resolved`. `ExpectedValue.Resolved` itself is added to `Xping.Core/Facts` by Spec 085. |
| `Xping.Core/Facts/TimeoutFact.cs`, `FactsJson` | Optional `Subject` (§8.2), written after `value`; the `Source` doc lists `wait` and `polling` (§17). |
| `samples/timeouts/`, `samples/README.md` | §12.1. |
| `tests/Xping.Analyzers.CSharp.Tests` | §13. |

As built in phase 2: the hook is `Assertions/TimeoutHooks.cs`. Spec 013's `ExtractedAssertions` carries the helpers it followed (`FollowedHelper`: helper, call site, locals, each parameter's argument) and one `AssertionHook` per recognized assertion with an upper bound, a condition comparison or an NUnit constraint (its span node, bounds, comparisons, constraint, helper and scopes). `TimeoutExtractor.Extract` takes them; `FoldScope` maps a helper's parameters to its call's arguments for §5; `ElapsedReader` holds §8.1 and §9's `.After(n)` links. §8.3's rows and FluentAssertions' polling rows are in `timeouts.json` with sources `elapsedAssertion` and `polling`; a row with either source takes the whole call as its span (§11). §8.5 was built by Spec 085 phase 1: `Assertions/ResolvedExpectations.cs`, called by `AssertionExtractor`. Names that helper substitution detaches from the tree carry their original span as an annotation, so they are looked up where they were written; a helper parameter the helper writes again is not resolved.

No new package. No new diagnostic: an unresolved value is a fact, and a broken table is a bug. No config key (Spec 005 §6.7). Spec 003's model gains one optional field (`timeout.subject`); `source` is an open set. Neither bumps `factsVersion` (Spec 003 §5).

## 15. Decisions

| Question | Decision |
|---|---|
| Syntax or semantics | Syntax only, one file (Specs 003, 009, 013). |
| Pattern catalogue | One reviewable JSON table (§4), as Spec 013's tables. Delay races, elapsed subjects and NUnit polling are shapes, not members: fixed in code (§7.4, §8, §9). |
| Units | A folded number is ms; a duration is converted; NUnit `.After` unit links scale (§2, §9). |
| Constants | Literals, `TimeSpan` forms, arithmetic, locals never written again, and same-file `const`, `readonly` fields and get-only properties; everything else `unresolved` (§5). |
| Infinite | Per API: `-1` for the BCL, `≤ 0` for xUnit and NUnit attributes, `TestTimeout.Infinite` for MSTest. The `Timeout.Infinite*` names fold to their values, so the API decides. Other negatives are `unresolved`, and so is MSTest's `≤ 0`; zero is a real limit elsewhere (`WaitOne(0)`, §5.4). |
| Token or limit | A declared type decides; else a `…Token`/`ct` name is a token; else `unresolved` (§7.3). |
| Blocking waits and polling | Limits, with new sources `wait` and `polling` (§7.2, §9). |
| Elapsed assertions | Upper bounds only, not from negative or `or` forms; XP002 owns them over XP001 by span and subject (§8.4). |
| NUnit class attributes | Only on the declaring class, and only when the method has none of the same name (§6.2). |
| Helpers | Spec 013's: same file, one level, arguments substituted (§10). |
| Unknown calls | Nothing. No "unrecognized timeout" (§4.3). |

## 16. Risks

- **Limits in code this spec can't see**: a timeout moved into a deeper or cross-file helper, a base class's `[SetUp]`, a fixture field, or a `runsettings` file reads as **removed** on the new side. Spec 029 §5.2 makes such a removal `medium`, ceiling `info`, when the new side has a new helper call (Spec 003 `helperCalls`). Test config files are another rule's (breakdown, Spec 033's config list).
- **Values from other files** are `unresolved` and never compared (Spec 009's C4 counts them). An agent that moves a literal into a shared `TestSettings` class hides a raise.
- **Framework semantics of 0 and negatives** (§6.1) are read from each framework's current source; the fixtures pin them. A framework that changes them changes a row.
- **Name-based guesses**: `x.Wait(250)` on a project type named like the BCL, a property named `Elapsed` that isn't a duration, a token argument whose name doesn't end in `Token`. Each gives at worst a wrong fact on both sides of a change, which compares equal.
- **Parameterized limits** (`[InlineData(250)]` into `new CancellationTokenSource(ms)`) are `unresolved`: one test declaration has one fact, not one per case.
- **Several limits in one test**: all are listed. Which old limit pairs with which new one is Spec 029's (§5 there): `elapsedAssertion` timeouts by `subject` first, then unchanged ones by `source` and `text`, then by `source`, then any.

## 17. Conflicts found while writing this spec

- **The breakdown's starting point, `TimeoutBudgetSource`, no longer exists.** Spec 001 deleted it; the session's `timeoutBudget` is runtime data XP002 doesn't read in v1 (Spec 029, Out). Nothing in `src/` to start from. Breakdown fixed.
- **Spec 003 §3.6's `source` list** has no value for blocking waits (`WaitOne(1000)`) or polling (NUnit `.After`, which Spec 013 §6.3 hands here). Added `wait` and `polling` (open set, no version bump); Spec 003 updated.
- **XP001 and XP002 on one elapsed assertion.** Spec 013 §9 records `sw.ElapsedMilliseconds < 250` as an assertion with an upper bound; this spec records it as a timeout. XP002 owns it by span and subject (§8.4). Spec 003's `timeout` gains an optional `subject` for this (additive, no version bump); Spec 003 and the breakdown's Spec 028 entry updated.
- **"Simple local constants"** in the breakdown, but Spec 009's C4 counts only values that aren't "literals or same-file constants". Same-file fields and properties are in (§5.3).
- **Dependencies.** The breakdown listed 003 and 012. Helpers and elapsed assertions reuse Spec 013's code, so phase 2 needs Spec 013 (§18). Breakdown dependencies and stream A updated; Spec 013 §16 names the hook.
- **The breakdown listed `[Timeout]` twice** (NUnit and MSTest). Both are rows (§6.1), with different `infinite` rules.

## 18. Implementation phases

Built on `feat/spec-014-csharp-timeouts` off `main`, one branch per phase (`phase/spec-014-csharp-timeouts/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Spec 012 must be merged into `main` before phase 1 starts.

| Phase | Branch suffix | Covers | Tests from §13 | Depends on |
|---|---|---|---|---|
| 1. Engine and calls | `1-engine` | §3–§7, §11: the table and loader, folding, same-file constants, framework attributes, cancellation, waits, delay races; the `slow-runner`, `framework-attributes`, `cancellation`, `waits`, `delay-race`, `values`, `not-limits`, `preprocessor` folders; §12.2. | All but elapsed, completion, polling and helpers. | — (Spec 012) |
| 2. Assertions and helpers | `2-assertions` | §8–§10 (§8.5 once `ExpectedValue.Resolved` exists, Spec 085 phase 1; else a `TODO(spec)`): elapsed subjects through Spec 013's hook, completion rows, NUnit and FluentAssertions polling, helpers; the `elapsed`, `completion`, `polling`, `helpers` folders. | The rest. | 1 (Spec 013 merged into `main`) |

If Spec 013 is merged before phase 1 starts, phase 1 reuses its "never written again" check; otherwise phase 1 builds it and Spec 013 reuses it. `EveryTimeoutFolderTheSpecListsExists` checks the folders of the phases merged so far, and `EveryPatternRowIsUsedByAFixture` runs over the rows and folders that exist, so each phase is green on its own (as Spec 013 §20). Phase 1 carries the slow-runner acceptance case, so its fixtures matter most.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
