---
spec: "009"
status: done
depends_on: []
---

# Spec 009: Spike — Roslyn Analysis Performance

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-009-spike--roslyn-analysis-performance) (pre-spec §11.5, Q12 amendment, Q24). This file says exactly what to measure and what the result must say.
> Output: §11 of this file (the decision record) plus a throwaway harness in `spikes/009-roslyn-perf/`. No production code. The harness is not in `Xping.slnx`, ships nowhere and nothing references it.
> Time box: 2 working days, spent in §9's order. Spec 012 waits on the result.

## 1. Summary

Specs 002 and 003 already assume syntax-only C# analysis: fingerprints matched by attribute name, types matched by simple name, "unresolved" instead of a guess. This spike does not reopen that choice. It answers three questions:

1. **Is syntax-only fast enough?** Both sides of a typical PR plus the identity scan over the whole test tree (Q12 amendment) must fit the analysis stage of the 30 s budget (Q24, Spec 038). Measured on CI-sized hardware, as a cold one-shot process (§5, §6).
2. **Where does syntax-only fall short?** A count, per repo, of the patterns that syntax can't resolve (§7). That count decides whether Spec 071 (semantic analysis) stays optional.
3. **How are preprocessor symbols handled?** With no defines, code under `#if NET8_0_OR_GREATER` is inactive trivia and its tests vanish. The spike measures how common that is and picks a parse policy for Spec 012 (§8).

Semantic analysis is not costed here: Spec 071 measures its own cost if it is built (§13 there). Binlog reading is not measured: it makes every customer change their build, which the pre-spec's zero-setup path rules out.

## 2. What the spike does not do

- No change to `src/` or `tests/`. The `Microsoft.CodeAnalysis.CSharp` version goes into `Directory.Packages.props` because Spec 012 inherits it; no shipped project references it yet.
- No precision measurement. That is Spec 065.
- No assertion-table coverage. That is Spec 013.
- No git cost. Reading both file versions is Spec 011's stage (3 s); the harness reads the blobs before the clock starts.
- No MSBuild workspace load. The pre-spec already rules it out (minutes per repo).
- No semantic model, and no `dotnet build` of any repo. That cost belongs to Spec 071, which is optional.
- No count of cross-file helpers or same-named types (the former C3 and C5). No v1 decision depends on them; Spec 065 counts them where they cause wrong findings (`needsSemantics`), which is what Spec 071's trigger needs.

## 3. Repositories

Four public repos, pinned to a commit SHA recorded in §11. Together they must cover:

| Need | Why |
|---|---|
| xUnit, NUnit, MSTest | Spec 012 detects all three |
| FluentAssertions or AwesomeAssertions, Shouldly | Fluent chains are the hardest library resolution case (§7, C2) |
| Moq, NSubstitute | Spec 016 mocks |
| One repo with ≥ 20 000 tests | Spec 012's identity-scan target |
| One product-shaped repo of a small team's size | The pre-spec's target customer (12-person .NET team) |
| Multi-targeting with `#if` in test files | §8 |

Candidates: `dotnet/aspnetcore` (xUnit, Moq, ≥ 20 000 tests, heavy `#if`), `nodatime/nodatime` (NUnit constraint model), `microsoft/testfx` (MSTest), `bitwarden/server` (xUnit, NSubstitute, product-shaped). Day 1 runs the census (§7) on each. If a row above has no repo, swap in one that covers it (e.g. `AutoMapper/AutoMapper` for Shouldly) and say so in §11. Never more than five repos.

## 4. PR samples

No GitHub API. PRs are replayed from local history.

- **Real PRs:** the last 50 commits on the default branch (first parent) that change at least one `.cs` file under a test path. A test file is a `.cs` file that Spec 011 §6.2's built-in rule calls a test (a test folder segment such as `tests/` or `Acme.UnitTests/`, or a `*Test.cs` / `*Tests.cs` name), so the spike measures what ships. Package references in `*.csproj` are not used: aspnetcore and testfx get their test frameworks through imported build files. The census reports how many test files have no test method at L1, so a wrong path rule shows up. For each commit: both sides of every changed file, timed warm in one process. Real PRs give only the size distribution, so they are not run cold.
- **Synthetic typical PR (Q24):** 15 test files and 25 non-test `.cs` files picked at random from the repo, each analyzed on both sides (80 parses), plus the identity scan. 30 runs with different seeds. The production files count because analysis finds the types they declare, to tell whether the class under test changed (Spec 018, Q17).

