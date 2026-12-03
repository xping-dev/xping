# Spec 009 harness: Roslyn analysis performance

Throwaway harness for [Spec 009](../../docs/specs/foundations/009-roslyn-performance-spike.md). Not in `Xping.slnx`, ships nowhere, nothing references it. Deleted when Spec 038's benchmark lands.

## Repos

Pinned in [`.github/workflows/spike-009-roslyn-perf.yml`](../../.github/workflows/spike-009-roslyn-perf.yml).

| Repo | SHA | Covers (Spec 009 §3) |
|---|---|---|
| `dotnet/aspnetcore` | `4d5a145bad163f87213c6ef04218eb4c544b7b67` | xUnit, Moq, ≥ 20 000 tests, `#if` |
| `nodatime/nodatime` | `6e024ddefed3ea21169f0eca5ab5c32312adb9cf` | NUnit, `#if` |
| `microsoft/testfx` | `7d6618f42377bd6fb5215076e76d089fac21ef9d` | MSTest, AwesomeAssertions |
| `bitwarden/server` | `3eda7b5c1a222abfa5a831519d44e078609d908c` | xUnit, NSubstitute, product-shaped |
| `AutoMapper/AutoMapper` | `6fb123e235695267d63355a5871773c206db200b` | Shouldly (none of the four candidates uses it) |

## Commands

```sh
dotnet build spikes/009-roslyn-perf -c Release

# Census (§7), preprocessor policies P1/P4 (§8), identity scan timed in-process, replay size distribution.
dotnet run --project spikes/009-roslyn-perf -c Release -- census --repo <clone> --name <name> --out <dir>

# The blobs the 50-commit replay (§4) reads, one per line, for one batched prefetch.
dotnet run --project spikes/009-roslyn-perf -c Release -- replay-plan --repo <clone>
```

A clone the way the workflow makes it (never inside this repo):

```sh
git init -q <clone> && cd <clone>
git remote add origin <url>
git config remote.origin.promisor true && git config remote.origin.partialclonefilter blob:none
git fetch --no-tags --filter=blob:none --depth=3000 origin <sha>
git sparse-checkout set --no-cone '*.cs' '*.csproj' '*.props' '*.targets'
git checkout --detach <sha>
```

Every number in Spec 009 §11 comes from the workflow, which runs on push to the spike's branches and on `workflow_dispatch`. Local runs are for debugging only.

## Output

| File | What |
|---|---|
| `<name>.json` | Census summary, committed to `results/` (artifacts expire). §11 is written from these. |
| `<name>.timings.json` | Synthetic-PR runs (grouped by scan variant) and the real-PR replay, committed to `results/`. |
| `<name>.synthetic.jsonl`, `<name>.replay.json` | Raw synthetic runs, one line each, and the replay summary. Workflow artifact only. |
| `<name>.files.jsonl` | Raw, one line per test file. Workflow artifact only. |
| `runner.txt` | The runner's CPU and memory. Workflow artifact only. |

Summary fields:

- `testFiles`: `.cs` files Spec 011 §6.2's built-in rule calls tests. `testFilesWithoutTests`: of those, files with no test method at L1 (helpers, or a path the rule gets wrong).
- `testMethods`, `dataRows`, `tests`: L1's count. `tests` = methods + inline data rows (§6). `testMethodsBySuffix`: of those, found only because the attribute name ends in `Fact`, `Theory` or `TestMethod` (a team's own subclass, such as `[DatabaseTheory]`).
- `projects`: csproj folders. A file belongs to the nearest one above it; global usings and `<Using>` items apply per project.
- `otherMethodAttributes`: attributes on methods that aren't tests, top 30. A test attribute the table misses shows up here.
- `replay`: the 50 real PRs (§4), files changed per commit.
- `identityScan`: L1 over every test file, in-process (`firstPassMs` includes JIT). The cold numbers come from phase 2's synthetic runs.
- `census.c1`: tests calling a bare assertion name (`Equal(…)`). `resolvedByCsUsings`: a `using static` of an `*Assert` type is in the file or a `global using static` in the project's `.cs` files. `resolvedByMsBuildUsings`: only a `<Using Static="true">` item has it.
- `census.c2`: tests using a third-party assertion or mock library (FluentAssertions/AwesomeAssertions, Shouldly, Moq, NSubstitute) whose namespace isn't a plain `using` in the file, by the first place that has it: an alias, a `global using` in the project's `.cs` files (both readable as C#), a `<Using>` item in the csproj or a `Directory.Build.*` above it (`msBuildUsing`, read as text with no MSBuild evaluation; `MSTest.Sdk` counts), or `invisible` (an import from elsewhere, such as `eng/*.props`, or a package's implicit using). `frameworkAssertNotInFile`: the same buckets for the framework's own `Assert`, for information only: Spec 013 finds it by the test's framework, not by usings.
- `census.c4`: timeout sites (`Timeout =`, `[Timeout]`, `WaitAsync`, `TimeoutAfter`, `DefaultTimeout`, `OrTimeout`, `CancelAfter`, `Wait`, `WaitOne`) by value: literal, same-file constant, or unresolved. `implicitDefault`: `.DefaultTimeout()` or `.OrTimeout()` with no argument, whose value is in a shared helper; `shareExcludingImplicitDefault` leaves them out.
- `census.c6` and `preprocessor`: tests inactive with no symbols (P1's loss), split by symbol kind (framework, DEBUG/TRACE, other). P4's loss: test attributes in text disabled in both trees (middle `#elif`, mixed conditions), found by regex. `p2Triggered`: §8's trigger for measuring P2.
