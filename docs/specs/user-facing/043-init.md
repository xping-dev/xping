---
spec: "043"
status: on-hold
depends_on: ["002", "005", "008", "010", "011", "024", "026", "036", "038", "039", "040", "041", "042", "047", "048", "049", "056", "057", "058", "080"]
---

# Spec 043: `xping init`

> **On hold (2026-12-03): built interactively, not by spec-runner.** The user builds it in interactive sessions, one stage at a time (§1.1, §19). Why: its four stages span M2–M5 and each waits on other specs landing in between (the M3 history specs, Spec 080's `capture`, the GitLab and Azure DevOps adapters and wrappers). spec-runner marks a spec `done` after one final acceptance check, which can't judge a spec whose parts land months apart. Whether it is complete can only be judged across all four stages, and the user does that by hand. The status stays `on-hold` until stage 4 passes; then the user sets `done`.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-043-xping-init) (pre-spec §5, §7, §8; Q7, Q15, Q27). This file says exactly what to build.
> Contract: the command (§3), what it detects and how (§5), every file it writes and the rule for files that exist (§6–§9), the setup steps it prints (§10), its output and exit codes (§11, §12). Code: `InitPipeline` and its parts in `Xping.Cli/Init` (§13), templates as embedded resources.
> Two new diagnostics: XPD064 `InitInputUnknown` (error) and XPD065 `FileKept` (warning, shared with Spec 044). No new exit code, config key or package. Options added: `--default-branch`, `--test-command`, `--no-fingerprints`. `--force` narrowed: it never replaces `.xping.yml` (§6).
> Ships in four stages, one per milestone (§1.1), decided by the user on 2026-12-03: GitHub without `capture` first, `capture` with Spec 080. Re-running `init --force` is the upgrade (§6.4).

## 1. Summary

`xping init` installs Xping in a repository in one command. It runs on a developer machine, in the repository, and changes only files there. It:

- detects the CI provider from the repository, never from a service (§5);
- writes new pipeline files: a test job (wrapped in `xping capture` from stage 3), a PR check, a default-branch `record`, a daily `compact` (§7);
- writes `.xping.yml` with defaults (§8), the AGENTS.md rules block (§9.1) and a `.gitignore` line for `.xping/` (§9.2);
- runs `xping fingerprint add --attribute` (Spec 042) unless told not to (§9.3, from stage 3);
- prints the one-time provider setup that no file can do: the writer credential, the history branch protection, the required status check, and what each needs on a paid plan (§10).

Rules of thumb: **files only, no calls.** `init` reads the repository and git's local config, nothing else: no provider API, no download (AGENTS.md hard rule). Settings that live in the provider are printed, never applied (Spec 010 §2). **New files, never edits.** `init` never rewrites a file it didn't create, except appending to AGENTS.md and `.gitignore`. A file that exists and differs is kept, with a warning (§6). **Deterministic.** The same repository and options give byte-identical files, so a second run changes nothing.

### 1.1 Stages

The full layout needs commands from later milestones: `record` and `compact` (M3), `capture`, `fingerprint add` and `check --local` (M4), the GitLab and Azure DevOps wrappers (M5). So `init` ships in stages (decided by the user, 2026-12-03). A stage is what one release's templates write, not an option: a release renders the newest stage it has, and each stage's files are complete on their own.

| Stage | Milestone | Providers | What `init` writes | Needs |
|---|---|---|---|---|
| 1 | M2 | GitHub | `xping.yml` with `test` (runs the test command, uploads its TRX or JUnit files) and `check` over those files (§7.1); `.xping.yml` (§8); the AGENTS.md block without the bullets naming `check --local` and fingerprints (§9.1); `.gitignore`. Setup steps: the required check, CODEOWNERS, plan tiers (§10.1). `check` is diff-only: no history exists yet. | 038, 047, 056 |
| 2 | M3 | GitHub | Adds `record` over the same result files and `xping-compact.yml` (§7.1, §7.5); the writer-credential and history-branch setup steps, the developer-clone hint and the README badge pointer (§10, Spec 087 §8); §8's retention line. `check` now reads history. | 040, 041, Spec 010 §11 |
| 3 | M4 | GitHub | The test step wrapped in `xping capture`; the capture folder replaces the result files as the artifact, under §7.2's session names (Spec 055 §5.1) per job and leg with `overwrite: true`, until Spec 082 phase 2 (M5) adds the attempt to the name (§7.2); `record --fan-in`; the whole AGENTS.md block; fingerprints (§9.3, `--no-fingerprints`); the skills hint once Spec 044 ships (§10.4). | 080, 042, 039 |
| 4 | M5 | GitLab, Azure DevOps | §7.3, §7.4, §10.2, §10.3, in stage 3's layout: GitLab's `record` needs sessions (Spec 040 §7.2). | 048, 049, 057, 058 |

Before stage 4, a GitLab or Azure DevOps repository (from `--provider` or §5.1) is XPD064 (`provider`, "this release writes GitHub files only; see docs/reference/ci.md"), exit 2. Sections below describe the full layout and say where a stage differs.

## 2. Conventions

As Spec 038 §2. "The repository" is `git rev-parse --show-toplevel`. Paths are repo-relative with `/`. "The CLI's version" is the informational version without build metadata (`2.0.0-alpha.1`, not `2.0.0-alpha.1+abc123`).

## 3. Command

```
xping init [--provider github|gitlab|azure-devops] [--default-branch <branch>] [--test-command <command>]
           [--no-fingerprints] [--force] [--dry-run] [--verbose]
```

- `--provider`: skip detection (§5.1). No `auto` or `none`, as the stub has it (Spec 008 §8).
- `--default-branch`: the branch `record` and `compact` run on (§5.2). Must pass Spec 005 §6.4's branch-name rule, use only ASCII letters, digits and `. _ / -` (§7.6), and differ from `history.ref`; otherwise exit 64.
- `--test-command`: the test step's command (§5.3). It is written on a shell line, after `xping capture --` from stage 3, and `capture` runs it as argv (Spec 080), so it must be one simple command: 1–1000 characters, no control characters, balanced single and double quotes, and none of `` ; & | < > ` $ ( ) `` outside quotes (a shell would split it, and only the first part would be captured). Also none of `${{`, `$(`, `$[` anywhere: GitHub and Azure DevOps expand those before the shell runs, so the file would not run what was typed (§7.6). Otherwise exit 64, with the hint to put the command in a script file and pass that.
- `--no-fingerprints`: skip §9.3 and print the command to run later. From stage 3, with §9.3.
- `--force`: replace the pipeline files and the AGENTS.md block when they differ (§6). Never `.xping.yml`: it holds the team's policy, and `init` writing its defaults over it would silently lower it. A team that wants the defaults deletes the file.
- `--dry-run`: run every stage, print what would change, write nothing. Passes `--dry-run` to the codemod.
- No `--format`. The output is for people (§11). JSON can come later, additively (Spec 007 §16).
- No interactive prompts. Anything `init` can't decide is an option, so agents and scripts can run it.

## 4. Pipeline

One `InitPipeline.RunAsync` call, in this order. Every check comes before the first write, so a run that stops on an error has changed nothing.

1. **Repository.** `git rev-parse --show-toplevel` through `GitRunner` (Spec 011 §9). Not a repository: XPD017, exit 2.
2. **Config.** `.xping.yml` from the working tree, if there is one, through Spec 005's loader. Invalid: XPD009, exit 2 (the codemod would stop on it later, after files were written). Its `history.ref` names the branch in the templates and setup steps (§7, §10), so it gets the `--default-branch` character rule (§3, §7.6) too. Spec 005 allows more (`'`, `#`, non-ASCII); such a ref is XPD064 (`historyRef`, "history.ref has characters init can't write into a pipeline file; rename it or write the files by hand"), exit 2.
3. **Detect.** Provider (§5.1), default branch (§5.2), test command and toolchain (§5.3). Anything unknown: XPD064 naming the option to pass, exit 2. Every unknown is reported, not only the first.
4. **Render.** Every file of §7–§9.2 in memory, from the templates (§7.6).
5. **Compare.** Each rendered file against the disk (§6).
6. **Write.** Files to create or replace, each atomically (§6.3), in path order. Skipped with `--dry-run`.
7. **Fingerprints.** §9.3 (stage 3).
8. **Report.** §11, then the setup steps (§10).

## 5. Detection

### 5.1 Provider

`--provider` wins. Otherwise two signals, read from the working tree and git config only:

| Signal | GitHub | GitLab | Azure DevOps |
|---|---|---|---|
| CI files | any `.github/workflows/*.yml` or `*.yaml` | `.gitlab-ci.yml` | `azure-pipelines.yml`, `azure-pipelines.yaml`, or a `.azure-pipelines/` folder |
| `origin`'s host (`git remote get-url origin`, HTTPS or SSH form) | `github.com` | `gitlab.com` | `dev.azure.com`, `ssh.dev.azure.com`, `*.visualstudio.com` |

- CI files for exactly one provider: that one.
- CI files for several: the one `origin`'s host names, if it names one of them; otherwise XPD064 (`provider`, "CI files for GitHub and GitLab; pass --provider").
- No CI files: the one `origin`'s host names; otherwise XPD064 (`provider`, "no CI files and no known host in origin; pass --provider"). Self-hosted GitLab, GitHub Enterprise and Azure DevOps Server hosts aren't guessed.

Spec 008's env detection doesn't apply: `init` runs outside CI. Files `init` wrote earlier count as CI files, so a second run detects the same provider.

### 5.2 Default branch

