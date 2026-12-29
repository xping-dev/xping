---
spec: "038"
status: done
depends_on: ["005", "006", "007", "008", "011", "012", "017", "018", "019", "020", "021", "022", "023", "024", "025", "026", "027", "028", "029", "030", "031", "032", "033", "034", "035", "036", "037"]
---

# Spec 038: `xping check` (CI Mode)

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-038-xping-check-ci-mode) (pre-spec R10; Q8, Q24). This file says exactly what to build.
> Contract: the `check` pipeline in CI (§4), what each missing input does (§5), the exit codes and their precedence (§6), and the stage names and time budget (§7). Code: `CheckCommand` and `CheckPipeline` in `Xping.Cli`, `CheckBudget` in `Xping.Core/Results`, the CI benchmark (§12.3).
> One new diagnostic, XPD053 `CapabilityUnavailable` (info). No new exit code, option, config key or package in a shipped project. The JSON contract is Spec 007's; this spec adds the stage name `provider` (§7.1).

## 1. Summary

`xping check` is the PR command. Every part of it is specified elsewhere: the change set (011), the diff pipeline (027), results (020–023), history (025, 026), rules (018), policy (019), reporters (034–037). This spec wires them into one process and fixes what only the whole command can decide:

- the order of the stages and what each passes on (§4);
- what happens when an input is missing: almost always the check goes on with less, and says so (§5);
- which failures are exit 2, and which code wins when several apply (§6);
- the stage names, their time targets and the 30 s budget (§7);
- the end-to-end tests and the CI benchmark (§12).

Rules of thumb: **compose, don't rebuild**. `check` calls Spec 027's `DiffPipeline` and `CheckEvaluation`, so `check` and the study run the same code. **Only invalid input fails the check.** A missing token, history or result file is a note or a warning, never an exit code (Q8). **Time never changes the verdict** (Q24).

`check --local` is Spec 039. Until it ships, `--local` exits 69 as today.

## 2. Conventions

As Spec 007 §2 and Spec 027 §2. "The context" is Spec 008's `ProviderContext`; "B, M, H" are Spec 011 §2's base, merge base and head.

## 3. Command

```
xping check [--base <rev>] [--results <pattern>…] [--env <leg>] [--provider auto|github|gitlab|azure-devops|none]
            [--format text|json|sarif] [--output <file>] [--no-comment] [--verbose]
```

Every option is owned by another spec: `--base` (011 §4.1), `--results` (023 §4.2), `--env` (024 §7), `--provider` (008 §8), `--format` and `--output` (007 §11, 034 §3), `--no-comment` (035 §3). This spec adds none.

