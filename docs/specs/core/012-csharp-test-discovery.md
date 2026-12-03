---
spec: "012"
status: in-progress
depends_on: ["002", "003", "009", "011"]
---

# Spec 012: C# Test Discovery & Fingerprint Reading

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-012-c-test-discovery--fingerprint-reading) (pre-spec §7, §11.5; Q12 and its amendment). This file says exactly what to build.
> Contract: the identity part of Spec 003's facts for C# (§8), the `IIdentityScanner` contract and the C# scanner that feeds Spec 002's `FingerprintLookup` (§9). Projects: `Xping.Analyzers.CSharp`, plus small changes in `Xping.Core` (`Facts`, `Changes`, diagnostics) and `Xping.Session` (`Identity`). In-process only: no public schema.
> [Spec 009 §11](../foundations/009-roslyn-performance-spike.md#11-decision-record) confirmed this spec's defaults: P4 for preprocessor symbols, the identity-scan budget with no fallback, Roslyn 5.12.0.

## 1. Summary

Every later C# extraction (Specs 013–016) starts from a list of tests. TRX and JUnit results carry no fingerprints, so `record` and `check` also need to know, for every test in the repo, which fingerprint its run name belongs to (Q12 amendment). This spec builds both from Roslyn syntax trees, with no compilation:

- how a file is parsed, including `#if` (§3);
- which methods are tests, and which framework they belong to (§4);
- the canonical name of each test and the classes it runs on (§5);
- the fingerprint, read from a string literal or an `// xping:fp` comment (§6);
- the inheritance rules that turn a base-class test into one entry per concrete class (§7);
- the identity part of Spec 003 facts, plus the test's span, body tokens and inline suppressions (§8);
- the **identity scan**: every test file in the repo, once per `record`/`check`, into Spec 002's lookup (§9).

Rules of thumb: **a missing entry costs a fingerprint key; a wrong one mixes two histories**, so when a name can't be resolved for sure, there is no entry (Spec 002 §1). And **matching is by name, never by type**: no compilation, no package references, no SDK (AGENTS.md).

## 2. Conventions

As Spec 003 §2: spans 1-based with an exclusive end, columns in UTF-16 code units, paths repo-relative with `/`, ordinal compares. "Attribute name" means the name as written after dropping a `global::` prefix, any alias qualifier (`alias::`), any namespace or type qualifier (`NUnit.Framework.`) and a trailing `Attribute`; it is compared ordinal and case-sensitive. "Declaring name" is the canonical FQN of the method where it is declared (Spec 002 §2); "run name" is the name a runner reports (Spec 002 §2, §4.4).

## 3. Parsing

### 3.1 Options

`CSharpSyntaxTree.ParseText` with `LanguageVersion.Preview`, `DocumentationMode.None`, `SourceCodeKind.Regular`. `Preview` so new syntax parses; `None` so `///` comments are plain trivia and cost nothing. Text arrives decoded with LF line ends (Spec 011 §7.4). Spec 042's writer passes a file's own line ends instead, so it can write them back; Roslyn reads CR, LF and CRLF alike, so the tests found are the same.

A side where either tree (§3.2) has an error-severity syntax diagnostic, other than CS1029 from an active `#error` directive (the usual `#else #error Unsupported framework` fallback is active in the no-symbols tree), is `notAnalyzed`/`parseError` with XPD008 (Spec 003 §3.1), in facts and in the scan alike. Roslyn recovers from errors, but a recovered tree can put a method in the wrong class. A wrong name is worse than none. A second tree that fails is not dropped on its own: the side would then lose its tests under `#if` while the other side keeps them, and the matcher would read them as deleted. Defining every symbol at once can combine branches no real build combines (`#if NET48` and `#if NET8_0` each opening a class header), so such a file is not analyzed under P4 (§15).

### 3.2 Preprocessor symbols

**Policy P4, two-pass union.** Parse once with no symbols. If the file has any `#if` or `#elif`, parse again with every symbol any of its `#if`/`#elif` conditions names defined (`true` and `false` excluded, they are literals). A test is a test when it is active in **either** tree.

- `#if NET8_0_OR_GREATER`, `#if DEBUG` and other one-symbol guards: active in the second tree.
- `#if !NET48` and `#else` branches: active in the first.
- `#if false`, and code no symbol assignment reaches (`#if A && !A`): active in neither. Only such a **constant-false** condition is what Spec 003 §3.8 calls `disabled`/`preprocessor`; Spec 015 evaluates the condition to decide, never reads one tree's inactive regions alone.
- **Lost regions**: middle `#elif` branches (`#if A … #elif B … #else`) and conditions that mix a symbol and a negated one (`#if NET8_0_OR_GREATER && !WINDOWS`) are inactive in both trees but not constant-false. Their tests are neither tests nor disabled: they are missing from that side, as under P1. Spec 009 measured them at 0.05 % of tests at most (§15).

Merging: the two trees have the same text, so one method is the same method in both when its **identifier token** starts at the same position (attributes under `#if` can move the span's start, never the name). It counts once. Its facts (attributes, fingerprint, body, and Specs 013–016's fields) come from the **second tree** when the test is active there, else from the first, so `#if` code inside a test body or around an attribute is read the same way every time. A method written twice, once per branch (`#if X [Fact] void A() {…} #else [Fact] void A() {…} #endif`), is two declarations with the same name, like an overload.

Why not Spec 009's options: P1 (no symbols) drops every test under `#if NET8_0_OR_GREATER`, so wrapping a test in such a guard reads as a deletion (false XP003). P2 needs the project files, and `IStaticAnalyzer` is pure (Spec 003 §4: no IO), so the caller would have to find and read `.csproj` and `Directory.Build.props` for every changed file. P4 needs only the file and costs a second parse only for files with `#if`. **Spec 009 measured P4 next to P1** (§11.5 there): on five repos P1 loses up to 2.8 % of tests, P4 at most 0.05 %, and at most 0.07 % sit under a symbol that is neither a framework symbol nor `DEBUG`/`TRACE`. P2's trigger (over 1 %) never fired, so P2 wasn't measured and P4 stays.

## 4. Test methods

### 4.1 What is a test

A **test declaration** is a method declaration (`MethodDeclarationSyntax`) with a test attribute from §4.2, declared in a `class` or `record class` (not a `struct`, `record struct`, interface or local function). Static and instance, any accessibility, any return type: runners differ on what they accept, and an extra declaration only costs an entry nobody reports (§7.3).

### 4.2 Test attributes

The table is data, embedded in `Xping.Analyzers.CSharp` (`TestAttributes.json`), so it can be reviewed and extended like Spec 013's tables.

| Framework | Makes a method a test | Test class marker |
|---|---|---|
| `xunit` (v2 and v3) | `Fact`, `Theory`; and from widely used extension packages: `SkippableFact`, `SkippableTheory` (Xunit.SkippableFact), `RetryFact`, `RetryTheory` (xRetry), `StaFact`, `StaTheory`, `WpfFact`, `WpfTheory`, `UIFact`, `UITheory` (Xunit.StaFact), `CulturedFact`, `CulturedTheory` | none |
| `nunit` | `Test`, `TestCase`, `TestCaseSource`, `Theory`, `Combinatorial`, `Pairwise`, `Sequential` | `TestFixture` (optional) |
| `mstest` | `TestMethod`, `DataTestMethod`, `STATestMethod`, `UITestMethod` | `TestClass`, `STATestClass` (required) |

- Names are attribute names (§2): `[Xunit.Fact]`, `[FactAttribute]` and `[global::NUnit.Framework.Test]` all match.
- Project-specific attributes that derive from these (`[IntegrationTest] : FactAttribute`) are not found: the base type is in another file or package, and config v1 has no key for extra names (Spec 005 §6.7). Their tests are unknown, never wrong.

### 4.3 Framework

The framework of a test is the one whose attribute made it a test. `Theory` is the only name in two frameworks. It is `nunit` when the attribute is qualified with `NUnit`, or the file has `using NUnit.Framework` (any form), or the file uses another NUnit-only attribute (`TestFixture`, `TestCase`, `TestCaseSource`, `SetUp`, `OneTimeSetUp`, `Datapoint`, `DatapointSource`, `Values`); otherwise `xunit`. Global usings in another file (often in the `.csproj`) are not seen, so a bare NUnit `[Theory]` in a file with no other NUnit signal reads as `xunit`. The framework doesn't change the test's identity (§5, §7); only Specs 013–015 read it.

### 4.4 Parameterized

`parameterized` is true when the method declares at least one parameter. It is what Spec 002's lookup compares with "the result has a case ID" (§6.3 there): a runner prints arguments exactly when the method takes them, whatever supplies them (`InlineData`, `MemberData`, `TestCase`, `DataRow`, NUnit `[Values]`).

## 5. Names

The declaring name is `TestNames.Build(namespaces, containingTypes, method)` (Spec 002 §4.2):

- `namespaces`: the enclosing namespace declarations, outermost first; block-nested ones and one file-scoped namespace alike. Each may be dotted (`namespace Acme.Shop { namespace Tests {…} }` gives `Acme.Shop.Tests`).
- `containingTypes`: every enclosing `class`, `record`, `struct` or `interface`, outermost first, with its generic arity (`Outer`1+Inner`).
- `method`: the identifier, without generic type parameters (`GenericMethod<T>` → `GenericMethod`). A verbatim `@` is dropped (`TestNames.Build` does it).
- Partial classes need nothing: every part gives the same name.

## 6. Fingerprints

### 6.1 Native marker

A method attribute whose name passes `FingerprintAttributes.IsMatch` (Spec 002 §6.2). Its value is the **first positional constructor argument**, and only when it is a **plain string literal**: a **single-line** regular literal without `\`, verbatim literal without `""`, or raw (non-interpolated) literal. Such a literal's value is its source text between the quotes. Multi-line literals are not plain: a raw literal's value drops indentation, a verbatim one keeps the checkout's line ends, and `git grep -F` reads a newline as two patterns. Then `Fingerprints.Normalize` (trim; blank is missing).

Anything else gets **XPD026** and the test counts as unfingerprinted: a constant (`Fingerprints.Checkout`), `nameof`, a concatenation, an interpolated string, a literal with an escape (`"a\tb"`, verbatim `@"say ""hi"""`), a named argument (`id: "…"`, since the parameter name isn't known without the SDK), a property assignment (`Value = "…"`), no argument at all. The literal-in-text rule keeps Spec 033's `git grep -F <value>` lookup sound (Q12): every value the scan reads can be found as text in its file.

A non-literal native marker leaves the test with **no fingerprint**, whatever its other markers say, literal natives and comments included: the SDK reads the attribute's real value at run time, so another value could key the test differently from the SDK. No fingerprint is safe; a second one is not. Discovery checks this before §6.3 and calls `Resolve` only when every native marker is literal.

Attributes on a class, a parameter or an assembly are not markers.

### 6.2 Comment marker

`// xping:fp <value>` (Spec 002 §6.2), parsed by `FingerprintMarkers.ParseComment`. It belongs to a test when it is in the **attached comment block** of the declaration:

- the leading trivia of each attribute list's `[` and of the first token after the attribute lists (a modifier or the return type);
- walked backwards from the token: single-line comments (`//`, and `///`, which `DocumentationMode.None` makes plain comments) and whitespace are read; the walk stops at a blank line (two line ends with only whitespace between), a block comment, a preprocessor directive, disabled text or the start of the trivia. It also stops at the last line of a member that Spec 015 §10.2 parses out of a comment run: the lines down to there, markers included, are the commented test's.

So a marker separated from its test by a blank line or by code reads as no fingerprint, never as another test's. The same block holds the test's `xping:ignore` comments (§8.3).

### 6.3 Resolution

All native values and all comment values go to `FingerprintMarkers.Resolve` (Spec 002 §6.2), which this spec widens to take a list of native values: equal values count once; **two native markers that disagree** are a conflict with no fingerprint, whatever the comments say; otherwise the native value wins over comments, and disagreeing comments without a native marker are a conflict with no fingerprint. A conflict gives **XPD007**.

### 6.4 Diagnostics

The facts analyzer (§8) reports XPD007 and XPD026 for tests on the **new side** only (the old side's problems are not this change's), in `fileFacts.diagnostics` with the test's line. The identity scan (§9) reports neither: it covers the whole repo, and diagnostics outside the diff stay silent (Q1). XPD005 already counts the tests that end up without a fingerprint.

## 7. Inheritance

### 7.1 Classes

A **class model** is built from the declarations: full name (namespaces + containing types in arity form, as §5), `abstract`, `static`, generic arity, attribute names on the class, base list entries as written, and the namespaces and `using` directives in scope (file-level and per namespace block; `global using` directives are collected across the set of files). Partial parts with the same full name merge (modifiers, attributes, base lists): a part may list only interfaces, so each part's first base entry is resolved in turn, from that part's scope, until one finds classes (§7.3). Within one file, a class's attribute names and method names are the union of both trees (§3.2), so a test class marker under `#if` counts as tests do. Two non-partial declarations with the same full name are two classes (two test projects can have both).

### 7.2 Which classes run a test

A test declared in class `D` runs on every **concrete class** `C` that is `D` or derives from `D` (directly or through other classes), where:

- `xunit` and `nunit`: `C` is not abstract. A generic `C` counts too: NUnit runs it as `[TestFixture(typeof(int))]` and prints `GenericFixture<Int32>`, which the lookup opens to `GenericFixture`1` (Spec 002 §4.3).
- `mstest`: `C` is not abstract and has a test class marker (§4.2) on one of its parts. A base class needs none.

A class that declares a method with the same name as an inherited test (an `override`, a `new` method, an overload) drops that inherited test, for itself and every class that derives from it: the run name could mean either, and reflection finds the nearer declaration. Its own method, if a test, gets its own entry.

### 7.3 Resolving base names

Base list entries are names (`AbstractBase`, `Base<int>`, `Acme.Tests.Base<int>`, `global::Acme.Tests.Base`, an alias), resolved syntax-only to a class model by simple name and arity, in C#'s lookup order, approximated:

1. a type nested in the deriving class's containing types, innermost first;
2. for each enclosing namespace, innermost first: the types declared in it, then the `using` aliases, then the `using` namespaces written in its declaration. A dotted declaration counts as nested ones with its usings on the innermost: `namespace Acme.Shop.Tests { using Shared; … }` searches `Acme.Shop.Tests`, then `Shared`'s aliases and namespace, then `Acme.Shop`, then `Acme`, each a step of its own;
3. the global namespace, then the file's top-level `using` aliases, then its top-level `using` namespaces, each a step of its own;
4. the namespaces of `global using` directives in the scanned files, in either tree (§3.2), as global names. A `global using` alias isn't followed, but its name (collected across the scanned files, either tree) binds at step 3 beside the file's top-level aliases, before any `using` namespace: a base named by one is not followed and later steps are not searched, so a same-named class in a `using` or `global using` namespace is never taken.

A qualified name (`Shared.TestBase`) is resolved the same way, with its first segment as the thing looked up: at each namespace step, `<namespace>.Shared.TestBase`; at a using step, an alias named `Shared` or `<using namespace>.Shared.TestBase`; at the global step, `Shared.TestBase` itself. `global::` starts at the global step. An alias whose name matches the first segment decides at its step even when its target is not a scanned class: C# binds the name there, so the base is not followed and later steps are not searched. An alias's target is itself looked up from where the alias is written, outwards, without the `using` directives beside it: `namespace Acme.Tests { using B = Shared.Base; … }` searches `Acme.Tests.Shared.Base`, then `Acme.Shared.Base`, then the global `Shared.Base`, then the file's top-level aliases and `using` namespaces; a top-level alias's target is a global name. A `using` namespace written in a namespace block is resolved the same way: `namespace Acme.Tests { using Shared; … }` means `Acme.Tests.Shared` or `Acme.Shared` when a scanned file declares that namespace, else the global `Shared`; a top-level one, or one written `global::`, is a global name. Only namespaces the scanned files declare are known, so one that exists only in a package or production code falls back to the global name (approximated). Interfaces, structs, enums and delegates are recorded too, as **non-class types**: a step that finds only those decides as well, since C# binds the name to them there; the entry is not a base class (for a partial class the next part's entry is tried), and a same-named class at a later step is never taken. The first step that finds candidates decides: **exactly one** is the base; **two or more** is ambiguous and the derivation is not followed. A name found at no step is not followed either (the base is in a production file, a package or a project-level `<Using>` the scan can't see). Not followed means the derived class gets no entries for inherited tests: its results stay FQN-keyed, which is coarse and never mixed (Spec 002 §13).

A candidate must be in scope: one `TestBase` in the whole repo is still not taken when its namespace isn't visible from the deriving file, because the real base may be a same-named class in a package. Cycles stop the walk.

**Files that couldn't be read still count as candidates.** A file with syntax errors (§3.1) contributes the full names of the classes its first tree declares, as blockers: they can make a step ambiguous but are never a base. Its first tree's `global using` alias names are kept too: such an alias still binds its name at step 3, so the base is not followed. Its `global using` namespaces are not: they could only add candidates. Otherwise a parse error in one of two same-named bases would make the other look unique. Skipped files (§9.2) have no text and contribute nothing (§15).

## 8. Facts (`CSharpTestAnalyzer`)

`CSharpTestAnalyzer` implements Spec 003's `IStaticAnalyzer` for `csharp`. For each side with text it fills one `TestFacts` per test declaration (§4.1) with the fields below. Specs 013–016 add their fields to the same objects; Spec 015 adds disabled tests.

### 8.1 Identity

| Field | Value |
|---|---|
| `name` | The declaring name (§5). |
| `concreteClasses` | The concrete classes (§7.2) **declared in the same file** other than the declaring class, each as `TestNames.Build` writes a class, resolved by §7.3 within the file, and only when the base is found at step 1 or among the types of the deriving class's innermost enclosing namespace. Further steps could have nearer candidates in files the analyzer doesn't see, so a base found there is not followed. Generic concrete classes are left out: runners print them closed (`GenericFixture<Int32>`, Spec 003 §3.2), with type arguments the analyzer doesn't evaluate. Absent when there are none. Cross-file inheritance is the scan's (§9). |
| `fingerprint` | §6.3; absent on conflict or a non-literal native marker. |
| `parameterized` | §4.4. |
| `framework` | §4.3. |
| `span` | From the earlier of the first attribute list and the topmost `xping:fp` or `xping:ignore` comment of the attached block (§6.2) to the end of the declaration (`}` or `;`). Other comments, doc comments included, don't move the start; one that sits between a marker and the attributes is inside the span. |

### 8.2 Body

`body.tokens` (Spec 003 §6.1): the tokens strictly between `{` and `}` of a block body, or the expression of an expression body (without `=>` and `;`). Comments, whitespace and directives are trivia and drop out. Every token is written as its source text, except an identifier that names a **local** or **parameter** of the test, which becomes `$`:

- locals are every name the body declares: variables, `out var` and pattern designations, `foreach`, `catch`, `using` and `fixed` variables, query range variables, lambda and local function parameters, and the method's own parameters;
- an identifier with such a name becomes `$` unless it is the name after `.`, `?.` or `->`, a named argument label (`prefix:`), or an object or `with` initializer member (`Name = …`). Those name members, not locals.

Syntax only, so a member named like a local and used without `this.` becomes `$` too. Both versions of a test get the same treatment, so pairing (Spec 017) is not affected. `body.hash` is `BodyHash.Of(tokens)`. A test with no body (`extern`, `partial` without implementation) has no `body`.

### 8.3 Suppressions

`xping:ignore` comments (Spec 003 §7), parsed by `InlineSuppressions.Parse`: those in the attached comment block (§6.2) and every single-line comment inside the body's span. Each becomes a `suppressions[]` entry with the comment's span.

### 8.4 Order and determinism

Tests by `span.line`, then `name`, then span end (Spec 003 §2, which this spec extends with the span-end tiebreak for §3.2's twin declarations; `FactsCanonicalForm` follows). The same text gives the same facts, byte for byte.

## 9. Identity scan

### 9.1 When

`record` and `check` (CI and `--local`) build the lookup only when an input has no fingerprints of its own: at least one TRX or JUnit file. SDK sessions carry the attribute's fingerprint (Spec 002 §6.3) and are stored with their keys, never re-keyed (Spec 002 §1). The SDK can't see `// xping:fp` comments, so a comment-only test is fingerprint-keyed in TRX and JUnit results and FQN-keyed in SDK results; Spec 002 §6.2 says so and recommends the attribute in .NET. The command knows this after Spec 023's `ResultReader.ListAsync` (`ResultListing.HasJUnitOrTrx`) and before `ImportAsync`, which takes the lookup (Spec 038 §4.4). Batch mode (Spec 027) imports no results and doesn't scan.

### 9.2 Which files (`Xping.Core/Changes/TestFiles`)

```
git ls-files -z --cached --others --exclude-standard
```

through `GitRunner` (Spec 011 §9): tracked files plus untracked files that aren't ignored, so what the scan reads is what the build compiled. Each path is classified with the command's `ClassificationOptions` (Spec 011 §6; for `check` the base side's `analysis`, for `record` the one at `HEAD`), and kept when its role is `Test` in a language a registered scanner reads. Files are read **from the working tree**, since that is what produced the results, and decoded as Spec 011 §7.4. Skipped, and counted by reason (`TestFileSkip`): over 1 MiB, binary, a symlink, a directory or gitlink, missing or unreadable on disk (sparse checkout, deleted but not staged, no permission), a path that can't be a repo path (not valid UTF-8; classified by its escaped form, so counted only when that is a test). Paths are deduplicated first: during a merge conflict `--cached` lists a path once per stage. No file cap: the scan needs every test to be complete. git failing is XPD024 (`ChangeSetException`), as in Spec 011.

### 9.3 Contract (`Xping.Core/Facts`)

```csharp
public interface IIdentityScanner
{
    // Languages this scanner reads, as in fileFacts.language.
    IReadOnlyList<string> Languages { get; }

    // Pure and deterministic, like IStaticAnalyzer: no IO. Takes the whole set, because
    // inheritance crosses files.
    IdentityScan Scan(IReadOnlyList<SourceFile> files, CancellationToken cancellationToken);
}

public sealed record SourceFile(string Path, string Text);

public sealed record IdentityScan(
    IReadOnlyList<IdentityScanEntry> Entries, // by run name, declaring name, fingerprint (none first), parameterized; distinct
    int FilesRead,
    int Tests,                                // test declarations found
    IReadOnlyList<string> Unparsed);          // paths with syntax errors (§3.1), ordinal

public sealed record IdentityScanEntry(string RunName, FingerprintEntry Entry);
```

`TestFiles.List(GitRunner, repoRoot, ClassificationOptions, languages, CancellationToken)` returns a `TestFileListing`: the `SourceFile`s, ordinal by path, and the skipped paths by reason, escaped. The CLI (Specs 038, 040) calls it, runs each scanner on its language's files, passes all entries to `FingerprintLookup.From`, sets `ImportContext.Fingerprints`, and reports `TestFiles.IncompleteDiagnostic(listing.Skipped, unparsed of every scan)` when it isn't null (§9.6).

### 9.4 Entries

For every test declaration (§4.1) in every file, one entry per concrete class it runs on (§7.2), resolved across all files (§7.3, all four steps):

- `RunName`: `TestNames.Build` of the concrete class plus the method name (the declaring name when the concrete class is the declaring one);
- `Entry`: `FingerprintEntry(fingerprint or null, declaring name, parameterized)`.

**Every test gives entries, with or without a fingerprint.** Otherwise a run name declared twice (two test projects, an NUnit overload), once with a fingerprint and once without, would look unambiguous and take the fingerprint for both. So `FingerprintEntry.Fingerprint` becomes nullable (Spec 002 §6.3 updated): the lookup still returns null for an ambiguous run name, and an entry without a fingerprint gives the result its declaring name (`fullyQualifiedName`, `concreteClass`) and an FQN key.

A test in an abstract class with no concrete class in the scan gives no entry. A file with syntax errors gives none and is listed in `Unparsed`.

### 9.5 Performance

- Files are parsed in parallel (`Parallel.ForEach`, degree `Environment.ProcessorCount`). Each tree is reduced to its class models and test declarations (§7.1), then dropped; entries are resolved after all files are read and sorted, so the order of work never shows.
- Budget: inside the analysis stage, 10 s on a typical repo (Q24's 5 000 tests) together with the changed-file analysis, and up to 15 s on a 20 000-test repo (Spec 009 B1–B2, Spec 038).
- Spec 009 measured it (§11.3 there), with the changed-file analysis, cold, on 2 CPUs: p95 2.1 s on a ~5 000-test repo and 7.2 s on a 41 000-test one; peak memory 270 MB. No fallback (ReadyToRun, a body-skipping parse) is needed. The when-rule (§9.1) is already in.

### 9.6 Diagnostics

One **XPD027** (info) per scan when files were skipped (§9.2) or unparsed (§9.4): counts per reason and up to five paths, escaped. Their tests stay FQN-keyed. Nothing else: the scan reports no findings and no per-test diagnostics (§6.4; Spec 033's integrity rules keep their targeted lookup).

### 9.7 Spec 033's targeted lookup

Spec 033 parses the files `git grep -F -l <value>` matched and asks which tests carry that value in a marker. It goes through `CSharpFingerprintMarkerReader` (Spec 033 §4.2), which calls `CSharpTestDiscovery.Discover(path, text)`, the per-file step both §8 and §9 use, which lists each test's declaring name, resolved fingerprint and every raw marker value (native and comment, including those of a conflict). A value found only in other comments or strings is not in that list.

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD026 | `FingerprintNotLiteral` | warning | A changed test's fingerprint attribute has no plain string literal as its first argument (§6.1). File and line of the test; the test counts as unfingerprinted. |
| XPD027 | `IdentityScanIncomplete` | info | The identity scan skipped or couldn't parse test files (§9.6). Counts per reason, up to five paths. |

XPD007 (Spec 002 §9) is emitted here, for changed tests (§6.4). Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the existing sync test covers them.

## 11. Fixtures

### 11.1 Spec 002's sources (`samples/identity/`)

The acceptance test. `samples/identity/<sources>/src/*.cs` and `Common.cs` are scanned once per source set (`xunit`, `nunit4`, `mstest4`); P4 (§3.2) finds the v3-only test under `#if XUNITV3`. For every `cases.json` entry whose method is recovered (Spec 002 §4.3 step 4) and names a method declared in the source set:

- its run name has an entry whose declaring name is `expected.fullyQualifiedName`;
- overloads (`Overloaded`) give two entries for one run name, so the lookup answers null, as Spec 002 §6.3 requires.

A recovered name that names no method (NUnit `TestName = "{m}_qty{a}"`) has no entry.

### 11.2 Discovery cases (`samples/discovery/`)

One folder per case, with its `.cs` files and `expected.json`: the scan's entries (`runName`, `fingerprint`, `declaringName`, `parameterized`), the per-file discovery (§9.7) and the diagnostics.

| Folder | Shows |
|---|---|
| `xunit-attributes`, `nunit-attributes`, `mstest-attributes` | Every row of §4.2; qualified, `global::` and `…Attribute` spellings; a `[Fact]` in a `struct` or `record struct` is not a test. |
| `theory-framework` | `[Theory]` read as NUnit by `using`, by a qualifier and by another NUnit attribute; as xUnit otherwise. |
| `mstest-test-class` | A `[TestMethod]` in a class without `[TestClass]` runs nowhere; inherited by a `[TestClass]` class, it runs there; `[TestClass]` on one partial part. |
| `fingerprint-literals` | Every attribute spelling of Spec 002 §6.2; single-line regular, verbatim and raw literals; a multi-line raw and verbatim literal (XPD026); XPD026 for a constant, `nameof`, concatenation, interpolation, an escape in a regular and a verbatim literal, a named argument, a property assignment, no argument. |
| `comment-markers` | A marker above attributes, between attribute lists, above a doc comment; broken by a blank line, a block comment, a directive and code; `xping:fpx` is not one. |
| `marker-conflicts` | Native and comment disagree; two comments disagree; two natives disagree (no fingerprint despite a comment); a non-literal native next to a comment, and next to a literal native: no fingerprint either way; the same value twice. |
| `inheritance-cross-file` | Abstract base in one file, two derived classes in two others; generic base; a base in an enclosing namespace, by `using`, by `global using` in a third file; a concrete base that runs its own tests too; an `override` that drops the inherited entry. |
| `inheritance-ambiguous` | Two `TestBase` classes in different namespaces both in scope: no inherited entries. One `TestBase` out of scope: none either. A `using` inside a dotted namespace block beats a class in a parent namespace; a parent namespace's class beats a top-level `using`; an alias beats a `using` namespace; an alias target inside `namespace Acme.Tests` resolved to `Acme.Shared.Base` over the global `Shared.Base`; a `using Shared;` inside `namespace Acme.Tests` resolved to `Acme.Shared` over the global `Shared`; an interface named like an outer namespace's base class: no inherited entries; a qualified `Shared.TestBase` resolved relative to the enclosing namespace; a second `TestBase` in a file with a syntax error blocks the first. An override in a middle class hides the base test for its descendants. |
| `same-name-two-projects` | The same FQN in two folders, one fingerprinted: both entries, so the lookup gives null. |
| `nested-generic-partial` | Nested and doubly nested classes, a test in `Outer<T>.Inner`, partial parts in two files, verbatim identifiers, a generic test method, a `record` test class. |
| `preprocessor` | Tests under `#if NET8_0_OR_GREATER`, `#if !NET48`, `#else`, `#if DEBUG`; a middle `#elif` and `#if A && !B` (lost, documented); `#if false` (not a test here); one method written in both branches; `#if` inside a test body and around its attribute (one test, facts from the second tree); a file whose all-symbols tree doesn't parse (not analyzed); an `#else #error` fallback (still analyzed). |
| `parse-error` | A file with a syntax error: no tests, listed in `Unparsed`, XPD027. |

### 11.3 Spec 003's facts (`samples/facts/`)

Golden output for the fields this spec owns: for every C# fixture side, the analyzer's `name`, `concreteClasses`, `fingerprint`, `parameterized`, `framework`, `span`, `body` and `suppressions` equal the fixture's, for every test without `disabled` (Spec 015's). Where a hand-written value is wrong, the fixture is corrected in the same PR (Spec 003 §9); a change of meaning bumps `factsVersion`.

## 12. Tests

**`Xping.Analyzers.CSharp.Tests`**

- `EveryFixtureCaseGetsItsDeclaringNameFromTheScan` / `OverloadsGiveOneRunNameTwoEntries` (§11.1)
- `EveryDiscoveryFixtureMatchesItsExpectedFile` (§11.2) and `EveryDiscoveryFolderTheSpecListsExists`
- `TheAnalyzerReproducesTheIdentityPartOfEveryFactsFixture` (§11.3)
- `AttributesMatchByNameInEverySpelling` / `AFactInAStructIsNotATest` / `ACustomAttributeIsNotATest`
- `TheoryIsNUnitOnlyWithAnNUnitSignal`
- `AMethodWithParametersIsParameterized`
- `AnMSTestMethodRunsOnlyOnATestClass`
- `ANonLiteralFingerprintIsXPD026AndUnfingerprinted` / `AnEscapedLiteralIsNotPlain` / `ANonLiteralAttributeHidesItsComment`
- `ABlankLineBreaksTheMarker` / `AMarkerBetweenAttributeListsCounts`
- `TwoDisagreeingAttributesAreAConflict`
- `OnlyTheNewSideReportsDiagnostics`
- `AnInheritedTestGetsOneEntryPerConcreteClass` / `AGenericBaseTestRunsOnItsClosedDerivedClass`
- `AnAmbiguousBaseIsNotFollowed` / `ABaseOutOfScopeIsNotFollowed` / `AnOverrideDropsTheInheritedEntry`
- `EveryTestGivesAnEntryWithOrWithoutAFingerprint`
- `ATestUnderAnIfIsFoundWhetherOrNotItsSymbolIsDefined` / `IfFalseIsNotATest` / `ATestInBothBranchesIsTwoDeclarations`
- `ASyntaxErrorMakesTheSideNotAnalyzed` / `ASyntaxErrorSkipsTheFileInTheScan`
- `LocalsAndParametersBecomeDollar` / `MemberNamesAfterADotStay` / `NamedArgumentLabelsStay` / `AnExpressionBodyHasNoArrowOrSemicolon`
- `SuppressionsAboveAndInsideTheTestAreRead`
- `TheSpanStartsAtTheTopmostMarker`
- `TheScanIsTheSameInAnyOrder` (files shuffled, parallel on and off)
- `AScanOfTwentyThousandTestsFitsTheBudget`: `[Fact(Explicit = true)]` on generated files, run by hand; Spec 038's CI benchmark guards the stage.

**`Xping.Core.Tests`**

- `TestFiles` against `TempGitRepo` (Spec 011): `TrackedAndUntrackedTestFilesAreListed` / `IgnoredFilesAreNot` / `ProductionFilesAreNot` / `SymlinksLargeAndBinaryFilesAreSkipped` / `AFileMissingOnDiskIsSkipped`
- The diagnostics sync test covers XPD026 and XPD027.

**`Xping.Session.Tests`**: `AnEntryWithoutAFingerprintStillMakesARunNameAmbiguous` / `AnEntryWithoutAFingerprintGivesTheDeclaringName` (lookup); `TwoDisagreeingNativeMarkersAreAConflict` (`FingerprintMarkers.Resolve`).

**`Xping.Evidence.Tests`**: `AnUnfingerprintedInheritedTestGetsItsDeclaringName` (`ResultIdentities`).

## 13. Code changes

| Where | Change |
|---|---|
| `Directory.Packages.props` | `Microsoft.CodeAnalysis.CSharp` 5.12.0 is already there (Spec 009). |
| `Xping.Analyzers.CSharp` | References `Microsoft.CodeAnalysis.CSharp` and `Xping.Session` (allowed, AGENTS.md). New: `CSharpParser` (§3), `TestAttributes` + `TestAttributes.json` (§4), `CSharpTestDiscovery` (per file: tests, class models, markers; §4–§6, §9.7), `ClassResolver` (§7), `CSharpIdentityScanner` (§9). `CSharpTestAnalyzer` fills the §8 fields; its `TODO(spec)` narrows to Specs 013–016. |
| `Xping.Core/Facts` | `IIdentityScanner`, `SourceFile`, `IdentityScan`, `IdentityScanEntry` (§9.3); `FactsCanonicalForm` orders tests by span end after `name` (§8.4). |
| `Xping.Core/Changes` | `TestFiles`, `TestFileListing`, `TestFileSkip` (§9.2); `TestFiles.IncompleteDiagnostic` builds XPD027 (§9.6). |
| `Xping.Core/Diagnostics`, `docs/reference/diagnostics.md` | XPD026, XPD027. |
| `Xping.Session/Identity` | `FingerprintEntry.Fingerprint` nullable; `FingerprintLookup` docs (an entry without a fingerprint still counts for ambiguity); `FingerprintMarkers.Resolve(IEnumerable<string?> natives, IEnumerable<string?> comments)`; `TestNames.BuildType` writes a class's name the way `Build` writes a method's type part, for run names and `concreteClasses`. |
| `Xping.Evidence/ResultIdentities` | No logic change: an entry with a null fingerprint already sets the declaring name and no fingerprint. Test added. |
| `samples/discovery/`, `samples/README.md` | §11.2. |
| `samples/facts/` | Corrections from §11.3, if any. |
| `tests/Xping.Analyzers.CSharp.Tests` | §12; existing stub tests change to match. |

No new exit code. Nothing is wired into a command: Specs 038 and 040 call `TestFiles`, the scanners and `FingerprintLookup.From`.

## 14. Decisions

| Question | Decision |
|---|---|
| Syntax or semantics | Syntax only (Specs 002, 003, 009). |
| Preprocessor symbols | P4, two-pass union, confirmed by Spec 009 §11.5; one method across trees by its identifier's position; facts from the second tree when it has the test; an error in either tree fails the side (§3.1, §3.2). |
| Files with syntax errors | Not analyzed, not scanned (§3.1). |
| Custom test attributes | A fixed table with well-known extension packages; no config key in v1 (§4.2). |
| `Theory` | NUnit with an NUnit signal in the file, else xUnit (§4.3). |
| Parameterized | The method declares a parameter (§4.4). |
| Literal rule for fingerprints | First positional argument, a string literal with no escapes, so its value appears verbatim in the source; a non-literal native means no fingerprint at all (§6.1). |
| Two native markers that disagree | Conflict, no fingerprint, XPD007 (§6.3). |
| Diagnostics scope | New side of changed files only; the scan reports only XPD027 (§6.4, §9.6). |
| Base class resolution | C# lookup order approximated; in scope and unique, else not followed (§7.3). |
| Unfingerprinted tests in the lookup | Entries too, so ambiguity is seen; `FingerprintEntry.Fingerprint` nullable (§9.4). |
| When the scan runs | Only with TRX or JUnit inputs (§9.1). |
| Which files the scan reads | Tracked and untracked-not-ignored test files from the working tree; no file cap (§9.2). |
| Body tokens and inline suppressions for C# | Here, with the identity part: every later C# spec and Spec 017 need them, and no other spec owned them (§8.2, §8.3). |

## 15. Risks

- **Custom test attributes** derived from `Fact` or `TestMethod` are missed (§4.2). Their changes get no findings and their results no fingerprint. A config key for extra names comes when a team asks (Spec 005 §6.7). Spec 009 found 3.2 % of bitwarden/server's tests marked only by such attributes (`[DatabaseTheory]`, `[BillingFact]`).
- **Bases outside the scan's view** (a project-level `<Using>`, a base class in a package or a production folder) aren't followed (§7.3): those inherited tests stay FQN-keyed. Coarse, never mixed.
- **A wrong unique base.** A base resolved in scope while the real base is a same-named class the scan can't see (a package type shadowed by a `using` order the approximation gets wrong) could join a result to the wrong declaration, but only when that class also declares a test with the same method name. Accepted.
- **NUnit parameterized fixtures** (`[TestFixture("a")]` on a non-generic class) print the arguments in the class name; those results join nothing and stay FQN-keyed. Spec 002's fixtures don't cover them.
- **P4's lost regions** (§3.2): tests under a middle `#elif` or a mixed condition (`#if A && !B`) are missing, so wrapping a test in such a guard reads as a deletion (XP003). And a file whose all-symbols tree doesn't parse is not analyzed at all (§3.1). Spec 009 counted both: at most 0.05 % of tests lost, and one file in testfx's 2 168 that fails.
- **Skipped files** (over 1 MiB, missing on disk) contribute no classes to base resolution (§7.3), so a base name ambiguous with a class in such a file can look unique. Rare: the cap is 1 MiB of source.
- **Generic concrete classes are left out of `concreteClasses`** (§8.1): Spec 004's `DeclarationKeys` misses the history of a base-class test run on an NUnit generic fixture. Rare; the scan is unaffected (the lookup opens names).
- **Local names in `body.tokens`** are found by syntax; a member read without `this.` that shares a local's name becomes `$` (§8.2). Both versions get the same treatment.

## 16. Conflicts found while writing this spec

- **The lookup couldn't see unfingerprinted tests.** `FingerprintEntry.Fingerprint` was required, so a run name declared twice, once without a fingerprint, looked unambiguous (Spec 002 §6.3's "two test projects with the same FQN" rule failed). It is nullable now; Spec 002 §6.3 updated.
- **Two native markers** weren't covered by `FingerprintMarkers.Resolve`. They are a conflict (§6.3); Spec 002 §6.2 updated.
- **Spec 009's preprocessor options need project files**, which the pure analyzer contract can't read. P4 added to Spec 009 §8 as a fourth option; this spec uses it until the spike decides.
- **Nobody owned C# body tokens and inline suppressions.** Specs 013–016 each extract one kind of fact. They're here (§8.2, §8.3); work-breakdown updated.
- **Spec 003 §3.8's "undefined symbol the analyzer knows is never defined"** had no definition. It is a constant-false condition (§3.2); Spec 003 §3.8 updated.
- **Spec 003 §2's test order** had no tiebreak for two declarations on one line, and its `span` row didn't say which comments are in it. Both updated (§8.1, §8.4).
- **Spec 002 §6.2 promised that a comment-only .NET test is fingerprint-keyed** through the scan. True for TRX and JUnit only: SDK sessions are keyed when written and never re-keyed. Spec 002 §6.2 updated (§9.1).
- **Spec 040 (`record`) didn't depend on 011 and 012**, though it builds the lookup (Spec 002 §6.3). Dependencies added.
- **The non-literal fingerprint diagnostic had no code.** XPD026; Spec 003 §3.1 names it.

## 17. Implementation phases

Built on `feat/spec-012-csharp-test-discovery` off `main`, one branch per phase (`phase/spec-012-csharp-test-discovery/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Spec 011 (`GitRunner`, `TempGitRepo`) must be merged into `main` before phase 3 starts.

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Discovery | `1-discovery` | §3–§6, §10 (XPD026): the Roslyn package, `CSharpParser`, `TestAttributes`, `CSharpTestDiscovery` for one file, `ClassResolver` within one file (§7.2, §7.3 steps 1–3), `FingerprintMarkers.Resolve` widened; per-file folders of `samples/discovery/`. | Attributes, framework, parameters, MSTest class, literals, markers, conflicts, preprocessor, parse errors; `TwoDisagreeingNativeMarkersAreAConflict`. | — |
| 2. Facts | `2-facts` | §8: `CSharpTestAnalyzer` with identity, span, body, suppressions, same-file `concreteClasses`; `samples/facts/` corrections. | Facts fixtures, body tokens, suppressions, span, new-side diagnostics. | 1 |
| 3. Identity scan | `3-scan` | §7 across files, §9, §10 (XPD027): `ClassResolver` across files (§7.1 merging, step 4), `CSharpIdentityScanner`, `IIdentityScanner`, `TestFiles`, `FingerprintEntry` nullable; the cross-file `samples/discovery/` folders and the §11.1 acceptance test. | Inheritance, scan, `TestFiles`, lookup and `ResultIdentities` tests, `EveryFixtureCaseGetsItsDeclaringNameFromTheScan`, the explicit benchmark. | 1 |

Phase 3 carries the most risk: the §11.1 test proves the scan's names agree with every real report Spec 002 captured. Run it first, against the phase 1 discovery, before writing the resolver's edge cases.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
