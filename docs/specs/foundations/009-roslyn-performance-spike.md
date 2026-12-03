---
spec: "009"
status: on-hold
depends_on: []
---

# Spec 009: Spike — Roslyn Analysis Performance

> **On hold (2026-12-03): needs work outside spec-runner.** Phase 1's harness sits outside `Xping.slnx`, so the gates never build it, and every number in §11 comes from CI workflow runs that spec-runner neither waits for nor downloads. spec-runner's agents only edit files and run the `dotnet` gates, so an unattended run would stall there or write up results it never got. Build it in an interactive session, not with spec-runner. Set `status: ready` only if that changes.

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

Test counts are test methods found at L1, plus one per inline data row (`[InlineData]`, `[TestCase]`, `[DataRow]`). If no repo is near 5 000 tests, B1 is extrapolated linearly from the per-file cost, and §11 says so.

If a bar fails, §11 says which fallback brings it under and what it costs: parallel parsing, ReadyToRun, an identity scan that skips method bodies, or running the scan only when TRX or JUnit results are present. Fallbacks are measured only for a bar that fails.

## 7. Semantic census

For each repo, count each pattern and give it as a share of test methods (or test files where stated). C3 and C5 were dropped (§2); the other IDs keep their numbers because other specs cite them. Syntax-only is enough for v1 if every item is under 5 % in every repo, or §11 names a syntax workaround for each item over 5 %. C6 is judged on inactive test methods only; its file share is for information.

| ID | Pattern syntax can't resolve | Affects | Syntax workaround to check |
|---|---|---|---|
| C1 | Assertion calls without a class prefix via `using static` (`Equal(4, x)`) | 013 | Read the file's usings and the repo's global-usings files |
| C2 | Assertion or mock namespaces or types brought in by global usings or aliases (`using FA = FluentAssertions;`) | 013, 016 | Same as C1 |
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
- The workflow runs one matrix job per repo. It clones the pinned SHAs under `$RUNNER_TEMP`, never inside the checkout (`--filter=blob:none`, then a non-cone sparse checkout of `*.cs`, since the harness reads only C# files and the synthetic PR draws production files from the whole repo), prefetches the blobs the 50-commit replay reads in one batch, then caches the clone with `actions/cache`, runs the census, the PR replays and the synthetic runs, and uploads raw results as a workflow artifact.
- A summary JSON per repo (`spikes/009-roslyn-perf/results/<repo>.json`, a few KB) is committed, because workflow artifacts expire. §11 is written from those files.
- No tests for the harness. It is deleted when Spec 038's benchmark lands. Spec 071 doesn't reuse it: it measures its own cost (§13 there).

## 11. Decision record

To be filled in by the spike. Required contents:

- **Repos:** name, SHA, test-file count, test count, frameworks and libraries found, and any swap made under §3.
- **Timings:** per level (L0–L2), per file (p50, p95) and per PR (p50, p95, max) for the real PRs (warm); B1–B3 for the synthetic PR; cold vs warm and sequential vs parallel unless §9's early exit skipped them. The p95 for the typical PR is stated in one line.
- **Pass bar:** B1–B3 pass or fail, with the fallback if one fails (§6).
- **Census:** C1, C2, C4 and C6 per repo, with the verdict and any workaround (§7).
- **Preprocessor policy:** the option picked for Spec 012 and its cost (§8).
- **Recommendation:** syntax-only for v1 or not; what changes in Specs 012–016 (scope, parse options, extra facts); whether Spec 071 moves earlier; the Roslyn version used.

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

## 15. Implementation phases

Built on `feat/spec-009-roslyn-spike` off `main`, one branch per phase (`phase/spec-009-roslyn-spike/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Done when | Depends on |
|---|---|---|---|---|
| 1. Harness and census | `1-harness` | §3, §4, §5, §7, §10, and §9 step 1 with §8's P1 vs P4 (and P2 when triggered): the harness, the workflow, the Roslyn package version, the census on the candidate repos and any repo swap | The workflow runs end to end on all repos and writes the summary JSON; census numbers committed | — |
| 2. Measurements and record | `2-record` | §6, §9 steps 2–4 and the early exit, §11: timings, pass bar, the preprocessor pick from phase 1's numbers, the decision record; status set to done | §11 filled in with every required item; Spec 012 updated if the recommendation changes it | 1 |