- **With a context** (`--provider auto` finds one, or a provider is named): CI mode as below.
- **Without a context** (no CI detected, or `--provider none`): the same pipeline, with no provider. It is for CI systems Xping has no adapter for (Jenkins, TeamCity). `--base` is required, since nothing else names a base: without it, XPD024 with the hint "pass `--base`, or `--local` on a developer machine". No fetch and no lazy blob fetch (`AllowFetch: false`, Spec 011 §9's `GIT_NO_LAZY_FETCH`), history from the local ref (Spec 026 §5.5), no comment and no summary. `mode` is still `ci`.

## 4. Pipeline

One `CheckPipeline.RunAsync` call, in this order. Each step names the stage its time goes to (§7.1).

### 4.1 Startup (`startup`)

From process start to the start of the command action: runtime start, parsing, host setup. `timing.startedAt` is the process start time (`Process.StartTime`, UTC), so the result covers the whole process (Q24).

The CI-mode `check` doesn't call `RepoConfig.TryLoad`. Its config comes from commits (§4.3), not the working tree.

### 4.2 Provider (`provider`)

1. `ProviderDetection.Detect` (Spec 008 §8). XPD019 → exit 2.
2. `ReadContext` and `ReadSecrets`. Every secret goes to `Redaction.AddSecret` before anything is logged (Spec 008 §7).
3. `ProviderContextLookups.CompleteAsync(context, needs, api)` (Spec 008 §6), with `needs` = `DefaultBranch`, plus `PullRequestText` only when `context.PullRequest` is set. A push or scheduled run has no PR text to look up. A failed lookup is XPD021 and the field stays `null`.
4. The capability notes (§5.2).

### 4.3 Git and diff analysis (`git`, `analysis`)

`DiffPipeline.Analyze` (Spec 027 §9) with:

```
ChangeRequest(RepoRoot, Mode: Commits, ExplicitBase: --base, DiffBaseSha: context.DiffBase?.Sha, DiffBaseRef: context.DiffBase?.Ref,
              Head: null, ProviderCommitSha: context.CommitSha, PullRequestHeadSha: context.PullRequest?.HeadSha,
              DiffExpected, ProviderMergeCommitPossible, AllowFetch: context != null)
```

`DiffExpected` and `ProviderMergeCommitPossible` as Spec 011 §10 says; without a context, `DiffExpected` is `true` (§3). `DiffRequest.Title` and `Description` are the context's PR text (after the lookup of §4.2), `null` without one.

The repo root is resolved as `git rev-parse --show-toplevel` from the current directory; failure is XPD017, exit 2.

The pipeline reads both config sides from commits: base at M, head at H (Spec 027 §5.3). `check` also runs Spec 005's `ConfigLocation.IgnoredFiles` over the head commit's tracked paths (`git ls-tree -r -z --name-only H`), so a nested `.xping.yml` still gets XPD011 now that `RepoConfig.TryLoad` isn't called (§4.1). A base commit missing after deepening is XPD024 from `GitChangeSource.ReadFile`, never "no file" (Spec 005 §10). An invalid head file is XPD009. Both are `DiffInputException`, exit 2.

**No diff.** On a run that isn't a PR or merge queue (push, schedule, manual) and has no `--base`, Spec 011's `Resolve` returns `null`. `DiffPipeline.Analyze` then returns `null` too (a change to Spec 027 §9, §13 below), and `check`:

- reads `.xping.yml` at HEAD with `GitChangeSource.ReadFile` and uses `ConfigSides.Single`. Invalid → XPD009, exit 2;
- passes `diff: null` to `CheckEvaluation`. Diff rules skip with XPD029; XP005 runs on the results;
- leaves `inputs.base` and `inputs.changes` out.

The time of the `Analyze` call goes to `git` in that case.

Then, still in `analysis`: Spec 033's `FingerprintSearches.Create` over the head commit, with its prefetch. Without a context its `git grep` and `git cat-file` run with `GIT_NO_LAZY_FETCH` too (§3): a blob missing from a partial clone fails only XP006 and XP007 (XPD030).

### 4.4 Results (`import`, `analysis`)

Results come from the head side's `results` and `--results` (`ConfigPrecedence.Results`, Spec 005 §9), through Spec 023's `ResultReader`, in two calls (a change to Spec 023 §3):

1. `ResultReader.ListAsync` expands the patterns, reads each file's head and picks its importer (Spec 023 §4.1–§4.3). Time to `import`.
2. **Identity scan**, only when the listing has a JUnit or TRX file (Spec 012 §9.1) and no error (an error already makes the exit 2, so the keys don't matter): `TestFiles.List` with the base side's `ClassificationOptions` (`DiffAnalysis.Classification`; the head config's on a run without a diff), the scanners, `FingerprintLookup.From`. Time to `analysis`. XPD027 when files were skipped.
3. `ResultReader.ImportAsync(listing, context)` imports with one `ImportContext`: `ProviderStamping.Run(context)`, `ProviderStamping.Environment(context, HostFacts.Current, null)` (Spec 008 §9) as the captured environment and `--env` as its `EnvOverride` (Spec 024 §7: stamping compares a file's leg with the leg as captured), the lookup of step 2, the repo root. Store selection runs in CI mode when there is a context, else in local mode (Spec 022 §7). Time to `import`.
4. `RunAssembler.Assemble` (Spec 023 §5) → `TestRun`. Time to `import`.

`check` tests `ResultRead.HasErrors` only after `ImportAsync`: an error from the listing (XPD001, XPD002 on a literal file) stops neither the scan nor the import, so every file is still read and every diagnostic reported. Then `HasErrors` → exit 2 with all of them (FU-001-0003). No result files at all is not an error: `Results` is `null`, rules that need results skip with XPD029, and the report says "Results: none." (Spec 034 §6.1).

### 4.5 History (`history`)

The `history` section comes from the base side (Spec 005 §10), or from the head config (`ConfigSides.Single`) on a run without a diff.

First, always: Spec 026's `HistoryRefGuard` over that `history.ref` (Spec 026 §3.2). XPD043 → exit 2. It runs before the skip below, so the same config gives the same exit code whatever the PR touches.

The read is skipped when there are no baselines to look up: no diff tests and no failing executions.

1. `GitHistoryStore.OpenForRead(context, secrets, config, repoRoot, local: false)` (Spec 026 §8) with that `history` section. No context → the local ref.
2. `HistoryView.LoadAsync` with `history.window` and `DeclarationKeys`: every key `DeclarationKeys.Of` gives for the `New` and `Old` side of each `TestChange`, plus `IdentityKeys.DeclarationKey` of every test with a failing attempt in the `TestRun` (Spec 006 §9.1).
3. `HistoryBaselines` with the branch `context.DefaultBranch`, else `PullRequest.BaseBranch`, else, without a context, the branch `refs/remotes/origin/HEAD` points to; else the words `default branch` (for messages only, Spec 006 §9.2). Never the history ref's name: that is a data branch, and "flaky on `xping-history`" would mislead.

The ref missing is "no history": `inputs.history.state: missing`, no diagnostic (Spec 026 §9). A read that fails is XPD042, `unreadable`, and the check goes on without baselines. `inputs.history.runs` is the count the view gives: `HistoryView.Runs`, the most runs of any loaded entry (0 when none loaded). A view the read marks unusable is `unreadable`. The `history` stage is listed whenever the ref guard runs, also when the read is skipped.

### 4.6 Rules and policy (`rules`, `policy`)

`CheckEvaluation.Evaluate` (Spec 027 §9): `(diff, null, run, baselines, fingerprints, authorship, time, ct)` with a diff, `(null, ConfigSides.Single(head), …)` without one. Passing both or neither throws. Authorship: Spec 050's detection over the change set's commits (only when `CommitsComplete`) and the context (Spec 050 §3.3); `AuthorshipVerdict.Unknown` until Spec 050 ships, on a run without a diff, on a run with a provider context but no `PullRequest` (pushes, schedules), and on a merge queue (a GitHub merge group or GitLab merge train, which may carry other PRs' commits). The verbose log gets one line per rule from `Evaluation.Runs` (Spec 018 §3.7; a field added to Spec 027 §9): `XP001 ran 14 ms, 2 findings`, and the stack trace of a rule that threw.

### 4.7 Result

`CheckResults.Build(CheckMode.Ci, inputs, policy, findings, diagnostics, timing, producer, scrubber)` (Spec 007 §12). Diagnostics: `check`'s own (provider, XPD011, the head config read on a run without a diff, scan, import, history), then the evaluation's, which already start with the diff's (Spec 027 §9), so none is added twice. When the pipeline stopped before `CheckEvaluation`, `DiffAnalysis.Diagnostics` (or `DiffInputException.Diagnostics`) take the evaluation's place. Stages: §7.1, with everything measured so far.

`inputs` from the context (Spec 008 §9), the change set and the reads:

| Field | From |
|---|---|
| `provider`, `repository`, `event`, `run { id, attempt }`, `pullRequest { number, baseBranch, headBranch }` | The context. Absent without one. |
| `base { sha, ref }` | `sha`: M. `ref`: `--base` as given, else `PullRequest.BaseBranch`, else `DiffBase.Ref`. |
| `head { sha, ref }` | `sha`: H. `ref`: `context.Branch`. |
| `changes` | The change set (Spec 027 §6.1). |
| `results[]` | `ResultRead.Files`. |
| `history { state, ref, runs }` | §4.5. Absent when history was skipped. |

### 4.8 Posting (`posting`)

Side reporters, in this order (Spec 007 §11):

1. `PrCommentReporter` (Spec 035) when `Capabilities.Comment` is available and `--no-comment` isn't set.
2. `JobSummaryReporter` (Spec 036) whenever there is a context.

Each gets the result as it stands, and the result is rebuilt after each with its diagnostics (`CheckResults.Build` again, so they are sorted and scrubbed). So the summary shows the comment's XPD050 (Spec 036 §3), and the final result holds both, plus the `posting` stage.

Posting runs for an error result too: the comment is updated to the error body and the summary shows it (Spec 035 §3, Spec 036 §3). It doesn't run when there is no context, or when the error came before the context was read.

### 4.9 Report

The `--format` reporter (Spec 034 `ReporterFactory`) gets the final result. Before it runs, the CLI prints every diagnostic of the result not yet printed (Spec 034 §3). Then, with `--output` and a context, Spec 036's log section. The result's timing ends when the final result is built, before the `--format` reporter; writing it takes milliseconds.

## 5. Missing inputs

### 5.1 What goes on without what

| Missing | The check | Shown as |
|---|---|---|
| Result files (no pattern, no store) | XP005 skips; the other rules run without results. | XPD029; "Results: none." |
| A glob that matched nothing | As above for that pattern. | XPD036 |
| History ref (before the first `record`) | Diff-only verdicts. | `history.state: missing` |
| History read failed, invalid or newer | Diff-only verdicts, or without the bad shard. | XPD042, XPD013, XPD014; `unreadable` |
| Diff base on a push or scheduled run | No diff rules. | XPD029 |
| Base `.xping.yml` invalid | Defaults on the base side. | XPD012 |
| A provider value | That field `null`. | XPD020 |
| An API lookup | That field `null`. | XPD021 |
| A token, or a fork PR | No comment; the summary has the report. | XPD053 (§5.2) |
| The comment or summary write | Nothing else changes. | XPD050, XPD051 |
| A rule, an analyzed file, the declared types | That rule's findings, that file's tests, that flag. | XPD030, XPD008, XPD031 |

### 5.2 Capability notes (XPD053)

Spec 008 §5 asks for one note per capability that isn't available. `check` uses two capabilities, so it notes at most two:

| Capability | Note when | Text |
|---|---|---|
| `Comment` | not available, `--no-comment` not set, reason `NoToken`, `ForkPullRequest`, `ForkUnknown` or `UnsupportedRepository` | ``No PR comment: GITHUB_TOKEN is not set; the CI summary has the report.`` / ``No PR comment from this job: it doesn't comment on pull requests from forks; the CI summary has the report.`` / ``No PR comment: Xping can't tell whether this pull request is from a fork, so it gets the CI summary only.`` / ``No PR comment: comments aren't supported for this repository host.`` |
| `ApiLookups` | a field `check` needs is still `null` after §4.2 and the reason is `NoToken` or `UnsupportedRepository` | ``PR title and description not read: SYSTEM_ACCESSTOKEN is not set.`` / ``Default branch not read: SYSTEM_ACCESSTOKEN is not set.`` For `UnsupportedRepository`: ``…: the provider API isn't supported for this repository host.`` |

- The token's name is the provider's `Tokens.Api` variable (Spec 008 §4): `GITHUB_TOKEN`, `XPING_GITLAB_TOKEN`, `SYSTEM_ACCESSTOKEN`; the table shows one of each.
- One note per capability. When both PR text and default branch are missing, the `ApiLookups` note names both: ``PR title, description and default branch not read: SYSTEM_ACCESSTOKEN is not set.``
- No note for `NotAPullRequest` (a push or merge-queue run has nothing to comment on), `NotNeeded` or `NotSupported` (Spec 008 §5), or `HistoryWrite` (that is `record`'s).
- Info, not warning: a missing token is the normal state of fork PRs and of teams that don't want comments (Q8). The comment's check notes leave `info` out (Spec 035 §5.2).

## 6. Exit codes

### 6.1 What is exit 2

Only these. Everything in §5 is not.

| Code | Cause | Owner |
|---|---|---|
| XPD009, XPD003 | Head `.xping.yml` invalid, or of another major `schemaVersion` (or the only one, without a diff) | 005 |
| XPD017 | Not a git repository | 007 |
| XPD019 | Several CI providers with `auto` | 008 |
| XPD024 | No diff base on a PR or merge queue, or without a context; base or head not a commit; no merge base after deepening; base commit missing for the config read | 011 |
| XPD043 | `history.ref` is the default or current branch | 026 |
| An `error` from `ResultReader` | A literal file that can't be read or imported (XPD001, XPD002, XPD003), a glob match that fails to import (Spec 023 §4.3) | 023, FU-001-0003 |
| An `error` from `StrykerReportReader` | A `--mutation` or `--mutation-base` file that matched but can't be read (XPD002, XPD003); only once Spec 068 is built | 068 |
| XPD046 | The `--format` output can't be written | 034 |

Parse errors are 64, before anything runs: an unknown option, a bad `--format`, a bad `--results` pattern (Spec 023 §4.2), a bad `--env` (Spec 024 §7).

### 6.2 Stopping

The first stage that ends with an exit-2 error stops the pipeline. That stage's diagnostics are all kept (every result file is still read, Spec 023 §4.4). The error result (Spec 007 §7) holds every diagnostic so far, `inputs` as far as known, no policy and no findings. Posting and the `--format` reporter still run (§4.8).

An exception is contained by the stage that threw:

| Stage | An unexpected exception becomes |
|---|---|
| `provider` detection, `ReadContext`, `ReadSecrets` | XPD018, exit 70, an error result without posting (there is no context). |
| `provider` lookups | XPD021 naming the exception type; the field stays `null`. |
| `history` | XPD042 naming the exception type; no history. |
| `posting` | XPD050 (comment) or XPD051 (summary) naming the exception type. |
| any other (`git`, `analysis` including the identity scan, `import`, `policy`, building the result) | XPD018, exit 70, an error result (Spec 007 §7). Rules are already contained per rule (XPD030). The scan's expected problems are XPD027; a throw is a bug. |
| the `--format` reporter | XPD018 to stderr, exit 70, no result written. |

The type only, not the message, as XPD030 does (Spec 018 §3.4): these warnings reach the PR comment. Message and stack trace go to the verbose log.

### 6.3 Precedence

1. **130** (cancelled) wins over everything. No result is written (Spec 007 §7).
2. **64** happens before the pipeline starts.
3. **XPD046** makes the exit `2`, whatever the result's code: the report the job relies on wasn't written. That holds after a `70` result too, as Spec 007 §11, Spec 034 §3 and Spec 027 §8 already say; stderr still has the XPD018. The result's `exitCode` can't record it, since the file is what failed.
4. **70** over **2**: the pipeline stops at the first stage that ends with an exit-2 error (§6.2), but `ImportAsync` still runs after a listing error (§4.4). An exception there is exit 70, and the listing's diagnostics are kept beside XPD018: a bug is reported as a bug.
5. Otherwise the result's `exitCode` (Spec 007 §6): `1` for any `block` finding, else `0`.

Side reporters, notes and time never change the code.

## 7. Time budget

### 7.1 Stages

`timing.stages[]` lists each stage once, in this fixed order, with its total time. Work that runs between two stages (the identity scan between the result listing and the import, §4.4) is added to its own stage's entry.

| Stage | Covers | Target |
|---|---|---|
| `startup` | §4.1 | 1 s |
| `provider` | §4.2: detection, env reads, API lookups | — |
| `git` | Range, deepening, config sides, change set (§4.3) | 3 s |
| `analysis` | Analyzers, matcher, declared types, fingerprint prefetch, identity scan | 10 s |
| `import` | Listing, import, assembly (§4.4) | 3 s |
| `history` | §4.5 | 7 s |
| `rules` | The engine (Spec 018) | 2 s |
| `policy` | Spec 019's resolve | — |
| `posting` | Comment and summary (§4.8) | 3 s |

The targets sum to 29 s (Q24). `history` is 5 s for the fetch (Spec 010 S1) and 2 s for loading (Spec 006 §12); it was 5 s in all until FU-006-0001 measured the fetch on real providers. `provider` and `policy` have no target: `policy` is in-memory and tiny, and `provider` calls the API only for a value the environment and event file lack (Azure DevOps PR text and default branch; on GitHub, the default branch on events whose payload has none, Spec 047). Both live in the 1 s left over, and each call has Spec 008 §6's 10 s timeout. Spec 047's real runs made none in `check` (§15 there); Spec 048's made 2 in `check` and 2 or 3 in `record`, with the stage at 0.34–0.75 s (§16 there, check 4). Spec 049's made none in `check` or `record`, with the stage at 0.10–0.12 s; the MR note's calls are `posting`'s (§16 there, check 11). So `provider` keeps no target.

- **Deepening** (Spec 011 §4.3) counts in `git`. Spec 011 §12's 3 s target assumes a checkout deep enough to need none; the benchmark uses one (§12.3). A run that deepens shows it in `git`.
- A stage that didn't run is left out. An error result lists the stages that ran.
- `batch` (Spec 027) uses the same names, minus `provider`, `import`, `history` and `posting`.
- `change` (after `history`, no target) is `record`'s alone: Spec 083 §5.2's change stage, logged in `record`'s verbose stage lines. A check result never lists it.

### 7.2 Budget

`CheckBudget` in `Xping.Core/Results` holds the 30 s total and the targets above. Spec 034's text reporter reads `CheckBudget.Total` instead of its own constant (Spec 034 §6.4): ``Took 48.0 s, over the 30 s budget (history 31.0 s).``

Going over never fails the check, adds no diagnostic and changes no byte of the result outside `timing`. A diagnostic would make the result depend on machine speed, and `CheckResultJson.ForComparison` only drops `timing`.

The verbose log gets one line per stage with its total (`stage history 1 214 ms`), in §7.1's order, when the final result is built, then the rule lines (§4.6). A stage can run in pieces (§4.4), so totals are printed once, at the end.

## 8. One check per pull request

The PR comment has one marker per PR (Spec 035 §9). Two `check` jobs on one PR overwrite each other's comment. So the supported layouts are:

- **One job** runs the tests and `check`.
- **A fan-in job** runs one `check` over the results of several test jobs (matrix legs, shards), uploaded as artifacts. Session files (SDK, `capture`) carry their own job and environment, so the legs stay apart (Spec 008 §9). JUnit and TRX files carry none and get the fan-in job's key: same-slot results become indistinct (XPD038) and keep no history for this run. So matrix legs with JUnit or TRX should write sessions in the leg with `xping capture` (Spec 080), or run `check` per leg with `--no-comment` on all legs but one.

Spec 043's `init` templates and `docs/reference/ci.md` (written in phase 3) follow this. A per-job comment marker is added only if users need several commenting checks (Spec 035 §17).

## 9. C# API (`Xping.Cli/Check`)

```csharp
internal sealed record CheckOptions(
    string? Base, IReadOnlyList<string> Results, string? Env, ProviderChoice Provider,
    ReportFormat Format, string? Output, bool NoComment);

internal sealed class CheckPipeline
{
    public CheckPipeline(CliContext cli, IReadOnlyList<ICiProviderAdapter> adapters, GitRunner gitRunner,
        GitChangeSource git, DiffPipeline diff, ResultReader results, IReadOnlyList<IIdentityScanner> scanners,
        IReadOnlyList<IDeclaredTypeReader> readers, IHistoryStoreFactory history,
        Func<ReportFormat, ReportDestination, IReporter> formatReporter, TimeProvider time, DateTimeOffset processStart);

    // §4–§6. Returns the exit code. Never throws except OperationCanceledException, and the
    // internal error of §6.2, rethrown after its error result so XpingApp exits 70 as for any command.
    // When that error result's --format output can't be written, it prints XPD018 and XPD046 to
    // stderr itself and returns 2 instead (§6.3 rule 3).
    public Task<int> RunAsync(CheckOptions options, CancellationToken cancellationToken);
}

internal sealed class StageClock
{
    public StageClock(TimeProvider time, DateTimeOffset processStart);  // records startup: processStart to now
    public T Run<T>(string stage, Func<T> work);                    // adds to the stage's entry, also when work throws
    public void Add(StageTiming timing);                            // DiffAnalysis.Stages, Evaluation's rules and policy
    public Task<T> RunAsync<T>(string stage, Func<Task<T>> work);
    public long Start(string stage);                                // for work whose stage is known only when it ends:
    public void AddSince(string stage, long started);                //   Analyze is git or (git, analysis)
    public IReadOnlyList<StageTiming> Stages { get; }                // §7.1's order
    public CheckTiming Timing();                                    // startedAt = processStart
}
```

```csharp
// Xping.Core/Results
public static class CheckBudget
{
    public static TimeSpan Total { get; }                           // 30 s
    public static IReadOnlyDictionary<string, TimeSpan> Targets { get; }  // §7.1; stages without a target absent
}

public static class CheckStages                                     // the names of §7.1, and their order
{
    public const string Startup = "startup", Provider = "provider", Git = "git", Analysis = "analysis",
        Import = "import", History = "history", Change = "change" /* record only */, Rules = "rules", Policy = "policy",
        Posting = "posting";
    public static IReadOnlyList<string> Order { get; }
}
```

- The constructor stays `(cli, gitRunner, processStart)`: every seam is on `CliContext`, as the other commands have them. Phase 1 builds `GitChangeSource` and `DiffPipeline` itself; phase 2 takes the importers and scanners from `CliContext.Results` (`ResultServices`: session, TRX and JUnit importers, the C# scanner), a DI seam like `AnalyzerSet`, and builds the `ResultReader` from them; phase 3 takes the history factory from `CliContext.History` (`IHistoryStoreFactory`, `HistoryStores` in production), the adapters and reporters from the existing `CliContext` seams, and the output glyphs from `CliContext.OutputGlyphs`.
- Phase 3 helpers: `CheckInputFields` (§4.7's `inputs` from the context and the change set), `CapabilityNotes` (§5.2) and `HistoryRefs` (the ref guard's default and current branches, shared with `HistoryStores`).
- `inputs.results[]` is `ResultRead.Files` ordered by path; a file outside the repository is named by its file name (Spec 007 §3.2).
- A bad `--results` pattern is checked by the option's validator (`ResultPatternSyntax.Validate`), so it is exit 64 before anything runs (§6.1). `CheckCommand` reads `processStart` (`Process.StartTime`, UTC) as its action starts; a test passes its own. A stage name not in `CheckStages.Order` is an `ArgumentException`, so a typo can't add a stage the schema doesn't list.
- An `Evaluate` that throws is timed as `rules`.

- `CheckCommand` builds `CheckOptions` and calls `CheckPipeline`; `--local` still goes to `NotImplemented` until Spec 039, which adds `CheckOptions.Local` and `Agent` and a local path through the same pipeline (Spec 039 §10).
- `IHistoryStoreFactory` wraps Spec 026's `OpenForRead` (and `OpenForWrite` for `record` and `compact`, Specs 040 §8 and 041 §8), so tests pass a store over a temp bare repo.
- Spec 040 phase 1 moves the provider stage (§4.2) and the result stage (§4.4) to `Xping.Cli/Pipeline` as `ProviderStage` and `ResultStage`, shared with `record` (Spec 040 §8). `CheckPipeline` calls them, with `PullRequestText` only on a PR; the capability notes (§5.2) stay in `CheckPipeline`.
- `StageClock` adds `DiffAnalysis.Stages` (`git`, `analysis`) as soon as `Analyze` returns, so an error result that stops later still lists them and the verbose log prints them when they end. From `Evaluation.Stages` (Spec 027 §9: the diff's stages, then `rules`, `policy`) it adds only `rules` and `policy`, so nothing counts twice. An `Analyze` that throws or returns `null` is timed as `git`.
- `gitRunner` serves `TestFiles.List` and the XPD011 listing; `git` the head config read and `FingerprintSearches.Create`; `readers` the fingerprint search (Spec 033). `formatReporter` is `ReporterFactory.Create` in production (Spec 034 §3).
- Tests drive `CheckPipeline` through `XpingApp.Run` with Spec 008's `FakeProviderAdapter` and Spec 007's `FakeReporter` as `formatReporter`.

## 10. Decisions

| Question | Decision |
|---|---|
| Rebuild or compose | Compose: `DiffPipeline` and `CheckEvaluation` (Spec 027), unchanged except for the `null` diff (§4.3). |
| `check` without a context | Runs with `--base` for unsupported CI systems; no fetch, local history, no posting (§3). Without `--base`, exit 2 with a hint, rather than a diff-less check that looks clean. |
| Config source in CI | Both sides from commits, never the working tree (Spec 027 §5.3); the same on a run without a diff (HEAD). |
| When the identity scan runs | After the listing, only with JUnit or TRX files (§4.4). Spec 023's reader is split so the scan needn't run for SDK-only repos. |
| Shards read from history | Keys of the diff's tests (both sides) and of failing tests (§4.5), so a check reads a few shards. |
| Stage for API lookups | Its own, `provider`, untargeted (§7.1). Most runs need no call. |
| Stage for deepening | `git`. The target assumes no deepening (§7.1). |
| Error results and posting | Posted, so an old comment isn't read as current (§4.8). |
| Exceptions | Contained per stage: optional inputs and side outputs degrade, the core is exit 70 (§6.2). |
| Precedence | Stop at the first failure; 130 > 64 > XPD046 (2) > 70 > 2 > the outcome (§6.3). XPD046 wins over 70, as in Specs 007, 027 and 034. |
| Over budget | Timings only, never a diagnostic (§7.2). |
| Which capabilities give notes | `Comment` and `ApiLookups`, for reasons a user can act on or should know (§5.2). |
| Parallel stages | No. Sequential keeps diagnostics and timings simple; history needs the diff's keys. If the benchmark misses the total, the history tip fetch can start beside the analysis (§14). |
| Several jobs on one PR | One `check` per PR (§8). |

## 11. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD053 | `CapabilityUnavailable` | info | A capability `check` uses isn't available for a reason the user should know (§5.2). One per capability. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the existing sync test covers it. XPD052 is Spec 037's; this is the next free code.

## 12. Tests

### 12.1 Unit (`Xping.Cli.Tests/Check`)

- `StagesAreListedOnceInTheFixedOrder` / `TimeBetweenStagesIsAddedToItsOwnStage` / `StartedAtIsTheProcessStart` / `AnErrorAfterAnalysisStillListsGitAndAnalysis`
- In `Xping.Core.Tests/Results`: `TheBudgetTargetsSumTo29Seconds`. In `Xping.Reporters.Tests/Text`: `TheOverBudgetLineUsesTheBudgetConstant`.
- `CapabilityNotesFollowTheReason` (each row of §5.2; `NotAPullRequest`, `NotSupported` and `--no-comment` give none)
- `InputsComeFromTheContextAndTheChangeSet` (each row of §4.7)

### 12.2 End to end (`Xping.Cli.IntegrationTests/Check`)

`TempGitRepo` (Spec 011), results from `samples/`, `FakeProviderAdapter` (Spec 008), and a history branch built with Spec 006's writer in a local bare repo, opened through a test `IHistoryStoreFactory` (§9). The adapter can't name a `file://` remote (Spec 026 §3.1 builds https URLs), so the factory is the seam. No network.

**Worked examples** (`samples/check/<case>/`: `base/` and `head/` trees, `results/*.session.json` written into the checkout's `out/`, `history.json` (`environment`, `runs`, and per test `outcomes` and `durationsMs` cycled over the runs), `event.json` (the pull request the fake adapter reports), `expected.json` through `CheckResultJson.ForComparison`, with the commits as `<merge-base>` and `<head>`). The sample sessions name a job, so in CI their environment is kept rather than replaced by the host's (Spec 024 §7.1):

| Case | Pre-spec | Expected |
|---|---|---|
| `problem1-timeout` | Problem 1 | XP002 `warn` with the duration baseline; outcome `warn`, exit 0. |
| `problem2-hollowed` | Problem 2 | XP001 and XP004 `block`, XP003 `warn`; exit 1. The fixture's base policy blocks XP001 and XP004, so the case doesn't wait for Spec 050; Spec 050 adds the agent overlay variant. |
| `problem3-triage` | Problem 3, in CI | Two XP005 `info` (`rerun`, `investigate`); outcome `pass`, exit 0. |

Then:

- `ThePipelineIsCheckOwn` (Spec 027 §12): `CheckPipeline` and `AnalyzeCommand` both call `DiffPipeline` and `CheckEvaluation`, and nothing else in `Xping.Cli` references `CheckRules.All`.
- `EveryCatalogRuleIsListed` (Spec 018 §4): every `RuleCatalog` entry is in `CheckRules.All`. Rules not built yet are in an explicit list with `TODO(spec)`; the list is empty once Specs 085 and 086 ship.
- Missing inputs, one test per row of §5.1: `NoResultsIsAPassWithXPD029` / `NoHistoryRefGivesDiffOnlyVerdicts` / `AFailedHistoryFetchIsAWarning` / `AForkPullRequestGetsASummaryAndANote` / `AMissingTokenIsANoteNeverAnError` / `NoCommentSkipsTheCommentAndItsNote` / `APushRunHasNoDiff` / `AnInvalidBaseConfigUsesTheDefaults`.
- Exit 2, one per row of §6.1: `MalformedJUnitExits2WithFileLineAndColumn` (FU-001-0003) / `AnInvalidHeadConfigExits2` / `AShallowCloneWithoutTheBaseExits2` / `TwoProvidersExit2` / `AHistoryRefOnTheDefaultBranchExits2` / `NoContextAndNoBaseExits2WithAHint` / `AnUnwritableOutputAfterABlockExits2`.
- `AnErrorResultIsStillPosted` (the fake comment client sees the error body) / `AnExceptionInHistoryIsAWarning` / `AnExceptionInImportExits70` / `ACommentClientThatThrowsIsXPD050`.
- `ConfigComesFromTheCommitsNotTheWorkingTree` (an uncommitted `.xping.yml` that turns everything off is ignored).
- `TheIdentityScanRunsOnlyForJUnitOrTrx` (an SDK-only run has no XPD027 and no scan time).
- `OnlyTheNeededShardsAreRead` (a store that records which shard paths were read).
- `NoContextReadsTheLocalHistoryRef` / `NoContextNeverFetches` (a shallow clone without the base: XPD024, and the remote saw no request).
- `StageTimingsAreInTheVerboseLog` (each stage once, with the total the JSON has, and each rule line).
- `TheSameInputsGiveTheSameBytes` (two runs, through `ForComparison`).

### 12.3 CI benchmark

`benchmarks/check/`: a console app outside `Xping.slnx` (as Spec 009's harness), and `.github/workflows/benchmark.yml`.

- **Fixture**, generated under `$RUNNER_TEMP`: a C# repo with 5 000 xUnit tests, a PR of 40 changed files of which 15 are tests, JUnit results for the head (so the identity scan runs), and a history whose tip is a year's steady state, built with Spec 006's size-estimate generator, kept at `refs/remotes/origin/xping-history` (Q24's typical PR).
  - The tests are the generator's own population (`TestPopulation(5000, seed 6)`, one file per class under `tests/Acme.Shop.<Area>.Tests/`, a production class beside each under `src/`), so the history has entries for the PR's tests. Each changed test file has one change (an assertion dropped, a skip, a changed expectation, a rename, a loosened timeout, an added test); three tests fail in the JUnit file, two of them in changed files.
  - The history is the generator's `Steady` scale: Spec 006 §12's full scenario (5 000 tests × 3 environments, 10 runs per weekday, window 100, 90-day retention) cut from 365 days to 99. `check` reads only the tip of a depth-1 fetch, and past the retention and the settle time that tip (shards with full windows, the retained run files, the last day's pending runs) is the same as a year's. The full year overran GitHub's 300-minute job limit on a hosted runner (2026-12-08). Even so, generation is slow, so the workflow caches its depth-1 clone, keyed on `schema/history.schema.json`, `src/Xping.History` outside `Git/`, and the generator's files. The fixture adds the tip's tree to its own pack as a parentless commit, so the checkout isn't shallow; the local reader (Spec 026 §5.5) reads only the tip's tree.
  - The results are `TestResults/junit.xml` in the checkout (git-ignored), as a test job leaves them.
- **Run**: the published single-file binary, as `release.yml` builds it, as a cold process: `xping check --provider none --base <M> --results <junit> --format json`, pinned to 2 CPUs (`taskset -c 0,1`, `DOTNET_PROCESSOR_COUNT=2`), five runs, the median per stage.
- **Bar**: total under 30 s, and every targeted stage under 1.5× its target (§7.1), both read from `CheckBudget`. Otherwise the job fails and prints the stage table (also to the job summary). A run that exits other than 0 or 1, has history other than `available`, or lacks a stage other than `provider` and `posting` fails the job too: it measured less than the PR.
- Not covered: `provider` and `posting` (no provider without network) and the history fetch, which Spec 010 S1 measures on real providers.
- Triggers: `workflow_dispatch` and a weekly schedule on the default branch (Mondays 03:00 UTC); never pull requests or pushes. A cache miss regenerates the history, which takes hours, so the benchmark is run by hand before a release or after a change to `check`'s speed, and the weekly run keeps the cache that manual runs on `main` restore. A run on another branch restores `main`'s cache when the key matches.

Spec 009's harness is deleted in the same phase (Spec 009 §10).

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Cli/Commands/CheckCommand.cs` | Calls `CheckPipeline`; no `RepoConfig.TryLoad`. `--local` stays `NotImplemented`. |
| `Xping.Cli/Check` | New: `CheckOptions`, `CheckPipeline`, `StageClock`, `IHistoryStoreFactory`, the capability notes. |
| `Xping.Cli/Analysis` | `DiffPipeline.Analyze` returns `null` when Spec 011's `Resolve` does (§4.3); `Evaluation.Runs` (§4.6). |
| `Xping.Evidence/Results/ResultReader.cs` | `ReadAsync` split into `ListAsync` and `ImportAsync` (§4.4); `ResultListing.HasJUnitOrTrx`. |
| `Xping.Core/Results/CheckBudget.cs` | New (§7.2), with `CheckStages` (§9). |
| `Xping.Reporters/Text` | The over-budget line reads `CheckBudget.Total`. |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD053. |
| `docs/reference/exit-codes.md` | A short section on `check`: what is exit 2 (§6.1) and which code wins (§6.3). |
| `samples/check/`, `samples/README.md` | §12.2's cases. |
| `benchmarks/check/`, `.github/workflows/benchmark.yml` | §12.3. |
| `spikes/009-roslyn-perf/`, its workflow | Deleted (§12.3). |
| `docs/specs/followups/backlog.yml` | FU-001-0003 `done` when phase 2 merges. |

No new exit code, option or package in a shipped project.

### Out of scope

- `check --local` (Spec 039), `--agent` (Spec 039).
- Authorship detection (Spec 050). `check` passes `Unknown` until then.
- Reading `.xping/capture/` groups: Spec 080 §6 adds them to `ResultReader`; with no `--results`, this run's groups replace config `results`.
- The comment relay for fork PRs (Spec 051).
- Real provider API calls (Specs 047–049).

## 14. Risks

- **The budget on real runners.** The benchmark has no network. If real runs miss 30 s, the history stage is the likely cause (Spec 010 S1: p95 ≤ 5 s for the fetch, measured at up to 4.6 s on GitHub; the targets leave 1 s of the 30). Fallbacks, in order: start the history tip fetch beside the analysis stage (it doesn't need the keys; only the blob fetch does), then a shorter `history.retainDays` (Spec 026 XPD044's hint).
- **A noisy benchmark.** Shared runners vary. Five runs and the median, with 1.5× per stage, should absorb it; if the job flakes, it moves to `push` on `main` only.
- **Matrix legs with JUnit in a fan-in job** read as one environment (§8). Visible (XPD038) and only loses history for that run; `capture` is the fix.
- **Integration drift.** Fakes (`FakeProviderAdapter`, the fake comment client, the history store over a bare repo) must match the real modules. The worked examples run the real `DiffPipeline`, importers, history reader, rules and reporters; only the provider is fake.

## 15. Conflicts found while writing this spec

- **Spec 027's `DiffPipeline` always returned an analysis**, but Spec 011 gives no range on a push run without `--base`. `Analyze` now returns `null` then, and `check` reads the head config itself (§4.3). Spec 027 §9 updated.
- **Spec 018 §3.7 has the CLI log each rule's time, but Spec 027's `Evaluation` dropped `RuleEngineResult.Runs`.** `Evaluation` gains `Runs` (§4.6). Spec 027 §9 updated.
- **Spec 012 runs the scan only with JUnit or TRX inputs, but Spec 023's `ReadAsync` needs the lookup before it knows the formats.** The reader is split into `ListAsync` and `ImportAsync` (§4.4). Spec 023 §3 and Spec 012 §9.1 updated.
- **Spec 007 §3.4 said stages are listed in the order they ran**, but the scan runs between the result listing and the import. Each stage is listed once, in §7.1's order. Spec 007 §3.4 updated, with the new `provider` name.
- **Spec 034 §6.4 kept the budget as its own constant.** It reads `CheckBudget.Total` now. Spec 034 updated.
- **The breakdown counted deepening in the 30 s; Spec 011 §12's git target excluded it.** It counts in `git`, whose target assumes no deepening (§7.1). Spec 011 §12 updated.
- **Spec 008 §5 asked for a note per unavailable capability**, which would put "not a pull request" on every push run and "no history write" on every PR. Only `Comment` and `ApiLookups`, for the reasons in §5.2. Spec 008 §5 updated.
- **Spec 007 §11 said Spec 038 catches a reporter's exception and adds "a warning"**, with no code. XPD050 and XPD051 cover the two side reporters (§6.2). Spec 007 §11 updated.
- **Spec 035 §17 said Spec 038 merges results from parallel jobs.** It reads results of several jobs in one fan-in `check` (§8); JUnit and TRX legs lose their keys there. Spec 035 §17 updated.
- **Spec 026's `HistoryBaselines` needs a branch name**, and the default branch can be unknown. §4.5 gives the fallback.
- **Spec 026 runs the ref check inside `OpenForRead`**, which `check` skips when there is nothing to look up. `check` calls `HistoryRefGuard` itself first, so XPD043 doesn't depend on the PR (§4.5).
- **`RepoConfig.TryLoad` was where `check` got XPD011** (Spec 005 §15). Config now comes from commits, so `check` runs `ConfigLocation.IgnoredFiles` over the head commit's paths (§4.3).
- **Breakdown dependencies** missed 005, 007, 022, 024, 025, 027, 033 and 035–037. Updated. Spec 050 is optional: `check` runs with `Unknown` until it ships.

## 16. Implementation phases

Built on `feat/spec-038-check-ci-mode` off `main`, one branch per phase (`phase/spec-038-check-ci-mode/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Diff | `1-diff` | §3 without a context, §4.1, §4.3, §4.6, §4.7, §4.9, §6, §7, `CheckBudget`, `StageClock`, `DiffPipeline`'s `null`. | §12.1 timing and budget tests; exit tests that need no provider or results. | — (Spec 027 phase 1, Spec 034) |
| 2. Results | `2-results` | §4.4: the reader split, the identity scan, `--env`, FU-001-0003. | Results and import exit tests; `TheIdentityScanRunsOnlyForJUnitOrTrx`. | 1 (Spec 012 phase 1, Spec 023, Spec 024 phase 1) |
| 3. Provider, history, posting | `3-ci` | §4.2, §4.5, §4.8, §5.2, §8, XPD053. | The rest of §12.1 and §12.2, the worked examples. | 2 (Spec 008, Spec 026, Spec 035 phase 2, Spec 036 phase 2, rule Specs 028–032) |
| 4. Benchmark | `4-benchmark` | §12.3, Spec 009's harness removed. | The benchmark job. | 3 |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, and the benchmark job passes.
