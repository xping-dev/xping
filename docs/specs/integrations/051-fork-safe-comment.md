---
spec: "051"
status: on-hold
depends_on: ["007", "008", "035", "036", "038", "043", "047", "056"]
---

# Spec 051: Fork-Safe Commenting on GitHub (`xping comment`)

> **On hold (2026-12-03): needs work outside spec-runner.** Phase 3 needs a real run in Spec 047's test repository with a fork pull request. spec-runner's agents only edit files and run the `dotnet` gates, so an unattended run would stall there or write up results it never got. Build it in an interactive session, not with spec-runner. Set `status: ready` only if that changes.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-051-fork-safe-commenting-on-github-xping-comment) (pre-spec §11.6, Q8). This file says exactly what to build.
> Contract: the command `xping comment --from <file>` (§4), its trust rules (§3, §5), and the two GitHub workflow pieces `init` writes (§7). Code: `CommentRelayPipeline` in `Xping.Cli/Comments`; `CommentReport.Render` gains a relay notice (§6); `CommentPlan` is split out of `PrCommentReporter` (§4.3).
> Four new diagnostics: XPD075 `CommentRelayUnavailable` (error); XPD076 `RelayedResultMismatch`, XPD077 `RelayedResultUnreadable` and XPD078 `NothingToRelay` (warnings). No new exit code, config key or package. No public schema change. Xping makes no artifact download: GitHub's own `actions/download-artifact` does (§7.3, open point O1).

## 1. Summary

A PR from a fork runs its workflow with a read-only token, so `check` can't comment there (Q8); it writes the CI summary (Spec 036). This spec gets the comment onto fork PRs on GitHub without `pull_request_target`, which runs with a write token and invites checking out PR code into it ("pwn requests").

Two stages, GitHub's documented pattern:

1. **Untrusted**, the existing `xping.yml` run on `pull_request` (Spec 043): tests, `check`, and for a fork PR the `CheckResult` JSON uploaded as an artifact.
2. **Trusted**, a new `xping-comment.yml` on `workflow_run`, which GitHub always runs from the default branch with the base repository's token: download that artifact with GitHub's action, then `xping comment --from <file>`.

Rules of thumb: **stage 2 runs no PR code and reads no PR file but the result**: no checkout, no config, no git, no cache. **Where to post comes from GitHub, never from the file**: the event payload, or Spec 047's lookup by the payload's head SHA and head repository. **The file is a claim by the PR's author**: read as hostile (Spec 007 §9), rendered inert (Spec 035 §7), and labelled as a claim in the comment (§6).

## 2. Conventions

