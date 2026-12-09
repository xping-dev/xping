---
spec: "061"
status: done
depends_on: ["001", "002", "022", "024", "060"]
---

# Spec 061: Session Writer API for the SDK

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-061-session-writer-api-for-the-sdk). This file says exactly what to build, in this repository and in `xping-dev/sdk-dotnet`.
> Contract: the public API of the `Xping.Session` package (netstandard2.0), checked by a baseline file. No schema change: the SDK writes session v1 as Spec 001 defines it.
> No new diagnostic, exit code, config key, option or CLI behaviour.

## 1. Summary

`Xping.Session` holds the session model, the identity and signature rules, the environment key and the local store. The Xping SDK (`xping-dev/sdk-dotnet`) still carries its own older copy of most of it, and writes pilot-format files that this repository no longer reads (Spec 001 §6). The CLI's SDK input (Spec 022) assumes an SDK that writes v1 through this package.

This spec:

- makes public what the SDK needs to write a session and nothing else (§3), and checks the public API with a baseline file (§8);
- says what the SDK writes in every field, so its files select, stamp and key like the CLI expects (§4);
- moves the two remaining "read from the same variables" rules into `Xping.Session`, so the SDK and the CLI can't read them differently: the CI run (§5) and a test binary's assembly and target (§6);
- lists the changes in `sdk-dotnet` (§9) and replaces Spec 022's hand-written SDK fixtures with files the SDK wrote (§10).

Rule of thumb: **`Xping.Session` owns every rule that decides a stored value both sides must agree on** (identity, signature, environment, run, target, store location and file layout, repository-relative paths, serialization). **The SDK owns how it observes tests** (framework hooks, timing, retry detection, failure-site classification, configuration). Nothing in this repository references `Xping.Sdk.*` (AGENTS.md); the SDK references `Xping.Session`, never the reverse.

## 2. Conventions

As Spec 001 §2. Also:

| Term | Meaning |
|---|---|
| SDK | `xping-dev/sdk-dotnet`: `Xping.Sdk.Core` and its adapters (`Xping.Sdk.NUnit`, `.XUnit`, `.XUnit.V3`, `.MSTest`), netstandard2.0. |
| Public surface | Every public type and member of `Xping.Session`, as listed in its `PublicAPI.*.txt` files (§8). |
| Variables | Process environment variables through a lookup (`Func<string, string?>`), as Spec 024 §2. The SDK passes `Environment.GetEnvironmentVariable`; tests pass fixtures. |
| Test binary | The test assembly's file in its build output folder, never a shadow copy: the path the framework reports for the test assembly (xUnit `ITestAssembly.Assembly.AssemblyPath`, NUnit's and MSTest's test source path), else on .NET Framework `Assembly.CodeBase` converted to a path (`new Uri(assembly.EscapedCodeBase).LocalPath` when it is a `file:` URI; `CodeBase` itself is a URI and leaves `#` and `%` unescaped), else `Assembly.Location`. Shadow-copying runners (xUnit v2 on .NET Framework by default, Visual Studio, NCrunch) load the assembly from a temp folder, so `Location` alone would key the store, the root and the target by that folder. |

## 3. Public API (`Xping.Session`)

Already public and unchanged: the model (`TestSession`, `TestExecution`, `TestIdentity`, `SessionEnvironment`, `RunContext` and their parts), the builders, `SessionSchema`, `SessionProducer`, `SessionDocument`, `XpingSerializerOptions`, the identity helpers (Spec 002), `FailureSignatureBuilder`, `EnvironmentKey`. Spec 024 adds `EnvironmentCapture`, `HostFacts` and `RunnerFacts` as public.

This spec changes:

```csharp
// Xping.Session/Store — replaces the internal static factory, ILocalSessionStore and their remarks.
public sealed class LocalSessionStore
{
    // The variable that names an explicit store. Read by the caller, never by the store (§7).
    public const string StoreVariable = "XPING_LOCAL_STORE";

    // Never throws for storage problems: an unusable location, including a path that can't be
    // resolved (invalid characters, too long, access denied), gives IsAvailable == false.
    // startDirectory: where the root walk starts (the SDK passes the test binary's folder, §7).
    // storePath: an explicit store (StoreVariable or the SDK's own setting), relative or absolute;
    //   trimmed, blank is none (as the CLI reads the variable), so both sides name one folder.
    public static LocalSessionStore Open(ILogger? logger = null, string? startDirectory = null, string? storePath = null);

    public bool IsAvailable { get; }
    public string? StorePath { get; }
    public string? SessionsPath { get; }

    // Writes one gzipped session file and applies retention. False when nothing was written.
    // Safe from several test host processes at once (temp file, then move).
    public bool Write(TestSession session);
}

// Xping.Session/Models/Runs (§5)
public static class RunCapture
{
    // provider, runId and runAttempt as Spec 008 §4 reads them; nothing else. null provider: null.
    public static RunContext? Capture(CiProvider? provider, Func<string, string?> variables);
}

// Xping.Session/Models/Executions (§6), added by Spec 020 (§5.3, §11)
public static class DotNetOutputs
{
    public static DotNetOutput Parse(string? path);
}
public sealed record DotNetOutput(string? Assembly, string? Target);

// Xping.Session/Diagnostics: internal today, public now. Members not listed stay internal.
public static class RepositoryRoot
{
    public static string? Find(string? startDirectory);              // Spec 022 §6: nearest .git wins
}
public static class SourceLocationLookup
{
    // From the Portable PDB; File through SourcePaths.RepoRelative against repositoryRoot.
    public static (string? File, int? Line) Of(MethodInfo? method, string? repositoryRoot);
}

// Xping.Session/Identity, added by Spec 020 (§5.4, §11)
public static class SourcePaths
{
    public static string? RepoRelative(string? file, string? repositoryRoot);  // null: not under the root
    public static bool IsRooted(string? path);  // Spec 020 §2: the same on every host
}
```