Needed on GitHub and Azure DevOps, whose triggers name the branch. GitLab templates use `$CI_DEFAULT_BRANCH` and skip this.

`--default-branch`, else `git symbolic-ref --short refs/remotes/origin/HEAD` without its `origin/` prefix (as Spec 039 finds the default branch). Nothing: XPD064 (`defaultBranch`, "origin/HEAD is not set; pass --default-branch or run `git remote set-head origin --auto`"). The detected value gets §3's checks too; one that fails them is XPD064 (`defaultBranch`, naming the rule), exit 2, since the user typed nothing wrong.

### 5.3 Test command and toolchain

`--test-command` wins, with no toolchain setup: the templates carry a comment where the team adds it (§7). Otherwise .NET is recognised, since C# is the only analyzed language in v1:

| Found at the repository root (tracked or untracked-not-ignored) | Test command |
|---|---|
| exactly one `*.sln` or `*.slnx`, `global.json` sets `test.runner` to `Microsoft.Testing.Platform`, and the TRX extension is referenced | `dotnet test --solution <file> --report-trx` |
| exactly one `*.sln` or `*.slnx` otherwise | `dotnet test <file> --logger trx` |
| no solution, exactly one `*.csproj` | as above, with the project (`--project <file>` under MTP) |

The command must write result files: before stage 3 the test job uploads them for `check` and `record` (§7.1), then `capture` imports the first run from them (Spec 080), and nothing else would. Under MTP, `--report-trx` exists only with `Microsoft.Testing.Extensions.TrxReport` (Spec 081 §5): MSTest's SDK brings it, xUnit v3 doesn't. "Referenced" means every test project has it, since under MTP each test app rejects an option it doesn't know. A test project is a `*.csproj` whose text names `xunit.v3`, `xunit`, `MSTest`, `NUnit` or `TUnit` (`git grep --untracked`, as Spec 042 §7.2, so uncommitted projects count). Each must name `Microsoft.Testing.Extensions.TrxReport` or `MSTest.Sdk` itself, or a `Directory.Build.props` in its folder or above must (`Directory.Packages.props` only sets versions and doesn't count). Not found: XPD064 (`testCommand`, "MTP without the TRX extension; add Microsoft.Testing.Extensions.TrxReport or pass --test-command").

A root `global.json` with `sdk.version` sets the toolchain step: `actions/setup-dotnet` with `global-json-file`, `UseDotNet@2` with `useGlobalJson`, GitLab's `mcr.microsoft.com/dotnet/sdk:<sdk.version>`, the exact version (a `<major>.<minor>` tag follows the newest feature band, which `global.json`'s default `rollForward: latestPatch` refuses). Without `sdk.version` (no `global.json`, or one with only `test` or `msbuild-sdks`), the hosted image's SDK is used on GitHub and Azure DevOps, and `mcr.microsoft.com/dotnet/sdk:10.0` on GitLab.

Anything else (several solutions, none, another language): XPD064 (`testCommand`, "no single .NET solution at the root; pass --test-command"). `global.json` is read as Spec 081 reads it (comments and trailing commas allowed).

## 6. Files that exist

### 6.1 The rule

Each file `init` writes is one of:

| Status | When | Without `--force` | With `--force` |
|---|---|---|---|
| `created` | absent | written | written |
| `unchanged` | same bytes as rendered, line ends ignored | nothing | nothing |
| `kept` | different bytes | left alone, XPD065 | replaced (pipeline files), or left alone (`.xping.yml`) |

"Same bytes" ignores only line ends (CRLF equals LF: a Windows clone with `core.autocrlf=true` checks the LF files out with CRLF); nothing else: a re-run after an upgrade that changes a template reports `kept` until `--force`. That is how a team picks up new templates.

### 6.2 Appends

AGENTS.md (§9.1) and `.gitignore` (§9.2) are edited in place, never replaced: the text `init` adds is appended or swapped between its own markers. Their status is `created`, `updated`, `unchanged` or `kept` (the block exists and differs, without `--force`). The block and line are compared with line ends ignored, as §6.1.

### 6.3 Writing

As Spec 042 §11.2: each file goes to a temporary file in its own directory, then is moved over the target, so a crash leaves the old file or the new one. A new file is created with `FileMode.CreateNew` and replaces nothing that appeared since §4.5. A file to replace or append to is read again just before the move; if its bytes changed since §4.5 it is left alone (XPD065, `changed`). New files are UTF-8 without BOM, LF line ends. Appends keep the file's own encoding (BOM or not) and its first line end. Folders are created as needed. A write error is XPD046, exit 2; files written before it stay and are listed (§11).

The writer is the one Spec 042 uses for source files. Stage 1 comes before Spec 042 (M4), so phase 1 writes it in `Xping.Cli/Files/AtomicFileWriter` to Spec 042 §11.2's rules, and Spec 042 uses it from there.

### 6.4 Upgrading

A release with a new stage, or with changed templates, renders other bytes. Re-running `init` reports each such file `Kept` (`differs; --force replaces it`); `init --force` replaces the pipeline files and the AGENTS.md block between its markers (§9.1), and runs what the new stage adds (fingerprints from stage 3). So the upgrade is: re-run with `--force`, review the diff, commit. Edits a team made to `init`'s files show in that diff. `.xping.yml` is never replaced, and is the same in every stage except stage 2's retention line, which the report prints instead (§8). No migration code: nothing reads an older stage's files.

## 7. Pipeline files

### 7.1 Layout

One layout on every provider, so the docs and Specs 038 and 040 have one story:

| Job | Runs on | Does | Credentials |
|---|---|---|---|
| **test** | PRs, merge queues, default-branch pushes | checkout, toolchain, install Xping, `xping capture -- <test command>`, upload the capture folder as an artifact (also when tests fail) | read only |
| **check** | PRs and merge queues, after test, also when it failed | checkout, install, download the artifact, `xping check --results <sessions>` | the PR comment token (Spec 035), read access to the history branch |
| **record** | default-branch pushes, after test, also when it failed | checkout, install, download the artifact, `xping record --fan-in --results <sessions>` | the writer credential, in this step only |
| **compact** | daily schedule and manual runs on the default branch | checkout (depth 1), install, `xping compact` | the writer credential, in this step only |

Why three jobs and not one:

- **The writer credential never shares a job with test code** (Spec 040 §7.2, Spec 010 §10). On GitHub an environment secret needs its own job, and that job fails on a PR when the environment allows only the default branch. On GitLab CI/CD variables are per job. So `record` is a fan-in over `capture`'s session files (Spec 040 §7.1), and so is `check`.
- **The comment token stays out of the test job** for the same reason, at the cost of one more checkout.
- **Sessions, not JUnit or TRX, cross jobs** (from stage 3). Result files carry no environment and would take the fan-in job's key (Spec 008 §9). `capture`'s sessions carry the test job's, and its re-runs (Spec 080).
- **One `check` per PR** (Spec 038 §8).
- **`check` and `record` run when tests fail**, or history counts no failures (Spec 040 §7.2) and the PR gets no report.

**Before `capture` (stages 1 and 2).** The same jobs, with result files instead of sessions: the rule above, and §7.7's that result-file artifacts never reach a fan-in, start with stage 3. `test` runs the test command as a plain step and uploads its result files as the artifact `xping-results.test`: Spec 055 §5.1's name for a job's result files, so a later backfill attributes them to `test`. One name with `overwrite: true`, so a re-run of the test job replaces it instead of failing with 409 (§7.2); nothing reads an earlier attempt before XP005. The upload path is §8's `results` pattern; with `--test-command`, `TestResults/`, and the step's comment says to write TRX or JUnit there or change the path. `check` and `record` download it with `pattern: xping-results.test` and `merge-multiple: true` into `$RUNNER_TEMP/xping-results`: a pattern that matches nothing doesn't fail the step, as `name:` would when tests wrote no file and nothing was uploaded. The `xping` step creates the folder first, so a run with no upload reads as no results (XPD029), and passes that folder as `--results`, so config `results` is never globbed in a job that didn't run the tests. `record` has no `--fan-in`. TRX and JUnit carry no environment, so each job imports them under its own key (Spec 040 §7.2, Spec 038 §5.1):

- `check`'s run matches no history environment, so XP002 compares with every one (Spec 029 §7.1 step 4) and computes no runner factor (Spec 029 §7.2): its `rerun` and `suiteSlowdown` verdicts can't fire until stage 3. XP003 reads no results (Spec 030 §3). In stage 1 there is no history, so `check` is diff-only.
- `record` writes the run under the `record` job's key, not `test`'s. A backfill (Spec 055 §5.1) of the same artifact, for runs `record` didn't write (stage 1's), attributes it to `test`, as stage 3's sessions are (Spec 008 §9). So until stage 3 history has two keys for one test job, and the upgrade leaves `record`'s key behind: once the `test` key has any run, XP002 keeps only it and has no history verdict until it reaches the floor (5 passing samples, Spec 029 §7.1 steps 3–4). Accepted: the other way, the writer credential in the test job, breaks the first rule above.

