---
spec: "073"
status: on-hold
depends_on: ["001", "002", "003", "005", "011", "012", "013", "014", "015", "016", "017", "018", "020", "033", "042", "043", "072", "080", "081", "085", "086"]
---

# Spec 073: Tree-sitter: Python

> **On hold (2026-12-03): optional.** It is optional (work-breakdown section 7) and waits on demand or a decision, not on build work (PR #138). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §6 "other languages via tree-sitter: … Python decorators", §8, §10 "more languages" as a paid candidate). This file says exactly what to build. Optional: built only once O1 and O2 (§19) are decided.
> Contract: the Python facts of Spec 003 for pytest and unittest, with `unittest.mock`, pytest-mock, `monkeypatch`, numpy and pandas testing, syrupy and inline-snapshot (§6–§11); Python's run-name rule (Spec 002 §4.5) and its use in Spec 020's importer (§7); the pytest re-run builder of Spec 081 §9 (§13); XP010's pytest and coverage config rows (§14). Reuses Spec 072's shared tree-sitter layer (§4–§5 there) unchanged, adding the Python grammar. Code: `Xping.Analyzers.TreeSitter/Python`, `PythonNames` and `PythonModuleIndex` in `Xping.Session/Identity`, the importer change in `Xping.Evidence/JUnit`, the builder in `Xping.Core/Rerun`, XP010 readers in `Xping.Core/Rules`.
> One new diagnostic: XPD093 `PytestModuleUnresolved` (info, §15). One new package, `Tomlyn` (§14.2). No new exit code, rule or config key, and no `factsVersion` bump: §21 lists two additive changes to Spec 003 (a `relativeTolerance` role, an optional mock `type`).

## 1. Summary

Python is the second tree-sitter language and the largest test population likely to try Xping after .NET and the JVM. This spec adds it on Spec 072's shared layer: one more grammar, Python's tables, and the parts where Python differs from Java.

- **The same model, the same rules** (§6–§11). Python tests get the facts C# and Java tests get. The bare `assert` statement is the main assertion library: pytest rewrites it, and Xping reads it by its condition (Spec 013 §9). Fixtures are followed one level in the same file, as Xping follows helpers.
- **Names as pytest prints them from the repository root** (§7). `services.api.tests.test_cart.TestCart.test_total`, with `[1-2]` ids as cases. pytest prints names relative to its own root directory, which can differ per job; the importer maps them to the repository root through the test modules the scan found, so the same test gets the same key from any working directory.
- **Fingerprints: decorators read, comments written** (§8). A decorator or `pytest.mark.xping_fingerprint` is read when a team uses one; `xping fingerprint add` writes `# xping:fp …`, as Spec 072 does for Java.
- **Matching by name and import, never by type** (AGENTS.md). No interpreter, no virtualenv, no `pip` is run or read.

Rule of thumb, as Spec 003: **a fact the analyzer isn't sure of is absent, never guessed.**

## 2. Conventions

As Spec 072 §2. Also:

| Term | Meaning |
|---|---|
| Python layer | Code in `Xping.Analyzers.TreeSitter/Python`: this spec only. |
| Test module | A Python file of role `Test` (Spec 011 §6.2) whose name is `test_*.py`, `*_test.py` or `tests.py` (§6.1). |
| Module name | A repository-relative path with `/` → `.` and the final `.py` dropped: `services/api/tests/test_cart.py` → `services.api.tests.test_cart`. Directory names are kept as written (`my-service.tests.test_x`, `v1.2.test_x`). |
| Bindings | A file's module-level `import m`, `import m as a`, `import a.b`, `from m import N`, `from m import N as a`, `from m import *`, and the same statements in the test's own body before the use. |
| Resolves to | A name `N` (or the first part of `N.x.y`) resolves to `m.N` through the **last** binding of `N` in source order, as Python executes them. A module-level `def`, `class` or assignment of `N` makes it the file's own (not a library's). With no binding, `N` resolves through a `from m import *` when exactly one such import names a module the tables list; two or more are ambiguous, not resolved. Syntax only; nothing is imported. |
| Constant | Spec 013 §7.3 with Python's forms (§9.6). |
| *(expected)* | As Spec 072 §2. |

## 3. Whether to build it

Optional (M6). Build when **either** holds (O1):

1. At least three of the first ten active teams run pytest in the repository they use Xping on, or a design partner needs Python.
2. Spec 064's scan or early sales show Python teams asking, and Specs 012–016 are built and stable (Spec 065 passed the precision gate for the rules that default to `warn`).

If 073 is built before 072, its phase 1 builds Spec 072 §4–§5 (the shared layer) with `Grammar.Python` as its only grammar; Spec 072's phase 1 then only adds Java.

## 4. Grammar and parsing

Spec 072 §4 applies unchanged: `TreeSitter.DotNet` behind the same gate (or the vendored fallback), the managed `SyntaxNode` copy, UTF-16 positions, `Syntax`/`TooDeep`/`Native` errors, the probe, XPD092 and `notAnalyzed`/`analyzerFailed` when the native load fails. This spec adds:

- `Grammar.Python`; `tree-sitter-python` in `XpingTreeSitterNatives`' allow-list (Spec 072 §4.2). `IStaticAnalyzer.Languages` gains `python` whether or not the probe succeeds (Spec 072 §4.6).
- **The gate's grammar check for Python** (Spec 072 §4.1's table, same bar): the grammar version is named, and §12's Python 3.8–3.14 corpus parses with no `ERROR` node: walrus, positional-only parameters, `match`, `except*`, PEP 695 type parameters and `type` aliases, PEP 701 f-strings (nested same quotes, multi-line expressions, comments inside), PEP 758 `except A, B:` without parentheses, PEP 750 template strings (`t"…"`). A construct the grammar fails that teams use (PEP 701 f-strings above all) is a fallback trigger; a rare one is a risk (§18). The release smoke step (Spec 072 §4.2) adds a two-commit Python repository from phase 2.
- **Indentation** is the grammar's external scanner (C, in the native library). Tabs and spaces mixed inconsistently are a Python `TabError`, not tree-sitter's concern: such a file may parse; Xping reads what the tree says. Positions are UTF-16 as Spec 072 §4.3.
- **Text** is Spec 011 §7.4's decoded text. A PEP 263 encoding line (`# -*- coding: latin-1 -*-`) is not honoured: a file that isn't UTF-8 follows Spec 011's decoding like any other. Python 2 files may parse (the grammar keeps `print` and `exec` statements) and are read as Python 3: `except E, e:` reads as PEP 758's two types (§16).

## 5. Language plug-in

### 5.1 Classes

| Interface | Python class |
|---|---|
| `IStaticAnalyzer` (via the Spec 072 §5.1 router) | `PythonTestAnalyzer` |
| `IIdentityScanner` | `PythonIdentityScanner` |
| `IDeclaredTypeReader` | `PythonDeclaredTypeReader` (§11.5) |
| `IFingerprintMarkerReader` | `PythonFingerprintMarkerReader` |
| `IFingerprintWriter` | `PythonFingerprintWriter` (§8.4) |

### 5.2 Argument classes

Spec 072 §5.2's tables, model and validator (in `Xping.Core/Facts/Tables`); Python's classes:

| Class | Argument |
|---|---|
| `int` | An integer literal (decimal, `0x`, `0o`, `0b`, `_`), optional `-` |
| `real` | A float literal (`1.0`, `.5`, `5.`, `1e3`), optional `-` |
| `string` | A `str` literal: any quotes, raw, `u`, an f-string with no replacement field; adjacent literals joined. Not bytes, not a t-string |
| `true`, `false`, `null` | `True`, `False`, `None` |
| `lambda` | A `lambda` |
| `type` | A name or dotted name whose last part is CapWords (an uppercase first letter and a lowercase letter later), or a builtin type or exception name (`int`, `str`, `float`, `bool`, `bytes`, `list`, `dict`, `tuple`, `set`, `object`, `ValueError`, …: the `builtins` list of the pinned Python, in the table file) |
| `types` | A parenthesized tuple of `type` |
| `approx` | A call that resolves to `pytest.approx` |
| `timedelta` | A call that resolves to `datetime.timedelta` |
| `other` | Anything else |

**Keyword arguments.** Python has them: a row names its keyword parameters (`msg`, `places`, `delta`, `rel`, `abs`, `match`, `timeout`, …) and matches them by name, positional arguments by position, as Spec 013 §5.3 matches C# named arguments. `*args` or `**kwargs` in a call make it unrecognized (the arguments can't be placed).

### 5.3 Comments

Spec 072 §5.3's `CommentBlocks` with `#` line comments. Decorators may sit between a block and its `def` or `class`. A string-literal statement is never a comment for markers or suppressions; §10.5 reads module-level ones for commented-out tests.

## 6. Python: test declarations

### 6.1 What is a test

A **test declaration** is a `def` or `async def` whose name starts with `test` (pytest's `python_functions` default, and unittest's `testMethodPrefix`):

