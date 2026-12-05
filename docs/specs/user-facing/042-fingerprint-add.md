---
spec: "042"
status: in-progress
depends_on: ["002", "005", "011", "012", "015", "033"]
---

# Spec 042: `xping fingerprint add`

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-042-xping-fingerprint-add) (pre-spec §5, §7; Q1, Q2, Q12). This file says exactly what to build.
> Contract: the command (§3), which tests it marks (§5), exactly what it writes and where (§6, §7), `--check` (§8), its output and exit codes (§9, §10). Code: `CSharpFingerprintWriter` in `Xping.Analyzers.CSharp`, the `IFingerprintWriter` contract in `Xping.Core/Facts`, and `FingerprintAddPipeline` in `Xping.Cli/Fingerprints` (§12).
> Two new diagnostics: XPD062 `FileNotRewritten` and XPD063 `FingerprintAttributeUnavailable` (both warnings). One new exit code: 3 `FingerprintCheckFailed`, for `--check` (§10). No new config key or package. One option added (`--check`), one added for the attribute class (`--attribute`); the stub's paths default to the whole repo, not the current directory (§3).

## 1. Summary

A fingerprint keys a test's history and survives a rename (Spec 002). Nobody types one: `xping fingerprint add` is the only writer (pre-spec §7). It is a codemod. It finds every live C# test without a fingerprint and writes one marker per test: the `[TestFingerprint("…")]` attribute where the project can compile it, else the `// xping:fp …` comment. Each value is a new random GUID (Spec 002 §6.1).

This spec fixes:

- which tests get a fingerprint, and which are left alone (§5);
- which marker a file gets, its exact text and its exact place (§6);
- the attribute class: when it exists, and how `--attribute` adds it (§7);
- `--check`, the only repo-wide integrity scan (Q12): missing and duplicate fingerprints, exit 3 (§8);
- how files are written without changing anything else (§11).

Rules of thumb: **the codemod writes exactly what Spec 012 reads.** After a run, discovery finds the new value on every marked test, or nothing is written (§11.3). **Insert, never rewrite.** Every byte outside the inserted text stays as it was: line ends, encoding, indentation, comments. **Never guess a value.** The codemod never changes an existing value, never picks one of two conflicting ones and never fixes a duplicate: those carry history, and only a person can say which test it belongs to.

## 2. Conventions

As Spec 012 §2. Also:

| Term | Meaning |
|---|---|
| Test | A test declaration (Spec 012 §4.1) active in at least one P4 tree (Spec 012 §3.2). Disabled tests (Spec 015 §10) are not tests here. |
| Marker | A fingerprint marker (Spec 002 §6.2): the native attribute or the `// xping:fp` comment. |
| Without a fingerprint | Spec 012 §6.3 resolves no fingerprint for the test. |
| Project | The C# project a file belongs to (§7.1). |
| Project attribute | The fingerprint attribute class a project declares (§7.2). |
| Anchor | The token a new marker is written above or before (§6.4). |

## 3. Command

```
xping fingerprint add [<paths>...] [--attribute] [--dry-run] [--check] [--verbose]
```

- `<paths>`: files or directories, relative to the current directory. Default: the whole repository, wherever the command runs, so `--check` is repo-wide (Q12). Each path must exist (checked by the parser, exit 64) and lie inside the repository (checked after §4.1, comparing real paths: symlinks resolved on both sides, case ignored on a case-insensitive file system; outside is exit 64). Outside a repository the command stops at §4.1 (exit 2) before that check. A path limits which test files are read (§4.3); it never widens them past the test globs.
- `--attribute`: add the attribute class to each project that has none (§7.3), then use it.
- `--dry-run`: run every stage, print what would change, write nothing.
- `--check`: write nothing; list tests without a fingerprint and fingerprints on more than one test; exit 3 when there are any (§8). `--check` with `--attribute` or `--dry-run` is exit 64.
- No `--format`. The output is a few lines for people (§9). Agents read the exit code and `git diff`. JSON can come later, additively (Spec 007 §16, out of scope).
- Writing is the default. Every file is in git, so `git diff` shows the change and `git checkout` undoes it. A codemod that does nothing unless asked twice would be run twice.

## 4. Pipeline

One `FingerprintAddPipeline.RunAsync` call, in this order. The first stage that ends in an error stops it (§10).

### 4.1 Repository

`git rev-parse --show-toplevel` through `GitRunner` (Spec 011 §9). Not a repository: XPD017, exit 2. `fingerprint add` needs git to list test files (§4.3) and to make every change reviewable.

### 4.2 Config

`.xping.yml` from the working tree, `analysis` only (Spec 005 §6.5). Missing: the defaults. Invalid: XPD009, exit 2. The working tree, not a commit: the command edits the working tree, as `check --local` reads it (Spec 039 §4).

`ClassificationOptions` = that `analysis` plus the languages with a writer (`csharp` in v1).

### 4.3 Test files

`TestFiles.List` (Spec 012 §9.2): tracked and untracked files that aren't ignored, role `Test`, in a language with a writer. Skipped files (over 1 MiB, binary, symlinks, missing) are counted, as there. Then:

- **Paths.** With `<paths>`, a file is kept when its path equals a given file or lies under a given directory. A given file that isn't in the list is named in the output (§9: "not a test file") and changes nothing.
- **Raw bytes.** Each kept file is read again from disk as bytes. `TestFiles.List` decodes to LF; the writer needs the file as it is (§11.1).
- **Encoding.** Decoded as Spec 011 §7.4 picks (BOM, else UTF-8), **without** turning CRLF into LF. A file whose decoded text doesn't encode back to the same bytes (invalid UTF-8, a lone surrogate) can't be written back unchanged. It is still planned, on Spec 011's lossy decode (as discovery reads it), so `--check` sees its tests and values; `add` writes nothing to it, gives XPD062 (`encoding`) and lists its tests to mark as not added.
- **Read-only files** (no write permission for the user) are planned too; `add` leaves them alone with XPD062 (`readOnly`). Replacing a file by rename needs only the directory's permission, so the codemod checks the file's own.
- **Generated files** are left alone and counted (§5.2).

