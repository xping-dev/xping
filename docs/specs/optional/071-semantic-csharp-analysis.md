---
spec: "071"
status: on-hold
depends_on: ["003", "005", "009", "011", "012", "013", "014", "015", "016", "017", "027", "028", "031", "038", "039", "065", "070", "085"]
---

# Spec 071: Semantic C# Analysis

> **On hold (2026-12-03): optional.** It is optional (work-breakdown section 7) and waits on demand or a decision, not on build work (PR #138). §3 says when to build it. Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §11.5 "semantic model only for changed files using reference assemblies from existing build output", §10 "deep semantic C#"; Q24). This file says exactly what to build. Optional: built only when the trigger in §3 fires, and only once O1 and O2 (§18) are decided.
> Contract: a second, semantic way to compute the C# facts of Specs 013–016 for the tests in changed files, from a Roslyn compilation of the test project against the build output already on disk (§5, §6); the optional `semantic` block on a test's facts (§7.1); the rule that a change group reads semantic facts only when every version in it has them (§7.2); config key `analysis.semantic` (§8). Code: `Xping.Analyzers.CSharp/Semantic`, `ProjectBuilds` in `Xping.Analyzers.DotNet` (Spec 070's project), `SemanticFacts` and the build records in `Xping.Core/Facts`, the analysis step in `Xping.Cli`.
> One new diagnostic: XPD091 `SemanticAnalysisIncomplete` (info, §10). One new config key. Optional facts fields only, so no `factsVersion` bump (Spec 003 §5). No new exit code, rule, option or package: `Microsoft.CodeAnalysis.CSharp` arrives with Spec 012.

## 1. Summary

Specs 012–016 read C# by syntax, one file at a time (Spec 003 §4, Spec 009). Where syntax can't tell, they leave a fact out or mark it unknown, so rules stay quiet rather than guess. The cost is recall, and a few precision holes an agent can walk through: a call to `AssertOk(result)` in another file hides three removed assertions even when `AssertOk` checks nothing (Spec 028 §15).

This spec adds a semantic model where it is cheap and safe:

- **Only for tests in changed files**, both sides, in `check` (CI and `--local`). Batch mode, `record` and the identity scan stay syntax-only (§4).
- **From build output that is already there.** The test project's sources are compiled with Roslyn against the DLLs in its own `bin/` folder and the framework reference pack of the installed SDK (§5). Xping never builds, restores, downloads or runs anything, and never loads an analyzer or source generator.
- **The base side reuses the head's references** (§6): the base's build output almost never exists. That is sound only while the project's build inputs are the same on both sides, so the base compilation is built only then.
- **The same extractors, better answers** (§7). Specs 013–016's walkers run again on the compilation's tree with semantic resolvers: helpers in other files are followed, imports from other files are seen, constants in other files fold, overloads bind by type, and same-named types in different namespaces are told apart. Nothing about which methods are tests, their names, spans, bodies or fingerprints changes.
- **All or nothing per group.** A test version gets semantic facts only when its body, and every helper it follows, binds without errors. A change group (Spec 028 §4) reads semantic facts only when every version in it has them; otherwise all its versions read syntax facts, exactly as today (§7.2). A rule never compares a semantic fact with a syntax one.

Rules of thumb, as Spec 003: **a fact the analyzer isn't sure of is absent, never guessed**, and **syntax-only stays the floor**: without build output, or when anything in the semantic path fails, every finding is exactly what Specs 013–016 give today.

## 2. Conventions

As Spec 003 §2, Spec 012 §2 and Spec 070 §2. Also:

| Term | Meaning |
|---|---|
| Project | A `.csproj` in the repository (Spec 070 §4.2's list). A file belongs to the project in the nearest folder above it that holds any project file; when that folder holds more than one, the file belongs to none and stays syntax-only (§5.3 uses the same rule). |
| Build | One test assembly Spec 070 §4 found for a project, with its folder. |
| Compilation | A `CSharpCompilation` of one project's sources, one per side (§5, §6). |
| Bound | A test version whose method body, and every helper body §7.3 follows from it, has no error diagnostic in the compilation's semantic model. |
| Semantic facts | The fields Specs 013–016 fill, recomputed from a compilation (§7.1). |
| Group | Spec 028 §4's `ChangeGroup`, or a lone added or deleted test. |

## 3. Whether to build it

Spec 009's census and Spec 065's study decide. Build this spec when **either** holds (O1):

1. **Census.** In Spec 009 §11's product-shaped repository, C1 or C2 (Spec 009 §7) is over 5 % of test methods and §11 names no syntax workaround for it. Cross-file helpers and same-named types are not in the census (Spec 009 §2); Spec 065's `needsSemantics` (point 2) catches them where they cause wrong findings.
2. **Precision.** In Spec 065 §8.6, for a rule that ships at `warn` or missed the gate (§8.1 there), `needsSemantics` is at least 25 % of its false findings plus misses; or a rule missed the gate and dropping its `needsSemantics` false findings would lift its lower bound to 0.80.

Also built on demand if early teams' suppressions show the same patterns. If neither holds once Spec 065 is done, this spec is closed.

### What syntax leaves open

| Gap | Where | Today | With this spec |
|---|---|---|---|
| Helper in another file | Specs 013 §12, 014 §10, 015 §9; 028 §15, 029 §16 | A `helperCalls` entry when the name starts with a helper word; else nothing. A do-nothing `AssertOk` hides a removal; a removed timeout moved into `RunWithTimeout` reads as removed | Followed one level like a same-file helper (§7.3). A helper with no assertion gives nothing, so the removal is reported |
| Imports from other files (C1, C2): `global using static Xunit.Assert;`, `<Using Include="Moq" />`, aliases | Specs 013 §4.4, 016 §15 | Unqualified asserts silent; Moq verifications become helper calls | Libraries by symbol (§7.4) |
| A project's own `Assert` class or `Should…` extension | Spec 013 §4.3 | Read as the library's row, or a helper call | A source method: a helper (§7.3) |
| Overloads that differ by a parameter's type | Spec 013 §5.3 | `other` argument matches several rows: unrecognized | Argument class from the argument's type (§7.5) |
| Constants and readonly fields in other files (C4) | Specs 014 §5.2, 085 §5.2 | `unresolved`, `resolved` absent | Folded when declared in the project's sources (§7.6) |
| Same-named types in different namespaces (C5) | Specs 003 §12, 016 §9.5, 031 | Match | Namespaces compared when both sides know them (§7.7) |

### What it doesn't change

Which methods are tests and their identity (Spec 012; Spec 070 covers derived attributes and unseen bases for results); `disabled` facts (Spec 015 §10); P4's lost regions (Spec 012 §3.2); mocks set up in constructors or `[SetUp]` (Spec 016 §15: a scope gap, not a typing one); helpers more than one level deep; tests in unchanged files (pre-spec §11.1: rules report only tests in the diff).

## 4. When it runs

In `check` (Spec 038 §4.3) and `check --local` (Spec 039), in the `analysis` stage, after the syntax facts and before matching (Spec 017), when all hold:

- `analysis.semantic` is `true` (§8; the default);
- the change set has a C# `Test` file with at least one analyzed side (Spec 003 §3.1).

Batch mode (Spec 027) never runs it: the build output on disk belongs to the working tree, not to the commits batch mode analyzes. `record` (its stats change, Spec 083) and the identity scan (Spec 012 §9) don't either: neither compares weakenings.

## 5. The head compilation

### 5.1 Projects

The changed C# test files are grouped by project (§5.3). A file in no project is syntax-only. Projects are taken in order of changed test files (most first), then path, up to **4** projects, each with at most **3 000** `.cs` files and **32 MiB** of source (§13 sets the final caps). Caps are counts, never times, so the result doesn't depend on the machine (Spec 018: no timeouts). A project over a cap is skipped with its reason.

A project is **unsupported** (skipped with its reason) when its project file isn't SDK-style (no `Sdk` attribute on `<Project>` and no `<Sdk>` element), sets `EnableDefaultCompileItems` or `EnableDefaultItems` to `false` in an unconditioned group, or its chosen build (§5.2) targets .NET Framework (`net4*`) or .NET Standard: no reference pack is found reliably for those.

### 5.2 The build

Spec 070 §4.2–§4.3 lists the candidates (`TestAssemblies.FindAsync`). `ProjectBuilds.Read` then applies Spec 070 §4.4's filter (no metadata, unreadable, reference assembly, not a test assembly) and its MVID dedup through a helper shared with `AssemblyIdentityScanner`, so the two never disagree on what a test assembly is. If Spec 070 isn't built, phase 1 builds its §4 (and only §4) in `Xping.Analyzers.DotNet`, as Spec 070 specifies it.

Each test assembly's **target framework** is `runtimeOptions.tfm` in its `<assembly>.runtimeconfig.json`, else the folder's TFM by `DotNetOutputs.Parse` (Spec 061 §6). It must match `^net\d+\.\d+` (a platform suffix such as `-windows` is dropped); anything else is `unsupportedProject`, so no PR-written value reaches a path. The artifacts layout's single-target folder (`artifacts/bin/<p>/debug/`) names none, so the runtimeconfig is read first. Its **configuration** is the config folder segment (`bin/<config>/…`) or the first `_`-separated part of the artifacts pivot (`debug_net8.0` → `debug`).

Of a project's test assemblies, the one with the highest .NET target framework (`net10.0` over `net8.0`) is chosen. When **more than one** has that framework (Debug and Release, or a stale copy beside a fresh one; distinct MVIDs), the project is skipped (`ambiguousBuild`): picking one by path would let a stale build bind silently. From the chosen build's folder `F`, `ProjectBuilds.Read` (§11) takes:

| Input | From |
|---|---|
| Assembly name, public key | The test assembly's own metadata (`System.Reflection.Metadata`), so `InternalsVisibleTo` with a public key binds: the compilation is public-signed with that key |
| References | Every other file in `F` (not below it) named `*.dll` that has metadata and isn't a reference assembly, as Spec 070 §4.4 tests it; the test assembly itself is never one (it would declare the changed types twice, CS0436). Together with the framework references below, **one per assembly simple name**: the higher assembly version, and on a tie the one in `F`, as the SDK's conflict resolution keeps (`System.Text.Json` from a package beside the pack's) |
| Framework references | `F/<assembly>.runtimeconfig.json`'s `runtimeOptions.framework` and `frameworks[]` names. For each name `N` and the build's TFM `netX.Y`: the `.dll` files in `ref/netX.Y/` of the targeting pack `N.Ref` at the highest version `<v>` whose major and minor are `X.Y`, looked for in `<dotnet root>/packs/N.Ref/<v>/` and then in the NuGet packages folder, `<packages>/<n>.ref/<v>/` with `<n>` lowercased (an SDK newer than the target restores the older pack there, not under `packs/`). `<packages>` is `NUGET_PACKAGES` when set, else `$HOME/.nuget/packages` (`%USERPROFILE%` on Windows). `N` must be a dotted name of letters, digits and `.` only; any other value (a path) skips the project (`frameworkReferencesMissing`). A self-contained build has no framework entry and its folder holds the framework |
| Generated sources | From the matching `obj/` folder (`P/obj/<config>/<tfm>/` or `<A>/artifacts/obj/<project>/<pivot>/`, the `bin` path with `bin` replaced by `obj`): every `*.GlobalUsings.g.cs` directly in it (the SDK names it after the project file, not the assembly) and every `*.cs` under `generated/` (written only when the project sets `EmitCompilerGeneratedFiles`) |
| Preprocessor symbols | The SDK's for the TFM (`NET`, `NETCOREAPP`, `NETX_Y`, `NETX_Y_OR_GREATER` for every version from `NET5_0` up, `NETCOREAPP1_0_OR_GREATER` to `NETCOREAPP3_1_OR_GREATER`), `DEBUG` when the configuration is `debug` and `RELEASE` when it is `release` (any case), neither for a custom one, `TRACE`, plus the literal `;`-separated parts of `<DefineConstants>` in unconditioned top-level groups of the project file, `$(…)` parts dropped |

The **dotnet root candidates**, in order, are `DOTNET_ROOT`, the folder of each `dotnet` (or `dotnet.exe`) on `PATH` with symlinks resolved, and the platform's default install folders (`/usr/share/dotnet`, `/usr/lib/dotnet`, `/usr/local/share/dotnet`, `%ProgramFiles%\dotnet`, `$HOME/.dotnet`). For each framework, the first candidate whose `packs/N.Ref/` has a matching version is used (a Homebrew or snap `dotnet` on `PATH` resolves to a folder without `packs/`, and is passed over). `ProjectBuilds` takes a variable getter; the CLI passes `IEnvironmentVariableProvider`'s (Spec 008), so tests inject the variables and the project needs no reference to `Xping.Providers.Abstractions`. A framework with no pack found skips the project (`frameworkReferencesMissing`). Nothing is started: no `dotnet` process, no MSBuild.

### 5.3 Sources

A project in folder `P` compiles, without MSBuild evaluation:

- every file `git ls-files -z --cached --others --exclude-standard -- '*.cs'` lists under `P`, except under `bin/` or `obj/` folders and except under a folder below `P` that holds any project file (one or several: §2's rule, so a file is never assigned to `P` and left out of it);
- minus files matched by the literal `Remove` globs of `<Compile Remove="…" />` items in unconditioned item groups;
- plus the files named by literal `Include` paths of `<Compile Include="…" />` items outside `P` (linked files), with no glob and no `$(`, that resolve inside the repository root (symlinks not followed); any other is left out;
- plus the generated sources of §5.2.

Texts come from Spec 011's change set for changed files (head side), and from the working tree for the rest, as Spec 012 §9.2 reads them. Each is parsed with Spec 012 §3.1's options and §5.2's symbols. Compilation options: `OutputKind.DynamicallyLinkedLibrary`, `AllowUnsafe`, nullable off, the assembly name and public key of §5.2, `PublicSign` when there is a key. No analyzer, generator, `AnalyzerReference` or `.editorconfig` is passed, and nothing is emitted.

The **own sources** are the files of the first bullet minus the second: the project's hand-written files. Linked files outside `P` (often production code) and generated sources are compiled so names bind, but helpers and constants are read only from own sources (§7.3, §7.6): those are the files whose base text the change set gives.

A mismatch between these rules and the real build (a `Compile` glob from `Directory.Build.props`, a source generator whose output isn't on disk) shows up as binding errors in the code that needs the missing piece. Those test versions aren't bound (§7.1) and keep syntax facts.

## 6. The base compilation

The base side's build output almost never exists, and building it would double the customer's CI. So the base compilation is the head compilation with the changed files swapped: each changed `.cs` file of the project takes its base text (deleted files come back, added files go, renames move), through `Compilation.ReplaceSyntaxTree`. It uses the head's references and generated sources.

That is sound only when the references are the base's too. So the base compilation is built only when **no build input changed** between base and head in the change set. Build inputs are, anywhere in the repository: every `*.csproj`, `*.fsproj`, `*.vbproj`, `*.proj`, `*.props` and `*.targets` (so explicit imports such as `build/Versions.props` and referenced projects count, without evaluating which one the project really imports), `NuGet.config` (any case), `global.json` and `packages.lock.json`. Coarse on purpose: a PR that touches any of them reads syntax facts for its base versions, which is today's behaviour. Otherwise the project's base side is skipped (`buildInputsChanged`) and every group with a base version in it reads syntax facts.

What stays different, and why it is safe:

- **Production code** comes from the head's DLLs on both sides. A base test that calls a production member the PR renamed doesn't bind, so that version keeps syntax facts. Constants in production DLLs are never folded (§7.6), so a production value change can't read as a test change.
- **A changed `.cs` file of the project without base text**, for any reason (`TooLarge`, `FileCap`, `Binary`, or `NotNeeded` for a file whose role isn't `Test` or `Production`, Spec 011 §7.1–§7.2), can't be swapped in: the project's base isn't compiled (`baseIncomplete`). The head side never needs the change set's text: a changed file without it is read from the working tree like the unchanged ones (§5.3), and a file that can't be read or decoded there is left out (its users don't bind).

## 7. Facts

### 7.1 The `semantic` block

Spec 003 §3.2's test gains one optional field, written last:

```
semantic: assertions[], helperCalls[], timeouts[], skip?, mocks[], constructions[], classUnderTest?
```

Same shapes as the top-level fields (Spec 003 §3.3–§3.7), plus §7.7's `typeNamespace`. Present exactly when the version is bound (§2). It holds every field it can have, as the top-level fields do: an empty list is absent (Spec 003 §2), so `semantic: {}` is a bound test with no assertions.

The test is found in the compilation's tree by its method's identifier token position (both trees have the same text, as Spec 012 §3.2 merges P4 trees). A test active in the facts tree but inactive under the build's symbols (§5.2) gets no `semantic` block. Disabled tests (Spec 003 §3.8) never get one.

Spec 017 pairs on the top-level fields and `body`, which this spec never changes. Its "unchanged" (§6.1 there: equal canonical JSON without spans and text) leaves the block out too, so a block present on one side only never turns an unchanged test into a changed one (which Specs 033 and 086 would then judge). §7.2 settles the other direction.

### 7.2 Which facts a rule reads (`SemanticFacts.Apply`)

`SemanticFacts.Apply(changes)` in `Xping.Core/Facts` runs once, after Spec 017's matching and before Spec 018 sets `ClassUnderTest`. For each group of Spec 028 §4 (a split by shared `Old`, a merge by shared `New`, any other pair alone) and each lone added or deleted test:

- every version in it has a `semantic` block: each version's `assertions`, `helperCalls`, `timeouts`, `skip`, `mocks`, `constructions` and `classUnderTest` are replaced by the block's, and the block is dropped;
- otherwise: the block is dropped from every version, and the syntax facts stay.

Pairs are never changed. One kind is: an `unchanged` change in a group that now reads semantic facts becomes `modified` when its versions' applied facts differ by Spec 017 §6.1's equality (a test in a changed file whose own text didn't change, but whose constant in another changed file did). No other kind changes. Every rule (Specs 028–033, 085, 086 and Spec 018's flag) then reads one kind of fact per group without knowing which. `Apply` returns new changes and leaves the facts as written, so a facts dump would show both; only `check` computes blocks (§4).

### 7.3 Helpers (Specs 013 §12, 014 §10, 015 §9, 016 §3)

The extractors call `HelperResolver` (Spec 013 §16). The semantic resolver answers from the call's symbol instead of names:

- **A non-virtual method with a body, declared in the own sources** (§5.3; any file, `partial` parts included; `sealed override` counts as non-virtual): a helper. "Holds something" and following are Spec 013 §12.1's, one level, once per call site, arguments substituted into the helper's syntax as §12.2 says. A helper in the test's own file keeps Spec 013's spans. A helper in **another file** gives facts whose `span` is the **call site** in the test's file (a span has no file, Spec 003 §2, and Spec 028 §9.1 places locations in the version's own file), with `text` and `viaHelper` from the helper; so a PR comment lands on the call.
- **A virtual, abstract or interface member declared in the own sources**: a `helperCalls` entry when an override or implementation in the own sources holds something, or when one may live in a referenced DLL (a type there derives from or implements the member's type); otherwise nothing. The target is chosen at run time, so it is never followed.
- **Any other method** (declared in a referenced DLL, a linked or generated file; BCL virtuals such as `ToString` included): Spec 013 §12.3's name rule, as today.

Facts from one cross-file helper call share the call site's span, so their order is fixed by a tie-breaker after Spec 003 §2's span order: their position in the helper (span start, then end, in the helper's file).
- **A call that doesn't bind** can't occur in a bound version.

Recognition inside a followed helper uses the helper's semantic model; names that came in with the caller's arguments are looked up in the caller's (Spec 014 §5.2's rule, by symbol instead of scope). A helper's own calls are recognized and not followed (one level), so a call in it to another source method that holds something is a `helperCalls` entry.

So a new `AssertOk(result)` whose body asserts nothing gives no helper call, and XP001 reports the removed assertions; one that asserts gives its assertions in the test's terms, compared as if written inline.

### 7.4 Libraries and entry points (Spec 013 §4)

Steps 3–5 of Spec 013 §4.1 check the call's symbol: a call belongs to a library when its method's containing type is one the library's table names by full metadata name. Each table gains `types` (data, beside `entryPoints`): `Xunit.Assert`; `NUnit.Framework.Assert`, `NUnit.Framework.Legacy.ClassicAssert`, `CollectionAssert`, `StringAssert`, `FileAssert`, `DirectoryAssert`; `Microsoft.VisualStudio.TestTools.UnitTesting.Assert`, `CollectionAssert`, `StringAssert`; the extension classes and assertion types of `FluentAssertions`, `AwesomeAssertions`, `Shouldly`; `Moq.Mock` and `Moq.Mock<T>`; `NSubstitute.SubstituteExtensions` and `NSubstitute.Received`; `FakeItEasy.A` and the `MustHave…` configuration interfaces *(expected; phase 2 confirms every name against the fixture builds and corrects this list)*. A library is in play when the symbol says so; `when`'s `using` condition (Spec 013 §4.2) is not read. The framework gate stays: an `Xunit.Assert` call in an NUnit test is still not read.

Then rows match by member and arguments as Spec 013 §5.3 says. A source method named like a library member (`Assert.Equal` on the project's own `Assert` class, an `order.ShouldBeValid()` extension) is not the library's: it is a helper (§7.3). An unknown member of a library type is unrecognized, `Should…` included (Spec 013 §4.3's exception exists only because syntax can't tell).

### 7.5 Argument classes (Spec 013 §5.3)

An argument whose syntax class is `other` takes the class of its converted type: an integer type → `int`; `float`, `double`, `decimal` → `real`; `string` → `string`; `System.TimeSpan` → `timeSpan`; a delegate type → `lambda`; `Moq.Times` → `times`; NUnit's `IResolveConstraint` or a type implementing it → `constraint`. Any other type stays `other`. Rows and `accepts` lists don't change. So `Assert.Equal(a, b, digits)` with `int digits` is `precision`, not unrecognized.

### 7.6 Names and constants (Specs 014 §5.2, §8.5; 085 §5.2)

A name's symbol replaces the syntax lookup, nearest-first rules and all:

- a local or parameter: Spec 014 §5.2 step 1 and step 3, as today (theory parameters stay `unresolved`);
- a field or property **declared in the own sources** (§5.3): step 2's rules, applied to its declaration wherever it is (`const`; `readonly` with an initializer and no assignment anywhere in the compilation's sources outside its declaration; get-only properties as step 2 says; not `virtual`, `abstract` or `override`), folded in its declaring type's scope;
- a member of a **referenced DLL**, a linked file or a generated source: `unresolved`, even a `const`. The base compiles against the head's DLLs and generated sources (§6), so the base would read the head's value; and a production constant changing is a production change the test follows (Spec 085 §8).

The 8-name and cycle limits stay. `expected.resolved` and timeout values use this lookup.

### 7.7 Types (Specs 016 §9.5, 031)

`mock`, `construction` and `classUnderTest` gain `typeNamespace?`: the namespace of the type's symbol (containing types joined with `.` after it), absent in the syntax facts and when the type doesn't bind. `TypeNames.Matches` takes it: when the two type texts are **equal** and both sides have a namespace and they differ, no match; otherwise as today, so the `I`-prefix match ignores namespaces (interfaces often live in another one, `Billing.Abstractions.IFeeCalculator` for `Billing.FeeCalculator`). So `Mock<Legacy.FeeCalculator>` no longer matches a construction of `Billing.FeeCalculator` in XP004, while `IFeeCalculator` still matches `FeeCalculator` in any namespace. Spec 018's class-under-test flag compares with production files' declared types, which have no namespace from Spec 018's reader: it stays as today (§15).

## 8. Configuration (Spec 005 §6.5)

| Key | Type | Default | Meaning |
|---|---|---|---|
| `analysis.semantic` | boolean | `true` | `false` turns this spec off: syntax facts only, no XPD091. |

Read from the **base** like the rest of `analysis` (Spec 005 §10): a PR can't switch it off for itself. `schema/config.schema.json` gains it (additive, minor).

## 9. Determinism and safety

- **Nothing runs, nothing outside is read.** Roslyn reads metadata and parses text. Paths taken from PR-controlled files (framework names, linked `Compile` items) are confined (§5.2, §5.3). No `Assembly.Load*`, no analyzer or generator, no emit, no process, no network, no NuGet. The build output is untrusted input (a PR's build): a DLL that Roslyn can't read is a reference left out (§5.2), and its users don't bind.
- **Same input, same facts.** Projects are compiled in parallel, but each test's facts come from its own compilation and are sorted as Spec 003 §2 says. Caps are counts (§5.1). The same commit with and without build output can give different findings; XPD091 says which projects ran syntax-only.
- **Never worse than syntax.** Any exception other than cancellation in this spec's code drops the semantic blocks of that project (XPD091 with the exception type) and the run goes on: an exception to Spec 038 §6.2's "a throw in `analysis` is XPD018, exit 70", as Spec 070 §8 makes for its scan.

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD091 | `SemanticAnalysisIncomplete` | info | Once per run, when semantic analysis is on (§4) and some changed C# test version that could have one got no `semantic` block (disabled versions, and versions inactive under the build's symbols, §7.1, don't count): per project, the reason (`noBuildOutput`, `ambiguousBuild`, `unsupportedProject`, `frameworkReferencesMissing`, `projectCap`, `sizeCap`, `buildInputsChanged`, `baseIncomplete`, `headIncomplete`, `failed: <exception type>`), up to five projects; the number of test versions that didn't bind; and the number of groups that read syntax facts. Hint: ``run xping check after the build, in the same job``. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the existing sync test covers it. No per-test diagnostic: the facts are correct either way.

## 11. Contract

```csharp
// Xping.Core/Facts
public sealed record ProjectBuild(
    string ProjectPath,                          // repo-relative .csproj
    string AssemblyName, ImmutableArray<byte> PublicKey,   // empty: not signed
    IReadOnlyList<string> References,           // absolute paths, ordinal
    IReadOnlyList<string> GeneratedSources,     // absolute paths, ordinal
    IReadOnlyList<string> PreprocessorSymbols); // ordinal

public sealed record ProjectBuildSkip(string ProjectPath, SemanticSkipReason Reason, string? Detail);

public static class SemanticFacts
{
    public static SemanticApplied Apply(IReadOnlyList<TestChange> changes);  // §7.2, pure
}

// Changes: the input with §7.2 applied. SyntaxGroups: groups with some block that read syntax facts (XPD091).
public sealed record SemanticApplied(IReadOnlyList<TestChange> Changes, int SyntaxGroups);

// Builds: one per project that got one; Skips: the rest, ordinal by project.
public sealed record ProjectBuildsResult(IReadOnlyList<ProjectBuild> Builds, IReadOnlyList<ProjectBuildSkip> Skips);

// Facts: the input with `semantic` blocks added (a new record; nothing else differs).
// Skips: per-project reasons from §5.3–§6 and §9. Unbound: versions that could have had a block and didn't (§10).
public sealed record SemanticResult(ChangeSetFacts Facts, IReadOnlyList<ProjectBuildSkip> Skips, int Unbound);

// Xping.Analyzers.DotNet
public static class ProjectBuilds
{
    // §5.1–§5.2: one build per project that owns a changed C# test file, or a skip.
    public static ProjectBuildsResult Read(
        IReadOnlyList<TestAssemblyCandidate> candidates, IReadOnlyList<string> projects,
        Func<string, string?> getVariable, CancellationToken ct);
}

// Xping.Analyzers.CSharp/Semantic
public static class SemanticAnalysis
{
    // §5.3–§7. Reads only the files the builds and sources name. Returns the facts with
    // `semantic` blocks added; never changes another field.
    public static SemanticResult Run(
        ChangeSetFacts facts, IReadOnlyList<ChangedFile> changes, IReadOnlyList<ProjectBuild> builds,
        IReadOnlyList<ProjectSources> sources, CancellationToken ct);
}
```

`ProjectSources` (Core) holds a project's file list and the change set's base and head texts for its changed files (§5.3, §6); `Xping.Cli` builds it through `GitRunner`. `Xping.Analyzers.CSharp` and `Xping.Analyzers.DotNet` don't reference each other (AGENTS.md); the CLI composes them inside Spec 027's `DiffPipeline`, which `check` and batch share. `DiffRequest` gains `Semantic` (`true` from `check` when `analysis.semantic` is; always `false` from `AnalyzeCommand`). When set, `DiffPipeline.Analyze` runs, between static analysis and Spec 017's matching: `TestAssemblies.FindAsync`, `ProjectBuilds.Read`, `SemanticAnalysis.Run`; and between matching and Spec 018's `ClassUnderTestFlags`: `SemanticFacts.Apply`. When not set, nothing changes, so `ThePipelineIsCheckOwn` still holds.

`SemanticAnalysis` doesn't implement `IStaticAnalyzer` (Spec 003 §4: one file pair, no IO). It reads the reference files it is given, read-only; everything else is the same: pure given its inputs.

## 12. Fixtures (`samples/semantic/`)

Each case is a small xUnit v3 project (NUnit or MSTest where the case needs it) with `base/` and `head/` overlays, compiled by `dotnet build` with `IsTestProject=false` and `GenerateRuntimeConfigurationFiles=true` (so every case has a `runtimeconfig.json`), never run, analyzers and warnings-as-errors off with a comment, as Spec 070 §11. The solution builds the **head** variant; tests find its output through an `AssemblyMetadata` item, assemble a temp git repository (base commit, head commit, the `bin/<config>/<tfm>/` and matching `obj/<config>/<tfm>/` folders copied in, so `*.GlobalUsings.g.cs` is there) and run the analysis step on it.

| Case | Shows |
|---|---|
| `helper-other-file` | Three assertions moved into `AssertRefund` in another file: no XP001. |
| `helper-does-nothing` | Three assertions removed, `AssertOk(result)` added in another file with no assertion: XP001 fires (syntax: silent, the `helper-moved` fixture's shape). |
| `helper-any-name` | `RefundLooksRight` in another file holds the removed assertions: no XP001 (syntax: a removal). |
| `global-using-static` | `global using static Xunit.Assert;` in `GlobalUsings.cs`; an unqualified `Equal` weakened to `NotNull`: XP001 level drop (syntax: silent). |
| `using-item-moq` | `<Using Include="Moq" />`: verifications read from `GlobalUsings.g.cs`. |
| `own-assert` | A project `Assert.Equal` wrapper: followed as a helper, not read as xUnit. |
| `overload-by-type` | `Assert.Equal(a, b, digits)` with `int digits` 3 → 1: XP001 precision loosened (syntax: unrecognized). |
| `constants-other-file` | `TestLimits.Short` (another test file) raised: XP002; `Expected.Fee` changed: XP009 with `resolved`. A production `const` changed: nothing. |
| `same-named-types` | `Mock<Legacy.FeeCalculator>` added next to a real `Billing.FeeCalculator`: no XP004 `high` (syntax: fires). `new Billing.FeeCalculator()` replaced by `Mock<Billing.Abstractions.IFeeCalculator>`: XP004 still fires. |
| `package-and-pack` | An ASP.NET Core test project with a newer `Microsoft.Extensions.Logging.Abstractions` package than the `Microsoft.AspNetCore.App.Ref` pack: one reference kept, tests bind. |
| `interface-outside` | A test calls `IVerifier.VerifyAll()` declared in the project and implemented in a referenced DLL: a helper call, as syntax gives. |
| `build-input-changed` | A package version changed in `Directory.Packages.props`: syntax facts, XPD091 `buildInputsChanged`. |
| `split-half-bound` | A split where one piece calls a member only a source generator provides: the group reads syntax facts. |
| `no-code-runs` | A static constructor, a module initializer and an analyzer/generator project reference that would write a marker file to the path in `XPING_FIXTURE_MARKER` when that variable is set (the solution build never sets it; the test does): never written. |
| `strong-named` | A signed test project using a production `internal` through `InternalsVisibleTo` with a public key: bound. |

## 13. Tests and performance

**`Xping.Analyzers.CSharp.Tests`**
- `EveryFixtureGivesItsFindings` (each case above: the findings with semantic facts, and the syntax findings unchanged when the build output is removed)
- `SemanticFactsNeverChangeTestsNamesSpansOrBodies` (every Spec 013–016 fixture, each side compiled on its own with a stub file declaring the production types it calls: top-level fields equal with and without this spec)
- `ABoundTestWithoutHelpersGetsTheSameFactsAsSyntax` (the same compilations: where syntax had no gap, the block equals the top-level fields; and at least 90 % of the fixture tests bind, so the test can't pass by binding nothing)
- `AnUnboundTestGetsNoBlock` / `AnInactiveRegionGetsNoBlock` / `ADisabledTestGetsNoBlock`
- `ABaseWithChangedBuildInputsIsNotCompiled` / `AMissingBaseTextSkipsTheBase` (a `NotNeeded` helper file too) / `ALinkedFileOutsideTheRepositoryIsLeftOut`
- `ProductionConstantsAreNeverFolded` / `TheoryParametersStayUnresolved` / `AVirtualHelperIsAHelperCall` / `AnInterfaceImplementedOutsideTheSourcesIsAHelperCall` / `HelpersAreFollowedOneLevel` / `ACrossFileHelpersFactsPointAtTheCallSite` / `LinkedAndGeneratedFilesAreNeverFollowedOrFolded`
- `NoTestCodeRuns` / `NoAnalyzerOrGeneratorIsLoaded`
- `TheResultDoesNotDependOnParallelism`

**`Xping.Analyzers.DotNet.Tests`**
- `TheNewestTargetFrameworkBuildIsChosen` / `TwoBuildsOfTheTopFrameworkSkipTheProject` / `TheFrameworkComesFromTheRuntimeConfigFirst` (artifacts single-target `debug/`) / `ReferencesExcludeTheTestAssemblyAndReferenceAssemblies` / `FrameworkPacksComeFromTheRuntimeConfig` / `AnOlderTargetingPackIsFoundInTheNuGetFolder` / `AFrameworkNameThatIsAPathIsRefused` / `TheDotnetRootFollowsTheEnvironmentThenPathThenDefaults` / `ASelfContainedBuildNeedsNoPack` / `GlobalUsingsAreFoundWhenTheAssemblyNameDiffers` / `SymbolsComeFromTheBuildFolder` (`debug_net8.0` defines `DEBUG`) / `UnsupportedProjectsAreSkippedWithAReason`

**`Xping.Core.Tests`**
- `AGroupReadsSemanticFactsOnlyWhenEveryVersionHasThem` / `ALoneAddedTestUsesItsBlock` / `ApplyChangesOnlyUnchangedToModified` / `ABlockOnOneSideKeepsATestUnchanged`
- `TypeNamespacesThatDifferDoNotMatch` / `AMissingNamespaceMatchesAsToday`
- Config: `AnalysisSemanticIsReadFromTheBase`

**`Xping.Cli.Tests`** / **`Xping.Cli.IntegrationTests`**
- `SemanticAnalysisRunsOnlyInCheck` / `AnalysisSemanticFalseTurnsItOff` / `ASemanticFailureNeverFailsTheCommand` / `XPD091NamesTheProjectsAndReasons`

**Performance.** Inside `analysis`'s 10 s target (Spec 038 §7.1), with the syntax work: semantic adds at most **4 s p95** on Q24's typical PR (15 test files in at most 2 projects of up to 1 500 files), on 2 CPUs, cold process, as Spec 009 §5.2 measures, and stays under Spec 009 B3's 1 GB with the rest. Phase 2 measures it on this repository's largest test project and on Spec 009 §3's product-shaped repository (built with the SDK its `global.json` pins), records the numbers here and sets §5.1's caps from them. A miss lowers the caps; it never adds a time limit. These are the first numbers: Spec 009 doesn't cost semantics (Spec 009 §2).

## 14. Code changes

| Where | Change |
|---|---|
| `Xping.Analyzers.CSharp/Semantic` (new) | `SemanticAnalysis`, the compilations (§5.3, §6), and the semantic implementations of `HelperResolver`, the name lookup (Spec 014 §5.2, shared with `ConstantValues`), the entry-point check and the argument classifier, behind the internal seams Specs 013–016 already name. |
| `Xping.Analyzers.CSharp/Assertions` | Tables gain `types` (§7.4); `RowMatcher` asks the classifier for `other` arguments. |
| `Xping.Analyzers.DotNet` | `ProjectBuilds` (§5.1–§5.2); Spec 070 §4 if not built. |
| `Xping.Core/Facts` | `ProjectBuild`, `ProjectBuildSkip`, `SemanticSkipReason`, `ProjectSources`, `SemanticFacts.Apply`; `TestFacts.Semantic`; `typeNamespace` on mock, construction and class under test; `TypeNames.Matches` takes namespaces; `FactsJson` writes and reads the block. |
| `Xping.Core/Config`, `schema/config.schema.json` | `analysis.semantic` (§8). |
| `Xping.Cli` | `DiffRequest.Semantic`; `DiffPipeline`'s constructor takes the variable getter (`Func<string, string?>`, from `IEnvironmentVariableProvider`) and the two steps of §11; XPD091 from `SemanticResult` and `SemanticApplied`. |
| `Xping.Core/Diagnostics`, `docs/reference/diagnostics.md` | XPD091. |
| `samples/semantic/`, `samples/README.md`, `Xping.slnx`, `Directory.Packages.props` (fixture versions under the `Fixtures` label) | §12. |
| Docs | `docs/reference/`: what semantic analysis needs (build output in the same job), what it changes, how to turn it off. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Building, restoring or running anything; reading a binlog (Spec 009 §1); MSBuild evaluation.
- New rules or levels. This spec changes inputs to XP001–XP004 and XP009, not their logic.
- Test identity (Specs 012, 070) and `disabled` facts.
- Tests in unchanged files that call a changed helper (pre-spec §11.1).
- Following helpers in referenced test-utility projects (O4), F# and VB, .NET Framework and .NET Standard test projects.

## 15. Decisions

| Question | Decision |
|---|---|
| Base side | Compiled from the head's references with the changed files swapped, only when no build input changed (§6). Requiring a base build would double CI; comparing semantic head facts with syntax base facts would read every gap the head closes as a change. |
| Per-test or per-group | A version is semantic when it binds; a group reads semantic facts only when every version does (§7.2). A rule never compares the two kinds. |
| Change the extractors or add a layer | The same extractors run twice with different resolvers (§7). No second set of patterns to keep in step. |
| Which tests | Only those in changed files, both sides (§4). Whole-repo semantics is Spec 012's identity scan's job, and Spec 070 covers it from metadata. |
| References | The test build's own folder plus the targeting pack named by `runtimeconfig.json`, from the SDK's `packs/` or the NuGet packages folder (§5.2). The NuGet folder is read only for targeting packs: package references come from `bin/`, because `project.assets.json` belongs to the restore and is often gone in the job that runs `check`, while `bin/` is what the tests ran from. |
| Constants from DLLs | Never folded (§7.6): the base would read the head's value. |
| Source files | SDK default globs plus literal `Compile` items, no MSBuild (§5.3). A mismatch costs binding errors, which fall back. |
| Time limit | None; caps by count (§5.1). Time limits would make findings depend on the runner. |
| Where it lives | `Xping.Analyzers.CSharp` (Roslyn); build discovery in `Xping.Analyzers.DotNet` with Spec 070's; the CLI composes them. |
| On by default | Yes, with an off switch read from the base (O3). |
| Class-under-test flag (Spec 018) | Unchanged: production files' declared types have no semantic model. |

## 16. Risks

- **Findings depend on build output.** `check` before the build, or in a job that only downloads results, runs syntax-only and may report what the semantic run wouldn't (or miss what it would). XPD091 says so; docs tell teams to run `check` after the build in the same job.
- **Stale build output** (`check --local` after editing a package reference without building): references from another state. Two builds of the top framework skip the project (§5.2); a single stale one is used. Wrong types fail to bind and fall back; a member whose meaning changed but still binds is read as the stale DLL says. The build-input check sees only the diff, not the working tree's age.
- **An evasion by binding errors.** A PR can keep a test unbound on purpose (a helper only a source generator provides) and get syntax facts, where today's gaps apply. No worse than today; Spec 065 or early teams show whether it happens.
- **Source-list mismatch** (§5.3): `Compile` items set in `Directory.Build.props`, `#if` symbols from props files, conditional items. Binding errors, then fallback, so recall drops; a file compiled that the build doesn't compile could bind a name to the wrong declaration only when two declarations collide, which is a compile error, so unbound.
- **Cost on large projects.** Compilation grows with the project, not the diff. The caps bound it; a large monorepo test project may be skipped (`sizeCap`).
- **Expected type names** (§7.4) are confirmed in phase 2; a difference changes this spec in the same PR.

## 17. Changes to other specs

None now: Specs 003, 009, 016, 031 and 038 already point here, and nothing above contradicts a built spec. When built, in the PR that changes the behaviour (AGENTS.md):

- **Spec 003** §2: the tie-breaker for facts sharing a call-site span (§7.3); §3.2: the `semantic` block; §3.3: `viaHelper` may name a helper in another file of the project, whose facts take the call site's span; §3.4, §3.5: `typeNamespace`; §12: same-named types resolved when semantic facts are read.
- **Spec 017** §6.1: equality leaves out the `semantic` block (§7.1); `SemanticFacts.Apply` may turn `unchanged` into `modified` (§7.2).
- **Spec 005** §6.5: `analysis.semantic`; `schema/config.schema.json`.
- **Specs 013** §4.2–§4.4, §5.3, §12; **014** §5.2, §10, §16; **015** §9; **016** §9.5, §15: what the semantic resolvers answer (§7).
- **Spec 028** §15 and **029** §16: helpers in the project's own sources are followed when semantic facts are read.
- **Spec 027** §5.4, §9: `DiffRequest.Semantic` and the two steps in `DiffPipeline.Analyze` (§11).
- **Spec 028** §9.1: a location from a cross-file helper's assertion is its call site.
- **Specs 038** §4.3, §7.1, §6.2 and **039**: the analysis step and its exception (§9).
- **Spec 012** §9 and **070**: nothing; the identity paths stay as they are.

## 18. Open points

- **O1. The trigger** (§3). Recommended: §3's two conditions (census over 5 % without a workaround, or `needsSemantics` at least 25 % of a rule's errors). The alternative is to build it before launch regardless, for the precision holes an agent can use (the do-nothing helper), at size L.
- **O2. Free or paid?** Pre-spec §10 lists "deep semantic C#" as a paid rule-pack candidate. Recommended: **free (MIT)**. It adds no rule; it makes the free core rules XP001–XP004 more precise, and paid precision for free rules would be odd. Paid keeps it out of `xping` and puts it in `xping-pro` (Spec 075).
- **O3. On by default?** Recommended: **yes**, with `analysis.semantic: false` read from the base. The cost is findings that depend on whether the build ran (§16), which XPD091 shows. The alternative is opt-in, which most teams would never turn on.
- **O4. Helpers in referenced test-utility projects** (`Acme.Tests.Common`). Recommended: **not now**: their source would need its own base and head versions and project rules. They keep Spec 013 §12.3's name rule. Revisit if Spec 065 or early teams show misses there.

## 19. Implementation phases

Built on `feat/spec-071-semantic-csharp-analysis` off `main`, one branch per phase (`phase/spec-071-semantic-csharp-analysis/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §13 | Depends on |
|---|---|---|---|---|
| 1. Builds | `1-builds` | §5.1–§5.2: `ProjectBuilds`, Spec 070 §4 if not built; §11's records. | `Xping.Analyzers.DotNet.Tests`. | — (Specs 011, 012 built) |
| 2. Compilations and resolvers | `2-resolvers` | §5.3, §6, §7.1, §7.3–§7.7: the compilations, the semantic resolvers, the `semantic` block, `typeNamespace`; §12's fixtures; §7.4's names confirmed; §13's performance measured and the caps set. | `Xping.Analyzers.CSharp.Tests`; Core `TypeNames` tests. | 1 (Specs 013–016 built) |
| 3. Wiring | `3-wiring` | §4, §7.2, §8–§10: `SemanticFacts.Apply`, the config key, the CLI step, XPD091; §17's spec updates; reference docs. | Core and CLI tests. | 2 (Specs 017, 028, 038, 039 built) |

Phase 2 carries the risk: write `SemanticFactsNeverChangeTestsNamesSpansOrBodies` and `ABoundTestWithoutHelpersGetsTheSameFactsAsSyntax` first, so the semantic path is proven equal to syntax wherever syntax had no gap.

## 20. Acceptance criteria

- Every test of §13 passes, `SemanticFactsNeverChangeTestsNamesSpansOrBodies` and `ABoundTestWithoutHelpersGetsTheSameFactsAsSyntax` (at least 90 % of fixture tests bound) included.
- Without build output, or when the semantic path fails, every finding equals what Specs 013–016 give by syntax, and the command never fails because of it.
- Xping never builds, restores, downloads or runs anything, and loads no analyzer or source generator.
- §13's performance is recorded: at most 4 s p95 added on Q24's typical PR on 2 CPUs, cold process, within Spec 009 B3's memory limit.
- §17's changes to other specs are made.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
