---
spec: "074"
status: on-hold
depends_on: ["001", "002", "003", "005", "011", "012", "013", "014", "015", "016", "017", "018", "020", "033", "042", "043", "072", "073", "080", "081", "085", "086"]
---

# Spec 074: Tree-sitter: JavaScript and TypeScript

> **On hold (2026-12-03): optional.** It is optional (work-breakdown section 7) and waits on demand or a decision, not on build work (PR #138). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §6 "other languages via tree-sitter", §8, §10 "more languages" as a paid candidate). This file says exactly what to build. Optional: built only once O1 and O2 (§19) are decided.
> Contract: the JavaScript and TypeScript facts of Spec 003 for Jest, Vitest and Mocha, with Jest's `expect`, jest-dom, Chai, `node:assert`, Sinon and the Jest/Vitest mock APIs (§6–§11); the JS run-name rule of Spec 002 §4.5 and its use in Spec 020's importer (§7); the jest and vitest re-run builders of Spec 081 §9, and `package.json` scripts as re-run commands (§13); XP010's `package.json`, Jest, Vitest and Mocha rows (§14). Reuses Spec 072's shared tree-sitter layer (§4–§5 there) unchanged, adding three grammars. Code: `Xping.Analyzers.TreeSitter/JavaScript`, `JsNames` and `TestPathIndex` in `Xping.Session/Identity`, the importer change in `Xping.Evidence/JUnit`, builders and `PackageScripts` in `Xping.Core/Rerun`, XP010 readers in `Xping.Core/Rules`.
> One new diagnostic: XPD094 `JsTitleAmbiguous` (info, §15). No new package, exit code, rule or config key, and no `factsVersion` bump: §21 lists the additive changes to Specs 002, 003 and 081.

## 1. Summary

JavaScript and TypeScript are the third tree-sitter language and the largest test population on GitHub. This spec adds them on Spec 072's shared layer: three grammars, JS's tables, and the parts where JS differs from Java and Python.

- **The same model, the same rules** (§6–§11). JS tests get the facts C#, Java and Python tests get. Tests are calls (`it('adds', () => …)`), not declarations, so a test is found by its callee and its titles, and `describe` blocks play the part of classes. Levels follow Spec 013 §7, so the Jest fixture's `expect(items.length).toBeGreaterThan(0)` becomes `shape` with no parameter.
- **Names are the full title** (§7). `Cart totals sums the item prices`: the `describe` titles and the test's title joined by spaces, as jest-junit prints it by default and as Jest's `-t` and Mocha's `fullTitle()` read it. No file in the key: jest-junit's default report has none, and a key must not depend on reporter settings. The file, when a report or the scan gives it, picks the right fingerprint and the file to re-run.
- **Fingerprints are comments** (§8). JS has no annotation a test runner keeps; `// xping:fp …` (Spec 002 §6.2) is read and written.
- **Matching by name and import, never by type** (AGENTS.md). No Node, no `npm`, no bundler, no `tsconfig.json` is run or read beyond the files in the diff.

Rule of thumb, as Spec 003: **a fact the analyzer isn't sure of is absent, never guessed.**

## 2. Conventions

As Spec 072 §2. Also:

| Term | Meaning |
|---|---|
| JS layer | Code in `Xping.Analyzers.TreeSitter/JavaScript`: this spec only. One layer for JavaScript and TypeScript; "JS" below means both unless a row says TS. |
| Bindings | A file's module-level `import d from 'm'`, `import { a, b as c } from 'm'`, `import * as ns from 'm'`, `import x = require('m')` (TS), `const x = require('m')`, `const { a, b: c } = require('m')`, `const a = require('m').a`. `import type` and `export type` bind nothing at run time and are ignored. Names declared in the file (`function`, `class`, `const`/`let`/`var`) are the file's own. |
| Resolves to | A name `N` (or the first part of `N.x`) resolves to `m.a` through its binding. An unbound name is a **global** (Jest's and Mocha's `describe`, `it`, `expect`, `jest`; Vitest's with `globals: true`). Syntax only; nothing is loaded. |
| Relative module | A specifier starting with `./` or `../`, resolved against the test file's directory with `/`, then normalized: the extension (`.js`, `.jsx`, `.mjs`, `.cjs`, `.ts`, `.tsx`, `.mts`, `.cts`) and a final `/index` dropped. Two relative specifiers name one module when they normalize alike (`'../src/cart'`, `'../src/cart.ts'`, `'../src/cart/index'`). Bare specifiers (`'axios'`) and path aliases (`'@/cart'`) compare as written: `tsconfig.json` `paths` are not read (§18). |
| Module type | The name a JS module stands for as a "class under test": the last segment of its path without extensions (`.test`/`.spec` and the language extension), or the directory's name for `index`, turned to PascalCase at `-`, `_`, `.` and spaces (`fee-calculator` → `FeeCalculator`, `feeCalculator` → `FeeCalculator`, `Cart` → `Cart`). `JsNames.ModuleType(path)`. Used by §11.4–§11.6 so a test file, a mocked module and a production file agree on one name. |
| Test function | A callee that declares a test or a suite (§6.1). |
| Title path | The titles from the outermost `describe` to the test, each as §6.3 reads it. |
| Full title | §7.1. |
| *(expected)* | As Spec 072 §2. |

## 3. Whether to build it

Optional (M6). Build when **either** holds (O1):

1. At least three of the first ten active teams run Jest, Vitest or Mocha in the repository they use Xping on, or a design partner needs JS.
2. Spec 064's scan or early sales show JS teams asking, and Specs 012–016 are built and stable (Spec 065 passed the precision gate for the rules that default to `warn`).

If 074 is built before 072 and 073, its phase 1 builds Spec 072 §4–§5 (the shared layer) with its three grammars only, and the pieces Spec 073 introduces that this spec uses come with the phase that needs them: the nullable `hasCaseId` (phase 2), `ImportContext`'s test-file list in backfill (phase 2), and the optional mock `type` (phase 4).

## 4. Grammars and parsing

Spec 072 §4 applies unchanged: `TreeSitter.DotNet` behind the same gate (or the vendored fallback), the managed `SyntaxNode` copy, UTF-16 positions, `Syntax`/`TooDeep`/`Native`, the probe, XPD092 and `notAnalyzed`/`analyzerFailed` when a native load fails. This spec adds:

- **Three grammars**, by the side's extension (Spec 011 §6.1): `.js`, `.jsx`, `.mjs`, `.cjs` → `Grammar.JavaScript` (tree-sitter-javascript, JSX included); `.ts`, `.mts`, `.cts` → `Grammar.TypeScript`; `.tsx` → `Grammar.Tsx` (tree-sitter-typescript's two grammars). `.ts` can't use the TSX grammar: `<T>x` is a type assertion there and an element in TSX. Each grammar is probed on its own (Spec 072 §4.6): a missing TSX native makes `.tsx` sides `analyzerFailed` with one XPD092 for `typescript (tsx)`, and leaves `.ts` analyzed.
- `tree-sitter-javascript`, `tree-sitter-typescript` and `tree-sitter-tsx` in `XpingTreeSitterNatives`' allow-list (Spec 072 §4.2). `IStaticAnalyzer.Languages` gains `javascript` and `typescript` whether or not the probes succeed. **Size**: phase 1 records the three natives' size; the budget is +6 MB per archive for the three together (TS grammars are the largest of the four languages).
- **The gate's grammar check** (Spec 072 §4.1's table, same bar): the package names each grammar's version, and §12's corpus parses with no `ERROR` node: ES2015–ES2025 (classes with private `#x` and static blocks, optional chaining, `??=`, top-level `await`, `import … with { type: 'json' }`, regex `v` flag, `using`, hashbang), JSX (fragments, namespaced attributes, spread children), TypeScript 4.0–5.8 (`satisfies`, `const` type parameters, `accessor`, standard and legacy decorators, `enum`, `namespace`, `declare`, `abstract`, `import type`, `export type *`, `<T,>` in TSX). A construct the grammars fail that teams use (`satisfies`, decorators) is a fallback trigger; a rare one is a risk (§18). The release smoke step (Spec 072 §4.2) adds a two-commit Jest repository with a `.ts` and a `.tsx` test from phase 2.
- **Flow** annotations in `.js` files don't parse with tree-sitter-javascript: such a side is `parseError` (§16).
- **Text** is Spec 011 §7.4's decoded text. A byte-order mark is dropped there already.

## 5. Language plug-in

### 5.1 Classes

| Interface | JS class |
|---|---|
| `IStaticAnalyzer` (via the Spec 072 §5.1 router) | `JsTestAnalyzer` |
| `IIdentityScanner` | `JsIdentityScanner` (§7.5) |
| `IDeclaredTypeReader` | `JsDeclaredTypeReader` (§11.6) |
| `IFingerprintMarkerReader` | `JsFingerprintMarkerReader` |
| `IFingerprintWriter` | `JsFingerprintWriter` (§8.2) |
| `IConfigObjectReader` (new, §14.2) | `JsConfigReader` |

Each lists `javascript` and `typescript` in `Languages`.

### 5.2 Argument classes

Spec 072 §5.2's tables, model and validator (in `Xping.Core/Facts/Tables`); JS's classes. TS wrappers are dropped before classifying (`x as T`, `<T>x`, `x!`, `x satisfies T`), as are parentheses.

| Class | Argument |
|---|---|
| `int` | A numeric literal without fraction or exponent (decimal, `0x`, `0o`, `0b`, legacy octal `010`, `_` separators), optional `-` |
| `real` | Any other numeric literal (`1.5`, `.5`, `1e3`), optional `-` |
| `bigint` | A literal with the `n` suffix (`10n`) |
| `string` | A string literal, or a template literal without substitutions; `+` of those |
| `regex` | A regular-expression literal, or `new RegExp(<string>)` |
| `true`, `false`, `null` | The keyword |
| `undefined` | The identifier `undefined` (unbound), or `void 0` |
| `lambda` | An arrow function or a function expression |
| `class` | An identifier or member expression whose last part is CapWords (an uppercase first letter and a lowercase letter later): `ValidationError`, `errors.NotFound`; or a built-in error (`Error`, `TypeError`, `RangeError`, `SyntaxError`, `ReferenceError`, `EvalError`, `URIError`, `AggregateError`) |
| `object`, `array` | An object or array literal |
| `asymmetric` | A call of `expect.anything`, `expect.any`, `expect.objectContaining`, `expect.arrayContaining`, `expect.stringContaining`, `expect.stringMatching`, `expect.closeTo`, or their `expect.not.*` forms; Sinon's `sinon.match(…)` |
| `creation` | Any other `new` |
| `other` | Anything else |

JS has no named arguments. Options objects (`{ timeout: 500 }`) are matched by key where a row names one. A spread argument (`...args`) makes the call unrecognized (the arguments can't be placed).

### 5.3 Comments

Spec 072 §5.3's `CommentBlocks` with `//` line comments; block and JSDoc comments never are markers and don't break the block. The block attaches to the **statement** that holds the test call (§6.2): `it(…);`, `test.each(…)(…);`, `export const … = test.extend(…)` is not a test. A test that isn't at the start of a statement (inside an arrow's expression body, a ternary, an array) has no attached block: no comment marker, no `xping:ignore` above it.

## 6. JS: test declarations

### 6.1 Test functions and framework

A **test function** is a callee whose base name resolves (§2) as below, followed by any chain of modifiers (§6.2):

| Base | Kind | Frameworks |
|---|---|---|
| `it`, `test` | test | Jest, Vitest, Mocha (BDD, `test` from TDD) |
| `specify` | test | Mocha |
| `xit`, `xtest`, `xspecify` | test, skipped (§10.3) | Jest (`xit`, `xtest`), Mocha (`xit`, `xspecify`) |
| `fit` | test, focused (§10.3) | Jest |
| `describe`, `context`, `suite` | suite | Jest and Vitest (`describe`, `suite` in Vitest), Mocha (all three) |
| `xdescribe`, `xcontext` | suite, skipped | Jest (`xdescribe`), Mocha |
| `fdescribe` | suite, focused | Jest |

