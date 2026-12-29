---
spec: "024"
status: done
depends_on: ["001", "004", "006", "008", "011", "017", "023"]
---

# Spec 024: Environment Capture & Environment Key

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-024-environment-capture--environment-key) (Q4, pre-spec §5). This file says exactly what to build.
> Contract: `environment.key` in [`schema/session.schema.json`](../../../schema/session.schema.json) (its description text; no shape change). Code: `EnvironmentCapture` and `EnvironmentKey` in `Xping.Session`; `RunnerSlowdown` in `Xping.Core`; `--env` in `Xping.Cli`. No new diagnostic code.

## 1. Summary

History is kept per environment: the same test on a Windows leg and a Linux leg, or with and without a database, has two baselines (pre-spec §5). The environment key says which baseline a run belongs to. It is built once, stored in the session (Spec 001 §3.3), and never rebuilt. This spec fixes:

- what is captured from each provider and the process, and which parts go into the key (§4);
- how job names and matrix legs are read on each provider, shards left out (§5);
- the key's string format, with every part unambiguous (§6);
- `--env`, the explicit override (§7);
- multi-targeting: `target` is beside the key, not in it (§8);
- the runner slowdown factor XP002 uses to say "slow runner, re-run" (§9).

Rule of thumb, from Q4: **the key names the kind of machine and the job, never the machine.** A hosted runner gets a new name per VM, so a key with the runner name never builds a baseline. A key without the job mixes unrelated jobs.

## 2. Conventions

As Spec 001 §2. Also:

| Term | Meaning |
|---|---|
| Part | One value that goes into the key: OS, architecture, image, pool, job name, matrix leg. |
| Leg | One combination of a matrix: what the matrix varies (OS, runtime, database), whatever it means. |
| Shard | One of N jobs that split one test suite. Shards run the same tests' halves on the same kind of machine, so they share a key. |
| Variables | The process environment variables, read through a lookup (`Func<string, string?>`). Tests pass fixtures; nothing reads the real environment (AGENTS.md). |

## 3. API

```csharp
// Xping.Session/Models/Environments (netstandard2.0, shared with the SDK)
public static class EnvironmentCapture
{
    // The provider is the CLI's choice (Spec 008 §8) or, in the SDK, DetectProvider's.
    // null: no CI. Only host facts are used.
    public static SessionEnvironment Capture(CiProvider? provider, Func<string, string?> variables, HostFacts host);
    // The same from parts already read: Capture is Build(ReadJob(…), ReadRunner(…), host). ProviderStamping
    // calls this with ProviderContext.Job and .Runner, so the CLI and the SDK build the same key.
    public static SessionEnvironment Build(JobIdentity? job, RunnerFacts? runner, HostFacts host);

    // The SDK's choice: the one provider whose marker variable is set (Spec 008 §4, "active when"); none or several: null.
    public static CiProvider? DetectProvider(Func<string, string?> variables);

    // What the provider readers use (Spec 008 §4). Pure, no host facts.
    public static JobIdentity? ReadJob(CiProvider provider, Func<string, string?> variables);    // §5
    public static RunnerFacts ReadRunner(CiProvider provider, Func<string, string?> variables);  // §4.2
}

// Spec 008's RunnerFacts, moved here and given the provider's OS and architecture (§4.2).
public sealed record RunnerFacts(RunnerOs? Os, RunnerArch? Arch, string? Image, string? Pool,
    IReadOnlyList<string>? Tags, RunnerType? Type, string? Name);

public sealed record HostFacts(RunnerOs? Os, RunnerArch? Arch, int? CpuCount)   // moved from Spec 008 §9
{
    public static HostFacts Current { get; }                                     // §4.1
}

public static class EnvironmentKey
{
    public static string Build(RunnerClass? runnerClass, JobIdentity? job);       // §6
    public static SessionEnvironment WithOverride(SessionEnvironment environment, string? envOverride);  // §7
}

// Xping.Core/Statistics
public static class RunnerSlowdown
{
    // One entry per runner group of the environment (§9.1); a group with too few tests is absent.
    public static RunnerSlowdowns Compute(EnvironmentRun environment, IBaselineSource baselines, SlowdownExclusions? exclusions);  // §9
}
public sealed class RunnerSlowdowns
{
    public SlowdownFactor? For(TestSession session);   // the factor of the runner that ran this session
}
public sealed record SlowdownFactor(double Factor, int Tests);
public sealed record SlowdownExclusions(IReadOnlySet<string> DeclarationKeys, IReadOnlySet<string> Paths)
{
    public static SlowdownExclusions None { get; }
    // null when either input is null: the diff is unknown, so no factor (§9.2).
    public static SlowdownExclusions? From(IReadOnlyList<ChangedFile>? files, IReadOnlyList<TestChange>? tests);
}
```