### 4.4 Projects and attribute classes

Always, `--check` included, and before planning: a test's action depends on its marker kind (an attribute always has a place, a comment may not, §6.4). §7.1 maps each file in scope to its project, §7.2 finds each of those projects' attribute, §7.3 adds a missing one with `--attribute` (in memory until §4.8).

### 4.5 Plan

`IFingerprintWriter.Plan` per file (§12.1), in parallel. Pure: no IO, no values. Each plan lists every test with what happens to it (§5, §6).

### 4.6 Values

Values are drawn **after** planning, from one `IFingerprintGenerator` (Spec 002 §6.1), in file path order (ordinal), then in each plan's value order. So a test with a sequential generator gets the same output however the plans ran.

### 4.7 Apply and verify

`IFingerprintWriter.Apply(plan, values)` gives each file's new text. Every new text is verified (§11.3) before any file is written. With `--check` the stages stop after §4.5 and §8 runs instead.

### 4.8 Write

With `--dry-run`: skip to §4.9. Otherwise attribute class files first (§7.3), then source files, each atomically (§11.2). A class file that can't be written stops the run before any source file is written: a `[TestFingerprint]` without its class breaks the build.

### 4.9 Report

§9.

## 5. Which tests

### 5.1 Marked

Every test without a fingerprint and without a marker problem (§5.3) gets one marker. That includes:

- skipped tests (`[Fact(Skip = …)]`): they are live and come back;
- tests in abstract classes: the declaration carries the marker, and every concrete class inherits it (Spec 002 §3);
- tests in a `[TestMethod]` class without `[TestClass]` (Spec 012 §7.2): still a declaration XP008 judges;
- tests under `#if` (Spec 012 §3.2), with the twin rule below.

**Twins.** One method written once per `#if` branch (`#if NET8_0 [Fact] void A() … #else [Fact] void A() … #endif`, or `#if NET8_0_OR_GREATER … #endif` next to `#if NETFRAMEWORK … #endif`) is one test in several builds (Spec 033 §5.1). Two or more declarations in one file are **twins** when they have the same declaring name and the same parameter list (types as written, whitespace dropped). No build can compile two of them at once (CS0111), so they are one test whatever the P4 trees say: P4's second tree defines `NET8_0_OR_GREATER` and `NETFRAMEWORK` together. Two overloads that differ only in generic arity or parameter modifiers (`A<T>(int x)` and `A(int x)`, `A(int x)` and `A(ref int x)`) compile together, so the parameter list compared includes each parameter's modifiers (`ref`, `out`, `in`, `params`, `this`) and the method's generic arity. Twins share **one** value:

