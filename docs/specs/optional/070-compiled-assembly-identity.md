---
spec: "070"
status: on-hold
depends_on: ["002", "011", "012", "020", "021", "023", "038", "039", "040", "061"]
---

# Spec 070: Compiled-Assembly Identity Fallback

> **On hold (2026-12-03): optional.** It is optional (work-breakdown section 7) and waits on demand or a decision, not on build work (PR #138). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §7; Q12 and its amendment, Q13). This file says exactly what to build. Optional: built by demand after about 10 active teams (milestone M6), unless open point O1 promotes it.
> Contract: a second producer of Spec 002's fingerprint lookup pairs, read from compiled test assemblies with `System.Reflection.Metadata` (§4–§5); the rule that merges them with Spec 012's source scan (§6); and **display-name recovery**, which joins a result printed under a custom name to its method (§7). Code: a new project `Xping.Analyzers.DotNet`, `IdentitySources` in `Xping.Core/Facts`, small changes to `IFingerprintLookup`, `FingerprintLookup`, `ResultName` (`Xping.Session/Identity`) and `ResultIdentities` (`Xping.Evidence`).
> One new diagnostic: XPD090 `AssemblyScanIncomplete` (info, §9). No new exit code, option, config key, schema field or package: `System.Reflection.Metadata` is in the .NET 10 shared framework, and `Xping.Session` already pins it.

## 1. Summary

TRX and JUnit carry no fingerprints. `record` and `check` get them from a syntax-only scan of the test sources (Spec 012 §9). Some tests are out of that scan's reach, and their results stay keyed by name. Others are printed under a custom display name, so their results join nothing at all (Spec 002 §4.3 step 4). The build output already holds the facts that would fix both: every test method, its attributes with constants resolved, and exact base types. This spec reads them:

- finds the test assemblies the build wrote, without running anything (§4);
- reads each one **metadata-only**: tests, run names, declaring names, fingerprints and method-level display names (§5);
- adds those entries to Spec 002's lookup only where the source scan has none, so a C# test the scan sees keys exactly as today (§6);
- maps a result printed under a method-level display name back to its method, so JUnit and TRX of one run give the same key (§7).

Rules of thumb, as Spec 002 §1: **a missing entry costs a fingerprint key; a wrong one mixes two histories.** So the scan **never executes test code** (no `Assembly.Load`, no reflection over loaded types), **the source scan wins** wherever it has an answer, and anything ambiguous gives no entry.

## 2. Conventions

As Spec 002 §2 and Spec 012 §2. Also:

| Term | Meaning |
|---|---|
| Test assembly | A managed PE file (`.dll`, or `.exe` for .NET Framework) built from a project in the repository that references a test framework assembly (§4.4). |
| Assembly scan | One pass over every test assembly found (§4), producing `AssemblyScan` (§5.7). |
| Source scan | Spec 012 §9's `IdentityScan`. |
| Display entry | `(run class, text) → method`: a name a runner prints instead of the method's (§5.5). |
| Simple name | An assembly's name without path, extension, version or culture (`Acme.Shop.Tests`). Compared ordinal, ignoring case (Spec 021 §5.3: VSTest lowercases `storage`). |

## 3. What the source scan misses

| Gap | Today | With this spec |
|---|---|---|
| Method-level display name (`[Fact(DisplayName = "…")]`, `[TestMethod(DisplayName = "…")]`) reported by a writer that prints only the display name (xUnit's own JUnit writers; JunitXml.TestLogger for MSTest) | Run name `Class.Checkout works`: joins nothing, and a key different from the TRX key of the same test (Spec 002's documented exception) | Joined to the method (§7): same key as TRX, fingerprint included |
| Test attributes derived from a framework one (`[IntegrationFact] : FactAttribute`, Spec 012 §4.2) | Not a test: FQN key | A test: the attribute's base type is in metadata (§5.2) |
| Base class in a package, a production folder, a project-level `<Using>`, or two same-named bases (Spec 012 §7.3) | Inherited test not followed: FQN key | Followed exactly through metadata (§5.3) |
| Tests the scan can't read: F# and VB, generated sources outside the tracked tree (`obj/`), regions P4 drops (Spec 012 §3.2), files over 1 MiB | No entry: FQN key | Entries from the assembly (§5) |
| F# double-backtick names (`` ``adds an item`` ``) | Not a C# identifier, so "not recovered": joins nothing | Display entry for the method's own name (§5.5) |

What it does **not** change: a C# test the source scan sees keeps exactly the scan's answer, including "no fingerprint" for a non-literal value (Spec 012 §6.1, XPD026) and the fingerprint of a comment-only marker, which no assembly holds (§6). Per-case custom names (NUnit `TestName`, MSTest `DataRow.DisplayName`) keep their own keys (§5.5). SDK sessions are keyed by the SDK and never re-keyed (Spec 002 §1).

**How common is the gap?** Spec 002's fixtures can't say. Of the 176 entries in `samples/identity/cases.json`, 9 are reported by some writer only under a custom name: 5 method-level (this spec joins them) and 4 per-case (it doesn't). But those sources are an edge-case catalog (21 entries are display-name edges by design), not a sample of real code. The other gaps don't appear at all: every fixture source is C# that the scan reads. So the fixtures neither show the gap is common nor rule it out, and the spec stays optional (open point O1).

## 4. Finding test assemblies (`TestAssemblies.Find`)

### 4.1 When

Exactly when the source scan runs (Spec 012 §9.1): `record` and `check` (CI and `--local`, so `capture`'s import too), only when the result listing has a JUnit or TRX file (`ResultListing.HasJUnitOrTrx`). Batch mode (Spec 027) imports no results and doesn't scan. The two scans run in parallel; both are timed to `analysis` (Spec 038 §7.1).

### 4.2 Projects

```
git ls-files -z --cached --others --exclude-standard -- '*.csproj' '*.fsproj' '*.vbproj'
```

through `GitRunner` (Spec 011 §9), as Spec 012 §9.2 lists test files. No classification: a test project needn't sit under a test glob, and §4.4's filter is cheap. For each project file, its **assembly name** is the text of an `<AssemblyName>` element in a `<PropertyGroup>` that is a direct child of `<Project>` (not inside a `<Target>`), when there is exactly one such element, it has no `Condition` on itself or its group, and its text holds no `$(`; otherwise the file name without extension. Names set in `Directory.Build.props` aren't seen (§15). A project file that isn't well-formed XML keeps its file name.

### 4.3 Candidate files

For a project in folder `P` with assembly name `N`, the candidates are the files named `N.dll` or `N.exe` (ordinal, ignoring case) in:

- `P/bin/` and up to three folder levels below it (`<config>/<tfm>/<rid>/`, the layouts `DotNetOutputs.Parse` reads, Spec 020 §5.3);
- `<A>/artifacts/bin/<project name>/` (the project file name without extension) and one level below it, for every folder `A` from the project's own folder up to the repo root that holds the project file or a `Directory.Build.props` (MSBuild's default `ArtifactsPath` is beside the file that sets `UseArtifactsOutput`; the artifacts output layout, Spec 061 §6).

`obj/`, `ref/`, `refint/` and `publish/` folders are not entered: they hold intermediate or reference copies, or copies of the same build. Symlinks aren't followed. Paths are sorted ordinal before reading, so the scan doesn't depend on the file system's order.

No other folder is searched: a build with `-o <dir>`, a custom `OutputPath` or `BaseOutputPath` has no candidates (O3). Xping never builds anything.

### 4.4 Which files are test assemblies

Each candidate is opened read-only (`FileShare.ReadWrite | FileShare.Delete`) and read with `PEReader`:

- **No metadata** (a native apphost `N.exe`): skipped silently.
- **Unreadable** (an IO error, a bad PE or metadata image, over 128 MiB): skipped, counted for XPD090 by reason.
- **A reference assembly** (`System.Runtime.CompilerServices.ReferenceAssemblyAttribute` on the assembly): skipped silently.
- **Not a test assembly**: its assembly references name none of `xunit.core` (xUnit v2), `xunit.v3.core` (v3), `nunit.framework`, `Microsoft.VisualStudio.TestPlatform.TestFramework`, `MSTest.TestFramework` (MSTest) *(expected; phase 1 confirms each name against the fixture builds of §11 and corrects this list)*. Skipped silently: a production project's DLL.

Copies of one build are read once: candidates with the same module version ID (MVID) are deduplicated, keeping the first path in ordinal order. `Scan` sorts its input itself, so the copy kept, and the folder its dependencies come from, never depend on the caller's order. Two different builds of one project (`Debug` and `Release`, `net8.0` and `net10.0`, or a stale one) are both read; §6 keeps their entries only when they agree.

## 5. Reading an assembly (`AssemblyIdentityScanner`)

### 5.1 Metadata only

Only `System.Reflection.Metadata` (`PEReader`, `MetadataReader`, blob and signature decoders). Never `Assembly.Load*`, `MetadataLoadContext`, `Activator`, or any API that runs a static constructor, a module initializer or an attribute constructor. Attribute values are decoded from their blobs; a blob that can't be decoded (an enum argument from an assembly that isn't there, a malformed blob) gives no value for that attribute, never an exception out of the scan. Metadata is untrusted input (a PR's build); `System.Reflection.Metadata` reads it without executing it, and every read is bounds-checked by the library. Any exception other than cancellation while reading one assembly (`BadImageFormatException`, or an argument or invalid-operation exception from a decoder on an odd blob) drops that assembly's entries and counts it as unreadable (`BadImage`); the other assemblies are unaffected.

### 5.2 Test methods

A method is a test when one of its custom attributes has a type whose full name, or the full name of one of that type's base types (resolved as §5.3), is in this table. Names, not types: nothing is compared by assembly identity, and the SDK is never referenced (AGENTS.md).

| Framework | Makes a method a test | Concrete class needs |
|---|---|---|
| `xunit` | `Xunit.FactAttribute` (covers `Theory` and every extension that derives from `Fact`) | nothing |
| `nunit` | `NUnit.Framework.TestAttribute`, `TestCaseAttribute`, `TestCaseSourceAttribute`, `TheoryAttribute`, `CombinatorialAttribute`, `PairwiseAttribute`, `SequentialAttribute` | nothing |
| `mstest` | `Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute` (covers `DataTestMethod`, `STATestMethod`, `UITestMethod`) | `…UnitTesting.TestClassAttribute` or a type derived from it |

The table mirrors Spec 012 §4.2's, with full names; a change to one changes the other. **Parameterized** is true when the method's signature has at least one parameter (Spec 012 §4.4). As Spec 012 §4.1, only methods of classes count: value types and interfaces are skipped, and so are compiler-generated types and methods (a name containing `<`, which covers local functions such as `<Outer>g__Local|0_0`).

### 5.3 Classes, bases and inheritance

Same rules as Spec 012 §7.2, read from metadata instead of resolved by name:

- A test declared in class `D` runs on every **concrete class** `C` in the test assembly that is `D` or derives from it: not abstract (a static class, abstract and sealed in metadata, counts for the tests it declares itself: F# modules, static test classes), and for `mstest` with the class marker on `C` itself. A generic `C` counts, as in Spec 012.
- A class that declares a method with the same name as an inherited test drops that test for itself and its subclasses.
- **Base types are exact.** A `TypeDefinition` is in the same module. A `TypeReference` is resolved through its resolution scope: an assembly reference opens `<simple name>.dll` (or `.exe`) **from the test assembly's own folder** (the build copies dependencies there), metadata-only, following `ExportedType` forwarders; a nested reference goes through its enclosing type. A `TypeSpecification` (a generic instantiation) resolves to its generic type definition. A base that can't be resolved (the assembly isn't in the folder, or doesn't define the type) is not followed: those inherited tests give no entries, which is coarse and never mixed. **The walk ends quietly at the core library**: a type reference whose assembly is the core library (`System.Runtime`, `mscorlib`, `netstandard`, `System.Private.CoreLib`) or whose namespace is `System` or starts with `System.` is never opened. A framework-dependent build has no core library in its folder, and `System.Object`, `System.Attribute` and their kin hold no tests. Only an unresolved **class** base outside those counts for XPD090; an unresolved attribute base just means "not a test attribute". Cycles and chains over 32 steps stop the walk, for classes and attributes alike.
- Dependency assemblies are opened only when a base type or an attribute type needs them, each at most once per folder, and give no entries of their own. A dependency file that can't be read (no metadata, truncated, any exception while reading it) counts as missing: that base isn't followed (`BasesNotFollowed`), that attribute isn't a test attribute, and the test assembly's other entries stay. §5.1's per-assembly rule applies only to the test assembly's own file.

### 5.4 Names

- The **class name** is built with `TestNames.Build` (Spec 002 §4.2) from the outermost declaring type's namespace and the chain of declaring types, outermost first, each metadata name split into its name and arity (`` Base`1 `` → `Base`, 1). So nested types join with `+` and generics are in arity form, exactly as the source scan writes them.
- The **method name** is the metadata name (F# keeps spaces and punctuation of a double-backtick name).
- Each entry: `RunName` = concrete class + `.` + method; `Entry` = `FingerprintEntry(fingerprint or null, declaring class + "." + method, parameterized)`, as Spec 012 §9.4. Every test gives entries, with or without a fingerprint.

### 5.5 Display entries

For each test and each concrete class it runs on, the scan adds display entries `(run class, text, method, parameterized)`:

- **Method-level display name.** xUnit: the named argument `DisplayName` (a string) on a `Fact`-derived attribute. MSTest: the named argument `DisplayName`, or, only when the constructor's declaring type is `…UnitTesting.TestMethodAttribute` or `DataTestMethodAttribute` itself (a derived attribute's string may mean anything, `[OwnerTest("alice")]`), the positional string of a constructor whose signature (read from the attribute's `MemberReference` or `MethodDefinition` blob, as §5.6) is exactly one `string` parameter: MSTest 3's `TestMethodAttribute(string displayName)`. MSTest 4's `(string callerFilePath, int callerLineNumber)` has two, so its string is never read (`samples/identity/mstest4/src/Plain.cs`, and the `cases.json` entry `TestMethod("Checkout works")`). NUnit has no method-level name. Two different display names on one method give none.
- **A method name that isn't a C# identifier** (F# double-backtick names): the method name itself.

A display text that **is** a C# identifier could be another method's real name, which a TRX result prints. So such an entry is recorded only when the concrete class's base chain was followed to the end (§5.3) and no method declared on the class or any of its bases (tests or not) has that name; otherwise it is dropped. A result for a test the scan couldn't see is then never re-keyed to the display name's method.

`text` is trimmed, with whitespace runs collapsed to one space (as Spec 002 §4.3 step 4); empty gives no entry. **Per-case names never join** (NUnit `TestCase.TestName`, MSTest `DataRow.DisplayName`, xUnit data-row names, names set at run time): mapping them to the method would give every case the same key, and Spec 002 §7 would then mark them indistinct and drop their history, where today each keeps a stable key of its own. The static ones (the `TestName` and `DisplayName` named arguments, NUnit templates with `{` left out) are recorded as **blockers**: display entries with no method, so a row printed `Checkout works` is never joined to another method whose method-level display name is `Checkout works` (§7.1).

### 5.6 Fingerprints

A method's custom attributes whose type's **simple metadata name** passes `FingerprintAttributes.IsMatch` (Spec 002 §6.2; the namespace is a separate metadata field, so no qualifier needs dropping). Its value is the **first fixed argument** when the constructor's first parameter is `string` (read from the constructor's signature, which needs no other assembly), then `Fingerprints.Normalize` (trimmed; blank is missing). Named arguments (`Value = "…"`) aren't read, as Spec 012 §6.1. Several attributes go to `FingerprintMarkers.Resolve(natives, [])`: equal values count once, disagreeing ones give no fingerprint. No XPD007: like the source scan, the assembly scan covers the whole repository and stays silent about tests outside the diff (Spec 012 §6.4).

Constants are already values in metadata, so `[TestFingerprint(Ids.Checkout)]` reads as its value. That matters only for tests the source scan can't see (§6): Spec 033's `git grep -F` lookup can't see them either, and they aren't analyzed for findings.

### 5.7 Contract

```csharp
// Xping.Analyzers.DotNet
public static class TestAssemblies
{
    // §4.2–§4.3: candidates with the project each came from, sorted ordinal by path. Reads the file system and git; no PE reading.
    public static Task<IReadOnlyList<TestAssemblyCandidate>> FindAsync(GitRunner git, string repoRoot, CancellationToken ct);
}

public static class AssemblyIdentityScanner
{
    // §4.4–§5.6. Reads only the given files and dependencies from their folders. Deterministic:
    // the result doesn't depend on the order of paths or on parallelism.
    public static AssemblyScan Scan(IReadOnlyList<TestAssemblyCandidate> candidates, CancellationToken ct);
}

// ProjectPath: repo-relative project file. UnscannedLanguage: a .fsproj or .vbproj.
public sealed record TestAssemblyCandidate(string Path, string ProjectPath, bool UnscannedLanguage);

// Xping.Core/Facts, beside IdentityScan (Spec 012 §9.3)
public sealed record AssemblyScan(
    IReadOnlyList<AssemblyScanEntry> Entries,       // by run name, assembly, declaring name, fingerprint (none first), parameterized; distinct
    IReadOnlyList<DisplayNameEntry> DisplayNames,   // by run class, text, method; distinct
    IReadOnlyList<string> Assemblies,               // simple names of the test assemblies read, distinct, ordinal ignoring case
    IReadOnlyList<string> Candidates,               // simple names of every candidate file (§4.3), read or skipped
    int Tests,
    IReadOnlyList<AssemblySkip> Skipped,            // unreadable candidates (§4.4), ordinal by path
    int BasesNotFollowed);                          // unresolved class bases outside the core library (§5.3)

public sealed record AssemblyScanEntry(string RunName, string Assembly, bool FromUnscannedLanguage, FingerprintEntry Entry);  // flag from the candidate
public sealed record AssemblySkip(string Path, AssemblySkipReason Reason);  // IoError, BadImage, TooLarge
```

`DisplayNameEntry` lives in `Xping.Session/Identity` (§7.1).

## 6. Merging with the source scan (`IdentitySources.Merge`)

`IdentitySources.Merge(IdentityScan? source, AssemblyScan? assemblies)` in `Xping.Core/Facts` returns the pairs for `FingerprintLookup.From` (Spec 002 §6.3). Grouped by the open form of the run name (`TestNames.Open`):

1. A run name the source scan has entries for keeps **only the source entries**. The assembly entries for it are dropped, so the scan's rules stay in charge of C#: a non-literal fingerprint stays missing, and a comment marker (absent from every assembly) keeps its value.
2. **Except** when the assembly entries for that run name come from **two or more assemblies** (by simple name) **and** either one of those assemblies is **unscanned**, or their entries disagree on the declaring name or the parameterized flag (fingerprints aside). An assembly is unscanned when it was built from a `.fsproj` or `.vbproj` (§4.2), or when the source scan has entries for none of its run names (a C# project outside the test globs). Then the source and the assembly entries are all kept, so the lookup sees the ambiguity and gives no fingerprint. Without this, a C# test and an F# test with the same run name in two projects would share the C# fingerprint, because the source scan sees only one of them. One C# file linked into two test projects (a `net48` and a `net10.0` project with different assembly names) is not caught: both entries agree, so the source keeps its answer, a comment-marker fingerprint included.
3. A run name the source scan has no entry for takes the assembly entries. Two builds of one project that disagree (a stale `Debug` beside a fresh `Release`) give two different entries for one run name, so no fingerprint: coarse, never mixed.

Display entries come only from assemblies; the source scan has none. `FingerprintLookup.From(pairs, displayNames)` takes both.

Either scan may be absent (no TRX or JUnit; no project files; nothing found): `Merge` then returns the other's pairs, or none. With no assembly entries the lookup behaves exactly as today.

## 7. Display-name recovery

### 7.1 The lookup

```csharp
public interface IFingerprintLookup
{
    FingerprintEntry? Find(string runName, bool hasCaseId);                    // unchanged

    // The method a runner printed as displayText on runClass, or null when unknown or ambiguous.
    // runClass is compared in its open form; parameterized must equal the method's.
    string? FindMethod(string runClass, string displayText, bool parameterized);
}

// Method null: a blocker (a per-case name, §5.5), which joins nothing and makes the text ambiguous.
public sealed record DisplayNameEntry(string RunClass, string Text, string? Method, bool IsParameterized);
```

`FingerprintLookup.FindMethod` returns the method when exactly one distinct method has that `(open run class, text)` across every display entry, and its `IsParameterized` equals the argument. It returns null when two methods share the text, when a blocker has it, and when the text is also the name of a **different** test method of that class in the lookup's entries: there the printed name could be either (TRX prints method `Checkout`, xUnit's JUnit prints `Foo`'s display name `Checkout`), and the result keeps today's reading.

### 7.2 In `ResultIdentities.Builder`

Applied only when the builder has a lookup and `parseCase` is true (a .NET result, Spec 020 §5.1). `ResultName` gains `RunClass` and `Text`: the report's class column and method text after Spec 002 §4.3 step 1 only (trimmed, unescaped, `<class>.` prefix dropped, whitespace runs collapsed), both set by `TestNames.FromResult`. Neither goes through step 2's class split, and `RunClass` is never found by splitting `RunName`: an F# method name may hold a `.` (``Order.total``). Steps 1, 3 and 4 below use them; step 2 keeps `FromResult`'s own class and method.

Let `D` be the display name after the same normalization (undo the writer's escaping, trim, drop a `<RunClass>.` prefix, collapse whitespace runs). TRX's `testName` is the display name while its `TestMethod name` is the method, so `D` and `Text` differ there; JUnit writers that print only the display name give `D` = `Text`.

1. **Whole name.** `FindMethod(RunClass, Text, parameterized: false)` gives `m`: the run name is `RunClass.m` and the method is recovered.
2. Otherwise `TestNames.FromResult`'s result as today. A recovered method stays as it is.
3. **No case for a whole display name.** When the result's method (from step 1 or 2) is the one `FindMethod(RunClass, D, parameterized: false)` returns, **no case ID** is parsed and the lookup gets `hasCaseId: false`: the whole text is the name. So `[Fact(DisplayName = "Checkout (happy path)")] void Foo()` gives `RunClass.Foo` with no case from TRX (method `Foo`, display name `Checkout (happy path)`) and from xUnit's JUnit (step 1) alike, never case `happy path` (the misreading Spec 002 §4.3 step 5 accepts), and keeps its fingerprint.
4. **Name with arguments.** A result whose method wasn't recovered: `FindMethod(RunClass, <FromResult's method text>, parameterized: true)`, where that text is `Text` with its trailing argument list and the whitespace before it dropped (Spec 002 §4.3 steps 2–3). A match gives run name `RunClass.m`, recovered, with the case ID parsed from the display name as today (§5.1 there ignores the text before the list). xUnit `Priced item(qty: 1, sku: "a")` → `PricedItem`, case `1,"a"`; MSTest `Priced named (1,"a")` → `PricedItemNamed`, case `1,"a"`.
5. Otherwise nothing changes.

Then `Find` runs on the run name as today. `displayName` stays raw. A recovered result's key is the one its TRX result gets: the same run name and the same case ID.

## 8. Commands

`check` (Spec 038 §4.4), `check --local` (Spec 039) and `record` (Spec 040 §4.5) share `ResultStage`. Its step 2 becomes:

2. When the listing has a JUnit or TRX file: the source scan (Spec 012 §9) and, in parallel, `TestAssemblies.FindAsync` then `AssemblyIdentityScanner.Scan`. `IdentitySources.Merge`, then `FingerprintLookup.From(pairs, displayNames)`. XPD027 as today; XPD090 for skipped files and unfollowed bases (§9).

After `ImportAsync`, when the repository has at least one project file (§4.2): the simple names of `identity.assembly` over executions imported from JUnit and TRX files, minus the simple names of **every candidate file found** (§4.3, read or skipped), are the **assemblies without build output**. A candidate skipped as unreadable is reported as such (its reason), never as missing. Non-empty → XPD090 names them. An assembly scan error other than §4.4's per-file skips (git failing in §4.2) is XPD090 with the reason, and the run continues with the source scan alone: the fallback never fails a command.

## 9. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD090 | `AssemblyScanIncomplete` | info | Once per run, when the assembly scan skipped unreadable files (counts per reason, up to five paths), couldn't follow base types (count), couldn't run (the reason), or results name test assemblies it found no build output for (up to five names). Hint: ``tests the source scan can't see, and custom display names, stay keyed by name; run xping where the build output is``. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the existing sync test covers it. No per-test diagnostic: XPD005 already counts the tests without a fingerprint, and the scan reports nothing outside the diff (Q1).

## 10. Performance

- Assemblies are read in parallel (one task per distinct MVID). Entries are sorted after all reads, so the order of work never shows.
- Target: **under 1 s for 20 000 tests** across all assemblies, inside `analysis`'s 10 s with the source scan (Spec 038 §7.1). Reading the type, method and attribute tables of one assembly is linear and needs no other file unless a base or attribute type lives elsewhere.
- Phase 1 measures it on this repository's own test assemblies and on a generated 20 000-test assembly, and records the numbers here. If it misses, phase 1 profiles the scan and records the fix here. No cut may drop display entries or the per-assembly run names §6 step 2 needs: both come from assemblies the source scan fully covers too.

## 11. Fixtures (`samples/assemblies/`)

Fixture projects compiled by `dotnet build`, never run. Each sets `IsTestProject=false`, references only the framework packages that define the attributes (no test SDK, adapter or runner), and turns off analyzers and warnings-as-errors with a comment (the sources mirror customer test code, not ours). The test project references them with `ReferenceOutputAssembly=false` and finds their output through an `AssemblyMetadata` item MSBuild writes.

| Path | Content |
|---|---|
| `identity-xunit2/`, `identity-xunit3/`, `identity-nunit4/`, `identity-mstest4/` | Project files only: compile Spec 002's `samples/identity/<sources>/src/*.cs` and `Common.cs` (`identity-xunit3` defines `XUNITV3`), with the versions of `samples/README.md` (xunit 2.9.3, xunit.v3 4.0.3, NUnit 4.6.1, MSTest 4.5.3). |
| `mstest3/` | C#, MSTest 3 (the last 3.x, through `VersionOverride`, since central versioning pins MSTest 4 for the identity build): `[TestMethod("Checkout works")]` (the one-string `displayName` constructor), a derived attribute with a one-string constructor that isn't a display name, a data row under a method display name. Real report: `vstest-junit.xml`. |
| `gaps/`, `gaps-base/` | C#, xUnit v3: a test attribute derived from `FactAttribute`; an abstract fingerprinted test in `gaps-base` (another project, namespace brought in by a project-level `<Using>`) run by a concrete class in `gaps`; two same-named bases in different namespaces; a fingerprint from a `const`; a test under `#if A && !B` with `A` defined (a P4 lost region); `[Fact(DisplayName = "Checkout (happy path)")]`; a display name built from `nameof` and a constant; a class whose test `Foo` displays as `Checkout` beside a test method `Checkout`; a static constructor and a module initializer that would write a marker file. Real reports captured once by hand, as Spec 002 §10: `xunit-junit.xml` (in-process), `mtp.trx`, `vstest.trx`. |
| `fsharp/` | F#, xUnit v3: a module and a nested module, double-backtick names with and without parameters, a fingerprint attribute declared in the project by name. Real reports: `vstest.trx`, `vstest-junit.xml`. |
| `display-names.json` | For each `cases.json` entry a writer reports only under a custom name: the run name and case ID §7 must give (the 5 method-level ones join their method; the 4 per-case ones keep their Spec 002 run name). |

Package versions for the fixtures go in `Directory.Packages.props` under a `Fixtures` label. `samples/README.md` lists the folder. Unreadable files (text named `.dll`, a truncated PE, a native apphost) are made by the tests in a temp folder, not committed.

## 12. Tests

**`Xping.Analyzers.DotNet.Tests`** (new, mirrors the new project)
- `EveryFixtureCaseGetsTheSameEntryFromTheAssemblyAsFromTheSource` (the four identity builds against Spec 012's scan of the same sources: equal run names, declaring names, parameterized flags, fingerprints; the scan's P4 union includes `#if XUNITV3` tests, so `identity-xunit2` is compared without the cases none of whose reports is in an `xunit-v2/` file)
- `AnInheritedTestGetsOneEntryPerConcreteClass` / `AMethodHidingAnInheritedTestDropsIt` / `AnMSTestClassWithoutTheMarkerRunsNoTests` / `GenericFixturesGiveTheirOpenName`
- `ABaseClassInAnotherAssemblyIsFollowed` / `SameNamedBasesInTwoNamespacesAreToldApart` / `ABaseInAMissingAssemblyIsNotFollowed`
- `ADerivedTestAttributeMakesATest` / `CompilerGeneratedTypesAreSkipped`
- `TheFingerprintIsTheFirstStringArgumentMatchedByName` (all four spellings; `MyTestFingerprint` and a named property are not) / `AConstantFingerprintIsReadAsItsValue` / `TwoDisagreeingFingerprintAttributesGiveNone`
- `MethodLevelDisplayNamesAreRead` (MSTest 3's one-string constructor from `mstest3/`, not MSTest 4's caller info, not a derived attribute's string) / `AnIdentifierDisplayNameNeedsAFullyFollowedClass` / `LocalFunctionsStructsAndInterfacesAreNotTests` / `PerCaseNamesAreOnlyBlockers` / `AnUnreadableDependencyCostsOnlyItsBases` / `FSharpBacktickNamesBecomeDisplayEntries`
- `NoTestCodeRuns` (the `gaps` marker file is never written)
- `AFileWithoutMetadataIsSkippedSilently` / `UnreadableFilesAreSkippedWithAReason` / `AReferenceAssemblyIsSkipped` / `AProductionAssemblyIsNotRead`
- `IdenticalCopiesAreReadOnce` (MVID) / `TheScanDoesNotDependOnTheOrderOfFiles`
- `TestAssembliesAreFoundInBinAndArtifactsFolders` (temp repo: `bin/<config>/<tfm>/<rid>/`, `artifacts/bin/<project>/debug_net8.0/` at the root and beside a nested `Directory.Build.props`, a literal `<AssemblyName>`, one with `$(…)`; `obj/`, `ref/`, `publish/` and symlinks not entered)
- `AScanOfTwentyThousandTestsFitsTheBudget`: `[Fact(Explicit = true)]`, run by hand (§10).

**`Xping.Core.Tests`**
- `TheSourceScanShadowsTheAssemblyScan` / `AConstantFingerprintStaysMissingWhenTheSourceSeesTheTest` / `ACommentMarkedTestKeepsItsFingerprint`
- `AnAssemblyOnlyTestGetsItsFingerprint` / `ACSharpProjectOutsideTheTestGlobsCountsAsUnscanned` / `ARunNameInACSharpAndAnFSharpAssemblyGetsNoFingerprint` / `AFileLinkedIntoTwoProjectsKeepsItsSourceFingerprint` / `TwoBuildsThatDisagreeGiveNoFingerprint`

**`Xping.Session.Tests`**
- `ADisplayNameJoinsOnlyOneMethod` / `ABlockerMakesADisplayNameAmbiguous` / `ADisplayNameThatIsAnotherTestsNameIsNotJoined` / `TheParameterRuleAppliesToDisplayNames` / `DisplayNamesCompareByTheOpenClassName`

**`Xping.Evidence.Tests`**
- `MethodLevelDisplayNamesKeyLikeTheirTrxResults` (from `display-names.json`: each JUnit-only record's key equals the method's key from a TRX of the same build)
- `PerCaseCustomNamesKeepTheirOwnKeys` (NUnit `TestName`, MSTest `DataRow.DisplayName`)
- `AWholeDisplayNameIsNotReadAsACase` (`Checkout (happy path)` from the `gaps` TRX and JUnit reports: one key, no case, the fingerprint kept)
- `FSharpResultsJoinTheirMethods` (`fsharp/` reports)
- `JUnitOutsideADotNetSuiteNeverUsesDisplayNames`
- `WithoutAssemblyEntriesNothingChanges` (every Spec 020 and 021 golden unchanged)

**`Xping.Cli.Tests`** and **`Xping.Cli.IntegrationTests`**
- `TheAssemblyScanRunsOnlyForJUnitOrTrx` / `AnAssemblyWithoutBuildOutputGivesXPD090` / `AnAssemblyScanFailureNeverFailsTheCommand`
- `ModuleBoundaryTests` lists `Xping.Analyzers.DotNet` (Core, Session).

## 13. Code changes

| Where | Change |
|---|---|
| `src/Xping.Analyzers.DotNet` (new) | `TestAssemblies`, `AssemblyIdentityScanner`, the framework table (§5.2) as data like Spec 012's `TestAttributes.json`. References Core and Session. |
| `Xping.Core/Facts` | `AssemblyScan`, `AssemblyScanEntry`, `AssemblySkip`, `AssemblySkipReason`; `IdentitySources.Merge` (§6). |
| `Xping.Session/Identity` | `IFingerprintLookup.FindMethod`, `DisplayNameEntry`, `FingerprintLookup.From(pairs, displayNames)` and `FindMethod` (§7.1); `ResultName.RunClass` and `Text`, set by `TestNames.FromResult` (§7.2). Public API files updated. |
| `Xping.Evidence/ResultIdentities` | §7.2's steps; step 3 skips `WithDisplayNameCase` and passes `hasCaseId: false` to `Find`; `concreteClass` from `name.RunClass`, and the private `ClassOf` (last-`.` split) deleted. |
| `Xping.Cli` | `ResultStage` step 2 and the post-import check (§8). |
| `Xping.Core/Diagnostics` | XPD090; `docs/reference/diagnostics.md`. |
| `samples/assemblies/`, `Directory.Packages.props`, `Xping.slnx`, `samples/README.md` | §11. |
| `tests/Xping.Analyzers.DotNet.Tests` (new), `ModuleBoundaryTests` | §12. |
| Docs | `docs/reference/` identity page: what the build output adds, and that `record` needs it to give the same keys as a job that has it (§15). |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Per-case custom names (§5.5).
- `identity.source` from Portable PDBs (`SourceLocationLookup`, Spec 061): TRX gives no source today; a later change can fill it from the same assemblies.
- A per-assembly lookup. The key has no assembly (Spec 002 §3) and JunitXml.TestLogger names only a file, so the lookup stays by run name, and §6 step 2 handles two assemblies.
- Building, restoring or running anything; searching outside §4.3's folders.
- Findings from assemblies: rules read source facts only (Specs 012–016), and the integrity rules keep Spec 033's targeted lookup.

## 14. Decisions

| Question | Decision |
|---|---|
| How to read assemblies | `System.Reflection.Metadata` only; nothing loaded or run (§5.1). |
| Where assemblies come from | The build output of the repository's own project files, in `bin/` and `artifacts/bin/` (§4). No paths read from result files: the listing reads only file heads (Spec 023), and JunitXml.TestLogger writes only a file name. |
| Which wins, source or assembly | The source scan, per run name, unless the assemblies show the run name in two assemblies (§6). |
| Framework attributes | By full name through the base-type chain, so derived attributes count; the fingerprint attribute by simple name, as Spec 002 §6.2. |
| Constant fingerprints | Read as values, but only reach a key for tests the source scan doesn't see (§5.6, §6). |
| Display names | Method-level only, and F# names that aren't identifiers. Per-case names keep their own keys (§5.5). |
| Whole name before argument parsing | Yes: a known display name is never split into a method and a case (§7.2 step 1). |
| On by default | Yes, whenever the source scan runs. No option or config key (O2). |
| New project | `Xping.Analyzers.DotNet`: the reader is .NET-wide, not C#, and needs no Roslyn. |

## 15. Risks

- **Keys depend on build output being there.** A job with the build output keys a display-name test by its method; a job without it (a fan-in `record` that only downloads result files) keys it by its custom name. The two histories split, never mix; XPD090 names the assemblies it missed (O2).
- **One key change when this ships.** A JUnit-only test with a method-level display name moves from `fqn:Class.Checkout works` to its method's key. No alias covers it (Spec 002 §8 aliases only FQN → fingerprint), so its earlier history stays under the old key. Accepted (O4).
- **Stale builds.** A stale output beside a fresh one makes a run name ambiguous when they disagree (no fingerprint), and a stale output alone gives its old fingerprint to a test the source scan can't see. The second needs a test outside the scan whose fingerprint changed since that build; accepted.
- **A run name shared with an unbuilt project.** §6 step 2 sees two assemblies only when both were built. If a job builds only the F# project while a C# project declares the same run name with a fingerprint in source, the source entry wins and the F# result takes the C# fingerprint. The same happens today without this spec (the source scan alone); it needs two projects with the same namespace, class and method. Accepted.
- **`AssemblyName` set outside the project file** (`Directory.Build.props`) or custom output folders: no candidates, XPD090 names the assembly (O3).
- **A test assembly that references no framework assembly** (only a helper library's derived attributes) is skipped by §4.4's filter. Rare: tests almost always use the framework's asserts.
- **Derived attributes that set `DisplayName` in their own constructor** aren't seen: the value exists only at run time.
- **The display-name/method-name clash** (§7.1) keeps today's reading, so a JUnit result printed `Checkout` still joins method `Checkout` even if it was `Foo`. Same as Spec 002 §4.3 step 5.
- **Expected framework details** (§4.4's assembly names) are confirmed in phase 1; a difference changes this spec in the same PR.

## 16. Changes to other specs

None now: Spec 002 §6.2 and §6.3 already name this spec as the metadata producer and fallback, and nothing it adds contradicts a built spec. When built, in the PR that changes the behaviour (AGENTS.md):

- **Spec 002** §4.3 step 4 and §13: a custom display name joins its method when the lookup has a display entry (§7). §6.3: `FindMethod`, `DisplayNameEntry`, `From(pairs, displayNames)`. Work-breakdown acceptance criteria for Spec 002: the first documented exception narrows to per-case names.
- **Spec 012** §15: derived attributes, unseen bases and lost regions are filled from the build output when there is one.
- **Specs 038** §4.4 and §7.1, **039**, **040** §4.5: step 2 runs both scans; `analysis` includes the assembly scan. **Spec 038 §6.2**: an assembly scan failure is XPD090 and the run continues (§8), an exception to "a throw in `analysis` is XPD018, exit 70".
- **Spec 020** §5.1 and **021**: the importers pass `RunClass` and `Text` through `ResultName`; nothing else changes.

## 17. Open points

- **O1. Promote to core now?** Recommended: **no**. Spec 002's fixtures can't show prevalence (§3): they are an edge catalog, and every source is C# the scan reads. Measure first: Spec 065's dataset can count .NET repos with method-level `DisplayName`, JUnit-only result setups, derived test attributes and F# or VB test projects. Promote if those cover a large share of repos, or if early teams' XPD005 counts show many unfingerprinted tests the source declares.
- **O2. On by default, with no off switch?** Recommended: **yes**. The fallback is cheap and only adds keys where none were joinable; the cost is the split of §15 for teams whose `record` runs without build output, which XPD090 makes visible. The alternative is a config key (`identity.assemblies: false`) so those teams keep custom-name keys stable.
- **O3. Custom output folders?** Recommended: **not now**; add an `identity.assemblies` glob key when a team asks. Until then a build with `-o` or a custom `OutputPath` gets the source scan only, and XPD090 says so.
- **O4. Accept the one-time key change of method-level display-name tests** (§15)? Recommended: **accept**. The alternative is an alias from the custom-name key to the method key (a change to Spec 002 §8 and Spec 006's alias file), which buys back history that, for those tests, never joined source anyway.

## 18. Implementation phases

Built on `feat/spec-070-compiled-assembly-identity` off `main`, one branch per phase (`phase/spec-070-compiled-assembly-identity/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Reader | `1-reader` | §4, §5, §10: `Xping.Analyzers.DotNet`, the `AssemblyScan` records, fixtures of §11 with their captured reports; §4.4's expected assembly names confirmed; §10's measurement recorded. | `Xping.Analyzers.DotNet.Tests`. | — (Specs 011, 012 built [the equality test runs Spec 012's scan]) |
| 2. Joins | `2-joins` | §6–§9: `IdentitySources.Merge`, `FindMethod` and display entries, `ResultName` fields, `ResultIdentities` steps, `ResultStage`, XPD090; the spec updates of §16; reference docs. | Core, Session, Evidence and CLI tests. | 1 (Specs 020, 021, 038–040 built) |

Phase 1 carries the most risk: the equality test proves the assembly scan names every Spec 002 fixture exactly as the source scan does. Write it first, before the inheritance edge cases.

## 19. Acceptance criteria

- Every test of §12 passes, the equality test included: the assembly scan names every Spec 002 fixture exactly as the source scan does.
- Assemblies are read metadata-only: no `Assembly.Load`, no test code runs.
- The source scan wins wherever it has an entry, and anything ambiguous gives no entry (§6).
- §10's measurement is recorded: under 1 s for 20 000 tests, or the profile and fix recorded in §10.
- §16's changes to other specs are made.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