The artifact is downloaded into a fresh folder outside the workspace (GitHub `$RUNNER_TEMP/xping-sessions`, Azure DevOps `$(Agent.TempDirectory)/xping-sessions`; GitLab restores artifacts to their path, and its default `GIT_CLEAN_FLAGS` remove ignored leftovers). A self-hosted agent that keeps `.xping/` between runs would otherwise hand an earlier run's sessions to the fan-in (Spec 040 §7.3). The test job uploads `.xping/capture/`, which holds one folder per `capture` call (a group: `summary.json` and its session files, Spec 080 §5.1). `<sessions>` is the downloaded folder itself, not a glob, so `ResultReader` reads each group whole and never reads `summary.json` as a result file (Spec 080 §6.3). It differs per provider: `actions/upload-artifact` and `PublishPipelineArtifact` upload the capture folder's contents, so on GitHub and Azure DevOps the groups sit at the download folder's root (`$RUNNER_TEMP/xping-sessions`, `$(Agent.TempDirectory)/xping-sessions`); GitLab restores the full path (`.xping/capture`, read with Spec 080 §6.2's selection of this pipeline's groups). A template test downloads a fixture artifact layout per provider and checks the path reads every group (§14). `init` passes `--results` explicitly; it replaces config `results` and any default discovery (Spec 080 §6.3).

### 7.2 GitHub

