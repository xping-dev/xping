---
spec: "072"
status: on-hold
depends_on: ["001", "002", "003", "005", "011", "012", "013", "014", "015", "016", "017", "018", "020", "033", "042", "043", "080", "081", "085", "086"]
---

# Spec 072: Tree-sitter: Java

> **On hold (2026-12-03): optional.** It is optional (work-breakdown section 7) and waits on demand or a decision, not on build work (PR #138). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §6 "other languages via tree-sitter: Java annotations", §8 "tree-sitter (evaluate `TreeSitter.DotNet`)", §10 "more languages" as a paid candidate). This file says exactly what to build. Optional: built only once O1 and O2 (§19) are decided.
> Contract: the shared tree-sitter layer that Specs 073 (Python) and 074 (JS/TS) reuse (§4, §5); the Java facts of Spec 003 for JUnit 4, JUnit 5, AssertJ, Hamcrest and Mockito (§6–§11); the JVM run-name rule of Spec 002 §4.5 and its use in Spec 020's importer (§7); the Maven and Gradle re-run builders of Spec 081 §9 (§13); XP010's Maven and JUnit Platform rows (§14). Code: `Xping.Analyzers.TreeSitter` (`Parsing/`, `Tables/`, `Java/`), `JvmNames` in `Xping.Session/Identity`, the importer change in `Xping.Evidence/JUnit`, builders in `Xping.Core/Rerun`, XP010 readers in `Xping.Core/Rules`.
> One new diagnostic: XPD092 `LanguageParserUnavailable` (warning, §15). One new package, `TreeSitter.DotNet` (§4.1). No new exit code, rule, option or config key, and no `factsVersion` bump: every field used exists in Spec 003.

## 1. Summary

Xping's rules read static facts, never source (Spec 003). Today only C# writes them (Specs 012–016). This spec adds Java, the largest test ecosystem after .NET among likely early teams, and builds the parts every tree-sitter language shares, so Specs 073 and 074 add a grammar and their tables, not a second parser layer.

- **One native parser, used carefully** (§4). `TreeSitter.DotNet` parses; a thin `Parsing/` layer is the only code that touches native memory. Extractors see an immutable node view, positions already in Spec 003's UTF-16 columns. A failed native load is one diagnostic and `notAnalyzed` files, never a crash or a silent pass.
- **The same model, the same rules** (§6–§11). Java tests get the facts C# tests get: name, fingerprint, framework, body, assertions with levels, helper calls, timeouts, skips, disabled tests, mocks, constructions, value origin, class under test. Levels follow Spec 013 §7; helpers are followed one level as Spec 013 §12; unknown is absent, never guessed.
- **Names exactly as Surefire and Gradle print them** (§7). `com.acme.CartTest$WhenEmpty.addsItem`, with JUnit 5 invocations as cases. The importer reads JVM testcases with this rule, so source fingerprints join JUnit results, and re-runs can turn a result back into a filter (§13).
- **Matching by name and import, never by type** (AGENTS.md). No JDK, no Maven, no Gradle is run or read beyond the files in the diff.

Rule of thumb, as Spec 003: **a fact the analyzer isn't sure of is absent, never guessed.**

## 2. Conventions

As Spec 003 §2 and Spec 012 §2. Also:

| Term | Meaning |
|---|---|
| Shared layer | Code in `Xping.Analyzers.TreeSitter/Parsing` and `/Tables`: language-neutral, reused by Specs 073–074 (§4, §5). |
| Java layer | Code in `Xping.Analyzers.TreeSitter/Java`: this spec only. |
| Binary name | A class name as the JVM and the runners print it: package, `.`, outer class, `$` before each nested class (`com.acme.CartTest$WhenEmpty`). |
| Imports | A file's `import` declarations: single-type (`import org.junit.Test;`), on-demand (`import org.junit.*;`), single static (`import static org.junit.Assert.assertEquals;`) and static on-demand (`import static org.junit.Assert.*;`). |
| Resolves to | A simple name `N` resolves in Java's order, first step that finds it wins: (1) a type `N` declared in the file (it is the file's own, not a library's); (2) a single-type import of `p.N` (`import static p.C.N` for a member); (3) an on-demand import `p.*` (`import static p.C.*`) when exactly one of them is a package or class the tables name; two such imports that both could give `N` are ambiguous, not resolved. `p.N` written in full resolves to itself. Syntax only; no class path. |
| *(expected)* | Runner or grammar behaviour from documentation, not yet seen on a capture. The phase that captures it confirms or corrects it in the same PR. |

## 3. Whether to build it

Optional (M6). Build when **either** holds (O1):

1. At least three of the first ten active teams (pre-spec §10's bar) run JVM tests in the repository they use Xping on, or a design partner needs Java.
2. Spec 064's competitive scan or early sales show JVM teams asking, and Specs 012–016 are built and stable (Spec 065 passed the precision gate for the rules that default to `warn`).

Spec 073 and 074 start from §4–§5; whichever of 072–074 is built first builds the shared layer.

## 4. Shared layer: parsing (`Parsing/`)

### 4.1 The binding

`TreeSitter.DotNet` (MIT, netstandard2.0, native `tree-sitter` plus one native library per grammar for `win-x64`, `win-x86`, `win-arm64`, `linux-x64`, `linux-x86`, `linux-arm`, `linux-arm64`, `osx-x64`, `osx-arm64`; 1.3.0 at the time of writing). **Reason for the dependency** (AGENTS.md): tree-sitter is the parser family the pre-spec chose for non-C# languages; this package ships prebuilt natives per RID for the grammars Xping needs (Java, Python, JavaScript, TypeScript), so Xping builds no C. Referenced only by `Xping.Analyzers.TreeSitter`, which still references only Core and Session (module boundaries hold).

**Phase 1 is a gate** (§20). The package is kept only when all hold; otherwise the fallback below is built instead and this section changes:

| Check | Bar |
|---|---|
| Single-file | The self-contained single-file binary (`IncludeNativeLibrariesForSelfExtract`) loads `tree-sitter` and `tree-sitter-java` on `linux-x64`, `linux-arm64`, `win-x64` and `osx-arm64`, and in the OCI image. |
| Tool | The `Xping.Cli` dotnet tool loads them on the same four platforms. |
| Grammar | The Java grammar version is named in the package or its source, and parses §12's Java 8–25 corpus (records, sealed types, switch patterns, text blocks, unnamed variables) with no `ERROR` node. A grammar that fails a construct teams use is a fallback trigger; a rare one is a risk (§18). |
| Hostile input | §12's fuzz corpus (deep nesting, 1 MiB lines, invalid UTF-16, every byte) parses or fails cleanly, never kills the process. |
| Speed | §17's numbers. |

**Fallback**: vendor the `tree-sitter` core and the grammars' generated C at pinned tags under `native/`, compile them per RID in `ci.yml` and `release.yml` (`zig cc` cross-compiles all four RIDs from Linux; the macOS binary is signed with the apphost as today), and P/Invoke the dozen C functions `Parsing/` needs. More work, no third-party binding.

### 4.2 Packaging

- **Only the grammars Xping reads ship.** The package carries natives for every grammar it bundles. An MSBuild target in `Xping.Cli.csproj` (`XpingTreeSitterNatives`) removes every tree-sitter native asset not in an allow-list (`tree-sitter`, `tree-sitter-java`; Specs 073–074 add theirs) from publish and pack outputs. `ThePublishedOutputHoldsOnlyAllowedGrammars` checks `xping.deps.json`.
- **Self-contained binaries**: four RIDs as today (`release.yml`). Natives are bundled and self-extracted (already `IncludeNativeLibrariesForSelfExtract`). Not AOT, not trimmed (unchanged).
- **Dotnet tool**: framework-dependent, natives for every RID the package has under `runtimes/<rid>/native`.
- **OCI image**: `runtime-deps` (glibc) carries the `linux-x64`/`linux-arm64` binary unchanged.
- **Unsupported platforms** (musl, FreeBSD, a RID the package lacks): the load fails at first use; §4.6.
- **Smoke tests**: `release.yml`'s smoke step runs on a runner of each RID (`ubuntu-24.04-arm` for `linux-arm64`, `windows-latest` for `win-x64`; today two of four run) and runs `xping analyze` on a two-commit Java repository it creates. From phase 2 (Java registered) it expects the Java side `analyzed` and no XPD092 in the facts dump; phase 4 adds XP001 in the findings. Phase 1's gate is checked on a spike branch that publishes the single-file binary per RID with a throwaway entry point that parses §12's corpus; the branch isn't merged, its results are recorded in §4.1.
- **Size**: phase 1 records the binary size before and after; the budget is +5 MB per archive.

### 4.3 API

```csharp
// Xping.Analyzers.TreeSitter/Parsing. Internal to the project; extractors never see a native handle.
internal static class TreeSitterRuntime
{
    // Loads tree-sitter and the grammar once per process; thread-safe. Null when it loaded;
    // otherwise why (the exception type and message), cached: a failed load is never retried.
    public static string? Probe(Grammar grammar);
}

internal enum Grammar { Java }   // Specs 073–074 add Python, JavaScript, TypeScript, Tsx

internal static class SourceParser
{
    // text: decoded, LF line ends (Spec 011 §7.4). Never throws for any input; parse
    // failures are ParsedSource.Error. Disposes all native memory before returning.
    public static ParsedSource Parse(Grammar grammar, string text, CancellationToken ct);
}

// Root: the recovered tree for no error and for Syntax (readers that only need names use it, §6.3, §11.5);
// null for TooDeep and Native.
internal sealed record ParsedSource(SyntaxNode? Root, ParseError? Error);
internal enum ParseError { Syntax, TooDeep, Native }

// Immutable managed copy of the tree: no native pointer survives Parse.
internal sealed class SyntaxNode
{
    public string Kind { get; }                       // the grammar's node type ("method_declaration")
    public string? Field { get; }                     // the field name in its parent ("body"), if any
    public bool IsNamed { get; }
    public Span Span { get; }                         // Spec 003 §2: 1-based, UTF-16 columns, exclusive end
    public int Start { get; } public int End { get; } // UTF-16 offsets into the text
    public SyntaxNode? Parent { get; }
    public IReadOnlyList<SyntaxNode> Children { get; }
    public string Text(string source);                // source[Start..End]
}
```

- **Copy, then free.** `Parse` walks the native tree once, iteratively (no recursion, so depth never overflows the managed stack), copies it into `SyntaxNode`s and deletes the native tree and parser before returning. One `TSParser` per call: parsers are not thread-safe, and the callers run files in parallel (Spec 003 §4, Spec 012 §9.5).
- **UTF-16 positions.** The text is passed to tree-sitter as UTF-16 when the binding allows (byte offsets ÷ 2 are UTF-16 code units), else as UTF-8 with a byte-to-UTF-16 offset map built once per text. Columns count UTF-16 code units from the line start (Spec 003 §2); phase 1 picks the path and `PositionsAreUtf16CodeUnits` pins it (a line with `é`, `𝄞` and a tab).
- **Errors.** A tree with any `ERROR` or `MISSING` node is `Syntax`: the side is `notAnalyzed`/`parseError` with XPD008, in facts and scan alike, as Spec 012 §3.1 decides for C# (a recovered tree can put a method in the wrong class). Nesting deeper than **1 000** levels is `TooDeep` (also `parseError`). A native failure that returns no tree is `Native` (`analyzerFailed`). A `Syntax` result keeps its recovered `Root` for the two readers that only need class names (the scan's blockers, §6.3; declared types, §11.5); with no `Root` the scan lists the file in `Unparsed` with no blockers, and the declared-type reader throws, so Spec 018 §5.2 marks the side unread (XPD031, `Complete: false`, flags `null`). No parse timeout: limits are counts, never time (Spec 018), and the file is already capped at 1 MiB (Spec 011 §7.3).
- **Comments.** Every comment node is kept in the tree with its span, so marker, suppression and commented-out-test readers (§5.3) need no second pass.

### 4.4 Determinism

The grammar is pinned by the package version (or the vendored tag). A grammar upgrade is a code change: it must keep every golden of §12 byte for byte, or change them in the same PR with the reason. The same text and grammar give the same tree; nothing else is read.

### 4.5 Safety

Source is hostile input (Spec 012; Spec 027 §16's untrusted clones). Tree-sitter is fuzzed upstream (OSS-Fuzz); §12's corpus runs in CI. Native code runs only inside `Parse`, on a text already capped at 1 MiB. Nothing is executed, loaded or fetched.

### 4.6 A missing parser

`TreeSitterRuntime.Probe` runs once per run, before the first file of the language. When it fails:

- every side of every file of that language is `notAnalyzed`/`analyzerFailed` with XPD008 (Spec 003 §3.1): rules stay quiet on them, the matcher doesn't read them as deleted;
- the identity scan gives no entries for that language (its results stay FQN-keyed) and the declared-type reader reports `Complete: false` (Spec 018 §5.2: flags `null`, never `false`);
- one **XPD092** per run and language says why and what to do (§15).

`IStaticAnalyzer.Languages` stays `["java"]` either way: a language that disappears when the native load fails would turn Java tests into `Production` files (Spec 011 §6.2) and hide them.

## 5. Shared layer: language plug-in

### 5.1 What a language provides

Each tree-sitter language implements the interfaces the C# analyzer implements, each in its own class, sharing one per-language discovery step:

| Interface | Spec | Java class |
|---|---|---|
| `IStaticAnalyzer` | 003 §4 | `JavaTestAnalyzer` |
| `IIdentityScanner` | 012 §9.3 | `JavaIdentityScanner` |
| `IDeclaredTypeReader` | 018 §5.2 | `JavaDeclaredTypeReader` |
| `IFingerprintMarkerReader` | 033 §4.2 | `JavaFingerprintMarkerReader` |
| `IFingerprintWriter` | 042 §12.1 | `JavaFingerprintWriter` (§8.4) |

`TreeSitterTestAnalyzer` (today a stub) becomes a router: `Languages` is the union of the registered languages; it dispatches each `SourceFilePair` by `Language`. The CLI registers it like the C# analyzer, plus each language's scanner, reader and writer.

### 5.2 Tables (`Tables/`)

Java's assertion, timeout, skip and mock tables are embedded JSON in Spec 013 §5's format (and Spec 014 §4, 015 §4, 016 §4's for the others): rows, roles, qualifiers, levels, matcher IDs, the same validation. The **model and validator** move to `Xping.Core/Facts/Tables` (pure data, no Roslyn) when this spec is built, if Spec 013 left them in `Xping.Analyzers.CSharp`; each analyzer keeps its own matching code, since argument classes and call shapes are per language. One test, `EveryTableOfEveryLanguageValidates`, loads them all.

Java's argument classes (Spec 013 §5.3's role, Java's literals):

| Class | Argument |
|---|---|
| `int` | An integer literal (decimal, hex, octal, binary; `_`; `L`/`l`), optional `-` |
| `real` | A floating literal (`1.0`, `1e3`, `1f`, `1d`, hex float), optional `-` |
| `string` | A string literal or text block |
| `char` | A character literal |
| `true`, `false`, `null` | The keyword |
| `lambda` | A lambda or a method reference (`Foo::bar`) |
| `classLiteral` | `T.class` |
| `duration` | `Duration.<factory>(…)` |
| `timeUnit` | `TimeUnit.X`, `ChronoUnit.X`, or a bare `X` statically imported from either |
| `matcher` | A call that resolves to a Hamcrest matcher factory (§9.4) |
| `times` | A call that resolves to a Mockito verification mode (`times`, `never`, `atLeast`, `atLeastOnce`, `atMost`, `only`, `timeout`, `after`) |
| `creation` | Any other `new` |
| `other` | Anything else |

Java has no named arguments; overloads are told apart by count and class only. More than one matching row is unrecognized (Spec 013 §5.3).

### 5.3 Comments, markers and suppressions

One shared reader, `CommentBlocks`, gives each declaration its **attached block**: the comments directly above it, with only other comments and annotations (decorators in Python) between, no blank line and no code (Spec 002 §6.2's placement). `FingerprintMarkers.ParseComment` and `InlineSuppressions.Parse` read line comments in it (`//` for Java and JS/TS, `#` for Python); block and doc comments are never markers but don't break the block. Suppressions inside a body are the line comments in its span (Spec 003 §7). Commented-out tests (§10.5) use the same runs.

### 5.4 Shared helpers

`TokenWriter` (body tokens with locals as `$`, Spec 003 §6.1, from a language's list of local-declaring nodes), `TextCollapse` (Spec 003 §2's `text`), `SpanOrder` (Spec 003 §2), and the span copy from `SyntaxNode`. Everything else is per language.

## 6. Java: test methods

### 6.1 What is a test

A **test declaration** is a method declaration with a **test annotation** (§6.2), in a class or enum, or (JUnit 5 only: JUnit 4 never looks in interfaces) a default method of an interface; not in an anonymous or local class. Annotation names are matched after dropping a qualifier only when the qualifier is the package the table names (`@org.junit.jupiter.api.Test`); otherwise by §2's *resolves to*.

### 6.2 Test annotations and framework

| Annotation | Resolves to | `framework` | Parameterized |
|---|---|---|---|
| `Test` | `org.junit.jupiter.api` | `junit5` | no |
| `RepeatedTest`, `TestFactory`, `TestTemplate` | `org.junit.jupiter.api` | `junit5` | yes |
| `ParameterizedTest` | `org.junit.jupiter.params` | `junit5` | yes |
| `Test` | `org.junit` | `junit4` | when its class (or an enclosing one) has `@RunWith(Parameterized.class)` or `@RunWith(JUnitParamsRunner.class)` with a `@Parameters` on the method |
| `Theory` | `org.junit.experimental.theories` | `junit4` | no (runners report one result per theory) |

A `@Test` that resolves to neither package (none imported, or both on demand) is not a test. TestNG, Spock and custom meta-annotations (`@IntegrationTest` carrying `@Test`) are not read (§16).

**Not run, so not live** (JUnit 5 skips these silently):

- a `junit5` test method that is `private` or `static`, or a `@Test`/`@RepeatedTest`/`@ParameterizedTest` that doesn't return `void`;
- a `junit5` test in a non-static inner class that, or whose enclosing inner classes, lacks `@Nested`.

Such a method is not a test; when the old side had it live with the same `name`, it is `disabled { how: attributeRemoved }` (Spec 003 §3.8, as MSTest's lost `[TestClass]`, Spec 015 §10.4). JUnit 4 fails a non-public test loudly, so visibility doesn't matter there.

### 6.3 Classes and inheritance

As Spec 012 §7, with Java's rules:

- **Concrete classes**: a test declared in class or interface `D` runs on each non-abstract class `C` that is `D` or extends or implements it, directly or through others. A class that declares a method with the test's name drops the inherited test (an override without `@Test` isn't a test in JUnit 5, and the run name could mean either).
- **Resolving a supertype name**, syntax only, first step with candidates decides, two candidates are ambiguous (not followed): (1) a type nested in the class's enclosing types, innermost first; (2) a type declared in the same file; (3) a single-type import; (4) a type in the same package (any scanned file with the same `package`); (5) on-demand imports. A qualified name is looked up whole (`com.acme.BaseTest`). Not found: not followed (the base is in a library), so the derived class gets no entries for inherited tests (Spec 002 §13: coarse, never mixed).
- Files with syntax errors contribute their class names as blockers (Spec 012 §7.3).
- `concreteClasses` (Spec 003 §3.2): same-file concrete classes only, found at steps 1–2.

Java generics are erased: runners print raw class names, so there is no arity and no closed form.

## 7. Names (Spec 002 §4.5)

### 7.1 From source (`JvmNames.Build`)

The run name is the class's binary name (§2), `.`, the method name: `com.acme.CartTest$WhenEmpty.addsItem`. No package: no prefix. A test's `name` is its declaring class's run name; each concrete class gives the run name with its own binary name.

### 7.2 From results (`JvmNames.FromResult`)

`Xping.Session/Identity/JvmNames` (pure, netstandard2.0). Input: `classname` and `name`, trimmed. Output: Spec 002's `ResultName(RunName, MethodRecovered)` and a case ID or none:

| `name` | Writer | Method | Case ID |
|---|---|---|---|
| `addsItem` | Surefire, JUnit 4 and 5 | `addsItem` | — |
| `addsItem()` | Gradle, JUnit 5 legacy names *(expected)* | `addsItem` | — |
| `add(int, int)[1]`, `sums(int[])[2]`, `repeated()[3]`, `factory()[2][1]` | JUnit 5 invocations (parameterized, repeated, dynamic), both writers | `add` | `[1]`, `[3]`, `[2][1]` |
| `add[0]`, `add[0: 1+2]` | JUnit 4 `Parameterized` | `add` | `[0]`, `[0: 1+2]` |
| anything else (`adds an item`, `[1] 1, 2`, `t(TestInfo)` without an invocation, `Add(1,2)`) | a display name (`@DisplayName`, a phrased reporter, Kotlin backticks), Gradle's name of a test with injected parameters, a converted NUnit case | not recovered: the whole name, whitespace collapsed | — |

Grammar, whole name: a Java identifier (letters, digits, `_`, `$`, not starting with a digit), then one of: nothing; `()`; a **type list** in parentheses followed by an invocation; an invocation alone. A type list is empty or comma-and-space-separated types, each a dotted identifier with optional `<…>` (balanced), any number of `[]` and an optional `...`: types only, so values (`Add(1,2)`, `"a"`) never parse as one. An invocation starts at the first `[` after the identifier or the `)` and runs to the end of the name, which must be `]`; inner brackets are not balanced or split (`add[0: [1, 2]]` is case `[0: [1, 2]]`). A type list without an invocation (`t(TestInfo)`) is not recovered: no other JVM writer prints one, and a .NET converter's `Add(Red)` would otherwise lose its case. The case ID is the invocation text verbatim, `caseIdSource: displayName`. The run name is `classname + "." + method`, or `classname + "." + name` when not recovered.

**Index case IDs.** A JUnit 5 invocation is reported by position, not value, so reordering a `@ValueSource` moves history between cases of one method. Accepted (§18): the method's key is stable, cases are per run only as far as the writer allows, and Spec 002 §7's run-level pass still guards collisions.

### 7.3 Which testcases are JVM (Spec 020 §5.1)

A `testcase` outside a .NET suite is read with §7.2 when all hold:

1. its `classname` is a binary name: dot-separated Java identifiers, `$` allowed, no whitespace, `/`, `\` or `-`;
2. its leaf suite's `name` equals the `classname` or the part of it before the first `$` *(expected: Surefire writes one suite per class; nested classes may share the outer's suite)*;
3. it has no `file` attribute (neither Surefire nor Gradle writes one; pytest and jest-junit may).

Otherwise it stays Spec 020 §5.1 step 4's whole name, until its language's spec lands. In `ResultIdentities.Builder` a JVM testcase gets `parseCase` from §7.2 (not Spec 002 §5.1) and the fingerprint lookup, so `fp:` keys and `fullyQualifiedName`/`concreteClass` work as in .NET. Kotlin and Scala results on the JVM get the same names; their tests have no source entries until a spec reads them (§16).

The importer applies .NET rules first, then JS (Spec 074 §7.4: a root `testsuites` name only jest-junit, Vitest and mocha-junit-reporter print, so a root-level Vitest report reaches this rule only when its root is renamed), then JVM. Spec 073 adds its detector after JVM's. Detection is ordered, first match wins: the JVM rule is read only for testcases the .NET and JS rules didn't take, so it may accept a JS report on its own (a root-level Vitest report does). `TheDetectorsAreDisjoint` runs every fixture through the ordered detection and checks that each is taken by its own writer's rule (no earlier rule takes a fixture that belongs to a later writer), except named, pinned fixtures whose outcome a spec states (Spec 074 §7.4's renamed-root Vitest report, taken by this rule). JVM keys start fresh once when this lands (Spec 020 §17).

### 7.4 Member name (Spec 017 §4.2 step 4)

The method: the part of `name` after its last `.`. Facts names come from source (§7.1), so they always end in an identifier after the class's binary name. A run name read from a result splits at §7.2's own boundary (the `classname`, then the rest), never at the last `.`, since a display name may hold dots. Spec 030's short name follows it.

## 8. Fingerprints (Spec 002 §6)

### 8.1 Native marker

An annotation whose simple name (after dropping any qualifier) is `TestFingerprint` or `XpingFingerprint`, matched by name like `FingerprintAttributes.IsMatch` (Spec 002 §6.2). Its value: the single element `@TestFingerprint("…")` or `@TestFingerprint(value = "…")`, a plain string literal or text block, decoded (§9.6). Anything else (a constant, a concatenation) gives no value and XPD026 (Spec 012 §6.4). Xping ships no Java annotation (no SDK, AGENTS.md); a team that wants one declares it (O5). Docs give the five lines.

### 8.2 Comment marker

`// xping:fp <value>` in the attached block (§5.3). Annotations may sit between it and the method.

### 8.3 Resolution and diagnostics

`FingerprintMarkers.Resolve` (Spec 002 §6.2), XPD007 on conflict, XPD026 on a non-literal native marker, exactly as Spec 012 §6.3–§6.4.

### 8.4 Writer (Spec 042)

`JavaFingerprintWriter` writes the comment marker only, directly above the test's first annotation, with the line's indentation and the file's line ends. `FindAttributeClasses` returns none: Xping never writes a Java annotation class (O5). A test that already has a native or comment marker is left alone (Spec 042's rules otherwise).

## 9. Java: assertions (Spec 013)

### 9.1 Where

The test's body, its lambdas, anonymous classes' and local classes' methods declared in it; same-file helpers one level (§9.7). Not `@BeforeEach`, `@Before`, `@BeforeAll`, `@AfterEach`, constructors, rules or extensions (Spec 013 §3's reason).

### 9.2 Order

Spec 013 §4.1, with Java's steps: (1) a call to a lambda held in a local: nothing; (2) a same-file helper (§9.7); (3) a row of a library in play; (4) a library's entry point with no or several rows: unrecognized; (5) a helper name: `helperCalls`; (6) nothing. Plus the try–fail–catch idiom (§9.5).

### 9.3 Libraries in play

A library is in play in a file when an import resolves one of its classes or members (§2), it is called fully qualified, or (AssertJ) the test's class implements `WithAssertions`. **No framework gate**: every library here fails a test by throwing an `AssertionError` (or an `Error` subclass) that both JUnit versions report, so a JUnit 4 `Assert` call in a JUnit 5 test counts. An unqualified `assertThat` (or `then`, `assertEquals`, …) is resolved through the file's static imports (§2's order). When several imported classes declare the name, Java picks by overload, and so does Xping, by arity: one argument is AssertJ's (or Truth's, when Truth's import is the one-argument candidate: unrecognized); `(actual, matcher)` and `(reason, actual, matcher)` are Hamcrest's rows, whether through `MatcherAssert` or JUnit 4's `Assert.assertThat`; `(String, boolean)` is `MatcherAssert`'s condition. Two candidates of the same arity (AssertJ and Truth both on demand) are no library: unrecognized when either is a library in play, never a helper call.

### 9.4 Tables

One file per library; content to cover, as Spec 013 §6 lists for C#. Levels follow Spec 013 §7 (negative checks `shape`, `Exception`/`Throwable` throws `shape`, not-empty one check, at-least-once one check).

| Library (`matcher` prefix) | Entry points | Rows (level) |
|---|---|---|
| JUnit 5 (`junit5`) | `org.junit.jupiter.api.Assertions` | `assertEquals`/`assertArrayEquals`/`assertIterableEquals`/`assertLinesMatch` (exact; `(tolerance)` with a third `int` or `real` delta, or an `other` one when the first two arguments aren't both `string`, `char`, `true`/`false` or `null` literals: bounded, `tolerance`; a third `string` or `lambda` is the message; an `other` third argument that could be either matches both rows, so unrecognized). **A constant delta of 0** (`0`, `0.0`, `0d`, `0f`) is exact with no parameter: it is JUnit 4's only exact comparison of doubles, the twin of `assertEquals(Object, Object)`., `assertNotEquals` (shape), `assertTrue`/`assertFalse` (condition, Spec 013 §9), `assertNull` (exact), `assertNotNull` (shape), `assertSame` (exact), `assertNotSame` (shape), `assertInstanceOf` (shape, expected the class), `assertThrows`/`assertThrowsExactly` (throws, exact unless `Exception.class`/`Throwable.class`), `assertDoesNotThrow` (shape, throws), `fail` (exact, no subject), `assertAll` (container), `assertTimeout`/`assertTimeoutPreemptively` (container; a timeout, §10.1). Message: a trailing `string` or `lambda` (`Supplier<String>`). |
| JUnit 4 (`junit4`) | `org.junit.Assert` | As JUnit 5 where the member exists; message first (`assertEquals(String, Object, Object)` told apart from the `double` delta row by class); `assertThat(actual, matcher)` → Hamcrest's rows; `@Test(expected = X.class)` (throws, span the annotation's element); `ExpectedException` rule `thrown.expect(X.class)` (throws; `expectMessage` ignored). |
| Hamcrest (`hamcrest`) | `org.hamcrest.MatcherAssert.assertThat`, JUnit 4's | Matcher sub-table (Spec 013 §6.3's constraint shape): `equalTo`, `is(x)` with a value (exact; `is(m)` with a `matcher` argument is `m`'s row, a pass-through, so `is(notNullValue())` is shape), `nullValue` (exact), `notNullValue`, `not(…)` (shape), `hasSize(n)`, `empty`, `emptyIterable` (count, exact), `greaterThan`, `greaterThanOrEqualTo`, `lessThan`, `lessThanOrEqualTo` (bounded, bound), `closeTo(x, t)` (bounded, `tolerance`), `containsString`, `startsWith`, `endsWith`, `hasItem`, `hasItems`, `hasEntry`, `hasKey`, `matchesPattern`, `equalToIgnoringCase` (bounded), `contains`, `containsInAnyOrder`, `arrayContaining` (exact), `instanceOf`, `any` (shape), `allOf`, `anyOf` (unrecognized), `assertThat(String, boolean)` (condition). |
| AssertJ (`assertj`) | `org.assertj.core.api.Assertions`, `BDDAssertions` (`then`), `SoftAssertions` (`softly.assertThat`, `assertSoftly(softly -> …)`: container), `WithAssertions` | A chain `assertThat(x).a(…).b(…)`: each link one assertion on `x` (Spec 013 §13's fluent span). `isEqualTo`, `isSameAs`, `isNull`, `isEmpty`, `hasSize`, `containsExactly`, `containsExactlyInAnyOrder`, `containsOnly`, `isBlank`, `usingRecursiveComparison().isEqualTo` (exact); `…ignoringFields(…)`/`ignoringExpectedNullFields` before `isEqualTo` (bounded, `(partial)` qualifier, as Spec 013's `lambdaCalls`); `isNotEqualTo`, `isNotNull`, `isNotEmpty`, `isNotBlank`, `isInstanceOf`, `doesNotContain`, every `isNot…` (shape); `isTrue`/`isFalse` (condition); `isGreaterThan`, `isGreaterThanOrEqualTo`, `isLessThan`, `isLessThanOrEqualTo`, `isBetween`, `isPositive` (lower bound 0, strict), `isNotNegative`, `isNegative`, `hasSizeGreaterThan`, `hasSizeLessThan` (bounded, bounds); `isCloseTo(x, within(t))`/`offset(t)` (bounded, `tolerance`), `isCloseTo(x, withPercentage(p))` (bounded, `(percentage)`, no parameter); `contains`, `containsAnyOf`, `startsWith`, `endsWith`, `matches`, `containsIgnoringCase`, `isEqualToIgnoringCase`, `hasFieldOrPropertyWithValue` (bounded); `satisfies(…)`/`allSatisfy(…)` (container, `allSatisfy` per element). `as(…)`, `describedAs(…)`, `withFailMessage(…)`, `overridingErrorMessage(…)` are ignored links. `extracting(…)`, `element(n)`, `first()`, `last()` change the subject: the links after them are recognized with no `subject`. `assertThatThrownBy(c)` (throws; `.isInstanceOf(T.class)`/`isExactlyInstanceOf` exact, else shape), `assertThatExceptionOfType(T.class).isThrownBy(c)` and `assertThatIllegalArgumentException()…` (throws, exact), `assertThatCode(c).doesNotThrowAnyException()` and `assertThatNoException()` (shape), `fail` (exact). |
| Mockito (`mockito`) | `org.mockito.Mockito.verify`, `BDDMockito.then(m).should(…)`, `verifyNoInteractions`, `verifyNoMoreInteractions` | Aspect `calls`, root `<mock>.<member>` (Spec 003 §3.3): `verify(m).x()` = `times(1)` (exact, `exactCount` 1), `times(n)` (exact), `never()` (exact, 0), `atLeast(n)` (bounded, `minCount`; 1: shape), `atLeastOnce()` (shape, `minCount` 1), `atMost(n)` (bounded, `maxCount`), `only()` (exact, 1); `timeout(ms)`/`after(ms)` wrapping a mode take the inner mode's level and add a timeout (§10.1). `verifyNoInteractions(m)` (exact, root `m`, `exactCount` 0); `verifyNoMoreInteractions(m)` (exact, root `m`). |

**Every throws row** in every table (`assertThrows`, `@Test(expected)`, `thrown.expect`, `assertThatThrownBy(…).isInstanceOf`, `assertThatExceptionOfType`, try–fail–catch) is exact for a named type and shape for `Exception` or `Throwable` (Spec 013 §7.2 rule 2); `assertThatIllegalArgumentException()` and its siblings name their type.

Libraries without rows (unrecognized when called): Truth (`com.google.common.truth`), JSONAssert, XMLUnit, REST Assured, Awaitility's `untilAsserted` (container; its timeout is §10.1). By demand they get rows.

Count folding (Spec 003 §12, Spec 013 §8.2 for Java): `.size()`, `.length` (array field), `.length()`, `.count()` fold into their receiver with aspect `count`; `isEmpty()` in a condition is a count check (`assertTrue(xs.isEmpty())` exact `0`, `assertFalse(…)` shape).

Conditions (Spec 013 §9) for Java: `==`, `!=`, `<`, `<=`, `>`, `>=`, `instanceof` (shape, expected the type), `a.equals(b)`, `Objects.equals(a, b)`, `Arrays.equals(a, b)` (exact), `a.contains(b)`, `a.startsWith(b)`, `a.endsWith(b)`, `a.matches(b)` (bounded), `isEmpty()` (above), `&&`, `||`, `!` as there.

### 9.5 Try–fail–catch

The JUnit 4 idiom `try { act(); fail(…); } catch (T e) { … }`, where `fail` is the last statement of the `try` block and the `catch` doesn't rethrow, is one assertion: aspect `throws`, root the last statement before `fail` (an expression statement's expression; a local declaration's initializer: `Cart c = new Cart(-1);` gives `new Cart(-1)`), level exact (`shape` when a caught type is `Exception` or `Throwable`, Spec 013 §7.2 rule 2), matcher `<library>:fail(tryCatch)`, span the `try` statement. The `fail` call is not counted again. When a caught type is `AssertionError`, `Error` or `Throwable` (or `AssertionFailedError` for JUnit 5's and AssertJ's `fail`, which throw it), the `catch` also catches `fail`'s own error and the test can't fail: the assertion is `swallowed` (§9.8), a weakening for XP001 like any other swallowed one.

### 9.6 Subjects, constants and expected values

As Spec 013 §8 and §10 and Spec 003 §3.3: roots normalized with `this.` dropped. **Constants** (Spec 013 §7.3): literals, `null`, class literals, operators over constants, a local that is `final` or effectively final (never assigned again, no `++`/`--`) with a constant initializer, and a `static final` field of a same-file class with one. **Numbers**: the suffix (`L`, `f`, `d`) and `_` are dropped and **octal** (`010`) and hex floats are converted to decimal by the analyzer before `ExpectedValues.Number` (which would read `010` as ten). **Strings**: Java escapes (including octal `\7`, `\s`, and `\uXXXX` processed first, as `javac` does) decoded; a text block decoded by JLS §3.10.6 (incidental indentation stripped, trailing spaces removed, then escapes); a `+` chain of string literals is one literal. A char literal is `ExpectedValues.Char`.

**`expected.resolved`** is written (Spec 003 §3.3) through §10.2's same-file lookup: Java has one, unlike Spec 085 §5.2's assumption about tree-sitter analyzers (§21).

### 9.7 Helpers and helper calls

Same-file helpers as Spec 013 §12.1: `m(…)`, `this.m(…)`, `super.m(…)` to a method of the test's class, its enclosing classes or its same-file supertypes; `T.m(…)` to a static method of a same-file class `T`; filtered by argument count (varargs allowed). One candidate: followed once per call site with substitution (Spec 013 §12.2). Several holding an assertion: a `helperCalls` entry.

Helper names (Spec 013 §12.3 for Java's camelCase): a call to a method not declared in this file whose name starts with `assert`, `verify`, `expect`, `check`, `ensure` or `should`, followed by an uppercase letter, a digit, `_` or the end (`assertRefund`, `verifyAll`, `shouldBeValid`; not `checkout`). Calls a library row takes are never helper calls.

### 9.8 Site

`inLoop`: inside `for`, enhanced `for`, `while`, `do`, or a lambda passed to `forEach`. `swallowed` (Spec 013 §11.3): inside a `try` whose `catch` catches a supertype of what that assertion throws and doesn't rethrow: `AssertionError`, `Error` or `Throwable` for every library; `AssertionFailedError` too for JUnit 5's `Assertions` and AssertJ (they throw it when opentest4j is present, the usual case *(expected)*). A narrower type (`ComparisonFailure`, `MockitoAssertionError`, `MultipleFailuresError`) catches only some failures: not swallowed. `catch (Exception e)` doesn't swallow an assertion: `AssertionError` isn't an `Exception`.

## 10. Java: timeouts, skips, disabled tests (Specs 014, 015)

### 10.1 Timeouts

| `source` | Pattern | Value |
|---|---|---|
| `frameworkAttribute` | JUnit 4 `@Test(timeout = n)` | `n` ms; `0`: `infinite` (JUnit 4's "no timeout") |
| `frameworkAttribute` | JUnit 5 `@Timeout(n)`, `@Timeout(value = n, unit = U)` on the method, else the nearest of the declaring class, its superclasses resolved in the same file (§6.3 steps 1–2; `@Timeout` is `@Inherited`), and, for a `@Nested` class, its enclosing classes outward (JUnit applies class-level `@Timeout` to nested classes) | `n` in `U` (default seconds); `n ≤ 0`: `unresolved` (JUnit 5 rejects it) |
| `frameworkAttribute` | JUnit 4 `@Rule`/`@ClassRule` field of type `Timeout` in the declaring class or a superclass resolved in the same file (JUnit 4 collects rule fields up the chain): `new Timeout(n)` (ms), `new Timeout(n, U)`, `Timeout.millis(n)`, `Timeout.seconds(n)`; `Timeout.builder()…` | as written; the builder: `unresolved` |
| `elapsedAssertion` | `assertTimeout(d, …)`, `assertTimeoutPreemptively(d, …)` | `d` |
| `wait` | `f.get(n, U)` (a `Future`), `latch.await(n, U)`, `executor.awaitTermination(n, U)`, `t.join(ms)`, `cf.orTimeout(n, U)` | `n` in `U` |
| `polling` | Awaitility `await().atMost(n, U)`, `atMost(d)`, `.timeout(d)`; `forever()` | `infinite` for `forever()` |
| `polling` | Mockito `timeout(ms)`, `after(ms)` in `verify` | ms |

Units: `TimeUnit.NANOSECONDS` … `DAYS`, `ChronoUnit` equivalents, and `Duration.ofNanos/ofMillis/ofSeconds/ofMinutes/ofHours/ofDays(n)` and `Duration.of(n, ChronoUnit.X)`, folded by Spec 014 §5.1's arithmetic (integer `/` truncates, as Java does) and written by its §5.4 (sub-millisecond values stay fractional: `Duration.ofNanos(500)` → `0.0005`). A receiver's type is never known: a `get(n, U)` or `await(n, U)` with a `TimeUnit` second argument counts by shape alone, a `join` only with one `int`/`long` argument.

### 10.2 Values and names

Spec 014 §5's fold with Java's names (§9.6's constants): a local, then a field of the test's class and its same-file enclosing classes and supertypes, then a `T.N` with `T` declared in this file; the 8-name and cycle limits. Parameterized-test parameters are `unresolved`. A name the lookup can't fold is `unresolved`.

### 10.3 Skips

| `how` | Pattern | `conditional` | `reason` |
|---|---|---|---|
| `attribute` | `@Disabled` (JUnit 5) or `@Ignore` (JUnit 4), on the method, the declaring class, or (JUnit 5) an enclosing class of a `@Nested` declaring class | — | the value |
| `attribute` | On the method or a class as the row above: `@DisabledIf…`, `@EnabledIf…`, `@DisabledOn…`, `@EnabledOn…`, `@DisabledFor…`, `@EnabledFor…`, `@DisabledIfEnvironmentVariable`, `@EnabledIfSystemProperty` and their siblings in `org.junit.jupiter.api.condition` | yes | `disabledReason` |
| `runtime` | `Assumptions.assumeTrue/assumeFalse` (JUnit 5), `Assume.assumeTrue/assumeFalse/assumeNotNull/assumeThat/assumeNoException` (JUnit 4), AssertJ `Assumptions.assumeThat(…)…` | yes | the message argument when a string literal |
| `runtime` | `Assumptions.abort(…)`, `throw new TestAbortedException(…)`, `throw new AssumptionViolatedException(…)` | when under an `if` | the message |

`assumingThat(c, …)` runs its block conditionally and is not a skip. No `explicit`, `inconclusive` or case skip exists in JUnit. One skip per test as Spec 015 §8.

### 10.4 Disabled tests (Spec 003 §3.8)

- `commentedOut`: §10.5.
- `attributeRemoved`: the method is still there without a test annotation, or §6.2 makes it not run (`private`, `static`, non-`void`, a lost `@Nested`), and the old side had it live with the same `name`.
- `preprocessor`: never (Java has none).

### 10.5 Commented out

Spec 015 §10.2's algorithm with Java's syntax: runs of `//` lines and `/* … */` comments that aren't documentation (`/**`, or a run of `///` lines: Java 23's Markdown doc comments), outside every member; read only when the text holds `@Test`, `@ParameterizedTest`, `@RepeatedTest`, `@TestFactory`, `@TestTemplate` or `@Theory`. An attempt starts at a line beginning with `@`, a modifier, `void`, `class`, `interface`, `enum` or `record`, and parses one member wrapped as `class _ { … }`; kept when the tree has no `ERROR` node and the member is a test by §6.2 (imports of the file apply). A commented class gives one disabled test per test in it.

## 11. Java: mocks, constructions, value origin, class under test (Spec 016)

### 11.1 Mocks

| Form | Fact |
|---|---|
| `mock(T.class)`, `Mockito.mock(T.class)`, `mock(T.class, "name")` held in a local or field | `mock { library: mockito, type: T }` |
| `T x = mock();`, `spy()` with no class argument (Mockito 4.10+): the type is the declared local or field type | as above; no fact when the declaration is `var` (the type is unknown) |
| `@Mock T x;` field or parameter (with `MockitoExtension`, `MockitoJUnitRunner`, `MockitoAnnotations.openMocks` or none: the annotation is enough) | mock held in member or parameter (Spec 016 §5.3) |
| `spy(obj)`, `spy(T.class)`, `@Spy T x`; `mock(T.class, CALLS_REAL_METHODS)`, `withSettings().defaultAnswer(CALLS_REAL_METHODS)` | `partial: true` |

`type` as written, generic arguments kept, package dropped (Spec 003 §3.4).

### 11.2 Setups

`when(m.x(…)).thenReturn(v)`, `.thenReturn(v1, v2…)` (returns many), `.thenAnswer(…)` (configures a return, `returns` absent); `doReturn(v).when(m).x(…)`; BDDMockito `given(m.x(…)).willReturn(v)`. Member `x`, member path as Spec 016 §6.2. `thenThrow`, `doThrow`, `doNothing`, `doAnswer` don't configure a return (Spec 016 §8.2). `thenCallRealMethod()` and `doCallRealMethod()` are not setups; they make the mock `partial` (as Moq's `CallBase`). "Any" matchers for Spec 016 §8.2's partial rule: `any()`, `any(T.class)`, `anyInt()` and the other `any*()`, `isA(…)`.

### 11.3 Constructions

`new T(…)` (`via: new`); `@InjectMocks T x;` (`via: factory`: Mockito builds the real class); `declared` as Spec 016 §7.3 with Java's names (`sut`, `subject`, `systemUnderTest`, `underTest`, `cut`; ignoring case), unless the declared type is an interface name the file declares, or the initializer is a mock.

### 11.4 Value origin and class under test

Spec 016 §8's trace with Java's rows: a Mockito mock **is** its handle (no `.Object`), so a name holding a mock is `handle(m)` and `m.x()` with a setup on `x` is `mockReturn(m)`; `var` and explicit locals as there; enhanced `for`, pattern (`instanceof T t`) and record-pattern variables as Spec 016's `foreach` and pattern rows. Class under test and acting calls as Spec 016 §9, with Java's test class suffixes (`Test`, `Tests`, `IT`, `TestCase`). `actedOn` is written (Spec 003 §3.5), so XP004's "real replaced by mock" works for Java. Type matching is `TypeNames.Matches`, unchanged: Java's `FooImpl` doesn't match `Foo` (§18).

### 11.5 Declared types (Spec 018 §5.2)

`JavaDeclaredTypeReader`: the simple name of every `class`, `interface`, `record` and nested one; not `enum` or `@interface` (Spec 018 leaves enums out). A file with syntax errors is still read (only names matter).

## 12. Fixtures

| Path | Content |
|---|---|
| `samples/java/discovery/` | Cases with `old.java`/`new.java` and expected `facts.json`, as Spec 012 §11.2: JUnit 4 and 5 tests, `@Nested`, a lost `@Nested`, `private`/`static`/non-`void` tests, abstract bases and interfaces with same-file subclasses, overloads, an ambiguous `@Test` import, fingerprints (annotation, comment, both, conflict, non-literal), suppressions, commented-out tests (line, block, a whole class, prose), parse errors. |
| `samples/java/assertions/`, `timeouts/`, `skips/`, `mocks/` | One case per row family of §9–§11, as Specs 013–016's case folders, with the C# fixture's twin where one exists (the Q9 and Q17 fixtures in Java: `assertEquals(42.50, fee, 0)` → `assertTrue(fee > 0)`, `hasSize(3)` → `isNotEmpty()`, `assertThrows(IllegalStateException.class, …)` → `assertThrows(Exception.class, …)`, `isCloseTo(x, within(0.001))` → `within(0.5)`, a moved helper, a swallowed `catch (AssertionError e)` and a harmless `catch (Exception e)`). |
| `samples/facts/java-weakened/` | Spec 003 §9's non-C# review for Java: AssertJ chain hollowed, `@Disabled("flaky")`, `@Timeout(1)` → `@Timeout(10)`, a `FeeCalculator` replaced by `mock(FeeCalculator.class)` with the asserted value traced to its `thenReturn`. Read by Specs 028–031. |
| `samples/identity/java/` | Spec 002 §10's form: a small Maven and Gradle project's sources (JUnit 4 and 5: plain, nested, inherited, parameterized (an array parameter too), repeated, dynamic, `@DisplayName`, injected parameter, `Parameterized` with and without `name`) and **captured** reports: Surefire 3.x (JUnit 4, JUnit 5) and Gradle 8.x (JUnit 5, JUnit 4) excerpts, with `cases.json` stating the run name and case per record. |
| `samples/results/junit/surefire/`, `gradle/` | Spec 020 §13's real reports, re-expected with JVM names (their `session.json` change). |
| `samples/java/corpus/` | The grammar corpus (§4.1): one file per Java release's new syntax, 8 to 25. |
| `samples/java/fuzz/` | Hostile inputs (§4.5). |
| `samples/rerun/` | §13's builder goldens. |
| `samples/pipeline/maven/`, `junit-platform/` | §14's XP010 cases. |

## 13. Re-run builders (Spec 081 §9)

Both select by method (scope `Method`), build run names as Spec 081 §5.1 steps 1–4 with §7.2's rule (a method not recovered is `CustomName`), batch by §5.4's budget, and return `ResultsDirectory: null`: both runners write reports in place, so `capture` moves the first run's files aside as Spec 081 §7.3 says (the team's `results` must cover them; `init` sets it, §21). The run name splits at its last `.` into class (`com.acme.CartTest$WhenEmpty`) and method.

| | Maven Surefire/Failsafe (`mvn`, `mvnw`) | Gradle (`gradle`, `gradlew`) |
|---|---|---|
| Removed from argv | `-Dtest=…`, `-Dit.test=…` (all spellings: `-Dx=v`, `-D x=v`), the goals `clean` and `clean:clean` (they would cost a rebuild, and the first run's reports are already aside) | `--tests <v>`, `--tests=<v>`, and every task name (§13.1) |
| Added | `-Dtest=<u>` for the unit tests and `-Dit.test=<i>` for the integration tests (§13.1), each `Class#m1+m2,Class2#m` (methods of one class joined by `+`, classes by `,`, ordinal order), a property only when its list isn't empty; `-Dsurefire.failIfNoSpecifiedTests=false`, `-Dit.failIfNoSpecifiedTests=false` (modules and plugins without a selected test) *(expected)*; `--fail-at-end` | The test tasks (§13.1), each followed by `--tests <Class>.<m>` per run name; then `--continue` (a task with no matching test fails, `failOnNoMatchingTests`, and would stop the others) *(expected)* |
| Nested classes | `Outer$Inner#m` *(expected)* | `Outer$Inner.m` *(expected)* |
| Skip the build | no: other modules (Spec 081 §9) | Gradle's up-to-date checks skip compilation; `clean<T>` forces the tests to run (§13.1) |

### 13.1 Which plugin, which task

**Maven.** A result doesn't say whether Surefire or Failsafe ran it, and each plugin's `test` property overrides its includes, so a selection given to the wrong plugin runs an integration test without its environment (or a unit test twice). Run names are split by the outer class's simple name, by the plugins' default includes: `IT*`, `*IT`, `*ITCase` go to `-Dit.test`, everything else to `-Dtest`. A team whose includes differ from the defaults gets wrong splits; `capture.rerunCommand` (Spec 081 §7) is the way out. When only unit tests are selected, `-DskipITs=true` keeps Failsafe from re-running the whole integration suite (`skipITs` is Failsafe's alone). When only integration tests are selected, Surefire gets no `-Dtest` and re-runs every unit test: Maven has no Surefire-only skip property that leaves Failsafe running, and unit tests are the fast ones (over-selection, time only, Spec 081 §1).

**Gradle.** `--tests` is an option of the task just before it, and a task that isn't a `Test` task rejects it, so the team's task list isn't kept. Tokens that start with `-` are options and kept, with the next token for the options that take a separate value (`-p`, `--project-dir`, `-c`, `--settings-file`, `-b`, `--build-file`, `-I`, `--init-script`, `-g`, `--gradle-user-home`, `-P`, `--project-prop`, `-D`, `--system-prop`, `--include-build`, `--project-cache-dir`, `--update-locks`, `-F`, `--dependency-verification`, `-M`, `--write-verification-metadata`, `--configuration-cache-problems`, `--console`, `--warning-mode`, `--max-workers`, `--priority`, `-x`, `--exclude-task`; an option written `--opt=value` or `-Pkey=value` is one token); every other token is a task. The **test tasks** are the team's tasks whose last `:`-segment is `test`, or ends in `Test` and doesn't start with `clean` (`:app:test`, `integrationTest`; not `cleanTest`), in their order; none (`build`, `check`) means `test`, and then a selected test that `check` runs through another task (an `integrationTest` task) finds no match and isn't re-run: visible as not re-run, never guessed (a task name Xping invents would fail the whole invocation); the template is the way out.

The argv is rebuilt in this order: the options before the first task; then for each test task `T`, `clean<T>` (Gradle's task rule, so up-to-date checks can't skip a second attempt with the same inputs; the first run's reports are already aside), `T`, the options that followed `T` in the team's argv (`--fail-fast`), and `--tests` per run name; then, from options that followed a removed task, only Gradle's own command-line options (the `gradle --help` list of the pinned version: `--info`, `--stacktrace`, `--offline`, …) are kept; then `--no-build-cache` (a cache hit would restore a report without running) and `--continue`. Each test task gets every `--tests` value: a task holding none of them fails alone.

Parameterized cases re-run their whole method (Spec 081 §10). A JUnit 4 `Parameterized` method is reported as `add[0]`, and both runners' method filters match the reported name *(expected)*, so its filter is `Class#add*` and `--tests Class.add*`: other methods starting with `add` may run too (time only). JUnit 5 invocations are matched by the method name *(expected)*. Phase 5 confirms both on §12's projects. `RerunRunner.Maven` and `Gradle` become built; the §4 table's `NotBuilt (Spec 072)` cells become `Built (§9)`. Cases: `gradle test --fail-fast`, `gradle build --info jacocoTestReport --someTaskOption`, only unit tests selected under `mvn verify`, one test, two cases of one method, a JUnit 4 `Parameterized` case, `gradle cleanTest test`, `-P env=ci test`, two methods of one class, a nested class, `clean verify`, a unit and an `*IT` test in one plan, only an `*IT` test, a team `-Dtest`, `gradle build`, `gradle :app:test integrationTest jacocoTestReport`, `-p sub`, `./mvnw` and `gradlew.bat` (`CmdSafe` holds: `#`, `+`, `,`, `$` are not `cmd.exe` syntax), 400 tests in batches, a custom display name skipped. Phase 5 runs each builder once against `samples/identity/java/`'s projects by hand, records the outcome here and clears the *(expected)* marks.

## 14. XP010 rows (Spec 086)

New file kinds (Spec 011 §6.2 roles, Spec 086 §4.1):

| Role | Kind | Paths |
|---|---|---|
| Build | Maven | `**/pom.xml` |
| Build | Gradle | `**/build.gradle`, `**/build.gradle.kts` |
| TestConfig | JUnit Platform | `**/junit-platform.properties` |

**Maven** (XML as Spec 086 §6; every `<properties>` of the project and its profiles, and the `configuration` of every `maven-surefire-plugin` and `maven-failsafe-plugin` in `build/plugins`, `build/pluginManagement/plugins`, their `executions`, and the same under each profile; a profile counts whether or not it is active, as §5.5's expressions count):

| Kind | Fires when head has, and base doesn't |
|---|---|
| `testsSkipped` | `skipTests`, `skipITs`, `maven.test.skip` property, or `<skipTests>`, `<skipITs>`, `<skip>` in a plugin's configuration, `true` (case-insensitive) |
| `failuresIgnored` | `maven.test.failure.ignore` property or `<testFailureIgnore>` `true` |
| `testFilterAdded` / `testFilterChanged` | `<excludes>` entries, `<excludedGroups>`, `<groups>`, `<test>`, `<includes>`, `<excludesFile>` (trimmed text, entries in order); a removed filter is silent |
| `testTimeoutLoosened` | `<forkedProcessTimeoutInSeconds>`, `<parallelTestsTimeoutInSeconds>`, `<parallelTestsTimeoutForcedInSeconds>`, as Spec 086 §6.1 |

**JUnit Platform** (`key=value` lines, `#`/`!` comments, last occurrence wins): `testTimeoutLoosened` when `junit.jupiter.execution.timeout.mode` becomes `disabled` (or `disabled_on_debug`), or a `junit.jupiter.execution.timeout.*` duration (`5 s`, `100 ms`) is raised or removed where base had one. Other keys are not read.

**Gradle** build scripts are code; one line pattern only (O4): `failuresIgnored` when the head has more non-comment lines matching `ignoreFailures = true`, `ignoreFailures true` or `ignoreFailures.set(true)` than the base.

Surefire's `rerunFailingTestsCount` is not a weakening here: retries are recorded as attempts (Spec 020 §7.1) and XP005 reads them.

## 15. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD092 | `LanguageParserUnavailable` | warning | Once per run and language, when §4.6's probe failed: the language, the platform's RID, the reason (exception type and message). ``Java test files were not analyzed: the tree-sitter parser couldn't load on linux-musl-x64 (DllNotFoundException). Use a release binary or the container image.`` |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers it. XPD007, XPD008, XPD026 and XPD027 are reused as Specs 002, 003 and 012 define them.

## 16. Out of scope

- JUnit 3 (`TestCase` subclasses, `test…` methods), TestNG, Spock, Cucumber, ArchUnit; custom meta-annotations carrying `@Test`; JUnit 5 `@Suite`.
- Kotlin, Scala and Groovy sources (their JVM results are named by §7, with no source entries) (O3).
- Truth, JSONAssert, REST Assured rows (§9.4: unrecognized), EasyMock, JMockit, PowerMock.
- Cross-file helpers and constants (as Spec 013; a Java Spec 071 is not planned).
- Gradle script semantics beyond §14's pattern; Maven parent POMs and BOMs in other files.

## 17. Tests and performance

**`Xping.Analyzers.TreeSitter.Tests`**
- Parsing: `PositionsAreUtf16CodeUnits` / `AnErrorNodeIsAParseError` / `DeepNestingIsTooDeepNotACrash` / `EveryFuzzInputParsesOrFailsCleanly` / `NoNativeMemorySurvivesParse` (allocation counter in a debug build) / `TheCorpusParsesWithoutErrors` / `AFailedProbeMakesEveryJavaSideNotAnalyzed`
- Tables: `EveryTableOfEveryLanguageValidates` / `MatcherIdsAreUniqueAcrossLanguages`
- Java: `EveryDiscoveryCaseGivesItsFacts`, and per family `EveryAssertionCaseGivesItsFacts`, `…Timeout…`, `…Skip…`, `…Mock…` (goldens); `TheJavaWeakenedFixtureIsWhatTheAnalyzerWrites`; `ATestAnnotationResolvesOnlyThroughImports` / `TwoOnDemandJUnitImportsAreAmbiguous` / `APrivateJUnit5TestIsAttributeRemoved` / `ALostNestedDisablesItsTests` / `OctalLiteralsNormalizeToDecimal` / `TextBlocksDecodeByTheJls` / `CatchExceptionDoesNotSwallowAnAssertion` / `TryFailCatchIsOneThrowsAssertion` / `AssertThatArityPicksTheOverloadAcrossImports` / `ASingleTypeImportShadowsAnOnDemandOne` / `AZeroDeltaIsExact` / `AJUnit4TestInAnInterfaceIsNotATest` / `ResolvedIsWrittenForSameFileConstants`
- Identity: `ScanAndFactsAgreeOnNames` / `InheritedTestsResolveThroughImportsAndPackages` / `AnAmbiguousSupertypeIsNotFollowed` / `TheScanDoesNotDependOnParallelism`
- Writer and readers: `TheWriterAddsACommentAboveTheFirstAnnotation` / `TheMarkerReaderListsEveryRawValue` / `DeclaredTypesLeaveOutEnums`

**`Xping.Session.Tests`**: `JvmNamesParseEveryRowOfTheTable` / `AnUnrecoveredNameIsWholeWithNoCase` / `EveryJavaFixtureRecordGivesItsRunNameAndCase` (`samples/identity/java/cases.json`).

**`Xping.Evidence.Tests`**: `SurefireAndGradleTestcasesAreJvm` / `PytestJestAndVitestTestcasesAreNotReadAsJvm` (through the ordered detection) / `ConvertedNUnitCasesKeepTheirWholeNames` (trx2junit, NUnit's transform) / `TheDetectorsAreDisjoint` / `AJvmResultJoinsItsSourceFingerprint`.

**`Xping.Core.Tests`**: rerun goldens (§13), `MavenAndGradlePlansDontDependOnTestOrder`; XP010 `PomSignalsFire` / `JUnitPlatformTimeoutModeDisabledFires` / `GradleIgnoreFailuresFires` / `AProfileCountsWhetherOrNotActive`.

**`Xping.Cli.IntegrationTests`**: `ThePublishedOutputHoldsOnlyAllowedGrammars` / `JavaTestFilesAreAnalyzedEndToEnd` (batch mode on a fixture repository: XP001–XP004 for the Java twins) / `ModuleBoundaryTests` unchanged.

**Performance.** Changed-file analysis inside Spec 038 §7.1's analysis stage as for C#. The identity scan of 5 000 Java test files (Q24's typical repo, 10 KiB mean) in at most **5 s** on 2 CPUs, cold process, with the C# scan's 10 s still met in a mixed repository; native parse plus copy at least 10 MB/s per core. Phase 1 measures the parser; phase 2 the scan. A miss means a lighter copy (declarations only for the scan), never a time limit.

## 18. Risks

- **Native code in the process.** A crash in tree-sitter kills `check`. Mitigations: §4.5's fuzz corpus, 1 MiB cap, upstream fuzzing, pinned grammar. No isolation process (cost and complexity); revisit if a crash is seen.
- **The binding's maintenance.** One maintainer, 4 open issues at writing. The fallback (§4.1) is specified so a stalled package costs a phase, not the language.
- **Grammar lag.** New Java syntax the grammar doesn't parse makes the file `parseError`: silent, never wrong. The corpus shows which releases are covered.
- **Writer names are partly expected** (§7.2, §7.3, §13): Gradle's `()`, nested classes' suites, display names. Phase 2's captures confirm; a difference changes this spec and the fixtures.
- **Index case IDs** (§7.2) move per-case history when cases are reordered.
- **JVM detection false positives** (§7.3): .NET reports outside a .NET suite (trx2junit, NUnit's JUnit transform: dotted classnames, suite named after the class, no `file`) and a vitest report at the repository root (`cart.test.ts` as both suite and classname) pass §7.3. Their names rarely fit §7.2's grammar: NUnit cases print values, never a type list with an invocation, so `Add(1,2)` stays whole as today; a plain `Add` was already `classname.name`. A .NET converter's `M()`-shaped name would lose its `()`: one key either way. `TheDetectorsAreDisjoint` covers trx2junit and NUnit-transform fixtures; Spec 074's detector runs before this one and takes the vitest report first (§7.3).
- **Gradle tests with injected parameters** (`t(TestInfo)`) stay whole names (§7.2): no fingerprint join, no re-run, one key per method all the same.
- **Maven's Surefire/Failsafe split** follows the default includes (§13.1); custom includes need a template.
- **`FooImpl` vs `Foo`.** `TypeNames.Matches` is exact plus `I` prefix; Java's `Impl` convention is missed by XP004 (recall only). Revisit with Spec 065-style data.
- **Imports decide `@Test`.** A team that aliases JUnit through a wildcard of its own package misses tests: silent.
- **Size.** Two natives per RID; §4.2's budget.

## 19. Open points

- **O1. When to build** (§3). Recommended: §3's demand trigger. Alternative: before the first public release, to widen the market at size L before demand is shown.
- **O2. Free or paid?** Pre-spec §10 lists "more languages" as a paid candidate. Recommended: **free (MIT)**. It adds no rule; it runs the free core rules on more code, and a JVM team that can't try Xping for free won't reach the paid layer. Paid would put the Java layer in `xping-pro` (Spec 075).
- **O3. Kotlin.** Recommended: **not in this spec**; a later spec by demand (Kotlin's grammar, backtick names, `kotlin.test`, MockK). JVM results already get §7's names.
- **O4. Gradle scripts in XP010.** Recommended: §14's single `ignoreFailures` pattern. Alternatives: nothing (scripts are code), or parse Groovy and Kotlin DSL with tree-sitter (two more grammars, still guessing at semantics).
- **O5. A Java fingerprint annotation.** Recommended: **comment markers only from the writer**, annotations read when a team declares one (§8). The alternative is publishing a tiny `xping-annotations` artifact to Maven Central: a new release channel and signing key, for a marker the comment already gives.

## 20. Implementation phases

Built on `feat/spec-072-tree-sitter-java` off `main`, one branch per phase (`phase/spec-072-tree-sitter-java/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §17 | Depends on |
|---|---|---|---|---|
| 1. Parser | `1-parser` | §4: the binding gate (spike results recorded in §4.1), packaging, the release smoke step on four RIDs (its Java checks arrive in phases 2 and 4, §4.2), `Parsing/`, XPD092; the router of §5.1 with no language registered. | Parsing; `ThePublishedOutputHoldsOnlyAllowedGrammars`. | — (Spec 003 built) |
| 2. Discovery and identity | `2-identity` | §5.1, §5.3–§5.4, §6–§8, §10.4–§10.5, §11.5: tests, names, fingerprints, inheritance, body, suppressions, disabled tests, scan, marker reader, writer, declared types; `JvmNames`, the importer's JVM rule; captured reports. | Discovery, identity, writer and readers; Session and Evidence tests. | 1 (Specs 012, 020, 033, 042 built) |
| 3. Assertions | `3-assertions` | §5.2, §9: tables (model moved to Core if needed), matching, helpers, site. | Tables; assertion goldens. | 2 (Spec 013 built) |
| 4. Timeouts, skips, mocks | `4-facts` | §10.1–§10.3, §11.1–§11.4; `samples/facts/java-weakened/`. | Their goldens; end to end. | 3 (Specs 014–016 built) |
| 5. Around the analyzer | `5-integration` | §13, §14, §21's spec updates; `init`'s Java detection; reference docs. | Rerun and XP010 tests. | 2 (Spec 043 stage 4, Specs 081, 086 built) |

Phase 1 carries the risk: if the gate fails, the fallback replaces `TreeSitter.DotNet` before any Java code is written.

## 21. Changes to other specs

None now: Specs 002, 003, 011, 017, 018, 020, 033, 081 and 086 already point here for Java, and nothing above contradicts a built spec. When built, in the PR that changes the behaviour (AGENTS.md):

- **Spec 002** §4.5: Java's rule (§7.1–§7.2); §10: `samples/identity/java/`.
- **Spec 020** §5.1, §13, §16, §17: JVM testcases (§7.3); Surefire and Gradle sessions re-expected.
- **Spec 011** §6.2: the Java test table confirmed (`*TestCase.java` added); `**/pom.xml`, `**/build.gradle`, `**/build.gradle.kts` as `Build`, `**/junit-platform.properties` as `TestConfig` (§14).
- **Spec 017** §4.2 step 4 and **Spec 030** §2: Java's member name (§7.4).
- **Spec 013** §5: the table model and validator in `Xping.Core/Facts/Tables` (§5.2); **Specs 014–016** §4 the same.
- **Spec 018** §5.2, **033** §4.2, **042** §12: the Java reader and writer (§5.1, §8.4, §11.5).
- **Spec 085** §5.2: the Java analyzer writes `resolved` (§9.6).
- **Spec 081** §4, §9: Maven and Gradle built (§13).
- **Spec 086** §4.1, §7, §10: Maven, Gradle and JUnit Platform rows (§14).
- **Spec 043** §5.3: a root `pom.xml` (`./mvnw -B verify` when `mvnw` exists, else `mvn -B verify`) or `build.gradle(.kts)` (`./gradlew test` when `gradlew` exists) is recognized as the test command, with `results` globs `**/target/surefire-reports/TEST-*.xml`, `**/target/failsafe-reports/TEST-*.xml`, `**/build/test-results/**/TEST-*.xml`; templates keep the toolchain comment.
- **Spec 003** §12: the Java count-folding list; §9: `java-weakened`.

## 22. Acceptance criteria

- Every test of §17 passes. Batch mode gives XP001–XP004 on the Java twins end to end.
- The release smoke step passes on all four RIDs, and the published output holds only allowed grammars.
- Java run names match Surefire and Gradle (§7), and JUnit results join their source fingerprints.
- The identity scan of 5 000 Java test files takes at most 5 s on 2 CPUs, cold process, and the C# scan's 10 s still holds in a mixed repository.
- §21's changes to other specs are made; `ModuleBoundaryTests` is unchanged.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