- **One capture for every writer.** The SDK (Spec 061), `capture` (Spec 080) and the CLI's provider readers (Spec 008) all call `EnvironmentCapture`. Spec 008 §9 lets a session file's own environment win, because its writer ran in the job. That only works if every writer builds the same key from the same variables. So the job and runner rules live in `Xping.Session`, which the SDK references, not in the provider projects. Every key part comes from provider variables where the provider has them (§4.2), so an x64 test host under emulation and a native CLI in one job agree.
- **When the SDK and the CLI pick different providers** (several markers set and `--provider` chosen), the SDK's session has another `run.provider` or none. With another provider, Spec 022 §7.1 doesn't select it (XPD034). With none, its environment has no job and takes the context's (§7.1). Either way a key built without the job never reaches history. `DetectProvider` reads the marker variables of Spec 008 §4; a test keeps it in step with the adapters' `IsActive`.
- `ProviderStamping.Environment` (Spec 008 §9) becomes `EnvironmentCapture.Build(context.Job, context.Runner, host)` plus `EnvironmentKey.WithOverride`; with no context, `Build(null, null, host)`. `ProviderContext.Job` and `.Runner` are filled by `ReadJob` and `ReadRunner`. `RunnerFacts` and `HostFacts` move to `Xping.Session` with it.
- `EnvironmentKey.Rebuild` is deleted. Nothing rebuilds a stored key (Spec 001 §1). A key is built in `Capture`, and again only by `WithOverride` when `--env` sets the leg (§7).

## 4. What is captured

### 4.1 From the process

`HostFacts.Current`: `Os` from `RuntimeInformation.IsOSPlatform` (Linux, Windows, macOS; anything else absent); `Arch` from `RuntimeInformation.OSArchitecture` (X64, X86, Arm64, Arm; anything else absent), not `ProcessArchitecture`: the key names the machine, not how the test host was built; `CpuCount` from `Environment.ProcessorCount`, which .NET limits to a container's CPU quota.

Host facts are the fallback for OS and architecture: provider variables win where they exist (§4.2; none on GitLab, where the process is used, so an emulated SDK host there can still disagree, §14). The SDK runs inside the test host, which may be an x64 process under emulation on an Arm64 runner, or a .NET Framework host that reports the emulated architecture. A provider variable is the same for every process of the job, so the SDK and the CLI build the same key. CPU count always comes from the process.

### 4.2 From the provider

`†` means unverified here, as in Spec 008 §4: the provider spec (047–049) confirms it with recorded fixtures and updates this table. A wrong name reads as absent, which only makes the key coarser.

| Field | GitHub Actions | GitLab CI | Azure Pipelines | In the key |
|---|---|---|---|---|
| `runnerClass.os` | `RUNNER_OS` (`Linux`, `Windows`, `macOS`), else process | process | `AGENT_OS` (`Linux`, `Windows_NT`, `Darwin`), else process | yes |
| `runnerClass.arch` | `RUNNER_ARCH` (`X86`, `X64`, `ARM`, `ARM64`), else process | process: `CI_RUNNER_EXECUTABLE_ARCH` is the runner manager's, and Kubernetes or autoscaling executors run jobs on other nodes | `AGENT_OSARCHITECTURE` (`X86`, `X64`, `ARM`, `ARM64`), else process | yes |
| `runnerClass.image` | `ImageOS` (hosted only) | — | `ImageOS` on Microsoft-hosted agents | yes |
| `runnerClass.pool` | — | — | — (no variable holds it, Spec 048 §3.3; never the API) | yes |
| `runnerClass.tags` | — | `CI_RUNNER_TAGS` (JSON array; sorted ordinal, duplicates and blanks dropped) | — | **no** (below) |
| `job.name`, `job.matrixLeg` | §5.1 | §5.2 | §5.3 | yes |
| `runner.type` | `RUNNER_ENVIRONMENT` (`github-hosted`, `self-hosted`) | — (no variable; Spec 049 §3.3) | `AGENT_ISSELFHOSTED` (`0`, `1`; undocumented) | no |
| `runner.cpuCount` | process | process | process | no |
| `runner.name` | `RUNNER_NAME` | `CI_RUNNER_DESCRIPTION` | `AGENT_NAME` | no; sensitive |

Not captured, on purpose:

- **Runtime and tool versions.** Q4: nothing Xping must understand about the stack. A matrix that varies them shows up as a leg.
- **GitHub `ImageVersion`.** It changes every week or two, so a key with it would restart every baseline at each image update.
- **GitLab `CI_JOB_IMAGE`.** Teams often build a test image per commit (`app-test:$CI_COMMIT_SHA`); a key with it would never build a baseline. A matrix over images shows up in the leg.
- **GitLab runner tags in the key.** `CI_RUNNER_TAGS` are the tags of the runner that took the job, not the tags the job asked for. A job with `tags: [docker]` that runs on `docker,linux` one day and `docker,large,linux` the next would split its baseline by machine, which Q4 rules out. The job's requested tags are fixed by its definition, so the job name already stands for them. Tags are stored for information. GitLab has no variable with the requested tags (Spec 049 §4.4), so they stay out for good.
- **CPU count in the key.** Q4: information only. A job moved to a bigger runner keeps its key; the slowdown factor (§9) shows the change, and the stored count explains it.
- **Values from the provider API.** Key parts come only from variables and the process. A PR job without the API token must get the same key as the default-branch job that has it, or no PR ever finds a baseline.

### 4.3 Local runs

No CI provider (Spec 008 §3.2: no context): only host facts, so a laptop's key is `macos-arm64`. It never equals a CI key with a job, and a host-only session read in CI takes the context's environment (§7.1), so local runs never land in a CI baseline. Which CI environment a local run is compared with is each rule's: XP002 every environment (Spec 029 §7.1), XP005 the one Spec 032 §6.1 picks.

## 5. Job identity

The job name says which job of which pipeline ran the tests; the leg says which matrix combination. Both are read from variables, each provider its own way. A name or leg that is blank after trimming is absent.

### 5.1 GitHub Actions