- **`Open` never throws.** Today `JsonSessionStore` resolves the path lazily and `Path.GetFullPath` can throw (`ArgumentException`, `NotSupportedException`, `PathTooLongException`, `SecurityException`), and the cached exception then surfaces from `IsAvailable`, `StorePath` and `Write`. Resolution catches those and gives no store (`IsAvailable == false`), logged at debug level. A named store (`storePath`) is probed for writing as the repository's is: one that can't be written (a read-only folder) is no store either, and is never replaced by another location.
- **`LocalSessionStore` is a class, not an interface.** It has one implementation and no reads (Spec 060 deleted them). The internal `ILocalSessionStore` goes; `LocalSessionStore` wraps an internal `JsonSessionStore` and delegates to it. The SDK fakes the store behind its own seam in its tests. `Create` is renamed `Open`; nothing in this repository keeps the old name.
- **Retention stays internal.** `LocalStoreOptions` stays `internal`, with the defaults Spec 022 §7 relies on (50 runs per assembly, 100 MB, 30 days, the newest 20 runs per assembly spared by the size pass, Spec 060 §6). The SDK has never exposed retention settings, and a store one test project trims differently from another would make `check --local` depend on which project wrote last.
- **`IXpingSerializer` becomes internal.** Session files are written through `SessionDocument.Write` and the store; the only other users are the pilot detectors in `Xping.Providers.Abstractions` (which has `InternalsVisibleTo`), and Spec 008 rewrites them. The SDK used its own copy for uploads, which go (§9).
- **The store layout stays internal:** `SessionFileName`, `LocalStorePathResolver` (`Resolve`, `ResolveExplicit`, `ResolveForRead`, `ProfileFallback`), `StoreRetention`. Only the CLI reads stores (Spec 022), through `InternalsVisibleTo`. The SDK reaches the layout only through `Open` and `Write`.
- **`RepositoryRoot.Find` and `SourceLocationLookup`** are public because they decide stored values: `identity.source.file` must be relative to the same root the importers use (Spec 022 §6), and `TestExecutionBuilder.WithRepositoryRoot` takes the root for signature path normalization (Spec 001 §4 step 3.3). `RepositoryRoot.FindNearest` stays internal.
- **One rule for `source.file`.** `ResultSources.RepoRelative` (Spec 020 §5.4: `\` → `/`, leading `./` dropped, rooted and under the root → relative, anything else, `..` included, → `null`) moves to `Xping.Session` as `SourcePaths.RepoRelative`, and the importers call it there. The SDK uses it for paths the framework reports. `SourceLocationLookup.Of` takes the root from its caller (the SDK passes `RepositoryRoot.Find(<test binary folder>)`, §2, so a shadow copy doesn't hide it), keeps a deterministic-build path (`/_/…`, already repository-relative) without the prefix unless it has a `..` segment (then `null`), and otherwise calls `RepoRelative`. A path under another deterministic source root (`/_1/`, `/_2/`…, which SourceLink gives extra roots such as a submodule) is relative to a root whose place in the repository the PDB doesn't say, so it gives `null`; accepted. The per-method cache holds only the raw PDB path and line; `RepoRelative` runs on every call with the caller's root, and `AssemblyDebugInfo.RepositoryRoot` is deleted. Today's `Relativize` goes: it took the root of the source file's own tree and returned the input when nothing matched, so a PDB path from another machine stayed absolute and a submodule file came out relative to the submodule. A local build whose PDB path is under the root still gets its source.
- **Not made public:** `StackFrameLookup`, `StackFrameExtractor`, `MessageNormaliser`, `FrameworkNamespaces`. The SDK's failure-site classification (`StackFrameLookup.Frames`, `DeclaringType`, `Shorten`) is how it observes a failure, not a stored rule: it keeps its own copy of those members (§9). Spec 062 may then delete the members nothing in this repository calls.
- `ILogger` in `Open` comes from `Microsoft.Extensions.Logging.Abstractions`, already a dependency.
- **`RunCapture.RunIdVariable`** (Spec 008, for XPD020's message) becomes internal: the SDK never needs it. `Xping.Providers.Abstractions` gets `InternalsVisibleTo`.

## 4. What the SDK writes

One session per test host, written once when the framework reports the end of the run, through `TestSessionBuilder` and `LocalSessionStore.Write`.

| Field | Value |
|---|---|
| `producer` | `new SessionProducer(SessionProducer.SdkDotnet, <SDK package version>)`. |
| `sessionId` | A new GUID per write (the builder's default). Spec 022 §5 keeps it. |
| `startedAt`, `endedAt` | Always, in UTC: when the SDK started recording in this host and when it wrote. Spec 022 §7.2 chains runs by them. |
| `state` | `complete` when the framework reported the run's end; `partial` when the SDK writes from a cancel or process-exit hook before that. |
| `run` | `RunCapture.Capture(provider, variables)` where `provider` is `EnvironmentCapture.DetectProvider(variables)`: absent when no provider is detected. Never `repository`, `commitSha`, `branch` or `pullRequest`: the CLI stamps them (Spec 008 §9), and Spec 082 §5.1 admits a session that names no commit or repository. |
| `environment` | Always: `EnvironmentCapture.Capture(provider, variables, HostFacts.Current)`, with `provider` as above (`null` outside CI gives a host-only key, Spec 024 §4.3). The SDK never sees `--env`; Spec 024 §7 applies it at import. |
| `executions[].identity` | `TestIdentityBuilder` with: the run class as the framework reports it (Spec 002 §4.2, never `Type.FullName`: NUnit's nearest fixture name, `GenericFixture<Int32>`, not `ITest.ClassName`, which is the declaring class); the declaring FQN from `TestNames.Build`; the fingerprint from an attribute matched by `FingerprintAttributes.IsMatch`; `concreteClass` for inherited tests; the case from **`WithCaseArguments`** with the real arguments (Q13, Spec 002 §5.2: `caseIdSource: producer`). Only when a parameterized test's arguments never reach the SDK does it call `WithDisplayNameCase` with the raw display name (`caseIdSource: displayName`, with that parser's unsafe checks), never passing display-name text off as arguments. That is only xUnit v2's theory rows it did not pre-enumerate (data that isn't serializable): v2 hands the sink no arguments for them. xUnit v3 rows always have their arguments: the SDK turns on synchronous message reporting, so `TestStarting` arrives on the test's own flow, where `TestContext.Current.Test` is the running `IXunitTest` with its `TestMethodArguments`. `displayName` as the framework gives it. `assembly` from §6. `source` from `SourceLocationLookup.Of(method, root)` for a `MethodInfo`, `SourcePaths.RepoRelative` for a path the framework gives. |
| `executions[].target` | From §6, whenever the test binary's path names a target. |
| `executions[].attempt` | `1, initial` for the first run of a test in this host; each framework retry the SDK sees is the next number with `frameworkRetry` and the retry attribute's name. |
| `outcome`, `durationMs`, `startedAt`, `timeoutBudget` | As the framework reports them. |
| `failure` | `WithException(type, message, stackTrace)`, `WithFailureSite` from the SDK's classification, `WithRepositoryRoot(RepositoryRoot.Find(<test binary folder>))`; the builder computes the signature (Spec 001 §4). |

`TestSessionBuilder.Build` runs case resolution (Spec 002 §7); the SDK logs its `IdentityNotes` at debug level. The CLI never resolves stored cases again (Spec 022 §5).

Sensitive fields (`failure.message`, `failure.stackTrace`, `environment.runner.name`) are written: the store is local. Writers whose output leaves the machine drop them (Spec 001 §3.9).

## 5. The CI run (`RunCapture`)

The SDK's `run` exists for one purpose: Spec 022 §7.1 selects CI sessions by `provider`, `runId` and `runAttempt`, and a mismatch selects nothing. So both sides read those three values with one function:

| Field | GitHub Actions | GitLab CI | Azure Pipelines |
|---|---|---|---|
| `runId` | `GITHUB_RUN_ID` | `CI_PIPELINE_ID` | `BUILD_BUILDID` |
| `runAttempt` | `GITHUB_RUN_ATTEMPT`, an integer ≥ 1 | — | — |

- Values are trimmed; blank is absent. A `runAttempt` that isn't an integer ≥ 1 is absent.
- `Capture` sets only `Provider`, `RunId` and `RunAttempt`, and returns `null` for a `null` provider, so the SDK passes `DetectProvider`'s result straight in. It is pure and never throws. `CiProvider` is the session's enum; Spec 008 §3 deletes the second one in `Xping.Providers.Abstractions`.
- **Spec 008's readers call it** for `ProviderContext.RunId` and `RunAttempt` (Spec 008 §4 updated), as they call `EnvironmentCapture.ReadJob` for the job. Whichever of Spec 008 phase 1 and this spec's phase 1 lands first adds `RunCapture`; the other uses it.
- A reader may still read a variable to report a malformed value as XPD020 (Spec 008 §4); the value it stores is `RunCapture`'s.
- Provider detection is Spec 024's `EnvironmentCapture.DetectProvider` (one marker set, else none). When the CLI's provider differs (several markers, `--provider`), Spec 024 §3 already says what happens.

## 6. Assembly and target (`DotNetOutputs`)

Baselines are kept per `(key, environment, target)` (Spec 024 §8) and Spec 023 §5.2 tells tests apart by `target` and `assembly`. A team that moves from TRX to the SDK must keep its history, so the SDK names both exactly as the TRX and JUnit importers do. `DotNetOutputs.Parse` (Spec 020 §5.3) moves to `Xping.Session`; Specs 020 and 021 call it there. It also reads the artifacts output layout (`UseArtifactsOutput`: `artifacts/bin/<project>/<config>[_<tfm>][_<rid>]/`): when the folder segment is not a TFM, the last `_`-separated part of it that is a TFM is the target (`debug_net8.0` → `net8.0`, `release_net8.0_win-x64` → `net8.0`). This check comes before the runtime-identifier one: RIDs have no `_`, and `release_net8.0_win-x64` would otherwise read as a RID. A single-target project there writes `debug`, so no target, which is fine: it has one. Spec 020 §5.3 updated, so TRX `codeBase` paths under that layout get the same target.

The SDK calls `DotNetOutputs.Parse(<test binary>)` (§2) once per test assembly. When no path is known (single-file or in-memory hosts) `assembly` is the assembly's simple name and `target` is absent. It never builds a target from `TargetFrameworkAttribute`: that attribute has no platform suffix (`net8.0-windows`) and its own spelling (`.NETCoreApp,Version=v8.0`), so it would split histories from TRX's.

## 7. The store

- The SDK opens the store once per test host: `LocalSessionStore.Open(logger, startDirectory: <test binary folder>, storePath: <SDK setting or the StoreVariable value>)`. The test binary is the original output path (§2), not `Xping.Session.dll`'s location or a shadow copy, so the walk starts inside the repository.
- The SDK reads `LocalSessionStore.StoreVariable` (through its configuration binding or directly) and drops its own string. The store never reads variables (unchanged).
- The root is `RepositoryRoot.Find`, where the nearest `.git` beats a nested solution file (Spec 022 §6), so the SDK and `SessionStores.Find` agree. The profile fallback (read-only checkout) is keyed as Spec 022 §6 says.
- `Write` never throws for storage problems and returns `false`; the SDK logs it and never fails a test run because of it.

## 8. API baseline

`Xping.Session` gets `Microsoft.CodeAnalysis.PublicApiAnalyzers` (latest stable, `PrivateAssets="all"`; an analyzer, so nothing ships with the package; the PR states the reason as AGENTS.md asks), and only `Xping.Session`:

- `PublicAPI.Shipped.txt` (empty, with `#nullable enable`) and `PublicAPI.Unshipped.txt` (every public symbol) next to the project.
- RS0016/RS0017 (a public symbol added or removed without the files) are set to `error` in `.editorconfig` for `src/Xping.Session/**`, so they fail the build whatever the warnings-as-errors setting. Any rule of the package that conflicts with today's API is turned off in `.editorconfig` for `src/Xping.Session/**`, each with a comment saying why: RS0026 (several public overloads with optional parameters, `FailureSignatureBuilder.Build`), which guards binary compatibility, a contract that starts only at the first release.
- Until the first release there is no compatibility contract (AGENTS.md): a change edits `PublicAPI.Unshipped.txt` in the same PR, and the reviewer sees the API diff there. At the first release the release work moves the entries to `PublicAPI.Shipped.txt` and turns on NuGet package validation against that version (O3).

A test, `AStoredSessionMatchesTheSchema`, writes a full session (every property of `samples/sessions/v1/full.json`) through `LocalSessionStore.Write`, gunzips the file and validates it against `schema/session.schema.json`.

## 9. Changes in `xping-dev/sdk-dotnet`

One PR there (or a short series), built against a local pack of this spec's feature branch, merged against the published package (§11):

1. **Reference** `Xping.Session` from `Xping.Sdk.Core` and set a minimum version.
2. **Delete the copies:** `Models/**`, `Services/LocalStore/**`, `Services/Serialization/**`, `Services/Identity/**`, `Services/Environment/**` (replaced by `EnvironmentCapture` and `RunCapture`), `Services/PullRequest/**` (the CLI stamps the PR), `Services/Statistics/**` (no statistics in v1), and from `Services/Diagnostics/` `RepositoryRoot`, `SourceLocationLookup`, `MessageNormaliser`, `StackFrameExtractor`, `FrameworkNamespaces`. Keep only the members of `StackFrameLookup` the adapters' failure-site classification calls (§3), renamed into the SDK's own namespace.
3. **Map namespaces** `Xping.Sdk.Core.Models.*` → `Xping.Session.Models.*` in the core and the adapters; build sessions as §4.
4. **Drop Cloud.** The uploader, `ApiKey`, `ProjectId`, `ApiEndpoint`, `XpingMode.Cloud` and strict mode's Cloud requirement, the HTTP and resilience packages, the Cloud properties of the old session model, and the Cloud sections of the README and the package READMEs. Local data never leaves the machine (pre-spec §6), and v1 has nowhere to put them. `XpingMode` keeps `Auto`, `LocalOnly` and `Disabled` only if a mode is still needed; otherwise it goes with `Enabled` as the switch.
5. **Keep** `[TestFingerprint]` (`XpingFingerprintAttribute`), retry detection, the collector and the adapters' hooks. The MSTest adapter moves to MSTest 4 (its `TestContext` is in `MSTest.TestFramework`, still netstandard2.0) and adds `XpingTestHooks.TestStarting`/`TestFinished`, public entry points for `[GlobalTestInitialize]`/`[GlobalTestCleanup]`, so a test class needs no `XpingTestBase` base class.
6. **Tests:** a session the SDK writes reads back through `SessionDocument.Read` as `1.0` with every execution; with GitHub fixture variables its `run` is `RunCapture`'s and its `environment.key` is `EnvironmentCapture`'s; a parameterized test gets `caseIdSource: producer`; `target` and `assembly` come from the binary's path; the store lands where `RepositoryRoot.Find` says under a nested solution file. Keep a write benchmark (per-test recording and the final write) and compare it with the current SDK before switching.

Nothing reads pilot (rc.x) files, and no test keeps one (Spec 001 §6).

## 10. Fixtures

Produced by the SDK build of §9 and checked in here, so this repository's tests read what the SDK really writes.

| Path | Content |
|---|---|
| `samples/sessions/sdk/<case>.input.json` | Replaces Spec 022 §11's hand-written files with SDK output for the same cases: a parameterized test whose `displayName` would parse to another case ID, a fingerprinted and an FQN-keyed test, a framework retry, an `indistinct` pair, a CI session (run with fixture GitHub variables), a local one (no `run`, a host-only `environment`). Gunzipped and indented with `XpingSerializerOptions.IndentedOptions`; `runner.name`, `failure.message` and `failure.stackTrace` replaced by fixed text; times kept. `<case>.session.json` (the expected stamped session) is regenerated by `Xping.Evidence.Tests`' explicit `RegenerateSdkSessions`. The tests are NUnit, in `samples/sessions/sdk/src`, run once per case with `XPING_LOCAL_STORE` and a clean environment (`LANG=en_US.UTF-8`; for `ci`, `samples/providers/github/push-hosted.env`). The `indistinct` pair is one generic test run per type argument: the type arguments aren't arguments, so both have one key and no case. |
| `samples/identity/<framework>/sdk.json` | The SDK's session for the identity sample sources, one per report folder (`xunit-v2`, `xunit-v3` from the shared `xunit/src`, `nunit4`, `mstest4`), treated the same way. `cases.json` gets a new top-level `sdkFiles` map (file → `{ writer: "Xping SDK <version>" }`) and, in every case that has a TRX report, an `sdkReports` array with `{ file, fullyQualifiedName, concreteClass?, caseId? }` naming the execution (Spec 002 §4.2). `reports` and the case `reports` groups are unchanged, so `IdentitySamples` and its "every file is claimed" check keep reading XML only; a new check claims every `sdkFiles` entry from some `sdkReports`. Only en-US TRX cases get `sdkReports`: the SDK ran once per framework, in en-US. The sessions are captured from the sources there with the SDK's adapter wired as a user wires it (xUnit `TestFramework` attribute, NUnit `[SetUpFixture]` plus `[assembly: XpingTrack]`, MSTest `XpingTestHooks` from global hooks). |

`samples/README.md` names the SDK version and frameworks the files were written with.

## 11. Order across the repositories

1. Phase 1 here (§15) on the feature branch.
2. `sdk-dotnet` builds §9 against `dotnet pack` of the feature branch (a local folder feed), and writes the §10 fixtures. Before this starts, the old CLI is gone from `sdk-dotnet` (Spec 063 F1): it references `Xping.Sdk.Core` and doesn't build once §9 step 2 deletes the copies.
3. Phase 2 here adds the fixtures and their tests; the feature branch merges into `main`.
4. A release of this repository publishes `Xping.Session` `2.0.0-alpha.N` (one version for the repository; O1).
5. The `sdk-dotnet` PR switches to that version and merges. The SDK release from it drops Cloud mode, so it ships only after Spec 063's notice went out, with a version outside `1.0.0-rc.*` (Spec 063 §4, R3).

## 12. Tests

**`Xping.Session.Tests`**
- `AStoredSessionMatchesTheSchema` (§8)
- New: `OpeningAStoreNeverThrowsAndAnUnusableOneIsUnavailable` (an invalid path character, a too-long path, a read-only folder) / `WriteReturnsFalseWhenTheStoreIsUnavailable` / `AStorePathIsTrimmedAndBlankIsNone`. Existing store tests that use the default options move onto `LocalSessionStore`; those that set retention options (retention, `LocalStorePerformanceTests`) keep constructing the internal `JsonSessionStore`.
- `SourcePaths` tests (Spec 020 §14, already in `Identity/SourcePathsTests`); `TheDeterministicRootIsStripped` / `AnotherDeterministicRootGivesNoSource` / `APdbPathOutsideTheRootGivesNoSource` / `ASubmoduleFileIsRelativeToTheGivenRoot` / `TheRootIsAppliedPerCallNotCached` (`Of`)
- `RunCaptureReadsEachProvidersRunIdAndAttempt` / `NoProviderIsNoRun` / `ABlankValueIsAbsent` / `AnAttemptThatIsNotAPositiveIntegerIsAbsent` / `OnlyGitHubHasARunAttempt` / `RunCaptureSetsNothingElse`
- `TheAssemblyAndTargetComeFromADllPath` and `TheArtifactsLayoutNamesTheTarget` (Spec 020 §14, already in `Models/DotNetOutputsTests`)
- `EverySdkSessionMatchesTheSchema` (phase 2: every `samples/sessions/sdk/*.input.json` and `samples/identity/*/sdk.json`)
- `SdkSessionsUseProducerCaseIdsOnly` (phase 2: every case ID is `caseIdSource: producer`, except xUnit v2's rows without arguments, §4, which are `displayName`)
- `EverySdkReportGivesItsCasesNameAndRunClass` (phase 2, from `cases.json`: the named executions have the case's declaring FQN and run class; their case IDs are the SDK's own, from real arguments, so they differ from the reports' where reports lose or reformat arguments)
- `EverySdkFileIsListedAndEveryExecutionIsClaimedOnce` (phase 2: every execution is named by some `sdkReports` entry; a name stands for more than one execution only for a method whose cases were demoted, Spec 002 §7)
- `EverySdkSessionMatchesTheSchema` is in `SessionSchemaTests`; the other three in `Identity/SdkFixtureTests`.

**`Xping.Providers.*.Tests`**
- `TheRunIdAndAttemptAreRunCaptures`: over every recorded provider fixture of Specs 047–049, `ProviderStamping.Run(context)` has the `provider`, `runId` and `runAttempt` of `RunCapture.Capture(EnvironmentCapture.DetectProvider(vars), vars)`.

**`Xping.Evidence.Tests`**
- Spec 022's `EverySdkSampleImportsToItsExpectedSession` and the store selection tests, now over the SDK's files (phase 2).

The `LocalStorePerformanceTests` write budgets stay (Spec 060 §3.5).

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Session/Store` | `LocalSessionStore` becomes the public class of §3 with `StoreVariable` and `Open`; `ILocalSessionStore` deleted; `JsonSessionStore` behind the class; remarks say it is the SDK's write path. |
| `Xping.Session/Models/Runs/RunCapture` (new) | §5. |
| `Xping.Session/Models/Executions/DotNetOutputs` | Already there: Spec 020 added it, with the artifacts layout (§6). |
| `Xping.Session/Diagnostics` | `RepositoryRoot` (`Find`) and `SourceLocationLookup` (`Of`) public. |
| `Xping.Session/Identity/SourcePaths` | Already there: Spec 020 added it (`RepoRelative`, `IsRooted`). |
| `Xping.Session/Models/TestSession` | `Environment`'s XML doc: the SDK always writes it (§4), as Spec 001 §3.1 now says. |
| `Xping.Session/Serialization/IXpingSerializer` | Internal. |
| `Xping.Session/PublicAPI.*.txt`, `Xping.Session.csproj`, `Directory.Packages.props`, `.editorconfig` | §8. |
| `Xping.Session/Diagnostics/SourceLocationLookup` | `Of` takes the root; the cache holds raw paths; `Relativize` and `AssemblyDebugInfo.RepositoryRoot` deleted (§3). |
| `Xping.Session/Store/Internals/JsonSessionStore`, `LocalStorePathResolver` | Path resolution never throws (§3). |
| `Xping.Providers.*` | Run id and attempt through `RunCapture` (§5), if Spec 008 has landed; otherwise Spec 008 does it. |
| Callers in `src/` and `tests/` | `LocalSessionStore.Create` → `Open`; `ILocalSessionStore` → `LocalSessionStore`. |
| `samples/sessions/sdk/`, `samples/identity/`, `samples/README.md` | §10 (phase 2). |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, and `grep -rn "Xping\.Sdk" src tests` finds nothing new.

## 14. Decisions

| Question | Decision |
|---|---|
| Store facade | A public sealed `LocalSessionStore` with `Open` and `Write`; no interface, no reads, retention internal (§3). |
| Serializer | Not public. Sessions are written through `SessionDocument` and the store. |
| Run fields the SDK writes | `provider`, `runId`, `runAttempt` only, read by `RunCapture`, which the CLI's readers use too (§5). Equal by construction, not by a test that compares two copies. |
| Environment outside CI | Always written, host-only key (§4). One call, the same in CI and locally; the CLI already builds the same key for `--local`. |
| Assembly and target | `DotNetOutputs.Parse` on the test binary path, moved into `Xping.Session` (§6), so SDK and TRX histories join. |
| Source paths and root | Public `RepositoryRoot.Find`, `SourceLocationLookup.Of` and `SourcePaths.RepoRelative`, the importers' rule (§3); they decide stored values. |
| Failure-site helpers | Stay in the SDK: observation, not a stored rule (§3). |
| `XPING_LOCAL_STORE` | `LocalSessionStore.StoreVariable`, public (Spec 060 left it to this spec). |
| Retention | Unchanged, including Spec 060's per-assembly spare rule (Spec 060 §6 left it to this spec). |
| Invocation id for local selection (Spec 022 §12) | Not added. No value is shared by every test host of one `dotnet test` (VSTest and MTP start hosts independently); Spec 022 §7.2's time chain stays. A later spec can add an optional field when one exists. |
| API checks | `PublicApiAnalyzers` baseline now; package validation from the first release (§8). |
| Cloud in the SDK | Removed in the same change (§9). |
| Cross-repo order | Feature branch → local pack → SDK fixtures → merge → alpha → SDK switch (§11). |

## 15. Implementation phases

Feature branch `feat/spec-061-session-writer-api` off `main` (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Done when | Depends on |
|---|---|---|---|---|
| 1. Surface | `1-surface` | §3, §5, §6, §7, §8, §13 except fixtures; the non-fixture tests of §12. | Build, format and tests green; `PublicAPI.Unshipped.txt` lists exactly §3's surface plus what was already public. | — (Spec 060 phase 2 [store reads gone], Spec 024 [`EnvironmentCapture`], Spec 022 phase 2 [`RepositoryRoot`, `ResolveForRead`]. Not Spec 008 or 020: `RunCapture`, `DotNetOutputs` and `SourcePaths` are added by whichever lands first) |
| 2. SDK fixtures | `2-sdk-fixtures` | §10 and its tests; Spec 022's fixture tests over them. | §12 in full. Then the feature branch merges, and §11 steps 4–5 follow. | 1 (the `sdk-dotnet` branch below; Spec 022 phase 1 [importer]) |

Between the two phases, an `sdk-dotnet` branch (in that repository, not a phase here) does §9 against a local pack of phase 1 and writes §10's files. It is done when the SDK tests are green; phase 2 starts after it.

## 16. Risks

- **Two repositories, two cadences.** The SDK pins a minimum `Xping.Session`; `Xping.Session` changes its public API only with the baseline file in the diff. Schema changes stay additive within a major (`schema/README.md`), and the SDK writes only the current version.
- **The SDK's hot path.** Per-test recording must not slow tests. The SDK benchmarks before switching (§9); `LocalStorePerformanceTests` keep the write budgets here.
- **netstandard2.0.** `Xping.Session` stays netstandard2.0 only; new code uses no newer BCL API without a polyfill in `src/Shared/Polyfills`.
- **A shared dependency version.** `Xping.Session` brings `System.Text.Json`, `System.Reflection.Metadata` and `Microsoft.Extensions.Logging.Abstractions` (10.0.x, the repository's versions, which still support netstandard2.0 and .NET 8) into every test project that uses the SDK. A test project that pins one of them to an older major directly gets NU1605 and must raise it. Accepted: lowering the floor would not help a project pinned to 8.x (`System.Text.Json` 9 is the oldest with `RespectNullableAnnotations`) and would ship unpatched majors.
- **Source paths move under a nested solution.** Spec 022 §6 changes the root, so the SDK's `identity.source.file` changes from `Shop/CartTests.cs` to `src/Shop/CartTests.cs` in such repositories. Nothing is stored yet (no release), so no history breaks.
- **Hand-written fixtures disagree with the SDK.** When the real files of §10 differ from Spec 022's expectations, the SDK or Spec 022 is wrong, never the fixture: fix the code or the spec in the same PR.

## 17. Conflicts found while writing this spec

- **Breakdown acceptance** said the SDK's `run` equals `ProviderStamping.Run`. That has the repository, commit, branch and PR, which the SDK doesn't write (Spec 082 §5.1). Now: equal on `provider`, `runId` and `runAttempt`, read by one function (§5). Breakdown updated; dependencies gain 008, 020, 022 and 060.
- **Spec 008 §4, §12.2, §13** read the run id and attempt in each provider reader. Now through `RunCapture` (§5); Spec 008 updated.
- **Spec 060 §3.3** keeps `LocalSessionStore.Create` and an internal `StoreVariable`. This spec renames `Create` to `Open`, makes the class and the constant public and deletes `ILocalSessionStore`; Spec 060 builds its phase 2 as written and now notes the later change. Spec 022 §3 and §14 likewise.
- **Spec 020 §5.3** read a target only from a folder that is a TFM; the artifacts layout gave none (§6). Updated.
- **`SourceLocationLookup.Relativize`** kept paths it couldn't relativize; the importers drop them (Spec 020 §5.4). Replaced by the importers' own rule, moved to `Xping.Session` (§3); Spec 020 §11 and §14 updated.
- **Spec 020 §11** put `DotNetOutputs` in `Xping.Evidence/Results`, where the SDK can't reach it. Moved to `Xping.Session` (§6); Spec 020 updated.
- **Spec 022 §9, §14** left the store layout internal "until Spec 061 decides": it stays internal (§3); Spec 022 updated. Its §11 local fixture had neither `run` nor `environment`; the SDK writes a host-only environment (§4), so the replaced fixture has one.
- **Spec 001 §3.1** said `environment` is absent in files the SDK wrote outside CI. The SDK now always writes it; the property stays optional. Spec 001 updated.
- **Spec 062** deletes unused `Session/Diagnostics` code. `RepositoryRoot` and `SourceLocationLookup` are public SDK API now, not unused; the breakdown's Spec 062 scope says so.
- **Follow-up `sdk-on-xping-session.md`** listed a public serializer factory, model types that no longer exist (`EnvironmentInfo`, statistics) and kept Cloud as a separate decision. This spec replaces it; the file now points here.

## 18. Open points

- **O1. Publish an alpha before the first release?** *Decided by the user, 2026-12-08: yes, `2.0.0-alpha.N` from this repository's release workflow.* The SDK must reference a published `Xping.Session`, and the repository has one version and one release workflow, so publishing it also publishes the CLI tool and container at `2.0.0-alpha.N`. Recommended: yes; an alpha carries no contract (AGENTS.md). The alternative, a private feed for the SDK, adds infrastructure for one package.
- **O2. Remove Cloud from the SDK in this change?** *Confirmed by the user, 2026-12-08.* Decided yes (§9): v1 has no place for Cloud data, and the pre-spec keeps local data on the machine. Confirm, since it ends the SDK's upload path for good; app.xping.io itself is Spec 063's.
- **O3. `Xping.Session`'s API as a contract at the first release.** *Decided by the user, 2026-12-09: the first release is the first public one, `2.0.0-beta.1`; alphas carry no contract. The steps are follow-up FU-061-0001.* AGENTS.md names only `schema/*.json` as a contract from the first release. Recommended: the release work adds `Xping.Session`'s public API to that exception and turns on package validation (§8). This spec doesn't edit AGENTS.md.