| Where | `framework` | Holds when |
|---|---|---|
| Module level of a test module | `pytest` | always |
| A method of a **unittest class**: a class whose bases resolve (§6.3), directly or through other classes, to `unittest.TestCase`, `unittest.IsolatedAsyncioTestCase`, or `django.test`'s `SimpleTestCase`, `TestCase`, `TransactionTestCase`, `LiveServerTestCase` | `unittest` | the class is in a test module (pytest and Django collect them by base, not name, but only from their test files); in any other `Test`-role file it is a possible base (last row) |
| A method of a **pytest class**: a class whose name starts with `Test`, at module level of a test module or nested in another pytest class, that isn't a unittest class | `pytest` | always |
| A method of a class in a test module that isn't a pytest class and has a base the analyzer can't resolve (§6.3: a library's `APITestCase`, `flask_testing.TestCase`, a project base outside the scan): it may be a `TestCase` subclass, which pytest collects whatever its name | `unittest` | the class gets its own run names, as a unittest class |
| A method of any other class in a `Test`-role file that defines no `__init__` | `pytest` | a possible mixin: it runs on the test classes that extend it (§6.3) |

`@staticmethod` and `@classmethod` methods count (pytest unwraps both). A function decorated with `pytest.fixture` (bare, called, or through `from pytest import fixture`) is never a test, whatever its name (`test_client`): pytest skips fixtures. Any other decorator leaves a declaration a test: pytest collects the wrapper.

**Test modules.** `test_*.py` and `*_test.py` are pytest's `python_files` defaults; `tests.py` is Django's convention and the usual pytest-django setting. A team's own `python_files` is not read (§16, O5): module-level tests in other files are not seen. Spec 011 §6.2 gains `tests.py` and `conftest.py` as Python test file names (§21), so `app/tests.py` and a root `conftest.py` (fixtures: helpers) are `Test` files.

**Not run, so not live** (pytest skips these, often with only a warning):

- a pytest class that defines `__init__` or `__new__`, or whose same-file base does (`PytestCollectionWarning`);
- a class or module whose body assigns `__test__ = False` (pytest and nose read it), and its tests;
- a declaration shadowed by a later one with the same name in the same scope (Python keeps the last binding; flake8's F811): only the last is a test;
- a declaration inside `if False:` or `if 0:` (literal) at module or class level (§10.4).

### 6.2 Parameterized

`parameterized: true` when any holds:

- `@pytest.mark.parametrize(…)` on the test, its class or an enclosing class, or in a `pytestmark` that applies (§10.3);
- the test takes a parameter that names a same-file fixture (§6.5) declared with `params=`;
- a module-level `pytest_generate_tests(metafunc)` in the file calls `metafunc.parametrize` with a string literal of names, and the test takes one of them.

A fixture with `params=` in a `conftest.py` is another file: the test reads as not parameterized. The importer doesn't need the flag for Python (§7.3).

### 6.3 Classes and inheritance

As Spec 012 §7 and Spec 072 §6.3, with Python's rules:

- **Test classes**: pytest classes and unittest classes (§6.1). A test declared in class `D` runs on each test class `C` that is `D` or extends it, directly or through others, in a test module. A class that declares a method with the test's name drops the inherited test. Python has no abstract test class: a unittest base class with tests runs on its own too, so it gets its own run names (a known unittest habit).
- **Resolving a base name**, syntax only, first step with candidates decides, two candidates are ambiguous (not followed): (1) a class declared at module level in the same file; (2) a binding (§2) of the name: `from m import B` or `import m` with `m.B`, where `m` matches a module of the **base index**: `PythonModuleIndex` built over every Python file the scan reads (all `Test`-role files, helpers included), matched as §7.2 step 2 matches (`from tests.shared import B` finds `services/api/tests/shared.py` when that is the only scanned module equal to or ending in `tests.shared`), and a relative import (`from .shared import B`, `from ..base import B`) is resolved from the file's own directory. Not found: not followed (the base is in a library, or not a test file).
- **Imported test classes run twice.** pytest collects a `Test*` class or `test*` function bound in a test module by `from m import N` as that module's own (the import makes it a module attribute) *(expected)*. The scan gives such names entries under the importing module too (§7.1).
- Files with syntax errors contribute their class names as blockers (Spec 012 §7.3).
- `concreteClasses`: test classes in the same file (step 1 only).

### 6.4 Names in a class body

A nested pytest class's run name chains every enclosing class (`TestOuter.TestInner`), as pytest's node id does.

### 6.5 Fixtures

A **same-file fixture** is a module-level function, or a method of the test's class or its same-file bases, decorated with `pytest.fixture` (bare, called, or through `from pytest import fixture`), named by its `name=` argument when it is a string literal, else by the function's name. A test parameter that names one gets what it returns: its single `return` expression, or its single `yield` expression (generator fixtures). That value feeds mocks, constructions and value origin (§11) the way a member initializer does in C# (Spec 016 §5.3, "held in a member or parameter"). Fixtures from other files (`conftest.py`, plugins) are not followed: their parameters are unknown.

Fixtures are setup: their own assertions, skips and timeouts are not the test's (Spec 013 §3), except an `autouse=True` same-file fixture's `pytest.skip`, which skips every test it applies to (§10.3).

## 7. Names (Spec 002 §4.5)

### 7.1 From source (`PythonNames.Build`)

The run name is the module name (§2) of the file, `.`, the classes from the outermost (§6.4), `.`, the function: `services.api.tests.test_cart.TestCart.test_total`; a module-level test has no class part (`services.api.tests.test_cart.test_total`). It is pytest's JUnit name (§7.2) when pytest's root directory is the repository root. A test's `name` is its declaring class's run name; each test class it runs on gives the run name with that class (§6.3). An imported test class or function (§6.3) also gives entries under the importing module's name.

### 7.2 From results (`PythonNames.FromResult`)

`Xping.Session/Identity/PythonNames` (pure, netstandard2.0). pytest's `junitxml` writes a node id `tests/test_cart.py::TestCart::test_total[1-2]` as `classname` `tests.test_cart.TestCart` and `name` `test_total[1-2]`: the path's `/` become `.`, `.py` is dropped, `::` become `.`, and the parameter id stays in `name` *(expected: pytest's `mangle_test_address`)*. The path is relative to pytest's **root directory** (its `rootdir`: the directory of the configuration file it found, else the common ancestor of its arguments), not to the repository.

Input: `classname` and `name`, trimmed, and an optional `PythonModuleIndex`. Output: Spec 002's `ResultName(RunName, MethodRecovered)`, a case ID or none, and the source file or none.

1. **Method and case.** `name` is a Python identifier (Unicode letters, digits and `_`, not starting with a digit), optionally followed by `[`, any text, and a final `]`. The method is the identifier; the case ID is the text between the first `[` and the last `]` (`1-2`, `a-b`, `obj0`; nested brackets kept), `caseIdSource: displayName`. Anything else (`pkg.mod.func` from a doctest, an empty `[]`, a plugin's free text) is not recovered: the whole name, whitespace collapsed, no case.
2. **Module.** With an index, the class text is mapped to the repository root. For a testcase, its **candidates** are the pairs `(R, M)` where `P` is the longest prefix of `classname` ending at a `.` (or all of it) for which some indexed module name `M` equals `P` or ends with `.` + `P` **and** the rest of `classname` after `P` is only class names (each part starts with `Test` or an uppercase letter; a lowercase part left over means a module the index lacks, so that prefix is not a candidate), and `R` is the part of `M` before `P` (empty, or a prefix ending in `.`: the directory pytest ran from, as a module name). One pytest run has one root directory, so the **file's root** is decided once per imported file: the `R` that every testcase with candidates has among them (unknown testcases don't vote), when exactly one such `R` exists. Then each testcase whose `R + P` is an indexed module is mapped to it. Without a file root, a testcase with exactly one candidate is mapped to it. Mapped: the run class is `M` followed by the rest of `classname`, and the source file is `M`'s path. Several candidates and no file root: **ambiguous**; none: **unknown**. A testcase with no candidate is tried once more with leading parts of `classname` dropped, one at a time, while no candidate is found: a `--junitprefix` that isn't a path (`py311.tests.test_cart.TestCart`) then maps like the unprefixed name, and the dropped parts are part of no key. Ordinal compare; dots inside directory names (`v1.2`) need nothing special because whole strings are compared.
3. The run name is the run class, `.`, the method; `classname + "." + name` when not recovered (the class still mapped by step 2).
4. **An ambiguous testcase is `indistinct`** (Spec 002 §7 step 4: rules see its outcome, history keeps nothing) and skips the fingerprint lookup. Its printed name may be another scanned test's real name (`tests.test_cart` of a root project, printed by a run in `services/api`), so keeping it as a key would mix the two histories. An unknown testcase keeps its printed name: no scanned test module has it, so it can't be another test's.

`PythonModuleIndex.From(paths)` takes repository-relative paths; for results it is built from the test modules (§2) that `TestFiles.List` returns (Spec 012 §9.3); the CLI builds it next to the fingerprint lookup and sets the new `ImportContext.PythonModules`. It needs only paths, never file text, so every import that has a repository builds it, including those without an identity scan: Spec 052's backfill builds one per backfilled run from that run's commit (`git ls-tree <sha>`, classified as Spec 011 §6; no checkout needed), so ambiguity is decided against the tree the run had. Only an import with no repository at all leaves it null; names then stay as printed and nothing is mapped or marked indistinct (§18).

| pytest ran with root | `classname` | Run class |
|---|---|---|
| repository root | `services.api.tests.test_cart.TestCart` | as printed |
| `services/api` (its `pyproject.toml`) | `tests.test_cart.TestCart` | `services.api.tests.test_cart.TestCart` |
| `services/api`, and `services/web/tests/test_cart.py` also exists, other modules of the run unique | `tests.test_cart.TestCart` | `services.api.tests.test_cart.TestCart` (the file root) |
| root, with a root `tests/test_cart.py` and `services/api/tests/test_cart.py` (the run also prints `services.api.…` names) | `tests.test_cart.TestCart` | as printed (the file root is empty) |
| `services/api`, every module of the run also exists in `services/web` | `tests.test_cart.TestCart` | as printed, `indistinct`, XPD093 |
| `--junitprefix=services.api` from `services/api` | `services.api.tests.test_cart.TestCart` | as printed |
| any, module not a scanned test module (custom `python_files`) | `checks.verify_cart.TestCart` | as printed, XPD093 |

**Why the repository root and not pytest's own root.** pytest's root depends on where the job runs and on which configuration files exist above it; Xping's analyzer is pure (Spec 003 §4) and can't know either, and in a repository with several Python projects their `tests/test_api.py` would all print `tests.test_api`, mixing their histories under one key. The repository-relative name is the one name every job can agree on, and step 2 recovers it whenever the module is unambiguous (O4).

### 7.3 Which testcases are pytest (Spec 020 §5.1)

A `testcase` that is neither .NET, JS nor JVM (Spec 074 §7.4, Spec 072 §7.3: detection is ordered .NET, JS, JVM, pytest) is read with §7.2 when all hold:

1. its leaf suite's `name` is `pytest` (the default `junit_suite_name`, written by every pytest 6–8 `junit_family`) *(expected)*;
2. its `classname` is not blank and has no `/` or `\` (spaces are allowed: pytest keeps them from directory names).

Otherwise it stays Spec 020 §5.1 step 4's whole name. pytest's collection-error `testcase` (blank `classname`, the module in `name`) fails rule 2 and stays whole, as today. A team that sets `junit_suite_name` gets whole names (§18). JVM suites are named after a class, so they never match rule 1; `TheDetectorsAreDisjoint` (Spec 072 §17) gains pytest fixtures.

In `ResultIdentities.Builder` a pytest testcase gets `parseCase` from §7.2 and (unless step 4 made it indistinct) the fingerprint lookup with **`hasCaseId: null`**: pytest's method part is always the function's real name, so Spec 002 §4.3 step 5's guard (written for .NET display names that can read as a method) isn't needed, and it would refuse the join for every test that takes a parametrized fixture from a `conftest.py` (§6.2). `IFingerprintLookup.Find`'s `hasCaseId` becomes `bool?` for this (§21). The source file from §7.2 step 2 sets `identity.source.file` when Spec 020 §5.4 gave none. Python keys start fresh once when this lands (Spec 020 §17).

unittest tests reach Xping through pytest's report (pytest runs them and names them alike). Other unittest writers (`unittest-xml-reporting`, Django's runner with a JUnit plugin, nose2) are not detected and stay whole names (§16, O5).

### 7.4 Member name (Spec 017 §4.2 step 4)

The function: the part of `name` after its last `.`. Facts names always end in an identifier (§7.1). A result's run name splits at §7.2's own boundary, never at the last `.`. Spec 030's short name follows it.

## 8. Fingerprints (Spec 002 §6)

### 8.1 Native marker: decorators

The pre-spec names Python decorators; Spec 072 settled that native markers are read when a team uses one and never written (O5 there). Python follows it. A native marker is a decorator that is either:

- `pytest.mark.xping_fingerprint("…")` (resolving `pytest`, §2): a mark needs no import beyond `pytest` and is visible to pytest plugins at run time; or
- a call whose callee's last name is `xping_fingerprint`, `XpingFingerprint` or `TestFingerprint` (a team's own decorator; not `test_fingerprint`, which in a test module would itself be collected as a test), matched by name like `FingerprintAttributes.IsMatch` (Spec 002 §6.2).

Its value is the single positional argument or `value=`, a plain string literal (§9.6's decoding; implicit concatenation allowed, an f-string with a field is not). Anything else gives no value and XPD026. A decorator on a class is not a marker.

### 8.2 Comment marker

`# xping:fp <value>` in the attached block (§5.3) above the `def`, decorators allowed between.

### 8.3 Resolution and diagnostics

`FingerprintMarkers.Resolve`, XPD007 and XPD026 exactly as Spec 012 §6.3–§6.4 and Spec 072 §8.3.

### 8.4 Writer (Spec 042)

`PythonFingerprintWriter` writes the comment marker only, on its own line directly above the test's first decorator (or its `def`), with that line's indentation and the file's line ends. `FindAttributeClasses` returns none. **Why not a decorator**: it would need an importable definition (a PyPI package, a new release channel and signing key, or code Xping writes into the team's tree), and a `pytest.mark` needs registering under `--strict-markers` (an edit to the team's pytest configuration). A comment works in every file and every runner (O3).

## 9. Python: assertions (Spec 013)

### 9.1 Where

The test's body, functions and lambdas defined in it, and same-file helpers one level (§9.7). Not fixtures (§6.5), `setUp`, `setUpClass`, `setup_method`, `setup_function`, `setup_module`, `setup_class`, `setUpModule`, `asyncSetUp`, their teardowns (`asyncTearDown` too), or `conftest.py` (Spec 013 §3's reason).

### 9.2 Order

Spec 072 §9.2's steps with Python's call shapes: (1) a call to a local holding a lambda or a nested function: nothing (its body is read where defined); (2) a same-file helper (§9.7); (3) a row of a library in play; (4) a library entry point with no or several rows: unrecognized; (5) a helper name: `helperCalls`; (6) nothing. Plus the `assert` statement (§9.3) and the try–fail–except idiom (§9.5).

### 9.3 The `assert` statement

Every `assert c[, msg]` is an assertion, matcher `python:assert`, read by Spec 013 §9's condition table with Python's forms; the message is ignored. pytest rewrites it to show values; under unittest it still raises `AssertionError`. Python's rows of §9's table:

| Form | Level | Root | Parameters, expected |
|---|---|---|---|
| `a == b`, `a is b` | exact | the non-constant side (left if both) | expected the other side |
| `a is None`, `a == None` | exact | `a` | expected `None` |
| `a is True`, `a is False`, `a == True`, `a == False` | exact | `a` | expected the literal |
| `a != b`, `a is not b`, `a is not None` | shape | `a` | none |
| `a < n`, `a <= n`, `a > n`, `a >= n`; chains `lo < a < hi` (each link read; links on one root merge) | bounded | `a` | `lowerBound`/`upperBound` |
| `b in a` (`"error" in message`, `item in cart.items`) | bounded | `a` | expected `b` |
| `b not in a` | shape | `a` | none |
| `isinstance(a, T)` | shape | `a` | expected `T` |
| `not isinstance(a, T)` | shape | `a` | none |
| `a.startswith(b)`, `a.endswith(b)`, `re.match(p, a)`, `re.search(p, a)`, `re.fullmatch(p, a)` | bounded | `a` | expected `b`/`p` |
| `a == pytest.approx(b, …)` (either side) | bounded | `a` | §9.4's `pytest:approx` row |
| `a == snapshot` (syrupy's fixture parameter), `a == snapshot(v)` / `snapshot()` (inline-snapshot, resolving `inline_snapshot.snapshot`) | exact | `a` | syrupy: none (the value is in a file, XP009 reads it, §9.4); inline-snapshot: expected `v` |
| `all(…)`, `any(…)` | shape | none | none |
| `x and y`, `x or y`, `not x` pushing through comparisons, `in` and `is` | as Spec 013 §9 | | |
| `a` (any other expression: **truthiness**) | shape | `a` | none |
| `not a` (**falsiness**) | exact | `a` | expected `False` |
| a non-empty tuple, `assert (c, "msg")` | **trivial** (always true: the classic Python mistake) | none | none |
| `assert False`, `assert 0`, `assert None`, `assert ""` | as `fail` (exact, no subject) | | |

**Truthiness differs from Spec 013 §9's "any other expression".** In C#, `Assert.True(c)` takes a `bool`; Python's `assert c` passes for any non-empty, non-zero, non-`None` value, so it pins little: shape. `assert not c` pins one falsy value per type (`None`, `0`, `""`, `[]`, `False`): exact, as Java's `assertTrue(xs.isEmpty())`. So `assert result == 42` → `assert result` is a level drop.

**Count folding** (Spec 003 §12 for Python): `len(a)` folds into `a` with aspect `count`, so `assert len(xs) == 3` is exact count 3, `assert len(xs) > 0` and `assert len(xs)` are the not-empty check (shape, Spec 013 §7.2 rule 3), `assert not xs` with `xs` a name is exact with no aspect. `a.count(x)` is not folded (it counts one value). `m.call_count` and `m.called` fold into the mock (§9.4, `mock`).

### 9.4 Libraries and tables

A library is in play when a binding resolves one of its names (§2), it is called fully qualified, or (unittest) the call is `self.<row>` in a unittest class, or in a class with a base the analyzer couldn't resolve (it may be a `TestCase` subclass from another file). Mock assertions and pytest's helpers have no gate beyond their names: no other library spells `assert_called_once_with` or `pytest.raises`.

| Library (`matcher` prefix) | Entry points | Rows (level) |
|---|---|---|
| Python (`python`) | the `assert` statement | §9.3 |
| pytest (`pytest`) | `pytest` | `raises(T)` and `raises(T, match=…)` as a `with` block or `raises(T, f, *args)` (throws; exact for a named type or a `types` tuple of named types, shape when any is `Exception` or `BaseException`); `warns(W)`, `deprecated_call()` (throws aspect, exact for a named warning, shape for `Warning` and `deprecated_call`); `fail(…)` (exact, no subject); `approx(x)` (bounded; `abs=` a `tolerance`, `rel=` a `relativeTolerance` (§21), both when both are constants; neither: no parameter; matcher `pytest:approx`, qualified `(abs)`, `(rel)`, `(abs,rel)` by the keywords given). |
| unittest (`unittest`) | `self.` in a test class | `assertEqual`, `assertListEqual`, `assertTupleEqual`, `assertSetEqual`, `assertDictEqual`, `assertSequenceEqual`, `assertMultiLineEqual`, `assertCountEqual` (exact, the first argument the subject unless only it is constant, Spec 013 §7.3's swap), `assertIs`, `assertIsNone` (exact), `assertTrue`/`assertFalse` (condition: §9.3's forms on the argument), `assertNotEqual`, `assertIsNot`, `assertIsNotNone`, `assertNotIn`, `assertNotIsInstance`, `assertNotRegex`, `assertNotAlmostEqual` (shape), `assertIsInstance` (shape, expected the type), `assertIn` (bounded, root the container), `assertRegex` (bounded), `assertGreater`, `assertGreaterEqual`, `assertLess`, `assertLessEqual` (bounded, bounds), `assertAlmostEqual` (bounded; `places=` a `precision`, `delta=` a `tolerance`; neither given: no parameter, the default 7 places isn't written), `assertRaises(T)`, `assertRaisesRegex(T, …)` as a `with` block or with a callable (throws, as `pytest.raises`), `assertWarns`, `assertWarnsRegex` (as `pytest.warns`), `assertLogs` (bounded), `assertNoLogs` (shape), `fail` (exact, no subject), `subTest` (container). The deprecated aliases (`assertEquals`, `failUnlessEqual`, `assertNotEquals`, `assert_`, `assertRegexpMatches`, `assertDictContainsSubset` bounded) map to their row. `msg=` or a trailing argument is the message. |
| unittest.mock (`mock`), also pytest-mock's `mocker` | any receiver | Aspect `calls`, root the receiver chain (`m.send.assert_called_once_with(…)` → `m.send`; `m.assert_called()` → `m`): `assert_called_once()`, `assert_called_once_with(…)` (exact, `exactCount` 1), `assert_not_called()` (exact, `exactCount` 0), `assert_called()` (shape, `minCount` 1), `assert_called_with(…)`, `assert_any_call(…)`, `assert_has_calls(…)` (bounded: the arguments are checked, the count isn't), `assert_awaited*` the same as their `assert_called*` twins. In an `assert`: `m.call_count == n` (exact, `exactCount` n), `>= n`/`> n` (`minCount`; Spec 013 §7.2 rule 4 for 1), `<= n`/`< n` (bounded, `maxCount`), `m.called` (shape, `minCount` 1), `not m.called` (exact, `exactCount` 0). |
| numpy (`numpy`) | `numpy.testing` | `assert_equal`, `assert_array_equal`, `assert_string_equal` (exact), `assert_allclose` (bounded; `rtol=` a `relativeTolerance`, `atol=` a `tolerance`, each only when given), `assert_almost_equal`, `assert_array_almost_equal` (bounded, `decimal=` a `precision`), `assert_array_less` (bounded), `assert_raises` (throws). |
| pandas (`pandas`) | `pandas.testing`, `pandas.util.testing` | `assert_frame_equal`, `assert_series_equal`, `assert_index_equal`, `assert_extension_array_equal`: bounded with no parameter by default and with `check_exact=False` alone (since pandas 2.2 floats are compared with `rtol=1e-5` unless `check_exact=True`, so the two spellings are one check); `check_exact=True`: exact; `rtol=`, `atol=` given: bounded with a `relativeTolerance`/`tolerance`; any of `check_dtype=False`, `check_like=True`, `check_names=False`, `check_index_type=False`, `check_column_type=False`, `check_categorical=False`, `check_freq=False`: bounded, qualifier `(partial)`. |
| syrupy (`syrupy`) | the `snapshot` fixture parameter, unless the test reads as pytest-snapshot (next rows) | `a == snapshot`, `snapshot.assert_match(a)` (exact, no expected: the value is in `__snapshots__/*.ambr`) |
| inline-snapshot (`inlinesnapshot`) | `inline_snapshot.snapshot` | `a == snapshot(v)` (exact, expected `v`; `snapshot()` with no argument: no expected) |
| pytest-snapshot (`pytestsnapshot`) | the `snapshot` fixture parameter when the test's own text uses `snapshot.snapshot_dir`, `assert_match_dir`, or `assert_match` with two arguments (the file name) | exact, no expected. Neither fixture is imported and the analyzer reads only the file pair (Spec 003 §4), so the call shape is the only discriminator; both rows give `exact`, so a wrong pick changes the matcher ID, never the level |

**Every throws row** is exact for a named type and shape for `Exception` or `BaseException` (Spec 013 §7.2 rule 2). A `with` block's root is its single expression statement (or a single assignment's value: `result = sut.pay(-1)` → `sut.pay(-1)`, a leading `await` dropped, Spec 013 §8.3); a block of several statements has no root. The callable form's root is `f(args)` written out.

Libraries without rows (unrecognized when called): PyHamcrest, assertpy (`assert_that(x).is_equal_to(…)`), `sure`, `expects`, Django's own `assertContains`/`assertRedirects`/… (but see §9.7: `self.assert…` not in a table is a helper call), `hypothesis` (it generates inputs; its `@settings` are §10.1).

### 9.5 Try–fail–except

Spec 072 §9.5 with Python's syntax: `try: act(); fail(…)` where the last statement of the `try` block is `pytest.fail(…)`, `self.fail(…)` or `assert False`, with an `except T:` (or `except T as e:`) that doesn't `raise`: one throws assertion, root the statement before the `fail`, exact (shape when a caught type is `Exception` or `BaseException`), matcher `<library>:fail(tryExcept)`, span the `try` statement. When the `except` catches the `fail`'s own exception (§9.8), it is `swallowed`. An `else:` clause holding the `fail` is the same idiom.

### 9.6 Subjects, constants and expected values

As Spec 013 §8 and §10 and Spec 072 §9.6: roots normalized with `self.` and `cls.` dropped, outer parentheses dropped. **Constants** (Spec 013 §7.3): literals, `None`, `True`, `False`, unary and binary operators over constants, tuples and lists of constants, a local assigned exactly once in the test (no augmented assignment, no `for`/`with`/`except` target, no `global`/`nonlocal`, no walrus elsewhere) with a constant value, a module-level name assigned exactly once in the file (no `global` statement rebinding it) with a constant value, and a class attribute of the test's class or a same-file base assigned once in the class body with a constant. **Numbers**: `_` dropped, `0x`/`0o`/`0b` converted to decimal by the analyzer before `ExpectedValues.Number`; complex literals (`2j`) are not numbers (tokens). **Strings**: prefixes in any case; raw strings undecoded; otherwise Python's escapes (`\\`, `\'`, `\"`, `\a`, `\b`, `\f`, `\n`, `\r`, `\t`, `\v`, `\ooo`, `\xhh`, `\uXXXX`, `\UXXXXXXXX`, `\` + newline dropped, an unknown escape kept with its backslash); a `\N{…}` escape can't be decoded without the Unicode name table, so that literal falls back to tokens. Triple-quoted strings keep their newlines (LF, Spec 011 §7.4). Adjacent literals join. An f-string with no field decodes `{{`/`}}`; with a field it is tokens. Bytes and t-strings are tokens. Python has no char type (Spec 003 §6.4).

**`expected.resolved`** is written through the same-file constant lookup above (§10.2's names), as Spec 072 §9.6 does for Java (§21).

### 9.7 Helpers and helper calls

Same-file helpers as Spec 013 §12.1: `f(…)` to a module-level function, `self.f(…)`/`cls.f(…)` to a method of the test's class or its same-file bases, `C.f(…)` to a static or class method of a same-file class `C`; filtered by argument count with defaults, `*args` and keyword-only parameters considered. One candidate: followed once per call site with substitution (Spec 013 §12.2). A fixture is never a helper (§6.5).

Helper names (Spec 013 §12.3 for Python): a call to a function not declared in this file whose last name starts with `assert`, `verify`, `expect`, `check`, `ensure` or `should`, followed by `_`, an uppercase letter, a digit or the end (`assert_valid_order`, `assertValidResponse`, `check_totals`; not `checkout`). That includes a fixture parameter called as a function (`assert_valid(response)`) and `self.assertSomething(…)` that no table row takes (a helper on a base class in another file, or Django's assertions): unknown helpers, so XP001 treats a moved check as possibly moved, never as removed.

### 9.8 Site

`inLoop`: inside `for`, `async for`, `while`, a comprehension or generator expression. `swallowed` (Spec 013 §11.3): inside a `try` whose `except` clause catches the assertion's exception and doesn't `raise`, or a `with contextlib.suppress(…)` (resolving `contextlib`) naming it. **What catches what** differs from Java: `AssertionError` is an `Exception` in Python.

| Assertion raises | Swallowed by |
|---|---|
| `AssertionError` (`assert`, unittest, mock, numpy, pandas, snapshot plugins) | `AssertionError`, `Exception`, `BaseException`, a bare `except:`, or a tuple holding one of them |
| pytest's `Failed` (`pytest.fail`, `pytest.raises` and `pytest.warns` that saw nothing; an `OutcomeException`, a `BaseException`) | `BaseException`, a bare `except:` *(expected)* |

So `except Exception: pass` around an `assert` swallows it (a weakening, as XP001 reads it), and around `pytest.raises` doesn't.

## 10. Python: timeouts, skips, disabled tests (Specs 014, 015)

### 10.1 Timeouts

| `source` | Pattern | Value |
|---|---|---|
| `frameworkAttribute` | pytest-timeout `@pytest.mark.timeout(n)` or `timeout=n` on the test, its class, an enclosing class, or a `pytestmark` that applies (§10.3), nearest first | `n` seconds (int or float); `0`: `infinite` (pytest-timeout's "no timeout") |
| `frameworkAttribute` | hypothesis `@settings(deadline=d)` on the test, `settings(deadline=…)` resolving `hypothesis` | `d` ms when a number, a `timedelta`'s value, `None`: `infinite` |
| `elapsedAssertion` | an upper bound (§9.3) whose root is a local assigned once from `<clock>() - t0` or `t1 - t0`, where `t0`/`t1` are locals assigned from `<clock>()`, and `<clock>` resolves to `time.time`, `time.monotonic`, `time.perf_counter` (or their `_ns` forms, then in ns) | the bound in seconds |
| `wait` | `t.join(n)`, `e.wait(n)`, `c.wait(n)`, `q.get(timeout=n)`, `f.result(timeout=n)`, `f.exception(timeout=n)`, `lock.acquire(timeout=n)`, `p.wait(timeout=n)`, `p.communicate(timeout=n)`, `subprocess.run(…, timeout=n)` and its siblings, `concurrent.futures.wait(fs, timeout=n)`, `asyncio.wait_for(aw, n)` or `timeout=n`, `asyncio.wait(…, timeout=n)`, `with asyncio.timeout(n):` (3.11+) | `n` seconds; an explicit `None`: `infinite` |
| `polling` | `tenacity`'s `stop_after_delay(n)` in `@retry(stop=…)` on a same-file helper the test calls, or on the test | `n` seconds |

A receiver's type is never known (Spec 072 §10.1): `join`, `wait`, `get`, `result`, `acquire` count by name and argument shape alone: `join` and `wait` only with exactly one argument that is an `int` or `real` constant, a numeric name §10.2 folds, a `timedelta`, or `timeout=` (so `", ".join(names)` is never a wait, and a string-literal receiver never counts); `get`, `result` and `acquire` only with `timeout=`. Units fold through Spec 014 §5.1 (`timedelta(seconds=…, milliseconds=…, minutes=…)`; Python's `/` is true division, `//` floors) and are written by its §5.4.

### 10.2 Values and names

Spec 014 §5's fold with Python's names (§9.6's constants): a local, then a class attribute of the test's class and its same-file bases, then a module-level name; the 8-name and cycle limits. A parametrized argument is `unresolved`. A name the lookup can't fold is `unresolved`.

### 10.3 Skips

**Marks reach a test** from: its decorators; its class's decorators and those of enclosing classes; a `pytestmark` assigned in its class body or at module level (one mark or a list or tuple of marks); a module-level alias assigned once to a mark expression (`requires_db = pytest.mark.skipif(…)` then `@requires_db`), followed one level. Marks from `conftest.py` hooks are not seen (§16).

| `how` | Pattern | `conditional` | `reason` |
|---|---|---|---|
| `attribute` | `pytest.mark.skip` (bare or called), `unittest.skip(…)` | — | `reason=` or the first argument |
| `attribute` | `pytest.mark.skipif(c, reason=…)` (a string condition too), `unittest.skipIf(c, r)`, `unittest.skipUnless(c, r)` | yes | `reason=` / `r` |
| `attribute` | `pytest.mark.xfail(…)`, `unittest.expectedFailure`: the test runs but its failure no longer fails the run. A positional condition or `condition=`: conditional. `strict=True` is still a skip (the failure is still hidden). | when conditioned | `reason=` |
| `runtime` | `pytest.skip(…)`, `pytest.xfail(…)`, `pytest.importorskip(…)`, `self.skipTest(…)`, `raise unittest.SkipTest(…)`, `raise pytest.skip.Exception(…)`, in the test body or a same-file helper; in `setUp`/`setUpClass`/`asyncSetUp`/`setup_method`/`setup_class` of its class or same-file bases, or a same-file `setUpModule`/`setup_module`; in a same-file `autouse=True` fixture that applies | when under an `if`; `importorskip` always | the message when a string literal |
| `runtime` | module level: `pytest.skip(…, allow_module_level=True)`, `pytest.importorskip(…)` at module level: every test in the file | as above | as above |
| cases | `pytest.param(…, marks=pytest.mark.skip/skipif/xfail)` (or a list holding one) inside `parametrize` | as the mark | the mark's |

One skip per test as Spec 015 §8 (whole-test unconditional, then conditional, then cases). `@pytest.mark.skip` on a fixture does nothing in pytest and is ignored.

### 10.4 Disabled tests (Spec 003 §3.8)

- `commentedOut`: §10.5.
- `attributeRemoved`, any of: (1) the old side's test still has a `def` with the same `name` that §6.1 now says doesn't run (its class gained `__init__`, `__test__ = False`, lost its `TestCase` base or its `Test` prefix with the class otherwise intact, or moved out of a test module); (2) **disabled by rename**, Python's usual way: the old side's live test has no live test of that `name` on the new side, and exactly one function on the new side of the same file that runs as no live test (a non-test function, or a possible-mixin method of §6.1's last row whose class no test class in the file extends) has the same `body.hash` and either the same enclosing scope or the same function name (`test_total` → `_test_total`, `xtest_total`, `disabled_test_total`; or `class TestCart` → `class _TestCart`). The disabled entry takes the **old** test's `name`, so Spec 017 pairs it.
- `preprocessor`: a test declaration inside a module- or class-level `if False:` or `if 0:` (Spec 003's "a region whose condition is false"). `if TYPE_CHECKING:` and other names are not read.

### 10.5 Commented out

Spec 015 §10.2's algorithm with Python's syntax, outside every function: (a) runs of `#` lines, the `#` and one following space removed, then the run's common indentation removed; (b) a module- or class-level expression statement that is a lone string literal and isn't a docstring (the idiom `"""` … `"""` around old code). Read only when the text holds `def test` or `class Test`. An attempt starts at a line beginning with `def `, `async def `, `class ` or `@`, and parses from there to the end of the run as a module (inside a class, wrapped as `class _:` with the lines indented); kept when the tree has no `ERROR` node and a declaration is a test by §6.1 (the file's bindings apply). A commented class gives one disabled test per test in it.

## 11. Python: mocks, constructions, value origin, class under test (Spec 016)

### 11.1 Mocks

| Form | Fact |
|---|---|
| `Mock()`, `MagicMock()`, `AsyncMock()`, `NonCallableMock()`, `NonCallableMagicMock()` (resolving `unittest.mock`, or `mock` the backport) held in a local, class attribute or fixture (§6.5) | `mock { library: unittest.mock }`, **no `type`** (§21) |
| the same with `spec=T`, `spec_set=T`; `create_autospec(T)` | `type: T` |
| `patch("pkg.mod.T", …)` as a decorator (the mock is the test parameter it injects: decorators apply bottom-up, so the lowest `patch` is the first parameter after `self`, counting only `patch` and `patch.object`; `patch.dict` and any patch given `new=` inject nothing and are skipped; `patch.multiple` with `DEFAULT` values passes its mocks by keyword, so each goes to the parameter named like its keyword), as `with patch(…) as m:`, or `p = patch(…); m = p.start()`; `patch.object(X, "attr")`; `mocker.patch(…)`, `mocker.patch.object(…)` (pytest-mock) | `type`: the target's last segment (`T`, `attr`) |
| `patch(…, wraps=obj)`, `Mock(wraps=obj)`, `mocker.spy(X, "m")` | `partial: true` (`spy`: `type` `X`) |
| `patch(…, new=v)` where `v` isn't a mock call; `monkeypatch.setattr("pkg.mod.T", v)`, `monkeypatch.setattr(X, "T", v)` | `mock { library: monkeypatch, type: T }`: the real one is replaced, by whatever `v` is |

`type` as written in the target, package dropped (Spec 003 §3.4). `library` values: `unittest.mock` (pytest-mock creates the same objects), `monkeypatch`.

### 11.2 Setups

`m.f.return_value = v` (member `f`); `m.return_value = v` (member: the mock itself, Spec 016 §6.2's empty path); chains (`MockCls.return_value.calculate.return_value = 42` → member path `return_value.calculate`); `m.f.side_effect = [v1, v2]` (returns many); `m.f.side_effect = fn` (configures a return, `returns` absent); `side_effect` an exception class or instance: not a return (Spec 016 §8.2). Constructor and patch keywords set them too: `Mock(return_value=v)`, `patch(…, return_value=v)`, `Mock(**{"f.return_value": v})`, `m.configure_mock(**{…})`, and `m.f = Mock(return_value=v)`. "Any" matchers for Spec 016 §8.2's partial rule: `ANY`, `mock.ANY`.

### 11.3 Constructions

Python has no `new`. A **construction** is a call whose callee's last name is CapWords (§5.2's `type`) and resolves to a class declared in this file or bound by an import (not a mock factory of §11.1, not an exception in a `raise`): `via: new`. A parameter that names a same-file fixture returning a construction holds it (`via: factory`: the fixture builds it). `declared` as Spec 016 §7.3 with Python's names (`sut`, `subject`, `system_under_test`, `under_test`, `cut`, ignoring case), typed only by an annotation (`sut: FeeCalculator`) or a construction it holds.

### 11.4 Value origin and class under test

Spec 016 §8's trace with Python's rows: a mock is its own handle; a name holding a mock is `handle(m)`, and `m.f()` with a setup on `f` is `mockReturn(m)`; tuple unpacking, `with … as`, `for` targets and `match` captures as Spec 016's deconstruction, `foreach` and pattern rows. Class under test (Spec 016 §9) from the test class name without a `Test` prefix or a `Test`/`Tests` suffix (`TestFeeCalculator` → `FeeCalculator`), else from the module name without `test_` or `_test`, converted to CapWords (`test_fee_calculator.py` → `FeeCalculator`); constructions and acting calls as there. `actedOn` is written. `TypeNames.Matches` unchanged.

### 11.5 Declared types (Spec 018 §5.2)

`PythonDeclaredTypeReader`: the name of every `class` at any depth, except a class whose bases resolve to `enum.Enum`, `IntEnum`, `StrEnum`, `Flag` or `IntFlag` (Spec 018 leaves enums out). A file with syntax errors is still read.

## 12. Fixtures

| Path | Content |
|---|---|
| `samples/python/discovery/` | Cases with `old.py`/`new.py` and expected `facts.json` (Spec 012 §11.2): module tests, pytest classes, nested classes, unittest and Django classes, a mixin with tests and its subclasses, `__init__` on a test class, `__test__ = False`, a shadowed duplicate `def`, `if False:`, `staticmethod`/`classmethod` tests, async tests, a test module vs a helper module, fixtures (return, yield, `name=`, `params=`), `pytest_generate_tests`, fingerprints (mark, a team's decorator, comment, both, conflict, non-literal), suppressions, commented-out tests (`#` runs, a string block, a whole class, prose), renames that disable, parse errors. |
| `samples/python/assertions/`, `timeouts/`, `skips/`, `mocks/` | One case per row family of §9–§11, with the C# fixture's twin where one exists: `assert fee == 42.5` → `assert fee > 0`, `assert len(items) == 3` → `assert items`, `pytest.raises(ValueError)` → `pytest.raises(Exception)`, `approx(x, abs=0.001)` → `abs=0.5`, `rel=1e-6` → `rel=0.1`, a moved helper, `except Exception: pass` around an `assert` (swallowed) and around `pytest.raises` (not), `assert (x == 1, "msg")`, a mock decorator stack, a `monkeypatch.setattr` of the class under test. |
| `samples/facts/python-weakened/` | Spec 003 §9's non-C# review for Python: an `assert` hollowed to truthiness, `@pytest.mark.skip("flaky")`, `@pytest.mark.timeout(1)` → `timeout(10)`, a `FeeCalculator` replaced by `@patch("app.billing.FeeCalculator")` with the asserted value traced to its `return_value`. Read by Specs 028–031. |
| `samples/identity/python/` | Spec 002 §10's form: a repository with two Python projects (`services/api` with its own `pyproject.toml`, `services/web`, both with `tests/test_cart.py`) and a root project; sources with module tests, classes, nested and inherited classes, an imported test class, unittest, parametrize with and without `ids=`, a non-ASCII id, a doctest; **captured** pytest 8.x reports (`xunit2` and `xunit1`) run from the root, from `services/api`, with `--junitprefix`, and with `-n 2` (xdist); `cases.json` with the run name and case per record and run. |
| `samples/results/junit/pytest/` | Spec 020 §13's capture, re-expected with Python names. |
| `samples/python/corpus/`, `samples/python/fuzz/` | The grammar corpus (§4) and hostile inputs (Spec 072 §4.5). |
| `samples/rerun/` | §13's builder goldens. |
| `samples/pipeline/pytest/`, `coverage/` | §14's XP010 cases. |

## 13. Re-run builder (Spec 081 §9)

`RerunRunner.Pytest` (`pytest`, `py.test`, `python -m pytest`, after Spec 081 §4's launchers) becomes built; Spec 081 §4's `NotBuilt (Spec 073)` cells become `Built (§9)`.

**Selecting.** One **node id** per selected test: `source.file` made relative to `WorkingDirectory` with `/` (as Spec 081 §7.2's `{file}`, `../` when outside), `::`, the run name after the module name (§7.2 step 2's `M`) with `.` → `::` (the classes, then the function), and `[<caseId>]` when the key has a `#` part. A key without one (not parameterized, or demoted by Spec 002 §7) selects the whole function. Skipped: `Indistinct` (Spec 081 §4); `CustomName` when the method wasn't recovered (§7.2 step 1); `NoValue` when the result has no `source.file` (the module wasn't mapped, §7.2 step 2). Scope `Test` for an invocation whose node ids are all case-level or for non-parameterized functions, `Method` when one selects a demoted parameterized function (its display name had a `[`). Node ids in ordinal order, batched by Spec 081 §5.4's budget. pytest resolves node ids from its working directory, which is `capture`'s *(expected)*.

**Rewriting the argv.** Tokens after the program (and `-m pytest`) are read left to right:

| Removed | Why |
|---|---|
| Positional arguments: paths and node ids (any token not starting with `-` that isn't an option's value, below) | They would select more than the failed tests. |
| `-k`, `-m`, `--deselect`, `--lf`/`--last-failed`, `--ff`/`--failed-first`, `--nf`/`--new-first`, `--sw`/`--stepwise`, `--sw-skip`/`--stepwise-skip`, `--co`/`--collect-only`, `--junitxml`/`--junit-xml`, `--pdb`, `--trace`, `-x`/`--exitfirst`, `--maxfail` (each with its value, `--opt v` or `--opt=v`) | Replaced or meaningless for a re-run; `--pdb` would wait for input; `-x` and `--maxfail` would stop at the first test that fails again and leave the rest of the batch without evidence. |

**Option values.** An option written `--opt=value` is one token. **Short options group** as argparse reads them: `-xvs` is `-x`, `-v`, `-s`; letters are flags until one that takes a value (`-k`, `-m`, `-p`, `-c`, `-o`, `-W`, `-r`, `-n`, and any other short option the pinned pytest's or a listed plugin's `--help` gives a value), which takes the rest of the token or, when nothing is left, the next token (`-xk cart`, `-kcart`, `-n4`). Each letter is then removed or kept by its own row, and the group is rewritten from the kept letters (`-xvs` → `-vs`; `-xk cart` → nothing). An option known to take a separate value consumes the next token: pytest's own (`-k`, `-m`, `-p`, `-c`, `-o`, `-W`, `--rootdir`, `--confcutdir`, `--basetemp`, `--deselect`, `--ignore`, `--ignore-glob`, `--maxfail`, `--tb`, `--durations`, `--durations-min`, `--junitxml`, `--junit-xml`, `--junitprefix`, `--import-mode`, `--log-level`, `--log-file`, `--log-cli-level`, `--capture`, `--color`, `--override-ini`, `--config-file`, `--cache-dir`: the list is taken from the pinned pytest's `--help`), and the common plugins' (`-n`/`--numprocesses`, `--dist`, `--maxprocesses`, `--reruns`, `--reruns-delay`, `--timeout`, `--timeout-method`, `--cov`, `--cov-report`, `--cov-config`, `--cov-fail-under`, `--html`, `--alluredir`, `--ds`, `--randomly-seed`, `--hypothesis-seed`, `--hypothesis-profile`). `--cov` takes the next token when it doesn't start with `-` (argparse's optional value). Every other option the pinned pytest defines (`-v`, `-q`, `-x`, `-s`, `-l`, `--strict-markers`, `--runxfail`, …, from the same `--help`) takes no value, so a path after it is a positional and removed. **An option pytest doesn't define, followed by a token that doesn't start with `-`,** keeps that token as its value: if it was really a path, the re-run selects more (time only, Spec 081 §1); removing a real value would hand the option a node id.

**Added**, after the kept tokens: the batch's node ids, then `--junitxml=<ResultsDirectory>/<n>/r.xml`. The command line's `--junitxml` wins over one in `addopts` (pytest prepends `addopts`; argparse keeps the last) *(expected)*. `--junitprefix`, `-o junit_*` and `--rootdir` are kept so the re-run's names read as the first run's.

**A node id pytest can't find** makes it stop with exit 4 and run nothing *(expected)*, so one wrong id costs its whole batch: those tests show as not re-run (Spec 080), never as passed. Phase 5 runs the builder against `samples/identity/python/` from the root and from `services/api`, records the outcome here and clears the *(expected)* marks.

Cases: one test, two cases of one function, a demoted function, a nested class, a module-level test, `pytest tests/ -k cart -x -n 4`, `python -m pytest --cov src --cov-fail-under=80 tests/`, `uv run pytest`, `--reruns 2`, an unknown plugin option with a value, a team `--junitxml=out.xml`, a test outside `WorkingDirectory` (`../`), a non-ASCII id, a custom name skipped, a test without a source file skipped, 400 tests in batches, `pytest.exe` and `py.test.cmd` (`CmdSafe`: `[`, `]`, `:` are not `cmd.exe` syntax; an id holding `&` or `|` isn't safe).

## 14. XP010 rows (Spec 086)

### 14.1 File kinds

| Role | Kind | Paths | Read |
|---|---|---|---|
| TestConfig | pytest | `**/pytest.ini`, `**/.pytest.ini` (`[pytest]`), `**/tox.ini` (`[pytest]`, `[coverage:report]`), `**/setup.cfg` (`[tool:pytest]`, `[coverage:report]`), `**/pyproject.toml` (`[tool.pytest.ini_options]`, `[tool.pytest]`, `[tool.coverage.report]`) | §14.3 |
| TestConfig | coverage | `**/.coveragerc` (`[report]`) | §14.3 |

A file with none of its sections reads as no settings on that side.

### 14.2 Readers

- **INI** (`pytest.ini`, `tox.ini`, `setup.cfg`, `.coveragerc`): a small reader in `Xping.Core/Rules` matching `iniconfig` and `configparser`: `[section]` headers, `key = value` or `key: value`, continuation lines indented deeper, whole-line `#` and `;` comments, no interpolation; inline comments are not stripped *(expected: `iniconfig` 2)*. The last occurrence of a key counts.
- **TOML** (`pyproject.toml`): `Tomlyn` (BSD-2-Clause, netstandard2.0, managed; its dependency list checked when the version is pinned). **Reason for the dependency** (AGENTS.md): `pyproject.toml` is where most current Python projects configure pytest and coverage; TOML's strings, arrays, multi-line forms and dotted keys are a real grammar, and a partial reader would misread a config into a silent miss. Referenced only by `Xping.Core`. A parse error makes the side unreadable (Spec 086 §4.3).
- `addopts` is split as `shlex.split` does (POSIX quoting), from a string or a TOML array of strings.

### 14.3 Signals

Fires when the head has it and the base doesn't, per file, as Spec 086 §6:

| Kind | Setting |
|---|---|
| `testFilterAdded` / `testFilterChanged` | pytest's `addopts` flags of Spec 086 §5.5's `pytest` row (`-k`, `-m`, `--deselect`, `--ignore`, `--ignore-glob`), and the keys `testpaths`, `python_files`, `python_classes`, `python_functions`, `norecursedirs` (trimmed text, list entries in order) |
| `testsSkipped` | `addopts` with `--co`/`--collect-only` |
| `failuresIgnored` | strict xfail effectively true on base and false on head: `xfail_strict`, its pytest 9 name `strict_xfail`, and pytest 9's umbrella `strict` (true turns it on) *(expected: checked against the pinned pytest 9 changelog)* (default false; `true`/`1`/`yes`/`on` read as INI booleans, TOML `true`); a bare `error` entry of `filterwarnings` on base gone on head (warnings no longer fail tests) |
| `testTimeoutLoosened` | pytest-timeout's `timeout` and `session_timeout` keys, and `--timeout` in `addopts`, as Spec 086 §6.1 but compared as decimals (pytest-timeout takes floats: a positive base; raised, removed, or 0 or less) |
| `coverageThresholdLowered` | coverage's `fail_under` and `--cov-fail-under` in `addopts`, lowered or removed, compared as decimals (coverage allows `92.5`) |

Spec 086 §5.5's `pytest` command row also gains `--cov-fail-under` for `coverageThresholdLowered` on a pipeline command, and §9.2's `setting` holds the key path (`tool.pytest.ini_options.timeout`, `coverage:report.fail_under`, `--cov-fail-under`).

pytest-rerunfailures' `--reruns` is not a weakening here, as Spec 072 §14 decided for Surefire: retries are evidence (Spec 020 §7.1). `conftest.py` hooks and `tox.ini`'s `commands` are code and scripts (Spec 086 §10; O6).

## 15. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD093 | `PytestModuleUnresolved` | info | Once per imported file, when a module index was given (§7.2) and pytest testcases whose method was recovered (§7.2 step 1; doctests and plugin items aren't counted) kept the module pytest printed: the count per reason (`ambiguous`: several test modules end with it; `unknown`: no scanned test module does) and up to five printed class names. ``12 pytest results keep the names pytest printed and get no history (ambiguous: tests.test_cart matches services/api and services/web). Run pytest from the repository root, or pass --junitprefix with the path from the root (services.api).`` |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers it. XPD007, XPD008, XPD026, XPD027 and XPD092 are reused as Specs 002, 003, 012 and 072 define them.

## 16. Out of scope

- A team's `python_files`, `python_classes`, `python_functions` for discovery (read only by XP010, §14); custom collectors, `pytest_collect_file`, `pytest_collection_modifyitems`, marks added by `conftest.py` hooks.
- JUnit writers other than pytest's (`unittest-xml-reporting`, Django's runner plugins, nose2, `green`), `python -m unittest` and Django's `manage.py test` as re-run builders (templates, Spec 081 §7) (O5).
- pytest-bdd scenarios, doctests (their results stay whole names), Robot Framework, behave, Hypothesis's `max_examples` and other strength settings.
- PyHamcrest, assertpy and the other libraries of §9.4 without rows; Django's assertions as rows.
- Retry marks (`@pytest.mark.flaky(reruns=…)`): as other languages, retries are evidence, not facts.
- Cross-file fixtures and helpers (`conftest.py`), as Spec 013 keeps helpers same-file.
- Type stubs (`.pyi`), notebooks, Python 2.

## 17. Tests and performance

**`Xping.Analyzers.TreeSitter.Tests`**
- Parsing: `ThePythonCorpusParsesWithoutErrors` / `PythonFuzzInputsParseOrFailCleanly` / `AFailedProbeMakesEveryPythonSideNotAnalyzed`
- Python: `EveryDiscoveryCaseGivesItsFacts`, and per family `EveryAssertionCaseGivesItsFacts`, `…Timeout…`, `…Skip…`, `…Mock…` (goldens); `ThePythonWeakenedFixtureIsWhatTheAnalyzerWrites`; `OnlyTestModulesHoldModuleLevelTests` / `AClassWithInitIsNotCollected` / `TestFalseDisablesAClass` / `AShadowedDefIsNotATest` / `ARenamedTestIsAttributeRemovedWithItsOldName` / `IfFalseIsPreprocessor` / `TruthinessIsShapeAndFalsinessExact` / `ATupleAssertIsTrivial` / `ExceptExceptionSwallowsAnAssertButNotPytestRaises` / `ApproxRelAndAbsAreDifferentRoles` / `PatchDecoratorsInjectBottomUp` / `MonkeypatchReplacesTheType` / `AFixtureFeedsAConstruction` / `MarksReachThroughPytestmarkAndAliases` / `TheLastBindingWins` / `AStarImportResolvesOnlyWhenUnique` / `ADocstringIsNotInTheBody` / `NamedEscapesFallBackToTokens`
- Identity: `ScanAndFactsAgreeOnNames` / `MixinTestsRunOnTheirTestClasses` / `ImportedTestClassesRunInTheImportingModule` / `AnAmbiguousBaseIsNotFollowed`
- Writer and readers: `TheWriterAddsACommentAboveTheFirstDecorator` / `TheMarkerReaderListsEveryRawValue` / `DeclaredTypesLeaveOutEnums`

**`Xping.Session.Tests`**: `PythonNamesSplitMethodAndCase` / `AnUnrecoveredNameIsWholeWithNoCase` / `AModuleIsMappedToTheRepositoryRoot` / `AnAmbiguousModuleIsIndistinct` / `OneRootPerReportDecidesAmbiguousModules` / `HelperModulesResolveBasesButNotResults` / `EveryPythonFixtureRecordGivesItsRunNameAndCase` (`samples/identity/python/cases.json`, every capture: root, subdirectory, prefix, xdist) / `TheLookupSkipsTheCaseGuardWhenAskedTo`.

**`Xping.Evidence.Tests`**: `PytestTestcasesArePython` / `ACustomSuiteNameIsNotPython` / `ACollectionErrorStaysWhole` / `TheDetectorsAreDisjoint` (pytest fixtures added) / `APytestResultJoinsItsSourceFingerprint` / `AMappedResultGetsItsSourceFile` / `AnUnresolvedModuleIsXPD093`.

**`Xping.Core.Tests`**: rerun goldens (§13), `PytestPlansDontDependOnTestOrder`; XP010 `PytestIniSignalsFire` / `PyprojectSignalsFire` / `CoverageFailUnderLoweredFires` / `XfailStrictTurnedOffFires` / `AnUnreadableTomlIsUnreadable`.

**`Xping.Cli.IntegrationTests`**: `ThePublishedOutputHoldsOnlyAllowedGrammars` (Python added) / `PythonTestFilesAreAnalyzedEndToEnd` (batch mode on a fixture repository: XP001–XP004 for the Python twins).

**Performance.** As Spec 072 §17: the identity scan of 5 000 Python test files (10 KiB mean) in at most **5 s** on 2 CPUs, cold process, the C# scan's 10 s still met in a mixed repository; `PythonModuleIndex.From` over 20 000 paths and 10 000 lookups in at most 100 ms.

## 18. Risks

- **Spec 072 §18's shared risks** (native code, the binding's maintenance, size) apply; a second grammar adds one native per RID.
- **Grammar lag**: PEP 701 f-strings are new in the grammar; a file it can't parse is `parseError` (silent, never wrong). Phase 1's corpus says which releases are covered; a gap in f-strings is a fallback trigger (§4).
- **Module mapping** (§7.2): two Python projects with the same relative test path, run from their own roots, where no module of the run tells the root apart, are `indistinct`: no history, no fingerprint (XPD093 says so; `--junitprefix` or a root run fixes it). The file root (§7.2 step 2) assumes one pytest root per report; a report merged from runs in two roots falls back to per-testcase matching. A test module the scan doesn't see (custom `python_files`) keeps its printed name.
- **pytest's writer is partly expected** (§7.2, §7.3, §13): `mangle_test_address`, the suite name, node-id escaping. Phase 2's captures confirm; a difference changes this spec and the fixtures.
- **A custom `junit_suite_name`** makes every result a whole name (no fingerprint join, no re-run). Documented; `init` doesn't set one.
- **Index-like parameter ids** (`obj0`, `arg1`) move per-case history when cases are reordered, as Spec 072 §7.2's JUnit 5 indexes.
- **Truthiness as shape** (§9.3) means `assert ok` → `assert ok is True` reads as a tightening and `assert flag` on a real `bool` is shape where C#'s `Assert.True(flag)` is exact: cross-language levels differ for one spelling. Within Python they are consistent.
- **Constructions by CapWords** (§11.3): a factory function named in CapWords reads as a construction, and a lowercase class (`collections.defaultdict`) doesn't. XP004's precision rests on mocks, not constructions (Spec 031).
- **`self.assertX` as a helper call** (§9.7): Django's assertions removed read as helper calls removed, which XP001 doesn't count (recall only).
- **Disabled by rename** (§10.4) needs an unchanged body; a rename with an edit reads as a deleted test and a new helper (XP003's deleted-test path, Spec 030).
- **The node-id batch failure** (§13): one id pytest can't find costs its batch's re-run.

## 19. Open points

- **O1. When to build** (§3). Recommended: §3's demand trigger, as Spec 072 O1.
- **O2. Free or paid?** Recommended: **free (MIT)**, as Spec 072 O2.
- **O3. A Python fingerprint decorator.** Recommended: **read `pytest.mark.xping_fingerprint` and a team's own decorator, write comments only** (§8). Alternative: publish a `pytest-xping` plugin on PyPI that registers the mark: a new release channel and signing key, and a runtime dependency in the team's test environment, for a marker the comment already gives.
- **O4. Run names from the repository root** (§7.2). Recommended: **the repository-relative module name**, with printed names mapped through the scan. It departs from Spec 002 §4.5's "exactly as printed" for jobs that run pytest below the root. The alternative, pytest's printed names as keys, would need Xping to reproduce pytest's root-directory search (config files and the job's arguments, which the analyzer can't see) and would merge same-named tests of sibling projects.
- **O5. Django and unittest-only teams.** Recommended: `tests.py` counts as a test module and Django's `TestCase` family is recognized (§6.1), but only pytest's JUnit report gets Python names; teams on Django's runner use pytest-django or a template, until demand shows another writer.
- **O6. More of XP010 for Python.** Recommended: §14's config keys only. Alternatives: read `tox.ini`'s `[testenv] commands` as test commands with Spec 086 §5.5's flags (cheap, but tox is a script runner), or `conftest.py` hooks (code; needs this analyzer inside XP010).

## 20. Implementation phases

Built on `feat/spec-073-tree-sitter-python` off `main`, one branch per phase (`phase/spec-073-tree-sitter-python/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §17 | Depends on |
|---|---|---|---|---|
| 1. Grammar | `1-grammar` | §4: Python in the shared layer (or Spec 072 §4–§5 whole, if 073 comes first), the gate's Python checks, the allow-list. | Parsing. | — (Spec 003 built) |
| 2. Discovery and identity | `2-identity` | §5, §6, §7, §8, §10.4–§10.5, §11.5, §15: tests, fixtures, names, `PythonNames`, `PythonModuleIndex`, the importer's pytest rule, the nullable `hasCaseId`, fingerprints, scan, marker reader, writer, declared types, disabled tests, XPD093; captured reports. | Discovery, identity, writer and readers; Session and Evidence tests. | 1 (Specs 012, 020, 033, 042 built) |
| 3. Assertions | `3-assertions` | §9: tables, `assert` conditions, helpers, site; the `relativeTolerance` role. | Assertion goldens. | 2 (Spec 013 built) |
| 4. Timeouts, skips, mocks | `4-facts` | §10.1–§10.3, §11.1–§11.4; the optional mock `type`; `samples/facts/python-weakened/`. | Their goldens; end to end. | 3 (Specs 014–016 built) |
| 5. Around the analyzer | `5-integration` | §13, §14, §21's updates; `init`'s pytest detection; reference docs. | Rerun and XP010 tests. | 2 (Spec 043 stage 4, Specs 081, 086 built) |

## 21. Changes to other specs

Now (this PR): **Spec 002** §4.5's example said pytest prints `module::test`; it prints dotted names, and Python's run names are taken from the repository root (§7). The sentence is corrected and points here.

When built, in the PR that changes the behaviour (AGENTS.md):

- **Spec 002** §4.5: Python's rule (§7.1–§7.2); §6.2: Python's native markers (§8.1); §6.3: `IFingerprintLookup.Find(string runName, bool? hasCaseId)`, `null` skipping §4.3 step 5's guard (§7.3); §7: `ResultIdentities.Builder` can mark an identity `indistinct` before the session pass (an ambiguous pytest module, §7.2 step 4), and step 4's other effects apply to it; §10: `samples/identity/python/`.
- **Spec 003** §3.3 and §6.2: parameter role `relativeTolerance` (looser when larger, ratio `new / old`), additive (an older reader drops an unknown role, §5); §3.4: mock `type` optional, absent for a mock with no spec (`TypeNames.Matches` never matches an absent type), also needed by Spec 074's `jest.fn()`; §12: Python's count folding; §9: `python-weakened`. Neither change bumps `factsVersion` (§5: no field renamed, removed or redefined).
- **Spec 011** §6.2: Python test file names `test_*.py`, `*_test.py`, `tests.py`, `conftest.py`; §14.1's `TestConfig` paths; §7.1: `*.ambr` text loaded (Spec 085 below).
- **Spec 013** §5 and **Specs 014–016** §4: Python's tables in `Xping.Core/Facts/Tables` (Spec 072 §5.2).
- **Spec 017** §4.2 step 4 and **Spec 030** §2: Python's member name (§7.4).
- **Spec 018** §5.2, **033** §4.2, **042** §12: the Python reader and writer (§5.1, §8.4, §11.5).
- **Spec 052**: backfill builds `ImportContext.PythonModules` per run from `git ls-tree <run sha>` (§7.2).
- **Spec 020** §5.1, §5.4, §13, §16, §17: pytest testcases (§7.3), the source file from the module index, the pytest session re-expected; `ImportContext.PythonModules`.
- **Spec 085** §5.2: the Python analyzer writes `resolved` (§9.6); §6.1: syrupy's `.ambr` files (first line `# serializer version: <n>`) read as entries like Jest's `.snap`, an entry being a `# name: <key>` line and the value lines up to `# ---`, so a new test doesn't fire XP009.
- **Spec 081** §4, §9: pytest built (§13).
- **Spec 086** §4.1, §5.5, §6, §9.2, §10: §14's kinds, readers and signals; `--cov-fail-under` on pytest commands.
- **Spec 043** §5.3: a root `pyproject.toml` with a pytest section, `pytest.ini`, `tox.ini` or `setup.cfg` with one, or a root `conftest.py`, is recognized: test command `python -m pytest --junitxml=test-results/pytest.xml`, `results` glob `test-results/*.xml`, the template's toolchain comment naming Python.

## 22. Acceptance criteria

- Every test of §17 passes. Batch mode gives XP001–XP004 on the Python twins end to end.
- The published output holds only allowed grammars, Python added.
- pytest run names map to the repository root (§7), and pytest results join their source fingerprints.
- §17's performance targets hold: the identity scan of 5 000 Python test files in at most 5 s on 2 CPUs, cold process, with the C# scan's 10 s still met; `PythonModuleIndex` within its limit.
- §21's changes to other specs are made.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