As Spec 035 §2 and Spec 047 §2. "Trusted" means set by GitHub for the base repository: the `workflow_run` event payload and the API's answers. "Untrusted" means anything stage 1 produced: the artifact, its file names and its bytes. A fork's author can change stage 1 freely (it runs the PR's copy of `xping.yml`), add a workflow with the same `name:`, and upload any artifact.

## 3. Threat model

| Threat | Defence |
|---|---|
| Fork code runs with the write token | Stage 2 has no `actions/checkout`, no cache restore, no `setup-*` step that reads the workspace; `workflow_run` workflows run from the default branch only, so the fork can't edit stage 2. Xping is installed by `xping-dev/action` (install only) at a pinned SHA (Spec 056). |
| The artifact names another PR (comment spam on someone else's PR) | The PR is the payload's, or the one open PR whose head SHA and head repository match the payload's (Spec 047 §6). The file's `inputs.pullRequest.number` must equal it, else XPD076 and nothing is posted (§5.2). |
| The artifact holds live Markdown, mentions, links, huge text | Spec 007 §9's reader (8 MiB, depth 32, strings cut at 1 000), Spec 035's 200-unit cut, escaping and 60 000-unit budget. Done for every comment already. |
| The artifact claims `pass` next to `block` findings | The reader recomputes the outcome (Spec 007 §9). A file with no findings at all can't be told from a clean run: that is what the relay notice says (§6). |
| A path trick in the artifact (symlink, zip slip) | `download-artifact` at a pinned version with the zip-slip fix (≥ 4.1.7, CVE-2024-42471) into a fresh folder under `RUNNER_TEMP`; Xping opens only the one fixed path, refuses anything but a regular file (§5.1). |
| Fork text reaching a shell or an expression | Stage 2 puts no payload string into `run:`, `env:` or `with:` except `workflow_run.id` (a number). Conditions compare `event`, `conclusion` and repository names, never execute them. |
| Fork text printed as a workflow command (`::add-mask::`, `::stop-commands::`) | Xping prints no value from the file to stdout; diagnostics go through Spec 036's one stderr printer, which breaks `::` and `##[` (Spec 036 §8). `comment` writes no step summary, `GITHUB_ENV` or `GITHUB_OUTPUT`. |
| Stale artifact overwrites a newer report | Spec 047 §6 matches the PR's **current** head only: a run for an older push finds no PR and posts nothing. |
| Writing into someone else's comment | Spec 035 §9.2: marker at the start and Xping's own (bot) author. |
| A forged report reads as a verified one | The relay notice (§6). Re-running the diff rules in stage 2 would remove the forgery for weakening findings; deferred (§10, open point O2). |
| Disk filled by a huge artifact | Only the relay job's own runner. The file is size-checked before it is read (§5.1). |

## 4. `xping comment`

### 4.1 Synopsis

```text
xping comment --from <file> [--provider auto|github|gitlab|azure-devops|none]
```

- `--from` (required): the `CheckResult` JSON to relay. Missing → exit 64.
- `--provider`: Spec 008 §8's shared option (it already names `comment`). Anything but a GitHub context is XPD075 (§4.2).
- No `--format`: the command posts; its stdout is one line (§4.4). No `--no-comment`, `--base`, `--results`: they mean nothing here.

### 4.2 Steps

`CommentRelayPipeline.RunAsync`:

1. **Context.** Detect the provider (Spec 008 §8), read context and secrets, register the secrets for redaction. XPD075 (error, exit 2) when there is no context, the provider isn't GitHub, the event isn't `WorkflowRun`, `GITHUB_TOKEN` isn't set, or `ServerUrl` or `ApiUrl` is unknown (GitHub always sets them; Spec 008 §5's `UnsupportedRepository`). These are wiring mistakes, the same on every run, so they are red. Message names which: ``xping comment runs only in a GitHub `workflow_run` job; this is a `pull_request` run.`` / ``… GITHUB_TOKEN is not set.``
2. **File.** Read `--from` (§5.1). Unreadable → XPD077 (warning), exit 0 (§4.4).
3. **Pull request, always looked up.** The relay clears `PullRequest` from the context, so the payload's `workflow_run.pull_requests[]` is never used on its own: GitHub fills that array by branch name, and it can list a base-repository PR whose branch shares the fork's name, or an older head. Then:
   - not PR-triggered (`TriggeringRun.IsPullRequest` false), or `TriggeringRun.HeadSha` or `.HeadRepository` unknown (a deleted fork has `head_repository: null`, and Spec 008 §6 skips the lookup): XPD078 (warning) naming which, exit 0;
   - else `ProviderContextLookups.CompleteAsync(context, ContextNeeds.PullRequestOfRun, api)` (Spec 008 §6, Spec 047 §6): the one open PR whose head SHA, head repository and base repository match. None: Spec 047's XPD021 says why, exit 0. A closed PR or one with a newer head is a normal case, not a red job.
   After steps 1 and 3, `Capabilities.Comment` is available by construction (Spec 008 §5; `WorkflowRun` is exempt from the fork rule).
4. **Bind** the file to the PR (§5.2). Mismatch → XPD076 (warning), nothing posted, exit 0.
5. **Plan** with `CommentPlan.For(result)` (§4.3).
6. **Render** `CommentReport.Render(result', CiProvider.GitHub, new CommentRelay(headSha))` (§6), where `result'` is the file's result with the reader's own XPD016 diagnostics appended, so the comment's check notes say parts were skipped.
7. **Post** through Spec 035's `CommentPublisher` with `CommentTarget` from the context: `Repository`, the PR number from step 3, `ApiUrl`, `Tokens.Api`. XPD050 on failure (Spec 035 §9.4), exit 0.

The run never touches git, history, the workspace or `.xping.yml`. `MessageScrubber` gets `repoRoot: null` and the home directory.

### 4.3 What gets written

Spec 035 §3's table, unchanged, except that the result's `mode` is not checked (a forged file sets it at will; stage 1 is `check` in CI). The capability holds by §4.2 steps 1 and 3. The table's mapping onto `CommentWrite` (report → `CreateOrUpdate`, clean and error → `UpdateOnly`, Spec 035 §9.1) moves out of `PrCommentReporter` into `CommentPlan.For(CheckResult) → CommentWrite` in `Xping.Cli/Comments`, so both commands read one rule. `PrCommentReporter` keeps its `mode`, capability and `--no-comment` checks in front of it.

### 4.4 Output and exit codes

stdout: one line, ``Comment created on #12.`` / ``updated`` / ``unchanged`` / ``No comment needed on #12.`` / ``No comment posted.`` (with a warning above it). Diagnostics on stderr through Spec 036's printer. The number is the trusted one.

| Exit | When |
|---|---|
| 0 | Posted, unchanged, nothing needed, no PR (XPD021, XPD078), a file that can't be read or isn't for this PR (XPD077, XPD076), or posting failed (XPD050) |
| 2 | XPD075 |
| 64 | Parse error |
| 70 | Exception |
| 130 | Cancelled |

**The exit code never reflects the result.** A `block` in the file is exit 0 here: the gate is stage 1's `xping check` job (Spec 043 §10), and a forged file must not choose the relay's colour. Everything the file decides (unreadable, oversized, a link, the wrong PR) is a warning for the same reason: the fork's author must not be able to turn the base repository's relay job red at will. Posting failures stay warnings as in Spec 035: a `workflow_run` run is not shown on the PR, so red would reach nobody who can act, while the warning is in the run log. Only wiring errors (XPD075) are red: they are the same on every run, and a maintainer must fix them. XPD075 is a missing input within exit 2's documented meaning: the trigger event, token and URLs `comment` needs are its inputs as much as the file. One wiring mistake stays green: a stage-2 workflow whose download step fails (missing `actions: read`, a wrong artifact name) looks like a run without an artifact (§7.2).

## 5. The file

### 5.1 Reading

- `--from` is opened only after `File.GetAttributes` and `FileInfo.LinkTarget` show it is not a directory and not a link (a reparse point on Windows). `download-artifact` writes only regular files and folders, so a FIFO or device node can't arrive there; the check is against a link the zip might carry. Anything else, a missing file, or `Length` over `MaxBytes` is XPD077 without reading.
- The reader's XPD015 becomes XPD077 `RelayedResultUnreadable` (warning) with the same message: XPD015 is always an error (`DiagnosticCodes` fixes one severity per code), and here the file is the fork's input, not the user's (§4.4).
- `CheckResultReader.Read` with `MaxBytes` 8 MiB (Spec 007 §9's default). A real result with Spec 035's `oversized` golden is under 1 MiB.
- Spec 007 §9's tolerant rules apply as written: unknown minors read, outcome recomputed, parts skipped with XPD016.

### 5.2 Binding

The file must say it was made for this PR:

| Field | Must equal |
|---|---|
| `inputs.provider` | `gitHub` |
| `inputs.repository` | `ProviderContext.Repository` (ordinal ignore case) |
| `inputs.pullRequest.number` | the PR from §4.2 step 3 |

Any miss, including an absent field, is XPD076 (warning) naming the field, not its value: ``The result file isn't for this pull request (inputs.pullRequest.number differs); nothing posted.`` This doesn't make a forged file honest; the fork's author knows the numbers. It catches a wrong or mixed-up artifact, and it makes the trusted number observable in a test (§11). An error result (`outcome: error`) from before `check`'s provider stage (Spec 038 §4.2) has no `inputs.pullRequest`; it binds on provider and repository alone, since Spec 035 §3 only lets it update an existing comment to the error body (`UpdateOnly`), so an old relayed report isn't read as current. Everything else needs all three fields.

## 6. The relay notice

Every relayed body (report, clean, error) gets one line in the frame (Spec 035 §8.3), right after the header:

```markdown
> ℹ️ Relayed from this pull request's own workflow run on PR head `9f8e7d6`. Its author can change that run, so this report is their claim, not a check by the base repository.
```

- Placement: in the report and clean bodies right after the header (Spec 035 §5.2, §6.2); in the error body, which has no header, right after its sentence (Spec 035 §6.3). Always before the check notes.
- "PR head" because the SHA is the PR's head commit, while Spec 035's header shows `inputs.head.sha`, the merge commit stage 1 checked out. Two SHAs are expected; the goldens show both.

- The SHA is `TriggeringRun.HeadSha` (trusted, hex), short form as Spec 034 §2, through `MarkdownText.Code`. Nothing else in the line is variable.
- `CommentReport.Render(CheckResult result, CiProvider provider, CommentRelay? relay)`; `CommentRelay(string HeadSha)` in `Xping.Reporters/Comment`. `check` passes `null` and its bytes don't change (Spec 035 §13's goldens stand).
- The line is fixed text and a short SHA, under 250 units. It is part of Spec 035 §8.3's frame, whose bound becomes 40 250; frame, first finding (18 000) and reserve (400) still fit the 60 000 budget. Spec 035 §8.3 updated.
- Same marker as `check`'s comment (`<!-- xping:check -->`): one Xping comment per PR. A same-repo PR's `check` and a relay never write the same PR (the template runs the relay for forks only, §7.2).

## 7. Workflows

`init` writes both pieces on GitHub (Spec 043 §7.2), from this spec's phase 3. GitLab and Azure DevOps get nothing: their fork pipelines keep the CI summary (Q8).

### 7.1 Stage 1: `xping.yml`

- The workflow gets `name: Xping`; the relay names it (§7.2).
- The `check` step writes the result: `xping check --results "$RUNNER_TEMP/xping-sessions" --format json --output "$RUNNER_TEMP/xping-result/check-result.json"`. With `--output` the job log still gets Spec 036 §7's text section.
- A new step after it, on fork PRs only: `actions/upload-artifact`, `name: xping-check-result`, `path: ${{ runner.temp }}/xping-result/check-result.json`, `retention-days: 1`, `if-no-files-found: ignore`, `overwrite: true` (artifact names are unique per run, not per attempt, so a re-run of the job would otherwise fail with 409), `if: ${{ !cancelled() && github.event_name == 'pull_request' && github.event.pull_request.head.repo.full_name != github.repository }}`. Same-repo PRs comment from `check` and upload nothing.
- No permission changes: uploading needs none.

### 7.2 Stage 2: `xping-comment.yml`

```yaml
name: Xping comment
on:  # zizmor: ignore[dangerous-triggers] -- no checkout; only the result file is read, as untrusted data (Spec 051 §3)
  workflow_run:
    workflows: [Xping]
    types: [completed]
permissions: {}
jobs:
  comment:
    name: xping comment
    if: >-
      github.event.workflow_run.event == 'pull_request' &&
      github.event.workflow_run.head_repository.full_name != github.repository &&
      github.event.workflow_run.conclusion != 'cancelled' &&
      github.event.workflow_run.conclusion != 'skipped'
    runs-on: ubuntu-latest
    permissions:
      actions: read          # download the artifact of the triggering run
      contents: read         # commits/{sha}/pulls (Spec 047 §6)
      pull-requests: write   # the comment
    steps:
      - id: result
        uses: actions/download-artifact@<sha> # v4.x from pins.json
        continue-on-error: true
        with:
          name: xping-check-result
          path: ${{ runner.temp }}/xping-relay
          run-id: ${{ github.event.workflow_run.id }}
          github-token: ${{ github.token }}
      - if: steps.result.outcome == 'success'
        uses: xping-dev/action@<sha> # from pins.json
        with:
          version: '{{version}}'
      - if: steps.result.outcome == 'success'
        run: xping comment --from "$RUNNER_TEMP/xping-relay/check-result.json"
        env:
          GITHUB_TOKEN: ${{ github.token }}
```

- No checkout, no cache, no `setup-dotnet`. The token reaches the download action and the `xping` step only.
- A missing artifact (stage 1 failed before `check`, or a same-name workflow uploaded none) fails the download step softly: nothing is posted, the job stays green, the step shows the reason. Soft on purpose: a fork decides whether an artifact exists, so a hard failure would let it turn the relay red. The cost is that a broken stage 2 (no `actions: read`, a wrong name) is green too; the step's log says why, and phase 3's real run checks the template.
- A deleted fork has `head_repository: null`, so the condition passes; `comment` then posts nothing with XPD078 (§4.2 step 3).
- No `concurrency`: Spec 047 §6's current-head match already drops stale runs, and a group key would need a fork-controlled branch name.
- `pins.json` already lists `actions/download-artifact`; its pin must be at least 4.1.7.

### 7.3 Why GitHub's action downloads (O1)

The artifact zip is served by a redirect to GitHub's blob storage, not by `api.github.com`. AGENTS.md allows Xping only the CI provider's API and git, and Spec 047 §7 refuses redirects, leaving the blob-storage question to the spec that needs a download. This spec doesn't need one: `actions/download-artifact` is GitHub's own action in the user's workflow, the same kind of step as `actions/checkout`, and Xping reads a local file. So `comment` has no `--run` or download option, and the question was Spec 055's (decided 2026-12-03, for backfill only). Spec 082 needs no download either: it reads the test job's artifacts the same way. Doing the download in Xping instead (one binary, no extra pin) is open point O1; AGENTS.md's redirect exception is for backfill only (Spec 052 O1, decided 2026-12-03), so it would need its own decision.

## 8. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD075 | `CommentRelayUnavailable` | error | `comment` outside a GitHub `workflow_run` job, without `GITHUB_TOKEN`, or with `ServerUrl` or `ApiUrl` unknown (§4.2 step 1). |
| XPD076 | `RelayedResultMismatch` | warning | The file's provider, repository or PR number isn't this PR's (§5.2). |
| XPD077 | `RelayedResultUnreadable` | warning | The `--from` file is missing, not a regular file, too large, or the reader's XPD015 (§5.1). |
| XPD078 | `NothingToRelay` | warning | The triggering run wasn't for a pull request, or its head SHA or head repository is unknown (§4.2 step 3). |

Reused: XPD016 (Spec 007), XPD021 (Spec 008), XPD050 (Spec 035). The four new rows go to `DiagnosticCodes` and `docs/reference/diagnostics.md`.

## 9. C# API

```csharp
// Xping.Reporters/Comment
public sealed record CommentRelay(string HeadSha);
public static class CommentReport
{
    public static CommentBody Render(CheckResult result, CiProvider provider, CommentRelay? relay);   // §6; replaces the two-argument form
}

// Xping.Cli/Comments
internal static class CommentPlan { public static CommentWrite For(CheckResult result); }   // Spec 035 §3's table
internal sealed class CommentRelayPipeline(/* adapters, env, HttpClient, TimeProvider, printer */)
{
    public Task<int> RunAsync(FileInfo from, ProviderChoice provider, CancellationToken ct);
}
```

`CommentCommand` in `Xping.Cli/Commands` binds the options and calls the pipeline.

## 10. Out of scope

- **The trusted re-run** (breakdown's option): stage 2 fetching the PR's commits and running the diff rules itself without executing anything, so weakening findings can't be forged. Needs its own spec and a security review of every path where git or Roslyn touches fork content (filters, attributes, `.gitmodules`, file sizes). Open point O2.
- GitLab and Azure DevOps relays (Q8).
- Same-repo PRs: `check` comments there directly.
- Sharing the artifact with Spec 082's attempt store: this artifact holds the result file only, named for this purpose; 082 reads the test job's session artifacts (Spec 082 §14).
- The Marketplace action (Spec 056): install only (no `comment` or other run input); the templates run `xping` in plain steps.

## 11. Tests

`Xping.Cli.IntegrationTests/Comments` (fake GitHub handler from Spec 047 §8 that fails on any request it has no file for; env and event fixtures from `samples/providers/github/`; a fake `TimeProvider`):

- Trust: `ThePrComesFromTheLookupNotTheFile` (`workflow-run-fork` fixture; the file names #99, the lookup finds #12: XPD076, no comment call) / `AMatchingFileIsPostedOnTheLookedUpPr` / `AStaleHeadPostsNothing` (lookup finds no PR: XPD021, exit 0, no comment call) / `APushTriggeredRunPostsNothing` (XPD078, no call at all) / `ADeletedForkPostsNothing` (`head_repository: null`: XPD078, no call) / `APayloadPrIsStillLookedUp` (`workflow-run-pr` fixture: the lookup runs; a payload PR whose head differs from the run's is not taken) / `NoApiUrlIsXPD075` / `OnlyTheApiUrlIsCalled` (every request is under `{ApiUrl}`: `/repos/{repo}/…` for commit pulls, open pulls and issue comments, or `/user`; no other path or host) / `NoStringFromTheFileReachesStdout`
- Wiring: `APullRequestRunIsXPD075` / `NoTokenIsXPD075` / `GitLabIsXPD075` / `NoContextIsXPD075` / `MissingFromIsAUsageError`
- File (each a warning, exit 0, no comment call): `AMissingFileIsXPD077` / `ASymlinkIsRefused` / `ADirectoryIsRefused` / `AnOversizedFileIsRefusedUnread` / `ASchemaViolationIsXPD077` / `TheWrongRepositoryIsXPD076` / `ANonGitHubResultIsXPD076` / `NoPullRequestInTheFileIsXPD076` / `AnEarlyErrorWithoutAPullRequestUpdatesOnly` (an `outcome: error` file without `inputs.pullRequest`: the existing comment becomes the error body, none is created); and `ASkippedFindingShowsInTheCheckNotes`
- Rendering: `InjectedMarkdownIsInert` (a file built from `hostile-claim.json` plus `@org/team`, `#1`, `<img>` in a test name, reason and diagnostic message: Spec 035 §7's checks on the posted body) / `MassMentionsAreBroken` (500 `@user` in one evidence text) / `TheBodyFitsTheBudget` (`oversized.json`) / `AForgedPassWithBlockFindingsIsBlocked` / `TheRelayNoticeIsInEveryBody` (report, clean, error)
- Exit: `ABlockResultExitsZero` / `AFailedPostIsXPD050AndExitsZero` / `TheModeInTheFileIsIgnored`

`Xping.Reporters.Tests/Comment`: `TheRelayNoticeFollowsTheHeader` / `TheRelayNoticeFollowsTheErrorSentence` / `WithoutARelayTheBytesAreUnchanged` (every Spec 035 golden) / `TheFrameWithTheNoticeStillFits`.

`Xping.Cli.Tests/Comments`: `CommentPlanFollowsSpec035sTable` (report → `CreateOrUpdate`; clean, error → `UpdateOnly`; XPD030 alone is a report) / `PrCommentReporterStillChecksModeAndCapability`.

`Xping.Cli.Tests/Init` (Spec 043 §14's template tests): `TheRelayWorkflowHasNoCheckout` / `TheRelayUsesNoPayloadStringInARunStep` (only `workflow_run.id` in `with:`) / `TheRelayNamesTheMainWorkflow` (`workflows` equals `xping.yml`'s `name`) / `ForkPrsUploadTheResult`; actionlint and zizmor run on the rendered files in CI as for Spec 043's other templates, zizmor with the one annotated exception (§7.2).

Malicious artifact fixtures go in `samples/check-results/relay/` with a `README` row each.

## 12. Code changes

| Where | Change |
|---|---|
| `Xping.Reporters/Comment` | `CommentRelay`; `Render`'s third parameter and the notice line (§6). |
| `Xping.Cli/Comments` | `CommentPlan` (moved out of `PrCommentReporter`), `CommentRelayPipeline`. |
| `Xping.Cli/Commands` | `CommentCommand` (`--from`, `--provider`), registered on the root. |
| `Xping.Core/Diagnostics` | XPD075–XPD078; `docs/reference/diagnostics.md` rows. |
| `Xping.Cli/Init/Templates/github` | `xping.yml` (`name`, `--output`, upload step), new `xping-comment.yml`; `InitPipeline` writes the third file (Spec 043 §7.2). |
| `docs/reference/` | `commands.md` (or the CLI reference Spec 046 builds) gets `comment`; `ci.md` a "fork PRs on GitHub" section. |
| `samples/check-results/relay/` | §11's fixtures. |

No new package. No change to `Xping.Providers.GitHub`: the lookup and the comment client are Spec 047's and 035's.

## 13. Decisions

| Question | Decision |
|---|---|
| Who downloads the artifact | `actions/download-artifact`, in the workflow; Xping reads a local file (§7.3). Open point O1. |
| Where the PR comes from | Always Spec 047's lookup by trusted head SHA and repository, even when the payload lists a PR; never the file (§4.2). |
| How the file is checked against the PR | Provider, repository and PR number must match, else XPD076; a check against mix-ups, not forgery (§5.2). |
| Size cap | Spec 007's 8 MiB, checked on the file's length before reading (§5.1). |
| How the comment marks relayed results (breakdown) | One fixed notice line in the frame, with the trusted head SHA (§6). Same marker as `check`. |
| Exit code | Wiring errors (XPD075) 2; everything the run or the file decides 0, so a fork can't turn the relay red; never the result's outcome (§4.4). No new code. |
| Same-repo PRs | `check` comments; the relay runs for forks only (§7). The command still works for a same-repo `workflow_run`. |
| Trusted re-run (breakdown option) | Not in this spec; its own spec after a security review (§10, O2). |
| Templates (breakdown: Spec 056) | `init`'s (Spec 043), written on GitHub from this spec's phase 3. |
| zizmor's `dangerous-triggers` on `workflow_run` | One annotated ignore on the trigger line (§7.2). |

## 14. Risks and open points

- **O1. Downloading the artifact.** Recommended: GitHub's action does it, as above. Alternative: Xping downloads (`--run <id>`), which needs AGENTS.md's outbound rule to say whether GitHub's blob-storage redirect counts as "the CI provider's own API". Not decided here. The user decided Spec 055's question on 2026-12-03 for backfill's download code only (AGENTS.md; Spec 052 O1), so a download by `comment` would need its own decision (Spec 082 avoids it the same way).
- **O2. Forged reports.** Without the trusted re-run a fork's author can post any report on their own PR, "no findings" included; the notice says so and the required `xping check` status in stage 1 is still the gate, though the fork can edit that workflow too (Spec 086 §1). Recommended: ship the relay with the notice, write the re-run as its own spec only if users ask for verified fork reports.
- **O3. `init` writes the relay by default** on GitHub. Recommended: yes; it runs only for fork PRs and does nothing on private repos without forks. Alternative: opt-in flag.
- **Security review before release** (breakdown): §3 and §7.2 are its input. Not a code step.
- **`workflow_run` matches by name.** A fork can add a workflow named `Xping`; its artifact is as untrusted as the real one, so nothing changes.
- **`commits/{sha}/pulls` and forks** (Spec 047 §14): if GitHub never lists fork PRs there, busy repos (over 300 open PRs) get no relayed comment, with XPD021.
- **Approval for fork workflows.** When the repository requires approval for outside contributors, stage 1 waits for it, and stage 2 follows. Nothing to do.
- **A missing artifact leaves an old report.** When stage 1 fails before `check` writes its file (a broken build step), nothing is relayed and an earlier relayed comment stays; its notice names the older PR head. Accepted: the red stage-1 run is on the PR.
- **A slow relay.** Stage 2 starts after the whole stage-1 workflow, a queue wait and a runner start later; the comment lags `check` by about a minute.
- **`download-artifact` changes.** Its zip handling is GitHub's code; a future regression is outside Xping. The pin and the fresh folder limit it.

## 15. Conflicts found while writing this spec

- **The breakdown** put the templates in Spec 056 and said `comment` "makes no call other than the comment API". The templates are `init`'s (Spec 043); `comment` also makes Spec 047's PR lookup and Spec 035's identity call, all on `ApiUrl`. Entry updated.
- **Spec 008 §3** and the breakdown took a `workflow_run`'s PR from `pull_requests[0]` when the payload lists one. GitHub fills that array by branch name, so the relay always looks the PR up (§4.2 step 3); Spec 008 §3 and the breakdown's scope and acceptance lines updated.
- **Spec 035 §12** fixed `Render(result, provider)`. A third parameter, `null` for `check`, carries the notice (§6); Spec 035 §12 updated. **Spec 035 §8.3**'s frame gains the notice and its bound becomes 40 250; updated.
- **Spec 043 §7.2** had no workflow `name`, no result file, two files only, and said fork PRs get no comment. Updated for §7 (from this spec's phase 3).
- **Spec 038 §5.2**'s fork note said fork PRs "get the CI summary only", wrong once the relay exists. Reworded to what the `check` job knows: this job doesn't comment on fork PRs (true on `pull_request_target` too, where the token could write).

## 16. Implementation phases

Built on `feat/spec-051-fork-safe-comment` off `main`, one branch per phase (`phase/spec-051-fork-safe-comment/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Notice | `1-notice` | §6, `CommentPlan`, Spec 035 §8.3's bound | `Xping.Reporters.Tests`, `Xping.Cli.Tests/Comments` | — (Spec 035 built) |
| 2. Command | `2-command` | §4, §5, §8, §9 | `Xping.Cli.IntegrationTests` | 1 (Spec 047 phase 2; Spec 036 phase 2 [the printer]) |
| 3. Workflows | `3-workflows` | §7, §12's template and docs rows; one real run in Spec 047's test repo (a fork PR gets the relayed comment, a same-repo PR doesn't run the relay, a closed PR gets none) with the result in §14 | `Xping.Cli.Tests/Init` | 2 (Spec 043 stage 1, Spec 056 built) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, both rendered workflows pass actionlint and zizmor (with §7.2's one annotated exception), and the real run in phase 3 posts on a fork PR.