- none has a fingerprint: one new value for all;
- exactly one distinct value among them: the others get that value. This is the only case where the codemod writes a value another declaration already has. It is the same test, so it is no copy (Spec 033 keys it by path and name);
- two or more distinct values, or any twin with a marker problem (`notLiteral`, `conflict`: the SDK may key it by a value the source doesn't show): those with a value keep it; those without get none (`twinsDisagree`, §5.3), since any value would be a guess. Twins with values only aren't a duplicate (one path and name, Spec 033 §2).

Overloads (same name, other parameter lists) are two tests and get two values.

### 5.2 Left alone

- **Disabled tests** (Spec 015 §10): commented out or compiled out. They don't run, so no result needs their key. A test re-enabled later gets its fingerprint then.
- **Generated files**, as Roslyn decides it: a name ending `.g.cs`, `.g.i.cs`, `.generated.cs` or `.designer.cs`, or starting with `TemporaryGeneratedFile_` (ordinal, ignoring case), or leading comments before the first token that contain `<auto-generated` or `<autogenerated`. A marker written there (Reqnroll's `*.feature.cs`) is lost on the next build. Counted in the output, never an error.
- **Files that don't parse** (Spec 012 §3.1): XPD027 as the identity scan reports it (Spec 012 §9.6). Their tests are unknown.
- **Tests that already have a fingerprint.** Whatever the value: a slug, an SDK value, a non-GUID. Spec 002 §6.1 reads them all.
- **Tests in P4's lost regions** (Spec 012 §3.2: a middle `#elif`, a mixed condition). Discovery doesn't find them, so neither does the codemod (§15).

### 5.3 Marker problems

A test without a fingerprint whose markers say why is reported, not marked. A second marker would not help.

| Problem | When | Why not marked |
|---|---|---|
| `notLiteral` | A native marker whose first argument isn't a plain string literal (Spec 012 §6.1, XPD026) | A non-literal native leaves the test with no fingerprint whatever else it carries. |
| `conflict` | Markers that disagree and leave no fingerprint (Spec 012 §6.3, XPD007) | One of the values may hold history; a person picks. |
| `noPlace` | No anchor for the marker (§6.4) | Writing it elsewhere wouldn't attach. |
| `twinsDisagree` | A twin without a value whose twins carry two or more values or have a marker problem (§5.1) | Any value would be a guess. |

**Blank literal.** A test whose native markers are all plain literals holding nothing but whitespace (`[TestFingerprint("")]`) has no fingerprint (Spec 002 §6.1). The codemod writes the value **inside** the first of them: the attribute is already there and compiles. No other marker is added, since a second attribute may not be allowed (`AllowMultiple = false`, CS0579). Other blank literals stay blank and don't count (Spec 002 §6.1).

## 6. What is written

### 6.1 Value

`IFingerprintGenerator.NewFingerprint()`: a random v4 GUID, lowercase, hyphenated (Spec 002 §6.1). Never derived from a name (Q2).

### 6.2 Marker per file

For each file, the first that applies:

1. **The project attribute** (§7.2), written fully qualified: `global::<namespace>.<name>`, or `global::<name>` for a class in the global namespace (a bare name would look in enclosing namespaces and `using`s first). A `global::` name binds to that class wherever the test is, so no `using` is added: a `using` would import every type of the namespace and could make an existing name ambiguous (CS0104). Spec 012 §6.1 drops the qualifier before matching.
2. **The file's own spelling**, for tests it is sure to compile for. Some test in the file has a literal native marker that is under no `#if` (the **source** marker; one under `#if` may compile in one target only). A test may copy its attribute name exactly as written (`XpingFingerprint`, `Xping.Sdk.TestFingerprint`) when it sits in the same innermost namespace declaration as the source (so the same `using` directives and enclosing namespaces apply) and no `using` directive in the file is inside an `#if`. The first source in the file that qualifies is used. Other tests in the file fall to rule 3.
3. **The comment marker.**

Tests in one file may get different kinds only when rule 2 covers some of them. Existing markers are never converted.

### 6.3 Text

- Attribute: `[<name>("<value>")]`, `<name>` as rule 1 or 2 gives it. One attribute list of its own, the value as the first positional argument, a single-line regular literal with no escapes. That is exactly Spec 012 §6.1's plain literal, so `git grep -F` finds it (Q12). A twin's value (§5.1) that such a literal can't hold (a `"`, a `\` or a control character, from a comment, a verbatim or a raw literal) is written as a comment instead, also when the test has a blank literal: the blank doesn't count (§5.3), so the comment sets the fingerprint and the blank stays.
- Comment: `// xping:fp <value>`: one space after `//` and one after `xping:fp` (Spec 002 §6.2).

### 6.4 Place

New markers go on a line of their own, indented with the anchor line's leading whitespace copied as it is (tabs stay tabs), and ended with the anchor line's own line end (`\r\n`, `\n` or a lone `\r`); when the anchor line has none (the last line of a file without a final line end), the file's first line end, or `\n` when it has none.

**Attribute.** The anchor is the first token after the attribute lists (a modifier or the return type). When it is the first non-whitespace on its line, the attribute goes on a new line directly above it, so it is the last attribute:

```csharp
[Fact]
[TestFingerprint("3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93")]
public void AddsItem()
```

Otherwise it goes on the same line, directly before the anchor, followed by one space: `[Fact] [TestFingerprint("…")] public void AddsItem()`. Attribute lists may share a line, so an attribute always has a place, unless a preprocessor directive lies between the anchor and the method's identifier (`noPlace`).

**Comment.** The anchor is the first attribute list's `[`, so the marker sits above the attributes, below any doc comment:

```csharp
/// <summary>Adds one item.</summary>
// xping:fp 3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93
[Fact]
public void AddsItem()
```

When a preprocessor directive lies between the `[` and the identifier (an attribute under `#if`), the anchor is the first token after the attribute lists instead. Spec 012 §6.2 reads the attached block of both tokens, and the second is outside the directive. The anchor must be the first non-whitespace on its line, and no directive may lie between it and the identifier; otherwise `noPlace`. A line comment can't go mid-line.

Both kinds are attached by construction: nothing but the new line lies between the marker and the anchor, so no blank line, block comment or directive breaks Spec 012 §6.2's walk.

## 7. The attribute class

The SDK isn't referenced (AGENTS.md). The attribute is matched by name (Spec 002 §6.2), so any class with one of the four names does. The codemod writes an attribute only where one compiles: in a project that declares one (§6.2 rule 1), or next to a test that already uses one (rule 2).

### 7.1 Project of a file

Walk up from the file's directory to the repository root, on disk. The first directory holding a `*.csproj` is the project directory. No project when:

- that directory holds more than one `*.csproj`;
- a `*.shproj` or `*.projitems` is met first (a shared project's files compile into other projects);
- no directory up to the root holds one.

A file with no project gets comment markers unless rule 2 applies.

### 7.2 Project attribute

The `.cs` files of the project: tracked and untracked-not-ignored files under its directory, any role, minus files of a nested project (one whose own project directory is deeper). One `git grep --untracked -l -I -E -e '(TestFingerprint|XpingFingerprint)(Attribute)?'` over the `.cs` files of those directories picks the candidates (git's exit 1 means none, not an error); each is parsed with `IFingerprintWriter.FindAttributeClasses`:

- a class declared directly in a namespace or at top level (not nested, not generic, not `abstract`, `static` or `file`), and under no `#if` (it may exist in one target only);
- whose name passes `FingerprintAttributes.IsMatch` (Spec 002 §6.2);
- whose base list's first entry is `Attribute`, `System.Attribute` or `global::System.Attribute`;
- with a non-private, non-protected constructor taking exactly one parameter of type `string`, `String`, `System.String` or `global::System.String`, `?` allowed (in every part, if partial; no other constructor is needed);
- and no `AttributeUsage` attribute, or one whose first argument's text names `Method` or `All`.

The parts of a partial class in one file are judged together: the base list and the constructor may be in any part, and every part must pass the other checks. A file that doesn't parse (Spec 012 §3.1) accepts no class; its classes are still listed.

A class that fails any of these is not a fingerprint attribute: writing `[TestFingerprint("…")]` against it wouldn't compile (CS0616, CS1729, CS0592). Exactly one distinct (namespace, name) in the project: that is its attribute, spelled as its name without a trailing `Attribute` (`TestFingerprintAttribute` → `TestFingerprint`). None: no project attribute. More than one: none, and XPD063 (`several`).

A class in a package (the SDK's `XpingFingerprintAttribute`) is not found this way. A test next to one that already uses it gets it through rule 2; other files get comments, or `--attribute` adds the class (§7.3; the SDK reads it by name too, Spec 002 §6.2).

### 7.3 `--attribute`

For each project that holds at least one test file in scope (§4.3) and has no project attribute, write `<project directory>/TestFingerprintAttribute.cs`:

```csharp
// Added by `xping fingerprint add --attribute`. Xping finds [TestFingerprint("…")] by name,
// so this class only has to compile; keep it, and don't make it [Conditional].
namespace Xping
{
    [System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    internal sealed class TestFingerprintAttribute : System.Attribute
    {
        public TestFingerprintAttribute(string value) { Value = value; }

        public string Value { get; private set; }
    }
}
```

- **Compiles everywhere.** Block namespace and no newer syntax, so C# 3 and `net48` projects build it. Fully qualified `System` names, so no `using` is needed or added.
- **`internal`.** A test project referencing another test project would otherwise see two public `Xping.TestFingerprintAttribute` types (CS0433).
- **Not `[Conditional]`.** The usage must stay in metadata: the SDK reads it by reflection and Spec 070 from the DLL.
- **`Value`** matches the parameter, so CA1019 is satisfied; sealed, so CA1813 is.
- UTF-8 without BOM, with the line end of the `.csproj` file (its first one; `\n` when it has none).

The class goes in only when the project can compile it without other changes. Otherwise XPD063, and the project keeps comment markers:

| Reason | When |
|---|---|
| `noProject` | Files in scope with no project (§7.1). One XPD063 per command, up to five paths. |
| `notSdkStyle` | The `.csproj` root `<Project>` has no `Sdk` attribute and no `<Sdk>` child: old-style projects compile only listed files. |
| `noDefaultCompileItems` | The `.csproj` sets `EnableDefaultCompileItems` or `EnableDefaultItems` to `false`. |
| `typeExists` | `TestFingerprintAttribute.cs` exists in the project directory, or a project file (§7.2's grep and parse) declares `Xping.TestFingerprintAttribute` or `Xping.TestFingerprint` that §7.2 didn't accept: a second declaration would be CS0101. Never overwritten. |
| `several` | §7.2. |

The `.csproj` is read with `XmlReader`, DTD processing prohibited. `Directory.Build.props` is not read (§15). A `.csproj` that can't be read as XML (a DTD, malformed XML) is `notSdkStyle`: the codemod can't tell what it compiles.

`init` (Spec 043) adds the class through `AttributeClassFile` (§12.2) and, when it runs the codemod, passes `--attribute`.

## 8. `--check`

Reads what `add` reads (§4.1–§4.5) and writes nothing. With `<paths>` it also reads every other test file for duplicates (§8.2). It is the on-request cleanup path that replaces baseline mode (Q1) and the only repo-wide integrity scan (Q12). Teams use it in a pre-commit hook or a CI job of their own; `check` itself stays diff-scoped (Spec 033).

### 8.1 Missing

Every test the plan would mark (§5.1), and every test with a marker problem (§5.3, `twinsDisagree` included), with its reason. Files `add` wouldn't write (§4.3: `encoding`, `readOnly`) are checked like any other. The same plan as `add`, so `add` followed by `--check` reports only marker problems and duplicates.

### 8.2 Duplicates

A **use** of a value is a test whose markers hold it (Spec 033 §4.2: every raw marker value, native and comment, both sides of a conflict). Uses are one per path and declaring name, so twins and overloads are one use (Spec 033 §2). An inherited test is one declaration, so one use. A value found only in other comments, strings or non-test code is not a use (Q12).

- **Whole repository** (no `<paths>`): group the uses of every file read by value. A value with two or more uses is a duplicate.
- **With `<paths>`**: every test file of the repository is still read and grouped as above, so a copy outside the paths counts; only duplicates with at least one use in the paths are listed. Missing tests are listed for the paths only. This costs the identity scan's budget (Spec 012 §9.5), not a per-value search: Spec 033's targeted search is built for a diff's few values and gives up on thousands.

`--check` can't tell the original from the copy: history knows, the source doesn't. Each duplicate lists every use; the hint (§9.2) says what to do.

### 8.3 Not failures

Files that don't parse, skipped files and generated files are counted, as in `add`, and don't fail the check. Their tests are unknown; the build reports the parse error.

## 9. Output

stdout, for people. Diagnostics on stderr (Spec 034). Every path, name and value goes through `TerminalText.Printable`. Paths are repo-relative with `/`. Lines are each test's span start line (Spec 012 §8.1) in the file as it is after the run: for a written file, from §11.3's re-plan of the new text; otherwise from the plan. Everything in path, then line order. Counts in invariant culture without separators.

### 9.1 `add`

```
Added 17 fingerprints in 4 files.
  tests/Shop.Tests/CartTests.cs: 9 (attribute)
  tests/Shop.Tests/OrderTests.cs: 4 (attribute)
  tests/Tools.Tests/ParserTests.cs: 1 (comment)
  tests/Tools.Tests/LexerTests.cs: 3 (2 attribute, 1 comment)
Added the attribute class: tests/Shop.Tests/TestFingerprintAttribute.cs
Not added (2):
  tests/Shop.Tests/OrderTests.cs:40 Shop.Tests.OrderTests.Ships: the fingerprint attribute's first argument isn't a plain string literal.
  tests/Shop.Tests/OrderTests.cs:52 Shop.Tests.OrderTests.Refunds: its fingerprint markers disagree; keep the one that holds its history.
Skipped 2 generated files.
```

- `--dry-run` says "Would add" and "Would add the attribute class". No values: the next run draws new ones.
- Nothing to add: `Every test has a fingerprint.` (plus the "Not added" and "Skipped" lines when there are any).
- Tests to mark, but none marked because their files weren't written (encoding, read-only, changed on disk, or a write error): `Added no fingerprints.` (`Would add no fingerprints.` with `--dry-run`), then the "Not added" lines, so the headline never claims a fingerprint those tests lack.
- `--verbose` logs only tests in files actually written (all planned ones with `--dry-run`).
- `noPlace` text: "no place for a marker that Xping would read; add one by hand."
- `twinsDisagree` text: "its `#if` twins carry different fingerprints; give it the one that holds its history." A test in a file `add` won't write: "the file can't be written back unchanged (encoding).", "the file is read-only." or, for a file that changed on disk before the move (§11.2), "the file changed on disk while xping ran; run it again." A test in a file a write error (XPD046, §11.2) stopped the run before, the failing file included, or in every file when an attribute class file couldn't be written: "a write error stopped xping before this file was written."
- A given file that isn't a test file: `Not a test file: <path>`. A given directory with no test file in it: `No test files in: <path>` (`.` for the repository root). These lines come last, after "Skipped".
- Counts take the singular for one: `Added 1 fingerprint in 1 file.`, `Skipped 1 generated file.`
- `--verbose` adds one line per marked test (`path:line name`) to the verbose log.

### 9.2 `--check`

```
Tests without a fingerprint (2):
  tests/Shop.Tests/CartTests.cs:14 Shop.Tests.CartTests.AddsItem
  tests/Shop.Tests/OrderTests.cs:40 Shop.Tests.OrderTests.Ships: the fingerprint attribute's first argument isn't a plain string literal.
Fingerprints on more than one test (1):
  3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93
    tests/Shop.Tests/CartTests.cs:30 Shop.Tests.CartTests.Removes
    tests/Shop.Tests/CartCopyTests.cs:30 Shop.Tests.CartCopyTests.Removes
Run `xping fingerprint add` to add the missing ones. For a duplicate, keep the value on the test whose history it holds, delete the marker from the others, then run `xping fingerprint add`.
```

Clean: `All 1812 tests have a unique fingerprint.` (`All 1 test has …` for one; the count is the tests in scope, each `#if` twin a test of its own). No list is cut short: this is the cleanup list.

- The hint names only what was found: its first sentence when tests lack a fingerprint, its second when there are duplicates.
- Uses list in path, then line order; a use's line is the first of its declarations that holds the value. Duplicates list by their first use, then value.
- The "Skipped", "Not a test file" and "No test files in" lines follow, as in §9.1. With `<paths>`, files outside them are read for their values only: their skips and parse errors aren't reported.

## 10. Exit codes and diagnostics

### 10.1 Exit codes

| Code | When |
|---|---|
| 0 | `add`: done, dry run or nothing to do, even with tests not added (§5.3). `--check`: nothing found. |
| 3 | `--check`: at least one test without a fingerprint or one duplicate value. New: `ExitCodes.FingerprintCheckFailed`. |
| 2 | Not a git repository (XPD017); invalid `.xping.yml` (XPD009); a file can't be written (XPD046). |
| 64 | Parse errors; a path that doesn't exist or lies outside the repository; `--check` with `--attribute` or `--dry-run`. |
| 70 | Verification failed (§11.3): a bug, nothing written. Any other unexpected exception, a git failure in `TestFiles.List` or §7.2's grep included: XPD018, as Spec 038 §6.2. A failure before §4.8 writes nothing. |
| 130 | Cancelled. Files already written stay written; each is whole (§11.2). |

Precedence as Spec 038: 130 > 64 > XPD046 (2) > 70 > 2 > the outcome.

**Why a new code.** Exit 1 means a finding reached a `block` policy, and AGENTS.md forbids reusing a code for a new meaning. A missing fingerprint is no finding and has no policy. Scripts and pre-commit hooks only need non-zero; CI scripts that branch on codes can tell "blocked" from "fingerprints to fix". Spec 084, which also needs a new code, takes another.

### 10.2 Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD062 | `FileNotRewritten` | warning | A file with tests to mark is left unchanged: `encoding` (its text doesn't encode back to its bytes, §4.3), `readOnly` (§4.3) or `changed` (it changed on disk between reading and writing, §11.2). Names the file and the reason. Its tests count as not added. |
| XPD063 | `FingerprintAttributeUnavailable` | warning | A project gets comment markers although an attribute was asked for or expected: §7.3's reasons with `--attribute`, and `several` (§7.2) always. Names the project file and the reason; for `noProject`, one per command with up to five paths. |

Reused, with the meaning they have: XPD017, XPD009, XPD018, XPD027 (skipped and unparsed test files, as the identity scan reports them), XPD046 (a file can't be written: the path and the OS error). XPD007 and XPD026 are not emitted: their tests are listed in the output with the reason (§9).

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the existing sync test covers them.

## 11. Safety

### 11.1 Byte for byte

- The writer parses the text **as read**: CRLF, LF or lone CR, whatever the file has. Roslyn reads all three as line ends, so discovery finds the same tests as on Spec 011's LF text, and edit positions are positions in the file.
- Edits are only: a new line inserted (a marker), an attribute inserted before the anchor on its line, and a blank literal's content replaced (§5.3). Every other byte stays.
- The new text is encoded as the file was: the same encoding, the BOM if it had one.
- A file with nothing to add is never written, so its modification time doesn't change.

### 11.2 Writing

- Each file is written to a temporary file in its own directory, then moved over the original (`File.Move(…, overwrite: true)`). A crash leaves the old file or the new one, never half of one. On Unix the original file mode is copied to the temporary file first.
- Just before the move, the file is read again. If its bytes differ from those planned on (an editor saved it), it is left as it is: XPD062 (`changed`).
- Files are written one at a time, in path order. A write error is XPD046, exit 2; files written before it stay, and the output lists them.
- Attribute class files are created with `FileMode.CreateNew`: an existing file is never replaced.

### 11.3 Verification

Before anything is written, each new text is planned again (§4.5) with a generator that throws if called:

- the same tests, in the same order, with the same names;
- every test that got a value now has a fingerprint, and it is that value;
- every other test has the same action and fingerprint as before;
- the file still parses (Spec 012 §3.1);
- nothing is left to add: a second run changes nothing.

Each new attribute class file is parsed and `FindAttributeClasses` finds exactly `Xping.TestFingerprintAttribute`. Any failure is a bug: exit 70, the file named, nothing written.

### 11.4 Large changes

Running on a repo with 1 800 unfingerprinted tests touches hundreds of files at once, and open branches then conflict. `<paths>` lets a team go a folder at a time. Conflicts are in added lines only, so they resolve by keeping both sides.

## 12. Contracts and code

### 12.1 `IFingerprintWriter` (`Xping.Core/Facts`)

```csharp
public interface IFingerprintWriter
{
    // Languages this writer reads, as in fileFacts.language.
    IReadOnlyList<string> Languages { get; }

    // Pure. The fingerprint attribute classes a file declares (§7.2).
    IReadOnlyList<AttributeClass> FindAttributeClasses(string path, string text, CancellationToken cancellationToken);
    // Every top-level class whose name passes IsMatch, accepted or not, so --attribute can see a rejected
    // Xping.TestFingerprintAttribute (§7.3 typeExists).

    // Pure. text: the file as read, line ends kept (§11.1). projectAttribute: §7.2, or null.
    FingerprintPlan Plan(string path, string text, AttributeClass? projectAttribute, CancellationToken cancellationToken);

    // Pure. values: plan.ValuesNeeded new values, in order. Returns the new text; the plan's text when
    // nothing changes.
    string Apply(FingerprintPlan plan, IReadOnlyList<string> values);
}

public sealed record AttributeClass(string? Namespace, string Name, bool Accepted);   // Name: as declared; Accepted: passes §7.2

public enum FilePlanStatus { Planned, Unparsed, Generated }

public sealed record FingerprintPlan(
    string Path,
    string Text,
    FilePlanStatus Status,
    IReadOnlyList<PlannedTest> Tests,   // every test (§2), by span start, then name
    string? ProjectAttributeName,       // rule 1's qualified name (§6.2); null when the project has none
    int ValuesNeeded);                  // new values Apply takes; twins share one (§5.1)

public enum MarkerKind { Attribute, Comment }

public enum TestAction { HasFingerprint, Add, FillLiteral, CopyFromTwin, NotLiteral, Conflict, NoPlace, TwinsDisagree }
// The CLI, not the writer, turns Add/FillLiteral/CopyFromTwin into "not added" for a file it won't write (§4.3).

public sealed record PlannedTest(
    string Name,                        // declaring name (Spec 012 §5)
    Span Span,                          // Spec 012 §8.1
    string? Fingerprint,                // resolved (Spec 012 §6.3)
    IReadOnlyList<string> Values,       // raw marker values, as Spec 033's MarkedTest.Values
    TestAction Action,
    MarkerKind? Marker,                 // Add, CopyFromTwin: the kind written (§6.2); null when a literal is filled
    string? AttributeName,              // Marker Attribute: the name written, as rule 1 or 2 gives it
    int? ValueIndex,                    // Add, FillLiteral: index into Apply's values
    string? TwinValue);                 // CopyFromTwin: the twin's value
```

- `CSharpFingerprintWriter` (`Xping.Analyzers.CSharp`) implements it on `CSharpParser` and `CSharpTestDiscovery` (Spec 012): the same tests, markers and resolution, plus the anchor tokens and directive checks of §6.4. Discovery is not duplicated.
- `Values` and the plan's per-test rows give `--check` everything it needs (§8), so it parses each file once.
- A plan is plain data. `Apply` plans its text again to find the edits, and throws `ArgumentException` when the result differs from the plan it was given or the number of values isn't `ValuesNeeded`.
- The module rule holds: `Xping.Analyzers.CSharp` references Core and Session; the CLI references the writer.

### 12.2 CLI (`Xping.Cli/Fingerprints`)

- `FingerprintAddPipeline`: §4, §8, §10. Returns the exit code; never throws except `OperationCanceledException`.
- `ProjectMap`: §7.1, over the file system under the repo root.
- `AttributeClassFile`: §7.3's text and checks. Spec 043 calls it.
- `FingerprintReport`: §9.
- `FingerprintCommand`: the options of §3; the `TODO(spec)` goes.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Facts` | `IFingerprintWriter` and its records (§12.1). |
| `Xping.Analyzers.CSharp` | `CSharpFingerprintWriter` (§5, §6, §7.2). |
| `Xping.Cli/Fingerprints` | §12.2. `XpingApp` registers the C# writer. |
| `Xping.Cli/Commands/FingerprintCommand.cs` | `--check`, `--attribute`; paths default to the repository and are validated (§3). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD062, XPD063. |
| `Xping.Core/ExitCodes.cs`, `docs/reference/exit-codes.md` | New `FingerprintCheckFailed = 3`: "`fingerprint add --check` found a test without a fingerprint or a fingerprint on more than one test." The sync test covers it (§10.1). |
| `samples/fingerprint-add/`, `samples/README.md` | §14.1. |
| `tests/Xping.Cli.Tests` | `EveryCommandParsesItsOptionsAndReportsNotImplemented` loses its `fingerprint add` row; `VerboseIsAcceptedOnEveryCommand` runs a command still not implemented. |

No new package: Roslyn is already referenced by `Xping.Analyzers.CSharp` (Spec 012).

## 14. Fixtures and tests

### 14.1 Fixtures (`samples/fingerprint-add/`)

One folder per case: `before/` (a small tree: `.cs` files, `.csproj` files where the case needs them, an optional `.xping.yml`), `after/` (the expected tree), `args.txt` (the command's arguments), `stdout.txt` and `exit.txt`. The generator gives `00000000-0000-4000-8000-000000000001`, `…002`, … in draw order (§4.6).

| Folder | Shows |
|---|---|
| `file-spelling` | No project attribute; a file with one `[XpingFingerprint("…")]` test under a namespace-level `using`: tests in that namespace block get `XpingFingerprint`, a test in a second namespace block gets a comment; a file whose `using` sits inside `#if` gets comments; another file in the project gets comments. |
| `project-attribute` | A class `Acme.Testing.TestFingerprintAttribute` in the project: every file gets `[global::Acme.Testing.TestFingerprint("…")]`, no `using`, even where `Acme.Testing` also declares an `Assert`. Classes that aren't attributes (no `Attribute` base, a two-argument constructor, `AttributeUsage(AttributeTargets.Class)`) are ignored. |
| `comment-fallback` | No attribute anywhere: comments above the first attribute, below a doc comment. |
| `attribute-option` | `--attribute`: the class file appears with the `.csproj`'s CRLF; tests get `[global::Xping.TestFingerprint("…")]`. |
| `attribute-refused` | `--attribute` on an old-style `.csproj`, one with `EnableDefaultCompileItems` false, one with `EnableDefaultItems` false, one with an unrelated `TestFingerprintAttribute.cs`, one declaring `Xping.TestFingerprintAttribute` with a two-argument constructor elsewhere, two `.csproj` in one folder, a `.projitems` folder, two attribute classes: XPD063 each, comments. |
| `placement` | Several attribute lists; `[Fact] public void A()` on one line (attribute inline; comment above); `class C { [Fact] void A() {} }` on one line (`noPlace` for a comment); an attribute under `#if` (comment above the modifier); tabs; a method with no modifiers. |
| `encodings` | CRLF, LF, mixed line ends, a lone CR, UTF-8 with and without BOM, UTF-16 LE with BOM, no final line end: only inserted bytes differ. Invalid UTF-8: XPD062, unchanged, its tests listed as not added and still checked by `--check`. |
| `twins` | `A<T>(int)` next to `A(int)` and `A(int)` next to `A(ref int)` (overloads, two values); twins with two values and one without (`twinsDisagree`, listed by `--check`); `#if`/`#else` twins and `#if NET8_0_OR_GREATER` / `#if NETFRAMEWORK` twins without values (one value), with one value (copied), with two values (left alone); overloads (two values). |
| `problems` | Blank literal (filled); whitespace literal (filled); constant argument (`notLiteral`); two disagreeing comments (`conflict`); a native next to a different comment (kept, not listed). |
| `left-alone` | A commented-out test, an `#if false` test, a `.g.cs` file, an `<auto-generated>` file, a file with a syntax error (XPD027), a production file given as a path ("Not a test file"). |
| `paths` | Two folders, one given: only its files change. |
| `check-clean` / `check-problems` | `--check` exit 0; exit 3 with missing, a `notLiteral` test, a duplicate across files, twins and an inherited test (not duplicates), a value in a plain comment and in a string (not uses). |
| `check-paths` | `--check tests/A`: a duplicate whose copy is in `tests/B` is found. |

### 14.2 Tests

**`Xping.Analyzers.CSharp.Tests`** (`CSharpFingerprintWriter`, on the fixtures' files and inline snippets)

- `EveryTestWithoutAFingerprintIsPlannedOnce` / `TestsWithAFingerprintAreLeftAlone` / `DisabledTestsAndGeneratedFilesAreLeftAlone`
- `TheProjectAttributeIsWrittenQualified` / `TheFilesOwnSpellingIsCopiedOnlyWithinItsNamespaceBlock` / `AUsingUnderAnIfStopsTheFilesSpelling` / `WithoutAnAttributeTheCommentIsWritten`
- `AClassThatIsNotAnAttributeIsNoProjectAttribute` (no `Attribute` base, no single-string constructor, `AttributeUsage` without `Method`)
- `TheAttributeGoesAboveTheFirstTokenAfterTheAttributes` / `TheAttributeGoesInlineWhenTheTokenSharesItsLine` / `TheCommentGoesAboveTheFirstAttribute` / `ADirectiveAmongTheAttributesMovesTheComment` / `ACommentWithNoLineOfItsOwnIsNoPlace`
- `IndentationAndLineEndsAreCopiedFromTheAnchor` / `OnlyInsertedTextDiffers` (for every fixture: deleting the plan's insertions from `after` gives `before`, byte for byte, literal fills aside)
- `TwinsShareOneValue` / `TwinsUnderTwoIfsShareOneValue` / `ATwinsValueIsCopied` / `TwinsThatDisagreeAreLeftAlone` / `OverloadsGetTwoValues`
- `ABlankLiteralIsFilledInPlace` / `NonLiteralAndConflictingMarkersAreReported`
- `DiscoveryReadsEveryWrittenMarker` (Spec 012's `Discover` on every `after` file: each marked test has its value) / `ASecondPlanAddsNothing`
- `EveryRewrittenFixtureCompiles` (a `CSharpCompilation` of each `after` project with stubs for the test attributes, the SDK's `XpingFingerprint` spellings and the constants the fixtures use: no errors; the generated class included; files the fixture marks as deliberately broken (`left-alone`'s syntax error) left out)
- `FindAttributeClassesSkipsNestedGenericAbstractAndIfGuardedClasses` / `ANullableStringConstructorIsAccepted`
- `AMarkerUnderAnIfDonatesNoSpelling` / `AGlobalNamespaceAttributeIsWrittenWithGlobal`

**`Xping.Cli.Tests/Fingerprints`**

- `ValuesAreDrawnInPathThenTestOrder` (plans finished in reverse order) / `TheReportFollowsThePlans` / `ADryRunSaysWould` / `CheckListsMissingThenDuplicates`
- `TheProjectIsTheNearestCsproj` / `TwoProjectsInOneFolderAreNoProject` / `ASharedProjectIsNoProject` / `ANestedProjectsFilesAreItsOwn`
- `TheAttributeClassCompilesUnderCSharp3` (Roslyn, `LanguageVersion.CSharp3`)
- `CheckWithAttributeOrDryRunIsAUsageError` / `APathOutsideTheRepositoryIsAUsageError`

**`Xping.Cli.IntegrationTests/Fingerprints`** (`TempGitRepo`, Spec 011; a sequential generator)

- **Breakdown acceptance:** `EveryFixtureGivesItsAfterTree` (each `samples/fingerprint-add/` case: `before` committed, the command run, the tree equals `after`, stdout and exit code match) / `RunningTwiceChangesNothing` (each `add` fixture's `after` again: no file written, modification times kept, the exit code of its `exit.txt`).
- `CheckExitsThreeOnProblemsAndZeroWhenClean` / `CheckWritesNothing`
- `UntrackedTestFilesAreMarkedAndIgnoredOnesAreNot`
- `AFileChangedBeforeTheMoveIsLeftAlone` (a hook between verify and write changes it: XPD062, unchanged) / `AWriteFailureIsXPD046AndExit2` (a read-only directory) / `AReadOnlyFileIsXPD062AndUnchanged` / `AClassFileWriteFailureWritesNoSourceFile`
- `AFailedVerificationWritesNothing` (a writer double that drops one marker: exit 70)
- `CancellationLeavesEveryFileWhole`
- `NotARepositoryIsXPD017` / `AnInvalidConfigIsXPD009` / `TestGlobsFromTheWorkingTreeConfigApply`

## 15. Risks

- **The attribute must compile, and the codemod can't build.** Rules 1 and 2 (§6.2) and §7.3's checks avoid the known ways to break a build, but `Directory.Build.props` can exclude files, a `.csproj` can `<Compile Remove>` the class, and StyleCop or a header rule under `TreatWarningsAsErrors` can reject the generated file. The build then fails on the PR that adds markers, which is loud and easy to fix. The comment fallback never breaks a build.
- **Comment markers and the SDK.** The SDK can't see comments (Spec 002 §6.2), so a project with comment markers that reports through the SDK keys those tests by name. `--attribute` avoids it; `init` passes it.
- **Generated test files get no fingerprint**, and XP008 still reports changed generated tests at `info` (Spec 033 §7).
- **P4's lost regions** (Spec 012 §3.2) and custom test attributes (Spec 012 §4.2) are invisible to discovery, so they get no marker and `--check` doesn't list them.
- **Qualified attribute names are long** (`[global::Xping.TestFingerprint("…")]`). A team may shorten them by hand with a `using`; the codemod doesn't, because a `using` can make other names ambiguous (§6.2).
- **Large first runs** conflict with open branches (§11.4).
- **`InternalsVisibleTo` between test projects.** Two projects that each get `Xping.TestFingerprintAttribute`, where one sees the other's internals, get CS0436 (a warning; an error under `TreatWarningsAsErrors`). The codemod doesn't read references. The fix is to delete one class file; the other project's markers still compile through the visible one.
- **Copies between overloads aren't checked.** Uses count per path and declaring name, as Spec 033 does, so a value copied from `A()` to `A(int)` in one file isn't listed. The codemod gives overloads two values; only a hand edit makes them share one.
- **The twin rule copies a value.** Two different tests with one name in exclusive `#if` branches share a run name already (Spec 002 §3); one value for both mixes nothing that their FQN key didn't.

## 16. Decisions

| Question | Decision |
|---|---|
| Dry run by default (breakdown) | No. Writing is the default; `--dry-run` previews. Files are in git (§3). |
| Attribute or comment | The project's class (qualified), then the file's own spelling where it surely compiles, then the comment (§6.2), as Spec 002 §6.2 says. |
| Who adds the attribute class | `fingerprint add --attribute`, one internal class per SDK-style project; `init` passes it (§7.3). Never without being asked. |
| Attribute class shape | `Xping.TestFingerprintAttribute`, internal, sealed, C# 3 syntax, not conditional (§7.3). |
| Attribute place | Last attribute, own line when possible, else inline (§6.4). |
| Comment place | Above the first attribute, below doc comments; above the modifier when a directive sits among the attributes (§6.4). |
| `using` | Never added; the project attribute is written as `global::N.Name` (§6.2). |
| Twins | One value; the only case a value is written twice (§5.1). |
| Blank literal | Filled in place (§5.3). |
| Conflicts, non-literals, duplicates | Reported, never fixed (§5.3, §8). |
| Generated and disabled tests | Left alone (§5.2). |
| Default paths | The whole repository (§3). |
| `--check` exit code | New code 3 `FingerprintCheckFailed` (§10.1). |
| `--check` with paths | Every test file still read, so duplicates are repo-wide; only those touching the paths listed (§8.2). |
| `--format json` | Not in v1 (§3). |
| Config | `analysis` from the working tree (§4.2); no new key. |

## 17. Conflicts found while writing this spec

- **The breakdown had 042 generate the attribute class whenever it was absent**, while Spec 002 §6.2 writes the comment marker when the project has no class. Both hold now: the class is added only with `--attribute` (§7.3), which `init` passes. Spec 043's scope points here.
- **Spec 043 also listed "attribute class".** One writer: Spec 042's `AttributeClassFile`; `init` calls it.
- **The stub's paths defaulted to the current directory.** `--check` is meant to be repo-wide (Q12), so the default is the repository (§3).
- **The breakdown said `--check` exits 1.** Exit 1 means a finding reached `block` (AGENTS.md: never reuse a code for a new meaning), so `--check` gets new code 3 (§10.1).
- **Spec 005 §10 didn't list `fingerprint add` among the commands that read config.** Added: `analysis`, from the working tree.
- **Spec 012 §3.1 says text arrives with LF line ends.** The writer passes the file's own line ends so it can write them back (§11.1); Spec 012 §3.1 notes it.
- **Spec 044's AGENTS.md text** said agents must never change or copy a fingerprint, but not how to add one. It now says: run `xping fingerprint add <file>` for a new test.

## 18. Implementation phases

Built on `feat/spec-042-fingerprint-add` off `main`, one branch per phase (`phase/spec-042-fingerprint-add/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Spec 012 phase 1 (discovery) must be in `main` before phase 1; Spec 012 phase 3 (`TestFiles`), Spec 011 and Spec 005 before phase 2.

| Phase | Branch suffix | Covers | Tests from §14.2 | Depends on |
|---|---|---|---|---|
| 1. Writer | `1-writer` | §5, §6, §7.2 (`FindAttributeClasses`), §11.1, §12.1: `IFingerprintWriter`, `CSharpFingerprintWriter`; the fixture files of the writer's cases (`file-spelling` through `paths`, without `attribute-option` and `attribute-refused`): `before/`, `after/`, `args.txt`, `exit.txt`. Pure. | `Xping.Analyzers.CSharp.Tests`. | — |
| 2. Command | `2-command` | §3, §4, §7, §9.1, §10, §11.2, §11.3, §12.2, §13: the pipeline, projects, `--attribute`, writing; XPD062, XPD063; exit code 3. Each `add` fixture's `stdout.txt`; the `attribute-option` and `attribute-refused` fixtures. | `Xping.Cli.Tests` and integration tests except `--check`. | 1 |
| 3. Check | `3-check` | §8, §9.2: missing, duplicates, path mode. | The `--check` tests and fixtures. | 2 |

Phase 1 carries the most risk: `EveryRewrittenFixtureCompiles` and `DiscoveryReadsEveryWrittenMarker` prove the codemod writes what Spec 012 reads and what a compiler accepts. Write those two first.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