A base name resolves when it is a global, or a binding imported under that name from `vitest`, `@jest/globals`, `mocha`, or a **relative module** (a team's re-export or a `test.extend` fixture file, §6.5). A same-file `const` bound to `<test function>.extend(…)` (Vitest) or to a test function (`const scenario = it;`) is a test function too, one level. Anything else named `it` is not a test function (a parameter shadowing it, a binding from another package).

**Framework** per file (Spec 003 `framework`), first that holds:

1. `vitest`: a binding from `vitest`; the unbound global `vi`; or a Vitest-only form: a modifier `.skipIf`, `.runIf`, `.for` or `.fails`, `expect.soft`, `expect.poll`, a §9.4 Vitest-only matcher, or a test callback whose first parameter is destructured (`({ expect }) =>`, the test context).
2. `jest`: a binding from `@jest/globals`, or the unbound global `jest` is used.
3. `mocha`: a binding from `mocha` or `sinon-chai`; `chai` or `chai-as-promised` only with no Jest or Vitest `expect` in the file; `this.timeout(`, `this.retries(`, `this.skip(` in a test function's callback; or the unbound hooks `before(`, `after(`, `setup(`, `teardown(`, `suiteSetup(`, `suiteTeardown(` (Jest and Vitest name them `beforeAll`/`afterAll`), or a test function `context` or `specify`.
4. **Jasmine**, out of scope (§16): the unbound global `jasmine` is used (`jasmine.createSpy`, `jasmine.any`, a `jasmine.clock()`). The global `spyOn` alone isn't enough: Jest's legacy `jest-jasmine2` runner has it too. The file gives no tests, as a file whose test functions bind to nothing (Angular's Karma specs use Jasmine's globals, which would otherwise read as Jest's).
5. Otherwise `jest`: the most common runner, and its globals are the shared shape. A Vitest file with globals and none of rule 1's forms reads as `jest`: its `framework`, a title-only call (§6.2), the `done` exemption (§9.6), a timeout of `0` (§10.1) and focus (§10.3) then follow Jest's rules (§18).

Libraries (§9.3) are decided by binding and call shape, never by framework.

### 6.2 What is a test

A **test** is a call of a test function of kind *test* whose first argument is a title (§6.3) and that has a function argument (an arrow function, a function expression, or a name bound in the file to one), at module level or inside the callback of a suite call, at any depth. Not inside another test's callback (Jest and Vitest reject nested tests at run time), a hook, or a function the file calls elsewhere (shared behaviours, §16).

**Modifiers** (any order, Vitest allows chains): `.only`, `.skip`, `.todo`, `.concurrent`, `.sequential`, `.shuffle`, `.failing` (Jest), `.fails` (Vitest), `.each(t)`, `.for(t)` (Vitest), `.skipIf(c)`, `.runIf(c)` (Vitest). A `.todo` call needs no function argument: it is a test with no body. So does a call with a title and no function under Mocha (a **pending** test) and Vitest (a todo): a test with no body and a skip (§10.3), so deleting a test's body reads as skipping it, not as deleting it. Under Jest such a call is an error at collection and is no test. A suite call with the same modifiers is a suite.

**Options.** Vitest takes an options object as the second argument (`it('t', { timeout: 500 }, fn)`) or the third; Jest and Vitest take a number as the third (a timeout, §10.1). Mocha's chained `it(…).timeout(n)` and `.retries(n)` are read on the call's result.

Hooks (`beforeEach`, `beforeAll`, `afterEach`, `afterAll`, Mocha's `before`, `after` and TDD's `setup`, `teardown`, `suiteSetup`, `suiteTeardown`) are not tests (§6.5).

### 6.3 Titles

A title argument is **static** when it is one of: a string literal; a template literal without substitutions; `+` of those; a name bound by a same-file `const` to one (one level); `X.name` or `X` itself (Jest and Vitest print a function's name) where `X` is a class or function declared in the file (its name). An imported `X` is dynamic: its `.name` is the declaration's own name, which a re-export (`export { ShoppingCart as Cart }`) hides. String escapes decode as §9.7.

Anything else is **dynamic**: a template literal with `${…}`, a call, a default import's `.name`, a parameter. A dynamic title is written by its source text: a template literal's raw text between the backticks with each substitution as `${<expression, whitespace collapsed>}`; another expression as `${<expression>}`. So `` it(`adds ${n} items`) `` is titled `adds ${n} items`, which pairs the old and new versions of one test in the diff (Spec 017) but is never a run name (§7.5).

A title of `.each`/`.for` is a **format**, as the runner reads it: `%s`, `%d`, `%i`, `%f`, `%j`, `%o`, `%p`, `%#`, `%$`, `%%` and `$name` / `$name.path` (object rows and tagged templates). It is written as written (`adds %i`) and is dynamic when it holds any of them except `%%`.

### 6.4 Parameterized

`parameterized: true` when the test or an enclosing suite is called through `.each(…)` or `.for(…)`. Parameterized and dynamic tests are named by each run's printed titles; §7.5 says what that costs.

### 6.5 Hooks, suite variables and fixtures

Suites are JS's classes. A **suite variable** is a `let`, `const` or `var` declared in a suite callback (or at module level) and used by a test in it. Its "declaration", for mocks, constructions and value origin (§11), is its initializer plus the assignments to it in `beforeEach` and `beforeAll` (Mocha: `before`; TDD: `setup`, `suiteSetup`) of the same or an enclosing suite, one level, last in source order: the usual `let sut; beforeEach(() => { sut = new Checkout(gateway); })`. A variable assigned more than once across those hooks has no declaration (unknown).

**Vitest fixtures**: `test.extend({ name: async ({ … }, use) => { …; await use(v); } })` in the file, and a test whose first parameter destructures `name`: the parameter holds `v` when the fixture calls `use` once with it, as a member initializer does in C# (Spec 016 §5.3). Fixtures declared in another file (a re-exported `test`) are not followed.

Hooks are setup: their own assertions and timeouts are not the test's (Spec 013 §3), except Mocha's `this.skip()` in a `before`/`beforeEach` and a Vitest `skip()` there, which skip the tests they apply to (§10.3).

### 6.6 Not run, so not live

- A test inside an `if (false)` or `if (0)` block (literal) at module or suite level: `disabled { how: preprocessor }` (§10.4).
- A `return` before it in a suite callback.

Skipped and focused tests stay tests with a `skip` (§10.3).

## 7. Names (Spec 002 §4.5)

### 7.1 From source (`JsNames.Build`)

The **full title** of a test is its title path (§2) joined by single spaces, then `JsNames.Canonical`: each ` › ` (U+203A) and ` > ` becomes one space (the separators jest-junit's `ancestorSeparator` and Vitest print), whitespace runs (newlines included) become one space, and the ends are trimmed. A test's `name` is its full title, whether its titles are static or not: `Cart totals sums the item prices`. Canonical applies to both sides, so a title that holds ` > ` itself reads the same from source and from results (§18).

The run name (Spec 002 §2) is the full title. There is no class part: `fullyQualifiedName` is the full title and `concreteClass` is never set.

### 7.2 Why no file in the name

jest-junit's default report names no file (its `file` attribute is off by default, and `classname` and `name` are both the full title *(expected)*), so a run name with a path could only be built through the identity scan. Backfill has no scan (Spec 052 §4.7), so it would key the same test differently from `record`, and a team that turns on `addFileAttribute` would change every key. A full title is what every JS writer prints in some form and what `-t` filters read; it survives moving a test to another file and switching from Jest to Vitest. The cost: two files with one full title share a key. In one run that is a collision, never a mix (Spec 002 §7 step 4 within a session, Spec 023 §5.5 across them: `indistinct`, XPD006 or XPD038). Across runs, two such tests that never run together share history (§18, O3).

### 7.3 From results (`JsNames.FromResult`)

`Xping.Session/Identity/JsNames` (pure, netstandard2.0). Input: the writer (§7.4), `classname` and `name`, trimmed (a blank `classname` is empty: Spec 020 §5.1 step 2's suite fallback is not applied), and a `file` attribute: the testcase's (jest-junit's `addFileAttribute` writes it there), else the testsuite's (mocha-junit-reporter's) *(expected)*. Output: `ResultName(RunName, MethodRecovered: true)`, no case ID, and a **file candidate** (a path as the writer printed it) or none.

| Writer | `classname` | `name` | Full title | File candidate |
|---|---|---|---|---|
| jest-junit 16, defaults (`{classname} {title}` both) | `Cart totals sums the item prices` | the same | `name` | the testcase's `file` when `addFileAttribute` is on *(expected: relative to Jest's `rootDir`)* |
| jest-junit, `classNameTemplate: "{classname}"`, `titleTemplate: "{title}"` | `Cart totals` | `sums the item prices` | `classname + " " + name` | as above |
| jest-junit, `classNameTemplate: "{filepath}"` | `src/cart.test.js` | `Cart totals sums the item prices` | `name` | `classname` |
| Vitest 3 `junit` reporter | `src/cart.test.ts` (relative to Vitest's `root`) *(expected)* | `Cart > totals > sums the item prices` | `name` | `classname` |
| mocha-junit-reporter 2, defaults | `sums the item prices` (the title) | `Cart totals sums the item prices` (`fullTitle()`) | `name` | the testsuite's `file` *(expected: absolute)* |
| mocha-junit-reporter, `testCaseSwitchClassnameAndName` | the full title | the title | `classname` | as above |

Writer settings aren't in the report, so the shape decides. **jest-junit**, in order: (1) `classname` is a path: it ends in a JS/TS extension (§4's list) and either holds a `/` or ends in `.test.<ext>` or `.spec.<ext>` (`{filepath}` at Jest's root); then full title `name` and file candidate `classname`. A `/` alone (`describe('POST /api/cart')`) or an extension alone (`describe('utils.js')`) is a title; (2) `classname` equals `name`, or is empty: `name`; (3) otherwise `classname + " " + name` (the split templates). **mocha-junit-reporter**: (1) `name` equals `classname` or ends with `" " + classname`: `name`; (2) `classname` ends with `" " + name` (switched): `classname`; (3) otherwise `name`. Suffix tests are Mocha's only: its defaults always put the leaf title in one attribute and the full title in the other, while a jest-junit split (`describe('sum')`, `it('returns the sum')`) would match them by chance. **Vitest**: always `name`, file candidate `classname`. Then `Canonical`. Other templates (`{suitename}`, `{displayName}`) give full titles that join no source: whole keys, still one per printed name.

A file candidate becomes `identity.source.file` through §7.5's index (relative paths are not dropped for JS, unlike Spec 020 §5.4: they are matched against the repository's test files instead).

### 7.4 Which testcases are JS (Spec 020 §5.1)

A testcase is read with §7.3 when the report's root element is `testsuites` and its `name` attribute is `jest tests` (jest-junit's `suiteName`), `vitest tests` (Vitest) or `Mocha Tests` (mocha-junit-reporter's `testsuitesTitle`) *(expected)*, ordinal. A renamed root isn't JS: its testcases go on to the JVM and pytest rules, and get a whole name unless one of them takes it (a root-level Vitest report with a renamed `suiteName` can pass JVM's shape tests and get a JVM name); `init` never renames it. `TheDetectorsAreDisjoint` has a renamed-root fixture so that outcome is pinned.

The importer applies .NET rules first, then **JS**, then JVM (Spec 072 §7.3), then pytest (Spec 073 §7.3). JS goes before JVM because a Vitest report at the repository root (`cart.test.ts` as suite and classname) and a Mocha suite named like its one test pass JVM's shape tests; the root name is a positive sign no JVM or pytest writer prints. `TheDetectorsAreDisjoint` gains the JS fixtures.

In `ResultIdentities.Builder` a JS testcase gets no case parse, `hasCaseId: null` (Spec 073 §7.3's nullable guard: JS has no case IDs), and the fingerprint lookup with its source file (§7.5). JS keys start fresh once when this lands (Spec 020 §17).

### 7.5 Identity scan, source files and the lookup

**Scan.** `JsIdentityScanner` gives one entry per live or skipped test whose titles are all static and that isn't parameterized: run name its full title, `FingerprintEntry(fingerprint or null, run name, IsParameterized: false)` with the new `SourceFile` and `Language` (`javascript` or `typescript`, §21), so the lookup never opens it. Dynamic and parameterized tests give none: their printed names can't be predicted, so no result joins their fingerprint (a marker on one still pairs its diff versions, §8.1). Two tests with one full title in one file give two entries, which the lookup treats as ambiguous.

**Lookup.** `IFingerprintLookup.Find(runName, hasCaseId, sourceFile)` (the `sourceFile` parameter is new, §21): when several entries share the run name and `sourceFile` is given, only entries with that `SourceFile` count; exactly one left joins. JS run names are never opened: `TestNames.Open` (a .NET rewrite of `<…>`) applies only to `csharp` entries, on both sides. The lookup keeps two maps, `csharp` entries by open form and other entries by their run name as written, and `Find` queries each with its own form of `runName` (opened for the first, verbatim for the second), so `renders <Cart />` and `returns Promise<void>` keep their brackets (§21).

**Source files** (`TestPathIndex`, `Xping.Session/Identity`, pure): built from the repository-relative paths of Spec 011's `Test` files (the same list `TestFiles.List` returns and Spec 073's `PythonModuleIndex` is built from), set as `ImportContext.TestFiles`. A file candidate maps when, after `\` → `/` and a leading `./` dropped: it is rooted under the repository root (made relative, Spec 020 §5.4); or it equals an indexed path and no other indexed path ends with `/` + it; or it equals none and exactly one ends with `/` + it. Anything else: none (a rootDir-relative `src/cart.test.ts` from `packages/web` is ambiguous when a root `src/cart.test.ts` also exists). The source file is the mapped path, else, when the lookup found exactly one entry by run name, that entry's `SourceFile`. Without an index (backfill without a tree, an import outside a repository) relative candidates are dropped as Spec 020 §5.4 does. **Name keys never depend on the index**; whether a repeated, fingerprinted title joins its fingerprint does (below), and when it doesn't the test keeps its `fqn:` key, which Spec 002 §8's alias carries into the fingerprint's history once a run joins it.

**Ambiguous titles.** A result whose run name has entries in several files, no source file to choose, and a fingerprint on at least one of them, joins none: its fingerprint can't be told apart. XPD094 counts them per imported file (§15).

### 7.6 Member name (Spec 017 §4.2 step 4)

JS defines none: a full title can't be split back into its titles (`Cart totals` + `sums` and `Cart` + `totals sums` print alike). Step 4 is left out for JS; a `describe` rename pairs by body (Spec 017 §4.3, §18). Spec 030's short name stays the whole name.

## 8. Fingerprints (Spec 002 §6)

### 8.1 Marker

`// xping:fp <value>` in the attached block (§5.3), read by `FingerprintMarkers.ParseComment`. JS has no native marker: there is no annotation a runner keeps, and a team's wrapper (`fpIt('…', 'title', fn)`) is a different callee. Resolution and XPD007 as Spec 012 §6.3; XPD026 never applies.

A marker on a dynamic or parameterized test is kept in facts (Spec 017 pairs by it), but gives no scan entry (§7.5): results of such a test stay keyed by their printed names. `docs` says so next to the marker syntax.

### 8.2 Writer (Spec 042)

`JsFingerprintWriter` writes the comment marker on its own line directly above the statement that holds the test (§5.3), with that line's indentation and the file's line ends. A test with no statement of its own (§5.3) is `noPlace`. It writes markers on dynamic and parameterized tests too: they still pair in diffs, and `--check` then reports no test as missing one. `FindAttributeClasses` returns none.

## 9. JS: assertions (Spec 013)

### 9.1 Where

The test's callback, the functions and arrow functions defined in it, and same-file helpers one level (§9.8). Not hooks (§6.5).

### 9.2 Order

Spec 072 §9.2's steps with JS's call shapes: (1) a call to a local holding a function: nothing (its body is read where defined); (2) a same-file helper (§9.8); (3) a row of a library in play; (4) a library entry point with no or several rows: unrecognized; (5) a helper name: `helperCalls`; (6) nothing. Plus conditions (§9.5) and try–fail–catch (§9.6).

### 9.3 Libraries in play

| Library (`matcher` prefix) | In play when |
|---|---|
| Jest's `expect` (`jest`) | `expect` is a global, or bound from `@jest/globals`, `vitest`, `expect`, or a relative module; and the chain after `expect(…)` has no Chai language chain (below). Vitest's `expect` is Jest-compatible, so its shared matchers keep the `jest:` prefix and a move from Jest to Vitest changes no matcher. |
| Vitest-only matchers (`vitest`) | As Jest's `expect`, for the matchers only Vitest has (§9.4). |
| jest-dom (`jestdom`) | By matcher name on Jest's `expect`: jest-dom is set up in a setup file, never imported in the test. |
| Chai (`chai`) | `expect`, `assert` or `should` bound from `chai`, or `chai.expect(…)`; also Jest's or Vitest's `expect` whose chain uses a language chain (`.to`, `.be`, `.been`, `.is`, `.that`, `.which`, `.and`, `.has`, `.have`, `.with`, `.at`, `.of`, `.same`, `.but`, `.does`, `.still`, `.also`): Vitest accepts Chai's API on its own `expect`. `x.should…` on any receiver when `chai.should()` is called or `chai/register-should` imported in the file. |
| `node:assert` (`assert`) | `assert` (default, namespace or `{ strict as assert }`) bound from `assert`, `node:assert`, `assert/strict`, `node:assert/strict`. Under `/strict`, `equal` is `strictEqual`. |
| Sinon (`sinon`) | `sinon` bound from `sinon`; `sinon.assert.*`. sinon-chai's chains are Chai rows. |

### 9.4 Tables

One file per library; levels follow Spec 013 §7 (negative checks `shape`, a throw of `Error` or of no type `shape`, not-empty one check, at-least-once one check). `.not.` before a matcher, Chai's `.not`, and every `notX`/`doesNotX` row are negative.

| Library | Rows (level) |
|---|---|
| Jest (`jest`) | `toBe`, `toEqual`, `toStrictEqual` (exact; an `asymmetric` argument anywhere inside the expected value makes it bounded, qualifier `(asymmetric)`, and a top-level `expect.anything()` shape), `toBeNull`, `toBeUndefined`, `toBeNaN` (exact), `toBeDefined` (shape), `toBeTruthy` (shape: truthiness, as Spec 073 §9.3), `toBeFalsy` (exact, expected `false`, as Spec 073's falsiness), `toHaveLength(n)` (exact, aspect `count`, expected `n`), `toBeGreaterThan`, `toBeGreaterThanOrEqual`, `toBeLessThan`, `toBeLessThanOrEqual` (bounded, `lowerBound`/`upperBound`; on a count, Spec 013 §7.2 rule 3), `toBeCloseTo(x, d)` (bounded, `precision` `d` when given; the default 2 isn't written), `toContain`, `toContainEqual`, `toMatch`, `toMatchObject`, `toHaveProperty(p, v)` (bounded), `toHaveProperty(p)` (shape), `toBeInstanceOf(T)` (shape, expected `T`), `toThrow()` / `toThrowError()` (throws, shape), `toThrow(T)` (exact for a named class; `Error` shape), `toThrow(new T('m'))` (exact), `toThrow('m')`, `toThrow(/m/)` (bounded: a message substring or pattern), `toThrowErrorMatchingSnapshot()`, `toThrowErrorMatchingInlineSnapshot(s)` (throws, exact); `toMatchSnapshot()` (exact, no expected: the value is in the `.snap` file, which XP009 compares entry by entry, Spec 085 §6.1), `toMatchInlineSnapshot(s)` (exact, expected `s` decoded: the inline twin of a `.snap` entry, so XP009 sees it change through facts); calls, aspect `calls`, root the mock (§9.7): `toHaveBeenCalled()` (shape, `minCount` 1), `toHaveBeenCalledTimes(n)` (exact, `exactCount` n), `not.toHaveBeenCalled()` (exact, `exactCount` 0: rule 1's exception), `toHaveBeenCalledWith`, `toHaveBeenLastCalledWith`, `toHaveBeenNthCalledWith` (bounded: arguments checked, count not), `toHaveReturned` (shape), `toHaveReturnedTimes(n)` (exact), `toHaveReturnedWith`, `toHaveLastReturnedWith`, `toHaveNthReturnedWith` (bounded); Jest's old aliases (`toBeCalled`, `toBeCalledWith`, `toBeCalledTimes`, `lastCalledWith`, `nthCalledWith`, `toReturn`, `toReturnWith`, `toThrowError`) map to their row. `expect.assertions(n)` (exact, no subject), `expect.hasAssertions()` (shape, no subject): removing one from an async test is a weakening. Modifiers: `.resolves` (the row on the resolved value), `.rejects` (aspect `throws`, the row's level; `rejects.toThrow(T)` as `toThrow(T)`), `expect.soft(…)` (Vitest; the same rows). |
| Vitest (`vitest`) | `toHaveBeenCalledOnce()` (exact, `exactCount` 1), `toHaveBeenCalledExactlyOnceWith(…)` (exact, `exactCount` 1), `toBeOneOf([…])` (bounded), `toBeTypeOf(t)` (shape), `toMatchFileSnapshot(p)` (exact, no expected), `toHaveResolved*` as their `toHaveReturned*` twins; `expect.poll(fn, opts).<row>` (the row, root `fn`'s body as §9.7's throws rule reads a lambda; `opts.timeout` is a timeout, §10.1). `expectTypeOf`, `assertType` (compile-time checks): unrecognized. |
| jest-dom (`jestdom`) | `toBeInTheDocument`, `toBeVisible`, `toBeEmptyDOMElement` (shape for the first two; exact the third), `toBeDisabled`, `toBeEnabled`, `toBeChecked`, `toBePartiallyChecked`, `toBeRequired`, `toBeValid`, `toBeInvalid`, `toHaveFocus` (exact: one state), `toHaveValue(v)`, `toHaveDisplayValue(v)`, `toHaveAttribute(a, v)`, `toHaveAccessibleName(v)`, `toHaveAccessibleDescription(v)` (exact; without `v`: shape), `toHaveTextContent`, `toHaveClass` (`{ exact: true }`: exact), `toHaveStyle`, `toContainElement`, `toContainHTML`, `toHaveFormValues` (bounded). |
| Chai (`chai`) | A chain `expect(x).<chain>` or `x.should.<chain>`: language chains ignored; `.equal`/`.equals`/`.eq`, `.eql`, `.deep.equal`, `.members`, `.all.keys`, `.lengthOf(n)` (count), `.true`, `.false`, `.null`, `.undefined`, `.NaN` (exact), `.empty` (exact, count 0), `.ok` (shape), `.exist` (shape; `.not.exist` exact `null`), `.a(t)`/`.an(t)`, `.instanceOf(T)` (shape), `.above`, `.least`, `.below`, `.most` and their aliases `gt`, `gte`, `lt`, `lte`, `greaterThan`, `lessThan` (bounded; after `.lengthOf` a count), `.within(a, b)` (bounded, both bounds), `.closeTo(x, d)`/`.approximately` (bounded, `tolerance` d), `.include`/`.contain`/`.includes`/`.contains`, `.include.members`, `.any.keys`, `.match`, `.string`, `.oneOf`, `.property(p, v)` (bounded), `.property(p)` (shape), `.throw()` (shape), `.throw(T)` (exact; `Error` shape), `.throw('m')`, `.throw(/m/)` (bounded); chai-as-promised `.eventually` (passes through), `.rejectedWith(T)` (throws, exact), `.rejected` (throws, shape), `.fulfilled` (shape); sinon-chai `.called` (shape, `minCount` 1), `.calledOnce`/`.calledTwice`/`.calledThrice` (exact, 1/2/3), `.callCount(n)` (exact), `.not.called` (exact, 0), `.calledWith`/`.calledWithExactly`/`.calledWithMatch` (bounded), `.calledOnceWith`/`.calledOnceWithExactly` (exact, 1). `.satisfy(fn)`: unrecognized. Chai's `assert`: as `node:assert`'s rows, plus `isTrue`, `isFalse`, `isNull`, `isUndefined`, `isNaN`, `sameMembers`, `sameDeepMembers` (exact), `isEmpty` (exact, count 0), `lengthOf(x, n)` (exact, count n), `isOk`, `exists`, `isDefined`, `isNotNull`, `isNotEmpty`, `typeOf`, `instanceOf`, `property` (shape; `isNotOk` exact `false`), `isAbove`, `isAtLeast`, `isBelow`, `isAtMost` (bounded), `closeTo`/`approximately` (bounded, `tolerance`), `include`, `includeMembers`, `match`, `propertyVal` (bounded), `isRejected` (throws). |
| `node:assert` (`assert`) | `assert(c)`, `assert.ok(c)` (condition, §9.5), `equal`, `strictEqual`, `deepEqual`, `deepStrictEqual`, `partialDeepStrictEqual` (exact; the last bounded), `notEqual`, `notStrictEqual`, `notDeepEqual`, `notDeepStrictEqual`, `doesNotMatch`, `doesNotThrow`, `doesNotReject` (shape), `match` (bounded), `throws(fn, T)`, `rejects(p, T)` (throws: exact for a named class, a validation object `{ name, message }` exact, a RegExp bounded, `Error`, none or a validation function shape), `ifError(v)` (exact, expected `null`), `fail` (exact, no subject). A trailing `string` is the message. |
| Sinon (`sinon`) | `sinon.assert.called` (shape, `minCount` 1), `calledOnce`, `calledTwice`, `calledThrice` (exact 1/2/3), `callCount(s, n)` (exact), `notCalled` (exact 0), `calledWith`, `calledWithExactly`, `calledWithMatch`, `alwaysCalledWith` (bounded), `calledOnceWithExactly` (exact 1), `threw(s)` (throws, shape; with a type exact). Root the spy or stub. |

**Every throws row** is exact for a named class and shape for `Error` or no type (Spec 013 §7.2 rule 2), as Java's `Exception` and Python's `Exception`.

Libraries without rows (unrecognized when called as an entry point): `should.js`, `expect.js`, `unexpected`, `power-assert` (`assert` rewritten: read as `node:assert` when bound from `power-assert`), Testing Library queries (`getBy*`, `findBy*` throw when nothing matches but are queries, not assertions: not counted), Playwright's `expect` (§16).

**Count folding** (Spec 003 §12 for JS): `.length` and `.size` (properties) fold into their receiver with aspect `count`; `toHaveLength(n)` and Chai's `.lengthOf(n)` are count checks. So `expect(items).toHaveLength(3)` and `expect(items.length).toBe(3)` are one check, and `expect(items.length).toBeGreaterThan(0)` is the not-empty check (shape, no parameter). Mock call counts fold into the mock with aspect `calls`: `m.mock.calls.length` and `m.mock.calls` under `toHaveLength` (Jest), `s.callCount`, `s.called`, `s.calledOnce`, `s.notCalled` (Sinon) in a condition (§9.5), as Spec 073's `call_count`.

### 9.5 Conditions

A condition argument (`assert(c)`, `assert.ok(c)`, `expect(c).toBe(true)`, `.toBe(false)`, `.toBeTruthy()`, `.toBeFalsy()`, Chai's `expect(c).to.be.true`/`.false`/`.ok`, `assert.isTrue(c)`) is read by its form when the form is one of these; otherwise the row above applies to `c` as a value (`expect(valid).toBe(true)` is exact, expected `true`; `expect(user).toBeTruthy()` is truthiness).

| Form | Level | Root | Parameters, expected |
|---|---|---|---|
| `a === b`, `a == b`, `Object.is(a, b)` | exact | the non-constant side | expected the other side |
| `a !== b`, `a != b` | shape | `a` | none |
| `a < n`, `a <= n`, `a > n`, `a >= n` | bounded | `a` | `lowerBound`/`upperBound` |
| `a instanceof T`, `Array.isArray(a)`, `typeof a === 't'` | shape | `a` | expected `T` / `t` |
| `a.includes(b)`, `a.startsWith(b)`, `a.endsWith(b)`, `re.test(a)`, `a.match(re)` | bounded | `a` | expected `b` / `re` |
| `!a` (falsiness) | exact | `a` | expected `false` |
| `a` (any other expression: truthiness) | shape | `a` | none |
| `x && y`, `x \|\| y`, `!` pushed through comparisons | as Spec 013 §9 | | |

Count folding and mock folding (§9.4) apply to `a`.

### 9.6 Try–fail–catch, swallowed and floating

**Try–fail–catch.** `try { act(); <fail>; } catch (e) { … }` where `<fail>`, the last statement of the `try` block, is `assert.fail(…)`, `expect.fail(…)` (Chai, Vitest), `fail(…)` (Jest's Jasmine global; under jest-circus it is undefined and throws a `ReferenceError`, which the catch also catches) or `throw new Error(…)`: one throws assertion, root the statement before `<fail>`, matcher `<library>:fail(tryCatch)` (`js:` for the bare `throw`), span the `try` statement; `<fail>` isn't counted again. JS's `catch` takes every error, including `<fail>`'s own, so the test fails only if the catch block checks the error in a way `<fail>`'s own error fails: **exact** when the catch holds an assertion on `e` or a member of it that names a class other than `Error` (`expect(e).toBeInstanceOf(ValidationError)`, shape by its row but here the only type check: exact) or checks the message or code exactly (`expect(e.message).toBe('…')`), **bounded** when it checks a message substring or pattern; a catch that rethrows `e` under a condition (`if (!(e instanceof ValidationError)) throw e;`, `if (e.message !== '…') throw e;`) counts as that check; otherwise (no check, or one `<fail>`'s error passes too: `toBeInstanceOf(Error)`, `toBeDefined()`, truthiness) the assertion is `swallowed` (the test can't fail: a weakening for XP001). The catch's own assertions on `e` are not counted apart.

**Swallowed** (Spec 013 §11.3): an assertion inside a `try` whose `catch` neither rethrows (a `throw` statement in it) nor holds an assertion, or inside a `.then(cb)` callback whose chain ends in a `.catch(cb2)` that does neither. An assertion inside the `.catch` callback itself checks the rejection and isn't swallowed.

**Floating** (a JS-only way to never fail): an assertion whose failure reaches no one. It is `swallowed: true` too, since the effect is the same, when it is: a `.resolves`/`.rejects` chain, or inside a `.then`/`.catch`/`.finally` callback, whose outermost promise expression is an expression statement that is neither `await`ed nor `return`ed (nor returned as an arrow's expression body, nor assigned to a name the test later awaits or returns). Not for a test whose callback takes a `done` callback under Jest or Mocha (the test waits for it): a declared parameter, or for `.each`/`.for` tests, more parameters than a row has values (Jest's own rule; a tagged-template or object row has one value), since the others are the row's. Vitest's first parameter is the test context, not `done`, so the rule applies there. So `await expect(p).resolves.toBe(1)` → `expect(p).resolves.toBe(1)` reads as a weakening.

**`inLoop`**: inside `for`, `for…of`, `for…in`, `while`, `do`, or a callback passed to `forEach`, `map`, `every`, `some`, `filter`, `reduce`.

### 9.7 Subjects, constants and expected values

As Spec 013 §8 and §10 and Spec 072 §9.6: roots normalized with `this.` dropped, TS wrappers (§5.2) dropped, `?.` kept. A `throws` root is the lambda's body (`expect(() => sut.pay(-1)).toThrow(…)` → `sut.pay(-1)`; a block body with one expression statement → it; an `async () => await x` → `x`) or, for `.rejects` and `assert.rejects`, the promise expression with a leading `await` dropped. A `calls` root is the mock expression (`gateway.send`, `send`, `jest.mocked(gateway.send)` → `gateway.send`).

**Constants** (Spec 013 §7.3): literals, `undefined`, unary and binary operators over constants, template literals without substitutions, array and object literals of constants, a `const` (or a `let` never assigned again: no assignment, `++`/`--`, destructuring target, `for` target) in the test with a constant initializer, a module-level `const` with one, a `static readonly` (TS) or `static` field of a same-file class with one. **Numbers**: `_` dropped; `0x`, `0o`, `0b` and legacy octal (`010`; `08` and `09` stay decimal) converted to decimal before `ExpectedValues.Number`. A `bigint` is its tokens (`10n !== 10`). **Strings**: JS escapes (`\n`, `\t`, `\r`, `\b`, `\f`, `\v`, `\0`, `\xHH`, `\uXXXX`, `\u{…}`, legacy octal `\7`, line continuation dropped; an unknown escape is the character itself, `\q` → `q`); a template literal's cooked value; `+` of literals joined. JS has no char type.

**`expected.resolved`** is written through this same-file constant lookup (§10.2's names), as Specs 072 §9.6 and 073 §9.6 do (§21).

### 9.8 Helpers and helper calls

Same-file helpers as Spec 013 §12.1: a call `f(…)` to a function declared in the file at module level or in an enclosing suite callback (a `function` declaration, or a `const` bound to an arrow or function expression), filtered by argument count (defaults and rest parameters considered). One candidate: followed once per call site with substitution (Spec 013 §12.2). A hook is never a helper.

Helper names (Spec 013 §12.3 for JS): a call to a function not declared in this file (imported, or a global) whose last name starts with `assert`, `verify`, `expect`, `check`, `ensure` or `should`, followed by an uppercase letter, a digit, `_` or the end (`expectValidOrder`, `assertNoErrors`, `checkTotals`; not `checkout`, and not `expect` or `assert` themselves when §9.3 binds them to a library). Calls a library row takes are never helper calls.

## 10. JS: timeouts, skips, disabled tests (Specs 014, 015)

### 10.1 Timeouts

| `source` | Pattern | Value |
|---|---|---|
| `frameworkAttribute` | Jest/Vitest: a number as the test call's third argument; Vitest: `{ timeout: n }` as its options (§6.2) | `n` ms. Vitest `0`: `infinite` (documented "disable"); Jest `0`: `unresolved` *(expected: not documented)* |
| `frameworkAttribute` | The nearest enclosing suite's: Vitest `describe(t, { timeout: n }, fn)` or `describe(t, fn, n)`; Mocha `this.timeout(n)` in the suite's `function` callback, `describe(…).timeout(n)` | as above; Mocha `0`: `infinite` |
| `frameworkAttribute` | Mocha `this.timeout(n)` in the test's `function` callback, `it(…).timeout(n)` | ms; `0`: `infinite`. Mocha also takes ms-strings (`'2s'`, `'1.5m'`, `'500ms'`), folded by `ms`'s units |
| `frameworkAttribute` | The file's: `jest.setTimeout(n)` or `vi.setConfig({ testTimeout: n })` at module level or in a module-level `beforeAll`/`beforeEach` | ms |
| `elapsedAssertion` | An upper bound (§9.5, §9.4) whose root is a local assigned once from `<clock>() - t0` (or the bound's operand is that subtraction), where `t0` is a local assigned from `<clock>()` and `<clock>` is `Date.now`, `performance.now` or `process.hrtime.bigint` (ns) | the bound in ms |
| `delayRace` | `Promise.race([p, new Promise((_, reject) => setTimeout(reject, n))])` and the same with a same-file helper returning such a promise | `n` ms |
| `cancellationToken` | `AbortSignal.timeout(n)` | `n` ms |
| `polling` | Testing Library `waitFor(fn, { timeout: n })`, `findBy*(…, …, { timeout: n })`; `vi.waitFor(fn, n \| { timeout: n })`, `vi.waitUntil(…)`, `expect.poll(fn, { timeout: n })` | `n` ms; no option: no fact (the default is config) |

Only the nearest `frameworkAttribute` is written, in that order (test, then suites outward, then the file): it is the one that applies. A config file's `testTimeout` is XP010's (§14), not a fact. `Infinity` and `Number.MAX_SAFE_INTEGER` are `unresolved` (Node clamps large timers). Units fold through Spec 014 §5.1 (JS `/` is true division).

### 10.2 Values and names

Spec 014 §5's fold with JS's names (§9.7's constants): a local, then a suite variable with a constant initializer and no other assignment (§6.5), then a module-level `const`; the 8-name and cycle limits. A `.each` argument is `unresolved`.

### 10.3 Skips

| `how` | Pattern | `conditional` | `reason` |
|---|---|---|---|
| `attribute` | `.skip` on the test or an enclosing suite; `xit`, `xtest`, `xspecify`, `xdescribe`, `xcontext` | — | the attached block's comment text (below) |
| `attribute` | `.todo`; under Mocha and Vitest, a test call with no function (§6.2): a test with no body that reports as pending or todo and never runs | — | as above |
| `attribute` | `.failing` (Jest), `.fails` (Vitest): the test passes when its body fails, so a real failure no longer fails the run (Spec 073's `xfail`) | — | as above |
| `attribute` | `.skipIf(c)`, `.runIf(c)` on the test or a suite (Vitest); `(c ? it : it.skip)(…)` and its mirror, directly or through a same-file `const` alias | yes | as above |
| `attribute` | **Focus elsewhere** (Jest and Mocha): another test or suite in the file has `.only`, `fit` or `fdescribe`, and this test is outside every focused one | — | none; span the `.only` |
| `runtime` | Mocha `this.skip()` in the test's `function` callback or a `before`, `beforeEach`, `setup` or `suiteSetup` of an enclosing suite; Vitest `context.skip()` / a destructured `skip()` in the test or a `beforeEach` | when under an `if`, or given a condition (Vitest `skip(c, note)`) | the note when a string literal |

**Reason from comments.** JS skips take no reason, and teams write it above (`// flaky on CI` above `it.skip(…)`). The attached block's line comments other than markers and suppressions, each without `//` and one following space, joined by `\n`, are the reason. XP003 matches its flakiness keywords there (Q28).

**Focus** is a skip only where the runner obeys it in CI: Jest runs a focused test alone in its file whatever the environment; Mocha does unless `--forbid-only` is set (in config or on the command line, which the analyzer can't see: §18); Vitest fails the run when `.only` is present in CI unless `allowOnly` is set, so a Vitest file gives no focus skip (XP010 reads `allowOnly`, §14). Mocha's `.only` also hides tests in other files; only this file's are seen.

One skip per test as Spec 015 §8. No case skips: JS has no per-case skip.

### 10.4 Disabled tests (Spec 003 §3.8)

- `commentedOut`: §10.5.
- `preprocessor`: §6.6's `if (false)` / `if (0)`.
- `attributeRemoved`: the old side's live test has no live test of that `name` on the new side, and exactly one call or function on the new side of the same file that is no test has the same `body.hash` and either the same title text (a call `f('sums the item prices', () => …)` whose callee is no longer a test function: `it` → `it_`, a removed alias) or the same enclosing suite (a test turned into `function sumsItemPrices() { … }`). The disabled entry takes the **old** test's `name`, so Spec 017 pairs it (Spec 073 §10.4's rename rule).

### 10.5 Commented out

Spec 015 §10.2's algorithm with JS's syntax, outside every test callback (suite callbacks included): runs of `//` lines (the `//` and one following space removed) and `/* … */` comments that aren't JSDoc (`/**`). Read only when the text holds `it(`, `test(`, `specify(`, `describe(`, `context(` or one of them with a modifier. An attempt starts at a line whose first token is a test function, and parses from there to the end of the run as a program with the file's grammar; kept when the tree has no `ERROR` node and holds a test by §6.2 (the file's bindings apply). A commented suite gives one disabled test per test in it, named with the titles of the suites the comment sits in, so it pairs with the old test.

## 11. JS: mocks, constructions, value origin, class under test (Spec 016)

### 11.1 Module mocks

`jest.mock(m[, factory])` at module level and `vi.mock(m[, factory])` (also `vi.mock(import('m'), …)`) anywhere in the file are hoisted: they replace module `m` for the whole file (Vitest hoists `vi.mock` to the top of the file wherever it is written). A **mocked module** gives each test that uses a binding from it:

- one `mock { variable: <specifier as written>, library: jest | vitest, type: <module type of m> }` (§2; a bare specifier's last `/`-segment); and
- one `mock { variable: <binding>, type: <imported name> }` per CapWords binding from `m` the test uses (a class, a component).

Without a factory (automock), every export is replaced. With a factory returning an object literal, only its keys are replaced: a spread of the real module (`...jest.requireActual(m)`, `...(await vi.importActual(m))`, `...(await importOriginal())`) or a key whose value reads from it keeps those exports real, and the module mock is `partial: true`; bindings not replaced give no binding mock. A factory that isn't an object literal replaces everything. `vi.mock(m, { spy: true })` (Vitest 3) keeps the implementations: `partial: true`. `jest.mock` inside a function (babel-jest hoists it only to the top of that block), `jest.doMock`, `vi.doMock` and `jest.unstable_mockModule` replace `m` only for `require(m)` and `await import(m)` after them in the same function: the bindings those give are mocks, static imports aren't. `jest.createMockFromModule(m)`, `jest.requireMock(m)` and `vi.importMock(m)` return a mock of `m`.

Specifiers compare as §2's relative modules. A module a setup file mocks (`setupFiles`) isn't seen (§18).

### 11.2 Function mocks and spies

| Form | Fact |
|---|---|
| `jest.fn()`, `vi.fn()` (any implementation) held in a local, suite variable or object property | `mock { library: jest \| vitest }`, **no `type`** (Spec 073 §21's optional `type`) |
| an object literal with a `jest.fn()`/`vi.fn()` member, typed (TS) by an annotation, `as T`, `satisfies T` or `Partial<T>`, `jest.Mocked<T>`, `Mocked<T>`, `MockedObject<T>` | `type: T`; untyped: no `type` |
| `mock<T>()`, `mockDeep<T>()` (`jest-mock-extended`, `vitest-mock-extended`); `createMock<T>()` (`@golevelup/ts-jest`, `@golevelup/ts-vitest`) | `type: T`, library as the import's package |
| `jest.spyOn(o, 'm')`, `vi.spyOn(o, 'm')` | `partial: true` (a spy calls through until a setup replaces it); `type`: `X` for `X.prototype` or a CapWords binding `X`, the module type for a namespace import (`import * as billing`), the construction's type when `o` holds one (§11.4), else none |
| Sinon: `sinon.stub()`, `sinon.fake()` | `mock { library: sinon }`, no `type` |
| Sinon: `sinon.createStubInstance(T)`, `sinon.mock(o)` | `type: T` / `o`'s as above |
| Sinon: `sinon.stub(o, 'm')`, `sinon.spy(o, 'm')`, `sinon.replace(o, 'm', f)` | `partial: true`, `type` as `spyOn` |

`jest.mocked(x)`, `vi.mocked(x)` and `x as jest.Mock` are transparent: they name the mock `x`.

### 11.3 Setups

`m.mockReturnValue(v)`, `m.mockResolvedValue(v)` (returns `v`), `m.mockReturnValueOnce(v)` / `mockResolvedValueOnce` (several: returns many), `m.mockImplementation(fn)`, `mockImplementationOnce` (configures a return; `returns` the body when `fn` is an arrow with an expression body), `jest.fn(() => v)` / `vi.fn(() => v)` (returns `v`); `mockRejectedValue`, `mockImplementation(() => { throw … })` don't configure a return (Spec 016 §8.2). Sinon: `s.returns(v)`, `s.resolves(v)`, `s.callsFake(fn)` (as `mockImplementation`), `s.withArgs(…).returns(v)` (with an `asymmetric` or `sinon.match.any` argument: Spec 016 §8.2's "any"), `s.throws()`, `s.rejects()` (no return). A module factory's key with one of these values is a setup on the module mock, member the key. Member path: the spied method (`spyOn(o, 'm')` → `m`), the property path from the mock (`gateway.send.mockReturnValue` → `send`), `X.prototype.m` → `m` on `X`'s mock.

### 11.4 Constructions

`new T(…)` (`via: new`); a JSX element whose tag is a CapWords binding (`<Cart items={…} />`, `via: factory`: React builds it); `TestBed.createComponent(T)` (`via: factory`). `declared` as Spec 016 §7.3 with JS's names (`sut`, `subject`, `systemUnderTest`, `underTest`, `cut`, ignoring case), typed only by a TS annotation or a construction it holds. Suite variables count as members (§6.5).

### 11.5 Value origin and class under test

Spec 016 §8's trace with JS's rows: a mock is its own handle; a name holding a mock is `handle(m)`; `m.f()` with a setup on `f` is `mockReturn(m)`; `new B()` of a mocked binding `B` is `handle(B)`; destructuring, `for…of` targets and `await` (dropped) as Spec 016's deconstruction, `foreach` and pattern rows.

Class under test (Spec 016 §9), JS's sources: **name**, the test file's module type (§2: `fee-calculator.test.ts` → `FeeCalculator`, `Cart.test.tsx` → `Cart`), and a top-level suite title that is a CapWords identifier (`describe('FeeCalculator', …)`, `describe(FeeCalculator.name, …)`); **construction** as there; **acting calls** as there, plus: `render(<X/>)`, `mount(<X/>)`, `shallow(<X/>)` (bound from `@testing-library/*` or `enzyme`) act on `X`, and a call of a function imported from a relative module acts on that module's type, so a module of functions can be the class under test (`calculateFee(…)` from `'../src/fee-calculator'` → `FeeCalculator`). `actedOn` is written. `TypeNames.Matches` unchanged. With §11.1's module type, `jest.mock('../src/fee-calculator')` added to a test of `FeeCalculator` reads as XP004's class under test mocked.

### 11.6 Declared types (Spec 018 §5.2)

`JsDeclaredTypeReader`: the file's module type (§2), then the name of every `class` declaration and named class expression bound to a `const`, and (TS) every `interface` and `abstract class`; not `enum`, `type` aliases or functions. The module type is what lets a changed `src/fee-calculator.ts` of functions count for a test of `FeeCalculator`. A file with syntax errors is still read. Spec 018 §5.3 step 3 counts `javascript` and `typescript` as one language for this (§21): a `.test.ts` of a `.js` module is common during a migration.

## 12. Fixtures

| Path | Content |
|---|---|
| `samples/javascript/discovery/` | Cases with `old.<ext>`/`new.<ext>` and expected `facts.json` (Spec 012 §11.2), in `.js`, `.mjs`, `.ts` and `.tsx`: nested suites, `test`/`it`/`specify`, `context`, Mocha TDD, every modifier and chain order, `.each` with arrays and tagged templates, `describe.each`, `test.extend` with a fixture, a re-exported `test`, static titles (literal, const, a same-file `X.name`) and an imported `X.name` (dynamic) and dynamic ones, duplicate titles, CJS and ESM bindings, `import type`, a shadowed `it`, `if (false)`, fingerprints (comment, two that conflict, on a `.each`), suppressions, commented-out tests and suites (line, block, JSDoc that isn't one, prose), renames that disable, parse errors (Flow). |
| `samples/javascript/assertions/`, `timeouts/`, `skips/`, `mocks/` | One case per row family of §9–§11, with the C# fixture's twin where one exists: `expect(fee).toBe(42.5)` → `expect(fee).toBeGreaterThan(0)`, `toHaveLength(3)` → `expect(items.length).toBeGreaterThan(0)`, `toThrow(ValidationError)` → `toThrow()`, `toBeCloseTo(x, 3)` → `toBeCloseTo(x, 1)`, a moved helper, try–fail–catch with and without a check on `e`, an `await` dropped from `.resolves`, Chai on Vitest's `expect`, `jest.mock` of the module under test with and without `requireActual`, `vi.spyOn` on a namespace, Sinon stubs, `jest.Mocked<T>`, `mock<T>()`, a `this.timeout` in a suite, `.only` beside two tests, `it.skip` with a `// flaky` comment. |
| `samples/facts/jest-weakened/` | Re-expected from the analyzer (§21): `expect(items.length).toBeGreaterThan(0)` becomes shape with no parameter (Spec 013 §14.2's correction), constructions get `actedOn: true`, spans and tokens as the analyzer writes them. Read by Specs 028–031. |
| `samples/facts/vitest-weakened/` | Spec 003 §9's non-C# review for Vitest and TS: a `toEqual` hollowed to `toBeDefined`, `it.skip` with a `// flaky` reason, a timeout option `500` → `5000`, `vi.mock('../src/fee-calculator')` added to the `FeeCalculator` test with the asserted value traced to `mockReturnValue`. Read by Specs 028–031. |
| `samples/identity/javascript/` | Spec 002 §10's form: a workspace repository with `packages/web` (Jest 30, `.tsx`), `packages/api` (Vitest 3, `.ts`, a workspace `projects` config) and `packages/legacy` (Mocha 11, Chai, Sinon, CJS), where `packages/web` and `packages/api` both have a test titled `Cart totals sums the item prices`; sources with nested suites, `.each`, a dynamic title, a fingerprinted test, a focused test, a skipped one; **captured** reports: jest-junit 16 with defaults, with `{classname}`/`{title}` and `addFileAttribute`, with `ancestorSeparator: " › "`; Vitest's `junit` from the package and from the root; mocha-junit-reporter 2 with defaults and switched; `cases.json` with run name, source file and fingerprint join per record. |
| `samples/results/junit/jest-junit/`, `vitest/`, `mocha-junit-reporter/` | Spec 020 §13's captures, re-expected with JS names; Vitest's and mocha-junit-reporter's added, retries on (`retry: 2`, `this.retries(2)`). |
| `samples/javascript/corpus/`, `samples/javascript/fuzz/` | The grammar corpus (§4) and hostile inputs (Spec 072 §4.5), per grammar. |
| `samples/rerun/` | §13's builder goldens. |
| `samples/pipeline/node/` | §14's XP010 cases. |

## 13. Re-run builders (Spec 081 §9)

`RerunRunner.Jest` and `Vitest` become built; Spec 081 §4's `NotBuilt (Spec 074)` cells become `Built (§9)`. Launchers are kept in front of the rebuilt argv, in a form that never installs: `npx` becomes `npm exec --no --`, `bunx` becomes `bun run` (both would fetch a missing package from the registry, against AGENTS.md's no-outbound rule); `pnpm exec` and `yarn` run local binaries only *(expected)*.

### 13.1 Selecting

Per test, as Spec 081 §5.1: `Indistinct` skipped. The **pattern** is the run name (the full title) escaped as Spec 081 §7.2's `:regex`, with each space then written `\s+(?:[>›]\s+)?` (§7.1's `Canonical` collapsed whitespace and dropped ` > ` and ` › ` inside titles, which Jest and Vitest still print). A batch's patterns are joined as `^(?:p1|p2|…)$` into one `-t` value: both runners match `-t` against the full title, ancestor titles and title joined by spaces, Jest without case *(expected)*. Over-selection (a test elsewhere with a matching title, a case-insensitive twin) costs time only (Spec 081 §1). A test whose name the JS rule didn't read (an unknown writer, a renamed suite name, §7.4) is selected by its whole name and matches nothing: it shows as not re-run (Spec 080), never as passed.

**Files.** Tests with a `source.file` inside `WorkingDirectory` go in invocations that also name their files (relative, `/`); tests without one, or outside it (`../`), go in their own invocations with no file argument (every file is loaded and filtered by name: slower, still correct). Scope `Test`: one result per selected title. Batches by Spec 081 §5.4's budget, files and patterns both counted, ordinal order.

### 13.2 Jest

| Removed (each with its values: `--opt v`, `--opt=v`; array options take every following token up to the next one starting with `-`, as Jest's argument parser does) | Why |
|---|---|
| Positional arguments (path patterns), `--testPathPattern`, `--testPathPatterns`, `--testPathIgnorePatterns`, `--runTestsByPath`, `--findRelatedTests`, `-t`, `--testNamePattern`, `-o`, `--onlyChanged`, `--changedSince`, `--changedFilesWithAncestor`, `--lastCommit`, `-f`, `--onlyFailures`, `--shard`, `--listTests` | Replaced by the selection. |
| `-b`, `--bail`, `--watch`, `--watchAll` | `--bail` would stop the batch at the first failure again; watch never exits. |
| `-u`, `--updateSnapshot`, `--ci` (added back) | A re-run must not write snapshots. |
| `--coverage`, `--collectCoverage`, `--outputFile` | A partial re-run would overwrite the first run's coverage and JSON files, which later steps upload. |

Options that take a value are those of the pinned Jest's `--help` (`-c`, `--config`, `--rootDir`, `--roots`, `--projects`, `--selectProjects`, `-w`, `--maxWorkers`, `--testTimeout`, `--reporters`, `--testEnvironment`, `--seed`, …); an option Jest doesn't define, followed by a token that doesn't start with `-`, keeps it as its value (Spec 073 §13's rule).

**Added**, after the kept tokens: `--ci`, `--coverage=false` (overrides `collectCoverage` in config), then `--runTestsByPath` and the files when the invocation has files, then `-t` and the pattern. **Results** through jest-junit's environment variables, which override its reporter options *(expected)*: `JEST_JUNIT_OUTPUT_DIR=<ResultsDirectory>/<n>`, `JEST_JUNIT_OUTPUT_NAME=r.xml`, `JEST_JUNIT_UNIQUE_OUTPUT_NAME=false`; jest-junit stays configured as the team configured it (its templates decide the names, §7.3), so no `--reporters` is added. `RerunInvocation.Environment` (new, §21) carries them; Spec 080 sets them on the child process only.

### 13.3 Vitest

The subcommand is the first token after the program when it is `run`, `watch`, `dev` or `related`: `run` kept, the others replaced by `run` (`related`'s file arguments removed). Any other first token (`vitest src/cart`) is a filter, removed below, and `run` is inserted after the program. Removed: positional filters, `-t`, `--testNamePattern`, `--changed`, `--shard`, `--bail`, `-w`, `--watch`, `-u`, `--update`, `--coverage` and every `--coverage.*`, `--outputFile` and every `--outputFile.*`. Value-taking options from the pinned Vitest's `--help`, with Spec 073 §13's rule for unknown ones.

**Added**: `--coverage.enabled=false`, `--outputFile.junit=<ResultsDirectory>/<n>/r.xml`, `--reporter=junit` only when the team's argv names reporters and none is `junit` (CLI reporters replace the config's; with none named, the config's `junit` reporter wrote the first run's file and stays), then `-t` and the pattern, then the files (Vitest's positional filters are path substrings, so a file also selects files whose path contains it: time only). Results: `ResultsDirectory` as Spec 081 §5.4.

### 13.4 Package scripts (`PackageScripts`)

Most JS pipelines run `npm test`, which Spec 081 §4 calls `UnknownRunner`. `PackageScripts.Resolve(argv, packageJsonText)` (`Xping.Core/Rerun`, pure) turns a script run into the command it runs, so §13.2–§13.3 apply (O4):

- **Recognized**: `npm test`, `npm t`, `npm run <s>`, `npm run-script <s>`; `yarn <s>`, `yarn run <s>`; `pnpm <s>`, `pnpm run <s>`; `bun run <s>`; each only when `scripts.<s>` exists (`npm test` and `npm t` read `scripts.test`). Otherwise, and for package-manager subcommands (`exec`, `dlx`, `x`, `add`, `install`, …), Spec 081 §4's launcher rule applies unchanged: `yarn jest` and `pnpm exec vitest` with no such script stay `Jest` and `Vitest`. Extra arguments (`npm test -- --ci`, `yarn test --ci`) are appended to the script's command. Workspace forms (`npm -w`, `yarn workspace`, `pnpm --filter`, `pnpm -r`) and task runners (`turbo`, `nx`, `lerna`) stay `UnknownRunner` (§16).
- **The script**: `scripts.<s>` of the `package.json` Spec 080 finds, the nearest from `WorkingDirectory` upward, as the package manager finds it. Split into segments as Spec 086 §5.3 does; exactly one segment must be a `jest` or `vitest` command (after `NAME=value` words and the prefixes `cross-env`, `env`, `npx`, `node` with a path ending in `jest/bin/jest.js` or `vitest/vitest.mjs`). Other segments (a `tsc &&` before it, an `|| true` after it) are dropped: they ran in the first run, and the re-run's exit code is ignored (Spec 081 §1). A segment that is itself `npm run <s2>` (or the yarn and pnpm forms) is followed, at most three levels, a cycle is `UnknownRunner`. No test segment, or two: `UnknownRunner`.
- **The invocation**: `NAME=value` words and `cross-env` assignments go to `RerunInvocation.Environment` (`NODE_OPTIONS=--experimental-vm-modules jest` keeps its option); the program runs through the package manager's exec so local binaries resolve: `npm exec --no -- <program> …`, `yarn <program> …`, `pnpm exec <program> …`, `bun run <program> …` (never `bunx`, which installs a missing package from the registry: AGENTS.md's no-outbound rule) *(expected: `bun run` runs a local binary without installing)*. `RerunUnavailable.Program` names the script (`npm test → jest`) when it fails.

On Windows the package managers are batch files and `-t`'s `^`, `(`, `)`, `|` are `cmd.exe` syntax, so such an invocation isn't `CmdSafe` (Spec 081 §5.5) and doesn't run there; templates naming `node node_modules/jest/bin/jest.js` are the way out (§18).

Cases: one test; two tests in one file; two files; a test without a source file beside one with; `jest --ci --coverage -u src/`, `jest --projects a b --shard=1/3`, `jest --ci --changedFilesWithAncestor`, `jest --config jest.config.ts -t old`, `vitest`, `vitest src/cart --reporter=junit`, `vitest run --coverage --reporter=default --reporter=junit --outputFile.junit=x.xml`, `vitest watch`, `vitest related src/a.ts`, `npm test`, `npm test -- --ci`, `npm run test:unit` → `npm run test:jest` → `jest`, `"test": "tsc && jest || true"`, `"test": "NODE_OPTIONS=--experimental-vm-modules jest"`, `"test": "cross-env TZ=UTC vitest run"`, `"test": "jest && vitest"` (two: unknown), a cycle, `yarn jest` and `pnpm exec jest` with no such script (launcher rule), `yarn test`, `pnpm test`, a title with `(`, `.`, `$` and two spaces, a dynamic printed title, an indistinct test, an unknown writer's whole name, 400 tests in batches.

Phase 5 runs both builders against `samples/identity/javascript/` by hand (`-t` matching, `--runTestsByPath` from a package directory, the environment override, Vitest's `--outputFile.junit` beside a config reporter), records the outcome here and clears the *(expected)* marks.

## 14. XP010 rows (Spec 086)

### 14.1 File kinds

| Role | Kind | Paths | Read |
|---|---|---|---|
| Build | npm package | `**/package.json` | `scripts` (§14.4), `jest` and `mocha` keys (§14.3) |
| TestConfig | Jest | `**/jest.config.{js,cjs,mjs,ts,cts,mts,json}` | §14.3 |
| TestConfig | Vitest | `**/vitest.config.*`, `**/vitest.workspace.*`, `**/vite.config.*` (its `test` key) with the same extensions | §14.3 |
| TestConfig | Mocha | `**/.mocharc.{js,cjs,mjs,json,jsonc,yml,yaml}` | §14.3 |

`node_modules/` paths are never listed (Spec 011 reads tracked files only).

### 14.2 Reading JS config files (`IConfigObjectReader`)

Config files are code. `Xping.Core/Rules` gains `IConfigObjectReader { IReadOnlyList<string> Languages; ConfigObject? Read(string text, CancellationToken ct); }`, implemented by `JsConfigReader` on the JS grammars and injected by the CLI like Spec 018's `IDeclaredTypeReader` (Core can't reference the analyzers). It finds the exported object: `module.exports = <o>`, `export default <o>`, `export default defineConfig(<o>)` (and `defineProject`, `defineWorkspace`, `mergeConfig(a, <o>)` taking `<o>`), an arrow returning one (`defineConfig(() => ({ … }))`, an expression body or one `return`), a same-file `const` holding any of these (one level); TS `as`/`satisfies` dropped. It returns the object as a tree of literal values (string, number, boolean, null, array, object) and `unknown` for anything else (`process.env.CI ? 1 : 0`, a call). An object with a spread is **open**: a key missing from it may come from the spread, so a removed key there is not compared. JSON files (`jest.config.json`, `package.json`, `.mocharc.json`, `.mocharc.jsonc`) and YAML (`.mocharc.yml`) use Spec 086 §6's readers. No exported object, or a parse error: the side is unreadable (Spec 086 §4.3). When the JS parser couldn't load (XPD092), the reader isn't registered and JS config files are not compared.

### 14.3 Config signals

As Spec 086 §6: fires when head has it and base doesn't; anchors the head key (the base one when removed); `setting` the key path (`coverageThreshold.global.lines`, `test.testTimeout`, `projects[1].testTimeout`). Jest's inline `projects` objects and Vitest's `test.projects` / workspace entries are read like the root, keyed by their index. An `unknown` value is not compared.

| Kind | Jest (`jest.config.*`, `package.json` `jest`) | Vitest (`test` key) | Mocha (`.mocharc.*`, `package.json` `mocha`) |
|---|---|---|---|
| `testFilterAdded` / `testFilterChanged` | `testPathIgnorePatterns`, `testMatch`, `testRegex`, `roots`, `testNamePattern` | `include`, `exclude`, `dir`, `testNamePattern` | `grep`, `fgrep`, `invert`, `spec`, `ignore`, `exclude` |
| `testTimeoutLoosened` | `testTimeout`: **effective** values compared, a missing key being the default 5000 ms | `testTimeout` (default 5000; `0` is none) | `timeout` (default 2000; `0` or `false` is none; ms-strings folded) |
| `coverageThresholdLowered` | `coverageThreshold.<scope>.<metric>` lowered or removed (a negative value is "at most N uncovered": more negative is looser) | `coverage.thresholds.<metric>`, per-glob `coverage.thresholds['<glob>'].<metric>`, `coverage.thresholds.100` (true → removed), Vitest 0.x's `coverage.<metric>` | — |
| `failuresIgnored` | `passWithNoTests` true; `testFailureExitCode` set to `0` | `passWithNoTests` true; `allowOnly` true (a committed `.only` then runs alone in CI, §10.3); `dangerouslyIgnoreUnhandledErrors` true | `forbid-only` or `forbid-pending` true on base, not on head |
| `testsSkipped` | — | — | `dry-run` true |

Retries (`retry`, `retries`, `jest.retryTimes`) are evidence, not weakenings (Spec 072 §14). `setupFiles` contents are code (§16).

### 14.4 `package.json` scripts

Each script is read like a pipeline step's script (Spec 086 §5.3: segments, test commands), with `sh -c`'s semantics: errexit and `pipefail` are off, so `thenSucceed`, `exitZero` and `piped` apply. A script with a test command is a **script step**, named `scripts.<name>`; script steps pair by name within the file. Signals as Spec 086 §5.5 for `exitCodeMasked`, `testFilterAdded`/`Changed`, `testsSkipped`, `failuresIgnored`, `coverageThresholdLowered` and the new command-line timeouts (below); `testStepRemoved` when a base script step named `test` or starting with `test:` or `test-` has no test command on head or is gone. Other script names don't fire `testStepRemoved`: a removed `bench` script with a `vitest bench` is no gate. Anchor: the head script's line.

Spec 086 §5.3's `node` row gains `mocha`, `vitest run`, and `npm run <s>`, `yarn <s>`, `yarn run <s>`, `pnpm <s>`, `pnpm run <s>`, `bun run <s>` for a script name `s` that is `test` or starts with `test:` or `test-`. §5.5's flags split the `node` row: **jest/vitest** keep today's (`-t` is a name filter there) plus `--coverageThreshold` and `--coverage.thresholds.<metric>` for `coverageThresholdLowered`, `--testTimeout` for `testTimeoutLoosened`, and Vitest's `--allowOnly` for `failuresIgnored`; **mocha** gets `--grep`, `-g`, `--fgrep`, `-f`, `--invert`, `-i`, `--ignore` (filter), `--dry-run` (skip), `--timeout`/`-t` (timeout: Mocha's `-t` is a timeout, not a filter), and `--no-forbid-only` (ignore). A command-line timeout is compared as §14.3's effective value.

## 15. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD094 | `JsTitleAmbiguous` | info | Once per imported file, when §7.5's ambiguous-title rule left results without the fingerprint one of their candidates has: the count and up to five full titles with their files. ``3 jest-junit results share their title with a test in another file and were keyed by name, not by fingerprint (Cart totals sums the item prices: packages/web/…, packages/api/…). Turn on jest-junit's addFileAttribute so results name their file.`` The writer is the one §7.4 detected; the advice is jest-junit's `addFileAttribute`, or for Vitest and mocha-junit-reporter (which name the file) that the file printed matched no single test file (run from the package's root, §7.5). |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers it. XPD007, XPD008, XPD027 and XPD092 are reused as Specs 002, 003, 012 and 072 define them; XPD026 never applies (§8.1).

## 16. Out of scope

- Runners: Jasmine and Karma (§6.1 rule 4 turns a file off on Jasmine's own globals; a Jasmine spec that uses none of them is read as Jest, §18), `node:test`, Bun's and Deno's test runners, AVA, uvu, Playwright Test and Cypress (e2e; their `expect` and fixtures differ). A file whose test functions bind to none of §6.1's modules has no tests. By demand, a later spec.
- Shared behaviours: tests declared in a function the suite calls (`itBehavesLikeACart()`), test functions wrapped by the team in another file, tests registered in loops over data the analyzer can't see beyond §6.3's dynamic titles.
- Vitest in-source tests (`if (import.meta.vitest)` in production files) and type tests (`*.test-d.ts`).
- Cross-file helpers, constants, fixtures and setup files (`setupFiles`, `setupFilesAfterEach`, global mocks there), as Spec 013 keeps helpers same-file; `tsconfig.json` `paths`, `moduleNameMapper` and other resolution settings.
- Flow-annotated `.js` (parse errors), CoffeeScript, `.vue` and `.svelte` single-file components.
- A Mocha re-run builder, workspace-scoped scripts and task runners for re-runs (templates, Spec 081 §7; O5).
- `should.js`, `expect.js`, `unexpected`, testdouble.js; Jest's `jest.retryTimes` and Mocha's `this.retries` (retries are evidence).

## 17. Tests and performance

**`Xping.Analyzers.TreeSitter.Tests`**
- Parsing: `TheJsCorpusParsesWithoutErrors` (per grammar) / `JsFuzzInputsParseOrFailCleanly` / `TsxAndTsUseTheirOwnGrammars` / `AFailedTsxProbeLeavesTsAnalyzed` / `FlowIsAParseError`
- JS: `EveryDiscoveryCaseGivesItsFacts`, and per family `EveryAssertionCaseGivesItsFacts`, `…Timeout…`, `…Skip…`, `…Mock…` (goldens); `TheJestWeakenedFixtureIsWhatTheAnalyzerWrites` / `TheVitestWeakenedFixtureIsWhatTheAnalyzerWrites`; `TestFunctionsResolveThroughGlobalsAndImports` / `AShadowedItIsNotATest` / `ModifierChainsInAnyOrder` / `DynamicTitlesKeepTheirSource` / `EachTitlesAreFormats` / `XNameIsAStaticTitle` / `SuiteVariablesTakeTheirHookAssignments` / `ChaiChainsOnVitestExpectAreChai` / `ANotEmptyLengthIsShapeWithoutAParameter` / `TryFailCatchNeedsACheckOnTheError` / `ACatchCheckForErrorIsSwallowed` / `JasmineFilesGiveNoTests` / `SpyOnAloneIsNotJasmine` / `VitestOnlyFormsDecideTheFramework` / `ViMockIsHoistedFromAnyDepth` / `AConditionalRethrowIsACheck` / `TddHooksAreHooks` / `AnUnawaitedResolvesIsSwallowed` / `ADoneCallbackTurnsOffTheFloatingCheck` / `EachRowValuesAreNotADoneCallback` / `AMochaTestWithoutABodyIsPending` / `FocusSkipsTheRestInJestButNotVitest` / `ASkipTakesItsReasonFromTheComment` / `ModuleMocksAreHoistedAndPartialWithRequireActual` / `SpecifiersCompareAfterNormalizing` / `AFunctionModuleCanBeTheClassUnderTest` / `LegacyOctalAndBigintAreNotConfused` / `ResolvedIsWrittenForSameFileConstants`
- Identity: `ScanAndFactsAgreeOnNames` / `DynamicAndEachTestsGiveNoEntry` / `TheScanDoesNotDependOnParallelism`
- Writer and readers: `TheWriterAddsACommentAboveTheStatement` / `ATestInsideAnExpressionIsNoPlace` / `TheMarkerReaderListsEveryRawValue` / `DeclaredTypesIncludeTheModuleType` / `ConfigObjectsAreFoundBehindDefineConfig` / `ASpreadMakesAConfigObjectOpen`

**`Xping.Session.Tests`**: `CanonicalReadsEverySeparatorAlike` / `EveryWriterShapeGivesTheFullTitle` / `ASlashInAJestClassnameIsATitle` / `AnExtensionAloneIsATitle` / `AnEqualPathWithASuffixTwinIsAmbiguous` / `SuffixRulesAreMochaOnly` / `ARelativeFileMapsByUniqueSuffix` / `AnAmbiguousSuffixMapsToNothing` / `EveryJsFixtureRecordGivesItsRunNameAndFile` (`samples/identity/javascript/cases.json`) / `TheLookupPicksTheEntryOfTheResultsFile` / `JsNamesAreNotOpened`.

**`Xping.Evidence.Tests`**: `JestVitestAndMochaReportsAreJs` / `ARenamedRootIsNotJs` / `JsRunsBeforeJvm` (a root-level Vitest report) / `TheDetectorsAreDisjoint` (JS fixtures added) / `AJsResultJoinsItsSourceFingerprint` / `ASharedTitleWithoutAFileIsXPD094` / `NameKeysDoNotDependOnTheIndex`.

**`Xping.Core.Tests`**: rerun goldens (§13), `JestAndVitestPlansDontDependOnTestOrder`, `ScriptsResolveToOneTestCommand`; XP010 `JestConfigSignalsFire` / `VitestThresholdsLoweredFire` / `MochaForbidOnlyRemovedFires` / `ARemovedJestTimeoutComparesWithTheDefault` / `AnOpenObjectDoesNotFireOnRemoval` / `PackageScriptsMaskingFires` / `MochaDashTIsATimeout`.

**`Xping.Cli.IntegrationTests`**: `ThePublishedOutputHoldsOnlyAllowedGrammars` (JS, TS, TSX added) / `JsTestFilesAreAnalyzedEndToEnd` (batch mode on a fixture repository: XP001–XP004 for the JS and TS twins).

**Performance.** As Spec 072 §17: the identity scan of 5 000 JS and TS test files (10 KiB mean) in at most **5 s** on 2 CPUs, cold process, the C# scan's 10 s still met in a mixed repository; `TestPathIndex.From` over 20 000 paths and 10 000 lookups in at most 100 ms.

## 18. Risks

- **Spec 072 §18's shared risks** (native code, the binding's maintenance, size) apply; three grammars add three natives per RID, TS's the largest.
- **Grammar lag**: new TS syntax a pinned grammar can't parse makes the file `parseError` (silent, never wrong). TS ships a minor every quarter; the corpus says which are covered.
- **Fingerprint joins of repeated titles depend on the report's file** (§7.5): a run with the file (or the index) keys such a test `fp:`, one without keeps `fqn:`; Spec 002 §8's alias folds the earlier `fqn:` runs in, but a backfilled run after the first joined run keeps its own name key.
- **Shared full titles across files** (§7.2): within a run, a collision (`indistinct`, no history for that run); across runs, two such tests that never run in the same run (separate per-package jobs, path filters) share one history. The scan sees duplicates; a later version could count them in XPD094. Fingerprints don't help here: a fingerprint joins only when the report names the file (§7.5).
- **Writer shapes are partly expected** (§7.3, §7.4): jest-junit's defaults and `file`, Vitest's `classname` root, mocha-junit-reporter's suite `file`, the three root names. Phase 2's captures confirm; a difference changes this spec and the fixtures. A renamed root (`JEST_SUITE_NAME`, Vitest's `suiteName`) is not read as JS (§7.4): whole names, or JVM names for a root-level Vitest report; no join, no re-run either way.
- **Separators in titles** (§7.1): a title holding ` > ` or ` › ` reads as two titles; a title with ` > ` in Vitest and one with a plain space can then share a full title.
- **Dynamic and `.each` titles** key by what was printed: values that change per run (dates, random ids) give a new key each run, and no fingerprint joins them. A dynamic test that prints the same full title as a fingerprinted static test in another run borrows its fingerprint key (in one run, Spec 002 §7 marks both indistinct).
- **`describe` renames** pair by body only (§7.6); near-copy tests may read as deleted.
- **Focus** (§10.3): a Mocha team with `--forbid-only` gets focus skips that CI would reject anyway (noise, not a miss); Mocha's cross-file focus isn't seen.
- **Module resolution by text** (§2): `jest.mock('@/cart')` and `import … from '../cart'` aren't linked; mocks set in setup files aren't seen. XP004 misses (recall), never fires wrongly on them.
- **Module types** (§11.5–§11.6) are a naming guess: `index.ts`, barrel files and a test named after a feature (`checkout-flow.test.ts`) guess nothing useful. Context only (Spec 018 §5.4), XP004's high-confidence signals don't need it.
- **Floating promises** (§9.6) need the whole chain in the test's text; a promise returned by a helper and not awaited isn't seen.
- **Script resolution** (§13.4) reads `package.json` as the package manager would; `pre`/`post` scripts and `npm_config_*` settings don't run on a re-run.
- **Framework by signs** (§6.1): a Vitest file with globals and no Vitest-only form reads as Jest, with Jest's rules for title-only calls, `done`, timeout `0` and focus.
- **Jasmine specs without `jasmine.`** read as Jest (§6.1): Jasmine-only matchers are unrecognized and `fit` focuses; the facts are still a fair reading of the shared API.
- **Windows re-runs** through `npx`, `npm`, `yarn` and `pnpm` don't run (not `CmdSafe`); JS CI on Windows is uncommon.

## 19. Open points

- **O1. When to build** (§3). Recommended: §3's demand trigger, as Spec 072 O1.
- **O2. Free or paid?** Recommended: **free (MIT)**, as Spec 072 O2.
- **O3. Run names without the file** (§7.2). Recommended: **the full title alone**, as jest-junit prints by default, stable across file moves and Jest → Vitest. The alternative, `<path> > <full title>` mapped through the scan as Spec 073 maps modules, keeps same-titled tests in different files apart, but needs file contents to map jest-junit's default reports (paths alone don't say which file holds a title), so backfill (no scan) and `record` would key such tests differently, and a team turning on `addFileAttribute` would change every key.
- **O4. `npm test` as a re-run command** (§13.4). Recommended: **resolve the script**, since most JS pipelines run tests through one. It adds `package.json` reading to Spec 080 and an `Environment` to Spec 081's invocations. Alternative: keep `UnknownRunner` and point teams to `capture.rerunCommand` (Spec 081 §7).
- **O5. Mocha re-runs and other runners** (§16). Recommended: **Jest and Vitest builders only**; Mocha through a template (`npx mocha {file} --grep '^{fqn:regex}$' --reporter mocha-junit-reporter --reporter-option mochaFile={results}/r.xml`, documented). Jasmine/Karma, `node:test` and Playwright by demand.
- **O6. Focus as a skip** (§10.3). Recommended: **yes for Jest and Mocha**: a committed `.only` silently runs one test of a file, the strongest weakening there is. Alternative: leave focus to a lint rule (`jest/no-focused-tests`) and report nothing.

## 20. Implementation phases

Built on `feat/spec-074-tree-sitter-js-ts` off `main`, one branch per phase (`phase/spec-074-tree-sitter-js-ts/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §17 | Depends on |
|---|---|---|---|---|
| 1. Grammars | `1-grammars` | §4: the three grammars in the shared layer (or Spec 072 §4–§5 whole, if 074 comes first), the gate's checks, the allow-list, the size budget. | Parsing. | — (Spec 003 built) |
| 2. Discovery and identity | `2-identity` | §5, §6, §7, §8, §10.4–§10.5, §11.6, §15: tests, titles, suites, names, `JsNames`, `TestPathIndex`, the importer's JS rule and detector order, the lookup's `sourceFile` and `Language`, scan, marker reader, writer, declared types, disabled tests, XPD094; captured reports. | Discovery, identity, writer and readers; Session and Evidence tests. | 1 (Specs 012, 020, 033, 042 built) |
| 3. Assertions | `3-assertions` | §9: tables, conditions, try–fail–catch, floating promises, helpers, site. | Assertion goldens. | 2 (Spec 013 built) |
| 4. Timeouts, skips, mocks | `4-facts` | §10.1–§10.3, §11.1–§11.5; `samples/facts/jest-weakened/` re-expected and `vitest-weakened/`. | Their goldens; end to end. | 3 (Specs 014–016 built) |
| 5. Around the analyzer | `5-integration` | §13, §14, §21's updates; `init`'s JS detection; reference docs. | Rerun and XP010 tests. | 2 (Spec 043 stage 4, Specs 080, 081, 086 built) |

## 21. Changes to other specs

Now (this PR): **Spec 072** §7.3 said Specs 073–074 add their detectors after JVM's and none may overlap; JS goes before it (§7.4 here), since its root-name test is the only way to keep a root-level Vitest report out of JVM's, so detection is ordered and the JVM rule may accept a JS report on its own. §7.3's order sentence and disjointness test, §17's test name and §18's vitest note updated. **Spec 073** §7.3's "neither .NET nor JVM" now names JS too.

When built, in the PR that changes the behaviour (AGENTS.md):

- **Spec 002** §4.5: JS's rule (§7.1–§7.3); §6.2: JS has no native marker (§8.1); §6.3: `IFingerprintLookup.Find(string runName, bool? hasCaseId, string? sourceFile)` and `FingerprintEntry` gains `string? SourceFile` and `string? Language` (null read as `csharp`), with `TestNames.Open` applied only to `csharp` entries (§7.5); §10: `samples/identity/javascript/`.
- **Spec 003** §3.4: `library` values `vitest`, `sinon`, `jest-mock-extended`, `@golevelup/ts-jest` (open set); §12: JS's count folding (§9.4); §9: `jest-weakened` re-expected and `vitest-weakened` added (Spec 073's optional mock `type` is needed here too).
- **Spec 011** §6.2: JS and TS test names confirmed; `__mocks__` as a JS test directory segment (manual mocks are test doubles, and as production files their module type would read as the class under test changing); `**/package.json` as `Build`; §14.1's `TestConfig` paths.
- **Spec 012** §9.3: `IdentityScanEntry`'s `FingerprintEntry` carries the scanned file's path and language (§7.5).
- **Spec 013** §5 and **Specs 014–016** §4: JS's tables in `Xping.Core/Facts/Tables` (Spec 072 §5.2); **Spec 013** §14.2: the `jest-weakened` correction done (§12).
- **Spec 017** §4.2 step 4 and **Spec 030** §2: JS defines no member name (§7.6); no text change needed beyond naming it.
- **Spec 018** §5.2, **033** §4.2, **042** §12: the JS reader and writer (§5.1, §8.2, §11.6); **Spec 018** §5.3 step 3: `javascript` and `typescript` count as one language.
- **Spec 020** §5.1: JS testcases (§7.3–§7.4) and the root `testsuites` name read; §5.4: a JS testcase's relative `file` mapped through `ImportContext.TestFiles` (new) instead of dropped; §10: Vitest and mocha-junit-reporter rows; §13, §16, §17: their captures, JS sessions re-expected.
- **Spec 052**: backfill sets `ImportContext.TestFiles` per run from the same `git ls-tree` list Spec 073 uses, when it builds one; keys don't depend on it.
- **Spec 085** §5.2: the JS analyzer writes `resolved` (§9.7); §6.1 needs no change: `toMatchSnapshot` has no expected value and leaves `.snap` entries to XP009, `toMatchInlineSnapshot` carries its value in facts (§9.4).
- **Spec 081** §3: `RerunInvocation` gains `IReadOnlyDictionary<string, string> Environment` (empty for every other builder); §4: script resolution (§13.4) before runner detection, `Jest` and `Vitest` built; §9: the builders (§13). **Spec 080**: finds the nearest `package.json` for §13.4 as it finds `global.json`, and sets `Environment` on the re-run's process only.
- **Spec 086** §4.1, §5.3, §5.5, §6, §9.2, §10: §14's kinds, the config reader interface, signals, `package.json` scripts, the `node`/`mocha` rows and command-line timeouts.
- **Spec 043** §5.3: a root `package.json` with `jest` or `vitest` in `devDependencies` is recognized: test command `npx jest --ci --reporters=default --reporters=jest-junit` (results `junit.xml`; the template's toolchain comment says to add `jest-junit`), or `npx vitest run --reporter=default --reporter=junit --outputFile.junit=test-results/vitest.xml` (results `test-results/*.xml`).
- Noticed, not this spec's to change: Spec 073 §13 keeps `--cov` on pytest re-runs, which overwrites the first run's coverage file the way §13.2 avoids for Jest; adding `--no-cov` there is a one-line fix for that spec's phase 5.

## 22. Acceptance criteria

- Every test of §17 passes. Batch mode gives XP001–XP004 on the JS and TS twins end to end.
- The published output holds only allowed grammars, JS, TS and TSX added, within §4's size budget.
- Run names are the full title as jest-junit prints it (§7), and Jest, Vitest and Mocha results join their source fingerprints.
- §17's performance targets hold: the identity scan of 5 000 JS and TS test files in at most 5 s on 2 CPUs, cold process, with the C# scan's 10 s still met; `TestPathIndex` within its limit.
- §21's changes to other specs are made.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