Real PRs give a size distribution. The synthetic PR is what the pass bar (§6) is checked against, because Q24's typical PR is provisional until Spec 065 measures the real p90.

## 5. Workload and environment

### 5.1 Work levels

Each file is timed at three levels. The walkers approximate Specs 012–016; they are not those specs.

| Level | Work | Stands in for |
|---|---|---|
| L0 | `CSharpSyntaxTree.ParseText`, `LangVersion` latest, `DocumentationMode.None` | the floor |
| L1 | L0 + find classes and methods with a test attribute (by name), build the Spec 002 FQN parts, read a `[TestFingerprint]` literal with `FingerprintAttributes.IsMatch` | the identity scan (Spec 012) |
| L2 | L1 + walk every invocation, attribute and object creation inside each test method; match its name against a table of ~200 assertion, mock, skip and timeout names; collect literal arguments | the full facts walk (Specs 012–016) |

The identity scan runs L1 over every test file (§4) and keeps no trees. Changed test files run L2 on both sides. Changed production files run L0 plus a walk that lists their declared types.

The harness may reference `Xping.Session` (for `FingerprintAttributes` and the name builder) so L1 does real Spec 002 work.

### 5.2 Environment

- **CI hardware:** a workflow, `.github/workflows/spike-009-roslyn-perf.yml`, on `ubuntu-latest`. It runs on `push` to `feat/spec-009-roslyn-spike` and `phase/spec-009-roslyn-spike/**`, filtered to `spikes/009-roslyn-perf/**` and the workflow file, and on `workflow_dispatch`. GitHub only offers manual runs for a workflow on the default branch, so a manual-only workflow couldn't run before the spec merges. This repo is public, so that runner has 4 vCPUs; customers' private repos get 2 vCPUs and 7 GB. Every run is pinned to 2 CPUs (`taskset -c 0,1` and `DOTNET_PROCESSOR_COUNT=2`).
- **Cold process:** `xping check` runs once per job, so JIT and startup count. Each measured synthetic-PR run is a new process. The real-PR replay (§4) is the exception: one warm pass, used only for the size distribution. Warm in-process numbers are reported too, only to show the JIT share.
- **Publish like the CLI:** the harness copies the runtime-identifier `PropertyGroup` of `src/Xping.Cli/Xping.Cli.csproj` (self-contained, single file, `EnableCompressionInSingleFile`, no ReadyToRun) and is published with `-c Release -r linux-x64`, as `release.yml` does. Compression slows cold start, so it stays on. ReadyToRun is measured separately, only as a possible fix (§6).
- **Sequential and parallel:** the synthetic PR runs once single-threaded and once with `Parallel.ForEach` over files (max 2), so Spec 012 knows what parallelism buys. Skipped under §9's early exit unless a bar failed.
- **Local development:** the harness is written and debugged locally against nodatime only, cloned under a temporary folder and deleted when the harness works. Every number in §11 comes from the workflow; nothing else is cloned locally.

## 6. Pass bar

Checked on the synthetic typical PR (§4), 2 CPUs, cold process, release-like publish.