- `job.name` = `<workflow file>:<job id>`. The workflow file is the path in `GITHUB_WORKFLOW_REF` (`owner/repo/.github/workflows/ci.yml@refs/heads/main`) with the `owner/repo/` prefix, everything from the first `@` (branch names may contain `@`; workflow paths don't), and a leading `.github/workflows/` removed: `ci.yml`. The job id is `GITHUB_JOB`. Two workflows that each have a job `test` are two jobs. The ref is cut off because a PR runs the same workflow from another ref and must get the default branch's key. Without `GITHUB_WORKFLOW_REF` (older GitHub Enterprise Server), `GITHUB_WORKFLOW` (the workflow's name) is used instead.
- `job.matrixLeg`: absent. GitHub exports no matrix values or leg name. Matrix jobs pass the leg with `--env` (§7), by the rule Spec 043 §7.7 documents.
- Shards are matrix legs on GitHub (`shard: [1, 2, 3]`), so they are left out of the `--env` value (§7, Spec 043 §7.7).

### 5.2 GitLab CI

`CI_JOB_NAME` holds both the job and its place in a `parallel` set:

1. **Shard suffix.** When `CI_NODE_INDEX` and `CI_NODE_TOTAL` are set and the name ends with ` <CI_NODE_INDEX>/<CI_NODE_TOTAL>` (`test 2/3`), that suffix is removed. Only that exact suffix: a job someone named `build 1/2` without `parallel` keeps its name.
2. **Matrix suffix.** When the name ends with ` [<values>]`, optionally preceded by `:` (`rspec: [2.7, mysql]`, the form `parallel: matrix` writes, recorded on gitlab.com by Spec 049; matrix legs also set `CI_NODE_INDEX` and `CI_NODE_TOTAL`, which rule 1 ignores, since the name doesn't end ` 1/2`), the text inside the brackets is `job.matrixLeg` (`2.7, mysql`) and the rest, trimmed, is `job.name` (`rspec`). A job someone named `deploy [prod]` is read as job `deploy`, leg `prod`; both are in the key either way, so parsing merges nothing.
3. Otherwise the name is `job.name` and there is no leg.

One `.gitlab-ci.yml` per project, so the job name needs no pipeline prefix. Child pipelines that reuse a job name share a key; `--env` separates them.

### 5.3 Azure Pipelines

- `job.name` = `<pipeline>:<stage>:<job>`: `BUILD_DEFINITIONNAME`, `SYSTEM_STAGENAME` and `SYSTEM_PHASENAME` (the job's name in YAML). A stage named `__default` (a pipeline without stages) is left out, with its `:`. Two pipelines in one repo with a job `Test` are two jobs. Renaming a pipeline starts new baselines.
- `job.matrixLeg` = `SYSTEM_JOBNAME`, which is the leg's name in a `strategy: matrix` job, unless it is:
  - equal to `SYSTEM_PHASENAME` or `__default`: not a matrix job;
  - `Job<SYSTEM_JOBPOSITIONINPHASE>` with `SYSTEM_TOTALJOBSINPHASE` above 1: a slice of `strategy: parallel`, a shard. Left out.

Confirmed by Spec 048's recorded fixtures of a plain job (`SYSTEM_JOBNAME` is `__default`), a pipeline without stages, a matrix job and a `parallel` job.

## 6. The key (`EnvironmentKey.Build`)

The key is a list of segments joined by `/`, in this order, each present only when its part is known:

| Segment | Form | Example |
|---|---|---|
| platform | `<os>-<arch>`, or `<os>` or `<arch>` alone | `linux-x64` |
| image | `image:<value>` | `image:ubuntu24` |
| pool | `pool:<value>` | `pool:Build Agents` |
| job name | `job:<value>` | `job:ci.yml:test` |
| leg | `leg:<value>` | `leg:2.7, mysql` |

- No part known: `default` (unchanged from Spec 001). Never empty.
- OS and architecture use the schema's spellings (Spec 001 §3.3). Their values never overlap, so the platform segment needs no label. Every other segment has one, so a missing part never shifts another into its place.
- **Escaping.** Each value is trimmed, then these characters are written as `%` and two uppercase hex digits per UTF-8 byte: `%`, `/`, every character below U+0020 and U+007F. Nothing else is escaped, so ordinary names stay readable. `:` needs no escaping: a label ends at the first `:` of its segment. With this, every key maps back to exactly one set of parts (FU-001-0001).
- Examples:

| Where | Key |
|---|---|
| GitHub hosted, `ubuntu-latest`, workflow `ci.yml`, job `test` | `linux-x64/image:ubuntu24/job:ci.yml:test` |
| GitHub self-hosted Arm64 Linux, same job | `linux-arm64/job:ci.yml:test` |
| GitLab, job `rspec: [2.7, mysql]` | `linux-x64/job:rspec/leg:2.7, mysql` |
| GitLab shard `test 2/3` | `linux-x64/job:test` (every shard) |
| GitHub matrix job with `--env "windows-pg16"` on `windows-2022` | `windows-x64/image:win22/job:ci.yml:test/leg:windows-pg16` |
| Azure Pipelines, pipeline `CI`, no stages, job `Test`, matrix leg `windows_net8`, `windows-2022` agent | `windows-x64/image:win22/job:CI:Test/leg:windows_net8` |
| A laptop | `macos-arm64` |

- **The format is part of the stored value, not a parse target.** Readers compare keys ordinally (Spec 023 §5.2, Spec 006 §2) and never split them. A later change to this algorithm is a new key: the old one is never rewritten (Spec 001 §1), and that environment starts new baselines. The interim key of Spec 001 §3.3 is replaced outright; dev histories are reset, not migrated.

## 7. `--env`

- `--env <value>` on `check` and `record` (and `capture`, Spec 080) names the matrix leg. `WithOverride` sets `job.matrixLeg` to the value, replacing any leg the provider gave, builds the key again from the environment's stored parts (§6), and sets `keySource: override`. The runner class and job name stay as captured. There is no config key (Spec 005 §6.7).
- Why the leg and not the whole key: a whole-key override drops the runner class. A job moved from `ubuntu-latest` to `windows-latest`, or to a new image, would keep its key and compare Windows durations with Linux baselines; two jobs passing the same matrix values would share one. With the leg, `--env` still always wins over the automatic leg (Q4), and nothing else is lost.
- The value is trimmed. Blank is no override: the key is built as usual. A value longer than 256 UTF-16 code units or with a character below U+0020 or equal to U+007F is a usage error: XPD009, exit 64, checked before anything runs. Otherwise it is escaped like any part (§6).
- The value a GitHub matrix job passes is every matrix dimension except a shard dimension, for example `--env "${{ matrix.os }}-${{ matrix.db }}"`. `init` writes one test job with no matrix; Spec 043 §7.7 documents this rule, and how to recognize a shard dimension, for teams that add one.
- `--env` applies to the context's environment (JUnit, TRX) and to a session file's own environment when it was written in this job: its `job.name`, `job.matrixLeg` (as captured) and `runner.name` all equal the context's, absent equal to absent. That covers the SDK's sessions, which can't see `--env`. A session from another job or leg (legs uploading their `.xping/` to one fan-in job, Spec 008 §9; another leg's leftovers in an uncleaned self-hosted workspace) keeps its own leg and key, so one `--env` never relabels another leg. On GitHub, then, the leg must be passed in the job that ran the tests.
- Stamping compares a file's leg with the context's leg *as captured*, which the override replaces, so `ImportContext` carries both: `Environment` is the job's environment as captured, without `--env`, and `EnvOverride` the `--env` value. `ImportContext.JobEnvironment` (`WithOverride` of the two) is what a file without its own environment gets, and the key session ids are derived over. A file environment that matches the captured one gets `WithOverride(file, EnvOverride)`.
- The same `--env` on two legs of one job (a shared template passing a constant) merges them: the user's explicit leg replaces the provider's. Accepted; it is what `--env` is for.
- On GitHub, matrix legs without `--env` share a key. Spec 023 §5.5 keeps their same-slot results apart (XPD038, which names `--env`), and Spec 006 §5.4 makes the second leg's run file `AlreadyExists`, which Spec 040 reports. No extra warning here: the provider gives nothing to detect a matrix by.

### 7.1 Session files without a job, in CI

A session file whose environment has no `job.name` was written where its writer saw no provider: an SDK that found none or several markers (§3), or a container step without the job's variables (Spec 008 §15). Its key is host facts only (`linux-x64`), the same as a laptop's. When such a file is read in CI and selected (Spec 022 §7.1, including the run-less XPD035 case), its environment is replaced whole by the context's, `--env` included: it was read in this job, which is the best fact there is, and a host-only key must never reach CI history. Spec 008 §9's "the file's environment wins" applies only to files with a job.

## 8. Multi-targeting

`target` (Spec 001 §3.4) is per execution, not per environment: one job can run one project for `net8.0` and `net10.0`. It stays out of `environment.key`. Baselines are looked up by `(test key, environment key, target)` (Spec 004 §7.4, Spec 006 §6), and Spec 023 §5.2 already makes two targets two tests. An absent target is one more value. Nothing more is built here; this section fixes that the key never includes the target, so a JUnit report without one and a TRX with one of the same job land in the same environment (Spec 023 §5.2 joins them).

## 9. Runner slowdown (`RunnerSlowdown.Compute`)

Q4: how much slower this run's runner was than usual, from the run's own passing tests. XP002 uses it (Spec 029) to say "runner 1.7× slower than baseline; re-run, don't change the test". No benchmark probe in v1.

### 9.1 Algorithm

Per environment (one `EnvironmentRun`, Spec 023), with `k` its key, and per **runner group** in it:

1. **Runner groups.** The environment's sessions of its newest `run.runAttempt` (absent is oldest), grouped by `environment.runner.name` (ordinal); sessions without one form one group. Shards share a key (§5) but run on different machines, and one slow shard VM must not be averaged away by fast ones. Earlier attempts ran on other machines too (Spec 022 §7.1) and get no factor. The runner name is sensitive (Spec 001): it is compared in memory and never written.
2. **Eligible tests.** A test counts in the group of the session its attempt came from. It is eligible when, in that run attempt, it has exactly one attempt, the attempt passed, it is not `Indistinct`, it is not excluded (§9.2), and it has a duration.
3. **Its baseline.** `baselines.Find(test.Key, k, test.Target)`. From the window, the samples with outcome `pass` and a finite, non-negative duration (`flaky` samples are left out: their duration is a retry's). Fewer than **10** such samples: not eligible. Their median `m` (the middle value; for an even count, the mean of the two middle values). The selection is the same as Spec 025 §5.3's; the median is this spec's own. `m` below **5 ms**: not eligible, because timer noise and JIT dominate at that scale.
4. **Ratio** per eligible test: its duration divided by `m`.
5. **Fewer than 30 eligible tests in the group: no factor** for it. Otherwise the factor is the median of the group's ratios (as in step 3), and `Tests` is how many. `For(session)` gives the factor of that session's group.

The median, not the mean, so a few tests that really got slower (or a cold cache on the first test) don't move the factor. The factor is not rounded; Spec 029 rounds it for display.

### 9.2 Exclusions

Q4 counts only tests whose code isn't in the diff: a changed test may be slower because its code changed. `SlowdownExclusions.From` builds:

- `DeclarationKeys`: for every Spec 017 `TestChange` with a `New` side, whatever its kind, every key `DeclarationKeys.Of` gives for that test's facts (Spec 004 §7.4): with no fingerprint, an inherited test runs under its concrete classes' names, which `Subject` alone would miss. Every such test is declared in a changed file; an `unchanged` one is excluded too, since a helper beside it in the file may have changed;
- `Paths`: both paths of every `ChangedFile` (Spec 004 §7.3, from Spec 011), repo-relative with `/`.

A test is excluded when `IdentityKeys.DeclarationKey(test.Key)` is in `DeclarationKeys`, or its first attempt's `identity.source.file` is in `Paths`. A test whose source file is unknown and that Spec 017 didn't match is eligible: one changed test among 30 or more barely moves a median.

`From` returns `null` when either input is `null` (no diff base, or Spec 011 or 017 couldn't run), and `Compute` then gives no factor at all: without the diff, a PR's own slower tests would count as a slow runner. XP002 needs a diff to fire, so it loses nothing. `SlowdownExclusions.None` is for callers that know there is no diff (tests, later tools).

Production code in the diff excludes nothing: which tests call it is unknown without coverage. A PR that slows shared code slows unrelated tests too and reads as a slow runner. Spec 029 words that case as "suite-wide slowdown: slow runner or shared code changed", never "re-run" (breakdown risk).

### 9.3 Where it is used

Pure: no IO, no clock. XP002 calls it from its `RuleInputs` (`Results`, `Baselines`, `ChangedFiles`, `TestChanges`), once per environment it reports on, and reads the factor for the session that ran the test (Spec 029 §7.2). XP002 declares `changedFiles` as an optional input for it (Spec 029 §3). `check --local` gets a factor only when its key has baselines, which a laptop's doesn't (§4.3).

## 10. Fixtures

| Path | Content |
|---|---|
| `samples/providers/<provider>/<case>.env` | Spec 008's env fixtures, extended with the variables of §4.2 and §5. |
| `samples/providers/<provider>/<case>.environment.json` (a recorded GitHub fixture: `<fixture>/environment.json`, Spec 047 §3.1) | The expected session `environment` block, key included, for that `.env` and fixed host facts (`linux`, `x64`, 4 CPUs). |

Cases per provider:

- **GitHub:** hosted (`ImageOS` set); self-hosted (no `ImageOS`, `RUNNER_ENVIRONMENT=self-hosted`); two hosted runs with different `RUNNER_NAME` (same key); two workflows with a job `test` (different keys); a PR and a push of one workflow (`GITHUB_WORKFLOW_REF` with different refs, same key); no `GITHUB_WORKFLOW_REF` (falls back to `GITHUB_WORKFLOW`).
- **GitLab:** a plain job; a `parallel: 3` shard (`test 2/3` → `test`); a matrix leg (`rspec: [2.7, mysql]`); a name ending ` 1/2` without `CI_NODE_*` (kept); tags in mixed order and duplicated (sorted, deduplicated).
- **Azure Pipelines:** a plain job without stages; a job in a stage; a matrix leg; a `parallel` slice (`Job2` → no leg); a Microsoft-hosted agent (`ImageOS`) and a self-hosted one.

Slowdown cases are built in code (`Xping.Core.Tests`), with a fake `IBaselineSource`.

## 11. Decisions

| Question | Decision |
|---|---|
| Where the capture lives | `Xping.Session`, shared by the SDK, `capture` and the provider readers, so every writer of one job builds one key (§3). |
| Job scope on GitHub | Workflow file + job id; the ref is dropped (§5.1). Two workflows with a job `test` don't merge. |
| Job scope on Azure Pipelines | Pipeline + stage + job (§5.3). |
| Shards | GitLab's ` i/n` suffix and Azure DevOps `parallel` slices are dropped (§5.2, §5.3). GitHub shards are matrix values left out of `--env` (Spec 043 §7.7) (§7). |
| Key format | Labelled segments, percent-escaping of `%`, `/` and controls; `default` when empty (§6). Unambiguous, still readable. |
| Image | GitHub and Microsoft-hosted `ImageOS`; not `ImageVersion` or GitLab's job image (§4.2). |
| Pool | Only from a variable, never the API: key parts must not depend on a token (§4.2). |
| `--env` | Names the leg and always wins over the provider's; the runner class and job name stay in the key (§7). Max 256 code units, no controls. |
| GitLab runner tags | Stored, not in the key: they are the runner's, not the job's (§4.2). |
| OS and architecture | Provider variables first, the process as fallback, so the SDK in an emulated test host and the native CLI agree (§4.1). |
| Target | Beside the key, never in it (§8). |
| Slowdown factor | Per runner group (runner name) within an environment, so a slow shard isn't averaged away. Median ratio of eligible passing tests to their window median, at least 30 tests, each with at least 10 passing samples and a median of at least 5 ms (§9.1). No factor when the diff is unknown. Ownership moves here from Spec 025. |
| Diff exclusion | Changed tests (Spec 017, every declaration key `DeclarationKeys.Of` gives) and tests whose source file changed (Spec 011); production changes exclude nothing (§9.2). |

## 12. Tests

**`Xping.Session.Tests/Environments`**
- `EveryProviderFixtureCapturesTheExpectedEnvironment` (theory over `samples/providers/*/*.environment.json`)
- `HostedVmsOfOneImageShareAKey` / `MatrixLegsOnOneImageGetDifferentKeys` / `AnOverrideWinsOverBoth`
- `ARunnerNameNeverEntersTheKey` / `CpuCountNeverEntersTheKey` / `ImageVersionNeverEntersTheKey`
- `AMissingPartShiftsNoOtherPart` (job only, leg only, image only) / `NoKnownPartIsDefault`
- `EscapedPartsAreUnambiguous` (`a[b]` vs job `a` leg `b`; a job `linux-x64/test` vs platform and job; a value with `%`; a job `x/leg:y` vs job `x` leg `y`) / `EveryKeyMapsBackToOneSetOfParts` (property test over random parts, with a test-only parser)
- `TagsAreSortedAndDeduplicated` / `RunnerTagsStayOutOfTheKey`
- `ProviderOsAndArchitectureWinOverTheProcess` / `WithoutProviderVariablesTheProcessIsUsed` / `DetectProviderNeedsExactlyOneMarker`
- `GitHubJobsAreQualifiedByTheirWorkflowFile` / `APullRequestAndAPushShareTheJobName` / `ABranchWithAnAtSignKeepsTheJobName` / `WithoutAWorkflowRefTheWorkflowNameIsUsed`
- `AGitLabShardSuffixIsDropped` / `ANameEndingLikeAShardWithoutParallelIsKept` / `AGitLabMatrixSuffixIsTheLeg`
- `AnAzureMatrixJobNameIsTheLeg` / `AnAzureParallelSliceIsNoLeg` / `TheDefaultStageIsLeftOut`
- `ABlankOverrideBuildsTheKey` / `EnvSetsTheLegAndKeepsTheRunnerClassAndJob` / `EnvReplacesAProviderLeg` / `AnEnvValueIsEscaped`
- `HostFactsMapEveryKnownValue` (from injected OS and architecture values; unknown ones are absent)

**`Xping.Evidence.Tests`** (stamping lives in `Xping.Evidence`, which `Xping.Session.Tests` can't reference)
- `EnvSetsTheLegOnAFileWrittenInThisJob` / `EnvLeavesOtherJobsSessionsAlone` / `EnvLeavesAnotherLegsLeftoversAlone` / `AJoblessFileInCiTakesTheContextsEnvironment` / `IdenticalFilesFromTwoEnvLegsGetDifferentSessionIds`

**`Xping.Cli.Tests`** (the only test project that sees the adapters)
- `TheSdksDetectionMatchesTheAdapters` (§3: `DetectProvider` against every adapter's `IsActive`)

**`Xping.Core.Tests/Statistics`**
- `AUniformlySlowerRunGivesItsRatio` (every test 1.7× its median → 1.7) / `FewerThan30EligibleTestsGiveNoFactor`
- `ChangedTestsAreExcluded` / `TestsInChangedFilesAreExcluded` / `ProductionChangesExcludeNothing`
- `RetriedFailedAndIndistinctTestsAreNotEligible` / `FlakySamplesAreNotPartOfTheBaseline` / `TooFewSamplesOrATinyMedianAreNotEligible`
- `OnlyTheNewestRunAttemptCounts` / `BaselinesAreLookedUpPerTarget`
- `EachRunnerGetsItsOwnFactor` (three shards of one key, one 2× slower) / `SessionsWithoutARunnerNameAreOneGroup`
- `ChangedInheritedTestsAreExcluded` / `AnUnknownDiffGivesNoFactor`
- `AFewMuchSlowerTestsDontMoveTheFactor`

**`Xping.Cli.Tests`**
- `EnvSetsTheLeg` (`check`, `record`) / `ABadEnvValueIsAUsageError` (control character, over 256; exit 64, XPD009)

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Session/Models/Environments/EnvironmentKey.cs` | §6 format; `WithOverride` (§7); `Rebuild` deleted. Resolves FU-001-0001. `SessionEnvironment`'s doc comments follow (tags not in the key; the override is `--env` only). |
| `docs/reference/diagnostics.md` | XPD009's text also covers bad command-line values (`--env`, and Spec 023's `--results` patterns). |
| `Xping.Session/Models/Environments/EnvironmentCapture.cs` (new), `HostFacts`, `RunnerFacts` | §3–§5. `RunnerFacts` and `HostFacts` move here from Spec 008's `Xping.Providers.Abstractions`. Provider variable names live here: `NoProviderSpecificCodeInAbstractions` (Spec 008 §13) still holds. |
| `Xping.Providers.GitHub`, `.GitLab`, `.AzureDevOps` readers | `Job` and `Runner` from `EnvironmentCapture.ReadJob` and `ReadRunner` (Spec 008 §4). |
| `Xping.Providers.Abstractions/ProviderStamping` | `Environment` calls `Capture` and `WithOverride` (§3). |
| `Xping.Evidence/SessionStamping.cs`, `SessionIds.cs`, `IEvidenceImporter.cs` | Keep a session's stored key; `--env` through `WithOverride`. No `Rebuild`. `ImportContext` gets `EnvOverride` and `JobEnvironment` (§7). |
| `Xping.Core/Statistics/RunnerSlowdown.cs` (new) | §9. |
| `Xping.Cli/Commands` | `--env` on `check` and `record`; validation (§7). Commands not yet built only parse it. |
| `schema/session.schema.json` | `environment.key` description: points to this spec, the format of §6. |
| `samples/providers/`, `samples/README.md` | §10. |

No new package, no new exit code, no new diagnostic code.

### Out of scope

- The provider readers' other fields and verifying the `†` variables (Specs 008, 047–049).
- Statistics beyond the factor (Spec 025); XP002's wording (Spec 029); which CI environment a local run is compared with (Specs 029 §7.1, 032 §6.1).
- The `--env` rule for matrix jobs and how to spot a shard dimension (Spec 043 §7.7).
- Container steps without the job's variables (Spec 080, Spec 008 §15).

## 14. Risks

- **Self-hosted machines of mixed hardware under one job** share a key and mix baselines. The stored runner name (session only) and CPU count make it visible; `--env` separates them.
- **A shared-code slowdown looks like a slow runner** (§9.2). Spec 029's wording.
- **GitHub matrix jobs without `--env` merge legs.** Spec 043 §7.7 documents it; Spec 023's XPD038 and Spec 040's second-leg report point to it.
- **Reusable GitHub workflows.** Two caller jobs calling one reusable workflow share a key: both see the caller's file in `GITHUB_WORKFLOW_REF` and the inner job id in `GITHUB_JOB` (Spec 047 §15). `--env` separates them.
- **Renaming a workflow file, pipeline or job starts new baselines.** Accepted: the name is all the provider gives, and a rename is rare.
- **`†` variables may be wrong.** A wrong variable reads as absent or as another name. Either way the key stays stable per job, which is what baselines need. The provider specs verify them.
- **GitHub container jobs** don't see `ImageOS` (Spec 047 §15). Their key then lacks the image, which is stable per job, so baselines still build.
- **Runner groups can be coarse.** GitLab's `CI_RUNNER_DESCRIPTION` names a runner registration that autoscaled VMs share, and Azure DevOps hosted agents may all report one `AGENT_NAME` (recorded: with one hosted parallel job, every job of a run ran on `Azure Pipelines 1`). Shards there fall into one group, and one slow shard is averaged with the rest: XP002 then gets a factor near 1 and gives no "slow runner" hint. It never gives a false one. A per-job id in the session would fix it (additive, Spec 001 §5), left until needed.
- **GitLab architecture under emulation.** GitLab has no variable for the job machine's architecture, so an SDK in an emulated x64 host on an Arm64 node keys as x64 while the CLI keys as arm64. Rare on Linux runners; visible as two environments.
- **Few slow tests.** Suites with fewer than 30 tests above 5 ms with 10 passing samples never get a factor. XP002 then gives its verdict without one (Spec 029).

## 15. Conflicts found while writing this spec

- **Spec 008** read `Job.Name` as `GITHUB_JOB` and left GitLab and Azure DevOps leg parsing to this spec in the readers. Jobs are now qualified by workflow or pipeline, and the rules live in `Xping.Session` so the SDK builds the same key (§3, §5). Spec 008 §3.1, §4, §9, §12.2 and §13 updated.
- **Spec 008 §14** took OS and architecture from the process only. Provider variables now win, so every writer in the job agrees (§4.1); Spec 008 updated.
- **Spec 001 §3.3, Q4 and Spec 008 §9** treated `--env` as a whole-key replacement, and put GitLab runner tags in the key. `--env` now names the leg (§7) and tags are information (§4.2); `keySource: override` keeps its meaning (the key holds a value the user chose). Specs 001, 008 and the breakdown updated.
- **Spec 008** allowed the Azure DevOps pool from the API. Key parts never come from the API (§4.2); Spec 008 §4 updated.
- **Spec 001 §3.3 and §7** described the interim key and rebuilt auto keys on stamping. §3.3 now points here, and §7's stamping and session-id bullets follow `Capture` and `WithOverride`; Spec 001 updated.
- **Spec 025, Spec 004 §7.4 and Spec 006 §13** gave the slowdown factor to Spec 025; the breakdown gave it to Spec 024. It is this spec's (§9): it needs the diff and the assembled run, which Spec 025's per-test functions don't take. Specs 004, 006 and the breakdown's Spec 025 updated.
- **Spec 022 §15** said the SDK's provider detection is separate code that may drift. It is `EnvironmentCapture.DetectProvider` now, shared with nothing in the CLI but kept in step by a test (§3); and a jobless file read in CI takes the context's environment (§7.1). Spec 022 updated.
- **Spec 061** didn't say how the SDK builds its environment. It calls `EnvironmentCapture` (§3); the breakdown's Spec 061 scope and dependencies updated.
- **Breakdown dependencies** listed 001, 008, 011. The factor also needs 004 (`IBaselineSource`), 006 (the window), 017 (changed tests) and 023 (`EnvironmentRun`). Updated.

## 16. Implementation phases

Built on `feat/spec-024-environment-key` off `main`, one branch per phase (`phase/spec-024-environment-key/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Key and capture | `1-key` | §3 (Session types), §4–§8, §10; `--env`; schema description. If Spec 008 phase 2 isn't in `main`, the readers' switch to `ReadJob`/`ReadRunner` goes into whichever lands second. | `Xping.Session.Tests`, `Xping.Cli.Tests` lists | — (Spec 008 phase 1) |
| 2. Slowdown | `2-slowdown` | §9 | `Xping.Core.Tests` list | — (Spec 004 [`IBaselineSource`], Spec 017 [`TestChange`], Spec 023 phase 1) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