Two new files (one in stage 1; three from Spec 051's phase 3, below):

- `.github/workflows/xping.yml`: `on: pull_request`, `merge_group`, `push` to the default branch. Jobs `test`, `check` (`name: xping check`), `record` (from stage 2).
- `.github/workflows/xping-compact.yml`: `on: schedule` (§7.5) and `workflow_dispatch`. Job `compact`. From stage 2.

Stage 1 keeps the `push` trigger: the default-branch run uploads results a later backfill reads (Spec 055), and stage 2 adds only a job. Stages 1 and 2 have no capture step: the test command runs in a plain `run: |` step, and the upload and download steps are §7.1's; the artifact rules below (session names, `include-hidden-files`) start with stage 3; stages 1–2 already download with `pattern` and `merge-multiple` (§7.1).

Details:

- `permissions: {}` at the top; each job lists its own. `test`: `contents: read`. `check`: `contents: read`, `pull-requests: write` (the comment), `actions: read`. `record`: `contents: read`, `actions: read` (Spec 008 §6 job-time lookup). `compact`: `contents: read`.
- `concurrency`: group `xping-${{ github.event.pull_request.number || github.run_id }}`, `cancel-in-progress: true`, so a new push to a PR cancels the older run (Spec 035 §17). Other events get a group of their own: GitHub drops a pending run when a newer one joins its group, even without `cancel-in-progress`, and a dropped default-branch run is a run `record` never writes.
- `actions/checkout` at depth 1. `check` keeps the default `persist-credentials: true`: it deepens to the merge base itself (Spec 011 §4.3), which needs them. `test` sets `persist-credentials: false`, so test code can't read the job token from `.git/config` (as Azure DevOps, §7.4). `record` and `compact` set it to `false` too: they read history with their own credentials (Spec 026 §4).
- Xping is installed with `xping-dev/action` (install only, Spec 056), with `version` set to the CLI's version, right after checkout and the toolchain setup actions and before any step that runs repository code (Spec 056 §5); a template test checks the order. Commands then run as plain `run:` steps, so the YAML shows what runs.
- The upload step sets `include-hidden-files: true`: `actions/upload-artifact` skips hidden folders such as `.xping/` by default and would upload nothing.
- Stage 3 names the artifact per job and leg, `xping-results-${{ github.job }}-${{ strategy.job-index }}`, with `overwrite: true`, so a re-run replaces attempt 1's sessions and XP005 sees no CI re-run evidence: it ships before Spec 082 (M5), whose `AttemptAdmission` keeps a fan-in from reading two attempts as one run. Spec 082 phase 2 then adds the attempt, `xping-results-${{ github.job }}-${{ strategy.job-index }}-${{ github.run_attempt }}`, without `overwrite` (Spec 082 §4.1); `check` and `record` download every attempt's with `pattern: xping-results-*` and `merge-multiple: true` (Spec 082 §4.2). Why: artifact names are unique per run, not per attempt, so a fixed name without `overwrite` fails a re-run of the test job with 409 (as Spec 051 §7.1 found); stage 3's `overwrite: true` avoids that but drops attempt 1's sessions, which XP005 reads as CI re-run evidence once Spec 082 keeps them. The prefix is Spec 055 §5.1's convention for session artifacts, so `xping backfill` reads every attempt later.
- `GITHUB_TOKEN: ${{ github.token }}` is mapped on `check` and `record` steps (Spec 008 §7).
- `check` and `record`: `needs: test`, `if: ${{ !cancelled() && <event> }}`. The upload step in `test`: `if: ${{ !cancelled() }}`.
- `record` and `compact` declare `environment: xping-history` and mint the writer token there (§10.1). `XPING_HISTORY_TOKEN` is set on the `xping` step only.
- Every `uses:` is pinned by commit SHA with the version in a comment, from `pins.json` (§7.6).
- The capture step carries one comment: a matrix job adds `--env` (§7.7). Before stage 3 the test step's comment says a matrix needs `capture` (Spec 038 §5.1).

Fork PRs get a read-only token: `check` writes the step summary, no comment (Q8). From Spec 051's phase 3, `xping.yml` gets `name: Xping`, `check` writes `--format json --output "$RUNNER_TEMP/xping-result/check-result.json"`, a step uploads that file as `xping-check-result` on fork PRs only, and a third file, `.github/workflows/xping-comment.yml`, relays it as the comment on `workflow_run` (Spec 051 §7). SARIF upload is not written: it needs Code Security on private repos and a permission the team grants; `init` prints it as an optional step (§10.4, Spec 037 §10).

### 7.3 GitLab

- `.gitlab/xping.yml`: jobs `xping-test`, `xping-check`, `xping-record`, `xping-compact`.
- `.gitlab-ci.yml`: when absent, created with `include: [{ local: .gitlab/xping.yml }]` and nothing else. When present and byte-equal to that render, it is `Unchanged`. Otherwise it is not one of `init`'s files: not compared as one, never replaced, `--force` included. The report says to add the include (§11), unless the file already names `.gitlab/xping.yml`.

Details:

- No `workflow:` in `.gitlab/xping.yml`. `xping-check` needs an MR pipeline (only those carry the MR's variables). A project that runs only branch pipelines then gets two pipelines per push to an MR: its own branch pipeline and an MR pipeline with Xping's jobs only, and "Pipelines must succeed" reads the latest, which may not hold the team's tests. Switching to MR pipelines (`workflow: rules`, GitLab's documented pattern) would fix that, but jobs without `rules` don't run in MR pipelines, so the team's tests would silently drop out. Only the team can make that switch. `init` checks the existing `.gitlab-ci.yml` (and a new one it creates) for a top-level `workflow:` naming `merge_request_event`; without one, the report prints the snippet and says the team's test jobs need rules for MR pipelines first (§11).
- Rules: `xping-test` on `merge_request_event` and on pushes to `$CI_DEFAULT_BRANCH`; `xping-check` on `merge_request_event`; `xping-record` on pushes to `$CI_DEFAULT_BRANCH`; `xping-compact` when `$CI_PIPELINE_SOURCE` is `schedule`, `web`, `api` or `trigger` on `$CI_DEFAULT_BRANCH` and `$XPING_COMPACT == "1"` (the schedule sets it, §10.2), so a team's other schedules don't run it.
- Xping is installed by Spec 057's component, included as `component: gitlab.com/xping-dev/xping-ci/install@<sha> # <version>` with `inputs: { version: <CLI version> }` from `pins.json` (§7.6). It adds the job `xping-install` (no checkout, `.pre` stage), whose artifact is `.xping/bin/xping`. Every Xping job lists `xping-install` in `needs` and starts its `script` with Spec 057 §5's install block: stop when the install job's dotenv `XPING_SHA256` is missing (the install failed), refuse a checkout that tracks files in `.xping/bin/` (or a failing `git ls-files`; the toolchain image needs `git` too), copy `.xping/bin/xping` into a fresh `mktemp -d` folder, check its digest, and put that folder, never `.xping/bin/`, on `PATH`. So `xping-check` and `xping-record`, which run `when: always`, stop with a clear message when the install failed, and nothing the checkout put in `.xping/bin/` runs.
- Images: `xping-test` runs on the toolchain image (§5.3). `xping-check`, `xping-record` and `xping-compact` always get an explicit `image:`, the .NET SDK image §5.3 picks (`mcr.microsoft.com/dotnet/sdk:10.0` with `--test-command` or without `sdk.version`), since they don't inherit `default:` (below) and need glibc, ICU and `git` (Spec 057 §3.3). No `ghcr.io/xping-dev/xping` image (Spec 057 §3.1). `xping-test`'s artifacts: `paths: [.xping/capture/]`, `when: always`, so sessions of a failed test run still reach `check` and `record`.
- `xping-check`, `xping-record` and `xping-compact` set `inherit: { default: [tags] }`: a team's `default: before_script` may run repository code, and must not run next to the comment or writer token. `xping-test` inherits `default:` as usual.
- `xping-check` and `xping-record`: `needs: [xping-install, xping-test]`, `when: always` on the rule, artifacts `reports: codequality: xping-code-quality.json` with `when: always` (Spec 036 §6.4: a blocked check exits 1; `record`'s empty report is the MR widget's base).
- `xping-record` and `xping-compact` declare `environment: { name: xping-history, action: access }`, the scope of the `XPING_HISTORY_TOKEN` variable (Spec 040 §7.2, Spec 041 §7).
- `XPING_GITLAB_TOKEN` (Spec 008 §7) is scoped to the environment `xping-comment`, which only `xping-check` declares (`action: access`); project variables otherwise reach every job, the test job included. Without it `check` writes Code Quality and no MR note (Q5).
- Jobs use `stage: test`. A project whose `stages:` lack `test` edits the stage; the template says so in a comment.
- GitLab has no schedule in YAML. The pipeline schedule is a setup step (§10.2).

### 7.4 Azure DevOps

- `.azure-pipelines/xping.yml`: `trigger` on the default branch, `pr` on all branches. Stage `Test` with jobs `test` and `check` (`dependsOn: test`, `condition: and(not(canceled()), eq(variables['Build.Reason'], 'PullRequest'))`); stage `Record` with job `record` (`condition: and(not(canceled()), eq(variables['Build.SourceBranch'], 'refs/heads/<default>'), ne(variables['Build.Reason'], 'PullRequest'))`), `dependsOn: Test`.
- `.azure-pipelines/xping-compact.yml`: `trigger: none`, `pr: none`, `schedules` (§7.5) with `always: true`, branch the default branch.

Details:

- `checkout: self` with `fetchDepth: 1` on every job, explicit: a pipeline created through the REST API (as `init` creates it) doesn't get the UI's shallow default and fetches every branch, the whole history branch included (Spec 010 F5). `persistCredentials: true` on `check` and `record` only (Spec 011 §16: `check` deepens with it). The `test` job keeps the default (`false`), so test code can't read the build token from `.git/config`.
- Xping is installed with Spec 058's task, referenced by fully qualified name and the version form Spec 058 §5 settles (exact if organizations keep older task versions, else the major), from `pins.json` (`<publisher>.xping.xping-install.XpingInstall@<version>`) with `inputs: { version: <CLI version> }` and no `env:`, in every job, right after checkout and, when present, `UseDotNet@2`, and before any step that runs repository code; a template test checks the order. `SYSTEM_ACCESSTOKEN: $(System.AccessToken)` is mapped on `check` and `record` steps (Spec 008 §7).
- The writer credential comes from the service connection `xping-history` (§10.3), used only in the `Record` stage and the compact pipeline. The `xping` step is an `AzureCLI@2` task with `azureSubscription: xping-history`, `scriptType: bash` and an inline script that sets `XPING_HISTORY_TOKEN` from `az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken -o tsv`, masks it with `##vso[task.setsecret]` (a mask only, not a variable, so no later step sees it) and runs `xping`. Nothing is stored (Spec 010 A2). A self-hosted agent needs the Azure CLI. A separate stage, because a protected resource's checks run when its stage starts, and a PR run must skip the stage, not fail it.
- Artifacts: `PublishPipelineArtifact` with `condition: succeededOrFailed()`, `DownloadPipelineArtifact` in `check` and `record`.
- Azure DevOps creates no pipeline from a file. The setup steps say to create one per file (§10.3).

### 7.5 Schedule

`compact` runs once a day, off-peak, at a fixed minute that isn't `:00` (Spec 041 §7). The time comes from the repository, so runs spread across teams and a re-run writes the same file: `h` = the first 4 bytes, big-endian, of SHA-256 over `origin`'s URL normalized to `<host>/<path>` (UTF-8), or over the empty string without one. Normalized: scheme, user info and port dropped; the SSH form `git@host:path` read as host and path; a trailing `/` and `.git` dropped; Azure DevOps forms (`dev.azure.com/<org>/<project>/_git/<repo>`, `ssh.dev.azure.com/v3/<org>/<project>/<repo>`, `<org>.visualstudio.com/<project>/_git/<repo>`, `vs-ssh.visualstudio.com/v3/<org>/<project>/<repo>`) folded to `dev.azure.com/<org>/<project>/<repo>`; percent-encoding decoded; everything lowercased (GitHub, GitLab and Azure DevOps paths are case-insensitive). So HTTPS and SSH clones of one repository give one time, and a teammate's re-run writes the same file. Minute `1 + h mod 59`, hour `1 + (h / 59) mod 5`, UTC: between 01:01 and 05:59. GitHub and Azure DevOps write it as cron; on GitLab the setup step prints it (§10.2).

### 7.6 Templates and pins

- One embedded resource per file per provider under `Xping.Cli/Init/Templates/<provider>/`, plus `common/` for `.xping.yml` and the AGENTS.md block. Readable YAML with `{{name}}` placeholders; no logic beyond substitution and the few optional blocks named in §7.2–§7.4 (toolchain step, comments).
- Values substituted: the CLI's version, the default branch, the test command, the toolchain values, the cron, the history ref. Each lands in one known kind of place, written for it:
  - The default branch and history ref use only ASCII letters, digits and `. _ / -` (§3): no YAML, glob (`* ? + [ !`) or expression-quote (`'`) character. They are written as single-quoted YAML scalars, so `on` or `1.0` stay strings, and inside Azure DevOps conditions between the expression's own single quotes.
  - The test command goes only into a literal block scalar on its own line (`run: |`, and on GitLab a `- |` item of `script:`). It has no line break, so it can't end the scalar, and no `${{`, `$(` or `$[` (§3), so no provider expression sees it.
  - Placeholders never land in a key.
- `pins.json` next to the templates: commit SHA and version of every third-party action (`actions/checkout`, `actions/setup-dotnet`, `actions/upload-artifact`, `actions/download-artifact`, `actions/create-github-app-token`), of `xping-dev/action`, the GitLab component's commit SHA and version (no image, Spec 057 §3.1), and the Azure DevOps task's fully qualified name and version (exact when Spec 058 §5's check allows; a major-only reference follows every Marketplace update). The wrappers are thin and take `version` as input (Spec 056), so any pinned wrapper runs any CLI version; the pins are updated as part of the release checklist, not resolved at run time (no network). Known pins: `xping-dev/action` `9e4fc90c7897d7237ef5ee2fcdf60740302a700e` `v1.0.0` (Spec 056 §13, 2026-12-23).

### 7.7 Matrix jobs and `--env`

`init` writes new files with one test job and no matrix (Risks: CI layouts vary). A team that adds a GitHub matrix must pass the leg to `capture`, or legs merge (Spec 024 §7). The rule, in the capture step's comment and in `docs/reference/ci.md`:

- `--env` is every matrix dimension except shard dimensions, in the order the `matrix` block lists them, joined with `-`: `--env "${{ matrix.os }}-${{ matrix.db }}"`.
- A dimension is a shard dimension when its name, lowercased with `-` and `_` removed, is one of `shard`, `shards`, `shardindex`, `chunk`, `chunks`, `partition`, `slice`, `split`, `nodeindex`, `cinodeindex`. Shards of one job are one environment (Spec 024 §5); Spec 023 merges them.
- A key that only `include` adds is a dimension too.
- Each leg, shards included, uploads its own artifact under §7.2's name (`xping-results-${{ github.job }}-${{ strategy.job-index }}`, with `-${{ github.run_attempt }}` from Spec 082 phase 2), and the fan-in jobs download them with `pattern: xping-results-*` and `merge-multiple: true`, which leaves out the `xping-results.<job>` JUnit and TRX artifacts of Spec 055's convention: they must not reach a fan-in (§7.1). The sessions carry their leg, so the name only has to be unique; Spec 055 §5.1 reads `xping-results-*` as session files.

GitLab and Azure DevOps name the leg themselves (Spec 024 §5.2, §5.3): no `--env`. Code that reads an existing matrix comes with an edit mode, if ever (§16).

## 8. `.xping.yml`

Written only when absent (§6). Content:

```yaml
# Xping configuration. Every key and its default: https://docs.xping.io (reference, .xping.yml).
schemaVersion: "1.0"

# Every finding warns and nothing blocks yet. Raise rules to block once the team trusts them.
policy:
  default: warn

# Test result files your test command writes.
results:
  - "**/TestResults/*.trx"
```

- `results` only when `init` picked a .NET test command (§5.3): the pattern its TRX logger writes to. With `--test-command`, a commented-out `results` line says to set it. Written from stage 1, though only `capture` reads it (`init`'s fan-in jobs pass `--results`, §7.1), so the file is the same in every stage except for stage 2's retention line below; it is never replaced (§6.4).
- No `history.retainDays` line. Spec 010 found partial clone on GitHub.com, gitlab.com and Azure DevOps Services (§11.4 there), so `check`'s read stays small at the default 90 days on every provider `init` writes for. A self-managed server without partial clone reports XPD044 at run time (Spec 026 §11), and `docs/reference/ci.md` says to lower `history.retainDays` to about 7 there (Spec 006 §12).
- Every other key keeps its default (Spec 005 §6). The file validates with Spec 005's loader with no diagnostic (a test checks it, §14).

## 9. Other files

### 9.1 AGENTS.md block

`<repo>/AGENTS.md`. Created when absent; otherwise the block is appended after one blank line, or replaced between its markers with `--force`. The text (this spec owns it; Spec 044's skill inserts the bullets from the same template, Spec 044 §7.2):

```markdown
<!-- xping:begin -->
## Tests (Xping)

- Never weaken a test to make it pass: don't remove or loosen assertions, raise timeouts, skip or disable tests, or mock the class under test.
- If a test seems wrong, leave it and say why in your report.
- Before you finish, run `xping check --local --agent` and report what it finds.
- Never change, copy or remove a test fingerprint (`[TestFingerprint("…")]` or `// xping:fp …`). For a new test, run `xping fingerprint add <file>`; never write a fingerprint by hand.
- Never silence Xping: don't add `xping:ignore` comments, edit `.xping.yml`, or remove or change the `xping` steps in CI files. A new suppression is shown to the reviewer as added in this change.
<!-- xping:end -->
```

- Before stage 3, the block leaves out the third bullet and the fourth's second sentence: `check --local` (Spec 039) and `fingerprint add` (Spec 042) don't exist yet, and an agent told to run them would fail. The rule against changing fingerprints stays. Stage 3's block has all five; `--force` replaces the shorter one (§6.4).
- Markers are whole lines. A file with a begin marker and no end marker, or two blocks, is `kept` with XPD065 (`markers`): `init` doesn't guess where the block ends.
- Only AGENTS.md. Agent instruction files (`CLAUDE.md`, `.github/copilot-instructions.md`) stay the team's; neither command writes them. Skill files are `xping skills install`'s (Spec 044); the setup steps suggest it (§10.4).

### 9.2 `.gitignore`

`git -c core.excludesFile= check-ignore -v --no-index .xping/capture/probe`. It counts as ignored only when the source `-v` names is a `.gitignore` inside the repository: a developer's own global excludes or `.git/info/exclude` don't reach teammates, and would make the output depend on the machine. Not ignored: append `.xping/` to the root `.gitignore` (created when absent). Session files hold test names and machine details and must not be committed (AGENTS.md). Ignored already: `unchanged`.

### 9.3 Fingerprints

From stage 3 (Spec 042 is M4). `FingerprintAddPipeline` in process with `--attribute` and the whole repository (Spec 042 §3, §7.3): attribute classes for SDK-style projects without one, then a marker on every test without a fingerprint. `--dry-run` passes through. Its report is printed under a heading (§11); its diagnostics go to stderr as usual.

- **Why by default.** History is keyed by fingerprint; without one a rename loses history (Spec 002). Adoption is the cheapest moment: nobody has history to lose yet.
- **Why `--no-fingerprints`.** A first run on a large repo touches hundreds of files and conflicts with open branches (Spec 042 §11.4). A team can install first and add fingerprints a folder at a time. The report then prints `xping fingerprint add --attribute`.
- Its exit code: 0 leaves `init`'s at 0. 2 or 70 (Spec 042 §10.1) becomes `init`'s; the files `init` wrote before stay and are listed.

## 10. Setup steps

Printed after the files, per provider, numbered. `init` can't do them: they are provider settings, and `init` calls no API (§1). The same text is in `docs/reference/ci.md`; a test keeps them equal (§14).

Stage 1 prints only what needs no history and nothing Spec 010 §11 decides: GitHub steps 5 and 6 (renumbered 1 and 2) and the plan tiers' ruleset line (Spec 010 §13, from GitHub's docs). Stage 2 adds the rest.

The writer steps are Spec 010 §11.2's chosen candidates, tested on GitHub.com, gitlab.com and Azure DevOps Services: G1 (a GitHub App), L1 (a project access token, Premium) and A2 (an Entra service principal through a workload-identity service connection). Every writer is a token over HTTPS; there is no deploy key and no SSH variable (Spec 008 §7).

### 10.1 GitHub

1. Create a GitHub App with one permission, Repository → Contents: Read and write, and the webhook off. Install it on this repository only. Generate a private key.
2. Create the environment `xping-history`. Deployment branches: the default branch only. Add the variable `XPING_APP_ID` and the secret `XPING_APP_KEY` (the app's private key). The `xping` step gets a one-hour token from `actions/create-github-app-token`; the key itself doesn't expire.
3. Ruleset on `<history ref>`: restrict creations and updates, bypass list = the app.
4. Ruleset on `<history ref>`: block force pushes and deletions, no bypass list.
5. Ruleset on the default branch: require the status check `xping check` (Q27). A PR that deletes or edits out the Xping workflow then can't merge.
6. Optional: add `.github/workflows/xping*.yml` and `.xping.yml` to CODEOWNERS and require code-owner review, so a change to them needs an owner.

### 10.2 GitLab

1. Create a project access token, role Maintainer, scope `write_repository` only (Premium or higher on gitlab.com). Add it as the CI/CD variable `XPING_HISTORY_TOKEN`: Protect variable, Masked and hidden, environment scope `xping-history`. It expires after at most 365 days on gitlab.com: rotate it yearly. (The environment scope was not part of Spec 010's tested setup; it only narrows which jobs get the variable.)
2. Protect `<history ref>`: allowed to push and merge = the token's bot user only, allowed to merge = no one, force push off. Choosing a user needs Premium; on Free see §10.4.
3. Settings → CI/CD → Job token permissions: turn off Git push for the job token.
4. Create a pipeline schedule on the default branch, cron `<m> <h> * * *`, timezone UTC, variable `XPING_COMPACT` = `1`. The schedule runs every job whose rules match a default-branch pipeline, not only `xping-compact`: add `- if: $XPING_COMPACT == "1"` with `when: never` first in the rules of jobs that shouldn't run nightly (deploys, the full suite).
5. Optional, for MR notes: a project access token with scope `api` in the masked variable `XPING_GITLAB_TOKEN`, environment scope `xping-comment` (Q5). It can't be protected: MR pipelines run on unprotected branches.
6. Settings → Merge requests: "Pipelines must succeed". It blocks a failing `xping-check`, not an MR that removes the job; for that, see 10.4.

### 10.3 Azure DevOps

1. An organization admin installs the Xping extension from the Marketplace (Spec 058 §5). Organization settings → Pipelines → Settings → "Disable Marketplace tasks" must be off.
2. Create a pipeline from `.azure-pipelines/xping.yml` and one from `.azure-pipelines/xping-compact.yml`.
3. Register an app in Microsoft Entra ID: no client secret, no Azure role.
4. Project settings → Service connections → New → Azure Resource Manager → Workload identity federation (manual). Scope level: Management group (the tenant root group), so the task logs in without a subscription (with scope Subscription the login fails when the app has no role there). Name it `xping-history`. Add the connection's issuer and subject identifier to the app as a federated credential.
5. Organization settings → Users: add the app's service principal with access level Basic, to the project's Readers group.
6. On the service connection: Security → Pipeline permissions: the two Xping pipelines only. Approvals and checks: Branch control, allowed branches `refs/heads/<default>`, verify branch protection.
7. Repository security on `<history ref>` (create the branch filter first: Repositories → the repo → Security → the branch): deny Contribute, Create branch and Force push to Contributors and to both build service identities (`<Project> Build Service (<org>)`, `Project Collection Build Service (<org>)`); allow Read, Contribute and Create branch to the service principal. Project admins are in Contributors through the default team, so the deny covers them too.
8. After the first `record` run has created `<history ref>`: deny the service principal Force push and Manage permissions on `<history ref>`. The creator of a branch gets both automatically, replacing what step 7 set, so until this step the writer could rewrite history.
9. Organization settings → Pipelines → Settings: "Disable creation of classic build pipelines" on (§10.4, contexts that can read the writer).
10. Allow "Contribute to pull requests" on the repository to the identity the pipeline runs as: `<Project> Build Service (<org>)` when "Limit job authorization scope to current project" is on (the default for new projects), otherwise `Project Collection Build Service (<org>)`. That is the PR comment.
11. Branch policy on the default branch: Build validation with the Xping pipeline, required (Q27).

### 10.4 Every provider

- **Plan tiers** (Spec 010 §13). Printed as one block, always: `init` can't see the plan without an API call.
  - GitHub: on a private repository, rulesets and environment branch rules need Team or Enterprise (Pro for a personal account).
  - GitLab: project access tokens need Premium on gitlab.com; choosing a user in a protected branch needs Premium; forcing Xping's jobs into every pipeline needs Ultimate (a pipeline execution policy); code-owner approval of `.gitlab-ci.yml` and `.gitlab/xping.yml` needs Premium.
  - Azure DevOps: nothing beyond Basic access.
  - Then, per provider, what is left on the lower plan:
    - GitHub private repository on Free: no environments, so no secret only default-branch jobs can read. A repository secret works, but any same-repository PR can read it by editing the workflow. `init` says so and leaves the choice to the team; the safe choice is not to record until the plan allows it.
    - gitlab.com Free: no project access token, and a protected branch can't name a user, so history writes are **unprotected** (Spec 010 §11.2). The only writer Xping can use is a Maintainer's personal access token with `write_repository` in `XPING_HISTORY_TOKEN` (no deploy key: Xping has no SSH path). Protect `<history ref>` for Maintainers with force push off and keep job-token Git push off (§10.2 step 3, the default): with it on, a Maintainer's MR pipeline can write history, and any Maintainer can always push it from a laptop. Without a token `record` and `compact` refuse (XPD056) and `check` runs without history.
    - GitLab self-managed: not tested (Spec 010 §11.1). L1 on Premium is expected to behave as on gitlab.com.
    - Everywhere: without branch protection and the required check, any pipeline that can push may write history and a change can remove Xping's check unseen. Spec 084's verification still detects edits to history after the fact.
- **Contexts that can read the writer** (Spec 010 T8). Printed per provider, always:
  - GitHub: `pull_request_target` and `workflow_run` run on the default branch and pass the environment's branch rule. A workflow on either trigger must never check out or run PR code in a job that declares `xping-history`.
  - GitLab: protected variables reach every protected branch and protected tag. Anyone allowed to push such a branch or create such a tag can read `XPING_HISTORY_TOKEN`; keep the list of protected refs short.
  - Azure DevOps: a classic build pipeline ignores pipeline permissions (the branch control check still applies to it). Keep "Disable creation of classic build pipelines" on (§10.3 step 9). Other YAML pipelines get the service connection only if an admin permits them.
- **Developer clones** (Q15), printed on every provider (Spec 010 S3: the branch then adds under 2 KB). The history branch is about 1 GB a year (Spec 010 §11.5):
  - A new clone: `git init <dir> && cd <dir> && git remote add origin <url> && git config --add remote.origin.fetch '^refs/heads/<history ref>' && git fetch origin && git checkout <default>`. Not `git clone -c remote.origin.fetch=…`: git ignores it for the initial fetch (2.47–2.56 tested) and downloads the branch anyway.
  - An existing clone: `git config --add remote.origin.fetch '^refs/heads/<history ref>'`. That stops future fetches only; to drop what is already there: `git update-ref -d refs/remotes/origin/<history ref> && git reflog expire --expire=now --all && git gc --prune=now`.
- **Full-depth CI checkouts** (Spec 010 F5): a job with `fetch-depth: 0` (GitHub), `GIT_DEPTH: 0` (GitLab) or `fetchDepth: 0` or no `fetchDepth` on an API-created pipeline (Azure DevOps) downloads the whole history branch, about 1 GB a year, on every run. `init`'s templates don't; the report says so for the team's own jobs.
- **README badge** (Spec 087 §8), printed from stage 2 (history) on, like the developer-clone hint: ``README badge (public repositories): see https://docs.xping.io/reference/badge.html``. `init` doesn't edit the README.
- **Optional SARIF** (Spec 037 §10): a pointer to `docs/reference/sarif.md`.
- **Coding agents**: `xping skills install --target claude|copilot|cursor` (Spec 044; detection finds nothing in a repository with only AGENTS.md). `TODO(spec)`: printed only once Spec 044 ships (M4, stage 3); `init` stage 1 ships in M2.

## 11. Output

stdout, for people. Diagnostics on stderr (Spec 034). Paths and values through `TerminalText.Printable`.

```
Provider: GitHub (from origin github.com)
Created .github/workflows/xping.yml
Created .github/workflows/xping-compact.yml
Created .xping.yml
Updated AGENTS.md (Xping rules)
Updated .gitignore (.xping/)

Fingerprints:
  Added 17 fingerprints in 4 files.
  …(Spec 042 §9.1)

Next: commit these files, then do the one-time setup.
  1. …
```

- The provider line names its source: `--provider`, `CI files`, or `origin <host>`.
- One line per file, status first: `Created`, `Unchanged`, `Kept` with its XPD065 reason: `differs; --force replaces it`, `exists; init never replaces it` (`.xping.yml`), `xping:begin/end markers broken; fix them by hand` (`markers`), `changed during the run; run init again` (`changed`; the text names the running command, as `skills install` shares it, Spec 044), `Replaced`, `Updated`. With `--dry-run`: `Would create`, `Would replace`, `Would update`, and the setup steps still print.
- GitLab with an existing `.gitlab-ci.yml`: a line `Add to .gitlab-ci.yml: include: [{ local: .gitlab/xping.yml }]`, and, unless its `workflow:` already selects MR pipelines, the `workflow: rules` snippet with the note that the team's test jobs need rules for MR pipelines first (§7.3).
- With `--no-fingerprints`: `Fingerprints: skipped; run xping fingerprint add --attribute when ready.`
- A failure after some writes lists what was written, then the error.

## 12. Exit codes and diagnostics

### 12.1 Exit codes

| Code | When |
|---|---|
| 0 | Done, dry run, or nothing to change; also with files `kept`. |
| 2 | Not a git repository (XPD017); invalid `.xping.yml` (XPD009); something `init` can't decide (XPD064); a write failed (XPD046); the codemod's 2. |
| 64 | Parse errors; a `--default-branch` or `--test-command` that fails §3's checks. |
| 70 | Unexpected exception (XPD018), a git failure included; the codemod's 70. |
| 130 | Cancelled. Files written stay written; each is whole (§6.3). |

Precedence as Spec 042 §10.1: 130 > 64 > XPD046 (2) > 70 > 2 > 0. No new code: a kept file is a warning, not a failure, so a re-run in a script stays green.

### 12.2 Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD064 | `InitInputUnknown` | error | `init` can't decide the provider (§5.1), the default branch (§5.2) or the test command (§5.3), or the provider has no templates in this release's stage (§1.1). One per unknown, each naming the option to pass. Exit 2. |
| XPD065 | `FileKept` | warning | A file exists and differs from what the command (`init`, or `skills install`, Spec 044) would write and `--force` doesn't apply (§6.1): `differs`, `config` (`.xping.yml`, never replaced), `markers` (§9.1), `changed` (changed on disk during the run, §6.3). Names the file and the reason. |

Reused, with the meaning they have: XPD017, XPD009, XPD018, XPD046, and the codemod's (Spec 042 §10.2). Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers them. XPD063 is Spec 042's; these are the next free codes.

## 13. Code (`Xping.Cli/Init`)

```csharp
internal sealed record InitOptions(CiProvider? Provider, string? DefaultBranch, string? TestCommand,
                                   bool Fingerprints, bool Force, bool DryRun);

internal sealed record InitInputs(CiProvider Provider, string ProviderSource, string? DefaultBranch,
                                  TestSetup Test, string HistoryRef, string? OriginUrl);

internal sealed record TestSetup(string Command, Toolchain? Toolchain, string? ResultsGlob);
internal sealed record Toolchain(string Kind, string? GlobalJson, string? SdkImageTag);   // Kind: "dotnet"

internal enum FileStatus { Created, Unchanged, Kept, Replaced, Updated }
internal sealed record PlannedFile(string Path, byte[] Content, FileStatus Status, string? KeptReason,
                                   byte[]? OnDisk);   // the bytes compared in §4.5; re-checked before a replace or append (§6.3)
```

- `InitPipeline`: §4, §12. Returns the exit code; never throws except `OperationCanceledException`.
- `InitDetection`: §5. Reads the working tree and `GitRunner` only. Pure given a file-system and git double.
- `InitTemplates`: §7, §8, §9.1 from embedded resources and `pins.json`; `Render(InitInputs) → IReadOnlyList<(string Path, string Text)>`. Pure.
- `ComparePlan`: §6.1, §6.2 (`AgentsBlock`, `GitignoreLine` for appends). `ComparePlan`, `PlannedFile` and `FileStatus` live in `Xping.Cli/Files` beside `AtomicFileWriter`: Spec 044 uses them too.
- `CompactSchedule.For(string? originUrl) → (int Minute, int Hour)`: §7.5.
- `SetupSteps.For(CiProvider, InitInputs) → string`: §10, from embedded text.
- `InitReport`: §11.
- `InitCommand`: §3's options; the `TODO(spec)` goes.

Module rule: all in `Xping.Cli`; it already references everything it calls (Spec 042's pipeline, Spec 005's loader, `GitRunner`).

## 14. Tests

### 14.1 Fixtures (`samples/init/`)

As Spec 042 §14.1: one folder per case with `before/`, `after/`, `args.txt`, `stdout.txt`, `exit.txt`. `before/` holds a small repo (files only; the test commits them and sets `origin` and `origin/HEAD` from `args.txt`'s comment lines). Fingerprint values from a sequential generator. Goldens are the current stage's (§1.1): each stage's PR updates them, so the table describes stage 3's GitHub output and stage 4's others.

| Folder | Shows |
|---|---|
| `github-dotnet` | One `.sln`, a test project, `global.json` with VSTest; `origin` on github.com: both workflows, `.xping.yml` with `results`, AGENTS.md created, `.gitignore` created, attribute class and markers. |
| `github-mtp` | `global.json` with only `test.runner: Microsoft.Testing.Platform` and an MSTest.Sdk project: `--report-trx`, no toolchain step. An xUnit v3 variant without TrxReport: XPD064. |
| `gitlab-new` / `gitlab-existing` | No `.gitlab-ci.yml` (created with the include) / one exists (untouched; the include line printed). |
| `azure-devops` | `azure-pipelines.yml` present: both pipeline files under `.azure-pipelines/`. |
| `custom-command` | `--test-command "npm test"`: no toolchain step, commented `results`. |
| `existing-files` | `.xping.yml`, a differing `xping.yml`, AGENTS.md with prose and no block: config and workflow `kept` (XPD065), block appended with the file's CRLF. |
| `force` | As `existing-files` with `--force`: workflow and block replaced, `.xping.yml` kept. |
| `rerun` | `after/` of `github-dotnet` as `before/`: every file `Unchanged`, no write, the codemod (from stage 3) adds nothing. |
| `unknown` | Two solutions, no `origin/HEAD`, CI files for two providers: three XPD064, exit 2, nothing written. |
| `no-fingerprints` | `--no-fingerprints`: no source file changes. |
| `upgrade` / `upgrade-force` | The previous stage's `github-dotnet` `after/` as `before/` (refreshed by each stage's PR): pipeline files and the AGENTS.md block `Kept` / replaced, the new stage's files created, `.xping.yml` `Unchanged` in both. |

### 14.2 Tests

**`Xping.Cli.Tests/Init`**

- `TheProviderComesFromCiFilesThenTheOriginHost` / `CiFilesForTwoProvidersAreSettledByTheHost` / `AnUnknownHostWithoutCiFilesIsXPD064`
- `TheDefaultBranchComesFromOriginHead` / `ABadDefaultBranchIsAUsageError` / `AMultiLineTestCommandIsAUsageError`
- `OneSolutionGivesDotnetTest` / `MtpGivesReportTrx` / `TwoSolutionsAreXPD064`
- `EveryRenderedFileParsesAsYaml` (YamlDotNet, every provider and option set) / `TheTestCommandLandsOnlyInABlockScalar` (a command with `: # ' " & *` renders and parses back to the same string) / `ExpressionSyntaxInTheTestCommandIsAUsageError` (`${{`, `$(`, `$[`) / `BranchNamesLikeOnStayStrings` (`on`, `1.0`)
- `EveryUsesIsPinnedBySha` / `EveryPinInTemplatesIsInPinsJson`
- `TheWriterCredentialIsOnlyInTheXpingStep` (parsed GitHub file: `XPING_HISTORY_TOKEN` appears in no other step's env; Azure DevOps: the service connection `xping-history` is used by the `xping` step only; GitLab: only jobs with the `xping-history` environment)
- `RecordAndCheckRunWhenTestsFail` (each provider's condition) / `OnlyPullRequestRunsShareAConcurrencyGroup` (the group is `run_id` for every other event)
- `TheRenderedConfigLoadsWithoutDiagnostics` (Spec 005's loader, each variant)
- `TheScheduleIsStableAndNeverOnTheHour` (fixed URLs → fixed times; HTTPS, SSH, `.git`, user-info, case and every Azure DevOps form of one URL → one time; 10 000 URLs: minute ≠ 0, hour 1–5)
- `TheUploadIncludesHiddenFiles` / `TheGitHubArtifactIsNamedPerJobLegAndAttempt` / `FanInJobsDownloadEveryAttempt` (Spec 082 §11) / `GitLabTestArtifactsAreKeptOnFailure` / `FanInJobsReadAFreshDownloadFolder` / `AzureCheckDependsOnTest` / `TheAzureInstallTaskIsPinnedAndFirst` (qualified name and version from `pins.json`, no `env:`, before any `script` in every job) / `TheCommentTokenIsScopedToTheCheckJob`
- `AShellOperatorInTheTestCommandIsAUsageError` (`&&`, `|`, `;`, `>`, unbalanced quotes) / `MtpWithoutTheTrxExtensionIsXPD064` / `AGlobalJsonWithoutSdkVersionGetsNoToolchainStep`
- `EveryGitlabXpingJobNeedsTheInstallJob` (the include pinned by SHA, `needs: [xping-install, …]`, the install block first in `script`) / `GitlabCredentialJobsInheritOnlyTags`
- `AnExistingGitlabCiIsNeverReplaced` (with `--force`) / `AGitlabCiThatIncludesXpingGetsNoHint` / `AHistoryRefWithAQuoteIsXPD064`
- `MtpNeedsTheTrxExtensionInEveryTestProject` (one MSTest.Sdk and one xUnit v3 project: XPD064) / `UncommittedProjectsCount`
- `TheSessionsPatternMatchesEachProvidersDownload` / `OnlyTheCheckJobPersistsCredentials`
- `OnlyARepositoryGitignoreCountsAsIgnored` (a global excludes file and `info/exclude` don't)
- `TheAgentsBlockIsAppendedOnceAndReplacedOnlyWithForce` / `AHalfBlockIsKept` / `AppendsKeepBomAndLineEnds` / `ACrlfCheckoutIsUnchanged` (every file of `github-dotnet`'s `after/`, and AGENTS.md, with CRLF line ends: all `Unchanged`)
- `TheSetupStepsMatchTheCiReferencePage` (§10 text equals the blocks in `docs/reference/ci.md`; covers the README badge line from stage 2, Spec 087 §8)
- Stages (§1.1): `EachStageWritesOnlyItsJobs` (stage 1: no `record`, no compact file, no `environment:`, no writer-credential setup step; stages 1–2: no `xping capture`) / `BeforeCaptureTheFanInJobsReadTheResultArtifact` (`xping-results.test` with `overwrite: true`, downloaded by name into a created `$RUNNER_TEMP/xping-results`, passed as `--results`; `record` without `--fan-in`) / `TheAgentsBlockNamesOnlyCommandsTheReleaseHas` (before stage 3: no `check --local` or `fingerprint add`) / `AProviderWithoutTemplatesIsXPD064`. These assert one stage's output: the PR of the stage that changes it rewrites or deletes each, so the feature branch stays green.
- `InitOptionsParse` (`XpingAppTests`' `init` rows move from not-implemented to parsing)

**`Xping.Cli.IntegrationTests/Init`** (`TempGitRepo`, Spec 011)

- **Breakdown acceptance:** `EveryFixtureGivesItsAfterTree` (golden output per provider) / `RunningTwiceChangesNothing` (each fixture's `after/` again: every file `Unchanged`, modification times kept) / `ExistingFilesAreNeverReplacedWithoutForce`.
- `ADryRunWritesNothing` / `AnErrorBeforeWritingWritesNothing` (XPD064, XPD009)
- `AWriteFailureIsXPD046AndListsWhatWasWritten` (a read-only `.github/`)
- `ACodemodFailureIsInitsExitCode` / `NotARepositoryIsXPD017`
- `InitCallsNoNetwork` (a container double: `init` never resolves an `HttpClient`)

## 15. Changes to other specs

- **Spec 044:** the AGENTS.md text is this spec's (§9.1); Spec 044's skill inserts its bullets from the same template and adds how to read the JSON. Spec 044 added the fifth bullet (no suppressions) and renamed XPD065 `FileKept`. Spec 044's breakdown entry updated. `init` doesn't install skills; it suggests `xping skills install`.
- **Spec 056:** the action installs only (download, verify, put `xping` on `PATH`, run nothing; Spec 056 drops the run modes and the `command` input), which `init`'s templates use. Breakdown entry updated.
- **Spec 057:** an install-only component whose `xping-install` job hands the verified binary to the other jobs as an artifact; `xping-test` runs on the toolchain image and the other three on §5.3's .NET SDK image, with `inherit: default: [tags]` (§7.3). Its `rules` are the union of §7.3's. The skeleton's `check`, `record` and `compact` components go; their rules, environments and Code Quality artifacts are this spec's jobs. Breakdown entry updated.
- **Spec 058:** the task installs only, following Spec 056 §4's install contract; `init`'s pipelines run `xping` in script steps. Breakdown entry updated. *Settled in Spec 058 §5:* the task is referenced by fully qualified name and, if phase 2's check holds, exact version, and an org admin installs the extension (§10.3 step 1).
- **Spec 024 §7:** the shard-dimension rule is §7.7 here.
- **Spec 055:** the GitHub test artifact's name (§7.2, §7.7) follows its convention, so `backfill` can attribute it. **Spec 082** phase 2 makes the name per attempt and drops `overwrite`; stage 3 keeps `overwrite: true` until then.
- **Roadmap (breakdown), Specs 044, 066:** `init` is staged (§1.1): stage 1 in M2, stage 2 in M3, stage 3 in M4 with Spec 080, stage 4 in M5. Spec 044 starts after stage 3; Spec 066's phase 2 needs stage 1 and its `capture` cases stage 3.
- **Spec 040 §7.2:** stages 1 and 2 import TRX or JUnit in the `record` fan-in job on purpose, under that job's key (§7.1). Noted there.
- **Spec 080:** `init` passes `--results` with the downloaded capture folder to fan-in jobs (§7.1); Spec 080 §5 fixes the layout and §6.3 how the folder is read.
- **Specs 036, 038 (via Spec 046):** `docs/reference/ci.md` also says: on Azure DevOps with `failOnStderr: true`, use `--output` with `--format json` (Spec 036 §15); one `check` per GitLab job (Spec 036 §15); matrix legs use a fan-in `check` or `--no-comment` on all legs but one (Spec 038).
- **Spec 087:** `docs/reference/ci.md`'s "Every provider" block gains the README badge line of §10.4, from stage 2 on, so `TheSetupStepsMatchTheCiReferencePage` keeps holding. The stage-2+ `stdout.txt` goldens (§14.1) gain it too.

## 16. Decisions

| Question | Decision |
|---|---|
| Edit existing pipelines or write new ones | New files only (breakdown risk). Teams that would rather add steps to their own test job copy them from `docs/reference/ci.md`. |
| Job layout | test → check / record fan-in; compact on its own schedule (§7.1). Keeps the writer credential and comment token out of test code. |
| Install | The install-only wrappers (Specs 056–058), then plain `xping` commands. The wrappers stay logic-free. |
| Pinning | Third-party actions and wrappers by SHA or version from `pins.json`, updated per release; `version` = the CLI's own (§7.6). |
| Provider detection | CI files, then `origin`'s host; no env, no API (§5.1). |
| Test command | Detected for one root .NET solution or project; otherwise `--test-command` (§5.3). |
| Required status check | Printed per provider (§10): GitHub ruleset, GitLab "pipelines must succeed" (and Ultimate for more), Azure DevOps build validation. |
| Plan tiers | Always printed: the plan can't be seen without a call (§10.4). |
| Who owns the AGENTS.md text | This spec (§9.1). |
| `--force` and `.xping.yml` | Never replaced (§3). |
| Fingerprints | Run by default with `--attribute`; `--no-fingerprints` skips (§9.3). |
| `.gitignore` | `.xping/` appended when not ignored (§9.2). |
| Compact time | Derived from `origin`'s URL: stable, off the hour, spread across teams (§7.5). |
| Lower retention | Never written: every hosted provider has partial clone (Spec 010 §11.4). A self-managed server without it gets XPD044 at run time and a docs line (§8). |
| `--env` on matrix jobs | Documented rule (§7.7); `init`'s own job has no matrix. |
| SARIF | Not written; printed as optional (§10.4). |
| New exit code | None (§12.1). |
| Order against Spec 080 | **Decided by the user, 2026-12-03:** staged (§1.1). Stage 1 (M2) writes GitHub files without `capture`: the test step writes TRX or JUnit and `check` reads them, diff-only. `capture` (Spec 080) stays in M4; stage 3 wraps the test step in it then, and teams re-run `init --force` (§6.4). Stage 2 adds `record` over result files in M3 instead of waiting for sessions, accepting a new history key at stage 3 (§7.1). |

## 17. Risks

- **Tests run twice.** `init`'s workflow runs the tests next to the team's existing test job. Teams fold the steps into their job by hand, from the docs. An edit mode that does this (parsing a team's YAML) is out of scope.
- **Setup steps are tested on hosted providers only.** Spec 010 ran the writer steps on GitHub.com, gitlab.com and Azure DevOps Services; self-managed GitLab, GHES and Azure DevOps Server are untested, and the GitLab environment scope of step 1 was not part of the tested setup (§10). Provider settings move; the steps carry the date of Spec 010's runs (2026-12).
- **Pins go stale.** `pins.json` is updated per release; between releases a pinned action may get a security fix. Dependabot updates the team's copy once committed.
- **The GitLab compact schedule runs the team's default-branch jobs** too, unless they exclude `$XPING_COMPACT` (§10.2 step 4). `init` can't edit their jobs.
- **GitLab `stage: test`** fails on a project whose `stages:` omit it; the template comment says what to change.
- **The test command may not write TRX where `results` looks** (a custom `--results-directory` in a `.runsettings`). `capture` then finds nothing and says so (XPD067, Spec 080 §4.3).
- **The GitLab install job** hands a glibc binary to the toolchain image; an image without glibc, ICU or `git` fails at the first `xping` call (Spec 057 §3.3). `docs/reference/ci.md` says what the image needs. The install job's artifact expires after a day: a later retry of an Xping job needs `xping-install` retried first (Spec 057 §3.4).
- **A required check can't stop an edit that keeps the job's name but neuters it.** The edit is visible in the PR's diff; code owners on the workflow file (§10.1 step 6) make it need an owner's review. XP010 (Spec 086) can't see it when Xping no longer runs.
- **Fan-in on GitLab and Azure DevOps** gives each leg's run file the `record` job's attempt (Spec 040 §7.1, §7.3): retrying the `record` job alone counts those runs twice. The docs say not to. A later backfill skips runs already in history (Spec 052 §5.2).
- **GitLab branch and MR pipelines** (§7.3). Until the team switches to MR pipelines, an MR may show Xping's pipeline as the latest one while its own tests ran in the branch pipeline. `init` can't switch safely: jobs without `rules` would drop out. The report says so.
- **The GitLab comment token** is reachable by any same-project MR author who edits `.gitlab/xping.yml` to declare `xping-comment` (it can't be protected), and by a fork MR author whose pipeline a member runs in the parent project (GitLab warns the member first; Spec 049 §15). Its scope is `api` on this project; teams that can't accept that skip it and keep Code Quality.
- **A retried Azure DevOps test job fails its publish step**: `PublishPipelineArtifact` can't reuse a name in one run (Spec 048 §3.2), and the template's name is fixed. A per-attempt name needs sessions that carry the job attempt, or the fan-in would read two attempts as one (Spec 082 §8, O1).
- **Stage 3 changes the history key** of `record`'s runs from the `record` job's to the `test` job's (§7.1). After the upgrade XP002 has no history verdict until the new key has 5 passing samples, a few default-branch runs; XP003 is unaffected. Before stage 3, XP002's runner-slowdown verdicts (`rerun`, `suiteSlowdown`) never fire, and a backfill of stage 1's runs lands under the `test` key while `record` writes the `record` key.
- **Stages 1 and 2 import result files outside the job that ran them.** A matrix or sharded test job a team adds before stage 3 loses its legs' keys (Spec 038 §5.1); the test step's comment says so.
- **`origin/HEAD` is often unset** in clones made before it existed; the XPD064 message gives the fix.

## 18. Conflicts found while writing this spec

- **Spec 044's entry owned "the AGENTS.md text used by `init`"**, and Spec 043's listed 044 as its source, but 044 is unwritten and `init` needs the text first. This spec owns it (§9.1); Spec 044 updated.
- **The breakdown's "test step wrapped in `xping capture`" vs Spec 040 §7.2's credential rule.** On GitHub an environment secret needs a job of its own, which a PR run would fail; so `record` and `check` are fan-in jobs over `capture`'s sessions (§7.1). The breakdown entry says so.
- **The action and component skeletons run one command per step** with the binary inside the wrapper. `capture` needs Xping inside the team's test job. Specs 056–058 install only (§15).
- **The GitLab component skeleton maps the token to `GITLAB_TOKEN`** and `compact.yml` runs only on `schedule`. Spec 041 §7 listed the fixes; this spec adds `$XPING_COMPACT`, and Spec 057 moves them all into this spec's jobs (install-only component).
- **The action README's `record` example** gives the default-branch job `contents: write` with `GITHUB_TOKEN`. That is the job token Q7 forbids; the templates use the writer credential. Spec 056 rewrites the README.
- **`--force` in the stub** overwrote "files Xping created before", `.xping.yml` included. Narrowed (§3).
- **Spec 008 §8 says `init` keeps its own `--provider` without `auto`/`none`.** Kept.
- **`results` in `.xping.yml` serves both `capture`'s first-run input and `check`'s input** (Spec 005 §6.3, Spec 080). `init` passes `--results` to fan-in jobs (§7.1). Spec 080 §6.3 settles the rest: in CI with no `--results`, this run's capture groups replace config `results`.
- **Breakdown dependencies** missed 002, 008, 011, 024, 026, 036, 038, 040, 041. Updated.
- Spec 087 (README badge): §10.4 gains the README badge setup step from stage 2 on (§1.1), and `docs/reference/ci.md` with it (§14, §15).
- **Front matter and breakdown dependencies** missed 047 (stage 1), 039 (stage 3) and 048 and 049 (stage 4), which §1.1 names. Added; Spec 049 no longer depends on this spec, which made a cycle (its real runs need no built `init`).
- **The roadmap put `init` in M2**, but its templates wrapped tests in `capture` (Spec 080, M4), wrote `record` and `compact` jobs (Specs 040, 041, M3), ran `fingerprint add` (Spec 042, M4) and wrote an AGENTS.md bullet naming `check --local` (Spec 039, M4). Staged (§1.1), decided by the user on 2026-12-03; roadmap, Spec 044 and Spec 066 updated.

## 19. Implementation phases

Built interactively by the user, not by spec-runner (see the note at the top). Built on `feat/spec-043-init` off `main`, one branch per phase (`phase/spec-043-init/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Stages merge into `main` one by one, each after the user's review once its phases are done and its acceptance criteria pass; the next stage's feature branch starts again from `main`. The status stays `on-hold` until stage 4 passes; then the user sets `done`.

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Files (stage 1) | `1-files` | §1.1's provider gate, §3–§6, §8 without `retainDays`, §9.1 (stage 1 bullets), §9.2, §11–§13 without provider templates: detection, `.xping.yml`, AGENTS.md, `.gitignore`, `AtomicFileWriter`, writing, XPD064, XPD065. | All but the template, setup, fingerprint and stage tests. | — (Spec 005) |
| 2. GitHub templates (stage 1) | `2-github` | §7.1's stage 1 layout, §7.2 (`test` and `check`), §7.6 with `pins.json`; §10.1 steps 5–6 and the ruleset tier line; `docs/reference/ci.md`; fixtures `github-dotnet`, `github-mtp`, `custom-command`, `existing-files`, `force`, `rerun`, `unknown`. | GitHub template and golden tests; `TheSetupStepsMatchTheCiReferencePage`, the `check` half of `RecordAndCheckRunWhenTestsFail`; `EachStageWritesOnlyItsJobs`, `BeforeCaptureTheFanInJobsReadTheResultArtifact`, `TheAgentsBlockNamesOnlyCommandsTheReleaseHas`, `AProviderWithoutTemplatesIsXPD064`. | 1 (Specs 038, 047; Spec 056's inputs, not its release) |
| 3. History (stage 2) | `3-history` | `record` and `xping-compact.yml` (§7.1, §7.2, §7.5); §10's remaining steps and the developer-clone hint from Spec 010 §11; the `TODO(spec)`s go. | `TheWriterCredentialIsOnlyInTheXpingStep`, the `record` half of `RecordAndCheckRunWhenTestsFail`, `TheScheduleIsStableAndNeverOnTheHour`, `retain-days`, `TheSetupStepsMatchTheCiReferencePage` again, `upgrade`. | 2 (Specs 040, 041; Spec 010 §11) |
| 4. Capture (stage 3) | `4-capture` | The capture step, §7.1's session artifact under §7.2's per-job-and-leg names with `overwrite: true` and their downloads (Spec 082 phase 2 adds per-attempt names later, §1.1), `record --fan-in`, §7.7, §9.1's full block, §9.3 and `--no-fingerprints`, §10.4's skills hint when Spec 044 is in. | Every GitHub test of §14.2 but `TheGitHubArtifactIsNamedPerJobLegAndAttempt` and `FanInJobsDownloadEveryAttempt`, which Spec 082 phase 2 adds (this phase asserts the per-job-and-leg name with `overwrite: true` instead), and the `no-fingerprints` and `upgrade` fixtures. | 3 (Spec 080, Spec 042 phase 2, Spec 039) |
| 5. GitLab and Azure DevOps (stage 4) | `5-gitlab-azure` | §7.3, §7.4, §10.2, §10.3 in stage 3's layout; the provider gate goes. | The GitLab and Azure DevOps template, golden and setup tests; fixtures `gitlab-new`, `gitlab-existing`, `azure-devops`. | 4 (Specs 048, 049, 057, 058) |

Provisional setup steps never ship: stage 1 prints only steps Spec 010 §11 doesn't decide (§10), and phase 3 waits for it.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