| ID | Measure | Bar |
|---|---|---|
| B1 | Typical PR (test files at L2, production files' declared types) + identity scan at L1, on a repo of ~5 000 tests | p95 ≤ 10 s (the analysis stage, Spec 038) |
| B2 | The same on the ≥ 20 000-test repo | p95 ≤ 15 s (1.5× the stage target, the CI benchmark's limit; Spec 012 allows a repo this size up to that) |
| B3 | Peak working set in B1 and B2 | ≤ 1 GB |

Test counts are test methods found at L1, plus one per inline data row (`[InlineData]`, `[TestCase]`, `[DataRow]`). If no repo is near 5 000 tests, B1 scans a random subset of a larger repo's test files holding ~5 000 tests, drawn per seed, and §11 says so. (A linear extrapolation would scale the cold JIT with the file count.)

If a bar fails, §11 says which fallback brings it under and what it costs: parallel parsing, ReadyToRun, an identity scan that skips method bodies, or running the scan only when TRX or JUnit results are present. Fallbacks are measured only for a bar that fails.

## 7. Semantic census

For each repo, count each pattern and give it as a share of test methods (or test files where stated). C3 and C5 were dropped (§2); the other IDs keep their numbers because other specs cite them. Syntax-only is enough for v1 if every item is under 5 % in every repo, or §11 names a syntax workaround for each item over 5 %. C6 is judged on inactive test methods only; its file share is for information. C2 is judged on third-party libraries (FluentAssertions/AwesomeAssertions, Shouldly, Moq, NSubstitute): the framework's own `Assert` is found by the test's framework (Spec 013 §4.2), so where its namespace comes from is for information. Global usings are counted per project (the nearest csproj folder above the file), as the compiler applies them.

| ID | Pattern syntax can't resolve | Affects | Syntax workaround to check |
|---|---|---|---|
| C1 | Assertion calls without a class prefix via `using static` (`Equal(4, x)`) | 013 | Read the file's usings and the repo's global-usings files |
| C2 | Assertion or mock namespaces or types brought in by global usings or aliases (`using FA = FluentAssertions;`) | 013, 016 | Same as C1; also matching the library by its entry-point names |
| C4 | Timeout values that aren't literals or same-file constants | 014 | None in v1; the fact says `unresolved` |
| C6 | Test methods inactive with no defines (judged); share of test files with any `#if` (information). Split by symbol kind: target framework, `DEBUG`/`TRACE`, other | 012–016 | §8 |

## 8. Preprocessor policy

Measured on the repos with `#if` in test files:

- **P1, no symbols.** Fastest; loses the tests counted in C6.
- **P2, symbols per target framework.** Read `<TargetFramework>`/`<TargetFrameworks>` and `<DefineConstants>` from the test project and the `Directory.Build.props` files above it (text only, no MSBuild evaluation), derive the SDK's framework symbols (`NET8_0`, `NET8_0_OR_GREATER`, `NETCOREAPP`, …), add `DEBUG` and `TRACE` (tests usually run in Debug), parse once per framework, and take the union of tests by FQN. Costs one parse per framework.
- **P4, two-pass union** (Spec 012 §3.2's provisional default). Parse with no symbols; for a file with `#if`/`#elif`, parse again with every symbol its conditions name defined; take the union of tests, one method being the same in both trees when its identifier token starts at the same position. Needs no project files, so the pure analyzer contract holds. Loses middle `#elif` branches and mixed conditions (`#if A && !B`), and fails a file whose all-symbols tree doesn't parse; count those.

P1 and P4 are always measured. P2 is measured only if, in any repo, P4 loses more than 1 % of test methods, or more than 1 % sit under an `#if` whose symbols are neither framework symbols nor `DEBUG`/`TRACE` (C6's "other" kind: P4 reads such a region as live, so `#if DISABLED` hides a skip, Spec 015 §10.3). Otherwise P2's project-file reading isn't worth it. (P3, P2 with only the newest framework, was dropped: it needs the project files like P2 and keeps fewer tests.)

§11 gives, for each option measured, the tests lost (split as in C6, so a symbol P2 can't see, such as one set only in a CI build, shows up) and the time cost, and picks one for Spec 012. A test that differs between frameworks (an assertion present in one only) is reported, not resolved here.

## 9. Priority and early exit

Work runs in this order, so that if the time box runs out the decision is already made and only the extras are missing:

1. The identity scan (L1) and census (C1, C2, C4, C6) on every repo, with P1 vs P4, and P2 when §8's trigger fires.
2. The synthetic PR, cold, sequential: B1–B3, and the fallback for any bar that fails (§6).
3. The real-PR replay (§4).
4. Extras: the parallel run and the warm-vs-cold split.

**Early exit:** if B1–B3 all pass with at least 2 s spare (§13), speed is settled. Step 4 is skipped, and §11 says so. Steps 1 and 2 are never skipped: they hold the decision.

## 10. Harness

- `spikes/009-roslyn-perf/RoslynPerf.csproj`: a net10.0 console app with `IsPackable=false`. It inherits the repo's `Directory.Build.props` (warnings as errors, SPDX headers). Not in `Xping.slnx`, so `dotnet build`, `dotnet test`, `dotnet format` and `ci.yml` don't see it.
- `spikes/009-roslyn-perf/README.md`: how to run it locally and in the workflow, the pinned repo SHAs, and what each output file means.
- The workflow runs one matrix job per repo. It clones the pinned SHAs under `$RUNNER_TEMP`, never inside the checkout (`--filter=blob:none`, then a non-cone sparse checkout of `*.cs`, since the synthetic PR draws production files from the whole repo, plus `*.csproj`, `*.props` and `*.targets`, which give the census its project boundaries and `<Using>` items), prefetches the blobs the 50-commit replay reads in one batch, then caches the clone with `actions/cache`, runs the census, the PR replays and the synthetic runs, and uploads raw results as a workflow artifact.
- A summary JSON per repo is committed, because workflow artifacts expire: `spikes/009-roslyn-perf/results/<repo>.json` (census) and `<repo>.timings.json` (synthetic PR and replay), a few KB each. §11 is written from those files.
- No tests for the harness. It is deleted when Spec 038's benchmark lands. Spec 071 doesn't reuse it: it measures its own cost (§13 there).
- **Deleted** with its workflow and `results/` by Spec 038 phase 4 (`benchmarks/check/`, Spec 038 §12.3). The paths in this file name them as they were; the code and the result files are in git history, in the commit before that phase's.

## 11. Decision record

Recorded 2026-12-03 from workflow run [47129584237](https://github.com/xping-dev/xping/actions/runs/47129584237). Every number below comes from `spikes/009-roslyn-perf/results/<repo>.json` (census) and `<repo>.timings.json` (synthetic PR and replay). Runner: `ubuntu-latest`, 4 vCPU (AMD EPYC 7763, 9V45 or 9V74), every measured process pinned to 2 CPUs (`taskset -c 0,1`, `DOTNET_PROCESSOR_COUNT=2`). Harness published like the CLI (self-contained, single file, compressed, no ReadyToRun). **Roslyn `Microsoft.CodeAnalysis.CSharp` 5.12.0**, .NET 10.0.

**The typical PR (15 test and 25 production files, both sides) plus the identity scan over a ~5 000-test repo takes 2.1 s at p95 in the worst repo, cold, on 2 CPUs.**

### 11.1 Repositories

| Repo | SHA | `.cs` files | Test files (§4 rule) | Of those, no test at L1 | Test methods | Tests (§6) | Frameworks | Libraries (test files using them) |
|---|---|---|---|---|---|---|---|---|
| `dotnet/aspnetcore` | `4d5a145bad163f87213c6ef04218eb4c544b7b67` | 10 802 | 4 040 | 1 557 (38.5 %) | 27 324 | 41 479 | xUnit (27 248), MSTest (76) | Moq 374, Shouldly 5 |
| `nodatime/nodatime` | `6e024ddefed3ea21169f0eca5ab5c32312adb9cf` | 492 | 228 | 54 (23.7 %) | 1 781 | 3 154 | NUnit | — |
| `microsoft/testfx` | `7d6618f42377bd6fb5215076e76d089fac21ef9d` | 4 527 | 2 168 | 1 296 (59.8 %) | 9 979 | 16 509 | MSTest (9 973), xUnit (5), NUnit (1) | Moq 185, AwesomeAssertions 12, Shouldly 5, NSubstitute 2 |
| `bitwarden/server` (product-shaped) | `3eda7b5c1a222abfa5a831519d44e078609d908c` | 6 497 | 1 692 | 222 (13.1 %) | 13 772 | 24 617 | xUnit | NSubstitute 623 |
| `AutoMapper/AutoMapper` | `6fb123e235695267d63355a5871773c206db200b` | 520 | 428 | 114 (26.6 %) | 1 443 | 1 462 | xUnit | Shouldly 276 |

- **Swap (§3):** none of the four candidates uses Shouldly, so `AutoMapper/AutoMapper` was added as a fifth repo. No candidate was dropped.
- **Test files with no test** are mostly helpers, test web sites and benchmarks under test folders (aspnetcore `src/Mvc/test/WebSites`, nodatime `src/NodaTime.Benchmarks/BclTests`). Two come from Spec 011 §6.2's rule itself, reported in §11.6: testfx's product folder `src/MSTest/` ends in `Test`, so its 731 files read as tests, and testfx's own unit tests (`test/UnitTests`, 405 files) use an internal `TestContainer` base with no attributes.
- **Custom test attributes:** bitwarden marks 441 tests (3.2 %) only with its own `[DatabaseTheory]` and `[BillingFact]`. The harness found them by suffix (`…Fact`, `…Theory`, `…TestMethod`); Spec 012's fixed table would miss them (§11.6).
- No repo has close to 5 000 tests, so B1 uses a random subset of each larger repo's test files holding ~5 000 tests (§6, §14), not a linear extrapolation.

### 11.2 Timings

Synthetic PR (§4), 30 seeds, one cold process per run, sequential. The PR part is 40 files on both sides (80 parses: test files at L2, production files' declared types); the scan is L1 with P4 (§11.5). nodatime and AutoMapper have fewer than 5 000 tests, so their subset runs scan everything and are pooled with the full runs (60 runs).

| Repo | Scan | Tests scanned | Total p50 | **Total p95** | Max | Spread | PR part p95 | Scan p95 | Peak RSS max | Process uptime p95 |
|---|---|---|---|---|---|---|---|---|---|---|
| aspnetcore | ~5 000 subset | 5 018 | 1.74 s | **1.99 s** | 1.99 s | 0.51 s | 0.61 s | 1.43 s | 142 MB | 2.34 s |
| aspnetcore | full | 41 479 | 6.78 s | **7.22 s** | 7.25 s | 1.03 s | 0.61 s | 6.72 s | 245 MB | 7.68 s |
| testfx | ~5 000 subset | 5 016 | 1.87 s | **2.14 s** | 2.26 s | 0.64 s | 0.63 s | 1.63 s | 195 MB | 2.36 s |
| testfx | full | 16 509 | 4.33 s | 4.69 s | 4.77 s | 0.79 s | 0.60 s | 4.17 s | 270 MB | 4.95 s |
| bitwarden | ~5 000 subset | 5 010 | 0.95 s | **1.07 s** | 1.13 s | 0.29 s | 0.49 s | 0.65 s | 141 MB | 1.29 s |
| bitwarden | full | 24 617 | 3.27 s | 3.56 s | 3.74 s | 0.80 s | 0.50 s | 3.20 s | 176 MB | 3.82 s |
| nodatime | full | 3 154 | 0.59 s | 0.63 s | 0.64 s | 0.10 s | 0.34 s | 0.30 s | 119 MB | 0.81 s |
| AutoMapper | full | 1 462 | 0.90 s | 0.97 s | 1.00 s | 0.14 s | 0.47 s | 0.52 s | 119 MB | 1.19 s |

"Total" is the analysis work from the first parse to the last, cold JIT included; "process uptime" adds runtime start-up and reading the files from disk, which belong to other stages (§2).

Real PRs (§4): the last 50 first-parent commits that change a test file, both sides of every changed `.cs` file, warm, one process. Per file side, ms:

| Repo | Files per PR p50 / p95 / max | L0 p50 / p95 | L1 p50 / p95 | L2 p50 / p95 | Production (L0 + types) p50 / p95 | Per PR p50 / p95 / max |
|---|---|---|---|---|---|---|
| aspnetcore | 2 / 14 / 30 | 0.79 / 15.3 | 1.04 / 32.6 | 1.59 / 45.5 | 0.45 / 3.29 | 15 / 116 / 186 |
| nodatime | 2 / 19 / 459 | 0.25 / 1.30 | 0.27 / 1.55 | 0.43 / 2.66 | 0.19 / 0.98 | 4 / 34 / 431 |
| testfx | 5 / 37 / 142 | 0.32 / 2.28 | 0.31 / 2.41 | 0.56 / 6.52 | 0.18 / 0.44 | 16 / 114 / 130 |
| bitwarden | 6 / 35 / 43 | 0.26 / 4.03 | 0.42 / 4.73 | 0.62 / 7.13 | 0.11 / 4.01 | 7 / 69 / 81 |
| AutoMapper | 3 / 102 / 481 | 0.18 / 1.70 | 0.15 / 1.60 | 0.18 / 2.22 | 0.28 / 1.72 | 8 / 160 / 239 |

L2 is the full test-file work (P4, facts walk over every test). Warm, the changed files of even the largest real PR take under 0.5 s; the cold JIT is the larger part of the synthetic PR's 0.5–0.6 s.

**Early exit (§9):** B1–B3 pass with far more than 2 s spare, so step 4 was skipped: no parallel run and no separate warm-vs-cold synthetic run. The census's in-process identity scan gives an indication of the JIT share only: aspnetcore's full scan took 6.2 s on its first pass and 2.9 s warm.

### 11.3 Pass bar

| ID | Measure | Bar | Result | |
|---|---|---|---|---|
| B1 | Typical PR + identity scan, ~5 000 tests | p95 ≤ 10 s | 2.14 s (testfx), 1.99 s (aspnetcore), 1.07 s (bitwarden) | **pass**, 7.9 s spare |
| B2 | The same on the ≥ 20 000-test repo (aspnetcore, 41 479 tests) | p95 ≤ 15 s | 7.22 s | **pass**, 7.8 s spare |
| B3 | Peak working set in B1 and B2 | ≤ 1 GB | 270 MB (testfx full scan); 245 MB in B2 | **pass** |

No fallback is needed: Spec 012 needs neither ReadyToRun, a body-skipping scan nor more parallelism than it already has (§9.5 there) to meet its budget. B2's repo has twice the tests the bar assumes and still passes with half the time to spare.

### 11.4 Census

Shares of test methods (§7). C2 is judged on third-party libraries only (FluentAssertions/AwesomeAssertions, Shouldly, Moq, NSubstitute): the framework's own `Assert` is found by the test's framework (Spec 013 §4.2), never by a `using`, so its imports are reported for information.

| Item | aspnetcore | nodatime | testfx | bitwarden | AutoMapper | Verdict |
|---|---|---|---|---|---|---|
| C1 bare assertion via `using static` | 0.19 % (all with no `using static` in view: helpers or inherited) | 0 | 0 | 0 | 0 | Under 5 % everywhere. |
| C2 library namespace not in the file | 0.08 % (Shouldly, no import in view) | 0 | 0.20 % (Shouldly 14, NSubstitute 6) | 0 | **88.15 %** (Shouldly from a csproj `<Using>`) | Over 5 % in AutoMapper only; workaround below. |
| C4 timeout not a literal or same-file constant | 4.91 % (0.21 % without `.DefaultTimeout()`) | 0 (no timeouts) | 0.09 % | 0 | 0 | Under 5 % everywhere. |
| C6 tests inactive with no symbols | 0.24 % (framework 47, other 19) | 1.33 % (framework 20, DEBUG 4) | 2.78 % (framework 277, DEBUG/TRACE 3, other 5) | 0.01 % | 0.14 % | Under 5 %, and P4 recovers all but §11.5's loss. |
| C6 test files with any `#if` (information) | 1.8 % | 13.6 % | 25.7 % | 0.2 % | 0.9 % | |

- **C2's workaround: match Shouldly by name.** Its entry points (`.ShouldBe…`, `Should.Throw`) are distinctive, so Spec 013 §4.2 already puts Shouldly in play with no `using`, as it does FluentAssertions. With that rule AutoMapper's 88 % is resolved and C2 is under 0.3 % in every repo. Moq and NSubstitute, the libraries Spec 013 and 016 gate on a `using`, are imported from another file for 0.06 % of tests at most (testfx's 6). Reading csproj `<Using>` items as text would also have resolved AutoMapper's (the census measured it), but it needs project files the pure analyzer can't read, so it is not taken.
- **C4:** aspnetcore's `.DefaultTimeout()` with no argument is 93 % of its 4 234 timeout sites. Its value lives in a shared helper, so the fact says `unresolved`, as Spec 014 already plans. 4.91 % is under the bar, but close.
- **Verdict: syntax-only is enough for v1.** Every item is under 5 % in every repo except C2 in AutoMapper, which the name rule above resolves. Spec 071's census trigger (C1 or C2 over 5 % in the product-shaped repo with no workaround) does not fire: bitwarden is at 0 for both.

### 11.5 Preprocessor policy

| | aspnetcore | nodatime | testfx | bitwarden | AutoMapper |
|---|---|---|---|---|---|
| P1 tests lost | 66 (0.24 %) | 24 (1.33 %) | 285 (2.78 %) | 1 (0.01 %) | 2 (0.14 %) |
| P4 tests lost | 2 (0.01 %, framework) | 0 | 5 (0.05 %, other) | 0 | 0 |
| Files P4 fails (all-symbols tree doesn't parse) | 0 | 0 | 1 | 0 | 0 |
| Tests under an "other" symbol | 0.07 % | 0 | 0.03 % | 0.03 % | 0 |
| P1 parse time, all test files | 2 340 ms | 237 ms | 1 013 ms | 776 ms | 335 ms |
| P4 extra parses / time | 71 / 51 ms | 31 / 23 ms | 558 / 321 ms | 3 / 1 ms | 4 / 12 ms |

P4's loss is counted by finding test attributes in text that is inactive in both trees (middle `#elif`, mixed conditions); the "other" split shows symbols P2 couldn't see either. **P2 was not measured**: in no repo does P4 lose more than 1 % of tests (worst 0.05 %), and in none do more than 1 % sit under an "other" symbol (worst 0.07 %), so §8's trigger never fired. Tests that differ between frameworks were not looked for.

**Pick for Spec 012: P4**, as provisioned. It costs a second parse for the files with `#if` only: at most 32 % on top of the P1 parse of a whole test tree (testfx, the most `#if`-heavy), 2 % on aspnetcore.

### 11.6 Recommendation

- **Syntax-only for v1: yes.** Speed and the census both pass. Spec 071 does not move earlier.
- **Roslyn:** `Microsoft.CodeAnalysis.CSharp` 5.12.0, already in `Directory.Packages.props`.
- **Spec 012:** P4 confirmed (§3.2); the identity-scan budget holds with no fallback (§9.5). Both updated from this record.
- **Spec 013:** imports stay per file (§4.4): `SourceFilePair` doesn't gain global usings, since C1 and C2 for the `using`-gated libraries are under 0.3 % and Shouldly is matched by name. Updated.
- **Spec 014:** no change. `.DefaultTimeout()`-style helpers stay `unresolved`.
- **Spec 015:** P4 stays, so `#if DISABLED` keeps reading as live; tests under such symbols are 0.07 % at most. Updated.
- **Spec 016:** imports stay per file; Moq and NSubstitute imported from another file are 0.06 % at most. Updated.
- **Open, not changed here** (each is a change to another spec's design):
  - Spec 012 §4.2: a suffix rule for custom test attributes (`[DatabaseTheory]`, `[BillingFact]`) would add 3.2 % of bitwarden's tests, the product-shaped repo, to the identity scan and the facts. Today they are missed on purpose ("unknown, never wrong").
  - Spec 011 §6.2: the case-sensitive "segment ends in `Test`" rule matches `MSTest`, so a product folder named after it (testfx's `src/MSTest/`, 731 files) reads as tests. The analyzer finds no tests there, so nothing breaks, but those files are parsed by the scan and their changes count as test changes.

## 12. Decisions

| Question (breakdown) | Decision |
|---|---|
| Syntax-only vs semantic vs binlog | Syntax-only is the default from Specs 002/003; the spike confirms or refutes it with the pass bar and census. Semantic is not costed here (Spec 071 does it). Binlog is not measured. |
| Time box | 2 working days, in §9's order, with an early exit. Each measurement left in the spike feeds a decision in Specs 012–016. |
| Which stage owns the identity scan | The analysis stage (10 s, Spec 038). The work is parsing, like the rest of analysis. |
| Which PR size | Q24's typical PR (15 test and 25 production files, both sides) plus the identity scan; real PRs replayed from git for the distribution. |
| Where the decision record lives | In this file (§11), not a separate `docs/specs/decisions/` folder: AGENTS.md puts each spec's file in its section folder. |
| Where the harness lives | `spikes/009-roslyn-perf/`, outside `src/` and the solution, committed so the numbers can be reproduced. |
| Hardware | A GitHub-hosted runner pinned to 2 CPUs, the size of a private-repo runner. |

## 13. Risks

- **The repos are not the target customer.** Large OSS repos have more tests and more `#if` than a 12-person team's repo. The product-shaped repo is the check; §11 reports it separately.
- **The walkers are lighter than Specs 012–016.** L2 matches names but doesn't build facts. §11 adds a margin: B1 must pass with at least 2 s spare, or the record says the margin is thin.
- **Runner noise.** Shared runners vary. Each number is a p95 over at least 30 runs, and the record gives the spread.
- **Two days is short.** §9's order puts the decision first. If the time box runs out, the record ships with what was measured, and missing items are marked `TODO(spec)` with what is left.
- **aspnetcore is large** (about 400 MB of history). Partial clone, sparse checkout and the cache keep each run to the files the harness reads.

## 14. Conflicts found while writing this spec

- **The identity scan was missing from the spike.** The Q12 amendment (2026-11-30) came after Spec 009's scope was written. Spec 012 now parses every test file on each `record` and `check`, which costs more than the changed files. Added (§1, §6).
- **The identity scan had no stage.** Spec 012 said "inside the command's time budget"; Spec 038's stage list didn't name it. It goes in the analysis stage (§12); Spec 038 and 012 updated.
- **"40-file PR" didn't match Q24.** Q24's typical PR is 40 changed files, 15 of them tests, in a 5 000-test repo. This spec uses that shape.
- **`docs/specs/decisions/` conflicts with AGENTS.md.** The record goes in this file (§12).
- **The 20 000-test bar.** Spec 012 said the scan must fit the command's budget; the 10 s stage would be stricter than the CI benchmark's 1.5× limit. Spec 012 now allows a ≥ 20 000-test repo up to 15 s, matching B2.

Done with this spec (doc only): work-breakdown Spec 009 scope and acceptance; Spec 012 identity-scan budget (10 s stage, up to 15 s on a ≥ 20 000-test repo); Spec 038 analysis stage.

- **Trimmed to what decides something (2026-12-03).** The semantic cost (old §9) needed a `dotnet build` of a customer-shaped repo on CI, the slowest and most fragile step, for an optional spec; it moves to Spec 071. C3 and C5 had no v1 workaround and C5 needed a repo-wide type index; Spec 065's `needsSemantics` counts what matters. P3 dropped, P2 made conditional, real PRs cut to 50 warm, a priority order and early exit added (§9), time box 3 → 2 days. The harness is no longer kept for Spec 071: deleted with Spec 038's benchmark. Updated: work-breakdown (Specs 009, 071), Spec 071 §3, §5, §13, §16; Spec 012 §3.2; Spec 015; Spec 016; Spec 031; Spec 038 §12.3.

Found while running the spike (2026-12-03):

- **None of the four candidate repos uses Shouldly.** `AutoMapper/AutoMapper` added as a fifth (§3, §11.1).
- **Global usings are per project, and C2 can come from a csproj.** The sparse checkout adds project files so the census sees project boundaries and `<Using>` items (§10). C2 is judged on third-party libraries, since Spec 013 finds the framework's `Assert` by framework (§7).
- **No repo has ~5 000 tests.** B1 scans a ~5 000-test subset of the larger repos instead of extrapolating (§6).

## 15. Implementation phases

Built on `feat/spec-009-roslyn-spike` off `main`, one branch per phase (`phase/spec-009-roslyn-spike/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Done when | Depends on |
|---|---|---|---|---|
| 1. Harness and census | `1-harness` | §3, §4, §5, §7, §10, and §9 step 1 with §8's P1 vs P4 (and P2 when triggered): the harness, the workflow, the Roslyn package version, the census on the candidate repos and any repo swap | The workflow runs end to end on all repos and writes the summary JSON; census numbers committed | — |
| 2. Measurements and record | `2-record` | §6, §9 steps 2–4 and the early exit, §11: timings, pass bar, the preprocessor pick from phase 1's numbers, the decision record; status set to done | §11 filled in with every required item; Spec 012 updated if the recommendation changes it | 1 |
